using System.Threading.Tasks;
using Godot;
using Inotia4.Application;

namespace Inotia4.Ui;

/// <summary>罗盘和银翼法阵轮流遮住换图的瞬间。两款共用地名、计时和操作锁。</summary>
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

    // 以标题画的法阵为中心旋转。取邻近像素的亮度差提亮刻纹，压暗地名下方的雾气。
    private const string SealShader = """
        shader_type canvas_item;
        uniform sampler2D chart : source_color, filter_linear, repeat_disable;
        uniform sampler2D seal : source_color, filter_linear, repeat_disable;
        uniform float cover = 0.0;
        uniform float turn = 0.0;
        void fragment() {
            vec2 screen = 1.0 / SCREEN_PIXEL_SIZE;
            vec2 offset = (UV - 0.5) * screen;
            vec2 p = offset * 640.0 / min(screen.x,screen.y);
            float radius = length(p);
            float angle = (1.0 - turn) * 0.48 + (1.0 - cover) * 0.18;
            vec2 rotated = mat2(vec2(cos(angle),sin(angle)), vec2(-sin(angle),cos(angle))) * p;
            vec2 pixel = 1.0 / vec2(1200.0,640.0);
            vec2 uv = (vec2(598.0,321.0) + rotated / (0.82 + 0.12 * (1.0 - cover))) * pixel;
            float mist = texture(seal,uv).r;
            vec2 d = 3.0 * pixel;
            float blur = 0.25 * (texture(seal,uv+d).r + texture(seal,uv-d).r
                                + texture(seal,uv+vec2(d.x,-d.y)).r + texture(seal,uv+vec2(-d.x,d.y)).r);
            float runes = smoothstep(0.005, 0.16, mist - blur);
            float fade = smoothstep(130.0, 166.0, radius) * (1.0 - smoothstep(224.0, 259.0, radius));
            vec2 atlas = offset / max(screen.x,screen.y) * vec2(0.94,0.732);
            vec3 paper = texture(chart,0.5 + atlas * (0.94 + 0.06 * cover)).rgb;
            float grain = dot(paper,vec3(0.30,0.58,0.12));
            float outer = smoothstep(135.0,290.0,radius) * (1.0 - smoothstep(278.0,570.0,radius));
            vec3 color = vec3(0.025,0.038,0.062) + vec3(0.27,0.32,0.39) * grain * grain * (outer+0.16);
            color += (vec3(0.08,0.12,0.15) * mist + vec3(0.36,0.42,0.50) * runes) * fade;
            color += vec3(0.45,0.015,0.055) * exp(-length(p + vec2(0.0,99.0)) / 34.0);
            float edge = 1.60 * cover - abs(UV.x-0.5)*1.64 - abs(UV.y-0.5)*0.44 - 0.11 + (grain-0.5)*0.16;
            color += vec3(0.36,0.46,0.58) * (1.0 - smoothstep(0.0,0.09,abs(edge-0.19)));
            COLOR = vec4(color, smoothstep(0.0,0.36,edge));
        }
        """;

    // 绕按钮左侧的宝石中线镜像龙翼，保留红宝石原色。
    private const string CrestShader = """
        shader_type canvas_item;
        uniform float glint = 0.0;
        varying vec4 tint;
        void vertex() { tint = COLOR; }
        void fragment() {
            vec2 wing = vec2((1.0 - abs(2.0 * UV.x - 1.0)) * 173.0 / 2172.0, UV.y);
            vec4 src = texture(TEXTURE,wing);
            float metal = smoothstep(0.01,0.08,src.g-src.b);
            float light = dot(src.rgb,vec3(0.35,0.60,0.05));
            vec3 silver = light * vec3(0.94,1.02,1.15);
            float shine = 1.0 - smoothstep(0.0,0.13,abs(UV.x + UV.y * 0.22 + 0.14 - glint * 1.5));
            COLOR = vec4(mix(src.rgb,silver,metal) + shine * light * 0.86,src.a) * tint;
        }
        """;

    private readonly ShaderMaterial _ink = new() { Shader = new Shader { Code = ChartShader } };
    private readonly ShaderMaterial _seal = new() { Shader = new Shader { Code = SealShader } };
    private readonly ColorRect _chart;
    private readonly TextureRect _crest = new()
    {
        Name = "SilverWings", MouseFilter = MouseFilterEnum.Ignore,
        Material = new ShaderMaterial { Shader = new Shader { Code = CrestShader } },
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, TextureFilter = TextureFilterEnum.Linear,
        Size = new Vector2(116,108), Position = new Vector2(-58,-154), PivotOffset = new Vector2(58,54),
    };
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

        _chart = new ColorRect
        {
            Name = "Chart", Material = _ink, MouseFilter = MouseFilterEnum.Ignore,
        };
        _chart.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_chart);

        var stage = new Control { Name = "Stage", MouseFilter = MouseFilterEnum.Ignore };
        DesignStage.Center(stage);
        AddChild(stage);
        _dial.Position = _card.Position = new Vector2(DesignStage.Width, DesignStage.Height) / 2;
        _dial.Draw += DrawDial;
        _card.Draw += DrawOrnaments;
        stage.AddChild(_dial);
        stage.AddChild(_card);
        _card.AddChild(_crest);
        _caption = CenteredLabel(-30, 18, new Color("#e4be82"));
        _caption.Text = "前　往";
        _title = CenteredLabel(21, TitleFontSize, new Color("#fff0cb"));
    }

    public string Title => _title.Text;
    public bool Active => Visible;
    internal bool SilverWings => _crest.Visible;
    private bool _nextSilverWings;
    internal bool Covered { get; private set; }
    public void SetCaption(string caption) => _caption.Text = caption;
    public void SetArt(TextureLease textures)
    {
        var chart = textures.Texture(WorldMapPanel.MapAsset);
        _ink.SetShaderParameter("chart", chart);
        _seal.SetShaderParameter("chart", chart);
        _seal.SetShaderParameter("seal", textures.Texture("assets/ui/title-menu/background.png"));
        _crest.Texture = textures.Texture("assets/ui/title-menu/start-glass.png", .4f);
    }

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
        (SilverWings ? _seal : _ink).SetShaderParameter("cover", amount);
        Covered = amount >= 1f;
    }

    private void Prepare(string destinationName, bool silverWings)
    {
        _tween?.Kill();
        _crest.Visible = silverWings;
        _chart.Material = silverWings ? _seal : _ink;
        _dial.Visible = !silverWings;
        _caption.AddThemeColorOverride("font_color", new Color(silverWings ? "#c3d4ea" : "#e4be82"));
        _title.AddThemeColorOverride("font_color", new Color(silverWings ? "#f4fcff" : "#fff0cb"));
        _card.QueueRedraw();
        _title.Text = destinationName;
        var font = _title.GetThemeFont("font");
        var width = font.GetStringSize(destinationName, HorizontalAlignment.Left, -1f, TitleFontSize).X;
        var size = width > TitleMaxWidth ? Mathf.FloorToInt(TitleFontSize * TitleMaxWidth / width) : TitleFontSize;
        _title.AddThemeFontSizeOverride("font_size", Mathf.Max(1, size));
        Visible = true;
    }

    public async Task CoverAsync(string destinationName)
    {
        Prepare(destinationName, _nextSilverWings);
        SetCover(0);
        _card.Modulate = _dial.Modulate = Colors.Transparent;
        _card.Scale = Vector2.One * .94f;
        _card.Position = new Vector2(480, SilverWings ? 334 : 320);
        var tween = _tween = CreateTween().SetParallel();
        tween.TweenMethod(Callable.From<float>(SetCover), 0f, 1f, CoverSeconds);
        if (SilverWings)
        {
            _seal.SetShaderParameter("turn", 0f);
            _crest.Scale = new Vector2(.48f, .78f);
            _crest.Material.Set("shader_parameter/glint", 0f);
        }
        else
        {
            _dial.RotationDegrees = -32;
            _dial.Scale = Vector2.One * 1.16f;
            tween.TweenProperty(_dial, "modulate", Colors.White, .12f).SetDelay(CoverSeconds - .12f);
        }
        await ToSignal(tween, Tween.SignalName.Finished);
        _tween = null;
    }

    public async Task RevealAsync()
    {
        var tween = _tween = CreateTween().SetParallel();
        var settle = CardInSeconds + HoldSeconds;
        if (SilverWings)
        {
            tween.TweenProperty(_seal, "shader_parameter/turn", 1f, settle)
                .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            tween.TweenProperty(_crest, "scale", Vector2.One, .26f)
                .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            tween.TweenProperty(_crest.Material, "shader_parameter/glint", 1f, settle);
            tween.TweenProperty(_card, "position:y", 320f, CardInSeconds)
                .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        }
        else
        {
            tween.TweenProperty(_dial, "rotation_degrees", 0f, settle)
                .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            tween.TweenProperty(_dial, "scale", Vector2.One, settle)
                .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        }
        tween.TweenProperty(_card, "modulate", Colors.White, CardInSeconds);
        tween.TweenProperty(_card, "scale", Vector2.One, CardInSeconds)
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        tween.Chain().TweenMethod(Callable.From<float>(SetCover), 1f, 0f, RevealSeconds);
        tween.TweenProperty(_card, "modulate:a", 0f, .12f);
        if (!SilverWings)
        {
            tween.TweenProperty(_dial, "modulate:a", 0f, .18f);
            tween.TweenProperty(_dial, "scale", Vector2.One * 1.15f, RevealSeconds);
        }
        await ToSignal(tween, Tween.SignalName.Finished);
        _tween = null;
        _nextSilverWings = !SilverWings;
        Visible = false;
    }

    public void Preview(string destinationName, bool silverWings = false)
    {
        Prepare(destinationName, silverWings);
        SetCover(1);
        _card.Modulate = _dial.Modulate = Colors.White;
        _card.Scale = _dial.Scale = Vector2.One;
        _card.Position = new Vector2(480, 320);
        _crest.Scale = Vector2.One;
        _seal.SetShaderParameter("turn", 1f);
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
        if (SilverWings) { DrawSilverTrim(); return; }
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

    private void DrawSilverTrim()
    {
        var steel = new Color("#8597b1");
        var shine = new Color("#d3e1f4");
        _card.DrawArc(Vector2.Zero, 232, 0, Mathf.Tau, 192, new Color("#a0bbdb66"), 1, true);
        _card.DrawArc(Vector2.Zero, 236, 0, Mathf.Tau, 192, new Color("#99b0c536"), 1, true);
        for (var i = 0; i < 4; ++i)
        {
            var ray = Vector2.Up.Rotated(i * Mathf.Pi / 2);
            var tip = ray * 256;
            var basePoint = ray * 222;
            var center = ray * 232;
            var side = ray.Orthogonal() * 7;
            _card.DrawColoredPolygon([basePoint, center - side, tip], steel);
            _card.DrawColoredPolygon([basePoint, center + side, tip], new Color("#485369"));
            _card.DrawCircle(center, 4, new Color("#360917"));
            _card.DrawCircle(center, 2.5f, new Color("#c21e38"));
            _card.DrawCircle(center + Vector2.Up, 1, shine);
        }
        var foot = Vector2.Down * 81;
        foreach (var sign in new[] { -1, 1 })
        {
            var side = Vector2.Right * sign;
            var top = Vector2.Up * 30;
            _card.DrawLine(top + side * 58, top + side * 108, steel, 1, true);
            _card.DrawCircle(top + side * 54, 2, shine);
            _card.DrawColoredPolygon([foot + side * 12, foot + side * 30 + Vector2.Up * 2,
                foot + side * 110, foot + side * 30 + Vector2.Down * 2], steel);
            _card.DrawPolyline([foot + Vector2.Up * 10, foot + side * 8, foot + Vector2.Down * 10], shine, 1.5f, true);
            _card.DrawColoredPolygon([foot + Vector2.Up * 6, foot + side * 5, foot + Vector2.Down * 6],
                new Color(sign < 0 ? "#f34553" : "#9d0c27"));
        }
    }
}
