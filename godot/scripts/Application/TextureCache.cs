using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace InotiaStory.Application;

/// <summary>
/// 贴图缓存，带租约计数。
///
/// 只做「同一张 PNG 解一次」是不够的：切图时旧图的贴图没人释放，走遍全图内存会线性上涨
/// （实测从 71 张涨到 143 张）。这里让每个使用方先租后还——最后一个租户还完，
/// 贴图与像素才真正释放。参照原型用 <c>AssetPool</c> / <c>AssetLease</c> 做同一件事。
/// </summary>
public sealed class TextureCache
{
    private sealed class Entry
    {
        public Texture2D? Texture;
        public Image? Image;
        public bool KeepImage;
        public int References;
    }

    private readonly Dictionary<string, Entry> _entries = new();

    /// <summary>当前还活着的贴图数。切图后这个数字应该回到基线。</summary>
    public int Count => _entries.Count;

    /// <summary>为逐像素合成而保留的原始像素数；只有需要合成的图才会留。</summary>
    public int ImageCount
    {
        get
        {
            var count = 0;
            foreach (var entry in _entries.Values)
                if (entry.Image is not null) count++;
            return count;
        }
    }

    public TextureLease Lease() => new(this);

    internal void Acquire(string relative)
    {
        var entry = GetOrCreate(relative);
        entry.References++;
    }

    internal void Release(string relative)
    {
        if (!_entries.TryGetValue(relative, out var entry)) return;
        if (--entry.References > 0) return;

        entry.Texture?.Dispose();
        entry.Image?.Dispose();
        _entries.Remove(relative);
    }

    internal Texture2D Texture(string relative)
    {
        var entry = GetOrCreate(relative);
        if (entry.Texture is not null) return entry.Texture;

        var image = entry.Image ?? Decode(relative);
        entry.Texture = ImageTexture.CreateFromImage(image);

        // 只有被明确要过像素的图才留着；否则建完贴图就把 CPU 侧还掉，省一半内存。
        if (entry.Image is null) image.Dispose();

        return entry.Texture;
    }

    internal Image Image(string relative)
    {
        var entry = GetOrCreate(relative);
        entry.KeepImage = true;
        return entry.Image ??= Decode(relative);
    }

    private Entry GetOrCreate(string relative) =>
        _entries.TryGetValue(relative, out var entry) ? entry : _entries[relative] = new Entry();

    private static Image Decode(string relative)
    {
        var path = ContentRoot.Resolve(relative);
        if (!File.Exists(path)) throw new FileNotFoundException($"找不到素材：{relative}", path);

        var image = Godot.Image.LoadFromFile(path)
            ?? throw new InvalidDataException($"素材解码失败：{relative}");

        // 统一转成 RGBA8，避免 RGB8 / 索引色在不同图上的通道布局差异。
        if (image.GetFormat() != Godot.Image.Format.Rgba8) image.Convert(Godot.Image.Format.Rgba8);
        return image;
    }
}

/// <summary>
/// 一次使用期内的贴图租约。用完必须 <see cref="Dispose"/>，否则贴图不会释放。
/// 重复取同一张图只记一次引用，释放时也只还一次。
/// </summary>
public sealed class TextureLease : IDisposable
{
    private readonly TextureCache _cache;
    private readonly HashSet<string> _held = [];
    private bool _disposed;

    internal TextureLease(TextureCache cache) => _cache = cache;

    /// <summary>本租约持有的不同贴图数，用来核对有没有漏租。</summary>
    public int Count => _held.Count;

    public Texture2D Texture(string relative)
    {
        Hold(relative);
        return _cache.Texture(relative);
    }

    public Image Image(string relative)
    {
        Hold(relative);
        return _cache.Image(relative);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var relative in _held) _cache.Release(relative);
        _held.Clear();
    }

    private void Hold(string relative)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(TextureLease), "租约已归还，不能再取贴图");
        if (_held.Add(relative)) _cache.Acquire(relative);
    }
}
