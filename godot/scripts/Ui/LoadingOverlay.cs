using Godot;

namespace Inotia4.Ui;

/// <summary>
/// 加载页：全屏纯黑底幕、标题与菱形分隔饰、一行说明文字与右下百分比、一条 560 像素宽的金色细进度条。
///
/// <para>
/// 布局与主色沿用原版设计稿（说明文字在 (480,476)、进度条在 (200,531)、填充金色 <c>0xe2c88d</c>）。
/// 具体观感——纯黑底、细线轨道、菱形光标——是本项目表现层的设计，原版没有这些；全部用代码画，
/// 不依赖任何图片素材。
/// </para>
/// </summary>
public sealed partial class LoadingOverlay : Control
{
    private const float TrackWidth = 560f;

    private const float TrackHeight = 2f;

    private const float TipSize = 6f;

    private const float TipGlowSize = 12f;

    private const float ProgressEaseSharpness = 10f;

    private const float ProgressSnapThreshold = 0.002f;

    private const float FadeOutSeconds = 0.2f;

    private const float IntroSeconds = 0.28f;

    private const float PulseSeconds = 0.9f;

    private readonly Label _label;
    private readonly Label _percent;
    private readonly Control _bar;
    private readonly ColorRect _fill;
    private readonly ColorRect _tip;
    private readonly ColorRect _tipGlow;

    private readonly Control _stage;

    private Tween? _fade;

    private Tween? _intro;

    private Tween? _pulse;

    private float _target;

    private float _displayed;

    public LoadingOverlay()
    {
        Name = "Loading";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        SetProcess(false);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var backdrop = new ColorRect
        {
            Name = "Backdrop",
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        // 内容用的仍是 960×640 的绝对坐标（标题 480、条 200..760），所以整块放进居中的舞台：
        // 手机横向比 3:2 宽时视口会变宽（expand），不居中就会整块贴左。
        // 底幕在舞台外面，仍然是铺满全屏的。
        _stage = new Control { Name = "Stage", MouseFilter = MouseFilterEnum.Ignore };
        DesignStage.Center(_stage);
        AddChild(_stage);

        _stage.AddChild(BuildOrnament());

        _label = new Label
        {
            Position = new Vector2(200f, 456f),
            Size = new Vector2(440f, 26f),
            HorizontalAlignment = HorizontalAlignment.Left,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = string.Empty,
        };
        _label.AddThemeFontSizeOverride("font_size", 16);
        _label.AddThemeColorOverride("font_color", new Color("cbb789"));
        _stage.AddChild(_label);

        _percent = new Label
        {
            Position = new Vector2(560f, 456f),
            Size = new Vector2(200f, 26f),
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = "0%",
        };
        _percent.AddThemeFontSizeOverride("font_size", 14);
        _percent.AddThemeColorOverride("font_color", new Color("96825b"));
        _stage.AddChild(_percent);

        _bar = new Control
        {
            Name = "Bar",
            Position = new Vector2(200f, 494f),
            Size = new Vector2(TrackWidth, TrackHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _stage.AddChild(_bar);

        _bar.AddChild(new ColorRect
        {
            Name = "Track",
            Position = Vector2.Zero,
            Size = new Vector2(TrackWidth, TrackHeight),
            Color = new Color(0.80f, 0.67f, 0.42f, 0.16f),
            MouseFilter = MouseFilterEnum.Ignore,
        });

        _fill = new ColorRect
        {
            Name = "Fill",
            Position = Vector2.Zero,
            Size = new Vector2(0f, TrackHeight),
            Color = new Color("e2c88d"),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _bar.AddChild(_fill);

        _tipGlow = new ColorRect
        {
            Name = "TipGlow",
            Size = new Vector2(TipGlowSize, TipGlowSize),
            PivotOffset = new Vector2(TipGlowSize * 0.5f, TipGlowSize * 0.5f),
            Rotation = Mathf.Pi / 4f,
            Color = new Color(0.90f, 0.78f, 0.50f, 0.22f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _bar.AddChild(_tipGlow);

        _tip = new ColorRect
        {
            Name = "Tip",
            Size = new Vector2(TipSize, TipSize),
            PivotOffset = new Vector2(TipSize * 0.5f, TipSize * 0.5f),
            Rotation = Mathf.Pi / 4f,
            Color = new Color("f4e6c2"),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _bar.AddChild(_tip);
    }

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
            // 刚亮出来时直接落到目标值：开局本来就该是 0.5（原版从半条起画），
            // 不该先画一条空轨道再从 0 爬上来。
            _displayed = Mathf.Clamp(progress, 0f, 1f);
            _target = _displayed;
            ApplyFillWidth();
            Visible = true;
            Modulate = new Color(1f, 1f, 1f, 0.35f);
            _intro = CreateTween();
            _intro.TweenProperty(this, "modulate:a", 1f, IntroSeconds);
        }
        else
        {
            if (Modulate.A < 1f) Modulate = Colors.White;
            SetProgress(progress);
        }

        StartPulse();
    }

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

    public bool Settling => !Mathf.IsEqualApprox(_displayed, _target);

    /// <summary>收起指令已下（淡出中，或已经不可见）；自检用它核对「加载结束后确实收了」。</summary>
    public bool Dismissing => _fade is not null || !Visible;

    /// <summary>
    /// 填充宽度按进度走（原版是 (200,531) 处一条 560×5 的矩形，宽度随进度缩放）。
    /// 金色细线跟着一起变长，菱形光标压在线头，两根都跟着线头走。
    /// </summary>
    private void ApplyFillWidth()
    {
        var width = TrackWidth * _displayed;
        _fill.Size = new Vector2(width, TrackHeight);
        _tip.Position = new Vector2(width - TipSize * 0.5f, (TrackHeight - TipSize) * 0.5f);
        _tipGlow.Position = new Vector2(width - TipGlowSize * 0.5f, (TrackHeight - TipGlowSize) * 0.5f);

        _percent.Text = $"{Mathf.RoundToInt(_displayed * 100f)}%";
        _percent.Modulate = new Color(1f, 1f, 1f, _displayed > 0.004f ? 1f : 0f);
    }

    /// <summary>
    /// 线头光晕的呼吸：亮度在 0.35 到 1 之间来回，让短暂的加载画面不至于完全静止。
    /// </summary>
    private void StartPulse()
    {
        if (_pulse is not null) return;

        _pulse = CreateTween().SetLoops();
        _pulse.TweenProperty(_tipGlow, "modulate:a", 0.35f, PulseSeconds)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
        _pulse.TweenProperty(_tipGlow, "modulate:a", 1f, PulseSeconds)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
    }

    public string Label => _label.Text;

    public float Progress => _fill.Size.X / TrackWidth;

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

    public void CompleteFade()
    {
        _fade?.Kill();
        _fade = null;
        _intro?.Kill();
        _intro = null;
        _pulse?.Kill();
        _pulse = null;
        Visible = false;
        Modulate = Colors.White;
        _tipGlow.Modulate = Colors.White;
    }
}
