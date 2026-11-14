using Godot;

namespace Inotia4.Ui;

/// <summary>
/// 加载页。骨架来自原版 formal-ui-scene 里 <c>ui.loadingState</c> 那块模态层：
/// 全屏底幕、一行说明文字、560 像素宽的金色进度条，可选的「重新加载」与「返回主菜单」按钮。
/// 坐标与配色沿用原版 960×640 设计稿（文字 (480,476)、进度条 (200,531)、
/// 轨道 <c>0xeee2cc</c> 30%、填充 <c>0xe2c88d</c>）。
///
/// <para>
/// <b>观感是本项目表现层自己的主意，原版没有这些：</b>暖色径向底幕（代替纯黑）、标题
/// 「艾诺迪亚」与菱形分隔线、带描边的圆角轨道、填充顶部的高光、条上循环扫过的流光、
/// 右下角百分比。全部用代码画，不依赖任何图片素材。想退回「纯黑 + 一条细线」，
/// 删掉 <see cref="BuildBackdrop"/>、<see cref="BuildOrnament"/>、<see cref="_sheen"/>
/// 与 <see cref="_percent"/> 四处即可，其余逻辑不受影响。
/// </para>
/// </summary>
public sealed partial class LoadingOverlay : Control
{
    /// <summary>轨道外框宽度（原版 560）。</summary>
    private const float TrackWidth = 560f;

    /// <summary>轨道外框高度：原版是 5 像素的裸条，这里加厚到 14 才能装下描边、圆角与高光。</summary>
    private const float TrackHeight = 14f;

    /// <summary>填充与外框之间留的 2 像素，正好是描边的位置。</summary>
    private const float FillInset = 2f;

    private const float FillHeight = TrackHeight - FillInset * 2f;

    /// <summary>进度缓动的跟随速度：越大越跟手（每帧向目标靠拢 1-e^{-k·dt}）。</summary>
    private const float ProgressEaseSharpness = 10f;

    /// <summary>差值小到这个程度就直接落到目标值，免得尾巴上一直算不完。</summary>
    private const float ProgressSnapThreshold = 0.002f;

    /// <summary>收尾淡出时长。原版没有淡出（底幕直接消失），这里是表现层自己的主意。</summary>
    private const float FadeOutSeconds = 0.2f;

    /// <summary>亮出来的淡入时长，同样属于表现层自己的主意。</summary>
    private const float IntroSeconds = 0.28f;

    /// <summary>流光扫过一遍的时长，以及两遍之间停顿多久。</summary>
    private const float GlintSeconds = 1.9f;

    private const float GlintGapSeconds = 0.45f;

    private readonly Label _label;
    private readonly Label _percent;
    private readonly Panel _track;
    private readonly Panel _fill;
    private readonly ColorRect _sheen;
    private readonly ColorRect _gloss;

    /// <summary>960×640 的内容舞台（居中）；底幕不在里面，它铺满全屏。</summary>
    private readonly Control _stage;

    /// <summary>填充右端那道亮边：进度往前走时它跟着走，看起来像有东西在推着条子。</summary>
    private readonly ColorRect _edge;

    /// <summary>收尾淡出用的补间；重复收起时先掐掉上一段，免得两个补间抢同一个 alpha。</summary>
    private Tween? _fade;

    /// <summary>亮出来的淡入补间；切图重新显示时先掐掉，免得和淡出抢 alpha。</summary>
    private Tween? _intro;

    /// <summary>条上流光的循环补间；收起后掐掉，免得在看不见的层上空转。</summary>
    private Tween? _glint;

    /// <summary>写进去的进度（阶段给的档位，例如 0.66）。</summary>
    private float _target;

    /// <summary>真正画出来的进度（缓动后的值）。</summary>
    private float _displayed;

    public LoadingOverlay()
    {
        Name = "Loading";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        // 只在进度还在追目标值时逐帧计算，停下就关掉，免得常驻一个空转的 _Process。
        SetProcess(false);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        AddChild(BuildBackdrop());
        // 内容用的仍是 960×640 的绝对坐标（标题 480、条 200..760），所以整块放进居中的舞台：
        // 手机横向比 3:2 宽时视口会变宽（expand），不居中就会整块贴左。
        // 底幕在舞台外面，仍然是铺满全屏的。
        _stage = new Control { Name = "Stage", MouseFilter = MouseFilterEnum.Ignore };
        DesignStage.Center(_stage);
        AddChild(_stage);

        _stage.AddChild(BuildGlow(new Vector2(620f, 280f), new Vector2(480f, 268f), new Color(0.95f, 0.82f, 0.55f, 0.10f)));
        _stage.AddChild(BuildOrnament());

        // 说明文字上方一道极细的分隔线：把「读内容」和「看进度」这半屏框成一个整体，别让它们浮在空里。
        var rule = new ColorRect
        {
            Position = new Vector2(200f, 442f),
            Size = new Vector2(TrackWidth, 1f),
            Color = new Color(0.78f, 0.65f, 0.40f, 0.15f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _stage.AddChild(rule);

        _label = new Label
        {
            // 说明文字与百分比同一行，压在这条进度条上方：左对齐到轨道起点，右对齐到轨道终点。
            // 原来文字居中、百分比吊在条下方，两个元素谁也不挨着，看着散。
            Position = new Vector2(200f, 458f),
            Size = new Vector2(440f, 26f),
            HorizontalAlignment = HorizontalAlignment.Left,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = string.Empty,
        };
        _label.AddThemeFontSizeOverride("font_size", 17);
        _label.AddThemeColorOverride("font_color", new Color("c9b58b"));
        // 说明文字压在暗底上不该发散：一点深色描边把它从背景里割开。
        _label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.75f));
        _label.AddThemeConstantOverride("outline_size", 4);
        _stage.AddChild(_label);

        _track = BuildBarFrame();
        _stage.AddChild(_track);

        _fill = BuildBarFill();
        _gloss = new ColorRect
        {
            Position = Vector2.Zero,
            Size = new Vector2(0f, 3f),
            Color = new Color(1f, 0.96f, 0.82f, 0.5f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _fill.AddChild(_gloss);
        _edge = new ColorRect
        {
            Position = new Vector2(0f, 0f),
            Size = new Vector2(3f, FillHeight),
            Color = new Color(1f, 0.95f, 0.78f, 0.62f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _fill.AddChild(_edge);
        _sheen = new ColorRect
        {
            Position = new Vector2(-80f, 0f),
            Size = new Vector2(64f, FillHeight),
            Color = new Color(1f, 0.98f, 0.9f, 0.28f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _fill.AddChild(_sheen);
        _track.AddChild(_fill);

        _percent = new Label
        {
            Position = new Vector2(560f, 458f),
            Size = new Vector2(200f, 26f),
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = "0%",
        };
        _percent.AddThemeFontSizeOverride("font_size", 15);
        _percent.AddThemeColorOverride("font_color", new Color("a08a5f"));
        _stage.AddChild(_percent);
    }

    /// <summary>
    /// 底幕：正上方偏一点的位置往外扩散的暖色径向渐变，边缘落回纯黑。
    /// 比一整块 #000 耐看，又不至于抢走进度条的注意力。
    /// </summary>
    private static TextureRect BuildBackdrop()
    {
        var gradient = new Gradient
        {
            Offsets = new[] { 0f, 0.55f, 1f },
            Colors = new[]
            {
                new Color("1b1509"),
                new Color("0a0704"),
                new Color(0f, 0f, 0f),
            },
        };

        var texture = new GradientTexture2D
        {
            Gradient = gradient,
            Width = 480,
            Height = 320,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.40f),
            FillTo = new Vector2(0.5f, 1.18f),
        };

        var rect = new TextureRect
        {
            Texture = texture,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        rect.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        return rect;
    }

    /// <summary>
    /// 一块柔和的椭圆光晕，用来把标题从底幕里托起来。<paramref name="center"/> 是中心点，
    /// 半径按 <paramref name="size"/> 铺开——纯径向渐变，不带图。
    /// </summary>
    private static TextureRect BuildGlow(Vector2 size, Vector2 center, Color tint)
    {
        var gradient = new Gradient
        {
            Offsets = new[] { 0f, 0.45f, 1f },
            Colors = new[]
            {
                tint,
                new Color(tint.R, tint.G, tint.B, tint.A * 0.45f),
                new Color(tint.R, tint.G, tint.B, 0f),
            },
        };

        var texture = new GradientTexture2D
        {
            Gradient = gradient,
            Width = 320,
            Height = 160,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f),
            FillTo = new Vector2(0.5f, 1f),
        };

        var rect = new TextureRect
        {
            Texture = texture,
            Position = center - size * 0.5f,
            Size = size,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        return rect;
    }

    /// <summary>标题与它下面那条带菱形的分隔线。纯装饰。</summary>
    private static Control BuildOrnament()
    {
        var root = new Control { MouseFilter = MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var title = new Label
        {
            Text = "艾诺迪亚",
            Position = new Vector2(0f, 226f),
            Size = new Vector2(960f, 64f),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 46);
        title.AddThemeColorOverride("font_color", new Color("eedcb4"));
        title.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.6f));
        title.AddThemeConstantOverride("shadow_offset_y", 3);
        title.AddThemeConstantOverride("shadow_outline_size", 2);
        root.AddChild(title);

        var gold = new Color(0.80f, 0.67f, 0.42f);
        var left = new ColorRect
        {
            Position = new Vector2(480f - 78f, 302f),
            Size = new Vector2(58f, 1f),
            Color = new Color(gold.R, gold.G, gold.B, 0.42f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(left);

        var right = new ColorRect
        {
            Position = new Vector2(480f + 20f, 302f),
            Size = new Vector2(58f, 1f),
            Color = new Color(gold.R, gold.G, gold.B, 0.42f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(right);

        const float diamond = 7f;
        var mark = new ColorRect
        {
            Position = new Vector2(480f - diamond * 0.5f, 302.5f - diamond * 0.5f),
            Size = new Vector2(diamond, diamond),
            Color = new Color(gold.R, gold.G, gold.B, 0.8f),
            PivotOffset = new Vector2(diamond * 0.5f, diamond * 0.5f),
            Rotation = Mathf.Pi / 4f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(mark);

        return root;
    }

    /// <summary>轨道外框：深底 + 一圈暗金描边 + 圆角。原版只有一条 30% 透明度的裸矩形。</summary>
    private static Panel BuildBarFrame()
    {
        var panel = new Panel
        {
            Position = new Vector2(200f, 492f),
            Size = new Vector2(TrackWidth, TrackHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.04f, 0.02f, 0.92f),
            BorderColor = new Color(0.42f, 0.35f, 0.20f, 0.85f),
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3,
        };
        style.SetBorderWidthAll(1);
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    /// <summary>
    /// 填充条：金色底，顶部的高光与流光是子节点（见构造函数），
    /// 看起来像有厚度的金属而不是一块色块。
    /// <c>ClipContents</c> 让里面的流光只在填充范围内可见——进度只有 10% 时流光不会跑到空轨道上。
    /// </summary>
    private static Panel BuildBarFill()
    {
        var panel = new Panel
        {
            Position = new Vector2(FillInset, FillInset),
            Size = new Vector2(0f, FillHeight),
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };

        var style = new StyleBoxFlat
        {
            BgColor = new Color("e2c88d"),
            // 一圈很淡的金色外发光：条子像嵌在暗底里，而不是贴上去的一块色。
            ShadowColor = new Color(0.89f, 0.78f, 0.55f, 0.28f),
            ShadowSize = 8,
            CornerRadiusTopLeft = 2,
            CornerRadiusTopRight = 2,
            CornerRadiusBottomLeft = 2,
            CornerRadiusBottomRight = 2,
        };
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    /// <summary>显示加载页；<paramref name="progress"/> 是 0..1 的进度（原版 loadingState.progress）。</summary>
    public void Show(string label, float progress = 0f)
    {
        // 还在淡出时又被叫出来（切图、--loadingshot）：先把上一段淡出掐掉，否则刚亮出来又被它藏回去。
        _fade?.Kill();
        _fade = null;
        _intro?.Kill();
        _intro = null;
        _label.Text = label;

        if (!Visible)
        {
            // 刚亮出来时直接落到目标值：开局本来就该是 0.5（原版从半条起），
            // 不该先画一条空轨道再从 0 爬上来。
            _displayed = Mathf.Clamp(progress, 0f, 1f);
            _target = _displayed;
            ApplyFillWidth();
            Visible = true;
            // 亮出来这一下给 0.28 秒淡入，别让整页硬切上来（原版是硬切的，这里属于表现层）。
            Modulate = new Color(1f, 1f, 1f, 0.35f);
            _intro = CreateTween();
            _intro.TweenProperty(this, "modulate:a", 1f, IntroSeconds);
        }
        else
        {
            // 淡出到一半又被叫回来（切图正好撞上淡出）：补间已经掐了，但 alpha 还停在半透明，
            // 不补这一下，整层会一直淡淡地挂着。
            if (Modulate.A < 1f) Modulate = Colors.White;
            SetProgress(progress);
        }

        StartGlint();
    }

    /// <summary>
    /// 把进度定到 <paramref name="progress"/>。这里只写目标值，实际填充宽度由 <see cref="_Process"/>
    /// 逐帧靠拢——原版是每次拿到新档位就直接改矩形宽度，一档一跳。
    /// </summary>
    public void SetProgress(float progress)
    {
        _target = Mathf.Clamp(progress, 0f, 1f);
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        var factor = 1f - Mathf.Exp(-(float)delta * ProgressEaseSharpness);
        _displayed = Mathf.Lerp(_displayed, _target, factor);
        if (Mathf.Abs(_target - _displayed) <= ProgressSnapThreshold) _displayed = _target;

        ApplyFillWidth();
        if (Mathf.IsEqualApprox(_displayed, _target)) SetProcess(false);
    }

    /// <summary>画出来的值还没追上目标：加载那边据此决定要不要多让几帧给它滑完。</summary>
    public bool Settling => !Mathf.IsEqualApprox(_displayed, _target);

    /// <summary>收起指令已下（淡出中，或已经不可见）；自检用它核对「加载结束后确实收了」。</summary>
    public bool Dismissing => _fade is not null || !Visible;

    /// <summary>
    /// 填充宽度按进度走，位置不动（对应原版 <c>v.rect(200,531,560*progress,5,…)</c>）。
    /// 顶部高光的宽度跟着一起变，否则填充短的时候高光会露到轨道外面。
    /// </summary>
    private void ApplyFillWidth()
    {
        var width = InnerWidth * _displayed;
        _fill.Size = new Vector2(width, FillHeight);
        _gloss.Size = new Vector2(width, 3f);
        _edge.Position = new Vector2(Mathf.Max(width - 3f, 0f), 0f);

        _percent.Text = $"{Mathf.RoundToInt(_displayed * 100f)}%";
        _percent.Modulate = new Color(1f, 1f, 1f, _displayed > 0.004f ? 1f : 0f);
    }

    /// <summary>轨道内可填充的宽度（扣掉两侧描边）。</summary>
    private static float InnerWidth => TrackWidth - FillInset * 2f;

    /// <summary>
    /// 流光：一条浅色竖条从轨道左端扫到右端，靠 <see cref="_fill"/> 的裁剪限制在已填充范围内。
    /// 循环补间末尾把位置重置回起点，否则第二轮会从右端原地不动。
    /// </summary>
    private void StartGlint()
    {
        if (_glint is not null) return;

        _glint = CreateTween().SetLoops();
        _glint.TweenProperty(_sheen, "position:x", TrackWidth, GlintSeconds)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
        _glint.TweenCallback(Callable.From(() => _sheen.Position = new Vector2(-80f, 0f)));
        _glint.TweenInterval(GlintGapSeconds);
    }

    /// <summary>当前说明文字；自检用它核对「写进去的那句」确实落到了界面上。</summary>
    public string Label => _label.Text;

    /// <summary>当前进度（由填充宽度反推，是画出来的值）。</summary>
    public float Progress => _fill.Size.X / InnerWidth;

    /// <summary>
    /// 收起加载页：0.2 秒淡出，淡完才真正不可见。
    ///
    /// 淡出期间进度条还在往 1 滑（<see cref="_Process"/> 没停），所以最后那 3% 是画完再消失的，
    /// 不是像以前那样停在 97% 直接闪没。这一层全程忽略鼠标（<see cref="MouseFilterEnum.Ignore"/>），
    /// 淡出时玩家已经能操作角色，不用担心吃输入。
    /// </summary>
    public void HideOverlay()
    {
        _fade?.Kill();
        _intro?.Kill();
        _intro = null;
        Modulate = Colors.White;
        _fade = CreateTween();
        _fade.TweenProperty(this, "modulate:a", 0f, FadeOutSeconds);
        _fade.TweenCallback(Callable.From(CompleteFade));
    }

    /// <summary>跳过淡出、立刻收起。<c>--loadcheck</c> 在同一帧里核对「加载页已收起」，用它结算淡出。</summary>
    public void CompleteFade()
    {
        _fade?.Kill();
        _fade = null;
        _intro?.Kill();
        _intro = null;
        _glint?.Kill();
        _glint = null;
        Visible = false;
        Modulate = Colors.White;
    }
}
