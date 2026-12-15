using System.Threading.Tasks;
using Godot;

namespace Inotia4.Ui;

/// <summary>
/// 换图转场：先压黑旧画面，在地名卡上写出去处，再淡出露出新地图。
/// 取代以前切图时闪一下的加载进度条（切图不读盘，那条进度是假的）。
///
/// <para>
/// 原来的进度条只留给开局加载：开局真的在分帧读内容、搭场景，需要进度；
/// 地图之间切换只是把已经读过的地图重新摆出来，报地名比画一条假进度更像旅行。
/// </para>
/// </summary>
public sealed partial class MapTransitionOverlay : Control
{
    public const float CoverSeconds = 0.14f;

    public const float CardInSeconds = 0.18f;

    public const float HoldSeconds = 0.34f;

    public const float FadeOutSeconds = 0.28f;

    private const int TitleFontSize = 42;

    private const int TitleMinFontSize = 20;

    private const float TitleMaxWidth = 780f;

    private const float TitleRestY = 272f;

    private const float TitleStartOffset = 12f;

    private readonly Control _stage;
    private readonly Label _caption;
    private readonly Label _title;
    private readonly Control _ornament;

    private Tween? _tween;

    public MapTransitionOverlay()
    {
        Name = "MapTransition";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        SetProcess(false);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        AddChild(BuildBackdrop());

        // 960×640 的设计坐标，居中舞台；底幕在舞台外，铺满真正的视口。
        _stage = new Control { Name = "Stage", MouseFilter = MouseFilterEnum.Ignore };
        DesignStage.Center(_stage);
        AddChild(_stage);

        _stage.AddChild(BuildGlow(new Vector2(760f, 380f), new Vector2(480f, 282f),
            new Color(0.90f, 0.72f, 0.42f, 0.09f)));

        _caption = new Label
        {
            Position = new Vector2(0f, 238f),
            Size = new Vector2(960f, 24f),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = "前　往",
        };
        _caption.AddThemeFontSizeOverride("font_size", 15);
        _caption.AddThemeColorOverride("font_color", new Color("a48c60"));
        _caption.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.7f));
        _caption.AddThemeConstantOverride("outline_size", 3);
        _stage.AddChild(_caption);

        _title = new Label
        {
            Position = new Vector2(0f, TitleRestY),
            Size = new Vector2(960f, 68f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = string.Empty,
        };
        _title.AddThemeFontSizeOverride("font_size", TitleFontSize);
        _title.AddThemeColorOverride("font_color", new Color("f0dfb8"));
        _title.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.65f));
        _title.AddThemeConstantOverride("shadow_offset_y", 3);
        _title.AddThemeConstantOverride("shadow_outline_size", 2);
        _stage.AddChild(_title);

        _ornament = BuildOrnament();
        _stage.AddChild(_ornament);
    }

    /// <summary>当前压在画面上的目的地名（自检用）。</summary>
    public string Title => _title.Text;

    public bool Active => Visible;

    /// <summary>地名上方的小字：平时是「前　往」，读档时换成「读取存档」。</summary>
    public void SetCaption(string caption) => _caption.Text = caption;

    /// <summary>
    /// 第 1 段：把画面压到全黑。压满之后才该换图，玩家不会看到地图瞬间跳变的毛边。
    /// </summary>
    public async Task CoverAsync(string destinationName)
    {
        KillTween();
        FitTitle(destinationName);
        ResetCard();
        Visible = true;
        Modulate = new Color(1f, 1f, 1f, 0f);

        var tween = CreateTween();
        _tween = tween;
        tween.TweenProperty(this, "modulate:a", 1f, CoverSeconds)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        await ToSignal(tween, Tween.SignalName.Finished);
        if (ReferenceEquals(_tween, tween)) _tween = null;
    }

    /// <summary>
    /// 第 2 段：新地图已经换好，在地名卡上亮出去处，停一下再把整块幕布淡掉。
    /// </summary>
    public async Task RevealAsync()
    {
        var tween = CreateTween();
        _tween = tween;
        tween.TweenProperty(_caption, "modulate:a", 1f, CardInSeconds);
        tween.Parallel().TweenProperty(_title, "modulate:a", 1f, CardInSeconds)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        tween.Parallel().TweenProperty(_title, "position:y", TitleRestY, CardInSeconds)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        tween.Parallel().TweenProperty(_ornament, "modulate:a", 1f, CardInSeconds);
        tween.Parallel().TweenProperty(_ornament, "scale", Vector2.One, CardInSeconds + 0.05f)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        tween.TweenInterval(HoldSeconds);
        tween.TweenProperty(this, "modulate:a", 0f, FadeOutSeconds)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.In);
        await ToSignal(tween, Tween.SignalName.Finished);
        if (ReferenceEquals(_tween, tween)) _tween = null;
        Complete();
    }

    /// <summary>直接摆好一张地名卡（<c>--transitionshot</c> 截图用，不做动画）。</summary>
    public void Preview(string destinationName)
    {
        KillTween();
        FitTitle(destinationName);
        _caption.Modulate = Colors.White;
        _title.Modulate = Colors.White;
        _title.Position = new Vector2(0f, TitleRestY);
        _ornament.Modulate = Colors.White;
        _ornament.Scale = Vector2.One;
        Visible = true;
        Modulate = Colors.White;
    }

    public void HideImmediate()
    {
        KillTween();
        Complete();
    }

    private void ResetCard()
    {
        _caption.Modulate = new Color(1f, 1f, 1f, 0f);
        _title.Modulate = new Color(1f, 1f, 1f, 0f);
        _title.Position = new Vector2(0f, TitleRestY + TitleStartOffset);
        _ornament.Modulate = new Color(1f, 1f, 1f, 0f);
        _ornament.PivotOffset = Vector2.Zero;
        _ornament.Scale = new Vector2(0.25f, 1f);
    }

    /// <summary>地名长短不一（最长的有十来个字），放不下就缩字号，别让字挤出画面。</summary>
    private void FitTitle(string destinationName)
    {
        _title.Text = destinationName;
        var font = _title.GetThemeFont("font");
        var measured = font.GetStringSize(destinationName, HorizontalAlignment.Left, -1f, TitleFontSize).X;
        var size = measured > TitleMaxWidth
            ? Mathf.Clamp((int)Mathf.Floor(TitleFontSize * TitleMaxWidth / measured), TitleMinFontSize, TitleFontSize)
            : TitleFontSize;
        _title.AddThemeFontSizeOverride("font_size", size);
    }

    private void KillTween()
    {
        _tween?.Kill();
        _tween = null;
    }

    private void Complete()
    {
        Visible = false;
        Modulate = Colors.White;
        ResetCard();
    }

    /// <summary>底幕：纯不透明，中心带一点暖色光晕，边缘落回近黑。</summary>
    private static TextureRect BuildBackdrop()
    {
        var gradient = new Gradient
        {
            Offsets = new[] { 0f, 0.5f, 1f },
            Colors = new[]
            {
                new Color("221a0e"),
                new Color("0c0906"),
                new Color("030303"),
            },
        };

        var texture = new GradientTexture2D
        {
            Gradient = gradient,
            Width = 480,
            Height = 320,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.42f),
            FillTo = new Vector2(0.5f, 1.05f),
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

        return new TextureRect
        {
            Texture = texture,
            Position = center - size * 0.5f,
            Size = size,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
    }

    /// <summary>地名下的金线＋菱形分隔饰：左右各一段细线，中间一枚菱形。</summary>
    private static Control BuildOrnament()
    {
        var root = new Control
        {
            Position = new Vector2(480f, 360f),
            PivotOffset = Vector2.Zero,
            MouseFilter = MouseFilterEnum.Ignore,
        };

        var gold = new Color(0.80f, 0.67f, 0.42f);

        var left = new ColorRect
        {
            Position = new Vector2(-82f, -0.5f),
            Size = new Vector2(62f, 1f),
            Color = new Color(gold.R, gold.G, gold.B, 0.45f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(left);

        var right = new ColorRect
        {
            Position = new Vector2(20f, -0.5f),
            Size = new Vector2(62f, 1f),
            Color = new Color(gold.R, gold.G, gold.B, 0.45f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(right);

        const float diamond = 8f;
        var mark = new ColorRect
        {
            Position = new Vector2(-diamond * 0.5f, -diamond * 0.5f),
            Size = new Vector2(diamond, diamond),
            Color = new Color(gold.R, gold.G, gold.B, 0.92f),
            PivotOffset = new Vector2(diamond * 0.5f, diamond * 0.5f),
            Rotation = Mathf.Pi / 4f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(mark);

        return root;
    }
}
