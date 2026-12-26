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

    public void SetItem(string key, string value) => Write(key, stream => WriteText(stream, value));

    private static void WriteText(Stream stream, string value)
    {
        using var writer = new StreamWriter(stream, leaveOpen: true);
        writer.Write(value);
    }

    public void CreateItem(string key, string value) =>
        WriteFile(PathOf(key), stream => WriteText(stream, value), replace: false);

    public static string ReadTransferFile(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > SaveTransfer.MaxBytes)
            throw new InvalidOperationException("存档超过 16 MB，无法传输");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        var offset = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
        return new System.Text.UTF8Encoding(false, true).GetString(bytes, offset, bytes.Length - offset);
    }

    public static void ExportFile(string path, SaveTransfer transfer)
    {
        if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请选择 .json 文件名");
        if (Path.GetFileName(path).StartsWith(SaveSlots.DefaultPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("不能使用游戏存档槽的文件名");
        if (File.Exists(path)) throw new InvalidOperationException("文件已存在，请使用新文件名");
        WriteFile(path, stream => WriteText(stream, transfer.Json), replace: false);
    }

    internal void Write(string key, Action<Stream> write) => WriteFile(PathOf(key), write, replace: true);

    private static void WriteFile(string path, Action<Stream> write, bool replace)
    {
        // 导出位置由玩家指定，不能借用或清理目录里任何已有的临时文件。
        var temp = replace ? path + ".tmp" : path + $".{Guid.NewGuid():N}.tmp";
        // 同目录内替换。写入、刷盘、关闭任一步失败，都不触碰原文件。
        var file = new FileStream(temp, replace ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            {
                write(file);
                file.Flush(flushToDisk: true);
            }

            if (replace && File.Exists(path)) File.Replace(temp, path, path + ".bak");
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
