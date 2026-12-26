using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;

namespace Inotia4.Application;

internal sealed class PackedContent : IDisposable
{
    private const uint EndOfCentralDirectory = 0x06054b50;
    private const uint CentralDirectoryEntry = 0x02014b50;
    private const uint LocalFileHeader = 0x04034b50;

    /// <summary>打包时写进包根的重复素材表：包内路径 → 实际保留的那一份。</summary>
    public const string AliasManifest = "pack_aliases.json";

    private readonly record struct Entry(ushort Method, long LocalOffset, uint CompressedSize, uint Size, uint Crc);

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
    private readonly Godot.FileAccess _file;

    private PackedContent(Godot.FileAccess file) => _file = file;

    /// <summary>中央目录包含各条目的路径、大小和校验值。只读这张表就能识别同大小的新包。</summary>
    public string Signature { get; private set; } = "";

    public int Count => _entries.Count;

    public int AliasCount => _aliases.Count;

    public static PackedContent? Open(string resPath)
    {
        var file = Godot.FileAccess.Open(resPath, Godot.FileAccess.ModeFlags.Read);
        if (file is null) return null;

        var length = (long)file.GetLength();
        if (length < 22)
        {
            file.Dispose();
            return null;
        }

        var tailSize = (int)Math.Min(length, 65557);
        file.Seek((ulong)(length - tailSize));
        var tail = file.GetBuffer(tailSize);
        var eocd = LastSignature(tail, EndOfCentralDirectory);
        if (eocd < 0)
        {
            file.Dispose();
            return null;
        }

        var total = BitConverter.ToUInt16(tail, eocd + 10);
        var directorySize = BitConverter.ToUInt32(tail, eocd + 12);
        var directoryOffset = BitConverter.ToUInt32(tail, eocd + 16);

        // 0xFFFF／0xFFFFFFFF 是 ZIP64 的占位值。这个包不会到那儿，碰到了就明说。
        if (total == ushort.MaxValue || directoryOffset == uint.MaxValue)
        {
            GD.PushWarning("[content] 内容包是 ZIP64，当前读取器不支持");
            file.Dispose();
            return null;
        }

        if (directorySize > int.MaxValue || (long)directoryOffset + directorySize > length - 22)
        {
            file.Dispose();
            return null;
        }

        var content = new PackedContent(file);
        file.Seek(directoryOffset);
        var directory = file.GetBuffer((int)directorySize);

        var cursor = 0;
        for (var i = 0; i < total; i++)
        {
            if (cursor + 46 > directory.Length) break;
            if (BitConverter.ToUInt32(directory, cursor) != CentralDirectoryEntry) break;

            var method = BitConverter.ToUInt16(directory, cursor + 10);
            var crc = BitConverter.ToUInt32(directory, cursor + 16);
            var compressed = BitConverter.ToUInt32(directory, cursor + 20);
            var size = BitConverter.ToUInt32(directory, cursor + 24);
            var nameLength = BitConverter.ToUInt16(directory, cursor + 28);
            var extraLength = BitConverter.ToUInt16(directory, cursor + 30);
            var commentLength = BitConverter.ToUInt16(directory, cursor + 32);
            var localOffset = BitConverter.ToUInt32(directory, cursor + 42);
            if (cursor + 46 + nameLength > directory.Length) break;

            var name = System.Text.Encoding.UTF8.GetString(directory, cursor + 46, nameLength);
            content._entries[name] = new Entry(method, localOffset, compressed, size, crc);
            // 打包工具每次写入当前日期时间，单纯重新打包不应让所有素材失效。
            directory.AsSpan(cursor + 12, 4).Clear();
            cursor += 46 + nameLength + extraLength + commentLength;
        }

        if (content.Count != total || cursor > directory.Length)
        {
            content.Dispose();
            return null;
        }
        content.Signature = Convert.ToHexString(SHA256.HashData(directory));

        // 重复素材只存了一份，其余路径记在别名表里；没有这张表（旧包）就当没有重复。
        if (content._entries.TryGetValue(AliasManifest, out var manifest)
            && content.ReadEntry(manifest) is { } aliasBytes)
        {
            try
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, string>>(aliasBytes);
                if (map is not null)
                    foreach (var pair in map)
                        if (!content._entries.ContainsKey(pair.Key))
                            content._aliases[pair.Key] = pair.Value;
            }
            catch (JsonException)
            {
                GD.PushWarning("[content] 重复素材表解析失败，忽略别名");
            }
        }

        return content;
    }

    public bool Contains(string name) => ResolveEntry(name) is not null;

    public bool Matches(string name, FileInfo cached)
    {
        if (ResolveEntry(name) is not { } entry || cached.Length != entry.Size) return false;
        using var stream = cached.OpenRead();
        Span<byte> buffer = stackalloc byte[4096];
        uint crc = uint.MaxValue;
        int count;
        while ((count = stream.Read(buffer)) > 0)
            crc = UpdateCrc(crc, buffer[..count]);
        return ~crc == entry.Crc;
    }

    // ZIP 标准 CRC-32。分块校验已落盘的大文件，避免再分配一整份剧情数据。
    private static readonly uint[][] CrcTables = MakeCrcTables();

    private static uint[][] MakeCrcTables()
    {
        uint[][] tables = [new uint[256], new uint[256], new uint[256], new uint[256]];
        for (uint i = 0; i < 256; i++)
        {
            var value = i;
            foreach (var table in tables)
            {
                for (var bit = 0; bit < 8; bit++)
                    value = (value & 1) != 0 ? (value >> 1) ^ 0xedb88320u : value >> 1;
                table[i] = value;
            }
        }
        return tables;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        // 每次并行查 4 个字节的贡献。表的下标代表该字节后面还跟着几个字节。
        var table = CrcTables;
        while (bytes.Length >= 4)
        {
            var block = crc ^ BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            crc = table[3][(byte)block] ^ table[2][(byte)(block >> 8)] ^
                  table[1][(byte)(block >> 16)] ^ table[0][block >> 24];
            bytes = bytes[4..];
        }
        foreach (var value in bytes)
            crc = table[0][(byte)(crc ^ value)] ^ (crc >> 8);
        return crc;
    }

    /// <summary>重复素材在包里实际存的名字；不是别名则返回 null。</summary>
    public string? CanonicalOf(string name) =>
        _aliases.TryGetValue(name, out var canonical) ? canonical : null;

    public byte[]? Read(string name)
    {
        var entry = ResolveEntry(name);
        return entry is null ? null : ReadEntry(entry.Value);
    }

    private Entry? ResolveEntry(string name)
    {
        if (_entries.TryGetValue(name, out var entry)) return entry;
        if (_aliases.TryGetValue(name, out var canonical)
            && _entries.TryGetValue(canonical, out entry))
            return entry;
        return null;
    }

    private byte[]? ReadEntry(Entry entry)
    {
        // 本地头里的名字／扩展区长度可能与中央目录不一致，必须读一次本地头才知道数据从哪开始。
        _file.Seek((ulong)entry.LocalOffset);
        var header = _file.GetBuffer(30);
        if (header.Length < 30 || BitConverter.ToUInt32(header, 0) != LocalFileHeader) return null;

        var nameLength = BitConverter.ToUInt16(header, 26);
        var extraLength = BitConverter.ToUInt16(header, 28);
        _file.Seek((ulong)(entry.LocalOffset + 30 + nameLength + extraLength));

        var raw = _file.GetBuffer((int)entry.CompressedSize);
        if (raw.Length != entry.CompressedSize) return null;
        if (entry.Method == 0)
            return raw.Length == entry.Size && ~UpdateCrc(uint.MaxValue, raw) == entry.Crc ? raw : null;
        if (entry.Method != 8) return null;

        using var input = new MemoryStream(raw, writable: false);
        using var inflater = new DeflateStream(input, CompressionMode.Decompress);
        var output = new byte[entry.Size];
        var read = 0;
        while (read < output.Length)
        {
            var step = inflater.Read(output, read, output.Length - read);
            if (step <= 0) break;
            read += step;
        }

        return read == output.Length && ~UpdateCrc(uint.MaxValue, output) == entry.Crc ? output : null;
    }

    public void Dispose() => _file.Dispose();

    private static int LastSignature(byte[] buffer, uint signature)
    {
        for (var i = buffer.Length - 22; i >= 0; i -= 1)
            if (BitConverter.ToUInt32(buffer, i) == signature)
                return i;
        return -1;
    }
}
