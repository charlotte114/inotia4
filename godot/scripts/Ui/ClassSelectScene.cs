using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Content;
using InotiaStory.Rendering;

namespace InotiaStory.Ui;

/// <summary>
/// 职业选择场景，对应原版 <c>src/scenes/story-class-scene.ts</c> 的 <c>StoryClassScene</c>。
///
/// 一块 960×640 的设计画布（原版 <c>UiSurface(960,640)</c>，内缩 8 后按窗口等比缩放居中）：
/// 背景 800×640 贴在 x=80，顶部一条印好「选择职业」的标题条，六格职业图标围成弧形，
/// 中下方是「开始游戏」，底部左说明、右五行数值，预览人物站在说明面板上方。
///
/// 点关闭或按 Esc 回标题页；点「开始游戏」把选中的职业 id 交给宿主（<see cref="ClassChosen"/>），
/// 由它用这份职业装配会话——原版同一条路（<c>startStory(classId)</c> → <c>newStorySession</c>）。
/// </summary>
public partial class ClassSelectScene : Control
{
    private const float DesignWidth = 960f;
    private const float DesignHeight = 640f;
    private const float SurfacePadding = 8f;

    private const int NameFontSize = 28;
    private const int BodyFontSize = 23;
    private const int AttributeFontSize = 22;

    private static readonly Color BodyColor = Colors.White;
    private static readonly Color AttributeNameColor = new("#989898");

    /// <summary>六格图标的落点，次序与内容里的职业次序一致（原版 <c>positions</c>）。</summary>
    private static readonly (float X, float Y)[] IconPositions =
    [
        (37f, 118f), (70f, 251f), (198f, 313f),
        (648f, 313f), (776f, 251f), (809f, 118f),
    ];

    private const float IconWidth = 116f;
    private const float IconHeight = 114f;

    private static string CloseArt => "assets/ui/menus/close.png";
    private static string ClosePressedArt => "assets/ui/menus/close-pressed.png";

    /// <summary>选好职业点「开始游戏」：参数是职业 id。由宿主（Main）挂接。</summary>
    public Action<string>? ClassChosen { get; set; }

    /// <summary>关闭（右上角返回钮或 Esc）。由宿主挂接成回标题页。</summary>
    public Action? BackRequested { get; set; }

    /// <summary>调试用：进页后直接以某个职业开局（<c>--titleplay new</c> 的无头链路）。</summary>
    public string? AutoPlayClass { get; set; }

    /// <summary>调试用：进页时先选中某个职业（<c>--classselect &lt;id&gt;</c>）。</summary>
    public string? InitialClass { get; set; }

    private StoryClassCatalog _catalog = null!;
    private TextureCache _textures = null!;
    private TextureLease _lease = null!;
    private Control _canvas = null!;
    private Control _surface = null!;
    private StoryClassInfo? _selected;
    private Node2D? _preview;
    private bool _busy;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        GameTheme.Apply(this);

        _textures = new TextureCache();
        _lease = _textures.Lease();
        _catalog = new ContentLoader().StoryClasses;

        // 原版这一屏是纯黑底加一张 800×640 的背景图。
        var backdrop = new ColorRect
        {
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        var viewport = GetViewportRect().Size;
        var factor = MathF.Min((viewport.X - SurfacePadding * 2f) / DesignWidth,
            (viewport.Y - SurfacePadding * 2f) / DesignHeight);
        _canvas = new Control
        {
            Position = new Vector2(
                SurfacePadding + (viewport.X - SurfacePadding * 2f - DesignWidth * factor) / 2f,
                SurfacePadding + (viewport.Y - SurfacePadding * 2f - DesignHeight * factor) / 2f),
            Scale = new Vector2(factor, factor),
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_canvas);

        _surface = new Control
        {
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_surface);

        var initial = _catalog.Class(InitialClass ?? string.Empty) ?? _catalog.Default;
        if (initial is null)
        {
            GD.PushWarning("[class-select] 职业表是空的");
            return;
        }

        Choose(initial);

        // 无头回归：进页即开局（原版没有这条，等价于玩家点了「开始游戏」）。
        // 空串表示「用默认职业」。
        if (AutoPlayClass is not null)
        {
            var target = _catalog.Class(AutoPlayClass) ?? initial;
            CallDeferred(nameof(ChooseAndStart), target.Id);
        }
    }

    public override void _ExitTree() => _lease?.Dispose();

    private void ChooseAndStart(string classId)
    {
        var target = _catalog.Class(classId);
        if (target is not null) Choose(target);
        Start();
    }

    /// <summary>按当前选中的职业重画整屏（原版 <c>choose()</c> 是一次全量重画）。</summary>
    private void Choose(StoryClassInfo entry)
    {
        _selected = entry;
        PanelGfx.Clear(_surface);
        _preview?.QueueFree();
        _preview = null;

        var assets = _catalog.Assets;

        // 背景、标题条与职业名。
        PanelGfx.Image(_lease.Texture, _catalog.Background, 80f, 0f, 800f, 640f, _surface);
        PanelGfx.Image(_lease.Texture, assets.Title, 263f, 20f, 434f, 56f, _surface);
        Text(entry.Name, 480f, 31f, NameFontSize, BodyColor, _surface, TextAlign.Center, 400f);

        // 关闭钮：67×67，按下叠同一张的 -pressed 版。
        ImageButton("", 12f, 16f, 67f, 67f, CloseArt, ClosePressedArt, Back, _surface);

        // 六格职业图标；选中那一格叠一层加亮框（叠加混合）。
        for (var index = 0; index < _catalog.Classes.Length && index < IconPositions.Length; index += 1)
        {
            var character = _catalog.Classes[index];
            var (x, y) = IconPositions[index];
            var button = ImageButton("", x, y, IconWidth, IconHeight, character.Icon, null,
                () => Choose(character), _surface);
            if (character.Id != entry.Id) continue;

            var highlight = new TextureRect
            {
                Position = Vector2.Zero,
                Size = new Vector2(IconWidth, IconHeight),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore,
                Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            };
            if (_lease.Texture(assets.Selected) is { } selectedTexture) highlight.Texture = selectedTexture;
            button.AddChild(highlight);
        }

        // 开始游戏。
        ImageButton("", 334f, 388f, 292f, 77f, assets.Start, assets.StartPressed, Start, _surface);

        // 说明面板：黑色半透明底 + 上边沿 + 左右立柱，正文按 622 宽折行。
        PanelGfx.Fill(42f, 464f, 699f, 174f, new Color(0f, 0f, 0f, 0.4f), _surface);
        PanelGfx.Image(_lease.Texture, assets.DescriptionTop, 71f, 456f, 0f, 0f, _surface);
        PanelGfx.Image(_lease.Texture, assets.PanelLeft, 32f, 455f, 0f, 0f, _surface);
        PanelGfx.Image(_lease.Texture, assets.PanelRight, 712f, 455f, 0f, 0f, _surface);
        // 正文用 RichTextLabel：它按宽度折行时会把中文当成可断行的文本，
        // 而 Label 即使开了折行，最小宽度仍是整行（中文没有空格，按词断行断不开）。
        var body = new RichTextLabel
        {
            BbcodeEnabled = false,
            ScrollActive = false,
            Position = new Vector2(80f, 485f),
            Size = new Vector2(622f, 132f),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Text = entry.Description,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        body.AddThemeFontSizeOverride("normal_font_size", BodyFontSize);
        body.AddThemeColorOverride("default_color", BodyColor);
        _surface.AddChild(body);

        // 五行数值面板：名字左对齐在 782，数值右对齐到 894，行高 28。
        PanelGfx.Fill(767f, 464f, 151f, 174f, new Color(0f, 0f, 0f, 0.4f), _surface);
        PanelGfx.Image(_lease.Texture, assets.AttributesTop, 796f, 455f, 0f, 0f, _surface);
        PanelGfx.Image(_lease.Texture, assets.PanelLeft, 757f, 454f, 0f, 0f, _surface);
        PanelGfx.Image(_lease.Texture, assets.PanelRight, 888f, 454f, 0f, 0f, _surface);
        for (var index = 0; index < entry.Attributes.Length; index += 1)
        {
            var attribute = entry.Attributes[index];
            var top = 482f + index * 28f;
            Text(attribute.Name, 782f, top, AttributeFontSize, AttributeNameColor, _surface);
            Text(attribute.Value.ToString(), 834f, top, AttributeFontSize, BodyColor, _surface,
                TextAlign.Right, 60f);
        }

        // 预览人物：站在说明面板上方的正中，放大三倍（原版 setScale(3)）。
        if (entry.PreviewActor.Clips.Count > 0)
        {
            var visual = new CharacterVisual();
            visual.Build(entry.PreviewActor, _lease, "idle-south", false);
            var preview = new Node2D { Name = "Preview", Position = new Vector2(480f, 290f) };
            preview.Scale = new Vector2(3f, 3f);
            preview.AddChild(visual);
            visual.Play();
            _surface.AddChild(preview);
            _preview = preview;
        }
    }

    /// <summary>点「开始游戏」：把选中职业交给宿主装配会话。</summary>
    private void Start()
    {
        if (_busy || _selected is null) return;
        _busy = true;
        ClassChosen?.Invoke(_selected.Id);
    }

    private void Back()
    {
        if (_busy) return;
        _busy = true;
        BackRequested?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) Back();
    }

    // ------------------------------------------------------------------ 画法

    private enum TextAlign { Left, Center, Right }

    /// <summary>
    /// 一行字。给宽度时按 <paramref name="align"/> 在宽度内对齐——原版用
    /// <c>setOrigin(.5,0)</c> 与 <c>setOrigin(1,0)</c> 表达居中和右对齐，这里换成等宽标签。
    /// </summary>
    private static Label Text(string value, float x, float y, int size, Color color, Control parent,
        TextAlign align = TextAlign.Left, float width = 0f)
    {
        var label = PanelGfx.Text(value, x, y, size, color, parent);
        if (width <= 0f) return label;

        label.HorizontalAlignment = align switch
        {
            TextAlign.Center => HorizontalAlignment.Center,
            TextAlign.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left,
        };
        label.Position = new Vector2(align == TextAlign.Center ? x - width / 2f : x, y);
        label.Size = new Vector2(width, label.Size.Y);
        return label;
    }

    /// <summary>
    /// 图片按钮：命中区就是给的矩形，图按矩形拉伸；给 <paramref name="pressedArt"/> 时
    /// 按下叠同一张图的按下版（原版 <c>view.button(..., {image, pressed})</c>）。
    /// </summary>
    private Button ImageButton(string label, float x, float y, float width, float height,
        string art, string? pressedArt, Action action, Control parent)
    {
        var button = PanelGfx.Hit(x, y, width, height, action, parent);
        PanelGfx.Image(_lease.Texture, art, 0f, 0f, width, height, button);

        if (!string.IsNullOrEmpty(pressedArt))
        {
            var pressed = new Control
            {
                Position = Vector2.Zero,
                Size = new Vector2(width, height),
                Visible = false,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            button.AddChild(pressed);
            PanelGfx.Image(_lease.Texture, pressedArt, 0f, 0f, width, height, pressed);
            button.ButtonDown += () => pressed.Visible = true;
            button.ButtonUp += () => pressed.Visible = false;
            button.MouseExited += () => pressed.Visible = false;
        }

        if (label.Length > 0)
            Text(label, width / 2f, height / 2f, 20, BodyColor, button, TextAlign.Center, width - 12f);

        return button;
    }
}
