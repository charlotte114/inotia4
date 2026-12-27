using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;
using Inotia4.Domain.Audio;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public partial class TitleScene : Control
{
    private const float DesignWidth = 1200f;
    private const float DesignHeight = 640f;
    private const float SurfacePadding = 12f;
    private const float ModalWidth = 1024f;
    private const float ModalHeight = 640f;

    private static string Art(string name) => $"assets/ui/title-menu/{name}.png";

    private SaveSlots _saves = null!;
    private MenuPanelsCatalog _panels = null!;
    private TextureLease _lease = null!;

    private GameAudio? _audio;

    private AudioSettings _audioSettings = null!;

    private readonly DisplaySettings _display = new(UserStorage.Read, UserStorage.Write);

    private readonly ControlSettings _controls = new(UserStorage.Read, UserStorage.Write);

    public Action<SaveSlotRef?, int?>? StartRequested { get; set; }

    public string? InitialPage { get; set; }

    public string? AutoPlay { get; set; }

    private readonly TextureCache _art = new();
    internal SaveArrival? SelectedSave { get; private set; }

    private Control _canvas = null!;
    private TextureRect? _landscape;
    private Control _pageContent = null!;
    private Control _modal = null!;
    private string _page = "home";
    private SaveSlotRef? _deleteConfirm;
    private bool _openingSlots;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        _lease = _art.Lease();
        _saves = UserStorage.OpenSaves();

        // 标题页也按偏好定帧率：设置里关过高帧率，回标题页不该又冲回 144。
        Inotia4.Application.Main.ApplyHighRefresh(_display.HighRefresh);

        var loader = new ContentLoader();
        _panels = loader.MenuPanels;

        _audioSettings = new AudioSettings(UserStorage.Read, UserStorage.Write);
        _audio = new GameAudio(this, loader.Audio, _audioSettings);
        _audio.PrepareUi();
        _audio.EnterMenu();
        PanelGfx.UiSound = _audio.Ui;

        _page = InitialPage is { Length: > 0 } ? InitialPage : "home";
        if (_page is not ("home" or "slots"))
            AddChild(new TitleBackdrop { Name = "Backdrop" });

        _canvas = new Control
        {
            Name = "Canvas",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_canvas);
        Resized += LayoutCanvas;
        LayoutCanvas();
        _pageContent = new Control
        {
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_pageContent);
        _modal = new Control
        {
            Position = new Vector2((DesignWidth - ModalWidth) / 2f, 0f),
            Size = new Vector2(ModalWidth, ModalHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_modal);

        Render();

        if (AutoPlay is not { Length: > 0 } play) return;
        if (play == "new") StartRequested?.Invoke(null, 0);
        else if (play == "slots") CallDeferred(nameof(EnterSlots));
        else if (SaveSlotRef.TryParse(play, out var slot))
        {
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--slotintro") >= 0)
            {
                var preview = CreateTween();
                preview.TweenInterval(.5f);
                preview.TweenCallback(Callable.From(EnterSlots));
                preview.TweenInterval(1.15f);
                preview.TweenCallback(Callable.From(() => Resume(slot, _saves.Peek(slot))));
            }
            else Resume(slot, _saves.Peek(slot));
        }
    }

    private void LayoutCanvas()
    {
        var available = Size - Vector2.One * (2 * SurfacePadding);
        if (available.X <= 0 || available.Y <= 0) return;
        var scale = Math.Min(available.X / DesignWidth, available.Y / DesignHeight);
        _canvas.Scale = Vector2.One * scale;
        _canvas.Position = (Size - _canvas.Size * scale) / 2;
    }

    internal void StopAudio(List<AudioStream>? pendingStreams = null)
    {
        if (_audio is not { } audio) return;
        // 新场景可能已经接管按键音，旧场景只能解除自己的回调。
        if (PanelGfx.UiSound == audio.Ui) PanelGfx.UiSound = null;
        audio.Shutdown(pendingStreams);
        _audio = null;
    }

    public override void _Notification(int what)
    {
        if (what is (int)NotificationApplicationPaused or (int)NotificationApplicationResumed)
            _audio?.SetSuspended(what == (int)NotificationApplicationPaused);
    }

    public override void _ExitTree()
    {
        StopAudio();
        _lease?.Dispose();
    }

    // Godot 在按钮回调后还要处理同一次触摸。等输入分派结束再替换按钮所在的页面。
    private void RefreshAfterInput() => CallDeferred(nameof(Render));

    private void Render()
    {
        PanelGfx.Clear(_pageContent);
        PanelGfx.Clear(_modal);

        if (_page is "home" or "slots") EnsureLandscape();
        if (_page == "home") RenderHome();
        else if (_page == "slots") RenderSlots();
        else RenderSettings();

        if (_deleteConfirm is { } deleteSlot)
        {
            Shield();
            PanelGfx.NativeMessage(Tex, key => _panels.Asset(key),
                "删除后无法恢复，确定删除这个存档？",
                accept: () => DeleteSlot(deleteSlot),
                cancel: () => { _deleteConfirm = null; RefreshAfterInput(); },
                parent: _modal);
        }
    }

    // 红色玻璃衬底保留两侧龙翼和红宝石的亮部。只用于启动页。
    private const string StartShader = """
        shader_type canvas_item;
        varying vec4 tint;
        void vertex() { tint = COLOR; }
        void fragment() {
            vec4 source = texture(TEXTURE, UV);
            float glass = 1.0 - smoothstep(0.64, 0.9, source.a);
            float light = smoothstep(0.10, 0.82, source.r) * (1.0 - 0.46 * UV.y);
            vec3 wine = mix(vec3(0.14,0.025,0.045),vec3(0.66,0.15,0.11),light);
            vec3 frame = source.rgb * vec3(1.0,0.93,0.85);
            float sweep = mod(TIME, 6.0) * 0.72 - 0.45;
            float shine = 1.0 - smoothstep(0.0, 0.12, abs(UV.x+UV.y*0.12-sweep));
            frame += shine * source.r * vec3(0.35,0.29,0.18);
            float alpha = min(1.0,source.a * (1.0 + 1.45 * glass));
            COLOR = vec4(mix(frame,wine,glass),alpha) * tint;
        }
        """;

    private void RenderHome()
    {
        const float center = 838f;
        var seal = new TitleBackdrop { Name = "Backdrop", Emblem = true };
        _pageContent.AddChild(seal);
        seal.Position = new Vector2(center, 246) - seal.DesignSize / 2;

        // 三块字标按同一基准拼接，龙尾跨过副标题右半块。
        var logo = new Control
        {
            Name = "Logo", Position = new Vector2(center - 308, 13), Size = new Vector2(617, 475),
            MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.Linear,
        };
        _pageContent.AddChild(logo);
        Image(Art("logo"), 0, 0, null, null, logo);
        Image(Art("subtitle-left"), 14, 333, null, null, logo);
        Image(Art("subtitle-right"), 310, 333, null, null, logo);

        const float width = 405, height = 100;
        var start = PanelGfx.Hit(center - width / 2, 461, width, height,
            () => CallDeferred(nameof(EnterSlots)), _pageContent);
        start.Name = "Start";
        var face = new Control
        {
            Name = "Face", Size = start.Size, PivotOffset = start.Size / 2, MouseFilter = MouseFilterEnum.Ignore,
        };
        start.AddChild(face);
        var frame = PanelGfx.Image(path => _lease.Texture(path, .25f), Art("start-glass"), 0, 9, width, 82, face);
        if (frame is not null)
        {
            frame.TextureFilter = TextureFilterEnum.Linear;
            frame.Material = new ShaderMaterial { Shader = new Shader { Code = StartShader } };
        }
        var label = PanelGfx.CenteredAt("开始游戏", width / 2, height / 2 - 3, width - 90, 35, new Color("#ffedc8"), face);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.AddThemeConstantOverride("outline_size", 4);
        label.AddThemeColorOverride("font_outline_color", new Color("#321510"));

        start.MouseEntered += () => start.Modulate = new Color(1.25f, 1.19f, 1.12f);
        start.MouseExited += () => start.Modulate = Colors.White;
        start.ButtonDown += () => face.Scale = Vector2.One * .965f;
        start.ButtonUp += () => face.Scale = Vector2.One;

        // 动画只改变绘制内容，按钮命中区在第一帧就固定。
        var intro = logo.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        intro.TweenProperty(logo, "position:y", logo.Position.Y, .54f).From(logo.Position.Y + 16);
        intro.TweenProperty(logo, "modulate:a", 1f, .44f).From(.25f);
        intro.TweenProperty(seal, "modulate:a", 1f, .72f).From(0f);
        intro.TweenProperty(face, "modulate:a", 1f, .4f).From(.45f);
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_page != "home" || _openingSlots || !input.IsActionPressed("ui_accept")) return;
        GetViewport().SetInputAsHandled();
        PanelGfx.Select();
        CallDeferred(nameof(EnterSlots));
    }

    private void RenderSlots()
    {
        var close = PanelGfx.Hit(28f, 21f, 67f, 67f, ShowHome, _pageContent);
        PanelGfx.RoundIcon(Tex, _panels.Asset("close"), close);

        const float column = 774f;
        Centered("选择存档", column, 8f, 620f, 34);
        const float left = column - SaveBoard.PanelWidth / 2f;
        var frame = Art("slot");

        var autoReading = _saves.Peek(SaveSlotRef.Auto);
        SaveRowView.Draw(Tex, frame, left, SaveBoard.AutoTop, new SaveRowView.Row(
            autoReading,
            Action: autoReading is SlotSummaryReading.Ok ? () => Resume(SaveSlotRef.Auto, autoReading) : null,
            Title: SaveBoard.RowTitle(SaveSlotRef.Auto, autoReading),
            Auto: true,
            Delete: null), _pageContent);

        SaveRowView.CreateList(left, _pageContent, out var rows);
        var slots = SaveBoard.NewestFirstSlots(slot => _saves.Peek(slot));
        for (var index = 0; index < slots.Length; index += 1)
        {
            var slot = slots[index];
            var reading = _saves.Peek(slot);
            var reference = new SaveSlotRef(slot);
            var action = reading switch
            {
                SlotSummaryReading.Ok => (Action?)(() => Resume(reference, reading)),
                SlotSummaryReading.Empty => () => StartRequested?.Invoke(null, slot),
                _ => null,
            };
            var delete = reading switch
            {
                SlotSummaryReading.Ok => (Action?)(() => RequestDelete(reference)),
                SlotSummaryReading.Unreadable => () => RequestDelete(reference),
                _ => null,
            };
            SaveRowView.Draw(Tex, frame, 0f, index * SaveBoard.RowStep, new SaveRowView.Row(
                reading, action, SaveBoard.RowTitle(reference, reading), false, delete), rows);
        }
    }

    private void RenderSettings()
    {
        var close = PanelGfx.Hit(28f, 21f, 67f, 67f, ShowHome, _pageContent);
        PanelGfx.RoundIcon(Tex, _panels.Asset("close"), close);

        Centered("环境设置", 600f, 20f, 760f, 49);

        const float panelX = 200f, panelY = 126f, panelWidth = 800f, panelHeight = 425f;
        Image(Art("slot"), panelX, panelY, panelWidth, panelHeight);
        var scroll = new ScrollContainer
        {
            Position = new Vector2(panelX + 40f, panelY + 64f),
            Size = new Vector2(panelWidth - 80f, panelHeight - 128f),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _pageContent.AddChild(scroll);
        var content = new Control { MouseFilter = MouseFilterEnum.Ignore };
        scroll.AddChild(content);

        var rows = new List<(string Label, string Value, Action Action)>();
        foreach (var (channel, label) in new[] { ("music", "背景音乐"), ("effects", "音效") })
        {
            var enabled = _audioSettings.Enabled(channel);
            rows.Add((label, enabled ? "开" : "关", () =>
            {
                _audio?.SetEnabled(channel, !enabled);
                RefreshAfterInput();
            }));
        }

        var decorations = _display.CriticalDecorations;
        rows.Add(("暴击光效", decorations ? "开" : "关", () =>
        {
            _display.SetCriticalDecorations(!decorations);
            RefreshAfterInput();
        }));

        var mode = DisplayServer.WindowGetMode();
        var fullscreen = mode is DisplayServer.WindowMode.ExclusiveFullscreen or DisplayServer.WindowMode.Fullscreen;
        rows.Add(("全屏", fullscreen ? "开" : "关", () =>
        {
            DisplayServer.WindowSetMode(fullscreen ? DisplayServer.WindowMode.Windowed
                : DisplayServer.WindowMode.Fullscreen);
            RefreshAfterInput();
        }));

        var style = _controls.MoveStyle;
        rows.Add(("移动方式", ControlSettings.Describe(style), () =>
        {
            _controls.SetMoveStyle(ControlSettings.Next(style));
            RefreshAfterInput();
        }));

        var highRefresh = _display.HighRefresh;
        rows.Add(("高帧率", highRefresh ? "开" : "关", () =>
        {
            _display.SetHighRefresh(!highRefresh);
            Inotia4.Application.Main.ApplyHighRefresh(_display.HighRefresh);
            RefreshAfterInput();
        }));

        var haptics = _display.Haptics;
        rows.Add(("震动", haptics ? "开" : "关", () =>
        {
            _display.SetHaptics(!haptics);
            RefreshAfterInput();
        }));

        rows.Add(("天气", _display.Weather ? "开" : "关", () =>
        {
            _display.SetWeather(!_display.Weather);
            RefreshAfterInput();
        }));
        content.CustomMinimumSize = new Vector2(500, rows.Count * 100);
        for (var index = 0; index < rows.Count; index += 1)
        {
            var (label, value, action) = rows[index];
            var top = 20 + index * 100;
            var labelText = new Label
            {
                Text = label,
                Position = new Vector2(38f, top + 12f),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            labelText.AddThemeFontSizeOverride("font_size", 34);
            labelText.AddThemeColorOverride("font_color", Gold);
            content.AddChild(labelText);
            Button(value, 270f, top, 190f, 67f, value.Length > 2 ? 30 : 34, action, parent: content);
        }
    }

    private TextureRect EnsureLandscape()
    {
        if (_landscape is not null) return _landscape;
        _landscape = SaveArrival.CreateLandscape(_art, menu: true);
        AddChild(_landscape);
        MoveChild(_landscape, _canvas.GetIndex());
        return _landscape;
    }

    private void EnterSlots()
    {
        if (_openingSlots || _page != "home") return;
        _openingSlots = true;
        var shield = new Control { Name = "OpeningSlots", Size = _canvas.Size, MouseFilter = MouseFilterEnum.Stop };
        _canvas.AddChild(shield);
        var tween = CreateTween().SetParallel();
        tween.TweenProperty(_pageContent, "modulate:a", 0f, .16f);
        tween.TweenProperty(_pageContent, "position:x", 34f, .18f)
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
        tween.TweenCallback(Callable.From(OpenSlots)).SetDelay(.18f);
        tween.TweenProperty(_pageContent, "position:x", 0f, .36f).From(72f).SetDelay(.20f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(_pageContent, "modulate:a", 1f, .30f).From(0f).SetDelay(.22f);
        tween.Chain().TweenCallback(Callable.From(() =>
        {
            shield.QueueFree();
            _openingSlots = false;
        }));
    }

    private void OpenSlots()
    {
        _deleteConfirm = null;
        _page = "slots";
        Render();
    }

    internal void ShowLoadError(string message)
    {
        OpenSlots();
        Shield();
        PanelGfx.NativeMessage(Tex, key => _panels.Asset(key), message,
            accept: RefreshAfterInput, cancel: null, parent: _modal);
    }

    private void ShowHome()
    {
        _deleteConfirm = null;
        _page = "home";
        RefreshAfterInput();
    }

    private void Resume(SaveSlotRef reference, SlotSummaryReading reading)
    {
        if (SelectedSave is not null) return;
        if (reading is SlotSummaryReading.Ok ok) SelectedSave = new SaveArrival(ok.Summary, _art);
        if (_page != "slots" || SelectedSave is null)
        {
            StartRequested?.Invoke(reference, null);
            return;
        }
        var shield = new Control { Size = _canvas.Size, MouseFilter = MouseFilterEnum.Stop };
        _canvas.AddChild(shield);
        var tween = CreateTween().SetParallel();
        tween.TweenProperty(_pageContent, "modulate:a", 0f, .20f);
        tween.TweenProperty(_pageContent, "position:x", 44f, .22f).SetTrans(Tween.TransitionType.Quad);
        tween.TweenProperty(EnsureLandscape().Material, "shader_parameter/menu", 0f, .32f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        tween.Chain().TweenCallback(Callable.From(() => StartRequested?.Invoke(reference, null)));
    }

    private void RequestDelete(SaveSlotRef reference)
    {
        if (reference.IsAuto || _saves.Peek(reference) is SlotSummaryReading.Empty) return;
        _deleteConfirm = reference;
        RefreshAfterInput();
    }

    private void DeleteSlot(SaveSlotRef reference)
    {
        try
        {
            _saves.Erase(reference);
        }
        catch (Exception error)
        {
            GD.PushWarning($"删除存档失败：{error.Message}");
        }

        _deleteConfirm = null;
        RefreshAfterInput();
    }

    private static readonly Color Gold = new("#f3deb0");

    private Texture2D? Tex(string path) => _lease.Texture(path);

    private void Image(string path, float x, float y, float? width, float? height, Control? parent = null)
    {
        if (Tex(path) is not { } source) return;
        Vector2 size;
        if (width is { } w && height is { } h) size = new Vector2(w, h);
        else if (width is { } onlyWidth) size = new Vector2(onlyWidth, onlyWidth * source.GetHeight() / source.GetWidth());
        else if (height is { } onlyHeight) size = new Vector2(onlyHeight * source.GetWidth() / source.GetHeight(), onlyHeight);
        else size = new Vector2(source.GetWidth(), source.GetHeight());
        var rect = new TextureRect
        {
            Texture = source,
            Position = new Vector2(x, y),
            Size = size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        (parent ?? _pageContent).AddChild(rect);
        rect.Position = new Vector2(x, y);
        rect.Size = size;
    }

    private void Button(string label, float x, float y, float width, float height, int fontSize,
        Action action, bool disabled = false, Control? parent = null)
    {
        var button = PanelGfx.Hit(x, y, width, height, action, parent ?? _pageContent, disabled);
        PanelGfx.ButtonSkin(Tex, width, height, button);
        PanelGfx.CenteredAt(label, width / 2f, height / 2f, width - 12f, fontSize, Gold, button);
        if (disabled) button.Modulate = new Color(1f, 1f, 1f, 0.4f);
    }

    private void Centered(string text, float x, float y, float width, int size)
    {
        var label = new Label
        {
            Text = text,
            Position = new Vector2(x - width / 2f, y),
            Size = new Vector2(width, size + 14f),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Gold);
        _pageContent.AddChild(label);
    }

    private void Shield()
    {
        var shield = new Control
        {
            Name = "Shield",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Stop,
        };
        _modal.AddChild(shield);
    }
}
