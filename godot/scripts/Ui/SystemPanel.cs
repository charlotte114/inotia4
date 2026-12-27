using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Audio;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public sealed record SystemPanelContext(
    SaveSlots Slots,
    MenuPanelsCatalog Panels,
    IReadOnlyDictionary<string, string> StoryAssets,
    Func<string, Texture2D?> Texture,
    /// <summary>摘要与快照的唯一捕获口；返回 null 表示当前不能存，据此给出「无法存档」的提示。</summary>
    Func<SaveGame?> Capture,
    Func<SaveSlotRef, Task<string?>> Load,
    Action<SaveSlotRef>? Saved = null,
    Action<SaveSlotRef>? Deleted = null,
    Action<string>? ShowPage = null,
    Action? CloseRequested = null,
    Action? ExitToTitle = null,
    DisplaySettings? Display = null,
    ControlSettings? Controls = null,
    AssistSettings? Assists = null,
    AudioSettings? Audio = null,
    Action<string, bool>? SetAudio = null,
    Action? OpenControlEditor = null,
    Action<string>? Notice = null)
{
    public string? Asset(string key) => Panels.Asset(key);

    public string? StoryAsset(string key) => StoryAssets.GetValueOrDefault(key);
}

/// <summary>
/// 系统页，以及它下面的存档槽页、读取存档页：一页四个入口按钮，另外两页各是一张
/// 自动存档行在上、手动槽滚动区在下的列表；覆盖、读取、删除三种不可逆操作各弹一次确认框。
/// 存档槽版面（几何与行绘制）搬进了
/// <see cref="SaveBoard"/>：面板 668×530 居中、行框 668×184，面板不画底图，
/// 界面的样子全来自三张行框图。
/// </summary>
public partial class SystemPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private const string SaveDone = "保存成功";

    private const string SaveFailed = "保存失败";

    private const string SaveUnavailable = "在当前的地图中无法进行存档。";

    private SystemPanelContext? _context;

    private Control _canvas = null!;

    private Control _content = null!;

    private Control _tabs = null!;

    private Control _modal = null!;

    private string _page = "system";

    /// <summary>三种不可逆操作各自停在哪个槽上。</summary>
    private SaveSlotRef? _loadConfirm;

    private SaveSlotRef? _saveConfirm;

    private bool _savingBoundSlot;

    private SaveSlotRef? _deleteConfirm;

    private string? _notice;

    private int _slotsScroll;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);
        DesignStage.Center(_canvas);

        _tabs = new Control { Name = "Tabs", Size = new Vector2(DesignWidth, DesignHeight), MouseFilter = MouseFilterEnum.Ignore };
        _canvas.AddChild(_tabs);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

        // 弹层另起一层、盖在内容上，每次开弹层前先清空这一层。
        // 这一层自己必须忽略鼠标：它盖住整个视口，默认的 STOP 会把页签、内容块上的
        // 所有按钮都挡在下面（点哪都没反应）；要挡点击时由 BeginModal 加的 Shield 负责。
        _modal = new Control
        {
            Name = "Modal",
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_modal);

        Resized += LayoutCanvas;
        LayoutCanvas();
    }

    private void LayoutCanvas()
    {
        var viewport = GetViewportRect().Size;
        if (viewport.X <= 0f || viewport.Y <= 0f) return;

        var scale = Math.Min(viewport.X / DesignWidth, viewport.Y / DesignHeight);
        _canvas.Scale = new Vector2(scale, scale);
        _canvas.Position = new Vector2(
            (viewport.X - DesignWidth * scale) / 2f,
            (viewport.Y - DesignHeight * scale) / 2f);
        // 存档列表沿用设计尺寸，确认框的遮罩和横带要覆盖宽屏两侧。
        _modal.Position = -_canvas.Position / scale;
        _modal.Size = viewport / scale;
    }

    public bool IsOpen => Visible;

    public Vector2 CanvasPointToViewport(Vector2 point) => _tabs.GetGlobalTransformWithCanvas() * point;

    public void SetSuppressed(bool suppressed) => _canvas.Visible = !suppressed;

    public const string PageSystem = "system";

    public const string PageSave = "save";

    internal const string PageQuickSave = "quick-save";

    internal bool IsQuickSaveOpen => IsOpen && _page == PageQuickSave;

    public const string PageLoad = "load";

    public const string PageSettings = "settings";

    public const string PageHelp = "help";

    public void Open(SystemPanelContext context, string page, SaveSlotRef? quickSlot = null)
    {
        _context = context;
        ResetTransfer();
        _page = page;
        _loadConfirm = _saveConfirm = _deleteConfirm = null;
        _notice = null;
        _slotsScroll = 0;
        Visible = true;
        LayoutCanvas();
        if (page == PageQuickSave && quickSlot is { IsAuto: false } reference)
            RequestSave(context, reference, boundSlot: true);
        else Render();
    }

    public void ShowPage(string page)
    {
        ResetTransfer();
        _page = page;
        _loadConfirm = _saveConfirm = _deleteConfirm = null;
        _notice = null;
        _slotsScroll = 0;
        Render();
    }

    /// <summary>
    /// 顶部页签：系统页签留在本面板里换子页，其余页签交给场景层切页
    /// （页签是全局的一排，不属于本面板，点「任务」这类页签不该改本面板的子页状态）。
    ///
    /// 之前把本面板的 <see cref="ShowPage"/> 直接传给了页签，于是点「任务」也会把 <c>_page</c>
    /// 设成 <c>quests</c>，<see cref="Render"/> 落到 else 分支又画出存档槽——
    /// 看起来就是「点别的页签反而回到存档界面」。
    /// </summary>
    private void SwitchTab(string page)
    {
        if (page is PageSystem or PageSave or PageLoad or PageSettings)
        {
            ShowPage(page);
            return;
        }

        _context?.ShowPage?.Invoke(page);
    }

    public void Close()
    {
        Visible = false;
        SetSuppressed(false);
        ResetTransfer();
        _page = PageSystem;
        _loadConfirm = _saveConfirm = _deleteConfirm = null;
        _notice = null;
    }

    public void Refresh()
    {
        if (!Visible) return;
        _loadConfirm = _saveConfirm = _deleteConfirm = null;
        Render();
    }

    private void Render()
    {
        if (_context is not { } context) return;
        PanelGfx.Clear(_tabs);
        PanelGfx.Clear(_content);
        PanelGfx.Clear(_modal);

        // 快捷键已选定目标，只显示覆盖确认，避免为弹窗重读并绘制全部存档。
        if (_savingBoundSlot && _saveConfirm is not null)
        {
            RenderModals(context);
            return;
        }

        // 页签只在系统页与设置页画（存档页与读档页不画这一排）；
        // 设置页算系统页签的一份子页，所以高亮的是「系统」那一格。
        if (_page is PageSystem or PageSettings or PageHelp)
        {
            var highlight = PageSystem;
            MenuTabBar.Draw(_tabs, context.StoryAssets, context.Texture, highlight, SwitchTab);
        }

        if (_page == PageSystem) RenderSystem(context);
        else if (_page == PageSettings) RenderSettings(context);
        else if (_page == PageHelp) RenderHelp(context);
        else RenderSaveSlots(context);

        RenderModals(context);
    }

    private void RenderSystem(SystemPanelContext context)
    {
        var actions = new List<(string Label, Action Action)>
        {
            ("保存游戏", () => ShowPage(PageSave)),
            ("读取存档", () => ShowPage(PageLoad)),
            ("设置", () => ShowPage(PageSettings)),
            ("操作帮助  F1", () => ShowPage(PageHelp)),
            ("返回主菜单", () =>
            {
                if (context.ExitToTitle is { } exit) exit();
                else GD.Print("[menu] 返回主菜单还没接（标题页流程未迁移）");
            }),
        };
        var gap = Math.Min(95f, (398f - 66f) / Math.Max(1, actions.Count - 1));
        for (var index = 0; index < actions.Count; index += 1)
        {
            var (label, action) = actions[index];
            var button = PanelGfx.Hit(330f, 16f + index * gap, 300f, 66f, action, _content);
            if (label == "设置") button.Name = "OpenSettings";
            if (label == "操作帮助  F1") button.Name = "OpenHelp";
            PanelGfx.MenuButton(context.Texture, button);
            PanelGfx.MenuCaption(label, 150f, 33f, 288f, 22, GameTheme.PrimaryText, button);
        }
    }

    // 与 settings.svg 顶部的一排图标对应。按钮名同时供设置页自检使用。
    private enum Setting
    {
        Music, Effects, Fps, HighRefresh, Weather, Fullscreen,
        Critical, Haptics, MoveStyle, EditLayout, AutoPickup, AutoPotion,
    }

    private void RenderSettings(SystemPanelContext context)
    {
        var rows = new Control { Name = "Settings", Size = ContentSize, MouseFilter = MouseFilterEnum.Ignore };
        _content.AddChild(rows);

        const float left = 0f, right = 486f, width = 474f;
        const float inset = 22f, rowWidth = width - 2 * inset, rowHeight = 58f;
        var atlas = context.Asset("settings-controls") is { } path ? context.Texture(path) : null;
        // 图集按两倍分辨率绘制，以下坐标使用设计尺寸。
        AtlasTexture? Slice(int x, int y, int w, int h) => atlas is null ? null : new AtlasTexture
        {
            Atlas = atlas, Region = new Rect2(x * 2, y * 2, w * 2, h * 2), FilterClip = true,
        };

        var off = Slice(0, 32, 80, 40);
        var on = Slice(80, 32, 80, 40);
        var choice = Slice(160, 32, 172, 40);
        var ornament = Slice(0, 72, 136, 24);

        static TextureRect Art(Control parent, Texture2D? texture, float x, float y, bool flip = false)
        {
            var image = new TextureRect
            {
                Texture = texture, Position = new Vector2(x, y),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, TextureFilter = TextureFilterEnum.Linear,
                FlipH = flip, MouseFilter = MouseFilterEnum.Ignore,
            };
            parent.AddChild(image);
            image.Size = (texture?.GetSize() ?? Vector2.Zero) / 2;
            return image;
        }

        void Section(float x, string title)
        {
            PanelGfx.Border(context.Texture, context.Asset, x, 0, width, ContentSize.Y, rows);
            Art(rows, ornament, x + 32, 22);
            Art(rows, ornament, x + width - 168, 22, flip: true);
            PanelGfx.CenteredAt(title, x + width / 2f, 34, 148, 23, GameTheme.PrimaryText, rows);
            PanelGfx.Fill(x + inset, 59, rowWidth, 1, new Color("#c5ae8d88"), rows);
        }

        using var hover = new StyleBoxFlat { BgColor = new Color("#e6dcc514") };
        using var pressed = new StyleBoxFlat { BgColor = new Color("#e6dcc52c") };
        Button Row(float x, int index, Setting setting, string title, Action change, string? hint = null)
        {
            var top = 60 + index * rowHeight;
            var button = PanelGfx.Hit(x + inset, top, rowWidth, rowHeight, change, rows);
            button.Name = setting.ToString();
            button.AddThemeStyleboxOverride("hover", hover);
            button.AddThemeStyleboxOverride("pressed", pressed);
            if (index > 0) PanelGfx.Fill(0, 0, rowWidth, 1, new Color("#dac5a62d"), button);
            Art(button, Slice((int)setting * 32, 0, 32, 32), 8, 13);
            PanelGfx.Text(title, 54, hint is null ? 14 : 3, 20, GameTheme.PrimaryText, button);
            if (hint is not null) PanelGfx.Text(hint, 54, 31, 14, GameTheme.SecondaryText, button);
            return button;
        }

        void Toggle(float x, int index, Setting setting, string title, Func<bool> read, Action<bool> change)
        {
            var button = Row(x, index, setting, title, () => change(!read()));
            var indicator = Art(button, off, rowWidth - 86, 9);
            indicator.Name = "Switch";
            var caption = setting == Setting.HighRefresh || atlas is null
                ? PanelGfx.Right("", rowWidth - 102, 16, 17, GameTheme.SecondaryText, button, 142)
                : null;
            void RefreshValue()
            {
                var enabled = read();
                indicator.Texture = enabled ? on : off;
                if (caption is not null)
                    caption.Text = atlas is null ? (enabled ? "开启" : "关闭") : $"上限 {Engine.MaxFps} 帧";
            }
            RefreshValue();
            button.Pressed += RefreshValue;
        }

        void Choice(int index, Setting setting, string title, Func<string> read, Action change, string? hint = null)
        {
            var button = Row(right, index, setting, title, change, hint);
            Art(button, choice, rowWidth - 178, 9);
            var label = PanelGfx.MenuCaption(read(), rowWidth - 100, 29, 140, 18, GameTheme.PrimaryText, button);
            button.Pressed += () => label.Text = read();
        }

        Section(left, "声音与显示");
        Section(right, "战斗与操作");
        if (context.Audio is { } audio)
        {
            Toggle(left, 0, Setting.Music, "音乐", () => audio.Music, value => context.SetAudio?.Invoke("music", value));
            Toggle(left, 1, Setting.Effects, "音效", () => audio.Effects, value => context.SetAudio?.Invoke("effects", value));
        }

        if (context.Display is { } display)
        {
            Toggle(left, 2, Setting.Fps, "显示帧率", () => display.Fps, display.SetFps);
            Toggle(left, 3, Setting.HighRefresh, "高帧率", () => display.HighRefresh, value =>
            {
                display.SetHighRefresh(value);
                var summary = Inotia4.Application.Main.ApplyHighRefresh(value);
                context.Notice?.Invoke(summary);
            });
            Toggle(left, 4, Setting.Weather, "天气效果", () => display.Weather, display.SetWeather);
            Toggle(right, 0, Setting.Critical, "暴击光效", () => display.CriticalDecorations, display.SetCriticalDecorations);
            Toggle(right, 1, Setting.Haptics, "震动反馈", () => display.Haptics, display.SetHaptics);
        }

        Toggle(left, 5, Setting.Fullscreen, "全屏显示",
            () => DisplayServer.WindowGetMode() is DisplayServer.WindowMode.ExclusiveFullscreen or DisplayServer.WindowMode.Fullscreen,
            value => DisplayServer.WindowSetMode(value ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed));

        if (context.Controls is { } controls)
            Choice(2, Setting.MoveStyle, "移动方式", () => ControlSettings.Describe(controls.MoveStyle),
                () => controls.SetMoveStyle(ControlSettings.Next(controls.MoveStyle)));
        Choice(3, Setting.EditLayout, "按键布局", () => "编辑键位", () => context.OpenControlEditor?.Invoke());

        if (context.Assists is { } assists)
        {
            Choice(4, Setting.AutoPickup, "附近自动拾取", () => assists.PickupLabel, assists.CyclePickup,
                "只筛选装备，走近可全部拾取");
            Choice(5, Setting.AutoPotion, "自动喝药", () => assists.PotionLabel, assists.CyclePotion,
                "当前角色使用，跳过锁定药水");
        }
    }

    private void RenderSaveSlots(SystemPanelContext context)
    {
        var loading = _page == PageLoad;

        var page = new Control
        {
            Name = "SavePage",
            Position = -ContentOrigin,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _content.AddChild(page);

        DrawTransferButtons(context, page);
        PanelGfx.CenteredAt(TransferTitle(loading), DesignWidth / 2f, 24f, 720f, 28,
            GameTheme.SecondaryText, page);

        var origin = SaveBoard.Origin(DesignWidth);

        DrawRow(context, origin.X, SaveBoard.AutoTop, RowOf(context, SaveSlotRef.Auto, loading), page);

        var scroll = SaveRowView.CreateList(origin.X, page, out var rows);
        var slots = SaveBoard.NewestFirstSlots(slot => context.Slots.Peek(slot));
        for (var index = 0; index < slots.Length; index += 1)
        {
            var row = RowOf(context, slots[index], loading);
            var top = index * SaveBoard.RowStep;
            DrawRow(context, 0f, top, row, rows);
        }

        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _slotsScroll);
        scroll.GetVScrollBar().ValueChanged += value => _slotsScroll = (int)value;
    }

    private SaveRowView.Row RowOf(SystemPanelContext context, SaveSlotRef reference, bool loading)
    {
        var reading = context.Slots.Peek(reference);
        var title = SaveBoard.RowTitle(reference, reading);
        var auto = reference.IsAuto;

        if (_transfer != TransferMode.None)
            return new SaveRowView.Row(reading, TransferAction(context, reference, reading), title, auto);

        Action? action;
        if (loading)
            action = reading is SlotSummaryReading.Ok ? () => RequestLoad(reference) : null;
        else if (auto) action = null;
        else action = () => RequestSave(context, reference);

        var delete = reading switch
        {
            SlotSummaryReading.Ok when !auto => (Action?)(() => RequestDelete(context, reference)),
            SlotSummaryReading.Unreadable when !auto => () => RequestDelete(context, reference),
            _ => null,
        };

        return new SaveRowView.Row(reading, action, title, auto, delete);
    }

    private void DrawRow(SystemPanelContext context, float originX, float top, SaveRowView.Row row,
        Control? parent = null)
    {
        SaveRowView.Draw(context.Texture, context.StoryAsset("save-slot"),
            originX, top, row, parent ?? _content);
    }

    private void RequestLoad(SaveSlotRef reference)
    {
        if (_context is not { } context) return;
        if (context.Slots.Peek(reference) is not SlotSummaryReading.Ok) return;
        _loadConfirm = reference;
        Render();
    }

    /// <summary>点一个手动槽：空槽直接存，已有存档先问一次再覆盖（不可逆操作都要先确认）。</summary>
    private void RequestSave(SystemPanelContext context, SaveSlotRef reference, bool boundSlot = false)
    {
        if (reference.IsAuto) return;
        _savingBoundSlot = boundSlot;
        if (context.Slots.CanSaveWithoutConfirmation(reference))
        {
            SaveToSlot(context, reference);
            return;
        }
        _saveConfirm = reference;
        Render();
    }

    private void SaveToSlot(SystemPanelContext context, SaveSlotRef reference)
    {
        if (reference.IsAuto) return;
        try
        {
            if (context.Capture() is not { } captured)
            {
                _notice = SaveUnavailable;
                Render();
                return;
            }
            context.Slots.Write(reference, captured);
            context.Saved?.Invoke(reference);
            if (_savingBoundSlot)
            {
                Close();
                context.Notice?.Invoke($"已保存到{SaveGameStore.SaveSlotLabel(reference)}");
                return;
            }
            _notice = SaveDone;
        }
        catch (Exception error)
        {
            GD.PushWarning("存档写入失败：", error.Message);
            _notice = SaveFailed;
        }
        Render();
    }

    private void RequestDelete(SystemPanelContext context, SaveSlotRef reference)
    {
        if (reference.IsAuto) return;
        if (context.Slots.Peek(reference) is SlotSummaryReading.Empty) return;
        _deleteConfirm = reference;
        Render();
    }

    private void DeleteSlot(SystemPanelContext context, SaveSlotRef reference)
    {
        try
        {
            context.Slots.Erase(reference);
            context.Deleted?.Invoke(reference);
        }
        catch (Exception error)
        {
            GD.PushWarning("删除存档失败：", error.Message);
            _notice = SaveFailed;
        }
        _deleteConfirm = null;
        Render();
    }

    private void RenderModals(SystemPanelContext context)
    {
        if (_notice is not null)
        {
            BeginModal();
            PanelGfx.NativeMessage(context.Texture, context.Asset, _notice,
                accept: () => { _notice = null; Render(); }, cancel: null, parent: _modal);
        }

        if (_loadConfirm is { } loadSlot)
        {
            BeginModal();
            PanelGfx.NativeMessage(context.Texture, context.Asset,
                "读取存档将丢失当前未保存的进度，确定读取？",
                accept: () => { _loadConfirm = null; LoadFromSlot(context, loadSlot); },
                cancel: () => { _loadConfirm = null; Render(); },
                parent: _modal);
        }

        if (_saveConfirm is { } saveSlot)
        {
            BeginModal();
            var label = SaveGameStore.SaveSlotLabel(saveSlot);
            var target = context.Slots.Peek(saveSlot) is SlotSummaryReading.Ok ok
                ? $"{label}（{ok.Summary.ClassName} Lv.{ok.Summary.Level}）"
                : label;
            PanelGfx.NativeMessage(context.Texture, context.Asset,
                $"确定覆盖{target}的存档？",
                accept: () => { _saveConfirm = null; SaveToSlot(context, saveSlot); },
                cancel: () => { _saveConfirm = null; if (_savingBoundSlot) Close(); else Render(); },
                parent: _modal);
        }

        if (_deleteConfirm is { } deleteSlot)
        {
            BeginModal();
            PanelGfx.NativeMessage(context.Texture, context.Asset,
                "删除后无法恢复，确定删除这个存档？",
                accept: () => DeleteSlot(context, deleteSlot),
                cancel: () => { _deleteConfirm = null; Render(); },
                parent: _modal);
        }
    }

    private void BeginModal()
    {
        var shield = new Control
        {
            Name = "Shield",
            MouseFilter = MouseFilterEnum.Stop,
        };
        _modal.AddChild(shield);
        shield.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private async void LoadFromSlot(SystemPanelContext context, SaveSlotRef reference)
    {
        var error = await context.Load(reference);
        if (error is not null)
        {
            _notice = error;
            Render();
        }
    }
}
