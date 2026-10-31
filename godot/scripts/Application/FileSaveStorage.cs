using System;
using System.IO;
using Godot;
using InotiaStory.Domain;

/// <summary>
/// 存档的文件后端：把 <see cref="ISaveStorage"/> 的键值读写落到 <c>user://</c> 目录。
/// 原版用 localStorage（键形如 <c>inotia4.story.v1.slot0</c>）；桌面与 Android 没有那个
/// API，对应物是用户数据目录下的一个小文件。键里只出现 <c>[a-z0-9.]</c>，直接当文件名。
/// </summary>
public sealed class FileSaveStorage : ISaveStorage
{
    private readonly string _directory;

    /// <param name="directory">相对 <c>user://</c> 的目录，默认 <c>saves</c>。</param>
    public FileSaveStorage(string directory = "saves")
    {
        _directory = Path.Combine(ProjectSettings.GlobalizePath("user://"), directory);
        Directory.CreateDirectory(_directory);
    }

    private string PathOf(string key)
    {
        foreach (var character in key)
        {
            var allowed = char.IsAsciiLetterOrDigit(character) || character == '.' || character == '-';
            if (!allowed) throw new InvalidOperationException($"存档键含非法字符：{key}");
        }

        return Path.Combine(_directory, $"{key}.json");
    }

    public string? GetItem(string key)
    {
        var path = PathOf(key);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public void SetItem(string key, string value)
    {
        var path = PathOf(key);
        File.WriteAllText(path, value);
    }

    public void RemoveItem(string key)
    {
        var path = PathOf(key);
        if (File.Exists(path)) File.Delete(path);
    }
}
