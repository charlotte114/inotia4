using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain;
using InotiaStory.Domain.Audio;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 标题页（原版 <c>src/scenes/menu-scene.ts</c>）：主页／存档槽／环境设置三页共用
/// 一块 1200×640 的设计画布（原版 UiSurface(1200,640)），按窗口等比缩放居中。
///
/// 存档槽页与游戏内系统页同一套行画法（<see cref="SaveRowView"/>）与同一份
/// <see cref="SaveBoard"/> 几何；行框用的是 title-menu 的图。
///
/// 与原版的差异：「挑战模式」原版就是禁用占位；版本号的点击切 GM 调试未搬；
/// 设置页只有「全屏」有真实支撑（音频／暴击光效／移动方式的系统还没迁），其余条目缺席。
/// 点「开始游戏」进职业选择场景（原版 class-select），选完职业才装配会话。
/// </summary>
public partial class TitleScene : Control
{
    private const float DesignWidth = 1200f;
    private const float DesignHeight = 640f;
    private const float SurfacePadding = 12f;
    private const float ModalWidth = 1024f;
    private const float ModalHeight = 640f;

    /// <summary>标题页右下角展示的版本号；等用户要求时再改（原版 <c>GAME_VERSION</c>）。</summary>
    private const string GameVersion = "v0.0.1";

    /// <summary>版本号下方一行；说明作品性质，并提醒支持官方版本。</summary>
    private const string FanWorkNotice = "同人作品 · 仅供个人学习研究 · 请支持官方正版";

    private static string Art(string name) => $"assets/ui/title-menu/{name}.png";

    private SaveSlots _saves = null!;
    private MenuPanelsCatalog _panels = null!;
    private TextureLease _lease = null!;

    /// <summary>
    /// 标题页自己的音频。原版音频场景是跨场景常驻的；这里跟着标题页建、跟着它释放，
    /// 进世界后由世界场景自己建一份（进场音乐换成地图 BGM）。
    /// </summary>
    private GameAudio? _audio;

    /// <summary>画面开关（原版 <c>displaySettings</c>）：标题页与游戏内共用同一份文件。</summary>
    private readonly DisplaySettings _display = new(UserStorage.Read, UserStorage.Write);

    /// <summary>操作方式偏好（原版 <c>controlSettings</c>）。</summary>
    private readonly ControlSettings _controls = new(UserStorage.Read, UserStorage.Write);

    /// <summary>点「开始游戏」或某个存档后的开局请求：(读档槽, 新游戏槽)。由宿主（Main）挂接。</summary>
    public Action<SaveSlotRef?, int?>? StartRequested { get; set; }

    /// <summary>调试用：初始页（<c>--titlepage home|slots|settings</c>）。</summary>
    public string? InitialPage { get; set; }

    /// <summary>调试用：进页后自动开局（<c>--titleplay new|auto|0-9</c>），供无头回归。</summary>
    public string? AutoPlay { get; set; }

    private Control _canvas = null!;
    private Control _pageContent = null!;
    private Control _modal = null!;
    private string _page = "home";
    private SaveSlotRef? _deleteConfirm;
    private SaveSlotRef? _renameRef;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        _lease = new TextureCache().Lease();
        _saves = new SaveSlots(new FileSaveStorage());

        var loader = new ContentLoader();
        _panels = loader.MenuPanels;

        // 主菜单背景音乐（原版 `audio.enterMenu()`：audio.menuMusic）。
        _audio = new GameAudio(this, loader.Audio, new AudioSettings(UserStorage.Read, UserStorage.Write),
            () => false);
        _audio.PrepareUi();
        _audio.EnterMenu();
        PanelGfx.UiSound = name => _audio?.Ui(name);

        // 背景：盖满窗口的 cover 缩放（原版 backdrop 的 factor = max 两轴比）。
        var backdrop = new TextureRect
        {
            Name = "Backdrop",
            Texture = _lease.Texture(Art("background")),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        // 设计画布：1200×640，按窗口内缩 12 后等比缩放居中（原版 UiSurface.layout）。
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
        _canvas.AddChild(_pageContent);
        _modal = new Control
        {
            Position = new Vector2((DesignWidth - ModalWidth) / 2f, 0f),
            Size = new Vector2(ModalWidth, ModalHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_modal);

        _page = InitialPage is { Length: > 0 } ? InitialPage : "home";
        Render();

        // 调试用：进页后自动开局（无头回归走标题页→世界的完整链路）。
        if (AutoPlay is not { Length: > 0 } play) return;
        if (play == "new") StartRequested?.Invoke(null, 0);
        else if (SaveSlotRef.TryParse(play, out var slot)) StartRequested?.Invoke(slot, null);
    }

    public override void _ExitTree()
    {
        // 音频节点挂在标题页上，页面释放时一起收（原版是常驻音频场景，这里按场景各带一份）。
        _audio?.Shutdown();
        _audio = null;
        _lease?.Dispose();
    }

    // ------------------------------------------------------------------ pages

    private void Render()
    {
        foreach (var child in _pageContent.GetChildren())
        {
            _pageContent.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var child in _modal.GetChildren())
        {
            _modal.RemoveChild(child);
            child.QueueFree();
        }

        if (_page == "home") RenderHome();
        else if (_page == "slots") RenderSlots();
        else RenderSettings();

        if (_deleteConfirm is { } deleteSlot)
        {
            // 弹层挡板先加：底下的存档页在确认期间不接受输入（原版 modal.enabled 的 guard）。
            Shield();
            PanelGfx.NativeMessage(Tex, key => _panels.Asset(key),
                "删除后无法恢复，确定删除这个存档？",
                accept: () => DeleteSlot(deleteSlot),
                cancel: () => { _deleteConfirm = null; Render(); },
                parent: _modal);
        }

        if (_renameRef is { } renameSlot) RenderRenameModal(renameSlot);
    }

    private void RenderHome()
    {
        Image(Art("logo"), 291f, 52f, 617f, 353f);
        Image(Art("subtitle-left"), 305f, 385f, null, 122f);
        Image(Art("subtitle-right"), 601f, 385f, null, 122f);

        Button("开始游戏", 416f, 457f, 369f, 124f, 36, OpenSlots);
        Button("环境设置", 65f, 472f, 300f, 92f, 36, () => { _page = "settings"; Render(); });
        Button("挑战模式", 835f, 472f, 300f, 92f, 36, () => { }, disabled: true);

        // 右下角版本号（原版 addVersion；点击切 GM 调试未搬）。
        var version = new Label
        {
            Text = GameVersion,
            Position = new Vector2(1180f - 200f, 612f - 44f),
            Size = new Vector2(200f, 44f),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        version.AddThemeFontSizeOverride("font_size", 36);
        version.AddThemeColorOverride("font_color", Gold);
        _pageContent.AddChild(version);

        var notice = new Label
        {
            Text = FanWorkNotice,
            Position = new Vector2(1180f - 400f, 632f - 20f),
            Size = new Vector2(400f, 20f),
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        notice.AddThemeFontSizeOverride("font_size", 14);
        notice.AddThemeColorOverride("font_color", new Color("#b8ab92"));
        _pageContent.AddChild(notice);
    }

    private void RenderSlots()
    {
        // 返回主菜单：全菜单统一用菜单页右上角那枚关闭图。
        var close = PanelGfx.Hit(28f, 21f, 67f, 67f, ShowHome, _pageContent);
        PanelGfx.Image(Tex, "assets/ui/menus/close.png", 0f, 0f, 67f, 67f, close);
        AddPressedLayer(close, "assets/ui/menus/close-pressed.png", 67f);

        Centered("存档槽", 600f, 20f, 760f, 49);

        var origin = SaveBoard.Origin(DesignWidth);
        var frame = Art("slot");
        var empty = Art("slot-empty");

        // 自动存档固定一行置顶；它没有改名与删除，有存档就能读。
        var autoReading = _saves.Peek(SaveSlotRef.Auto);
        SaveRowView.Draw(Tex, frame, empty, origin.X, SaveBoard.AutoTop, new SaveRowView.Row(
            autoReading,
            Action: autoReading is SlotSummaryReading.Ok ? () => Resume(SaveSlotRef.Auto) : null,
            Title: SaveBoard.RowTitle(SaveSlotRef.Auto, autoReading),
            Auto: true,
            Controls: null), _pageContent);

        // 十个手动槽放进滚动区；按写入时间倒序，最新的排最前，空槽排在后面。
        var scroll = new ScrollContainer
        {
            Name = "Slots",
            Position = new Vector2(origin.X, SaveBoard.ListTop),
            Size = new Vector2(SaveBoard.PanelWidth, SaveBoard.ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _pageContent.AddChild(scroll);
        var rows = new Control
        {
            CustomMinimumSize = new Vector2(SaveBoard.PanelWidth,
                (SaveGameStore.ManualSaveSlotCount - 1) * SaveBoard.RowStep + SaveBoard.FrameHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);

        var slots = SaveBoard.NewestFirstSlots(slot => _saves.Peek(slot));
        for (var index = 0; index < slots.Length; index += 1)
        {
            var slot = slots[index];
            var reading = _saves.Peek(slot);
            var reference = new SaveSlotRef(slot);
            var slotLabel = SaveGameStore.SaveSlotLabel(reference);
            List<(string, string, Action)>? controls = reading switch
            {
                SlotSummaryReading.Ok =>
                [
                    ("改名", $"{slotLabel} 改名", () => RequestRename(reference)),
                    ("删除", $"{slotLabel} 删除", () => RequestDelete(reference)),
                ],
                SlotSummaryReading.Unreadable =>
                [
                    ("删除", $"{slotLabel} 删除", () => RequestDelete(reference)),
                ],
                _ => null,
            };
            // 空槽点下去是「在这格开始新游戏」（原版 enterGame(slot)）。
            var action = reading switch
            {
                SlotSummaryReading.Ok => (Action?)(() => Resume(reference)),
                SlotSummaryReading.Empty => () => StartRequested?.Invoke(null, slot),
                _ => null,
            };
            SaveRowView.Draw(Tex, frame, empty, 0f, index * SaveBoard.RowStep, new SaveRowView.Row(
                reading, action, SaveBoard.RowTitle(reference, reading), false, controls), rows);
        }
    }

    private void RenderSettings()
    {
        var close = PanelGfx.Hit(28f, 21f, 67f, 67f, ShowHome, _pageContent);
        PanelGfx.Image(Tex, "assets/ui/menus/close.png", 0f, 0f, 67f, 67f, close);
        AddPressedLayer(close, "assets/ui/menus/close-pressed.png", 67f);

        Centered("环境设置", 600f, 20f, 760f, 49);

        // 边框固定在原版位置；选项排进金色边线内侧的滚动区。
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

        // 音频（背景音乐／音效）随音频系统一起搬，暂缺；其余四项在这里都是真的：
        // 暴击光效、全屏、移动方式。原版标题页没有「帧率显示」与「操作设置」两行
        // （那是游戏内系统页设置才有的），这里照原版保持一致。
        var rows = new List<(string Label, string Value, Action Action)>();
        var decorations = _display.CriticalDecorations;
        rows.Add(("暴击光效", decorations ? "开" : "关", () =>
        {
            _display.SetCriticalDecorations(!decorations);
            Render();
        }));

        // 全屏是桌面窗口能力，走 DisplayServer 的窗口模式。
        var mode = DisplayServer.WindowGetMode();
        var fullscreen = mode is DisplayServer.WindowMode.ExclusiveFullscreen or DisplayServer.WindowMode.Fullscreen;
        rows.Add(("全屏", fullscreen ? "开" : "关", () =>
        {
            DisplayServer.WindowSetMode(fullscreen ? DisplayServer.WindowMode.Windowed
                : DisplayServer.WindowMode.Fullscreen);
            Render();
        }));

        var dpad = _controls.MoveStyle == MoveControlStyle.Dpad;
        rows.Add(("移动方式", dpad ? "十字按键" : "虚拟摇杆", () =>
        {
            _controls.SetMoveStyle(dpad ? MoveControlStyle.Stick : MoveControlStyle.Dpad);
            Render();
        }));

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

    // ---------------------------------------------------------------- actions

    private void OpenSlots()
    {
        _deleteConfirm = null;
        _renameRef = null;
        _page = "slots";
        Render();
    }

    private void ShowHome()
    {
        _deleteConfirm = null;
        _renameRef = null;
        _page = "home";
        Render();
    }

    private void Resume(SaveSlotRef reference) => StartRequested?.Invoke(reference, null);

    private void RequestDelete(SaveSlotRef reference)
    {
        if (reference.IsAuto || _saves.Peek(reference) is SlotSummaryReading.Empty) return;
        _deleteConfirm = reference;
        Render();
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
        Render();
    }

    private void RequestRename(SaveSlotRef reference)
    {
        if (reference.IsAuto || _saves.Peek(reference) is not SlotSummaryReading.Ok) return;
        _renameRef = reference;
        Render();
    }

    private void ApplyRename(SaveSlotRef reference, string? value)
    {
        if (value is not null)
        {
            try
            {
                _saves.Rename(reference, value);
            }
            catch (Exception error)
            {
                GD.PushWarning($"存档改名失败：{error.Message}");
            }
        }

        _renameRef = null;
        Render();
    }

    // ------------------------------------------------------------- primitives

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

    /// <summary>文字按钮：三段式按钮皮 + 居中金字（与游戏内菜单同款）。</summary>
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
        // 原版 view.text(...).setOrigin(.5,0)：横向居中、顶对齐。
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

    private void AddPressedLayer(Button button, string path, float size)
    {
        var pressed = new TextureRect
        {
            Texture = Tex(path),
            Size = new Vector2(size, size),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
        };
        button.AddChild(pressed);
        button.ButtonDown += () => pressed.Visible = true;
        button.ButtonUp += () => pressed.Visible = false;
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

    /// <summary>改名弹层：弹层框 + 标题 + 输入框 + 是／否（与游戏内系统页同一套流程）。</summary>
    private void RenderRenameModal(SaveSlotRef reference)
    {
        Shield();
        const float width = 480f, height = 200f;
        var box = new Control
        {
            Name = "RenameBox",
            Position = new Vector2((ModalWidth - width) / 2f, (ModalHeight - height) / 2f),
            Size = new Vector2(width, height),
        };
        _modal.AddChild(box);
        PanelGfx.PopupPanel(Tex, key => _panels.Asset(key), width, height, box);

        PanelGfx.CenteredAt("存档名称", width / 2f, 36f, width - 40f, 22, new Color("#e2cb9e"), box);

        var initial = _saves.Peek(reference) is SlotSummaryReading.Ok ok ? ok.Summary.Name ?? "" : "";
        var edit = new LineEdit
        {
            Name = "RenameEdit",
            Position = new Vector2(60f, 82f),
            Size = new Vector2(width - 120f, 40f),
            Text = initial,
            MaxLength = 24,
            Alignment = HorizontalAlignment.Center,
        };
        edit.AddThemeFontSizeOverride("font_size", 20);
        box.AddChild(edit);

        PanelGfx.NativeImageButton(Tex, key => _panels.Asset(key), "message-yes",
            width / 2f - 150f, height - 62f, 120f, 44f, () => ApplyRename(reference, edit.Text), box);
        PanelGfx.NativeImageButton(Tex, key => _panels.Asset(key), "message-no",
            width / 2f + 30f, height - 62f, 120f, 44f, () => ApplyRename(reference, null), box);
    }
}
