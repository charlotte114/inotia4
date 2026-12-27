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

    internal SaveSummary? SelectedSave { get; private set; }

    private Control _canvas = null!;
    private Control _pageWindow = null!;
    private Control _pageContent = null!;
    private Control _modal = null!;
    private string _page = "home";
    private SaveSlotRef? _deleteConfirm;
    private bool _openingSlots;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        _lease = new TextureCache().Lease();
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

        // 背景：原版是「两层图集 + 六层振荡烟雾」的叠层（见 SO_REVERSE.md §19），
        // 不是一张静态图。TitleBackdrop 负责魔法阵与烟雾，固定元素（logo、副标题）
        // 仍由本类按设计坐标画。
        var backdrop = new TitleBackdrop
        {
            Name = "Backdrop",
            DesignSize = new Vector2(DesignWidth, DesignHeight),
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        var viewport = GetViewportRect().Size;
        var factor = Math.Min((viewport.X - SurfacePadding * 2f) / DesignWidth,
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
        _pageContent = new Control
        {
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _pageWindow = new Control { Size = _pageContent.Size, MouseFilter = MouseFilterEnum.Ignore };
        _canvas.AddChild(_pageWindow);
        _pageWindow.AddChild(_pageContent);
        _modal = new Control
        {
            Position = new Vector2((DesignWidth - ModalWidth) / 2f, 0f),
            Size = new Vector2(ModalWidth, ModalHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_modal);

        _page = InitialPage is { Length: > 0 } ? InitialPage : "home";
        Render();

        if (AutoPlay is not { Length: > 0 } play) return;
        if (play == "new") StartRequested?.Invoke(null, 0);
        else if (play == "slots") CallDeferred(nameof(UnrollSlots));
        else if (SaveSlotRef.TryParse(play, out var slot))
        {
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--slotintro") >= 0)
            {
                var preview = CreateTween();
                preview.TweenInterval(.5f);
                preview.TweenCallback(Callable.From(UnrollSlots));
                preview.TweenInterval(1.15f);
                preview.TweenCallback(Callable.From(() => Resume(slot, _saves.Peek(slot))));
            }
            else Resume(slot, _saves.Peek(slot));
        }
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

    private void RenderHome()
    {
        Image(Art("logo"), 291f, 52f, 617f, 353f);
        Image(Art("subtitle-left"), 305f, 385f, null, 122f);
        Image(Art("subtitle-right"), 601f, 385f, null, 122f);

        const float width = 390f, height = 124f;
        var start = PanelGfx.Hit((DesignWidth - width) / 2f, 457f, width, height,
            () => CallDeferred(nameof(UnrollSlots)), _pageContent);
        PanelGfx.StartButton(path => _lease.Texture(path, .2f), start, 36);
    }

    private void RenderSlots()
    {
        var close = PanelGfx.Hit(28f, 21f, 67f, 67f, ShowHome, _pageContent);
        PanelGfx.RoundIcon(Tex, _panels.Asset("close"), close);

        Centered("存档槽", DesignWidth / 2f, 12f, 760f, 38);

        var origin = SaveBoard.Origin(DesignWidth);
        var frame = Art("slot");

        var autoReading = _saves.Peek(SaveSlotRef.Auto);
        SaveRowView.Draw(Tex, frame, origin.X, SaveBoard.AutoTop, new SaveRowView.Row(
            autoReading,
            Action: autoReading is SlotSummaryReading.Ok ? () => Resume(SaveSlotRef.Auto, autoReading) : null,
            Title: SaveBoard.RowTitle(SaveSlotRef.Auto, autoReading),
            Auto: true,
            Delete: null), _pageContent);

        SaveRowView.CreateList(origin.X, _pageContent, out var rows);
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

    // 只移动裁剪边界，列表里的头像、文字和触摸区域保持原来的尺寸。
    private void UnrollSlots()
    {
        if (_openingSlots || _page != "home") return;
        _openingSlots = true;
        var curtain = new Control { Size = _canvas.Size, MouseFilter = MouseFilterEnum.Stop };
        _canvas.AddChild(curtain);
        var center = _canvas.Size / 2;
        var extent = 0f;
        curtain.Draw += () =>
        {
            foreach (var direction in new[] { -1, 1 })
            {
                var point = center + Vector2.Down * extent * direction;
                var edge = Vector2.Right * (SaveBoard.PanelWidth / 2 + 40);
                curtain.DrawLine(point - edge, point + edge, new Color("#e8ab4d48"), 8, true);
                curtain.DrawLine(point - edge, point + edge, new Color("#ffe1a3"), 2, true);
                var diamond = new Vector2[] { point + Vector2.Up * 10, point + Vector2.Right * 13,
                    point + Vector2.Down * 10, point + Vector2.Left * 13 };
                curtain.DrawColoredPolygon(diamond, new Color("#752021"));
                curtain.DrawPolyline([..diamond, diamond[0]], new Color("#ffdc91"), 2, true);
                curtain.DrawCircle(point, 3, new Color("#ffda9a"));
            }
        };
        void Unroll(float progress)
        {
            extent = center.Y * progress;
            _pageWindow.Position = new Vector2(0, center.Y - extent);
            _pageWindow.Size = new Vector2(DesignWidth, extent * 2);
            _pageContent.Position = -_pageWindow.Position;
            curtain.Modulate = new Color(1, 1, 1, 1 - Mathf.SmoothStep(.75f, 1, progress));
            curtain.QueueRedraw();
        }

        curtain.Modulate = Colors.Transparent;
        var tween = CreateTween();
        tween.TweenProperty(_pageContent, "modulate:a", 0f, .12f);
        tween.TweenCallback(Callable.From(() =>
        {
            OpenSlots();
            _pageWindow.ClipContents = true;
            _pageContent.Modulate = Colors.White;
            Unroll(0);
        }));
        tween.TweenMethod(Callable.From<float>(Unroll), 0f, 1f, .34f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        tween.TweenCallback(Callable.From(() =>
        {
            _pageWindow.ClipContents = false;
            curtain.QueueFree();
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
        SelectedSave = (reading as SlotSummaryReading.Ok)?.Summary;
        if (_page != "slots" || SelectedSave is null)
        {
            StartRequested?.Invoke(reference, null);
            return;
        }
        var shade = new ColorRect { Color = new Color("#090f18"), Modulate = Colors.Transparent };
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(shade);
        var tween = CreateTween();
        tween.TweenProperty(shade, "modulate", Colors.White, .12f);
        tween.TweenCallback(Callable.From(() => StartRequested?.Invoke(reference, null)));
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
