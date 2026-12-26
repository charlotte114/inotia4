using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Inotia4.Application;

/// <summary>
/// 每个内容包对应一个按需解包目录。首次使用时校验上次留下的文件，
/// 后续访问只检查文件大小和修改时间。缺失或损坏时只修复当前文件。
/// </summary>
internal sealed class ContentCache
{
    private readonly PackedContent _reader;
    private readonly string _directory;
    private readonly Dictionary<string, (long Size, DateTime Modified)> _verified = new(StringComparer.Ordinal);

    public ContentCache(PackedContent reader, string directory)
    {
        _reader = reader;
        _directory = directory;
        Prepare(directory, reader.Signature);
    }

    public int ExtractedFiles { get; private set; }

    public ulong ExtractMicroseconds { get; private set; }

    public ulong ReadMicroseconds { get; private set; }

    public ulong WriteMicroseconds { get; private set; }

    public string Resolve(string relative)
    {
        var name = relative.Replace('\\', '/');
        var packed = ContentRoot.PackEntry(name);
        if (packed != name && _reader.Contains(packed)) name = packed;
        else if (!_reader.Contains(name))
            throw new FileNotFoundException($"内容包里没有这个文件：{name}");

        var destination = Path.Combine(_directory, name.Replace('/', Path.DirectorySeparatorChar));
        var file = new FileInfo(destination);
        if (file.Exists)
        {
            var stamp = (file.Length, file.LastWriteTimeUtc);
            if (_verified.TryGetValue(name, out var previous) && previous == stamp)
                return destination;

            if (_reader.Matches(name, file))
            {
                _verified[name] = stamp;
                return destination;
            }
        }

        ExtractOne(name, destination);
        file.Refresh();
        _verified[name] = (file.Length, file.LastWriteTimeUtc);
        return destination;
    }

    private static void Prepare(string directory, string signature)
    {
        var mark = Path.Combine(directory, ContentRoot.ReadyMark);
        if (File.Exists(mark) && File.ReadAllText(mark).Trim() == signature) return;

        if (Directory.Exists(directory))
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                GD.PushWarning("[content] 旧解包目录删不干净，可能残留上一版素材：" + directory);
            }
        }

        Directory.CreateDirectory(directory);
        File.WriteAllText(mark, signature);
    }

    private void ExtractOne(string entry, string destination)
    {
        var startedAt = Time.GetTicksUsec();
        var parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        var readStarted = Time.GetTicksUsec();
        var bytes = _reader.Read(entry);
        var writeStarted = Time.GetTicksUsec();
        if (bytes is null) throw new InvalidDataException("内容包读不出这个文件：" + entry);
        // 进程被中断时只会留下临时文件，下次请求仍会重新提取。
        var temporary = destination + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, destination, overwrite: true);
        var finished = Time.GetTicksUsec();

        ExtractedFiles++;
        ReadMicroseconds += writeStarted - readStarted;
        WriteMicroseconds += finished - writeStarted;
        ExtractMicroseconds += finished - startedAt;

        if ((writeStarted - readStarted) / 1000 > 20
            && Array.IndexOf(OS.GetCmdlineUserArgs(), "--unpackcheck") >= 0)
            GD.Print($"[content] 读包慢：{entry} → {(writeStarted - readStarted) / 1000} 毫秒，{bytes.Length} 字节");
    }
}
