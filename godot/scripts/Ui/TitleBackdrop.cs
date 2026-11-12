using System;
using Godot;
using Inotia4.Application;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

/// <summary>
/// 标题页的动态背景（原版 <c>STATE_ProcessTitle</c> 那套叠层，见
/// <c>inotia4/docs/SO_REVERSE.md</c> §19）。
///
/// 原版的画法是「两层 1024×1024 图集 + 六层各自振荡的烟雾」：
///
/// 1. 图集 79 的 idx 0 与图集 80 的 idx 0 拼成 1200×640 的魔法阵（合成图已在项目里，
///    见 <see cref="Background"/>）；
/// 2. 固定元素（logo、副标题、按钮）由 <see cref="TitleScene"/> 自己按设计坐标画；
/// 3. 六层烟雾各画一次图集 80 的 idx 1 / idx 2，透明度由
///    <see cref="TitleAnimation"/> 逐帧算出（这是原版行为）。
///
/// **烟雾绕法阵缓慢环游，是表现层的处理，不是逆向结论**（见 §19.8 与 §19.9）：
/// 反汇编里六层只有透明度在变、落点是固定的；但只做明暗变化时，观感是「几团灰斑
/// 原地闪」，不像烟。这里让六层沿法阵中心各走各的慢圆轨道——位置连续变化、贴图本身
/// 不旋转，所以不会出现矩形硬边扫过画面，也不会像自转那样把云的纹理拧起来。
/// </summary>
public partial class TitleBackdrop : Control
{
    private const string AtlasTwo = "assets/ui/title-menu/anim/atlas-02.png";

    /// <summary>
    /// 整张标题背景：**1200×640 一张图**，本来就含完整魔法阵与烟雾
    /// （`public/assets/ui/title-menu/background.png`，参照原型也是这一张铺底）。
    ///
    /// 这里以前把图集 79 与图集 80 各切 600×640 拼成 1200 宽，那是错的：
    /// 两张图集里那两块本来就是**同一张图的不同拷贝**（左半 x=601 与右半 x=2 的
    /// 逐行平均色差只有 3.79，等于同一列画了两遍），拼起来在屏幕中线浮出一条竖缝。
    /// 而项目里早就有一张现成的 1200×640 整图，直接铺它即可。
    /// </summary>
    private const string Background = "assets/ui/title-menu/background.png";

    /// <summary>图集 80 的两团烟雾（§19.1 的 idx 1 与 idx 2）。</summary>
    private static readonly Rect2 SmokeA = new(2, 645, 248, 234);
    private static readonly Rect2 SmokeB = new(253, 645, 304, 235);

    /// <summary>
    /// 六层烟雾各自贴哪一团、从法阵中心的哪个角度出发、离中心多远、多久绕一圈、
    /// 画成多大（相对贴图原尺寸）。
    ///
    /// 角度按 60 度均分、半径 150～260、转速 5～8 度/秒且方向交替：
    /// 六个相位错开后，任何时刻都有两三层在动、其余在淡，看上去就是烟在慢慢翻涌。
    /// 原版每层的精确落点没逐条对齐（§19.7），这里是按构图均分，不是抄来的常量。
    /// </summary>
    private static readonly (Rect2 Source, float Angle, float Radius, float CycleSeconds, float Scale)[]
        Plumes =
    [
        (SmokeB, -20f, 250f, 62f, 1.15f),
        (SmokeA, 40f, 215f, 51f, 1.05f),
        (SmokeB, 100f, 275f, 71f, 1.25f),
        (SmokeA, 160f, 230f, 57f, 1.10f),
        (SmokeB, 220f, 205f, 47f, 1.00f),
        (SmokeA, 285f, 285f, 66f, 1.20f),
    ];

    private readonly TitleAnimation _animation = new();
    private readonly float[] _plumeAngles = new float[Plumes.Length];
    private TextureLease? _lease;
    private AtlasTexture[] _plumeTextures = [];

    /// <summary>
    /// 烟雾画到画面上时最多盖到多实（1 = 贴着贴图原样盖上去）。
    /// 六层同时接近满值时会把法阵压成一片灰；压到 0.85 还看得出层次，也不糊画面。
    /// </summary>
    private const float MaxAlpha = .85f;

    /// <summary>
    /// 把振荡器的 0..1 映射成一条首尾都是 0、中间是 1 的余弦拱：
    /// 反汇编的曲线到顶直接清零（§19.3），原样画就是闪烁；拱形把接缝抹平。
    /// </summary>
    private static float Smooth(float value) =>
        .5f - .5f * Mathf.Cos(Mathf.Tau * Mathf.Clamp(value, 0f, 1f));

    /// <summary>背景整图纹理（1200×640）；见 <see cref="Background"/> 的注释。</summary>
    private ImageTexture? _magicCircle;
    private bool _debugOnce = true;
    private double _accumulator;
    private float _orbitSeconds;

    /// <summary>设计画布尺寸：背景整图就是 1200×640。</summary>
    public Vector2 DesignSize { get; set; } = new(1200, 640);

    /// <summary>调试用：<c>--noplumes</c> 关掉烟雾，单独看魔法阵有没有接缝。</summary>
    private bool _plumesEnabled = true;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _plumesEnabled = Array.IndexOf(OS.GetCmdlineUserArgs(), "--noplumes") < 0;

        _lease = new TextureCache().Lease();
        // 背景是一张 1200×640 整图（魔法阵与烟雾都已烘在里面），不再是两张图集的拼接。
        var background = _lease.Texture(Background);
        _magicCircle = SliceToImage(background, new Rect2(0, 0, 1200, 640));

        // 六层烟雾仍从图集 80 上取（那是「动」的部分；背景图是静态底）。
        var atlas2 = _lease.Texture(AtlasTwo);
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
        // 透明度振荡限到 120Hz 以免帧率越高振荡越快；环游速度按真实时间推进。
        var step = Math.Min(delta, 0.05);

        _accumulator += step;
        if (_accumulator >= 1.0 / 120.0)
        {
            _accumulator = 0;
            _animation.Advance();
        }

        _orbitSeconds += (float)step;

        for (var i = 0; i < _plumeAngles.Length; i++)
        {
            // 正负交替：一三五顺着走、二四六逆着走，六层不会渐渐挤成一团。
            var direction = i % 2 == 0 ? 1f : -1f;
            _plumeAngles[i] = (Plumes[i].Angle
                               + direction * 360f * _orbitSeconds / Plumes[i].CycleSeconds) % 360f;
        }

        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_magicCircle is null) return;

        // 原版 §19.4 的布局：
        //   x = 屏幕宽/2 - 300 - scaleW;  y = 屏幕高/2 - 60 - scaleH
        // 魔法阵是**一张 600×640**，居中铺底（§19.5 第 1 步只画图集 79 的 idx 0）。
        //
        // 缩放用 max（cover）而不是 min：这一层是**背景**，要盖满窗口——窗口比例
        // 与 1200×640 不一致时宁可裁掉两侧也不留黑边。界面元素仍走 TitleScene 的
        // min 缩放（那份是 1200×640 设计画布）。视口尺寸取窗口分辨率，而不是本节点的
        // Size：这个节点铺满全屏，但 Godot 的 stretch 模式下两者不一定一致。
        var viewport = GetViewportRect().Size;

        // ── 魔法阵：固定不动 ──────────────────────────────────
        // 这一层不转——原版同样不转（见 SO_REVERSE.md §19.8）。
        var baseScale = Math.Max(viewport.X / DesignSize.X, viewport.Y / DesignSize.Y);
        var baseOrigin = (viewport - DesignSize * baseScale) / 2f;
        DrawSetTransform(baseOrigin, 0f, new Vector2(baseScale, baseScale));
        // 一张一次画完（以前错误地拼了左右两半，接缝那一列内容重复，中间留出一条竖缝）。
        DrawTextureRect(_magicCircle, new Rect2(Vector2.Zero, DesignSize), false);
        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);

        // 烟雾的落点以画布中心为基准。
        var center = viewport / 2f;

        if (_debugOnce)
        {
            _debugOnce = false;
            GD.Print($"[backdrop] viewport={viewport} baseScale={baseScale:F3}");
        }

        // ── 六层烟雾：沿各自的慢轨道环游法阵 ─────────────────
        // 只移动位置、不旋转贴图：烟雾边缘是柔的，平移看不出边界；旋转才会把云的
        // 纹理拧起来（那是上一版被否掉的做法，见 §19.8 末尾）。
        for (var i = 0; i < _plumeTextures.Length; i++)
        {
            if (!_plumesEnabled) break;
            var texture = _plumeTextures[i];
            if (texture is null) continue;

            // 透明度进画面时再走一道平滑：反汇编那条曲线到顶是「直接清零重爬」
            // （§19.3），照抄就是每隔半秒到一秒闪一下。这里把它映射成一条首尾相接的
            // 余弦拱（0 → 1 → 0），值连续、没有跳变，观感才是烟在慢慢翻涌。
            var alpha = Smooth(_animation.AlphaOf(i)) * MaxAlpha;
            if (alpha <= 0.01f) continue;

            var radians = Mathf.DegToRad(_plumeAngles[i]);
            var position = center + new Vector2(Mathf.Cos(radians), Mathf.Sin(radians))
                * Plumes[i].Radius * baseScale;
            var size = Plumes[i].Source.Size * baseScale * Plumes[i].Scale;

            DrawTextureRect(texture,
                new Rect2(position - size / 2f, size), false, new Color(1f, 1f, 1f, alpha));
        }
    }

    /// <summary>
    /// 从图集里切出一块并做成独立纹理（魔法阵用它，避免每帧从整张 1024×1024 图集采样）。
    /// 越界就退回整张图，不让一张坏表把画面整个吞掉。
    /// </summary>
    private static ImageTexture? SliceToImage(Texture2D? atlas, Rect2 region)
    {
        if (atlas is null) return null;

        var image = atlas.GetImage();
        if (image is null) return null;
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);

        var clipped = region.Intersection(new Rect2(Vector2.Zero, atlas.GetSize()));
        if (clipped.Size.X <= 0 || clipped.Size.Y <= 0)
            clipped = new Rect2(Vector2.Zero, atlas.GetSize());

        var part = image.GetRegion(new Rect2I(
            (int)clipped.Position.X, (int)clipped.Position.Y,
            (int)clipped.Size.X, (int)clipped.Size.Y));
        var texture = ImageTexture.CreateFromImage(part);
        part.Dispose();
        return texture;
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
