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
        Modulate = Colors.White;
        _landscape = SaveArrival.CreateLandscape(arrival.Art, menu: false);
        _backdrop.AddChild(_landscape);

        var title = new Label
        {
            Text = arrival.Summary.MapName, Position = new Vector2(80, 465), Size = new Vector2(800, 66),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _stage.AddChild(title);
        var font = new FontVariation { BaseFont = title.GetThemeFont("font"), SpacingGlyph = 5 };
        title.AddThemeFontOverride("font", font);
        var width = font.GetStringSize(title.Text, HorizontalAlignment.Left, -1, 39).X;
        title.AddThemeFontSizeOverride("font_size", width > 760 ? Mathf.Max(1, Mathf.FloorToInt(39 * 760 / width)) : 39);
        title.AddThemeColorOverride("font_color", new Color("#fff1d2"));
        title.AddThemeColorOverride("font_shadow_color", new Color("#0a0d18"));
        title.AddThemeConstantOverride("shadow_offset_y", 3);
        title.AddThemeConstantOverride("shadow_outline_size", 3);

        _horizon = new Control { Position = new Vector2(480, 540), MouseFilter = MouseFilterEnum.Ignore };
        _stage.AddChild(_horizon);
        _horizon.Draw += DrawHorizon;
        _label.Position = new Vector2(200, 554);
        _label.Text = arrival.Caption;
        _label.AddThemeColorOverride("font_color", new Color("#e9cd9a"));
        _label.AddThemeFontSizeOverride("font_size", 18);
        _stage.Modulate = Colors.Transparent;
        var tween = _intro = CreateTween().SetParallel();
        tween.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(_stage, "modulate:a", 1f, .34f);
        tween.TweenProperty(title, "position:y", 465f, .36f).From(482f);
        tween.TweenProperty(_horizon, "scale:x", 1f, .36f).From(0f);
        await ToSignal(tween, Tween.SignalName.Finished);
        _intro = null;
    }

    private void DrawHorizon()
    {
        if (_horizon is not { } line) return;
        const float halfWidth = 186;
        var extent = halfWidth * _stepCount / SaveStageCount;
        foreach (var sign in new[] { -1, 1 })
        {
            var dir = Vector2.Right * sign;
            line.DrawColoredPolygon([dir * 8 + Vector2.Up, dir * halfWidth, dir * 8 + Vector2.Down],
                new Color("#c6a2688c"));
            if (extent > 8)
            {
                line.DrawLine(dir * 8, dir * extent, new Color("#ffdc91"), 1, true);
                line.DrawCircle(dir * extent, 2, new Color("#fff0c1"));
            }
            line.DrawColoredPolygon([Vector2.Up * 7, dir * 4, Vector2.Down * 7, Vector2.Zero],
                new Color(sign < 0 ? "#ffe2a4" : "#b58542"));
        }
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
            _horizon.QueueRedraw();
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
        _fade.TweenProperty(this, "modulate:a", 0f, _landscape is null ? FadeOutSeconds : .36f);
        _fade.TweenCallback(Callable.From(CompleteFade));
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
        Modulate = Colors.White;
    }
}
