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
/// 1. 图集 79 的 idx 0 与图集 80 的 idx 0 并排拼成 1200x640 的魔法阵；
/// 2. 固定元素（logo、副标题等）由 <see cref="TitleScene"/> 自己按设计坐标画；
/// 3. 六层烟雾各画一次图集 80 的 idx 1 / idx 2，alpha 由
///    <see cref="TitleAnimation"/> 逐帧算出（这是原版行为）。
///
/// **旋转是额外加的，不是原版行为**（见 §19.8）：反汇编里标题页整条绘制路径
/// 最终都走 <c>SGL_DrawTexturePartEx</c>(0x6D250)，那段只做裁剪搬运、没有角度；
/// 全库仅有的两处 <c>Rotate</c> 调用都是固定 90° 的转屏逻辑。这里加自转是为了
/// 「云在翻涌」的观感，按用户要求实现，**不要当成逆向结论**。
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
    /// 六层烟雾各自贴哪一团、落点在哪、自转多快（度/秒）。
    /// 落点与原版一致（§19.4 的固定偏移）；**自转速度原版没有，是加的**：
    /// 方向正负交替、速度略有差别，避免六层同步转成一块。
    /// </summary>
    private static readonly (Rect2 Source, Vector2 Offset, float DegPerSecond)[] Plumes =
    [
        (SmokeA, new Vector2(-380, -230), 6.0f),
        (SmokeB, new Vector2(-120, -300), -8.0f),
        (SmokeA, new Vector2(60, -180), 10.0f),
        (SmokeB, new Vector2(-260, 20), -7.0f),
        (SmokeA, new Vector2(120, -60), 9.0f),
        (SmokeB, new Vector2(-40, -420), -11.0f),
    ];

    private readonly TitleAnimation _animation = new();
    private readonly float[] _plumeAngles = new float[Plumes.Length];
    private TextureLease? _lease;
    private AtlasTexture[] _plumeTextures = [];
    private Texture2D? _magicCircleLeft;
    private Texture2D? _magicCircleRight;
    private bool _debugOnce = true;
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
        // 透明度振荡限到 120Hz 以免帧率越高振荡越快；烟雾自转按真实时间推进。
        var step = Math.Min(delta, 0.05);

        _accumulator += step;
        if (_accumulator >= 1.0 / 120.0)
        {
            _accumulator = 0;
            _animation.Advance();
        }

        for (var i = 0; i < _plumeAngles.Length; i++)
            _plumeAngles[i] = (_plumeAngles[i] + Plumes[i].DegPerSecond * (float)step) % 360f;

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
        // 视口尺寸取窗口分辨率，而不是本节点的 Size：这个节点铺满全屏，
        // 但 Godot 的 stretch 模式下 Size 与真实像素不一定一致，用视口最准。
        var viewport = GetViewportRect().Size;

        var halfW = DesignSize.X / 2f;

        // ── 魔法阵：固定不动 ──────────────────────────────────
        // 这里是 1200×640 的一条长画布。绕中心旋转时，四个角本来就没有像素：
        // 转 45° 需要 1.77 倍缩放才能盖满，但那时整圈符文会被裁掉；转 90° 要 1.5 倍，
        // 长边又会竖起来顶出上下。**没有任何缩放能既盖满窗口又保持构图**，
        // 所以这一层不转——原版同样不转（见 SO_REVERSE.md §19.8，「转」是后来加的）。
        // 画面「活起来」交给下面六层软边的烟雾，它们原地自转不会有接缝。
        var baseScale = Math.Max(viewport.X / DesignSize.X, viewport.Y / DesignSize.Y);
        var baseOrigin = (viewport - DesignSize * baseScale) / 2f;
        DrawSetTransform(baseOrigin, 0f, new Vector2(baseScale, baseScale));
        DrawTextureRect(_magicCircleLeft, new Rect2(0, 0, halfW, DesignSize.Y), false);
        DrawTextureRect(_magicCircleRight, new Rect2(halfW, 0, halfW, DesignSize.Y), false);
        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);

        // 烟雾的落点以画布中心为基准。
        var center = viewport / 2f;

        if (_debugOnce)
        {
            _debugOnce = false;
            GD.Print($"[backdrop] viewport={viewport} baseScale={baseScale:F3}");
        }

        // ── 六层烟雾：各自原地自转 ───────────────────────────
        // 每团只在**自己那一点**旋转（绕自身中心），不移动、不缩放。
        // 烟雾是边缘柔化的云团，转起来就是缓慢翻涌，四角永远不会露出底色。
        for (var i = 0; i < _plumeTextures.Length; i++)
        {
            var texture = _plumeTextures[i];
            if (texture is null) continue;

            var alpha = _animation.AlphaOf(i);
            if (alpha <= 0.01f) continue;

            var position = center + Plumes[i].Offset * baseScale;
            var size = Plumes[i].Source.Size * baseScale;

            DrawSetTransform(position, Mathf.DegToRad(_plumeAngles[i]), Vector2.One);
            DrawTextureRect(texture,
                new Rect2(-size / 2f, size), false, new Color(1f, 1f, 1f, alpha));
            DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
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
