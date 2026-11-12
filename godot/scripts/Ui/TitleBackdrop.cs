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
    /// 六层烟雾各自贴哪一团、落点在哪、自转多快（度/秒）。
    /// 落点与原版一致（§19.4 的固定偏移）；**自转速度原版没有，是加的**：
    /// 方向正负交替、速度略有差别，避免六层同步转成一块。
    ///
    /// 旋转的一条硬约束：**图块的硬边不许落在画面中线附近**。
    /// 烟雾贴图是矩形，四边外圈 alpha 为 0（实测边缘平均 alpha 0.0），
    /// 不转时看不出来；一旋转，那四条「绝对透明」的边就成了一条斜切的硬边界，
    /// 压在画面中间就是一道看得见的缝。第 4 层的左边缘原本落在屏幕 x≈476
    /// （中心 600 − 宽 248/2），正好在中线上——用户看到的「主界面中间一条缝」就是它。
    /// 所以这一层整体右移，把硬边推出中线两侧的安全区。
    /// </summary>
    private static readonly (Rect2 Source, Vector2 Offset, float DegPerSecond)[] Plumes =
    [
        (SmokeA, new Vector2(-380, -230), 6.0f),
        (SmokeB, new Vector2(-120, -300), -8.0f),
        (SmokeA, new Vector2(60, -180), 10.0f),
        (SmokeB, new Vector2(-260, 20), -7.0f),
        // 原来是 120：中心 600、左边缘 476 正好压中线，右移 80 让左边缘退到 556。
        (SmokeA, new Vector2(200, -60), 9.0f),
        (SmokeB, new Vector2(-40, -420), -11.0f),
    ];

    private readonly TitleAnimation _animation = new();
    private readonly float[] _plumeAngles = new float[Plumes.Length];
    private TextureLease? _lease;
    private AtlasTexture[] _plumeTextures = [];

    /// <summary>背景整图纹理（1200×640）；见 <see cref="Background"/> 的注释。</summary>
    private ImageTexture? _magicCircle;
    private bool _debugOnce = true;
    private double _accumulator;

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
        if (_magicCircle is null) return;

        // 原版 §19.4 的布局：
        //   x = 屏幕宽/2 - 300 - scaleW;  y = 屏幕高/2 - 60 - scaleH
        // 魔法阵是**一张 600×640**，居中铺底（§19.5 第 1 步只画图集 79 的 idx 0）。
        //
        // 缩放用 max（cover）而不是 min：这一层是**背景**，要盖满窗口——窗口比例
        // 与 600×640 不一致时宁可裁掉两侧也不留黑边。界面元素仍走 TitleScene 的
        // min 缩放（那份是 1200×640 设计画布）。视口尺寸取窗口分辨率，而不是本节点的
        // Size：这个节点铺满全屏，但 Godot 的 stretch 模式下两者不一定一致。
        var viewport = GetViewportRect().Size;

        // ── 魔法阵：固定不动 ──────────────────────────────────
        // 这一层不转——原版同样不转（见 SO_REVERSE.md §19.8，「转」是后来加的）。
        // 画面「活起来」交给下面六层软边的烟雾，它们原地自转、边是软的，不会有接缝。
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

        // ── 六层烟雾：各自原地自转 ───────────────────────────
        // 每团只在**自己那一点**旋转（绕自身中心），不移动、不缩放。
        // 烟雾是边缘柔化的云团，转起来就是缓慢翻涌，四角永远不会露出底色。
        for (var i = 0; i < _plumeTextures.Length; i++)
        {
            if (!_plumesEnabled) break;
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
