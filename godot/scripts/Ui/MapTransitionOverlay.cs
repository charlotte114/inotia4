using System.Threading.Tasks;
using Godot;

namespace Inotia4.Ui;

/// <summary>地图从四周合拢，盖住换图的瞬间，罗盘转正后从中心揭开新场景。</summary>
public sealed partial class MapTransitionOverlay : Control
{
    private const float CoverSeconds = .22f;
    private const float CardInSeconds = .16f;
    private const float HoldSeconds = .30f;
    private const float RevealSeconds = .28f;
    private const int TitleFontSize = 44;
    private const float TitleMaxWidth = 282f;

    // 以半条屏幕对角线为单位收拢边缘。地图明暗只扰动过渡带，不影响完全遮盖和完全透明两端。
    private const string ChartShader = """
        shader_type canvas_item;
        uniform sampler2D chart : source_color, filter_linear, repeat_disable;
        uniform float cover = 0.0;
        void fragment() {
            vec2 screen = 1.0 / SCREEN_PIXEL_SIZE;
            vec2 p = (UV - 0.5) * screen;
            float radius = length(p) * 2.0 / length(screen);
            vec2 atlas = p / max(screen.x, screen.y) * vec2(0.94, 0.732);
            vec3 paper = texture(chart, 0.5 + atlas * (0.94 + 0.06 * cover)).rgb;
            float grain = dot(paper, vec3(0.30, 0.58, 0.12));
            float edge = radius + 1.55 * cover - 1.10 + (grain - 0.5) * 0.14;
            float alpha = smoothstep(0.0, 0.36, edge);
            float distance_to_center = length(p) / min(screen.x, screen.y);
            float detail = smoothstep(0.08, 0.40, distance_to_center);
            float vignette = 1.0 - smoothstep(0.36, 0.94, distance_to_center);
            vec3 ink = vec3(0.026, 0.047, 0.068);
            vec3 coast = mix(vec3(0.055, 0.12, 0.15), vec3(0.55, 0.43, 0.26), grain * grain);
            vec3 color = ink + coast * grain * (0.19 + 0.70 * detail) * vignette;
            color += vec3(0.38, 0.24, 0.09) * (1.0 - smoothstep(0.0, 0.09, abs(edge - 0.19)));
            COLOR = vec4(color, alpha);
        }
        """;

    private readonly ShaderMaterial _ink = new() { Shader = new Shader { Code = ChartShader } };
    private readonly Control _dial = new() { Name = "Dial", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _card = new() { Name = "Place", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _caption;
    private readonly Label _title;
    private Tween? _tween;

    public MapTransitionOverlay()
    {
        Name = "MapTransition";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var backdrop = new ColorRect
        {
            Name = "Chart", Material = _ink, MouseFilter = MouseFilterEnum.Ignore,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        var stage = new Control { Name = "Stage", MouseFilter = MouseFilterEnum.Ignore };
        DesignStage.Center(stage);
        AddChild(stage);
        _dial.Position = _card.Position = new Vector2(DesignStage.Width, DesignStage.Height) / 2;
        _dial.Draw += DrawDial;
        _card.Draw += DrawOrnaments;
        stage.AddChild(_dial);
        stage.AddChild(_card);
        _caption = CenteredLabel(-30, 18, new Color("#e4be82"));
        _caption.Text = "前　往";
        _title = CenteredLabel(21, TitleFontSize, new Color("#fff0cb"));
    }

    public string Title => _title.Text;
    public bool Active => Visible;
    internal bool Covered { get; private set; }
    public void SetCaption(string caption) => _caption.Text = caption;
    public void SetChart(Texture2D texture) => _ink.SetShaderParameter("chart", texture);

    private Label CenteredLabel(float y, int fontSize, Color color)
    {
        var label = new Label
        {
            Position = new Vector2(-TitleMaxWidth / 2, y - 36),
            Size = new Vector2(TitleMaxWidth, 72),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_shadow_color", new Color("#02060bf0"));
        label.AddThemeConstantOverride("shadow_offset_y", 3);
        label.AddThemeConstantOverride("shadow_outline_size", 3);
        _card.AddChild(label);
        return label;
    }

    private void SetCover(float amount)
    {
        _ink.SetShaderParameter("cover", amount);
        Covered = amount >= 1f;
    }

    private void Prepare(string destinationName)
    {
        _tween?.Kill();
        _title.Text = destinationName;
        var font = _title.GetThemeFont("font");
        var width = font.GetStringSize(destinationName, HorizontalAlignment.Left, -1f, TitleFontSize).X;
        var size = width > TitleMaxWidth ? Mathf.FloorToInt(TitleFontSize * TitleMaxWidth / width) : TitleFontSize;
        _title.AddThemeFontSizeOverride("font_size", Mathf.Max(1, size));
        Visible = true;
    }

    public async Task CoverAsync(string destinationName)
    {
        Prepare(destinationName);
        SetCover(0);
        _card.Modulate = _dial.Modulate = Colors.Transparent;
        _card.Scale = Vector2.One * .94f;
        _dial.RotationDegrees = -32;
        _dial.Scale = Vector2.One * 1.16f;
        var tween = _tween = CreateTween().SetParallel();
        tween.TweenMethod(Callable.From<float>(SetCover), 0f, 1f, CoverSeconds);
        tween.TweenProperty(_dial, "modulate", Colors.White, .12f).SetDelay(CoverSeconds - .12f);
        await ToSignal(tween, Tween.SignalName.Finished);
        _tween = null;
    }

    public async Task RevealAsync()
    {
        var tween = _tween = CreateTween().SetParallel();
        var settle = CardInSeconds + HoldSeconds;
        tween.TweenProperty(_dial, "rotation_degrees", 0f, settle)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(_dial, "scale", Vector2.One, settle)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(_card, "modulate", Colors.White, CardInSeconds);
        tween.TweenProperty(_card, "scale", Vector2.One, CardInSeconds)
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        tween.Chain().TweenMethod(Callable.From<float>(SetCover), 1f, 0f, RevealSeconds);
        tween.TweenProperty(_card, "modulate:a", 0f, .12f);
        tween.TweenProperty(_dial, "modulate:a", 0f, .18f);
        tween.TweenProperty(_dial, "scale", Vector2.One * 1.15f, RevealSeconds);
        await ToSignal(tween, Tween.SignalName.Finished);
        _tween = null;
        Visible = false;
    }

    public void Preview(string destinationName)
    {
        Prepare(destinationName);
        SetCover(1);
        _card.Modulate = _dial.Modulate = Colors.White;
        _card.Scale = _dial.Scale = Vector2.One;
        _dial.Rotation = 0;
    }

    // 绘制一次刻度盘，转动和缩放由 Tween 控制。
    private void DrawDial()
    {
        var brass = new Color("#ddb87988");
        var faint = new Color("#e5bf773d");
        _dial.DrawCircle(Vector2.Zero, 187, new Color("#040e1b63"));
        _dial.DrawArc(Vector2.Zero, 187, 0, Mathf.Tau, 192, brass, 1, true);
        _dial.DrawArc(Vector2.Zero, 183, 0, Mathf.Tau, 192, faint, 1, true);
        _dial.DrawArc(Vector2.Zero, 162, 0, Mathf.Tau, 192, faint, 1, true);
        for (var i = 0; i < 120; ++i)
        {
            var direction = Vector2.Up.Rotated(i * Mathf.Tau / 120);
            var major = i % 5 == 0;
            _dial.DrawLine(direction * (major ? 166 : 175), direction * 180, major ? brass : faint, 1, true);
            if (i % 15 != 0) continue;
            var side = direction.Orthogonal();
            var point = direction * (i % 30 == 0 ? 215 : 199);
            _dial.DrawColoredPolygon([direction * 172, direction * 187 + side * 6, point], brass);
            _dial.DrawColoredPolygon([direction * 172, direction * 187 - side * 6, point], faint);
        }
    }

    private void DrawOrnaments()
    {
        var bright = new Color("#ffedbd");
        var gold = new Color("#d2a562");
        var bronze = new Color("#896039");
        var star = Vector2.Up * 94;
        _card.DrawArc(star, 24, 0, Mathf.Tau, 64, bronze, 1, true);
        for (var i = 0; i < 8; ++i)
        {
            var ray = Vector2.Up.Rotated(i * Mathf.Pi / 4);
            var tip = star + ray * (i % 2 == 0 ? 36 : 20);
            var edge = ray.Orthogonal() * 5;
            _card.DrawColoredPolygon([star, star + ray * 9 + edge, tip], bright);
            _card.DrawColoredPolygon([star, star + ray * 9 - edge, tip], bronze);
        }
        _card.DrawCircle(star, 5, gold);
        _card.DrawCircle(star, 3, new Color("#531b14"));
        foreach (var sign in new[] { -1, 1 })
        {
            var side = Vector2.Right * sign;
            var top = Vector2.Up * 30;
            _card.DrawLine(top + side * 62, top + side * 113, bronze, 1, true);
            _card.DrawCircle(top + side * 58, 2, gold);
            var foot = Vector2.Down * 81;
            _card.DrawColoredPolygon([foot + side * 11, foot + side * 29 + Vector2.Up * 1.5f,
                foot + side * 116, foot + side * 29 + Vector2.Down * 1.5f], gold);
            _card.DrawPolyline([foot + Vector2.Up * 7, foot + side * 7, foot + Vector2.Down * 7], gold, 1.5f, true);
        }
    }
}
