using System.Threading.Tasks;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;

namespace Inotia4.Ui;

/// <summary>
/// 标题页读档用存档里的角色与地名，其他入口仍使用简洁的开局加载页。
/// </summary>
public sealed partial class LoadingOverlay : Control
{
    private const float FadeOutSeconds = 0.2f;

    private const float IntroSeconds = 0.28f;

    private readonly Label _label;

    private readonly Control _stage;
    private readonly ColorRect _backdrop;
    private readonly Control _ornament;
    private Control? _steps;
    private int _stepCount;
    private const int SaveStageCount = 6;
    internal bool SaveStepsComplete => _steps is not null && _stepCount == SaveStageCount;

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

    // 暗色地图留出中央的字区，头像周围的暖光与入场时的金线一起展开。
    private const string ChronicleShader = """
        shader_type canvas_item;
        uniform sampler2D chart : source_color, filter_linear, repeat_disable;
        uniform float opening = 0.0;
        void fragment() {
            vec2 screen = 1.0 / SCREEN_PIXEL_SIZE;
            vec2 offset = (UV - 0.5) * screen;
            vec2 p = offset * 640.0 / min(screen.x,screen.y);
            vec2 atlas = offset / max(screen.x,screen.y) * vec2(0.94,0.732);
            vec3 ink = texture(chart,0.5 + atlas * (0.86 + 0.14 * opening)).rgb;
            float grain = dot(ink,vec3(0.30,0.58,0.12));
            float rim = smoothstep(85.0,340.0,length(p)) * (1.0 - smoothstep(310.0,620.0,length(p)));
            vec3 paper = vec3(0.025,0.045,0.063) + vec3(0.36,0.29,0.19) * grain * grain * (0.13 + rim);
            float r = length(p + vec2(0.0,100.0));
            paper += vec3(0.43,0.18,0.038) * exp(-abs(r-84.0)/46.0);
            paper += vec3(0.68,0.38,0.10) * exp(-abs(p.y+100.0)/6.0-abs(p.x)/132.0) * (1.0-opening);
            COLOR = vec4(mix(vec3(0.035,0.059,0.094),paper,opening), COLOR.a);
        }
        """;

    internal async Task IntroduceSave(SaveSummary summary, TextureLease textures)
    {
        _intro?.Kill();
        _ornament.Hide();
        Modulate = Colors.White;
        var parchment = new ShaderMaterial { Shader = new Shader { Code = ChronicleShader } };
        parchment.SetShaderParameter("chart", textures.Texture(WorldMapPanel.MapAsset));
        parchment.SetShaderParameter("opening", 0f);
        _backdrop.Material = parchment;
        var seal = new Control { Position = new Vector2(480, 220), MouseFilter = MouseFilterEnum.Ignore };
        _stage.AddChild(seal);
        var portrait = SavePortrait(textures, summary.Portrait);
        seal.Draw += () => DrawSeal(seal, portrait is null);
        if (portrait is not null)
        {
            seal.AddChild(new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, TextureFilter = TextureFilterEnum.Linear,
                Texture = portrait, Position = new Vector2(-84, -84), Size = new Vector2(168, 168),
                Material = new ShaderMaterial { Shader = new Shader { Code = """
                    shader_type canvas_item;
                    void fragment() {
                        vec2 p = (UV - 0.5) / TEXTURE_PIXEL_SIZE;
                        float radius = 0.47 / max(TEXTURE_PIXEL_SIZE.x,TEXTURE_PIXEL_SIZE.y);
                        COLOR.a *= 1.0 - smoothstep(radius-1.5,radius,length(p));
                    }
                    """ } },
            });
        }

        var details = new Control { Position = new Vector2(480, 350), MouseFilter = MouseFilterEnum.Ignore };
        _stage.AddChild(details);
        PlaceText(details, $"{summary.ClassName}   ·   Lv. {summary.Level}", 0, 20, new Color("#dfba79"));
        PlaceText(details, summary.MapName, 54, 40, new Color("#fff0ce"));
        _steps = new Control { Position = new Vector2(0, 115), MouseFilter = MouseFilterEnum.Ignore };
        details.AddChild(_steps);
        _steps.Draw += DrawSteps;
        _label.Position = new Vector2(200, 490);
        _label.Modulate = Colors.Transparent;
        seal.Scale = Vector2.One * .68f;
        seal.Modulate = details.Modulate = Colors.Transparent;
        var tween = _intro = CreateTween().SetParallel();
        tween.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(parchment, "shader_parameter/opening", 1f, .32f);
        tween.TweenProperty(seal, "scale", Vector2.One, .32f);
        tween.TweenProperty(seal, "modulate", Colors.White, .20f);
        tween.TweenProperty(details, "position:y", 350f, .24f).From(368f).SetDelay(.08f);
        tween.TweenProperty(details, "modulate", Colors.White, .24f).SetDelay(.08f);
        tween.TweenProperty(_label, "modulate", Colors.White, .12f).SetDelay(.2f);
        await ToSignal(tween, Tween.SignalName.Finished);
        _intro = null;
    }

    private static void PlaceText(Control parent, string text, float y, int size, Color color)
    {
        var label = new Label
        {
            Text = text, Position = new Vector2(-350, y - 32), Size = new Vector2(700, 64),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        parent.AddChild(label);
        var width = label.GetThemeFont("font").GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        label.AddThemeFontSizeOverride("font_size", width > 660 ? Mathf.Max(1, Mathf.FloorToInt(size * 660 / width)) : size);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_shadow_color", new Color("#080609"));
        label.AddThemeConstantOverride("shadow_offset_y", 3);
    }

    // 只从项目角色目录取立绘，缺图的旧档仍可以星徽和地名显示。
    private static Texture2D? SavePortrait(TextureLease textures, string path)
    {
        const string folder = "assets/ui/menus/";
        if (string.IsNullOrEmpty(path) || !path.StartsWith(folder + "character-", System.StringComparison.Ordinal)
            || System.IO.Path.GetFileName(path) != path[folder.Length..]) return null;
        try { return textures.Texture(path); }
        catch (System.IO.IOException) { return null; }
        catch (System.IO.InvalidDataException) { return null; }
    }

    private static void DrawSeal(Control seal, bool drawStar)
    {
        var gold = new Color("#d2a45c");
        var shade = new Color("#82552e");
        var ivory = new Color("#ffedb4");
        seal.DrawCircle(Vector2.Zero, 89, new Color("#0c1620"));
        foreach (var radius in new[] { 80, 83, 92, 95 })
            seal.DrawArc(Vector2.Zero, radius, 0, Mathf.Tau, 160, radius is 80 or 92 ? gold : shade, 1.5f, true);
        for (var i = 0; i < 72; i++)
        {
            var ray = Vector2.Up.Rotated(i * Mathf.Tau / 72);
            seal.DrawLine(ray * (i % 3 == 0 ? 85 : 88), ray * 90, gold, 1, true);
            if (i % 9 != 0) continue;
            var side = ray.Orthogonal() * 6;
            var tip = ray * (i % 18 == 0 ? 109 : 101);
            seal.DrawColoredPolygon([ray * 83, ray * 93 + side, tip], ivory);
            seal.DrawColoredPolygon([ray * 83, ray * 93 - side, tip], shade);
            if (drawStar) seal.DrawColoredPolygon([Vector2.Zero, ray * 6 + side, ray * 32, ray * 6 - side], gold);
        }
        foreach (var sign in new[] { -1, 1 })
        {
            var side = Vector2.Right * sign;
            seal.DrawColoredPolygon([side * 111, side * 142 - Vector2.Down * 3, side * 312,
                side * 142 + Vector2.Down * 3], gold);
            foreach (var offset in new[] { -1, 1 })
            {
                var height = Vector2.Down * offset;
                seal.DrawPolyline([side * 95 + height * 33, side * 129 + height * 10,
                    side * 224 + height * 6], shade, 1, true);
                seal.DrawColoredPolygon([side * 99 + height * 20, side * 113 + height * 6,
                    side * 153 + height * 6], gold);
            }
            seal.DrawCircle(side * 316, 2, ivory);
        }
    }

    private void DrawSteps()
    {
        if (_steps is not { } steps) return;
        for (var i = 0; i < SaveStageCount; i++)
        {
            var point = Vector2.Right * (i - (SaveStageCount - 1) * .5f) * 26;
            var diamond = new Vector2[] { point + Vector2.Up * 5, point + Vector2.Right * 5,
                point + Vector2.Down * 5, point + Vector2.Left * 5 };
            if (i < _stepCount) steps.DrawColoredPolygon(diamond, new Color("#ffe5a5"));
            steps.DrawPolyline([..diamond, diamond[0]], new Color("#cea468"), 1, true);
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
        if (_steps is not null)
        {
            _stepCount = stage;
            _steps.QueueRedraw();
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
