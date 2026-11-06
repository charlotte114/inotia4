using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain;
using InotiaStory.Domain.Audio;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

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
    Action? CloseRequested = null,
    /// <summary>返回主菜单（原版 <c>returnToMenu</c>）；标题页没接时是 null，按钮退化为提示。</summary>
    Action? ExitToTitle = null,
    /// <summary>画面开关（帧率显示、暴击光效）；原版 <c>displaySettings</c>。</summary>
    DisplaySettings? Display = null,
    /// <summary>操作方式偏好（移动方式）；原版 <c>controlSettings</c>。</summary>
    ControlSettings? Controls = null,
    /// <summary>音频偏好（音乐／音效两个开关）；原版 <c>audio.settings</c>。</summary>
    AudioSettings? Audio = null,
    /// <summary>切换音频开关后立刻重算循环轨（原版 <c>audio.setEnabled</c>）。</summary>
    Action<string, bool>? SetAudio = null,
    /// <summary>打开键位编辑器（原版 <c>openControlEditor</c>）。</summary>
    Action? OpenControlEditor = null)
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

    /// <summary>设置页的滚动偏移（原版 <c>settingsScroll</c>，只在游戏内菜单里有）。</summary>
    private float _settingsScroll;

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
        // 这一层自己必须忽略鼠标：它整块盖住 1024×640，默认的 STOP 会把页签、内容块上的
        // 所有按钮都挡在下面（点哪都没反应）；要挡点击时由 BeginModal 加的 Shield 负责。
        _modal = new Control
        {
            Name = "Modal",
            Size = new Vector2(DesignWidth, DesignHeight),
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
    }

    public bool IsOpen => Visible;

    /// <summary>自检用：把内容块里的坐标换算成视口坐标（模拟鼠标点在某个按钮上）。</summary>
    public Vector2 ContentPointToViewport(Vector2 point) => _content.GetGlobalTransformWithCanvas() * point;

    /// <summary>自检用：把整块画布的坐标换算成视口坐标（页签、存档板按画布摆）。</summary>
    public Vector2 CanvasPointToViewport(Vector2 point) => _tabs.GetGlobalTransformWithCanvas() * point;

    /// <summary>
    /// 暂时不画这块面板，但保持「开着」的状态（原版编辑键位时菜单本体不画）。
    /// 藏的是内部画布而不是节点本身——节点的 <see cref="IsOpen"/> 还要供流程判断用。
    /// </summary>
    public void SetSuppressed(bool suppressed) => _canvas.Visible = !suppressed;

    /// <summary>本组页在菜单里的页名（原版 <c>this.page==='system'|'save'|'load'</c>）。</summary>
    public const string PageSystem = "system";

    public const string PageSave = "save";

    public const string PageLoad = "load";

    /// <summary>设置页（原版 <c>this.page==='settings'</c>）：系统页签下的子页。</summary>
    public const string PageSettings = "settings";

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

    /// <summary>
    /// 顶部页签：系统页签留在本面板里换子页，其余页签交给场景层切页
    /// （原版 <c>renderNow</c> 的页签调的是全局 <c>show(page)</c>，不是面板自己的子页切换）。
    ///
    /// 之前把本面板的 <see cref="ShowPage"/> 直接传给页签：点「任务」会把 <c>_page</c>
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

        // 页签在系统页与设置页画（原版 renderNow 只排除 shop／crafting／save／load）；
        // 设置页算系统页签的一份子页，所以高亮的是「系统」那一格。
        if (_page is PageSystem or PageSettings)
        {
            var highlight = _page == PageSettings ? PageSystem : _page;
            MenuTabBar.Draw(_tabs, context.StoryAssets, context.Texture, highlight, SwitchTab);
        }

        // 关闭菜单（原版 renderNow 里每页都画的右上角叉）。
        // story-interface 的 assets 表里只有 close，没有 close-pressed（原版取到 undefined
        // 就不画按下态），所以这里也要容忍缺图。
        // 947 是按「画布宽 ≈ 1010」排的；本项目逻辑视口 960 宽，照搬会出界 38 像素。
        // 按 960 右对齐：960 - 51 - 13 = 896。
        var closeButton = PanelGfx.Hit(896f, 24f, 51f, 51f, () => context.CloseRequested?.Invoke(), _tabs);
        PanelGfx.Image(context.Texture, context.StoryAsset("close"), 0f, 0f, 51f, 51f, closeButton);
        if (PanelGfx.Image(context.Texture, context.StoryAsset("close-pressed"), 0f, 0f, 51f, 51f,
                closeButton) is { } closePressed)
            closePressed.Visible = false;

        if (_page == PageSystem) RenderSystem(context);
        else if (_page == PageSettings) RenderSettings(context);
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
            ("设置", () => ShowPage(PageSettings)),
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
            var button = PanelGfx.Hit(320f, 70f + index * gap, 300f, 66f, action, _content);
            PanelGfx.ButtonSkin(context.Texture, 300f, 66f, button);
            PanelGfx.CenteredAt(label, 150f, 33f, 288f, 22, Gold, button);
        }
    }

    /// <summary>
    /// 设置页（原版 <c>renderSettings</c>）：标题居中于内容块 x=473，行距 90，
    /// 条目挂在 960×431 的滚动区上，内容高 700（末尾是「操作设置」）。
    ///
    /// 次序照原版：音乐（80）、音效（170）、帧率显示（260）、暴击光效（350）、全屏（440）、
    /// 移动方式（530）、操作设置（620）。音乐／音效两行在原版带 <c>if(audio)</c> 守卫，
    /// 这里同样在音频层缺席时整行不画。
    /// </summary>
    private void RenderSettings(SystemPanelContext context)
    {
        PanelGfx.CenteredAt("环境设置", 473f, 15f + 14f, 200f, 29, new Color("#e2cb9e"), _content);

        var scroll = new ScrollContainer
        {
            Name = "Settings",
            Position = Vector2.Zero,
            Size = new Vector2(ContentSize.X, ContentSize.Y),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _content.AddChild(scroll);

        var content = new Control
        {
            CustomMinimumSize = new Vector2(ContentSize.X, 700f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(content);

        var display = context.Display;
        var controls = context.Controls;
        var audio = context.Audio;

        // 音乐／音效：原版这两行读 audio.settings，点一下就翻转并立刻重算循环轨。
        if (audio is not null)
        {
            Row(content, context, "音乐", 80f, audio.Music ? "开启" : "关闭", () =>
            {
                context.SetAudio?.Invoke("music", !audio.Music);
                Render();
            });

            Row(content, context, "音效", 170f, audio.Effects ? "开启" : "关闭", () =>
            {
                context.SetAudio?.Invoke("effects", !audio.Effects);
                Render();
            });
        }

        // 帧率显示（默认开）
        Row(content, context, "帧率显示", 260f, display?.Fps != false ? "开启" : "关闭",
            () =>
            {
                if (display is null) return;
                display.SetFps(!display.Fps);
                Render();
            });

        // 暴击光效（默认开）
        Row(content, context, "暴击光效", 350f, display?.CriticalDecorations != false ? "开启" : "关闭",
            () =>
            {
                if (display is null) return;
                display.SetCriticalDecorations(!display.CriticalDecorations);
                Render();
            });

        // 全屏：桌面窗口能力，走 DisplayServer；原版浏览器用的是 Fullscreen API。
        var mode = DisplayServer.WindowGetMode();
        var fullscreen = mode is DisplayServer.WindowMode.ExclusiveFullscreen or DisplayServer.WindowMode.Fullscreen;
        Row(content, context, "全屏", 440f, fullscreen ? "开启" : "关闭", () =>
        {
            DisplayServer.WindowSetMode(fullscreen
                ? DisplayServer.WindowMode.Windowed
                : DisplayServer.WindowMode.Fullscreen);
            Render();
        });

        // 移动方式：虚拟摇杆 / 十字按键
        var dpad = controls?.MoveStyle == MoveControlStyle.Dpad;
        Row(content, context, "移动方式", 530f, dpad ? "十字按键" : "虚拟摇杆", () =>
        {
            if (controls is null) return;
            controls.SetMoveStyle(dpad ? MoveControlStyle.Stick : MoveControlStyle.Dpad);
            Render();
        });

        // 操作设置：打开键位编辑器（原版 openControlEditor）
        var openEditor = PanelGfx.Hit(485f, 620f, 220f, 66f,
            () => context.OpenControlEditor?.Invoke(), content);
        PanelGfx.ButtonSkin(context.Texture, 220f, 66f, openEditor);
        PanelGfx.CenteredAt("操作设置", 110f, 33f, 208f, 25, Gold, openEditor);

        scroll.ScrollVertical = (int)_settingsScroll;
        scroll.GetVScrollBar().ValueChanged += value => _settingsScroll = (float)value;
    }

    /// <summary>设置页的一行：左侧标签（x=260，25 号）与右侧 220×66 的开关按钮。</summary>
    private static void Row(Control content, SystemPanelContext context, string label, float top,
        string value, Action action)
    {
        PanelGfx.Text(label, 260f, top + 15f, 25, new Color("#e2cb9e"), content);
        var button = PanelGfx.Hit(485f, top, 220f, 66f, action, content);
        PanelGfx.ButtonSkin(context.Texture, 220f, 66f, button);
        PanelGfx.CenteredAt(value, 110f, 33f, 208f, 25, Gold, button);
    }

    /// <summary>
    /// 存档槽：自动存档固定一行置顶（读档页可读，存档页只展示；永远没有改名与删除），
    /// 十个手动槽放进滚动区；按写入时间倒序，最新的排最前，空槽排在后面。
    /// </summary>
    private void RenderSaveSlots(SystemPanelContext context)
    {
        var loading = _page == PageLoad;

        // 存档板按 1024×640 的整块画布摆（原版 renderSaveSlots 画在 surface 上：
        // 标题居中于 x=512、y=16，板面 668 宽居中、从 y=56 起，往下到 608）。
        // 内容块在 (32,172)，直接用它的坐标会把整块板往下推 172、往右推 32；
        // 这里套一个反向偏移的容器，让这一页继续按画布坐标算。
        var page = new Control
        {
            Name = "SavePage",
            Position = -ContentOrigin,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _content.AddChild(page);

        PanelGfx.CenteredAt(loading ? "读取存档" : "存档槽", DesignWidth / 2f, 16f, 400f, 28,
            new Color("#e2cb9e"), page);

        var origin = SaveBoard.Origin(DesignWidth);

        // 自动存档一行（saveBoardOrigin 的 y 就是它的 top）。
        DrawRow(context, origin.X, SaveBoard.AutoTop, RowOf(context, SaveSlotRef.Auto, loading), page);

        // 十个手动槽放进滚动区。
        var scroll = new ScrollContainer
        {
            Name = "Slots",
            Position = new Vector2(origin.X, SaveBoard.ListTop),
            Size = new Vector2(SaveBoard.PanelWidth, SaveBoard.ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        page.AddChild(scroll);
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
    private SaveRowView.Row RowOf(SystemPanelContext context, SaveSlotRef reference, bool loading)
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

        return new SaveRowView.Row(reading, action, title, auto, controls);
    }

    /// <summary>画一行存档。行画法在 <see cref="SaveRowView"/>（原版 drawSaveBoardRow 两处共用）。</summary>
    private void DrawRow(SystemPanelContext context, float originX, float top, SaveRowView.Row row,
        Control? parent = null)
    {
        SaveRowView.Draw(context.Texture, context.StoryAsset("save-slot"), context.StoryAsset("save-empty"),
            originX, top, row, parent ?? _content);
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
            MaxLength = SaveGameStore.SaveNameMaxLength,
            Alignment = HorizontalAlignment.Center,
        };
        edit.AddThemeFontSizeOverride("font_size", 20);
        // 原版输入时就过滤：玩家不会先看到会被悄悄丢掉的字符。
        edit.TextChanged += value =>
        {
            var filtered = SaveGameStore.SanitizeSaveName(value);
            if (filtered != value)
            {
                edit.Text = filtered;
                edit.CaretColumn = filtered.Length;
            }
        };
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
}
