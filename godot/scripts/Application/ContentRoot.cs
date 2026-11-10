using System.IO;
using Godot;

namespace Inotia4.Application;

/// <summary>
/// 内容与素材的根目录。开发时指向仓库的 <c>public/</c>，导出后指向内容包解压出来的目录。
///
/// 之所以不把素材放进 Godot 的导入管线：11,556 张 PNG 全量预导入会把编辑器卡在扫描上、
/// 把首包撑大，而游戏实际是「进这张图才加载这张图要的素材」。所以导出时把 public/ 打成一个
/// 普通 zip 随包分发（<c>godot/tools/pack_game_data.py</c>），首次启动解压到应用私有目录
/// （<c>user://</c>，Android 上是真文件路径），之后所有读取照旧走文件系统。
/// </summary>
public static class ContentRoot
{
    /// <summary>随包分发的内容包。导出预设的 include_filter 里要包含它。</summary>
    private const string PackedPath = "res://game_data.zip";

    /// <summary>解压目标。<c>user://</c> 在 Android 上是应用私有目录，可读可写。</summary>
    private const string ExtractedPath = "user://game_data";

    /// <summary>解压完成的标记，内容是内容包的字节数，用来发现「包换了但目录还是旧解压结果」。</summary>
    private const string ReadyMark = ".ready";

    private static string? _root;

    public static string Root => _root ??= Detect();

    public static string Resolve(string relative) =>
        Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string Detect()
    {
        // 1. 开发时：项目目录，或仓库里同级的 public/。改了内容立刻生效，不用重新打包。
        var projectDirectory = ProjectSettings.GlobalizePath("res://");
        string[] candidates =
        [
            projectDirectory,
            Path.GetFullPath(Path.Combine(projectDirectory, "..", "public")),
        ];
        foreach (var candidate in candidates)
        {
            if (HasWorld(candidate)) return candidate;
        }

        var extracted = ProjectSettings.GlobalizePath(ExtractedPath);
        var packed = Godot.FileAccess.FileExists(PackedPath);

        // 2. 导出后：上次启动已经解过，且解出的就是当前这个包。
        if (packed && IsReady(extracted, PackSignature())) return extracted;

        // 3. 导出后第一次启动，或包换了：重解一遍。
        if (packed)
        {
            Extract(extracted);
            if (IsReady(extracted, PackSignature())) return extracted;
        }

        throw new DirectoryNotFoundException(
            "找不到内容目录（需要 content/world.json）。已尝试：" + string.Join("、", candidates)
            + "；内容包 " + PackedPath + (packed ? "（存在但解包失败）" : "（不存在）"));
    }

    private static bool HasWorld(string directory) =>
        File.Exists(Path.Combine(directory, "content", "world.json"));

    private static bool IsReady(string directory, string signature) =>
        File.Exists(Path.Combine(directory, ReadyMark))
        && File.ReadAllText(Path.Combine(directory, ReadyMark)).Trim() == signature
        && HasWorld(directory);

    /// <summary>内容包的字节数。包一变这个数就变，用来判断要不要重解。</summary>
    private static string PackSignature()
    {
        using var file = Godot.FileAccess.Open(PackedPath, Godot.FileAccess.ModeFlags.Read);
        return file is null ? "" : file.GetLength().ToString();
    }

    /// <summary>
    /// 把内容包整个解开。12,000 个文件、200 MB 量级，首次启动会阻塞十几秒；
    /// 之后每次启动只读一个标记文件。
    /// </summary>
    private static void Extract(string target)
    {
        GD.Print($"[content] 首次启动，正在解包 {PackedPath} → {ExtractedPath}");

        using var reader = new ZipReader();
        if (reader.Open(PackedPath) != Error.Ok)
            throw new InvalidDataException("内容包打不开：" + PackedPath);

        // 整目录重建，避免上一版内容留下的多余文件混进来。
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        Directory.CreateDirectory(target);

        var entries = reader.GetFiles();
        var startedAt = Time.GetTicksMsec();
        var written = 0;

        foreach (var entry in entries)
        {
            if (entry.EndsWith('/')) continue;

            var destination = Path.Combine(target, entry.Replace('/', Path.DirectorySeparatorChar));
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            File.WriteAllBytes(destination, reader.ReadFile(entry));

            if (++written % 2000 == 0) GD.Print($"[content] 已解开 {written}/{entries.Length}");
        }

        // 标记最后写：中途失败或断电，下次启动会整包重解，不会留下半份内容。
        File.WriteAllText(Path.Combine(target, ReadyMark), PackSignature());
        GD.Print($"[content] 解包完成：{written} 个文件，{Time.GetTicksMsec() - startedAt} 毫秒");
    }
}
