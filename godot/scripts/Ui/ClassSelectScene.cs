using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Application;
using Inotia4.Domain.Content;
using Inotia4.Rendering;

namespace Inotia4.Ui;

public partial class ClassSelectScene : Control
{
    private const float DesignWidth = 960f;
    private const float DesignHeight = 640f;
    private const float SurfacePadding = 8f;

    private static readonly Color Gold = new("#f3deb0");
    private static readonly Color Ivory = new("#eee3cd");

    // 从左上沿弧线排到右上，方向键与画面上的顺序一致。
    private static readonly (float X, float Y)[] IconPositions =
    [
        (49f, 84f), (88f, 218f), (213f, 289f),
        (637f, 289f), (762f, 218f), (801f, 84f),
    ];

    private const float IconWidth = 110f;
    private const float IconHeight = 108f;

    public Action<string>? ClassChosen { get; set; }

    public Action? BackRequested { get; set; }

    public string? AutoPlayClass { get; set; }

    public string? InitialClass { get; set; }

    private StoryClassCatalog _catalog = null!;
    private TextureLease _lease = null!;
    private readonly Control _canvas = new()
    {
        Size = new Vector2(DesignWidth, DesignHeight),
        MouseFilter = MouseFilterEnum.Ignore,
    };
    private readonly Control _details = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<(StoryClassInfo Class, TextureRect Highlight, Label Caption)> _choices = [];
    private StoryClassInfo? _selected;
    private int _attributeScale;
    private bool _busy;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        GameTheme.Apply(this);

        _lease = new TextureCache().Lease();
        var loader = new ContentLoader();
        _catalog = loader.StoryClasses;

        var backdrop = new ColorRect
        {
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        AddChild(_canvas);
        Resized += LayoutCanvas;
        LayoutCanvas();

        var initial = _catalog.Class(InitialClass ?? string.Empty) ?? _catalog.Default;
        if (initial is null)
        {
            GD.PushWarning("[class-select] 职业表是空的");
            return;
        }

        BuildLayout(loader.MenuPanels);
        Choose(initial);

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

    private void LayoutCanvas()
    {
        var available = Size - Vector2.One * (2f * SurfacePadding);
        var scale = MathF.Min(available.X / DesignWidth, available.Y / DesignHeight);
        if (scale <= 0f) return;
        _canvas.Scale = Vector2.One * scale;
        _canvas.Position = (Size - _canvas.Size * scale) / 2f;
    }

    private void BuildLayout(MenuPanelsCatalog panels)
    {
        var assets = _catalog.Assets;
        PanelGfx.Image(_lease.Texture, _catalog.Background, 80, 0, 800, 640, _canvas);
        PanelGfx.Image(_lease.Texture, assets.Title, 263, 20, 434, 56, _canvas);
        var back = PanelGfx.Hit(12, 16, 67, 67, Back, _canvas);
        back.Name = "ClassBack";
        PanelGfx.RoundIcon(_lease.Texture, panels.Asset("close"), back);

        using var glow = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        foreach (var character in _catalog.Classes.Take(IconPositions.Length))
        {
            var (x, y) = IconPositions[_choices.Count];
            var button = PanelGfx.Hit(x, y, IconWidth, 132, () => Choose(character), _canvas);
            button.Name = $"Class-{character.Id}";
            PanelGfx.Image(_lease.Texture, character.Icon, 0, 0, IconWidth, IconHeight, button);
            var highlight = PanelGfx.Image(_lease.Texture, assets.Selected, 0, 0, IconWidth, IconHeight, button)
                ?? throw new InvalidOperationException("职业选中框缺失");
            highlight.Material = glow;
            highlight.SelfModulate = new Color(1f, 1f, 1f, .76f);
            var caption = PanelGfx.MenuCaption(character.Name, IconWidth / 2f, 113, IconWidth, 20, Ivory, button);
            _choices.Add((character, highlight, caption));
        }

        var start = PanelGfx.Hit(330, 344, 300, 94, Start, _canvas);
        start.Name = "ClassStart";
        PanelGfx.StartButton(path => _lease.Texture(path, .2f), start, 28);

        PanelGfx.Fill(31, 450, 898, 171, new Color("#090806cf"), _canvas);
        PanelGfx.Border(_lease.Texture, key => panels.Asset(key), 24, 443, 912, 185, _canvas);
        PanelGfx.Fill(637, 467, 1, 137, new Color("#886c44"), _canvas);
        // 所有职业共用同一刻度，切换时可直接比较条长。
        _attributeScale = _choices.SelectMany(choice => choice.Class.Attributes)
            .Select(attribute => attribute.Value).Append(1).Max();
        _canvas.AddChild(_details);
    }

    private void Choose(StoryClassInfo entry)
    {
        if (_busy || entry == _selected) return;
        _selected = entry;
        foreach (var (character, highlight, caption) in _choices)
        {
            highlight.Visible = character == entry;
            caption.AddThemeColorOverride("font_color", character == entry ? new("#ffda81") : Ivory);
        }

        PanelGfx.Clear(_details);
        var heading = PanelGfx.CenteredAt(entry.Name, 480, 48, 400, 28, Gold, _details);
        heading.Name = "ClassTitle";
        heading.VerticalAlignment = VerticalAlignment.Center;
        var body = new Label
        {
            Name = "ClassDescription",
            Position = new Vector2(55, 466),
            Size = new Vector2(552, 139),
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Text = entry.Description,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        body.AddThemeFontSizeOverride("font_size", 21);
        body.AddThemeColorOverride("font_color", Ivory);
        body.AddThemeConstantOverride("line_spacing", 4);
        _details.AddChild(body);

        for (var index = 0; index < entry.Attributes.Length; index++)
        {
            var attribute = entry.Attributes[index];
            var top = 463f + index * 29f;
            PanelGfx.Text(attribute.Name, 665, top, 20, Ivory, _details);
            PanelGfx.Fill(723, top + 12, 128, 7, new Color("#41362b"), _details);
            var length = 128f * attribute.Value / _attributeScale;
            PanelGfx.Fill(723, top + 12, length, 7, new Color("#c4924f"), _details);
            PanelGfx.Fill(723, top + 12, length, 2, new Color("#ecc785"), _details);
            var value = PanelGfx.Text(attribute.Value.ToString(), 864, top, 20, Gold, _details);
            value.Size = new Vector2(36, 28);
            value.HorizontalAlignment = HorizontalAlignment.Right;
        }

        if (entry.PreviewActor.Clips.Count == 0) return;
        var visual = new CharacterVisual { Position = new Vector2(480, 290), Scale = Vector2.One * 3f };
        visual.Build(entry.PreviewActor, _lease, "idle-south", false);
        _details.AddChild(visual);
        visual.Play();
    }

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
        if (_busy || @event is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                Back();
                break;
            case Key.Left or Key.Right when _choices.Count > 0:
                var index = _choices.FindIndex(choice => choice.Class == _selected);
                var step = key.Keycode == Key.Left ? -1 : 1;
                Choose(_choices[(index + step + _choices.Count) % _choices.Count].Class);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }
}
