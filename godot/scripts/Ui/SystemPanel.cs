using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain;
using InotiaStory.Domain.Content;

namespace InotiaStory.Ui;

/// <summary>系统／存档页要用的外部依赖。存与读都由场景层完成：捕获口只有一个
/// （原版 <c>captureSaveRecord</c>），读档是「准备→恢复→进图」一条龙（原版 <c>resumeSlot</c>）。</summary>
public sealed record SystemPanelContext(
    SaveSlots Slots,
    MenuPanelsCatalog Panels,
    IReadOnlyDictionary<string, string> StoryAssets,
    Func<string, Texture2D?> Texture,
    /// <summary>摘要与快照的唯一捕获口；返回 null 表示当前不能存（原版 <c>captured.ok===false</c>）。</summary>
    Func<SaveGame?> Capture,
    /// <summary>读一个槽：场景层校验、恢复会话并进图。成功返回 null，失败返回提示文本。</summary>
    Func<SaveSlotRef, string?> Load,
    /// <summary>手动保存成功（原版记 <c>app.saveSlot</c>）。</summary>
    Action<SaveSlotRef>? Saved = null,
    /// <summary>删除了某个手动槽且它正是当前槽（原版清 <c>app.saveSlot</c>）。</summary>
    Action<SaveSlotRef>? Deleted = null,
    Action<string>? ShowPage = null,
    Action? CloseRequested = null)
{
    public string? Asset(string key) => Panels.Asset(key);

    public string? StoryAsset(string key) => StoryAssets.GetValueOrDefault(key);
}

/// <summary>
/// 系统页与其下的存档槽／读取存档页，对照 <c>src/ui/story-ui.ts</c> 的
/// <c>renderSystem</c>／<c>renderSaveSlots</c>／<c>saveRow</c> 与一系列确认弹层。
/// 存档槽版面照 <c>src/ui/phaser/save-board.ts</c>（几何与行绘制搬进了
/// <see cref="SaveBoard"/>）：面板 668×530 居中、行框 668×184，面板不画底图，
/// 界面的样子全来自三张行框图。
/// </summary>
public partial class SystemPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    /// <summary>存档结果提示，原版取文本表 35331／35332／35342 条。</summary>
    private const string SaveDone = "保存成功";

    private const string SaveFailed = "保存失败";

    private const string SaveUnavailable = "在当前的地图中无法进行存档。";

    private SystemPanelContext? _context;

    private Control _canvas = null!;

    private Control _content = null!;

    private Control _tabs = null!;

    private Control _modal = null!;

    private ColorRect _backdrop = null!;

    /// <summary>当前页：system／save／load（原版 <c>this.page</c>）。</summary>
    private string _page = "system";

    /// <summary>三种不可逆操作各自停在哪个槽上（原版 loadConfirm／saveConfirm／deleteConfirm）。</summary>
    private SaveSlotRef? _loadConfirm;

    private SaveSlotRef? _saveConfirm;

    private SaveSlotRef? _deleteConfirm;

    /// <summary>改名停在哪个槽（原版 renameRef）。</summary>
    private SaveSlotRef? _renameRef;

    /// <summary>提示条与提示弹层（原版 notice／itemNotice）。</summary>
    private string? _notice;

    /// <summary>滚动偏移：重画时恢复（原版 scrollOffsets 的 'slots' 项）。</summary>
    private int _slotsScroll;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);

        _backdrop = new ColorRect
        {
            Name = "Backdrop",
            Color = new Color(0f, 0f, 0f, .65f),
            MouseFilter = MouseFilterEnum.Ignore,
            Size = new Vector2(DesignWidth, DesignHeight),
        };
        _canvas.AddChild(_backdrop);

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

        // 弹层另起一层、盖在内容上（原版 beginModal + modal.clear()）。
        _modal = new Control { Name = "Modal", Size = new Vector2(DesignWidth, DesignHeight) };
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
    }

    public bool IsOpen => Visible;

    /// <summary>本组页在菜单里的页名（原版 <c>this.page==='system'|'save'|'load'</c>）。</summary>
    public const string PageSystem = "system";

    public const string PageSave = "save";

    public const string PageLoad = "load";

    public void Open(SystemPanelContext context, string page)
    {
        _context = context;
        _page = page;
        _loadConfirm = _saveConfirm = _deleteConfirm = _renameRef = null;
        _notice = null;
        _slotsScroll = 0;
        Visible = true;
        LayoutCanvas();
        Render();
    }

    /// <summary>页签切换入口（原版 <c>show(page)</c>）。</summary>
    public void ShowPage(string page)
    {
        _page = page;
        _loadConfirm = _saveConfirm = _deleteConfirm = _renameRef = null;
        _notice = null;
        _slotsScroll = 0;
        Render();
    }

    public void Close()
    {
        Visible = false;
        _page = PageSystem;
        _loadConfirm = _saveConfirm = _deleteConfirm = _renameRef = null;
        _notice = null;
    }

    /// <summary>存读档之后由场景层调用：收起全部确认态并重画。</summary>
    public void Refresh()
    {
        if (!Visible) return;
        _loadConfirm = _saveConfirm = _deleteConfirm = null;
        Render();
    }

    // ---------------------------------------------------------------- render

    private void Render()
    {
        if (_context is not { } context) return;
        PanelGfx.Clear(_tabs);
        PanelGfx.Clear(_content);
        PanelGfx.Clear(_modal);

        // 页签只在系统页画：save／load 两页没有页签（原版 renderNow 的排除条件）。
        if (_page == PageSystem)
            MenuTabBar.Draw(_tabs, context.StoryAssets, context.Texture, PageSystem, ShowPage);

        // 关闭菜单（原版 renderNow 里每页都画的右上角叉）。
        var closeButton = PanelGfx.Hit(947f, 24f, 51f, 51f, () => context.CloseRequested?.Invoke(), _tabs);
        PanelGfx.Image(context.Texture, context.StoryAsset("close"), 0f, 0f, 51f, 51f, closeButton);
        PanelGfx.Image(context.Texture, context.StoryAsset("close-pressed"), 0f, 0f, 51f, 51f, closeButton)!.Visible = false;

        if (_page == PageSystem) RenderSystem(context);
        else RenderSaveSlots(context);

        RenderModals(context);
    }

    /// <summary>系统页：保存／读取／设置／返回主菜单，一列按钮，间距按条数收缩。</summary>
    private void RenderSystem(SystemPanelContext context)
    {
        // 原版还有「调试」（GM 打开才出现）；Godot 版还没有 GM 面板，缺席。
        var actions = new List<(string Label, Action Action)>
        {
            ("保存游戏", () => ShowPage(PageSave)),
            ("读取存档", () => ShowPage(PageLoad)),
            // 设置页还没搬（声音／画面／操作）；条目先按原样列出，点了如实告知。
            ("设置", () => GD.Print("[menu] 设置页还没搬（见 PORTING.md 待迁移清单）")),
            ("返回主菜单", () => GD.Print("[menu] 返回主菜单还没搬（标题页流程未迁移）")),
        };
        var gap = Math.Min(95f, (398f - 66f) / Math.Max(1, actions.Count - 1));
        for (var index = 0; index < actions.Count; index += 1)
        {
            var (label, action) = actions[index];
            var button = PanelGfx.Hit(320f, 70f + index * gap, 300f, 66f, action, _content);
            PanelGfx.ButtonSkin(context.Texture, 300f, 66f, button);
            PanelGfx.CenteredAt(label, 150f, 33f, 288f, 22, Gold, button);
        }
    }

    /// <summary>
    /// 存档槽：自动存档固定一行置顶（读档页可读，存档页只展示；永远没有改名与删除），
    /// 十个手动槽放进滚动区；按写入时间倒序，最新的排最前，空槽排在后面。
    /// </summary>
    private void RenderSaveSlots(SystemPanelContext context)
    {
        var loading = _page == PageLoad;
        PanelGfx.CenteredAt(loading ? "读取存档" : "存档槽", ContentSize.X / 2f, 16f, 400f, 28,
            new Color("#e2cb9e"), _content);

        var origin = SaveBoard.Origin(DesignWidth);

        // 自动存档一行（相对内容块定位；saveBoardOrigin 的 y 就是它的 top）。
        DrawRow(context, origin.X, SaveBoard.AutoTop, RowOf(context, SaveSlotRef.Auto, loading));

        // 十个手动槽放进滚动区。
        var scroll = new ScrollContainer
        {
            Name = "Slots",
            Position = new Vector2(origin.X, SaveBoard.ListTop),
            Size = new Vector2(SaveBoard.PanelWidth, SaveBoard.ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _content.AddChild(scroll);
        var rows = new Control
        {
            CustomMinimumSize = new Vector2(SaveBoard.PanelWidth,
                (SaveGameStore.ManualSaveSlotCount - 1) * SaveBoard.RowStep + SaveBoard.FrameHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);

        var slots = SaveBoard.NewestFirstSlots(slot => context.Slots.Peek(slot));
        for (var index = 0; index < slots.Length; index += 1)
        {
            var row = RowOf(context, slots[index], loading);
            var top = index * SaveBoard.RowStep;
            DrawRow(context, 0f, top, row, rows);
        }

        scroll.ScrollVertical = _slotsScroll;
        // 重画不丢滚动位置：滚到哪记到哪（原版 captureScroll / scrollOffsets 同一口径）。
        scroll.GetVScrollBar().ValueChanged += value => _slotsScroll = (int)value;
    }

    /// <summary>一行存档的读数、动作与行内控件；自动槽在存档页没有动作（原版 saveRow）。</summary>
    private SaveBoardRow RowOf(SystemPanelContext context, SaveSlotRef reference, bool loading)
    {
        var reading = context.Slots.Peek(reference);
        var title = SaveBoard.RowTitle(reference, reading);
        var auto = reference.IsAuto;

        Action? action;
        if (loading)
            action = reading is SlotSummaryReading.Ok ? () => RequestLoad(reference) : null;
        else if (auto) action = null;
        else action = () => RequestSave(context, reference);

        var slotLabel = SaveGameStore.SaveSlotLabel(reference);
        List<(string Text, string Label, Action Action)>? controls = reading switch
        {
            SlotSummaryReading.Ok when !auto =>
            [
                ("改名", $"{slotLabel} 改名", () => RequestRename(context, reference)),
                ("删除", $"{slotLabel} 删除", () => RequestDelete(context, reference)),
            ],
            SlotSummaryReading.Unreadable when !auto =>
            [
                ("删除", $"{slotLabel} 删除", () => RequestDelete(context, reference)),
            ],
            _ => null,
        };

        return new SaveBoardRow(reading, action, slotLabel, title, auto, controls);
    }

    private sealed record SaveBoardRow(
        SlotSummaryReading Reading,
        Action? Action,
        string Label,
        string Title,
        bool Auto,
        List<(string Text, string Label, Action Action)>? Controls);

    /// <summary>画一行存档（原版 <c>drawSaveBoardRow</c>）。<paramref name="originX"/> 是行框左缘，
    /// <paramref name="top"/> 是行框顶；画进滚动区时坐标相对容器。</summary>
    private void DrawRow(SystemPanelContext context, float originX, float top, SaveBoardRow row,
        Control? parent = null)
    {
        parent ??= _content;
        var texture = context.Texture;
        PanelGfx.Image(texture, context.StoryAsset("save-slot"), originX, top,
            SaveBoard.FrameWidth, SaveBoard.FrameHeight, parent);
        var left = originX + SaveBoard.RowInset;
        var bottom = top + SaveBoard.RowInset;

        if (row.Reading is SlotSummaryReading.Ok ok)
        {
            var summary = ok.Summary;
            // 立绘只给高度，宽度按原图比例：人物页立绘是竖幅的胸像。
            var portraitPath = summary.Portrait;
            if (portraitPath is { Length: > 0 } && texture(portraitPath) is { } portrait)
            {
                var width = portrait.GetHeight() > 0
                    ? SaveBoard.PortraitHeight * portrait.GetWidth() / portrait.GetHeight()
                    : 0f;
                PanelGfx.Image(texture, portraitPath, left + 20f, bottom + 12f, width,
                    SaveBoard.PortraitHeight, parent);
            }

            PanelGfx.Text(row.Title, left + 170f, bottom + 14f, 22, SlotTextColor, parent);
            PanelGfx.Text(summary.MapName, left + 170f, bottom + 48f, 20, SlotTextColor, parent);
            PanelGfx.Text($"LV.{summary.Level} · {summary.ClassName}", left + 170f, bottom + 78f, 18,
                SlotTextColor, parent);
            var savedAt = SaveBoard.FormatSavedAt(summary.SavedAt);
            if (savedAt.Length > 0)
                PanelGfx.Text(savedAt, left + 170f, bottom + 106f, 18, SlotTimeTextColor, parent);
        }
        else
        {
            PanelGfx.Image(texture, context.StoryAsset("save-empty"),
                originX + (SaveBoard.PanelWidth - SaveBoard.EmptyWidth) / 2f,
                top + (SaveBoard.FrameHeight - SaveBoard.EmptyHeight) / 2f,
                SaveBoard.EmptyWidth, SaveBoard.EmptyHeight, parent);
            // 空槽由 EMPTY 图本身表示；只有自动槽还需要名字，手动槽不再重复写「存档槽 N」。
            if (row.Auto)
                PanelGfx.Text(row.Title, left + 170f, bottom + 58f, 22, SlotTextColor, parent);
        }

        if (row.Action is not null)
        {
            var width = row.Controls is { Count: > 0 } ? SaveBoard.RowWidth - SaveBoard.ControlColumn : SaveBoard.RowWidth;
            PanelGfx.Hit(left, bottom, width, SaveBoard.RowHeight, row.Action, parent);
        }

        if (row.Controls is not { } controls) return;
        for (var index = 0; index < controls.Count; index += 1)
        {
            var (text, label, action) = controls[index];
            var x = left + SaveBoard.RowWidth - SaveBoard.ControlWidth;
            var y = bottom + (index == 0 ? 20f : 76f);
            var button = PanelGfx.Hit(x, y, SaveBoard.ControlWidth, 44f, action, parent);
            PanelGfx.ButtonSkin(texture, SaveBoard.ControlWidth, 44f, button);
            PanelGfx.CenteredAt(text, SaveBoard.ControlWidth / 2f, 22f, SaveBoard.ControlWidth - 8f, 20,
                new Color("#f3deb0"), button);
            button.TooltipText = label;
        }
    }

    // ---------------------------------------------------------------- actions

    private void RequestLoad(SaveSlotRef reference)
    {
        if (_context is not { } context) return;
        if (context.Slots.Peek(reference) is not SlotSummaryReading.Ok) return;
        _loadConfirm = reference;
        Render();
    }

    /// <summary>点一个手动槽：空槽直接存，已有存档先问一次再覆盖（原版对不可逆操作用是／否确认）。</summary>
    private void RequestSave(SystemPanelContext context, SaveSlotRef reference)
    {
        if (reference.IsAuto) return;
        if (context.Slots.Peek(reference) is SlotSummaryReading.Empty)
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
        var captured = context.Capture();
        if (captured is null)
        {
            _notice = SaveUnavailable;
            Render();
            return;
        }
        try
        {
            context.Slots.Write(reference, captured);
            context.Saved?.Invoke(reference);
            _notice = SaveDone;
        }
        catch (Exception error)
        {
            GD.PushWarning("存档写入失败：", error.Message);
            _notice = SaveFailed;
        }
        Render();
    }

    /// <summary>删除手动存档；删掉的正是当前槽时由场景层清掉当前槽记录。</summary>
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

    /// <summary>改名：确认后只改摘要里的名字（清洗在 <see cref="SaveSlots.Rename"/> 里）。</summary>
    private void RequestRename(SystemPanelContext context, SaveSlotRef reference)
    {
        if (reference.IsAuto) return;
        if (context.Slots.Peek(reference) is not SlotSummaryReading.Ok ok) return;
        _renameRef = reference;
        Render();
        // 输入框在弹层里现起，初始值用现在的名字（原版 prompt.show({initial})）。
        if (_modal.FindChild("RenameEdit", true, false) is not LineEdit edit) return;
        edit.GrabFocus();
        edit.SelectAll();
        edit.CaretColumn = (ok.Summary.Name ?? "").Length;
    }

    private void ApplyRename(SystemPanelContext context, SaveSlotRef reference, string? value)
    {
        if (value is not null)
        {
            try { context.Slots.Rename(reference, value); }
            catch (Exception error) { GD.PushWarning("存档改名失败：", error.Message); }
        }
        _renameRef = null;
        Render();
    }

    // ---------------------------------------------------------------- modals

    /// <summary>确认弹层与提示（原版 renderNow 末尾那一串 if）。</summary>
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
            PanelGfx.NativeMessage(context.Texture, context.Asset,
                "这个存档槽里已经有存档，确定覆盖？",
                accept: () => { _saveConfirm = null; SaveToSlot(context, saveSlot); },
                cancel: () => { _saveConfirm = null; Render(); },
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

        if (_renameRef is { } renameSlot)
        {
            BeginModal();
            RenderRenameModal(context, renameSlot);
        }
    }

    /// <summary>改名弹层：弹层框 + 标题 + 输入框 + 是／否（原版 prompt.show({title:'存档名称'})）。</summary>
    private void RenderRenameModal(SystemPanelContext context, SaveSlotRef reference)
    {
        const float width = 480f, height = 200f;
        var box = new Control
        {
            Name = "RenameBox",
            Position = new Vector2((DesignWidth - width) / 2f, (DesignHeight - height) / 2f),
            Size = new Vector2(width, height),
        };
        _modal.AddChild(box);
        PanelGfx.PopupPanel(context.Texture, context.Asset, width, height, box);

        PanelGfx.CenteredAt("存档名称", width / 2f, 36f, width - 40f, 22, new Color("#e2cb9e"), box);

        var reading = context.Slots.Peek(reference);
        var initial = reading is SlotSummaryReading.Ok ok ? ok.Summary.Name ?? "" : "";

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

        PanelGfx.NativeImageButton(context.Texture, context.Asset, "message-yes",
            width / 2f - 150f, height - 62f, 120f, 44f,
            () => ApplyRename(context, reference, edit.Text), box);
        PanelGfx.NativeImageButton(context.Texture, context.Asset, "message-no",
            width / 2f + 30f, height - 62f, 120f, 44f,
            () => ApplyRename(context, reference, null), box);
    }

    /// <summary>弹层底：挡板先加，横带后加（原版 beginModal）。</summary>
    private void BeginModal()
    {
        var shield = new Control
        {
            Name = "Shield",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Stop,
        };
        _modal.AddChild(shield);
    }

    /// <summary>读档：交给场景层，成功面板随场景收尾，失败把提示摆出来（原版 loadFromSlot 的 catch）。</summary>
    private void LoadFromSlot(SystemPanelContext context, SaveSlotRef reference)
    {
        var error = context.Load(reference);
        if (error is not null)
        {
            _notice = error;
            Render();
        }
    }

    private static readonly Color Gold = new("#f3deb0");

    private static readonly Color SlotTextColor = new(SaveBoard.SlotTextHex);

    private static readonly Color SlotTimeTextColor = new(SaveBoard.SlotTimeTextHex);
}
