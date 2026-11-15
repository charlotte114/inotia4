using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Inotia4.Application;

/// <summary>
/// 贴图缓存，带租约计数。
///
/// 只做「同一张 PNG 解一次」是不够的：切图时旧图的贴图没人释放，走遍全图内存会线性上涨
/// （实测从 71 张涨到 143 张）。这里让每个使用方先租后还——最后一个租户还完，
/// 贴图与像素才真正释放。原版用 <c>AssetPool</c> / <c>AssetLease</c> 做同一件事。
/// </summary>
public sealed class TextureCache
{
    private sealed class Entry
    {
        public string Name = string.Empty;
        public Texture2D? Texture;
        public Image? Image;
        public bool KeepImage;
        public int References;

        /// <summary>这条目的像素估算（RGBA8：宽×高×4），贴图与保留的像素各算一份。</summary>
        public long Bytes;
    }

    private readonly Dictionary<string, Entry> _entries = new();

    /// <summary>当前还活着的贴图数。切图后这个数字应该回到基线。</summary>
    public int Count => _entries.Count;

    /// <summary>这些贴图当前占的像素估算（RGBA8，宽×高×4）。手机上这就是显存的大头。</summary>
    public long Bytes
    {
        get
        {
            var total = 0L;
            foreach (var entry in _entries.Values) total += entry.Bytes;
            return total;
        }
    }

    /// <summary>历史最高水位（自检用）：放一轮大招、切几张图之后看这个数，
    /// 它会记住中途冲上去的那一下——打完再读当前值已经降回来了。</summary>
    public long PeakBytes { get; private set; }

    /// <summary>自检用：当前占得最多的前几条（路径、尺寸、估算字节）。</summary>
    public IReadOnlyList<(string Name, int Width, int Height, long Bytes)> Largest(int take)
    {
        var list = new List<(string Name, int Width, int Height, long Bytes)>();
        foreach (var entry in _entries.Values)
            if (entry.Texture is { } texture)
                list.Add((entry.Name, texture.GetWidth(), texture.GetHeight(), entry.Bytes));

        list.Sort((left, right) => right.Bytes.CompareTo(left.Bytes));
        return list.Count <= take ? list : list.GetRange(0, take);
    }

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
        entry.Bytes += (long)image.GetWidth() * image.GetHeight() * 4;
        NotePeak();

        // 只有被明确要过像素的图才留着（那份内存在 Image() 里已经记过账）；
        // 否则建完贴图就把 CPU 侧还掉，省一半内存。
        if (entry.Image is null) image.Dispose();

        return entry.Texture;
    }

    /// <summary>
    /// 按比例缩过的贴图（只给特效条带用）。
    ///
    /// 特效条带是整包里最占显存的一类（单张 16–34 MB），而它们在屏幕上占的像素远小于
    /// 贴图尺寸。缩放版单独缓存（键里带比例），不跟原图抢同一个条目——同一张图可能
    /// 既被特效用、又被别处按原尺寸要。比例 1 直接走原路径。
    /// </summary>
    internal Texture2D Texture(string relative, float scale)
    {
        if (scale >= 0.999f) return Texture(relative);

        var key = ScaledKey(relative, scale);
        var entry = GetOrCreate(key);
        if (entry.Texture is not null) return entry.Texture;

        var image = Decode(relative);
        var width = Math.Max(1, (int)MathF.Round(image.GetWidth() * scale));
        var height = Math.Max(1, (int)MathF.Round(image.GetHeight() * scale));
        image.Resize(width, height, Godot.Image.Interpolation.Lanczos);

        entry.Texture = ImageTexture.CreateFromImage(image);
        entry.Bytes += (long)width * height * 4;
        NotePeak();
        image.Dispose();
        return entry.Texture;
    }

    /// <summary>缩放版的缓存键：同一张图的不同比例各占一条（租约与缓存都按它记账）。</summary>
    internal static string ScaledKey(string relative, float scale) =>
        relative + "@" + scale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    internal Image Image(string relative)
    {
        var entry = GetOrCreate(relative);
        entry.KeepImage = true;
        if (entry.Image is null)
        {
            entry.Image = Decode(relative);
            entry.Bytes += (long)entry.Image.GetWidth() * entry.Image.GetHeight() * 4;
            NotePeak();
        }

        return entry.Image;
    }

    private void NotePeak()
    {
        var current = Bytes;
        if (current > PeakBytes) PeakBytes = current;
    }

    private Entry GetOrCreate(string relative)
    {
        if (_entries.TryGetValue(relative, out var entry)) return entry;

        entry = new Entry { Name = relative };
        _entries[relative] = entry;
        return entry;
    }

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

    /// <summary>按比例缩过的贴图（特效条带用）。租约按缩放后的键记账，释放才对得上。</summary>
    public Texture2D Texture(string relative, float scale)
    {
        if (scale >= 0.999f) return Texture(relative);

        Hold(TextureCache.ScaledKey(relative, scale));
        return _cache.Texture(relative, scale);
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
