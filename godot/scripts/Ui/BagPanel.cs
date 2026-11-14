using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

/// <summary>
/// 背包面板要用的外部依赖。<see cref="Member"/> 是当前选中的队员（原版 <c>selectedMemberId</c>）：
/// 装备槽、穿脱与判定都按这位成员的 owner 走。<see cref="Shops"/> 只为那张「带防具称呼」的
/// 十五档表，说明正文的标题前缀按它拼（「太古的」「死亡」这些）。<see cref="Bar"/> 是当前成员的
/// 快捷栏（技能与物品共用那十二格），<see cref="Skills"/> 与 <see cref="ControlSkin"/> 只给登记屏用。
/// </summary>
public sealed record BagPanelContext(
    Bag Bag,
    ItemCatalog Items,
    CharacterStatsCatalog Stats,
    ShopCatalog Shops,
    MenuPanelsCatalog Panels,
    IReadOnlyDictionary<string, string> StoryAssets,
    PartyMemberView Member,
    Func<int> Money,
    IReadOnlyDictionary<string, string> ClassNames,
    Func<string, Texture2D?> Texture,
    ShortcutBar Bar,
    SkillCatalog Skills,
    ControlSkinCatalog ControlSkin,
    IReadOnlyList<string> MemberIds,
    Func<string, string?> MemberIconOf,
    Action<string>? SelectMember = null,
    Action? Changed = null,
    Action<string>? ShowPage = null,
    Action<string>? UiSound = null,
    PartyRoster? Party = null,
    Func<string>? ReviveTarget = null,
    /// <summary>用神灯成功（原版 <c>confirmOperation</c> 的 merchant 分支：场景接着召唤神灯商人）。</summary>
    Action<string>? Recruited = null,
    Func<string, RecoveryResult>? UseRecovery = null,
    Action? MerchantSummoned = null)
{
    public string? Asset(string key) => Panels.Asset(key);

    /// <summary>装备分区与穿脱判定的 owner（原版 <c>selectedMemberId</c>）。</summary>
    public string Owner => Member.Id;

    public bool IsPlayer => Member.IsPlayer;

    public string ClassId => Member.ClassId;

    public string ClassName => Member.ClassName;

    public int Level => Member.Level;
}


/// <summary>
/// 背包页。版面按 的参考像素逐一摆放：左栏装十个装备槽与人物预览，
/// 右栏是四列网格 + 六格分类列 + 金额，点物品在对面那一栏盖出说明面板。
///
/// 与原版（原版 + 图集）的差别只在「怎么画」：这里用 Godot 的 TextureRect／Label／Button
/// 按同一批 UI 素材（<c>menu-panels.json</c> 的 assets）逐块贴，没有图集，也没有 原版的容器树。
/// 布局数值、绘制次序、按钮落点都与原版一致，所以两种实现的画面应当是同一个版面。
/// </summary>
public partial class BagPanel : Control
{
    /// <summary>原版 1024×640 的画布：内容块 (32,172) 起、960×431。</summary>
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    /// <summary>原版默认文字色 <c>GOLD</c>。</summary>
    private static readonly Color Gold = new("#f3deb0");

    private static readonly Color White = new("#ffffff");

    private static readonly Color LevelText = new("#e2cb9e");

    private BagPanelContext? _context;

    private Control _canvas = null!;
    private Control _content = null!;
    private Control _overlay = null!;

    /// <summary>登记屏画在整块 1024×640 画布上（原版那是另一个 surface，深度 150），所以单独一层。</summary>
    private Control _screen = null!;

    /// <summary>顶部页签栏（原版画在 surface 上、内容块之外），单独一层便于每次重画清掉。</summary>
    private Control _tabs = null!;

    /// <summary>整屏遮罩。只建一次：先前每次重画都往画布上再叠一层全屏黑。</summary>
    /// <summary>弹层（丢弃框）。挂在画布上按设计坐标居中，重画时单独释放。</summary>
    private Control? _modal;

    private InventoryViewKind _filter = InventoryViewKind.All;
    private string? _selectedItem;
    private string _descSide = "left";
    private int _gridScroll;

    /// <summary>
    /// 当前页（用户要求的翻页，原版没有）。每页 <see cref="InventoryPaging.PageSize"/> 格，
    /// 底部一排翻页钮与「第 n / m 页」。换分类、整理之后格数会变，重画时按当前格数夹一次。
    /// </summary>
    private int _page;

    /// <summary>操作结果（「获得 X × 2」之类）。有内容时说明面板改显示它。</summary>
    private ItemResult? _itemResult;

    /// <summary>正在确认的丢弃操作：物品 id 与当前选中的数量。</summary>
    private (string Id, int Quantity)? _discard;

    /// <summary>正在确认学习的技能书（原版 <c>modalUse</c> 的「是否学习该技能？」，文本 35441）。</summary>
    private string? _learnConfirm;

    /// <summary>
    /// 正在登记的对象与当前组。非空时整页让位给登记屏（原版 <c>shortcutEdit</c>：
    /// 菜单整块隐藏，只留压暗的画面 + 六个圆槽）。
    /// </summary>
    private ShortcutEdit? _shortcutEdit;

    // ── 拖动 ──────────────────────────────────────────────────────────────

    /// <summary>
    /// 一个落点。原版的 <c>drops</c> 表：背包格子（页面 + 格号）、
    /// 装备槽（槽位名），测试时按控件当前全局矩形判命中——滚到哪儿、缩放到多少都自动跟着。
    /// </summary>
    private sealed class DropTarget
    {
        public Control Node = null!;
        public string? EntryId;
        public string? Slot;
        public InventoryViewKind? View;
        public int? Cell;
    }

    /// <summary>一次按住：原版 350 毫秒长按才变拖动，动超过 8 像素就当点击。</summary>
    private sealed class DragState
    {
        public string EntryId = string.Empty;
        public Vector2 Start;
        public float Held;
        public bool Active;
        public TextureRect? Ghost;
    }

    private readonly List<DropTarget> _drops = [];
    private DragState? _drag;

    /// <summary>长按判定阈值（秒）与抖动容差（设计像素），与原版 350ms / 8 一致。</summary>
    private const float DragHoldSeconds = .35f;

    private const float DragSlop = 8f;

    /// <summary>拖动时跟手的那张 72×72 图标，不透明度 .8。</summary>
    private const float DragGhostSize = 72f;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);
        // 手机横向比 3:2 宽时视口会变宽（stretch/aspect=expand），画布要钉在屏幕中央。
        DesignStage.Center(_canvas);

        // 页签栏（原版 surface 层）：内容块之上、弹层之下，每次重画清掉重建。
        _tabs = new Control
        {
            Name = "Tabs",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_tabs);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

        // 说明面板画在内容块之上：原版给它单独一层（深度 300），否则会被面板自己的黑底压住。
        _overlay = new Control
        {
            Name = "Overlay",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_overlay);

        // 登记屏（原版 shortcutScreen，深度 150）：与页内内容并列，但只在登记时出现。
        _screen = new Control
        {
            Name = "Screen",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_screen);

        Resized += LayoutCanvas;
        LayoutCanvas();
    }

    /// <summary>按 1024×640 设计画布等比铺开并居中。</summary>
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

    /// <summary>
    /// 上一次重画有没有画出左侧角色栏。原版只有在说明／结果面板确实盖住左栏时才省掉它；
    /// 用消耗品（结果明细为空、东西也用完了）时左栏必须照常画，否则角色和装备槽整块消失。
    /// 调试入口 <c>--baguse</c> 用它做断言。
    /// </summary>
    public bool LeftColumnDrawn { get; private set; }

    /// <summary>调试用：上一次 <see cref="DebugUse"/> 是不是把那一件用光了（同一实例已从背包消失）。</summary>
    public bool DebugUsedUp { get; private set; }

    /// <summary>本页在菜单里的页名（原版 <c>this.page==='bag'</c>），页签栏据此点亮自己。</summary>
    public const string Page = "bag";

    public void Open(BagPanelContext context)
    {
        _context = context;
        _selectedItem = null;
        _itemResult = null;
        _discard = null;
        _learnConfirm = null;
        _shortcutEdit = null;
        _filter = InventoryViewKind.All;
        _gridScroll = 0;
        Visible = true;
        LayoutCanvas();
        Render();
    }

    /// <summary>
    /// 调试入口：直接对某件物品执行「使用」（原版 <c>debugUse(entry, 'use')</c>）。
    /// 朝向按点背包格的口径摆到左栏，这样结果面板／说明面板的去留与真实操作一致。
    /// <paramref name="addIfMissing"/> 只在自检时用：背包里没有就先补一件。
    /// </summary>
    public ItemResult? DebugUse(string itemId, bool addIfMissing = false)
    {
        if (_context is not { } context) return null;

        // 参数是物品 id，背包里按实例 id 记账，这里先取第一件同物品的实例。
        var entry = context.Bag.Entries.FirstOrDefault(candidate => candidate.ItemId == itemId);
        if (entry is null && addIfMissing)
        {
            context.Bag.Add(itemId, 1);
            entry = context.Bag.Entries.FirstOrDefault(candidate => candidate.ItemId == itemId);
        }

        if (entry is null) return null;

        _selectedItem = entry.Id;
        _descSide = "left";
        _itemResult = UseItem(context, entry);
        // 同一实例用完（数量归零、条目被删）时，这一屏必须回到普通背包界面。
        DebugUsedUp = context.Bag.Get(entry.Id) is null;
        Render();
        return _itemResult;
    }

    public void Close()
    {
        Visible = false;
        _selectedItem = null;
        _itemResult = null;
        _discard = null;
        _learnConfirm = null;
        _shortcutEdit = null;
        CancelDrag();
    }

    /// <summary>整页重画。原版也是每次状态变化整页重建，这里照同样的口径。</summary>
    public void Render()
    {
        if (_context is not { } context) return;

        ReleaseModal();
        Clear(_content);
        Clear(_overlay);
        Clear(_screen);
        Clear(_tabs);
        _drops.Clear();

        // 登记屏是独立的一屏：原版这时把菜单整块隐藏，只留压暗的画面与那一排圆槽。
        if (_shortcutEdit is not null)
        {
            DrawShortcutScreen(context);
            return;
        }

        // 顶部六个页签画在整块 1024 画布上（原版 surface），先于页内容。
        MenuTabBar.Draw(_tabs, context.StoryAssets, context.Texture, Page, context.ShowPage);

        DrawLeftColumn(context);
        DrawBagColumn(context);
        DrawDescription(context);
        DrawOperation(context);
    }

    /// <summary>Esc 先退登记屏，没有再关页——与原版 <c>goBack</c> 的次序一致。</summary>
    public bool Escape()
    {
        if (_shortcutEdit is null) return false;
        _shortcutEdit = null;
        Render();
        return true;
    }

    // ── 快捷键登记屏 ──────────────────────────────────────────────────────

    /// <summary>
    /// 登记屏。原版两处入口（技能说明面板、物品详情）调的是同一个
    /// <c>openShortcutScreen</c>，绘制也共用一份 <see cref="ShortcutScreen"/>。
    /// </summary>
    private void DrawShortcutScreen(BagPanelContext context)
    {
        if (_shortcutEdit is not { } edit) return;

        ShortcutScreen.Draw(_screen, _canvas.Scale.X, _canvas.Position, GetViewportRect().Size,
            new ShortcutScreenContext(context.Bar, context.Skills, context.Panels, context.ControlSkin,
                context.Texture), edit,
            AssignShortcut,
            () =>
            {
                _shortcutEdit = edit with { Page = (edit.Page + 1) % ShortcutLayout.PageCount };
                Render();
            },
            () =>
            {
                _shortcutEdit = null;
                Render();
            });
    }

    /// <summary>点一格就落格，已占用即覆盖；物品沿用原版行为，点击只重新落格。</summary>
    private void AssignShortcut(int slot)
    {
        if (_context is not { } context || _shortcutEdit is not { } edit) return;

        // 技能槽再点一次就是取消；物品沿用原版行为，点击只重新落格。
        var current = context.Bar.Page(edit.Page)[slot];
        var same = edit.Kind == ShortcutEntry.SkillKind &&
                   current is { Kind: ShortcutEntry.SkillKind } &&
                   current.Id == edit.Id;
        context.Bar.Assign(edit.Page, slot, same ? null : new ShortcutEntry(edit.Kind, edit.Id));
        context.Changed?.Invoke();
        Render();
    }

    // ── 左栏：人物与装备 ──────────────────────────────────────────────────

    private void DrawLeftColumn(BagPanelContext context)
    {
        LeftColumnDrawn = false;
        var layout = BagLayouts.Create();
        var slots = context.Panels.EquipmentSlots;
        var equipment = context.Bag.EquipmentFor(context.Owner);

        // 原版 renderBag 的两个判据：
        //   showingResult = 结果明细非空（消耗品的结果没有明细，不能算结果面板）
        //   describing    = 没有结果面板、且选中的那件东西还在背包里
        // 只用「有没有 itemResult」当判据会把用完即消失的消耗品算成结果面板：
        // 面板既画不出内容（明细为空）、又因为「被面板盖住」把角色与装备槽整块省掉。
        var showingResult = HasResultDetails(context);
        var describing = !showingResult && _selectedItem is not null && context.Bag.Get(_selectedItem) is not null;
        // 说明面板盖住点选来源的对面栏：停在左栏时右栏照常画，停在右栏时左栏照常画。
        var covered = (describing || showingResult) && _descSide == "left";
        if (covered) return;
        // 原版同一支里的收尾：没有可描述的东西就把残留的选中清掉，免得下次进来还挂着。
        if (!describing) _selectedItem = null;

        var frame = layout.LeftFrame;
        Border(frame.X, frame.Y, frame.Width, frame.Height, context, _content);

        // 图框内的四块黑底：中间 (129,110,157,157) 那块留空放人物预览。
        foreach (var block in new UiRect[] { new(24f, 24f, 361f, 86f), new(24f, 110f, 105f, 157f), new(286f, 110f, 99f, 157f), new(24f, 267f, 361f, 140f) })
            Fill(frame.X + block.X, block.Y, block.Width, block.Height, new Color(0f, 0f, 0f, .6f), _content);

        // 四块 41×41 的角色图角，画在框外 2 像素处。
        foreach (var (key, x, y) in new (string, float, float)[] { ("character-nw", 83f, -2f), ("character-ne", 455f, -2f), ("character-sw", 83f, 392f), ("character-se", 455f, 392f) })
            Image(context.Asset(key), x, y, 41f, 41f, _content, context);

        // 队员栏（原版背包页与人物页共用 drawPartyColumn）：点哪格切哪位成员。
        MenuMemberColumn.Draw(_content, context.Texture, context.Asset, context.MemberIds,
            context.MemberIconOf, context.Owner, context.SelectMember);

        // 预览洞里：直接放队员头像（与左侧队员栏同一张 partyIcon，主角是立绘头像、
        // 佣兵是职业图）。原版这里先试按成员合成的待机动画，Godot 版没有动画预览
        // 这一层（见 PORTING.md 差异）；按用户要求改用头像，不再放职业立绘。
        // 头像源图 86×96，放进 157×157 的洞里保持比例居中、上下留边不拉伸。
        if ((context.IsPlayer
                ? context.MemberIconOf(context.Owner)
                : context.Member.PartyIcon) is { } portrait &&
            context.Texture(portrait) is { } portraitTexture)
        {
            var height = Math.Min(layout.Preview.Height, layout.Preview.Width *
                portraitTexture.GetHeight() / (float)portraitTexture.GetWidth());
            var width = height * portraitTexture.GetWidth() / (float)portraitTexture.GetHeight();
            Image(portrait,
                layout.Preview.X + (layout.Preview.Width - width) / 2f,
                layout.Preview.Y + (layout.Preview.Height - height) / 2f,
                width, height, _content, context);
        }

        foreach (var slot in slots)
        {
            var id = equipment.GetValueOrDefault(slot.Id);
            var entry = id is null ? null : context.Bag.Get(id);
            var item = entry is null ? null : context.Items.Items.GetValueOrDefault(entry.ItemId);
            var x = frame.X + slot.X;
            var y = slot.Y;

            Image(context.Asset("inventory-slot"), x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, _content, context);
            Image(item?.Icon ?? slot.EmptyIcon, x + (item is null ? 13f : 5f), y + (item is null ? 13f : 5f),
                item is null ? 48f : 64f, item is null ? 48f : 64f, _content, context);

            var entryId = entry?.Id;
            var button = Hit(x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, () =>
            {
                if (entryId is null) return;
                Select(entryId, "right");
            }, _content);

            // 装备槽只是落点：原版也从格子里起拖，不从身上的槽位起拖。
            _drops.Add(new DropTarget { Node = button, EntryId = entryId, Slot = slot.Id });

            if (entry is not null) SlotMarkers(entry, item, x, y, _content);
        }

        // 等级／职业行：底板 323 宽，文字居中于它、颜色 #e2cb9e。
        TextPlate(layout.Level.X, layout.Level.Y, layout.Level.Width, context, _content);
        Centered($"Lv. {context.Level}　{context.ClassName}", layout.Level.X, layout.Level.Y + 7f,
            layout.Level.Width, 22, LevelText, _content);
        LeftColumnDrawn = true;
    }

    // ── 右栏：网格、分类列、金额 ───────────────────────────────────────────

    private void DrawBagColumn(BagPanelContext context)
    {
        var layout = BagLayouts.Create();
        var frame = layout.BagFrame;
        Border(frame.X, frame.Y, frame.Width, frame.Height, context, _content);

        var showingResult = HasResultDetails(context);
        var describing = !showingResult && _selectedItem is not null && context.Bag.Get(_selectedItem) is not null;
        // 说明面板盖背包栏时，底下那些格子看不见。
        var panelCoversBag = (describing || showingResult) && _descSide == "right";

        DrawGrid(context, layout, panelCoversBag);
        // 原来这里画金币／银币／铜币那一行。按用户要求换成翻页条：币值在商店页与合成页
        // 都看得到（那两处照旧），背包里这一行空出来正好给翻页——它比余额更常用。
        DrawPager(context, layout, panelCoversBag);
        DrawSideFilters(context, layout);
        DrawOrganize(context, layout);
    }

    /// <summary>
    /// 分类列上方那一排：只剩「整理」（分类列正上方、与「全部」水平居中，原版落点不动）。
    /// 翻页已经搬到网格下方原来放金额的那一行（见 <see cref="DrawPager"/>）。
    /// </summary>
    private void DrawOrganize(BagPanelContext context, BagLayout layout)
    {
        var organize = layout.Organize;
        Hit(organize.X, organize.Y, organize.Width, organize.Height, () =>
        {
            _itemResult = null;
            _selectedItem = null;
            context.Bag.Organize();
            context.Changed?.Invoke();
            Render();
        }, _content);
        Centered("整理", organize.X, organize.Y + 8f, organize.Width, 22, Gold, _content);
    }

    private void DrawGrid(BagPanelContext context, BagLayout layout, bool panelCoversBag)
    {
        var cells = CellsOf(context.Bag, _filter);
        var (_, slots) = InventoryViews.Layout(cells, _filter);
        var grid = layout.Grid;

        // 翻页（用户要求）：只画当前页那 16 格（四列四行，一页正好铺满网格区），
        // 格号仍是全局格号，落格与整理不受影响。
        //
        // 页数按「真正用到第几格」算（InventoryViews.UsedCells），不按 Layout 补足后的格数：
        // Layout 会至少补到 16 格再留一行空格，照它算的话包里只有 5 瓶药水也会显示两页、
        // 第二页全是空槽。但**格子要画满一整页**——背面是压暗的世界画面，
        // 只画有内容的那几格会让网格缺角、看着像坏了。
        var filled = CurrentSlotCount(context);
        _page = InventoryPaging.ClampPage(_page, filled);
        var (firstCell, _) = InventoryPaging.Range(_page, filled);
        var slotCount = slots.Count;

        var content = new Control
        {
            Name = "Grid",
            Position = new Vector2(grid.X, grid.Y),
            Size = new Vector2(grid.Width,
                InventoryPaging.GridHeight(grid.Stride, ItemLayout.SlotSize)),
            MouseFilter = MouseFilterEnum.Ignore,
            ClipContents = true,
        };
        _content.AddChild(content);

        // 记下网格区（屏幕坐标），手势与滚轮翻页只在它上面生效。
        // 必须用 **内容块** 的变换：网格坐标是相对 _content 的，而 _content 自己在
        // (32,172)。拿 _canvas 的变换会漏掉这个偏移——y 会算成 45 而实际在 210 附近，
        // 手势就在错误的区域里判定（自检里量出来才发现）。
        _gridRect = new Rect2(
            _content.GetGlobalTransform() * new Vector2(grid.X, grid.Y),
            new Vector2(grid.Width, grid.Height) * _content.GetGlobalTransform().Scale);

        for (var offset = 0; offset < InventoryPaging.PageSize; offset += 1)
        {
            var cellIndex = firstCell + offset;
            var slot = cellIndex < slotCount ? slots[cellIndex] : null;
            var x = offset % grid.Columns * grid.Stride;
            var y = offset / grid.Columns * grid.Stride;

            if (slot is null || slot.Entry is null)
            {
                Image(context.Asset("inventory-slot"), x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, content, context);
                // 空格只是落点（把物品拖进来），点了不选中任何东西。
                var blank = Hit(x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, () => { }, content);
                if (slot is not null)
                    _drops.Add(new DropTarget { Node = blank, View = slot.View, Cell = slot.Cell });
                continue;
            }

            var entry = slot.Entry;
            var item = context.Items.Items.GetValueOrDefault(entry.ItemId);
            Image(context.Asset("inventory-slot"), x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, content, context);
            Image(item?.Icon, x + 5f, y + 5f, 64f, 64f, content, context);
            if (entry.Id == _selectedItem)
                Image(context.Asset("inventory-selected"), x - 5f, y - 5f, 84f, 84f, content, context);

            var entryId = entry.Id;
            var button = Hit(x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, () => Select(entryId, "left"), content);
            if (!panelCoversBag) button.ButtonDown += () => BeginDrag(entryId);

            _drops.Add(new DropTarget { Node = button, EntryId = entryId, View = slot.View, Cell = slot.Cell });

            SlotMarkers(entry, item, x, y, content);
        }
    }

    /// <summary>
    /// 翻页指示条（用户要求「有没有别的翻页方法」之后重做）：
    /// **翻页本身改成手势与键盘，这一条退化成「你在第几页」的指示器**，不再需要精确点按钮。
    ///
    /// 翻页的入口（三种，都接在 <see cref="PagerGestureInput"/> 里）：
    /// - **横向滑动网格**：在格子上按住往左拖是下一页、往右拖是上一页（鼠标拖动 / 触屏滑）。
    ///   阈值 60 像素，松手才翻，滑到一半又拖回去不算。
    /// - **滚轮**：网格上滚一格翻一页（触控板的双指滑动也走这条）。
    /// - **键盘 A / D 或 ← / →**：背包页开着时直接翻。
    /// 这三条都不必把指针精确放到某枚小按钮上。
    ///
    /// 这一条指示器**取代了原来那一行金币／银币／铜币**（用户要求）：币值在商店页与合成页
    /// 都看得到，背包里那一行空出来给翻页更实用。位置就取原来金额那一行的落点。
    ///
    /// 版式按用户要求**不放黄色底板**（原版文本底板那块土黄色在这里太抢眼）：
    /// 只有「◀  第 n / m 页  ▶」三件东西，字号提到 20、金色，直接浮在压暗的世界画面上。
    /// 到头那一侧箭头压暗；**只有一页时照样画**（写「第 1 / 1 页」）——这是玩家知道
    /// 包里一共几页的唯一入口，藏起来等于功能不存在。
    /// </summary>
    private void DrawPager(BagPanelContext context, BagLayout layout, bool panelCoversBag)
    {
        DebugPagerDrawn = true;
        var filled = CurrentSlotCount(context);
        var pages = InventoryPaging.PageCount(filled);
        var slotCount = filled;

        // 说明面板盖住背包栏时，底下这一行也一起让位（原版金额行同样被盖住）。
        if (panelCoversBag) return;

        const float arrowWidth = 32f, arrowHeight = 28f;
        const float labelWidth = 132f, gap = 6f;
        var total = arrowWidth * 2f + gap * 2f + labelWidth;

        // 横向：对齐网格的中轴（不是金额那三枚币的中轴——币是从 x=34 起排的，
        // 拿它居中整条会偏左，跟上面的四列格子对不齐）。
        var grid = layout.Grid;
        var startX = grid.X + (grid.Width - total) / 2f;

        // 纵向：原来金额那一行的地方（layout.Money 的 y 就是它的落点）。
        var money = layout.Money;
        var centerY = money.Y + money.CoinHeight / 2f;
        var arrowY = centerY - arrowHeight / 2f;

        var previousX = startX;
        var labelX = previousX + arrowWidth + gap;
        var nextX = labelX + labelWidth + gap;

        // 不放底板：只有文字，直接压在压暗的画面上；加一层薄阴影保证浅色背景也读得清。
        var label = PanelGfx.CenteredAt(InventoryPaging.Label(_page, slotCount),
            labelX + labelWidth / 2f, centerY, labelWidth, 20, Gold, _content);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, .85f));
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        // 翻页的闪光作用在这行字上。
        _pagerPlate = label;

        // 箭头既是读数也是备用按钮：想点也点得到，但已经不必点。
        PageArrow(context, previousX, arrowY, arrowWidth, arrowHeight, "arrow-left", _page > 0,
            () => TurnPage(-1), "上一页（也可以把网格往右拖、滚轮上滚、按 A/←）");
        PageArrow(context, nextX, arrowY, arrowWidth, arrowHeight, "arrow-right", _page < pages - 1,
            () => TurnPage(1), "下一页（也可以把网格往左拖、滚轮下滚、按 D/→）");
    }

    // ── 手势翻页 ──────────────────────────────────────────────────────────

    /// <summary>一次横向滑动：起点、当前点与「已经判定为翻页手势」的标记。</summary>
    private sealed class PagerSwipe
    {
        public Vector2 Start;
        public bool Tracking;
    }

    private PagerSwipe? _swipe;

    /// <summary>滑多远才算翻页（像素，屏幕坐标）。小于它当点击，避免误翻。</summary>
    private const float SwipeThreshold = 60f;

    /// <summary>
    /// 网格上的横向滑动与滚轮。网格区的范围由调用方在排版时记下来
    /// （<see cref="_gridRect"/>，屏幕坐标），这样手势判定与格子命中用的是同一块区域。
    /// </summary>
    private void PagerGestureInput(InputEvent @event)
    {
        if (_context is null || _discard is not null || _learnConfirm is not null) return;

        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                if (PointerOnGrid()) TurnPage(-1);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                if (PointerOnGrid()) TurnPage(1);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }:
                GridPress(GetGlobalMousePosition());
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }:
                GridRelease(GetGlobalMousePosition());
                break;
            case InputEventMouseMotion motion when _swipe is { Tracking: true }:
                // 触屏：Godot 把手指拖动也报成 motion（带压力/相对位移），这条同样吃。
                _ = motion;
                break;
        }
    }

    /// <summary>指针是不是在网格区里（滚轮翻页只在网格上生效，不抢面板别处的滚动）。</summary>
    private bool PointerOnGrid() => PointerOnGrid(GetGlobalMousePosition());

    private bool PointerOnGrid(Vector2 point) =>
        _gridRect is { } rect && rect.HasPoint(point);

    /// <summary>
    /// 左键按下：网格上起一条手势，网格外把没结算的手势作废——在格子上起手、
    /// 被拖动逻辑截走的那条如果留着，松手时「格子 → 按钮」的位移会被误判成
    /// 一次翻页（表现就是点「使用」总是翻页）。
    /// </summary>
    private void GridPress(Vector2 point)
    {
        if (!PointerOnGrid(point)) { _swipe = null; return; }
        _swipe = new PagerSwipe { Start = point, Tracking = true };
    }

    /// <summary>左键松开：横向位移超过阈值就翻一页；纵向为主的滑动不算（那是拖动格子）。</summary>
    private void GridRelease(Vector2 point) => EndSwipe(point);

    /// <summary>松手：横向位移超过阈值就翻一页。纵向为主的滑动不算（那是拖动格子）。</summary>
    private void EndSwipe(Vector2 end)
    {
        if (_swipe is not { Tracking: true } swipe) return;
        _swipe = null;

        var delta = end - swipe.Start;
        if (MathF.Abs(delta.X) < SwipeThreshold) return;
        if (MathF.Abs(delta.X) < MathF.Abs(delta.Y)) return;

        TurnPage(delta.X < 0 ? 1 : -1);
    }

    /// <summary>网格区（屏幕坐标），排版时记下。</summary>
    private Rect2? _gridRect;

    /// <summary>键盘翻页：背包页开着时 A/D 与 ←/→ 都翻页。返回是否吃掉了这次按键。</summary>
    public bool PagerKey(Key key)
    {
        switch (key)
        {
            case Key.A:
            case Key.Left:
                TurnPage(-1);
                return true;
            case Key.D:
            case Key.Right:
                TurnPage(1);
                return true;
            default:
                return false;
        }
    }

    /// <summary>一枚翻页箭头：只贴原版那张图，按需缩放到给定尺寸；到头时压暗且不接点击。</summary>
    private void PageArrow(BagPanelContext context, float x, float y, float width, float height,
        string key, bool enabled, Action action, string label)
    {
        var path = context.ControlSkin.Asset(key);
        if (enabled)
        {
            var button = Hit(x, y, width, height, action, _content);
            Image(path, 0f, 0f, width, height, button, context);
            button.TooltipText = label;
            return;
        }

        // 到头了：只画图、压暗，不建命中区（连点也不会越界触发）。
        var dim = PanelGfx.Image(context.Texture, path, x, y, width, height, _content);
        if (dim is not null) dim.Modulate = new Color(1f, 1f, 1f, .35f);
    }

    /// <summary>
    /// 当前分类下「用到第几格」，翻页的页数与夹取都以它为准。
    /// 不能直接用 <see cref="InventoryViews.Layout"/> 返回的格数：那会把空背包也补到 16 格，
    /// 于是 5 件物品也会显示两页、第二页全是空槽。
    /// </summary>
    private int CurrentSlotCount(BagPanelContext context) =>
        InventoryViews.UsedCells(CellsOf(context.Bag, _filter));

    /// <summary>翻页：夹在合法范围内。</summary>
    private void TurnPage(int delta)
    {
        if (_context is not { } context) return;
        var count = CurrentSlotCount(context);
        var target = InventoryPaging.ClampPage(_page + delta, count);
        if (target == _page) return;
        var direction = target > _page ? 1 : -1;
        _page = target;
        _gridScroll = 0;
        Render();
        FlashPager(direction);
    }

    /// <summary>
    /// 翻页后让指示条闪一下：手势与键盘翻页时指针可能根本不在那条上，
    /// 不给反馈就看不出「翻成功了」。往上翻从左边亮、往下翻从右边亮，方向一目了然。
    /// </summary>
    private void FlashPager(int direction)
    {
        if (_pagerPlate is null || !GodotObject.IsInstanceValid(_pagerPlate)) return;
        _pagerPlate.Modulate = new Color(1f, 1f, 1f, 1f);
        var tween = CreateTween();
        tween.TweenProperty(_pagerPlate, "modulate", new Color(1.35f, 1.15f, .6f), .06f);
        tween.TweenProperty(_pagerPlate, "modulate", new Color(1f, 1f, 1f), .22f);
        _ = direction;
    }

    // DrawMoney 已下线：用户要求把背包里那行金币／银币／铜币换成翻页指示条。
    // 币值在商店页（ShopPanel.MoneyRow）与合成页（CraftingPanel 的金额行）照旧显示，
    // 那两处不动。要恢复背包里的金额，把 DrawMoney 接回 DrawBagColumn 即可（git 历史里有）。

    private void DrawSideFilters(BagPanelContext context, BagLayout layout)
    {
        var side = layout.SideButtons;
        var filters = InventoryViews.SideFilters;

        for (var index = 0; index < filters.Length; index += 1)
        {
            var filter = filters[index];
            var x = side.X;
            var y = side.Y + side.Offsets[index];

            var button = Hit(x, y, side.Width, side.Height, () =>
            {
                _filter = filter;
                _itemResult = null;
                _selectedItem = null;
                _gridScroll = 0;
                // 换分类后格数变了，页号回到第一页。
                _page = 0;
                Render();
            }, _content);

            Image(context.Asset("page-button-frame"), -5f, -12f, 0f, 0f, button, context);
            if (_filter == filter) Image(context.Asset("page-button-selected"), -5f, -12f, 0f, 0f, button, context);
            Centered(InventoryViews.LabelOf(filter), 0f, side.Height / 2f - 12f, side.Width,
                BagLayouts.SideFilterTextSize, Gold, button);
        }

        // 第一个／最后一个按钮被选中时，这一列两端各补一块 21×34 的角件。
        if (_filter == filters[0])
            Image(context.Asset("column-cap-top"), side.X - 19f, side.Y - 12f, 21f, 34f, _content, context);
        if (_filter == filters[^1])
            Image(context.Asset("column-cap-bottom"), side.X - 19f, side.Y + side.Offsets[^1] + 38f, 21f, 34f, _content, context);
    }

    // ── 说明面板 ─────────────────────────────────────────────────────────

    /// <summary>
    /// 结果面板有没有内容可显示。原版 <c>renderBag</c> 的 <c>showingResult</c> 只看明细条数，
    /// 不是「有没有 itemResult」：消耗品的操作结果没有奖励、技能、职业或配方，明细是空的。
    /// </summary>
    private bool HasResultDetails(BagPanelContext context) => ResultLines(context).Count > 0;

    /// <summary>结果明细：奖励、技能、职业、配方。对应原版 <c>itemResultDetails</c>。</summary>
    private List<string> ResultLines(BagPanelContext context) =>
        _itemResult is { } result
            ? ItemDetailLines.ResultDetails(result, context.Items,
                id => context.Skills.Skills.GetValueOrDefault(id)?.Name ?? id,
                id => context.ClassNames.GetValueOrDefault(id) ?? id)
            : new List<string>();

    private void DrawDescription(BagPanelContext context)
    {
        var ids = ResultLines(context);

        string? selectedId = null;
        if (ids.Count == 0 && _selectedItem is { } candidate && context.Bag.Get(candidate) is { } existing)
            selectedId = existing.Id;

        if (ids.Count == 0 && selectedId is null) return;

        var layout = BagLayouts.Create();
        var covered = _descSide == "left" ? layout.LeftFrame : layout.BagFrame;
        var panel = BagLayouts.DescriptionPanel(_descSide == "left" ? covered.Width : BagLayouts.BagDescriptionWidth);
        var left = covered.X;
        var top = panel.Y;

        Fill(left + panel.Inset, top + panel.Inset, panel.Width - panel.Inset * 2, panel.Height - panel.Inset * 2,
            new Color(0f, 0f, 0f, panel.BackgroundAlpha), _overlay);
        Border(left, top, panel.Width, panel.Height, context, _overlay);

        if (ids.Count > 0)
        {
            BodyText(string.Join("\n", ids.Select(Escape)), panel, left, top);
        }
        else
        {
            var entry = context.Bag.Get(selectedId!)!;
            var item = context.Items.Get(entry.ItemId);
            var worn = BagMenu.WornSlot(context.Bag, entry, context.Owner);
            var body = ItemDetailLines.Build(item, entry, context.Stats.Equipment.GetValueOrDefault(entry.ItemId),
                context.Stats, context.Shops.Grades,
                new DescriptionMember(context.ClassId, context.Level), context.ClassNames,
                entry.Skill is { } skill && context.Items.SkillDescriptions.TryGetValue(skill, out var info)
                    ? new DescriptionSkill(info.Name, info.ClassName)
                    : null);

            Text(body.Title, left + panel.Title.X, top + panel.Title.Y, (int)panel.Title.Size,
                body.Color is null ? White : new Color(body.Color), _overlay);

            // 正文是一个整体：原版把整段话按 358 宽断行后再一行行画，行距 5。
            BodyText(string.Join("\n", body.Rows.Select(row => BuildBbcode(row).TrimEnd('\n'))
                .Where(text => text.Length > 0)), panel, left, top);

            DrawDescriptionMenu(context, panel, left, top, entry, worn);
        }

        // 右上角那枚 67×67 的圆钮，比面板顶边高 6 像素。
        var close = panel.Close;
        Hit(left + close.X, top + close.Y, close.Width, close.Height, () =>
        {
            _itemResult = null;
            _selectedItem = null;
            Render();
        }, _overlay);
        Image(context.Asset("close"), left + close.X, top + close.Y, close.Width, close.Height, _overlay, context);
    }

    private void DrawDescriptionMenu(BagPanelContext context, DescriptionPanelLayout panel,
        float left, float top, ItemInstance entry, string? worn)
    {
        var shortcut = context.Bar.Assigned(ShortcutEntry.ItemKind, entry.ItemId);
        var actions = BagMenu.Build(context.Bag, entry, context.Owner, context.ClassId, context.Level,
            slot => context.Panels.SlotName(slot), shortcut, context.IsPlayer);

        var offset = panel.Menu.Offsets[Math.Min(actions.Count, 3)];
        var rowX = left + panel.Menu.X + offset;
        var rowY = top + panel.Menu.Y;

        for (var index = 0; index < actions.Count; index += 1)
        {
            var action = actions[index];
            var x = rowX + index * panel.Menu.ButtonStride;
            var button = Hit(x, rowY, panel.Menu.ButtonWidth, panel.Menu.ButtonHeight,
                () => Run(context, action, entry), _overlay, action.Disabled);
            // 按钮图本身就把「使用／快捷键／粉碎」印在图里（原版也只贴图，label 只当无障碍标签）。
            Image(context.Asset(ActionImage(action.Kind)), -12f, -9f, 149f, 75f, button, context);
        }
    }

    private static string ActionImage(BagActionKind kind) => kind switch
    {
        BagActionKind.Unequip => "item-unequip",
        BagActionKind.Equip => "item-equip",
        BagActionKind.Use => "item-use",
        BagActionKind.Discard => "item-discard",
        // 快捷键那两枚借技能页的同一批图（原版 bagMenu 也是这么取的）。
        BagActionKind.Shortcut => "skill-shortcut",
        BagActionKind.ClearShortcut => "skill-shortcut-cancel",
        _ => "item-use",
    };

    /// <summary>
    /// 「使用」的分流，对应原版 <c>confirmOperation</c>：招募走队伍名册（成功后跳到队伍页并选中新人），
    /// 复活走队伍的复活流程，其余交给背包自己结算。技能书与洗点药水的效果由背包注入的
    /// <see cref="BattleCharacter.SkillUseHandler"/> 交给技能进度。
    /// </summary>
    private ItemResult UseItem(BagPanelContext context, ItemInstance entry)
    {
        var use = context.Items.Items.GetValueOrDefault(entry.ItemId)?.Use;

        if (use?.Kind == ItemUseRules.Recruit)
        {
            var party = context.Party
                        ?? throw new InvalidOperationException("当前会话没有队伍，无法招募");
            var (member, result) = party.Recruit(entry.Id);
            // 原版招募成功就跳到队伍页并选中新人（confirmOperation 里的 page='party'）；
            // 失败时 Recruit 直接抛异常，走不到这里。
            context.Recruited?.Invoke(member.Id);
            return result;
        }

        // 恢复药要按全队结算（区间式回复全队同一数值、冷却按逻辑帧），
        // 所以在战斗侧算完再把结论拿回来（原版 <c>world-combat.useRecoveryItem</c>）。
        if (use?.Kind is ItemUseRules.RecoverHealth or ItemUseRules.Regenerate)
        {
            var recovery = context.UseRecovery
                           ?? throw new InvalidOperationException("当前无法结算恢复药");
            var result = recovery(entry.Id);
            if (!result.Used) throw new InvalidOperationException(RecoveryProblem(result.Reason));
            var definition = context.Items.Items.GetValueOrDefault(entry.ItemId);
            return new ItemResult
            {
                Kind = use!.Kind,
                Title = definition?.Name ?? entry.ItemId,
                Message = result.Amount > 0 ? $"恢复了 {result.Amount} 点" : string.Empty,
            };
        }

        if (use?.Kind == ItemUseRules.Revive)
        {
            var party = context.Party
                        ?? throw new InvalidOperationException("当前会话没有队伍，无法复活");
            var target = context.ReviveTarget?.Invoke() ?? party.ControlledId;
            return party.Revive(target, entry.Id);
        }

        // 用神灯：消耗归背包（上面的 Bag.Use），召唤归场景（原版 CHAR_UseItemEx 用途
        // 0x3e 的分支——CHARSYSTEM_Produce(2,7) 造 npc-7、CHAR_AppearFromCharacter 让他
        // 在主角身边现身）。背包只发通知，场景收到后关背包页、立商人；不触发就维持旧行为。
        if (use?.Kind == ItemUseRules.Merchant)
        {
            var result = context.Bag.Use(entry.Id);
            context.MerchantSummoned?.Invoke();
            return result;
        }

        return context.Bag.Use(entry.Id);
    }

    /// <summary>恢复药没生效时给玩家看的话（原版直接拿 <c>reason</c> 判断，界面上是提示）。</summary>
    private static string RecoveryProblem(string? reason) => reason switch
    {
        "blocked" => "现在不能使用恢复药",
        "cooldown" => "恢复药还在冷却中",
        "full-health" => "生命值已满，不需要恢复",
        _ => "现在无法使用恢复药",
    };

    private void Run(BagPanelContext context, BagMenuAction action, ItemInstance entry)    {
        try
        {
            switch (action.Kind)
            {
                case BagActionKind.Equip when action.Slot is { } slot:
                    context.Bag.Equip(entry.Id, slot, context.Owner, context.ClassId, context.Level);
                    break;
                case BagActionKind.Unequip when action.Slot is { } slot:
                    context.Bag.Unequip(slot, context.Owner);
                    break;
                case BagActionKind.Use:
                    // 技能书先问一句「是否学习该技能？」（文本 35441），其余直接结算。
                    if (context.Items.Get(entry.ItemId)?.Use?.Kind == ItemUseRules.Learn)
                    {
                        _learnConfirm = entry.Id;
                        Render();
                        return;
                    }

                    _itemResult = UseItem(context, entry);
                    break;
                case BagActionKind.Discard:
                    _discard = (entry.Id, 1);
                    Render();
                    return;
                case BagActionKind.Shortcut:
                    // 原版 openShortcutScreen 开头先 cancelDrag()：进这一屏前把身上的拖动收掉。
                    CancelDrag();
                    _shortcutEdit = new ShortcutEdit(ShortcutEntry.ItemKind, entry.ItemId, 0);
                    Render();
                    return;
                case BagActionKind.ClearShortcut:
                    context.Bar.ClearObject(ShortcutEntry.ItemKind, entry.ItemId);
                    break;
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"背包操作失败：{action.Kind} {entry.ItemId} — {error.Message}");
            return;
        }

        context.Changed?.Invoke();
        Render();
    }

    /// <summary>
    /// 丢弃操作面板：与商店的数量框是同一个原版弹层（<c>tradeLayout.quantity</c>，450×350，
    /// 19 号外框 + 内缩 35 的黑底），标题、物品名、说明、确定行都在黑底里，
    /// 数量多于一件时给「−／＋／全部」一行，底部照旧确定在左、取消在右。
    /// </summary>
    private void DrawOperation(BagPanelContext context)
    {
        if (_learnConfirm is not null) { DrawLearnConfirm(context); return; }
        if (_discard is not { } pending) return;
        if (context.Bag.Get(pending.Id) is not { } entry)
        {
            _discard = null;
            return;
        }

        var item = context.Items.Get(entry.ItemId);
        var box = TradeLayouts.Quantity;
        var modal = NewModal(box.Width, box.Height);
        PanelGfx.PopupPanel(context.Texture, context.Asset, box.Width, box.Height, modal);

        var inner = box.Plate;
        PanelGfx.Text("丢弃物品", inner.X, inner.Y + 5f, 26, Gold, modal);

        // 正文：名字 25 号、说明 22 号、确定行 22 号，照原版三行 <c>line()</c> 的次序。
        var body = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollActive = true,
            Position = new Vector2(inner.X, inner.Y + 37f),
            Size = new Vector2(inner.Width, 112f),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Stop,
            Text = $"[font_size=25]{Escape(item.Name)}[/font_size]\n" +
                   $"[font_size=22]{Escape(string.IsNullOrEmpty(item.Description) ? "确认后执行本次操作。" : item.Description)}[/font_size]\n" +
                   $"[font_size=22]确定丢弃 {Escape(item.Name)}？[/font_size]",
        };
        body.AddThemeFontSizeOverride("normal_font_size", 22);
        body.AddThemeColorOverride("default_color", White);
        // 原版每行之间隔 13 像素（`line()` 里 y += 文字高 + 13），22 号字折成行距 10。
        body.AddThemeConstantOverride("line_separation", 10);
        foreach (var state in new[] { "scroll", "grabber", "grabber_highlight", "grabber_pressed" })
            body.GetVScrollBar().AddThemeStyleboxOverride(state, PanelGfx.EmptyStyle());
        modal.AddChild(body);

        if (entry.Quantity > 1)
        {
            var row = inner.Y + 161f;
            var quantity = pending.Quantity;

            var minus = Hit(inner.X, row, 80f, 48f, () =>
            {
                _discard = (pending.Id, Math.Max(1, pending.Quantity - 1));
                Render();
            }, modal, quantity <= 1);
            TextButton(context, minus, "−", 80f, 48f);

            PanelGfx.Text(quantity.ToString(), inner.X + 108f, row + 8f, 24, White, modal);

            var plus = Hit(inner.X + 190f, row, 80f, 48f, () =>
            {
                _discard = (pending.Id, Math.Min(entry.Quantity, pending.Quantity + 1));
                Render();
            }, modal, quantity >= entry.Quantity);
            TextButton(context, plus, "＋", 80f, 48f);

            var all = Hit(inner.X + 260f, row, inner.Width - 260f, 48f, () =>
            {
                _discard = (pending.Id, entry.Quantity);
                Render();
            }, modal);
            TextButton(context, all, "全部", inner.Width - 260f, 48f);
        }

        // 底部两枚 125×55：确定在左 (45)、取消在右 (280)。
        var confirm = Hit(box.Button.Left, box.Button.Y, box.Button.Width, box.Button.Height, () =>
        {
            var amount = pending.Quantity;
            _discard = null;
            _selectedItem = null;
            try
            {
                context.Bag.Discard(pending.Id, amount);
            }
            catch (Exception error)
            {
                GD.PushWarning($"丢弃失败：{error.Message}");
            }

            context.Changed?.Invoke();
            Render();
        }, modal);
        TextButton(context, confirm, "确定", box.Button.Width, box.Button.Height);

        var cancel = Hit(box.Button.Right, box.Button.Y, box.Button.Width, box.Button.Height, () =>
        {
            _discard = null;
            Render();
        }, modal);
        TextButton(context, cancel, "取消", box.Button.Width, box.Button.Height);
    }

    /// <summary>
    /// 技能书的确认框（原版文本 35441「是否学习该技能？」）。书里附着哪条技能在
    /// 进背包时就掷定了，这里报出来；确认才结算，学不了（职业不符、已到最高级）
    /// 会在结算时抛错、书不消耗。
    /// </summary>
    private void DrawLearnConfirm(BagPanelContext context)
    {
        if (context.Bag.Get(_learnConfirm!) is not { } entry)
        {
            _learnConfirm = null;
            return;
        }

        var skillName = "未知技能";
        if (entry.Skill is { } skill && context.Items.SkillDescriptions.TryGetValue(skill, out var info))
            skillName = $"{info.Name}（{info.ClassName}）";

        var box = TradeLayouts.Quantity;
        var modal = NewModal(box.Width, box.Height);
        PanelGfx.PopupPanel(context.Texture, context.Asset, box.Width, box.Height, modal);

        var inner = box.Plate;
        PanelGfx.Text("学习技能", inner.X, inner.Y + 5f, 26, Gold, modal);

        var body = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollActive = false,
            Position = new Vector2(inner.X, inner.Y + 37f),
            Size = new Vector2(inner.Width, 112f),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Stop,
            Text = $"[font_size=25]{Escape(skillName)}[/font_size]\n" +
                   $"[font_size=22]{Escape("使用技能书提高技能等级。")}[/font_size]\n" +
                   "[font_size=22]是否学习该技能？[/font_size]",
        };
        body.AddThemeFontSizeOverride("normal_font_size", 22);
        body.AddThemeColorOverride("default_color", White);
        body.AddThemeConstantOverride("line_separation", 10);
        modal.AddChild(body);

        // 底部两枚 125×55：确定在左、取消在右，与丢弃框同一副骨架。
        var confirm = Hit(box.Button.Left, box.Button.Y, box.Button.Width, box.Button.Height, () =>
        {
            var entryId = _learnConfirm!;
            _learnConfirm = null;
            try
            {
                if (context.Bag.Get(entryId) is { } current)
                {
                    _itemResult = UseItem(context, current);
                    _selectedItem = null;
                }
            }
            catch (Exception error)
            {
                // 学不了（书是别的职业的、技能还没到普通上限、已满级）也要给一句话，
                // 对应原版 35442「学习条件不足。」——书留在包里，选中状态不变。
                _itemResult = new ItemResult
                {
                    Kind = ItemUseRules.Learn,
                    Title = "学习技能",
                    Message = error.Message,
                    Item = context.Bag.Get(entryId)?.ItemId,
                };
            }

            context.Changed?.Invoke();
            Render();
        }, modal);
        TextButton(context, confirm, "确定", box.Button.Width, box.Button.Height);

        var cancel = Hit(box.Button.Right, box.Button.Y, box.Button.Width, box.Button.Height, () =>
        {
            _learnConfirm = null;
            Render();
        }, modal);
        TextButton(context, cancel, "取消", box.Button.Width, box.Button.Height);
    }

    /// <summary>弹层画布：按内容尺寸在 1024×640 设计画布上居中（原版 <c>centerModal</c>）。</summary>
    private Control NewModal(float width, float height)
    {
        var modal = new Control
        {
            Name = "Modal",
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2((DesignWidth - width) / 2f, (DesignHeight - height) / 2f),
        };
        _canvas.AddChild(modal);
        _modal = modal;
        return modal;
    }

    private void ReleaseModal()
    {
        if (_modal is null) return;
        if (GodotObject.IsInstanceValid(_modal))
        {
            _canvas.RemoveChild(_modal);
            _modal.QueueFree();
        }

        _modal = null;
    }

    /// <summary>文字按钮：三段式按钮皮 + 居中金色字。</summary>
    private static void TextButton(BagPanelContext context, Button button, string label, float width, float height)
    {
        PanelGfx.ButtonSkin(context.Texture, width, height, button);
        PanelGfx.CenteredAt(label, width / 2f, height / 2f, width - 12f,
            (int)Math.Min(22f, height * .42f), Gold, button);
    }

    // ── 拖动：格子换位 / 拖到装备槽穿上 / 拖到另一件物品上用掉 ──────────────

    /// <summary>
    /// 按下格子：先记一笔，长按 350 毫秒才真的变成拖动（原版 <c>startDrag</c> 的
    /// <c>time.delayedCall(350)</c>）。这之前动超过 8 像素就取消，保证「点一下」还是点选。
    /// </summary>
    private void BeginDrag(string entryId)
    {
        if (_context is null || _discard is not null || _learnConfirm is not null || _itemResult is not null)
            return;

        CancelDrag();
        _drag = new DragState
        {
            EntryId = entryId,
            Start = _canvas.GetLocalMousePosition(),
        };
    }

    public override void _Process(double delta)
    {
        if (_drag is not { } drag) return;

        var pointer = _canvas.GetLocalMousePosition();
        if (!drag.Active)
        {
            if (pointer.DistanceTo(drag.Start) > DragSlop) { CancelDrag(); return; }

            drag.Held += (float)delta;
            if (drag.Held >= DragHoldSeconds) ActivateDrag(drag, pointer);
            return;
        }

        if (drag.Ghost is not null && GodotObject.IsInstanceValid(drag.Ghost))
            drag.Ghost.Position = pointer - new Vector2(DragGhostSize / 2f, DragGhostSize / 2f);
    }

    public override void _Input(InputEvent @event)
    {
        // 手势翻页要先看：一条滑动与「拖动格子」可能同时起手，靠阈值区分
        // （横向超过 60 像素算翻页，否则交给下面的拖放逻辑）。
        if (_drag is null) PagerGestureInput(@event);

        if (_drag is null) return;
        if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) return;

        // 这一次按下交给拖动逻辑了，起手时挂着的那条手势一并作废——
        // 否则松手时它还挂着，下一次点击的位移会被算成翻页。
        _swipe = null;
        if (_drag.Active) EndDrag();
        else CancelDrag();
    }

    /// <summary>长按到位：收掉选中与说明面板（原版同样先重画），再挂上跟手的图标。</summary>
    /// <summary>
    /// 把一件物品搬到某一格（原版 <c>dropOnCell</c>）：空格就是搬过去、有物品就是交换，
    /// 只改这一页的排列。**真的动成了**才发那一声 <c>itemMove</c>——原版同样看
    /// <c>placeInCell</c> 的返回值，落回自己那一格不算移动，也就不出声。
    /// </summary>
    private bool MoveToCell(InventoryViewKind view, int cell, string entryId)
    {
        if (_context is not { } context) return false;
        bool moved;
        try
        {
            moved = context.Bag.PlaceInCell(entryId, view, cell);
        }
        catch (Exception error)
        {
            GD.PushWarning($"背包落格失败：{error.Message}");
            return false;
        }

        if (!moved) return false;
        context.UiSound?.Invoke("itemMove");
        context.Changed?.Invoke();
        Render();
        return true;
    }

    /// <summary>自检用：走与拖放同一条落格路径（含那一声 itemMove）。</summary>
    internal bool DebugMoveToCell(InventoryViewKind view, int cell, string entryId) =>
        MoveToCell(view, cell, entryId);

    private void ActivateDrag(DragState drag, Vector2 pointer)
    {
        if (_context is not { } context) return;
        if (context.Bag.Get(drag.EntryId) is not { } entry) { CancelDrag(); return; }

        drag.Active = true;
        _selectedItem = null;
        _itemResult = null;
        Render();

        var item = context.Items.Items.GetValueOrDefault(entry.ItemId);
        var ghost = PanelGfx.Image(context.Texture, item?.Icon,
            pointer.X - DragGhostSize / 2f, pointer.Y - DragGhostSize / 2f,
            DragGhostSize, DragGhostSize, _canvas);
        if (ghost is null) return;

        ghost.Modulate = new Color(1f, 1f, 1f, .8f);
        drag.Ghost = ghost;
    }

    /// <summary>
    /// 松手：按原版 <c>endDrag</c> 的次序找落点——先看是不是丢在另一件物品上（能用的就用掉），
    /// 再看格子（搬过去／交换），最后看装备槽（能穿才穿）。
    /// </summary>
    private void EndDrag(Vector2? dropPoint = null)
    {
        var drag = _drag;
        if (drag is null) return;

        var entryId = drag.EntryId;
        var point = dropPoint ?? GetGlobalMousePosition();
        DropTarget? target = null;
        if (drag.Active)
        {
            foreach (var drop in _drops)
            {
                if (!GodotObject.IsInstanceValid(drop.Node)) continue;
                if (drop.EntryId == entryId) continue;
                if (!drop.Node.GetGlobalRect().HasPoint(point)) continue;
                target = drop;
                break;
            }
        }

        CancelDrag();
        if (target is null || _context is not { } context) return;
        if (context.Bag.Get(entryId) is not { } entry) return;

        // 丢在另一件物品上：能用就用掉（药水抹在装备上、卷轴点在装备上）。
        // 装备槽的落点没有格子编号，同样算「另一件物品」。
        if (target.EntryId is not null && context.Bag.CanApply(entryId, target.EntryId))
        {
            ApplyItem(context, entryId, target.EntryId);
            return;
        }

        // 丢在格子上：搬过去或交换，只改这一页的排列。
        if (target.View is { } view && target.Cell is { } cell)
        {
            MoveToCell(view, cell, entryId);
            return;
        }

        // 丢在装备槽上：职业、锁定、等级与副手规则走背包同一份判定，穿不上就直接作废。
        if (target.Slot is { } slot && context.Items.Items.GetValueOrDefault(entry.ItemId)?.Equipment is not null)
        {
            if (context.Bag.EquipProblem(entryId, slot, context.Owner, context.ClassId, context.Level) is not null)
            {
                Render();
                return;
            }

            ChangeEquipment(context, entryId, slot);
            return;
        }

        Render();
    }

    private void CancelDrag()
    {
        if (_drag?.Ghost is { } ghost && GodotObject.IsInstanceValid(ghost))
        {
            _canvas.RemoveChild(ghost);
            ghost.QueueFree();
        }

        // 拖动把这次按下收走了：起手时挂着的手势一并作废，免得它拿「格子 → 下一次
        // 点击的位置」的位移被结算成翻页（点「使用」总是翻页的根源）。
        _swipe = null;
        _drag = null;
    }

    private void ApplyItem(BagPanelContext context, string source, string target)
    {
        try
        {
            _itemResult = context.Bag.Use(source, target);
            // 原版 applyItem：没抛异常就出声。键名是 enchant，但它覆盖所有物品使用，不只是附魔。
            context.UiSound?.Invoke("enchant");
        }
        catch (Exception error)
        {
            GD.PushWarning($"使用物品失败：{error.Message}");
        }

        context.Changed?.Invoke();
        Render();
    }

    /// <summary>换装：与原版 <c>changeEquipment</c> 一样，成功后清掉选中，失败只报不崩。</summary>
    private void ChangeEquipment(BagPanelContext context, string entryId, string slot)
    {
        try
        {
            context.Bag.Equip(entryId, slot, context.Owner, context.ClassId, context.Level);
            _selectedItem = null;
        }
        catch (Exception error)
        {
            GD.PushWarning($"换装失败：{error.Message}");
        }

        context.Changed?.Invoke();
        Render();
    }

    // ── 小工具 ────────────────────────────────────────────────────────────

    // 绘制原语在 PanelGfx 里，与商店页共用同一份实现。

    private static void Clear(Node node) => PanelGfx.Clear(node);

    private static void Image(string? path, float x, float y, float width, float height,
        Control parent, BagPanelContext context, bool flipH = false, bool flipV = false) =>
        PanelGfx.Image(context.Texture, path, x, y, width, height, parent, flipH, flipV);

    private static void Fill(float x, float y, float width, float height, Color color, Control parent,
        bool beforeContent = false) => PanelGfx.Fill(x, y, width, height, color, parent, beforeContent);

    private static Button Hit(float x, float y, float width, float height, Action action,
        Control parent, bool disabled = false) =>
        PanelGfx.Hit(x, y, width, height, action, parent, disabled);

    private static void Border(float x, float y, float width, float height, BagPanelContext context,
        Control parent) =>
        PanelGfx.Border(context.Texture, context.Asset, x, y, width, height, parent);

    private void TextPlate(float x, float y, float width, BagPanelContext context, Control parent) =>
        PanelGfx.TextPlate(context.Texture, context.Asset, x, y, width, parent);

    private Label Text(string value, float x, float y, int size, Color color, Control parent) =>
        PanelGfx.Text(value, x, y, size, color, parent);

    private void Centered(string value, float x, float y, float width, int size, Color color, Control parent) =>
        PanelGfx.Centered(value, x, y, width, size, color, parent);

    private static StyleBoxEmpty EmptyStyle() => PanelGfx.EmptyStyle();

    /// <summary>调试用：按物品 id 选中，与点格子走同一条路径（截图核对说明面板用）。</summary>
    public bool SelectById(string id, string side = "left")
    {
        if (_context?.Bag.Get(id) is null) return false;
        Select(id, side);
        return true;
    }

    /// <summary>
    /// 调试用：直接开丢弃操作面板，对应原版 <c>story-ui.debugUse(entry, 'discard')</c>。
    /// </summary>
    public bool BeginDiscard(string id)
    {
        if (_context?.Bag.Get(id) is null) return false;
        _discard = (id, 1);
        Render();
        return true;
    }

    /// <summary>翻页指示条上那行「第 n / m 页」；翻页时闪一下（见 <see cref="FlashPager"/>）。</summary>
    private Label? _pagerPlate;

    /// <summary>调试用：翻页条是否画出来了（一页也要画，玩家靠它知道总共几页）。</summary>
    public bool DebugPagerDrawn { get; private set; }

    /// <summary>调试用：当前页号（0 起）。</summary>
    public int DebugPage => _page;

    /// <summary>调试用：当前页的页码文案。</summary>
    public string DebugPageLabel =>
        _context is { } context ? InventoryPaging.Label(_page, CurrentSlotCount(context)) : string.Empty;

    /// <summary>调试用：当前分类下的格位总数。</summary>
    public int DebugSlotCount => _context is { } context ? CurrentSlotCount(context) : 0;

    /// <summary>调试用：翻页，与点「上页／下页」走同一条路。</summary>
    public void DebugTurnPage(int delta) => TurnPage(delta);

    /// <summary>调试用：模拟一次横向滑动（起点与位移，屏幕坐标），走与真实手势同一个判定。</summary>
    public bool DebugSwipe(float dx)
    {
        if (_gridRect is not { } rect) return false;
        var start = rect.GetCenter();
        _swipe = new PagerSwipe { Start = start, Tracking = true };
        EndSwipe(start + new Vector2(dx, 0f));
        return true;
    }

    /// <summary>调试用：模拟「在格子上按下」（走与真实输入同一个 <see cref="GridPress"/>），
    /// 再走拖动分支的收尾（<see cref="CancelDrag"/> 里作废手势）——复现
    /// 「格子 → 使用按钮」的遗留手势把下一次点击位移结算成翻页的现场。
    /// </summary>
    public void DebugPressGrid()
    {
        if (_gridRect is not { } rect) return;
        GridPress(rect.GetCenter());
        // 真实输入里这次按下会让格子登记拖动；自检没有真拖，直接走收尾——
        // 与修复后的真实路径（_Input 的拖动分支）保持一致。
        CancelDrag();
    }

    /// <summary>
    /// 调试用：模拟在指定屏幕坐标「按下再松开」，走与真实输入同一对入口
    /// （<see cref="GridPress"/> + <see cref="GridRelease"/>）。自检用它扮演
    /// 「点说明面板上的使用按钮」：坐标在网格外，正确行为是不翻页。
    /// </summary>
    public void DebugClick(Vector2 point)
    {
        GridPress(point);
        GridRelease(point);
    }

    /// <summary>调试用：网格区（屏幕坐标），自检核对手势范围用。</summary>
    public Rect2? DebugGridRect => _gridRect;

    /// <summary>
    /// 调试用：把一件物品「拖」到指定格子。落点判定走与真实拖动同一条路
    /// （按控件的全局矩形命中），只有指针位置是算出来的——用来在没人动鼠标时验证接线。
    /// </summary>
    public bool DebugDrag(string id, InventoryViewKind view, int cell)
    {
        if (_context?.Bag.Get(id) is null) return false;

        var target = _drops.FirstOrDefault(drop => drop.View == view && drop.Cell == cell);
        if (target is null || !GodotObject.IsInstanceValid(target.Node)) return false;

        _drag = new DragState { EntryId = id, Active = true };
        EndDrag(target.Node.GetGlobalRect().GetCenter());

        var cells = CellsOf(_context!.Bag, view);
        return cell < cells.Count && cells[cell]?.Id == id;
    }

    /// <summary>
    /// 调试用：进物品侧的快捷键登记屏，与点说明面板上的「快捷键」同一条路径
    /// （原版 <c>bagMenu</c> 的 <c>run: openShortcutScreen('item', id)</c>）。
    /// </summary>
    public bool DebugShortcut(string id)
    {
        if (_context?.Bag.Get(id) is not { } entry) return false;
        _shortcutEdit = new ShortcutEdit(ShortcutEntry.ItemKind, entry.ItemId, 0);
        Render();
        return true;
    }

    /// <summary>调试用：在登记屏里点某一格，走与真实点击同一条路径。</summary>
    public bool DebugAssign(int slot)
    {
        if (_shortcutEdit is not { } edit || _context is null) return false;
        AssignShortcut(slot);
        var row = _context.Bar.Page(edit.Page);
        GD.Print($"[bag] 快捷位 {slot + 1} → {(row[slot] is { } entry ? $"{entry.Kind}:{entry.Id}" : "空")}");
        return true;
    }

    private void Select(string id, string side)
    {
        _itemResult = null;
        _descSide = side;
        _selectedItem = _selectedItem == id ? null : id;
        Render();
    }

    /// <summary>
    /// 每个页面直接读自己的格位：<c>all</c> 页读全表，分类页读各自的袋。
    /// 与原版 <c>inventoryView({all, ...pouches}, filter)</c> 同一口径。
    /// </summary>
    private static IReadOnlyList<ItemInstance?> CellsOf(Bag bag, InventoryViewKind view)
    {
        if (view == InventoryViewKind.All) return bag.AllCells;
        var pouch = view switch
        {
            InventoryViewKind.Weapon => InventoryPouch.Weapon,
            InventoryViewKind.Armor => InventoryPouch.Armor,
            InventoryViewKind.Consumable => InventoryPouch.Consumable,
            InventoryViewKind.Material => InventoryPouch.Material,
            _ => InventoryPouch.Quest,
        };
        return bag.PouchCells.TryGetValue(pouch, out var cells) ? cells : [];
    }

    /// <summary>格子上的角标：数量（右下）、强化等级（左上）、宝石（左下）。</summary>
    private void SlotMarkers(ItemInstance entry, ItemDefinition? item, float x, float y, Control parent)
    {
        if (item is { Stackable: true })
        {
            var label = new Label
            {
                Text = entry.Quantity.ToString(),
                Position = new Vector2(x + 27f, y + 47f),
                Size = new Vector2(40f, 20f),
                HorizontalAlignment = HorizontalAlignment.Right,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", 20);
            label.AddThemeColorOverride("font_color", White);
            parent.AddChild(label);
        }

        if (entry.Enhancement != 0)
            Text($"+{entry.Enhancement}", x + 2f, y + 2f, 17, Gold, parent);
        if (entry.Gems.Count > 0)
            Text(string.Concat(Enumerable.Repeat("◆", entry.Gems.Count)), x + 2f, y + 52f, 16, White, parent);
    }

    /// <summary>
    /// 说明正文。整段塞进一个 RichTextLabel，落点与尺寸取面板的滚动区（358×258）：
    /// 原版也是「先按 358 宽断行，再按一整块滚动」。行距 5 与原版 <c>lineSpacing:5</c> 一致。
    /// </summary>
    private void BodyText(string bbcode, DescriptionPanelLayout panel, float left, float top)
    {
        var body = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollActive = true,
            FitContent = false,
            Position = new Vector2(left + panel.Scroll.X, top + panel.Scroll.Y),
            Size = new Vector2(panel.Scroll.Width, panel.Scroll.Height),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            // 要接滚轮：说明正文常常比 258 高的滚动区长。
            MouseFilter = MouseFilterEnum.Stop,
            Text = bbcode,
        };
        body.AddThemeFontSizeOverride("normal_font_size", 22);
        body.AddThemeColorOverride("default_color", White);
        body.AddThemeConstantOverride("line_separation", 5);
        // 原版的滚动区不画滚动条（靠滚轮拖），这里把自带的竖条涂成空：滚轮照旧可用。
        var bar = body.GetVScrollBar();
        foreach (var state in new[] { "scroll", "grabber", "grabber_highlight", "grabber_pressed" })
            bar.AddThemeStyleboxOverride(state, PanelGfx.EmptyStyle());
        _overlay.AddChild(body);
    }

    private static string BuildBbcode(ItemDescriptionRow row)
    {
        if (row.Parts is null) return Escape(row.Text ?? string.Empty);
        return string.Concat(row.Parts.Select(part =>
            part.Color is null
                ? Escape(part.Text)
                : $"[color={part.Color}]{Escape(part.Text)}[/color]"));
    }

    private static string Escape(string text) => text.Replace("[", "[lb]");
}
