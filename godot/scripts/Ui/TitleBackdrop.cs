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
/// **烟雾的落点照逆向，自转是表现层的处理**（见 §19.8 与 §19.9）：
/// 反汇编里六层只有透明度在变、落点固定（§19.2）；但只做明暗时，叠在本身已经烘着
/// 静态烟的背景图上，画面几乎看不出变化。所以每层贴图绕自身中心慢慢自转——位置不动，
/// 左簇与右簇反向，读起来就是「左右两团烟各自在缓慢旋转」。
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
    /// 六层烟雾各自的落点、贴哪一团、原地自转多快（原版落点逐条对出来的，见 §19.9）。
    ///
    /// 落点是 `0xD7A76` 起那六个绘制块的坐标，基准是 **960×640** 的设计画布：
    /// `r6 = (W−960)/2`、`r7 = (H−640)/2`（`0xD7A00`–`0xD7A22` 现算的，不是猜的）。
    /// 六层分成左右两簇——左边 162～237、右边 730～785，各有上中下三个高度，
    /// 所以画面上看到的就是「左右两团烟」，而不是绕着法阵跑的一圈。
    ///
    /// 贴图：前四层（A–D）是图集 80 的 idx 1，后两层（E、F）是 idx 2。
    /// 这个分配是从 `IMGSYS_GetLoc(0x50, 1/2)` 的两次取值与各块 `mov r3, r8/sb` 读出来的。
    ///
    /// **自转是表现层的处理，不是逆向结论**（§19.9）：反汇编里六层只有 alpha 在变、
    /// 落点固定。只做明暗的话，叠在本来就烘着静态烟的背景图上，画面上几乎看不出变化
    /// —— 所以每层贴图绕自身中心慢慢转，左簇与右簇反向。两只烟的贴图四边 alpha 实测
    /// 最大只有 6/255（等于全透明），转起来不会露出矩形硬边。
    /// 速度单位是度/秒：8～13 度/秒 ≈ 半分钟到一分钟转一圈，看着是云在慢慢打旋。
    /// 最后一列是簇号：0 = 左簇（A／C／E），1 = 右簇（B／D／F），两簇漂移方向相反。
    /// </summary>
    private static readonly (Rect2 Source, Vector2 Position, float DegPerSecond, int Cluster)[] Plumes =
    [
        (SmokeA, new Vector2(237f, 133f), 8.0f, 0),    // A 左上
        (SmokeA, new Vector2(730f, 97f), -9.0f, 1),    // B 右上
        (SmokeA, new Vector2(197f, 470f), 10.0f, 0),   // C 左下
        (SmokeA, new Vector2(750f, 473f), -11.0f, 1),  // D 右下
        (SmokeB, new Vector2(162f, 285f), 12.0f, 0),   // E 左中
        (SmokeB, new Vector2(785f, 285f), -13.0f, 1),  // F 右中
    ];

    /// <summary>
    /// 整簇慢漂移的半径（设计像素）与一圈用时。
    ///
    /// 只让贴图自转时，动得最厉害的是云团外圈，而外圈恰恰是 alpha 渐隐到 0 的地方，
    /// 所以画面上几乎看不出来（实测两帧全屏平均差只有 0.2/255）。给每簇加上整体位移，
    /// 轮廓才会移动，肉眼才读得出「这团烟在慢慢转」。半径 42 相对烟团本身（250×235）
    /// 只有六分之一，烟团仍压在原版落点附近，构图不变。
    /// </summary>
    private const float DriftRadius = 42f;

    private const float DriftSeconds = 24f;

    /// <summary>
    /// 每团烟的缩放呼吸幅度与周期范围：团本身起伏一点，翻涌感比单纯平移明显。
    /// 幅度只有 5%，不会把烟吹大到盖住 logo。
    /// </summary>
    private const float BreatheAmplitude = .05f;

    private const float BreatheSeconds = 17f;

    /// <summary>每层的自转角度（弧度），按度/秒按真实时间推进。</summary>
    private readonly float[] _plumeAngles = new float[Plumes.Length];

    private readonly TitleAnimation _animation = new();
    private TextureLease? _lease;
    private AtlasTexture[] _plumeTextures = [];

    /// <summary>
    /// 每层属于哪一档高度：上（A 左／B 右）、中（E 左／F 右）、下（C 左／D 右）。
    /// 默认那条慢波按档位错相位，一档比一档晚三分之一周期——看上去就是一团烟
    /// 在那一侧由上往下翻（用户描述的「缓慢旋转」）。
    /// </summary>
    private static readonly int[] SlotOf = [0, 0, 2, 2, 1, 1];

    /// <summary>右簇与左簇反相半个周期：两边不会同时最亮。</summary>
    private static readonly bool[] RightSide = [false, true, false, true, false, true];

    /// <summary>一团烟从最暗到最亮再回来要多久（秒）。</summary>
    private const float WaveSeconds = 9f;

    /// <summary>
    /// 反汇编的振荡器是「每个渲染帧推进一格」，速度取决于当年机器的帧率：六层的周期
    /// 是 21～70 格，在 2013 年的中端机上约 1.5～5 秒一轮。`--plumeexact` 用它，
    /// 按 60fps 原速推进会快到像在闪，所以折算成**每秒 8 格**。见 §19.9。
    /// </summary>
    private const float StepsPerSecond = 8f;

    /// <summary>
    /// 烟雾画到画面上时最多盖到多实（1 = 贴着贴图原样盖上去）。
    /// 原版 <c>(100 − 透明度)/100</c> 直接当 alpha；留一点余量，六层撞一起时不压成一片灰。
    /// </summary>
    private const float MaxAlpha = .95f;

    /// <summary>
    /// 烟雾的提亮倍数。两只烟的贴图本身是偏灰的（A 块平均 alpha 只有 26/255、RGB 也很暗），
    /// 直接叠到这张偏亮的背景图上几乎看不出（实测「有烟／无烟」两帧的全屏平均差只有
    /// 1.4/255）。乘上一个大于 1 的系数把它提亮，才像原版画面里那种白烟；
    /// 同时也让自转与漂移看得出来。
    /// </summary>
    private static readonly Color PlumeTint = new(1.55f, 1.55f, 1.6f);

    /// <summary>
    /// 把振荡器的 0..1 映射成一条首尾都是 0、中间是 1 的余弦拱：
    /// 反汇编的曲线到顶直接清零（§19.3），原样画就是每一两秒闪一下；拱形把接缝抹平，
    /// 相位与周期都不变。这是表现层处理，写进 §19.9。
    /// </summary>
    private static float Smooth(float value) =>
        .5f - .5f * Mathf.Cos(Mathf.Tau * Mathf.Clamp(value, 0f, 1f));

    /// <summary>背景整图纹理（1200×640）；见 <see cref="Background"/> 的注释。</summary>
    private ImageTexture? _magicCircle;
    private bool _debugOnce = true;
    private float _seconds;
    private float _stepBudget;

    /// <summary>
    /// 调试用：<c>--plumeexact</c> 改用反汇编那六组振荡器（每层自己的周期与初相位）。
    /// 默认是慢波——六层照反汇编推进的话，A/C 只有 21 格一轮，画面上是快闪不是转动。
    /// </summary>
    private bool _exactOscillators;

    /// <summary>背景整图的尺寸（1200×640）。</summary>
    public Vector2 DesignSize { get; set; } = new(1200, 640);

    /// <summary>
    /// 烟雾落点用的设计画布（960×640）。原版这两组坐标是按「屏幕减去 960×640 再居中」
    /// 算的（见 <see cref="Plumes"/> 的注释），不是 1200 宽的那张背景图。
    /// </summary>
    private static readonly Vector2 LayerCanvas = new(960, 640);

    /// <summary>调试用：<c>--noplumes</c> 关掉烟雾，单独看魔法阵有没有接缝。</summary>
    private bool _plumesEnabled = true;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _plumesEnabled = Array.IndexOf(OS.GetCmdlineUserArgs(), "--noplumes") < 0;
        _exactOscillators = Array.IndexOf(OS.GetCmdlineUserArgs(), "--plumeexact") >= 0;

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
        var step = (float)Math.Min(delta, 0.05);
        _seconds += step;

        // 每层原地自转：位置不动，只有贴图绕自身中心转，所以是一整片云在打旋，
        // 不是云纹被拉扯（上一版让整块贴图沿轨道跑，观感很乱）。
        for (var i = 0; i < _plumeAngles.Length; i++)
            _plumeAngles[i] = (_plumeAngles[i] + Plumes[i].DegPerSecond * step * Mathf.Pi / 180f)
                              % Mathf.Tau;

        if (_exactOscillators)
        {
            _stepBudget += step * StepsPerSecond;
            while (_stepBudget >= 1f)
            {
                _stepBudget -= 1f;
                _animation.Advance();
            }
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

        // 烟雾落点用的基准：原版是 r6 = (W−960)/2、r7 = (H−640)/2，
        // 也就是把 960×640 的设计画布居中，落点再相对它取偏移。
        var layerOrigin = (viewport - LayerCanvas * baseScale) / 2f;

        if (_debugOnce)
        {
            _debugOnce = false;
            GD.Print($"[backdrop] viewport={viewport} baseScale={baseScale:F3}");
        }

        // ── 六层烟雾：固定落点，各自原地自转 + 明灭 ───────────
        // 左簇三团（纵向 133／285／470）、右簇三团（纵向 97／285／473）——原版就是
        // 左右两团烟：每一侧三个高度各自慢慢打旋、轮着亮，看上去就是一团烟在那一侧
        // 缓缓转。位置一律不动，只有贴图绕自身中心转（§19.9）。
        for (var i = 0; i < _plumeTextures.Length; i++)
        {
            if (!_plumesEnabled) break;
            var texture = _plumeTextures[i];
            if (texture is null) continue;

            float alpha;
            if (_exactOscillators)
            {
                // 反汇编那六组：每层自己的周期与初相位，一格一格推。
                alpha = Smooth(_animation.AlphaOf(i)) * MaxAlpha;
            }
            else
            {
                // 默认：同一侧三档错开三分之一周期，右侧再反相半圈，
                // 于是「左边一团往下翻、右边另一团接力」，读起来就是缓慢旋转。
                var phase = SlotOf[i] * Mathf.Tau / 3f + (RightSide[i] ? Mathf.Pi : 0f);
                alpha = (.5f + .5f * Mathf.Sin(Mathf.Tau * _seconds / WaveSeconds - phase)) * MaxAlpha;
            }

            if (alpha <= 0.02f) continue;

            // 整簇慢漂移：同一簇的相位只错开一点点（i * 1.1 弧度），整片像烟在慢慢翻，
            // 而不是整块刚体平移。左右两簇再差半个周期，两边不会同步。
            var driftAngle = Mathf.Tau * _seconds / DriftSeconds
                             + i * 1.1f
                             + (Plumes[i].Cluster == 0 ? 0f : Mathf.Pi);
            var drift = new Vector2(Mathf.Cos(driftAngle), Mathf.Sin(driftAngle)) * DriftRadius;

            // 缩放呼吸：每团自己起伏 5%，相位按索引错开。
            var breathe = 1f + BreatheAmplitude
                * Mathf.Sin(Mathf.Tau * _seconds / BreatheSeconds + i * 1.9f);

            var center = layerOrigin + (Plumes[i].Position + drift) * baseScale;
            var size = Plumes[i].Source.Size * baseScale * breathe;

            // 绕自身中心转：贴图四边 alpha 实测为 0，转起来不会露出矩形硬边。
            DrawSetTransform(center, _plumeAngles[i], Vector2.One);
            DrawTextureRect(texture,
                new Rect2(-size / 2f, size), false,
                new Color(PlumeTint.R, PlumeTint.G, PlumeTint.B, alpha));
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
