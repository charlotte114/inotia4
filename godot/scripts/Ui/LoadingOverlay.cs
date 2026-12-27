using System.Threading.Tasks;
using Godot;

namespace Inotia4.Ui;

/// <summary>
/// 标题页读档沿用选档页的王城远景，其他入口仍使用简洁的开局加载页。
/// </summary>
public sealed partial class LoadingOverlay : Control
{
    private const float FadeOutSeconds = 0.2f;

    private const float IntroSeconds = 0.28f;

    private readonly Label _label;

    private readonly Control _stage;
    private readonly ColorRect _backdrop;
    private readonly Control _ornament;
    private TextureRect? _landscape;
    private Control? _horizon;
    private int _stepCount;
    private const int SaveStageCount = 6;
    internal bool SaveStepsComplete => _landscape is { Visible: true } && _stepCount == SaveStageCount;

    private Tween? _fade;

    private Tween? _intro;

    public LoadingOverlay()
    {
        Name = "Loading";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        SetProcess(false);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _backdrop = new ColorRect
        {
            Name = "Backdrop",
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_backdrop);

        // 内容用的仍是 960×640 的绝对坐标（标题 480），所以整块放进居中的舞台：
        // 手机横向比 3:2 宽时视口会变宽（expand），不居中就会整块贴左。
        // 底幕在舞台外面，仍然是铺满全屏的。
        _stage = new Control { Name = "Stage", MouseFilter = MouseFilterEnum.Ignore };
        DesignStage.Center(_stage);
        AddChild(_stage);

        _ornament = BuildOrnament();
        _stage.AddChild(_ornament);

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

    internal async Task IntroduceSave(SaveArrival arrival)
    {
        _intro?.Kill();
        _ornament.Hide();
        _backdrop.Color = Colors.Transparent;
        Modulate = Colors.White;
        _landscape = SaveArrival.CreateLandscape(arrival.Art, menu: false);
        _backdrop.AddChild(_landscape);

        var title = new Label
        {
            Text = arrival.Summary.MapName, Position = new Vector2(80, 443), Size = new Vector2(800, 66),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _stage.AddChild(title);
        var font = new FontVariation { BaseFont = title.GetThemeFont("font"), SpacingGlyph = 6 };
        title.AddThemeFontOverride("font", font);
        var width = font.GetStringSize(title.Text, HorizontalAlignment.Left, -1, 44).X;
        title.AddThemeFontSizeOverride("font_size", width > 760 ? Mathf.Max(1, Mathf.FloorToInt(44 * 760 / width)) : 44);
        title.AddThemeColorOverride("font_color", new Color("#fff1d2"));
        title.AddThemeColorOverride("font_shadow_color", new Color("#0a0d18"));
        title.AddThemeConstantOverride("shadow_offset_y", 3);
        title.AddThemeConstantOverride("shadow_outline_size", 3);

        _horizon = SaveArrival.CreateHorizon();
        _backdrop.AddChild(_horizon);
        var crest = new Control { Position = new Vector2(480, 538), MouseFilter = MouseFilterEnum.Ignore };
        _stage.AddChild(crest);
        crest.Draw += () => DrawCrest(crest);
        _label.Position = new Vector2(200, 572);
        _label.Text = arrival.Caption;
        _label.AddThemeColorOverride("font_color", new Color("#e9cd9a"));
        _label.AddThemeFontSizeOverride("font_size", 18);
        _stage.Modulate = Colors.Transparent;
        var tween = _intro = CreateTween().SetParallel();
        tween.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(_stage, "modulate:a", 1f, .30f);
        tween.TweenProperty(title, "position:y", 443f, .45f).From(468f);
        tween.TweenProperty(crest, "scale", Vector2.One, .32f).From(new Vector2(.3f,.6f));
        tween.TweenProperty(_horizon.Material, "shader_parameter/opening", 1f, .43f)
            .SetDelay(.06f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        await ToSignal(tween, Tween.SignalName.Finished);
        _intro = null;
    }

    // 以宝石为中轴画两侧的羽翼，每层羽片分开放置暗边、金面和亮脊。
    private static void DrawCrest(Control crest)
    {
        var shadow = new Color("#27152a");
        var bronze = new Color("#915227");
        var gold = new Color("#edac46");
        var shine = new Color("#fff4b2");
        foreach (var sign in new[] { -1, 1 })
        {
            Vector2 P(float x, float y) => new(sign*x,y);
            for (var i = 2; i >= 0; --i)
            {
                int y = i * 9 - 12, tip = 88 - i * 16;
                crest.DrawColoredPolygon([P(8,y+2),P(34,y-3),P(tip+5,y-11),P(tip-9,y+1),
                    P(31,y+11),P(14,y+12)],shadow);
                crest.DrawColoredPolygon([P(12,y+4),P(34,y-1),P(tip,y-8),P(tip-10,y),
                    P(30,y+9),P(14,y+10)],bronze);
                crest.DrawColoredPolygon([P(12,y+4),P(34,y-1),P(tip,y-8),P(34,y+4),P(14,y+8)],gold);
                crest.DrawLine(P(19,y+3),P(tip-2,y-8),shine,2);
            }
            crest.DrawColoredPolygon([P(0,-29),P(12,-12),P(27,0),P(12,13),P(0,31)],shadow);
            crest.DrawColoredPolygon([P(0,-25),P(10,-10),P(23,0),P(10,11),P(0,27)],sign < 0 ? gold : bronze);
            crest.DrawColoredPolygon([P(0,-25),P(10,-10),P(23,0),P(0,-7)],sign < 0 ? shine : gold);
            crest.DrawColoredPolygon([P(0,-18),P(15,0),P(0,18)],shadow);
            crest.DrawColoredPolygon([P(0,-14),P(11,0),P(0,14)],new Color(sign < 0 ? "#ee2536" : "#8e0a29"));
            crest.DrawColoredPolygon([P(0,0),P(11,0),P(0,-14)],new Color(sign < 0 ? "#ff8662" : "#ea1d32"));
        }
        crest.DrawRect(new Rect2(-4,-5,4,4), Colors.White);
    }

    public void Show(string label, int stage = 0)
    {
        // 还在淡出时又被叫出来（--loadingshot）：先把上一段淡出掐掉，否则刚亮出来又被它藏回去。
        _fade?.Kill();
        _fade = null;
        _intro?.Kill();
        _intro = null;
        _label.Text = label;
        if (_horizon is not null)
        {
            _stepCount = stage;
            _horizon.Material.Set("shader_parameter/progress", (float)stage / SaveStageCount);
        }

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

    /// <summary>读档从日轮处揭幕，其他入口淡出。遮罩不接收操作。</summary>
    public void HideOverlay()
    {
        _fade?.Kill();
        _intro?.Kill();
        _intro = null;
        Modulate = Colors.White;
        _fade = CreateTween();
        if (_landscape is not null && _horizon is not null)
        {
            _fade.SetParallel();
            _fade.TweenProperty(_landscape.Material, "shader_parameter/reveal", 1f, .50f)
                .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
            _fade.TweenProperty(_horizon.Material, "shader_parameter/burst", 1f, .37f);
            _fade.TweenProperty(_horizon, "modulate:a", 0f, .20f).SetDelay(.06f);
            _fade.TweenProperty(_stage, "modulate:a", 0f, .23f);
        }
        else _fade.TweenProperty(this, "modulate:a", 0f, FadeOutSeconds);
        _fade.Chain().TweenCallback(Callable.From(CompleteFade));
    }

    public void CompleteFade()
    {
        _fade?.Kill();
        _fade = null;
        _intro?.Kill();
        _intro = null;
        Visible = false;
        _landscape?.QueueFree();
        _landscape = null;
        _horizon?.QueueFree();
        _horizon = null;
        Modulate = Colors.White;
    }
}
