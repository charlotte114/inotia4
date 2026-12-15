using Godot;

namespace Inotia4.Ui;

/// <summary>
/// 加载页：全屏纯黑底幕、标题与菱形分隔饰、一行说明文字。
///
/// <para>
/// 开局加载只要一秒上下，不画进度条——报一句「正在读取内容…」再淡出就够了。标题与菱形分隔饰
/// 是本项目表现层的设计，原版没有这些；全部用代码画，不依赖任何图片素材。
/// </para>
/// </summary>
public sealed partial class LoadingOverlay : Control
{
    private const float FadeOutSeconds = 0.2f;

    private const float IntroSeconds = 0.28f;

    private readonly Label _label;

    private readonly Control _stage;

    private Tween? _fade;

    private Tween? _intro;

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

        // 内容用的仍是 960×640 的绝对坐标（标题 480），所以整块放进居中的舞台：
        // 手机横向比 3:2 宽时视口会变宽（expand），不居中就会整块贴左。
        // 底幕在舞台外面，仍然是铺满全屏的。
        _stage = new Control { Name = "Stage", MouseFilter = MouseFilterEnum.Ignore };
        DesignStage.Center(_stage);
        AddChild(_stage);

        _stage.AddChild(BuildOrnament());

        _label = new Label
        {
            Position = new Vector2(200f, 456f),
            Size = new Vector2(560f, 26f),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = string.Empty,
        };
        _label.AddThemeFontSizeOverride("font_size", 16);
        _label.AddThemeColorOverride("font_color", new Color("cbb789"));
        _stage.AddChild(_label);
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

    public void Show(string label)
    {
        // 还在淡出时又被叫出来（--loadingshot）：先把上一段淡出掐掉，否则刚亮出来又被它藏回去。
        _fade?.Kill();
        _fade = null;
        _intro?.Kill();
        _intro = null;
        _label.Text = label;

        if (!Visible)
        {
            Visible = true;
            Modulate = new Color(1f, 1f, 1f, 0.35f);
            _intro = CreateTween();
            _intro.TweenProperty(this, "modulate:a", 1f, IntroSeconds);
        }
        else if (Modulate.A < 1f)
        {
            Modulate = Colors.White;
        }
    }

    public string Label => _label.Text;

    /// <summary>收起指令已下（淡出中，或已经不可见）；自检用它核对「加载结束后确实收了」。</summary>
    public bool Dismissing => _fade is not null || !Visible;

    /// <summary>
    /// 收起加载页：0.2 秒淡出，淡完才真正不可见。这一层全程忽略鼠标
    /// （<see cref="MouseFilterEnum.Ignore"/>），淡出时玩家已经能操作角色，不用担心吃输入。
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
        Visible = false;
        Modulate = Colors.White;
    }
}
