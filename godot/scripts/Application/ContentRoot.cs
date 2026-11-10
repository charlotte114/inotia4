using System.IO;
using Godot;

namespace InotiaStory.Application;

/// <summary>
/// 内容与素材的根目录。开发时指向仓库的 <c>public/</c>，导出后指向打进包里的同名目录。
///
/// 之所以运行时直接读磁盘、而不是让 Godot 预导入 11,556 张 PNG：参照原型的做法是
/// 「进这张图才加载这张图要的素材」，预导入会把整个素材库塞进包，首包体积和导入时间都无法接受。
/// </summary>
public static class ContentRoot
{
    private static string? _root;

    public static string Root => _root ??= Detect();

    public static string Resolve(string relative) =>
        Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string Detect()
    {
        var projectDirectory = ProjectSettings.GlobalizePath("res://");

        // 导出后 content/ 与 assets/ 直接位于包根；开发时它们在仓库的 public/ 下。
        string[] candidates =
        [
            projectDirectory,
            Path.GetFullPath(Path.Combine(projectDirectory, "..", "public")),
        ];

        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "content", "world.json"))) return candidate;
        }

        throw new DirectoryNotFoundException(
            "找不到内容目录（需要 content/world.json）。已尝试：" + string.Join("、", candidates));
    }
}
