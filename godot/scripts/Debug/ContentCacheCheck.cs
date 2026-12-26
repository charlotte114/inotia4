using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Godot;
using Inotia4.Application;

namespace Inotia4.Debug;

/// <summary>用两个等长小包模拟应用升级，只改自检自己的临时目录。</summary>
internal static class ContentCacheCheck
{
    private const string World = "content/world.json";

    public static void Run(List<string> problems)
    {
        var root = ProjectSettings.GlobalizePath($"user://cache-check-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var directory = Path.Combine(root, "extracted");
            var first = Path.Combine(root, "first.zip");
            var repacked = Path.Combine(root, "repacked.zip");
            var next = Path.Combine(root, "next.zip");
            WritePack(first, """{"id":1}""");
            WritePack(repacked, """{"id":1}""", day: 2);
            WritePack(next, """{"id":2}""");
            if (new FileInfo(first).Length != new FileInfo(next).Length)
                problems.Add("升级测试包大小不一致");

            using var original = Open(first);
            var cache = new ContentCache(original, directory);
            var world = cache.Resolve(World);
            var image = cache.Resolve("assets/alias.png");
            if (!image.EndsWith(".webp") || File.ReadAllText(image) != "original")
                problems.Add("别名没有取到对应 WebP");
            cache.Resolve(World);
            if (cache.ExtractedFiles != 2) problems.Add("重复访问导致重复解包");

            File.WriteAllText(world, "{");
            if (File.ReadAllText(cache.Resolve(World)) != """{"id":1}""")
                problems.Add("截断内容未自动修复");

            // 模拟下次启动，保留有效的 .ready 和未损坏的文件。
            File.WriteAllText(image, "modified");
            using var same = Open(repacked);
            var warm = new ContentCache(same, directory);
            warm.Resolve(World);
            if (warm.ExtractedFiles != 0) problems.Add("只有打包日期变化时仍重解了完好的内容");
            if (File.ReadAllText(warm.Resolve("assets/alias.png")) != "original" || warm.ExtractedFiles != 1)
                problems.Add("同长度的损坏文件未单独修复");

            using var updated = Open(next);
            var upgraded = new ContentCache(updated, directory);
            if (File.Exists(image) || File.ReadAllText(upgraded.Resolve(World)) != """{"id":2}""")
                problems.Add("同大小的新包没有替换旧缓存");
            if (problems.Count == 0)
                GD.Print("[unpackcheck] 缓存通过截断修复、同长损坏修复、重包复用和同大小升级检查");
        }
        catch (Exception error)
        {
            problems.Add($"验证内容缓存失败：{error.Message}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static PackedContent Open(string path) =>
        PackedContent.Open(path.Replace('\\', '/')) ?? throw new InvalidDataException($"无法打开 {path}");

    private static void WritePack(string path, string world, int day = 1)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(World, world);
        Add("assets/main.webp", "original");
        Add(PackedContent.AliasManifest, """{"assets/alias.webp":"assets/main.webp"}""");

        void Add(string name, string value)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
            entry.LastWriteTime = new DateTimeOffset(2026, 1, day, 0, 0, 0, TimeSpan.Zero);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(value);
        }
    }
}
