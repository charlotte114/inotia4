using System;
using System.IO;
using Inotia4.Domain;

public sealed class FileSaveStorage : ISaveStorage
{
    private readonly string _directory;

    public FileSaveStorage(string directory)
    {
        _directory = directory;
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
        // 替换时进程中断、正式文件缺失时仍能继续上一份，绝不读取未完成的临时文件。
        if (!File.Exists(path)) path += ".bak";
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public void SetItem(string key, string value) => Write(key, stream =>
    {
        using var writer = new StreamWriter(stream, leaveOpen: true);
        writer.Write(value);
    });

    internal void Write(string key, Action<Stream> write)
    {
        var path = PathOf(key);
        var temp = path + ".tmp";
        // 同目录内替换。写入、刷盘、关闭任一步失败，都不触碰原文件。
        var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            {
                write(file);
                file.Flush(flushToDisk: true);
            }

            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public void RemoveItem(string key)
    {
        var path = PathOf(key);
        // 先删备份，避免主动删档后从备份中再次读出来。
        File.Delete(path + ".bak");
        File.Delete(path + ".tmp");
        File.Delete(path);
    }
}
