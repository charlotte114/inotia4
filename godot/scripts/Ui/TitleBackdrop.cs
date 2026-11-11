using System;
using Godot;
using Inotia4.Application;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

/// <summary>
/// 标题页的动态背景（原版 <c>STATE_ProcessTitle</c> 那套叠层，见
/// <c>inotia4/docs/SO_REVERSE.md</c> §19）。
///
/// 原版的画法是「两张 1024x1024 图集 + 六层各自振荡的烟雾」，不是一张静态图：
///
/// 1. 图集 79 的 idx 0 铺底（魔法阵）；
/// 2. 固定元素（logo、副标题等）由 <see cref="TitleScene"/> 自己按设计坐标画；
/// 3. 六层烟雾各画一次图集 80 的 idx 1 / idx 2，alpha 由
///    <see cref="TitleAnimation"/> 逐帧算出。
///
/// 这里只负责第 1 步和第 3 步——第 2 步是界面元素，仍留在 <see cref="TitleScene"/>。
/// </summary>
public partial class TitleBackdrop : Control
{
    private const string AtlasOne = "assets/ui/title-menu/anim/atlas-01.png";
    private const string AtlasTwo = "assets/ui/title-menu/anim/atlas-02.png";

    /// <summary>
    /// 魔法阵被切在两张图集里：图集 79 的 idx 0 是**左半**，图集 80 的 idx 0 是**右半**，
    /// 各 600×640，并排放正好 1200×640（就是标题页的设计宽度）。
    /// 见 <c>inotia4/docs/SO_REVERSE.md</c> §19.1。
    /// </summary>
    private static readonly Rect2 MagicCircleHalf = new(2, 2, 600, 640);

    /// <summary>图集 80 的两团烟雾（§19.1 的 idx 1 与 idx 2）。</summary>
    private static readonly Rect2 SmokeA = new(2, 645, 248, 234);
    private static readonly Rect2 SmokeB = new(253, 645, 304, 235);

    /// <summary>
    /// 六层烟雾各自贴哪一团、落点在哪。原版这层的偏移写在 <c>0xD7A76</c> 一带的
    /// <c>add.w</c> 里，逐层常量直接照抄（§19.4 与 §19.7 已注明对不齐的部分）。
    /// </summary>
    private static readonly (Rect2 Source, Vector2 Offset)[] Plumes =
    [
        (SmokeA, new Vector2(-380, -230)),
        (SmokeB, new Vector2(-120, -300)),
        (SmokeA, new Vector2(60, -180)),
        (SmokeB, new Vector2(-260, 20)),
        (SmokeA, new Vector2(120, -60)),
        (SmokeB, new Vector2(-40, -420)),
    ];

    private readonly TitleAnimation _animation = new();
    private TextureLease? _lease;
    private AtlasTexture[] _plumeTextures = [];
    private Texture2D? _magicCircleLeft;
    private Texture2D? _magicCircleRight;
    private double _accumulator;

    /// <summary>设计画布尺寸（原版 960×640 基准，这里沿用标题页的 1200×640）。</summary>
    public Vector2 DesignSize { get; set; } = new(1200, 640);

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _lease = new TextureCache().Lease();
        var atlas1 = _lease.Texture(AtlasOne);
        var atlas2 = _lease.Texture(AtlasTwo);

        _magicCircleLeft = Slice(atlas1, MagicCircleHalf);
        _magicCircleRight = Slice(atlas2, MagicCircleHalf);
        _plumeTextures = new AtlasTexture[Plumes.Length];
        for (var i = 0; i < Plumes.Length; i++) _plumeTextures[i] = Slice(atlas2, Plumes[i].Source);

        QueueRedraw();
    }

    public override void _ExitTree()
    {
        _lease?.Dispose();
        _lease = null;
    }

    public override void _Process(double delta)
    {
        // 原版每个渲染帧推进一次（不是按固定 60 帧），这里跟渲染帧走。
        _accumulator += delta;
        if (_accumulator < 1.0 / 120.0) return;
        _accumulator = 0;

        _animation.Advance();
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_magicCircleLeft is null || _magicCircleRight is null) return;

        // 原版 §19.4 的布局：
        //   x = 屏幕宽/2 - 300 - scaleW;  y = 屏幕高/2 - 60 - scaleH
        // 魔法阵由两张 600x640 的半个拼成 1200x640，正好铺满设计画布。
        //
        // 缩放用 max（cover）而不是 min：这一层是**背景**，要盖满窗口——原版这里
        // 也走整屏铺底，窗口比例与 1200x640 不一致时宁可裁掉两侧也不留黑边。
        // 界面元素仍走 TitleScene 的 min 缩放（那份是 1200x640 设计画布）。
        var scale = Math.Max(Size.X / DesignSize.X, Size.Y / DesignSize.Y);
        var origin = (Size - DesignSize * scale) / 2f;
        var half = MagicCircleHalf.Size * scale;
        DrawTextureRect(_magicCircleLeft, new Rect2(origin, half), false);
        DrawTextureRect(_magicCircleRight, new Rect2(origin + new Vector2(half.X, 0), half), false);

        // 六层烟雾：每层按自己的 alpha 叠上去，落点相对设计画布中心。
        var center = origin + DesignSize * scale / 2f;
        for (var i = 0; i < _plumeTextures.Length; i++)
        {
            var texture = _plumeTextures[i];
            if (texture is null) continue;

            var alpha = _animation.AlphaOf(i);
            if (alpha <= 0.01f) continue;

            var offset = Plumes[i].Offset * scale;
            var size = Plumes[i].Source.Size * scale;
            var position = center + offset - size / 2f;
            DrawTextureRect(texture, new Rect2(position, size), false, new Color(1f, 1f, 1f, alpha));
        }
    }

    /// <summary>把图集里的一块切成独立纹理；越界就退回整张图，不让一张坏表把画面整个吞掉。</summary>
    private static AtlasTexture Slice(Texture2D? atlas, Rect2 region)
    {
        if (atlas is null) return null!;

        var size = atlas.GetSize();
        var clipped = region.Intersection(new Rect2(Vector2.Zero, size));
        if (clipped.Size.X <= 0 || clipped.Size.Y <= 0) clipped = new Rect2(Vector2.Zero, size);

        return new AtlasTexture { Atlas = atlas, Region = clipped };
    }
}
