using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

/// <summary>
/// 合成页要用的外部依赖。原版 <c>CraftingPanel</c> 构造时收 <c>EquipmentCrafting</c>、
/// <c>menuPanels</c>、<c>changed</c>、<c>sound</c> 与 <c>shops.grades</c>——说明标题前的
/// 「太古的」「死亡」这类前缀靠那十五档品质表，所以这里把整份 <see cref="ShopCatalog"/> 传进来。
/// </summary>
public sealed record CraftingPanelContext(
    EquipmentCrafting Crafting,
    ItemCatalog Items,
    CharacterStatsCatalog Stats,
    ShopCatalog Shops,
    MenuPanelsCatalog Panels,
    Session Session,
    string ActorName,
    string ClassId,
    string ClassName,
    int Level,
    IReadOnlyDictionary<string, string> ClassNames,
    Func<string, Texture2D?> Texture,
    FusionBench? Fusion = null,
    Func<double>? Random = null,
    Action? Changed = null,
    Action<string>? UiSound = null)
{
    /// <summary>菜单面板的图片键 → 路径。</summary>
    public string? Asset(string key) => Panels.Asset(key);

    /// <summary>提示键 → 文案（合成被拒的理由都从这里取）。</summary>
    public string Message(string key) => Panels.Message(key);

    /// <summary>合成台用的背包。融合器与混沌两档共用同一个实例。</summary>
    public Bag Bag => Fusion?.Bag ?? Crafting.Bag;
}

/// <summary>
/// 融合器的装备合成页，逐条对照 <c>src/ui/phaser/crafting-panel.ts</c> 与 <c>src/ui/crafting-layout.cs</c>
/// 的同名常量：左栏是加工（目标格、名称与数值、四个材料格、花费、组合按钮），右栏是背包与金额，
/// 顶部是 NPC 名与两档页签。
///
/// 与原版一样：目标只能从背包点选或拖进那一格；点「组合」先出报价、再弹原生提示确认；
/// 被拒的理由（材料不足、金币不足、已到上限……）走同一块原生提示横带。
/// 版面数值全部来自 <see cref="CraftingLayouts"/> 与 <see cref="BagLayouts"/>，这一层只负责贴图与命中区。
/// </summary>
public partial class CraftingPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    /// <summary>原版默认文字色 <c>GOLD</c>。</summary>
    private static readonly Color Gold = new("#f3deb0");

    private static readonly Color White = new("#ffffff");

    /// <summary>合成页的区域文字色 <c>#e2cb9e</c>（名称行、材料数、等级行都是它）。</summary>
    private static readonly Color AreaColor = new(ShopLayouts.AreaColor);

    /// <summary>材料不够时的数量颜色（原版 <c>#ff0000</c>）。</summary>
    private static readonly Color Short = new("#ff0000");

    /// <summary>两档合成，次序与原版 <c>(['chaos','epic-chaos'])</c> 一致。</summary>
    private static readonly string[] Tiers = [CraftingCatalog.ChaosTier, CraftingCatalog.EpicChaosTier];

    private CraftingPanelContext? _context;

    private Control _canvas = null!;
    private Control _content = null!;
    private Control _top = null!;
    /// <summary>弹层（原生提示横带）挂在画布上，铺满整屏；重画时单独释放。</summary>
    private Control? _modal;

    /// <summary>当前种类（顶部那排页签）：药水／宝石／装备，取 <see cref="CraftingCategories"/>。</summary>
    private string _category = CraftingCategories.Potion;

    /// <summary>当前菜单页：五类之一，取 <c>fusion.json</c> 的菜单 id（原版文本池 35290–35294 的顺序）。</summary>
    private string _page = FusionCatalog.ChaosMenu;

    /// <summary>
    /// 当前页签。非混沌页就是所在页本身；混沌合成页则是档位 key（混沌／深渊混沌）——
    /// 原版只有一行「混沌合成」，两档是同一页里的两条配方，规则仍走
    /// <see cref="EquipmentCrafting"/>（<c>crafting.json</c>）。
    /// </summary>
    private string _tab = CraftingCatalog.ChaosTier;

    /// <summary>混沌合成页正在列两档（选完一档才露出目标格、材料与「组合」）。</summary>
    private bool _chaosList = true;

    /// <summary>融合器配方 id（药水、宝石、宝石孔这三类用）。</summary>
    private string? _recipe;

    /// <summary>
    /// 菜单列表开着：原版把五类合成做成左栏里一列**竖排整行**的列表
    /// （442×343 的滚动组，位于内容块 (10,55)），选完一类就把列表收起来、
    /// 换成那一类的加工区（`UIMix_SetType` → `UIMix_ResetStuffItemControl` 那一路），
    /// 想换类型再按右上角那枚「菜单」钮把列表叫回来（`UIMix_ButtonRecipeListOpenExe`）。
    /// </summary>
    private bool _menuOpen = true;

    private string? _target;
    private InventoryViewKind _filter = InventoryViewKind.All;
    private int _offset;

    /// <summary>当前提示（合成被拒的理由）。有它时原生提示只有一个「确认」。</summary>
    private string? _message;

    /// <summary>待确认的混沌报价。有它时原生提示是「是／否」。</summary>
    private CraftingQuote? _confirmation;

    /// <summary>待确认的融合器报价。</summary>
    private FusionQuote? _fusionConfirmation;

    /// <summary>提交中：原版用它挡住重入。</summary>
    private bool _committing;

    /// <summary>当前页是不是混沌合成（原版五类里的第四类，含混沌／深渊混沌两档）。</summary>
    private bool IsChaosPage => _page == FusionCatalog.ChaosMenu;

    /// <summary>当前页对应的融合器配方；混沌合成不走融合器配方，返回 <c>null</c>。</summary>
    private FusionRecipe? RecipeOf(CraftingPanelContext context) =>
        IsChaosPage || _recipe is null || context.Fusion is null
            ? null
            : context.Fusion.Catalog.Recipe(_recipe);

    /// <summary>当前页签下，这件物品能不能当目标；能就返回 <c>null</c>。</summary>
    private string? TargetProblemOf(CraftingPanelContext context, string? id)
    {
        if (IsChaosPage) return context.Crafting.TargetProblem(_tab, id);
        if (RecipeOf(context) is { NeedsTarget: true } recipe && context.Fusion is { } bench)
            return bench.TargetProblem(recipe, id);
        return CraftingCatalog.Notice.Target;
    }

    /// <summary>当前页签要不要玩家先选一件装备。</summary>
    private bool NeedsTargetOf(CraftingPanelContext context) =>
        IsChaosPage || RecipeOf(context) is { NeedsTarget: true };

    // ── 拖动 ──────────────────────────────────────────────────────────────

    /// <summary>一个落点：合成目标格，或背包里的一格。</summary>
    private sealed class DropTarget
    {
        public Control Node = null!;
        public string? EntryId;
        public InventoryViewKind? View;
        public int? Cell;
        public bool Craft;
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

    private const float DragHoldSeconds = .35f;

    private const float DragSlop = 8f;

    private const float DragGhostSize = 72f;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

        // 顶部那一行（NPC 名、档位页签）按整块画布的坐标摆，和内容块分开一层，重画时各清各的。
        _top = new Control
        {
            Name = "Top",
            Position = Vector2.Zero,
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_top);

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

    /// <summary>提示或确认框开着（对应原版 <c>modalOpen</c>）。</summary>
    public bool ModalOpen =>
        _message is not null || _confirmation is not null || _fusionConfirmation is not null;

    public void Open(CraftingPanelContext context)
    {
        _context = context;
        _category = CraftingCategories.Potion;
        _page = FusionCatalog.PotionMenu;
        _tab = CraftingCatalog.ChaosTier;
        _chaosList = false;
        _recipe = null;
        // 一进来先给左栏那列「具体合成」：顶部种类已选中药水，选完一项才换加工区。
        _menuOpen = true;
        _target = null;
        _filter = InventoryViewKind.All;
        _offset = 0;
        _message = null;
        _confirmation = null;
        _fusionConfirmation = null;
        _committing = false;
        CancelDrag();
        Visible = true;
        LayoutCanvas();
        Render();
    }

    public void Close()
    {
        Visible = false;
        _message = null;
        _confirmation = null;
        CancelDrag();
    }

    /// <summary>关闭键：有提示／确认框就先收它，否则交给场景关页（原版 Esc 的同一条次序）。</summary>
    public void Escape()
    {
        if (ModalOpen)
        {
            Cancel();
            return;
        }

        Close();
    }

    // ── 动作（原版同名方法） ───────────────────────────────────────────────

    /// <summary>
    /// 选一类合成：清掉目标与配方（原版 <c>UIMix_ButtonMenuListExe</c> 里就是
    /// <c>UIMix_SetType(type)</c> 之后连带 reset 加工区），并把菜单列表收起来，
    /// 露出这一类自己的加工区。想换一类按左上角那枚「菜单」钮叫回来。
    /// </summary>
    /// <summary>
    /// 顶部选一个种类：左栏换成这一类的具体合成项（列表打开），目标与配方清掉。
    /// </summary>
    public void ChooseCategory(string category)
    {
        if (ModalOpen || _committing) return;

        _category = category;
        _target = null;
        _recipe = null;

        // 先落在这一类第一项上：这样「菜单」钮叫回来时左栏还是这一类的内容。
        var menus = CraftingCategories.MenusOf(category);
        if (_context?.Fusion is { } bench)
        {
            var first = bench.Catalog.Menus.FirstOrDefault(menu => menus.Contains(menu.Id));
            if (first is not null) _page = first.Id;
        }

        _menuOpen = true;
        _chaosList = false;
        Cancel();
    }

    public void Choose(string tab)
    {
        _page = tab;
        _category = CraftingCategories.OfMenu(tab);
        _target = null;
        _recipe = null;
        _menuOpen = false;

        // 混沌合成：进页先列两档（原版这一页只有一行菜单，两档在页内选）；
        // 其余四页的页签就是页本身。
        _chaosList = IsChaosPage;
        _tab = IsChaosPage ? CraftingCatalog.ChaosTier : tab;

        // 只有一条配方的页签（宝石孔）直接选中，省一次点击。
        if (_context?.Fusion is { } bench && !IsChaosPage && bench.Recipes(tab) is { Count: 1 } single)
            _recipe = single[0].Id;

        Cancel();
    }

    /// <summary>把菜单列表叫回来（原版 <c>UIMix_ButtonRecipeListOpenExe</c> 的效果）。</summary>
    public void OpenMenu()
    {
        if (ModalOpen || _committing) return;
        _menuOpen = true;
        Render();
    }

    /// <summary>选混沌的一档（混沌合成页里的两条配方）。</summary>
    public void PickTier(string tier)
    {
        if (ModalOpen || _committing) return;
        _tab = tier;
        _chaosList = false;
        _target = null;
        Render();
    }

    /// <summary>选配方（药水、宝石那两类）。</summary>
    public void Pick(string recipeId)
    {
        if (ModalOpen || _committing) return;
        _recipe = recipeId;
        Render();
    }

    /// <summary>选目标：先问能不能合成这一档，不能就把理由放进提示。</summary>
    public void Select(string target)
    {
        if (_context is not { } context) return;
        if (ModalOpen || _committing) return;

        // 药水、宝石两页是「选配方」而不是「选装备」，点背包格子不该弹「请选择道具」。
        // 混沌合成还停在两档列表上时同理：那一格还没出来。
        if (!NeedsTargetOf(context)) return;
        if (IsChaosPage && _chaosList) return;

        var problem = TargetProblemOf(context, target);

        if (problem is not null) _message = context.Message(problem);
        else _target = target;

        Render();
    }

    /// <summary>「组合」：出报价，进确认框；被拒就把理由放进提示。</summary>
    public void Begin()
    {
        if (_context is not { } context) return;
        if (ModalOpen || _committing) return;

        if (IsChaosPage)
        {
            if (_chaosList)
            {
                // 还没选档（两档列表正开着）：原版这时按「请选择道具」拦一下。
                _message = context.Message(CraftingCatalog.Notice.Target);
                Render();
                return;
            }

            try
            {
                _confirmation = context.Crafting.Quote(_tab, _target);
            }
            catch (CraftingError error)
            {
                _message = context.Message(error.Notice);
            }
        }
        else if (context.Fusion is { } bench && RecipeOf(context) is { } recipe)
        {
            try
            {
                _fusionConfirmation = bench.Quote(recipe.Id, recipe.NeedsTarget ? _target : null);
            }
            catch (FusionError error)
            {
                _message = context.Message(error.Notice);
            }
        }
        else
        {
            _message = context.Message(CraftingCatalog.Notice.Target);
        }

        Render();
    }

    /// <summary>
    /// 确认合成：提交前先把目标清掉（成功后才不残留旧目标），失败把目标放回去并显示理由。
    /// </summary>
    public void Confirm()
    {
        if (_context is not { } context) return;

        var quote = _confirmation;
        var fusion = _fusionConfirmation;
        if ((quote is null && fusion is null) || _committing) return;

        _committing = true;
        _confirmation = null;
        _fusionConfirmation = null;
        var target = _target;
        _target = null;

        var committed = false;
        try
        {
            if (quote is not null) context.Crafting.Commit(quote, context.Random ?? Random.Shared.NextDouble);
            else context.Fusion!.Commit(fusion!);

            committed = true;
            // 原版合成面板把 `audio.ui('craft')` 挂在提交成功的回调上。
            context.UiSound?.Invoke("craft");
        }
        catch (CraftingError error)
        {
            _target = target;
            _message = context.Message(error.Notice);
        }
        catch (FusionError error)
        {
            _target = target;
            _message = context.Message(error.Notice);
        }
        finally
        {
            _committing = false;
        }

        // 成功时背包与金币都变了，通知外层一起刷；失败只需本页重画显示理由。
        if (committed) context.Changed?.Invoke();
        Render();
    }

    /// <summary>收掉提示与确认框。</summary>
    public void Cancel()
    {
        _message = null;
        _confirmation = null;
        _fusionConfirmation = null;
        Render();
    }

    /// <summary>调试用：按物品 id 选目标，与点格子走同一条判定。</summary>
    public bool SelectById(string id)
    {
        if (_context?.Bag.Get(id) is null) return false;
        Select(id);
        return _target == id;
    }

    /// <summary>调试用：选背包里第一件能合成的装备（不出报价），核对左栏的名称行与数值行。</summary>
    public bool DebugSelect()
    {
        if (_context is not { } context) return false;
        if (IsChaosPage) _chaosList = false;

        foreach (var entry in context.Bag.Entries)
            if (TargetProblemOf(context, entry.Id) is null)
            {
                _target = entry.Id;
                Render();
                return true;
            }

        return false;
    }

    /// <summary>调试用：选背包里第一件能合成的装备并出报价（截图核对确认框）。</summary>
    public bool DebugQuote()
    {
        if (_context is not { } context) return false;
        // 还在两档列表上时先当作选了第一档（截图脚本不必先点一次）。
        if (IsChaosPage) _chaosList = false;

        foreach (var entry in context.Bag.Entries)
            if (TargetProblemOf(context, entry.Id) is null)
            {
                _target = entry.Id;
                Begin();
                return _confirmation is not null || _fusionConfirmation is not null;
            }

        return false;
    }

    // ── 整页 ──────────────────────────────────────────────────────────────

    public void Render()
    {
        if (_context is not { } context) return;

        PanelGfx.Clear(_content);
        PanelGfx.Clear(_top);
        if (_modal is not null)
        {
            _canvas.RemoveChild(_modal);
            _modal.QueueFree();
            _modal = null;
        }

        _drops.Clear();

        // 目标已经不在背包里（卖掉、用掉）就清掉，原版同样在重画入口做这一步。
        if (_target is not null && context.Bag.Entries.All(entry => entry.Id != _target))
            _target = null;

        DrawFrames(context);
        DrawHeader(context);
        DrawCategories(context);
        if (_menuOpen) DrawMenuList(context);
        else DrawLeftColumn(context);
        DrawBag(context);

        if (ModalOpen) DrawMessage(context);
    }

    private void DrawFrames(CraftingPanelContext context)
    {
        // 两栏都只有图框：面板里看到的是遮罩下的世界画面。
        PanelGfx.Border(context.Texture, context.Asset,
            CraftingLayouts.LeftFrame.X, CraftingLayouts.LeftFrame.Y,
            CraftingLayouts.LeftFrame.Width, CraftingLayouts.LeftFrame.Height, _content);
        PanelGfx.Border(context.Texture, context.Asset,
            CraftingLayouts.BagFrame.X, CraftingLayouts.BagFrame.Y,
            CraftingLayouts.BagFrame.Width, CraftingLayouts.BagFrame.Height, _content);

        // 左栏下半两块固定的框：上面成品、下面材料。
        var product = CraftingLayouts.ProductFrame;
        PanelGfx.Border(context.Texture, context.Asset, product.X, product.Y, product.Width,
            product.Height, _content);
        var material = CraftingLayouts.MaterialFrame;
        PanelGfx.Border(context.Texture, context.Asset, material.X, material.Y, material.Width,
            material.Height, _content);
    }

    /// <summary>
    /// 顶部那排「合成种类」：药水／宝石／装备。点一个就把左栏换成这一类的具体合成项。
    /// 它常驻（选完具体项进加工区时也在），换类别才动左栏，和下面那列「具体合成」分工不同。
    /// 版面见 <see cref="CraftingLayouts.Categories"/>，底图与菜单行同一枚胶囊。
    /// </summary>
    private void DrawCategories(CraftingPanelContext context)
    {
        var row = CraftingLayouts.Categories;

        for (var index = 0; index < CraftingCategories.All.Length; index += 1)
        {
            var (key, label, _) = CraftingCategories.All[index];
            var left = row.X + index * row.Stride;
            var selected = _category == key;
            var button = PanelGfx.Hit(left, row.Y, row.Width, row.Height, () => ChooseCategory(key), _top);

            PanelGfx.Patch(context.Texture, CraftingMenuRow.Image, row.Width, row.Height, button,
                CraftingMenuRow.Cap);

            if (selected)
            {
                var addBlend = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
                var lit = PanelGfx.Patch(context.Texture, CraftingMenuRow.Image, row.Width, row.Height,
                    button, CraftingMenuRow.Cap, addBlend);
                if (lit is not null) lit.Modulate = new Color(1f, 0.78f, 0.52f, 0.55f);
            }

            PanelGfx.CenteredAt(label, row.Width / 2f, row.Height / 2f, row.Width - 16f, row.TextSize,
                selected ? Gold : AreaColor, button);
        }
    }

    /// <summary>
    /// 顶上那行 NPC 名。原本和名条同一层的是五个横排页签，现在页签改成左栏的竖排菜单列表
    /// （见 <see cref="DrawMenuList"/>），这一层只剩名字。
    /// </summary>
    private void DrawHeader(CraftingPanelContext context)
    {
        var tiers = CraftingLayouts.Tiers;
        PanelGfx.Centered(context.ActorName, tiers.Name.X - 300f, tiers.Name.Y, 600f, tiers.NameSize,
            Gold, _top);
    }

    /// <summary>
    /// 左栏那一列「具体合成」：当前种类下的 1–2 项，各占一行，选中那行叠一层暖色。
    /// 行宽、行高与行间缝见 <see cref="CraftingLayouts.Menus"/>（比原版的满宽行收窄压低，
    /// 理由写在那边的注释里）。
    /// </summary>
    private void DrawMenuList(CraftingPanelContext context)
    {
        var menus = CraftingLayouts.Menus;
        var area = menus.Area;
        var tabs = Tabs(context);
        var stride = menus.RowHeight + menus.RowGap;
        var left = Math.Max(0f, (area.Width - menus.RowWidth) / 2f);

        var scroll = new ScrollContainer
        {
            Name = "MenuList",
            Position = new Vector2(area.X, area.Y),
            Size = new Vector2(area.Width, area.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        _content.AddChild(scroll);

        var list = new Control
        {
            CustomMinimumSize = new Vector2(area.Width, Math.Max(1, tabs.Count) * stride),
            Size = new Vector2(area.Width, Math.Max(1, tabs.Count) * stride),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        for (var index = 0; index < tabs.Count; index += 1)
        {
            var (key, label) = tabs[index];
            var top = index * stride;
            var selected = _page == key;
            var button = PanelGfx.Hit(left, top, menus.RowWidth, menus.RowHeight, () => Choose(key), list);

            // 整行底：原版是图集 19 那枚深色胶囊（UIMix_ButtonMenuListDraw 的 0x13/3 号块），
            // 不是通用按钮皮——通用皮是浅灰半透明的，铺上去会透着世界画面。
            var plate = PanelGfx.Patch(context.Texture, CraftingMenuRow.Image, menus.RowWidth,
                menus.RowHeight, button, CraftingMenuRow.Cap);

            if (selected && plate is not null)
            {
                // 选中行叠一层暖色（原版那层是 RGB(255,130,59) alpha 30 的填充；这里用同一枚
                // 胶囊做遮罩、加法混合，形状才跟着圆角走，不会在留白处露出方角）。
                var addBlend = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
                var lit = PanelGfx.Patch(context.Texture, CraftingMenuRow.Image, menus.RowWidth,
                    menus.RowHeight, button, CraftingMenuRow.Cap, addBlend);
                if (lit is not null) lit.Modulate = new Color(1f, 0.78f, 0.52f, 0.55f);
            }

            PanelGfx.CenteredAt(label, menus.RowWidth / 2f, menus.RowHeight / 2f, menus.RowWidth - 24f,
                menus.TextSize, selected ? Gold : AreaColor, button);
        }
    }

    /// <summary>
    /// 左栏那列「具体合成」：只列**当前种类**下的菜单项——药水合成／宝石强化、宝石孔生成／
    /// 混沌合成、传说装备。顺序取 <c>fusion.json</c> 的菜单顺序（原版文本池 35290–35294）。
    /// 混沌合成是**一行**，混沌／深渊混沌两档点击去之后再选。
    ///
    /// 传说装备一开始没有配方登录，页签照样列出来——点进去显示原版那句「没有合成配方可以使用」。
    /// </summary>
    private List<(string Key, string Label)> Tabs(CraftingPanelContext context)
    {
        var tabs = new List<(string Key, string Label)>();
        var menus = CraftingCategories.MenusOf(_category);

        if (context.Fusion is { } bench)
        {
            foreach (var menu in bench.Catalog.Menus)
            {
                if (!menus.Contains(menu.Id)) continue;
                if (menu.Id != FusionCatalog.LegendaryMenu && bench.Recipes(menu.Id).Count == 0) continue;
                tabs.Add((menu.Id, menu.Name));
            }

            return tabs;
        }

        // 没有融合器目录时退化成分档列表（正常进融合器不会走到这里）。
        foreach (var tier in Tiers)
            if (menus.Contains(tier) && context.Crafting.Catalog.Operations.TryGetValue(tier, out var operation))
                tabs.Add((tier, operation.Name));

        return tabs;
    }

    private void DrawLeftColumn(CraftingPanelContext context)
    {
        DrawMenuButton(context);
        if (!IsChaosPage) DrawFusionColumn(context);
        else if (_chaosList) DrawChaosTierList(context);
        else DrawChaosColumn(context);
    }

    /// <summary>
    /// 混沌合成页里两档的列表：混沌、深渊混沌。原版只有「混沌合成」一行菜单，
    /// 两档是同一页里的两条配方（`RECIPEBASE` 的 +11 掩码 bit1 一共就这两条）。
    /// 选完一档才露出目标格、材料与「组合」，与药水页「先选配方、再补材料」同一个节奏。
    /// </summary>
    private void DrawChaosTierList(CraftingPanelContext context)
    {
        var layout = CraftingLayouts.Recipes;
        var area = layout.Area;
        var bench = context.Bag;

        var tiers = Tiers
            .Where(tier => context.Crafting.Catalog.Operations.ContainsKey(tier))
            .Select(tier => (Key: tier, context.Crafting.Catalog.Operations[tier]))
            .ToArray();

        var scroll = new ScrollContainer
        {
            Position = new Vector2(area.X, area.Y),
            Size = new Vector2(area.Width, area.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        _content.AddChild(scroll);

        var list = new Control
        {
            CustomMinimumSize = new Vector2(area.Width, tiers.Length * layout.RowHeight),
            Size = new Vector2(area.Width, tiers.Length * layout.RowHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        for (var index = 0; index < tiers.Length; index += 1)
        {
            var (tier, operation) = tiers[index];
            var y = index * layout.RowHeight;
            var ready = operation.Materials.All(material => bench.Count(material.Item) >= material.Quantity);
            var row = PanelGfx.Hit(0f, y, area.Width, layout.RowHeight, () => PickTier(tier), list);
            var color = _tab == tier ? Gold : ready ? AreaColor : Short;
            PanelGfx.Text(operation.Name, 12f, (layout.RowHeight - layout.TextSize) / 2f, layout.TextSize,
                color, row);
        }
    }

    /// <summary>
    /// 加工区左上角那枚「菜单」钮：把五类合成的列表叫回来（原版菜单列表收起之后
    /// 由 <c>UIMix_ButtonRecipeListOpenExe</c> 再打开）。它落在左框左上角的空白处，
    /// 不压目标格（目标格从 x=204 起）也不压页眉的名字。
    /// </summary>
    private void DrawMenuButton(CraftingPanelContext context)
    {
        const float x = 10f, y = 6f, width = 116f, height = 36f;
        var button = PanelGfx.Hit(x, y, width, height, OpenMenu, _content);
        PanelGfx.ButtonSkin(context.Texture, width, height, button);
        PanelGfx.CenteredAt("菜单", width / 2f, height / 2f, width - 12f, 20, Gold, button);
        button.TooltipText = "回到合成菜单";
    }

    /// <summary>混沌两档：成品框（选中的装备）、四样材料、花费、组合按钮。</summary>
    private void DrawChaosColumn(CraftingPanelContext context)
    {
        DrawProductBlock(context, null);

        var operation = context.Crafting.Catalog.Operations.GetValueOrDefault(_tab);
        if (operation is null) return;

        DrawMaterials(context, operation.Materials
            .Select(material => (material.Item, material.Quantity)).ToArray());

        var entry = _target is null ? null : context.Bag.Get(_target);
        var cost = entry is null ? 0 : context.Items.Get(entry.ItemId).Level * operation.CostPerLevel;
        if (cost > 0) DrawCost(context, cost);
        DrawCraftButton(context);
    }

    /// <summary>
    /// 融合器的四类：配方列表在上，成品框与材料框固定在下。
    /// 宝石孔只有一条配方，不占列表那块（直接亮出成品格让人选装备）。
    /// </summary>
    private void DrawFusionColumn(CraftingPanelContext context)
    {
        if (context.Fusion is not { } bench) return;

        // 传说装备一条没学会时列表位置显示提示。
        var recipe = RecipeOf(context);
        if (recipe is not { NeedsTarget: true }) DrawRecipeList(context, bench);

        DrawProductBlock(context, recipe);

        if (recipe is null) return;

        DrawMaterials(context, recipe.Materials
            .Select(material => (material.Item, material.Quantity)).ToArray());

        var entry = _target is null ? null : bench.Bag.Get(_target);
        var cost = recipe.NeedsTarget && entry is not null
            ? context.Items.Get(entry.ItemId).Level * recipe.CostPerLevel
            : 0;
        if (cost > 0) DrawCost(context, cost);
        DrawCraftButton(context);
    }

    /// <summary>
    /// 成品框：固定产出的配方就亮出产物，改造类（混沌、宝石孔）亮出战中的那件装备，
    /// 什么都没选时摆一个空格。改造类同时是拖放落点，点一下清空。
    /// </summary>
    private void DrawProductBlock(CraftingPanelContext context, FusionRecipe? recipe)
    {
        var bag = context.Bag;
        var target = CraftingLayouts.Target;
        var entry = _target is null ? null : bag.Get(_target);
        var item = entry is null ? null : context.Items.Items.GetValueOrDefault(entry.ItemId);
        var product = recipe?.Product is { } productId
            ? context.Items.Items.GetValueOrDefault(productId)
            : null;
        var needsTarget = recipe is null || recipe.NeedsTarget;

        var slot = PanelGfx.Hit(target.Slot.X, target.Slot.Y, target.Slot.Width, target.Slot.Height, () =>
        {
            if (!needsTarget || _target is null) return;
            _target = null;
            Render();
        }, _content);
        PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), 0f, 0f, target.Slot.Width,
            target.Slot.Height, slot);
        if (needsTarget) _drops.Add(new DropTarget { Node = slot, Craft = true });

        // 固定产出类：成品就是配方产物，不参与选装备。
        if (product is not null)
        {
            PanelGfx.Image(context.Texture, product.Icon, 5f, 5f, 64f, 64f, slot);
            PanelGfx.Centered(product.Name, target.Name.X - target.TextWidth / 2f, target.Name.Y,
                target.TextWidth, target.NameSize, AreaColor, _content);
            return;
        }

        if (item is not null)
            PanelGfx.Image(context.Texture, item.Icon, 5f, 5f, 64f, 64f, slot);

        if (item is null || entry is null) return;

        var numbers = context.Stats.Equipment.GetValueOrDefault(entry.ItemId);
        var body = ItemDetailLines.Build(item, entry, numbers, context.Stats, context.Shops.Grades,
            new DescriptionMember(context.ClassId, context.Level), context.ClassNames);
        PanelGfx.Centered(body.Title, target.Name.X - target.TextWidth / 2f, target.Name.Y,
            target.TextWidth, target.NameSize, body.Color is null ? White : new Color(body.Color), _content);

        if (numbers is null) return;

        var power = EquipmentPowerCalculator.Power(numbers, entry);
        var text = item.PriceKind == "weapon"
            ? $"等级 {ChaosEquipment.EquipmentLevel(item.Level, entry)}　" +
              $"物理攻击 {power.Attack}　魔法攻击 {power.MagicAttack}"
            : $"等级 {ChaosEquipment.EquipmentLevel(item.Level, entry)}　防御力 {power.Defense}";
        PanelGfx.Centered(text, target.Power.X - target.TextWidth / 2f, target.Power.Y,
            target.TextWidth, target.PowerSize, AreaColor, _content);
    }

    /// <summary>
    /// 配方列表：一行一条，选中那条高亮；材料凑不齐的行把名字压暗，和材料格上的红字同口径。
    /// 列表占掉原本「目标格＋名称行」那块，材料格与按钮不动。
    /// </summary>
    private void DrawRecipeList(CraftingPanelContext context, FusionBench bench)
    {
        var layout = CraftingLayouts.Recipes;
        var recipes = bench.Recipes(_tab);
        var area = layout.Area;

        // 传说装备一条都没学会：原版这时给一句「没有合成配方可以使用……」（文本 35299）。
        if (recipes.Count == 0)
        {
            var hint = PanelGfx.Text(context.Message(CraftingCatalog.Notice.NoRecipe).Trim(), 12f,
                layout.RowHeight * 0.5f, layout.TextSize, AreaColor, _content);
            hint.Position = new Vector2(area.X, area.Y + layout.RowHeight * 0.5f);
            hint.Size = new Vector2(area.Width - 24f, layout.RowHeight * 3f);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return;
        }

        var scroll = new ScrollContainer
        {
            Position = new Vector2(area.X, area.Y),
            Size = new Vector2(area.Width, area.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        _content.AddChild(scroll);

        var list = new Control
        {
            CustomMinimumSize = new Vector2(area.Width, recipes.Count * layout.RowHeight),
            Size = new Vector2(area.Width, recipes.Count * layout.RowHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        for (var index = 0; index < recipes.Count; index += 1)
        {
            var recipe = recipes[index];
            var y = index * layout.RowHeight;
            var ready = recipe.Materials.All(material => bench.Bag.Count(material.Item) >= material.Quantity);

            var row = PanelGfx.Hit(0f, y, area.Width, layout.RowHeight, () => Pick(recipe.Id), list);

            // 选中那条用亮色，材料不齐的用红色（与材料格上的红字同口径），其余是区域色。
            var color = recipe.Id == _recipe ? Gold : ready ? AreaColor : Short;
            PanelGfx.Text(recipe.Name, 12f, (layout.RowHeight - layout.TextSize) / 2f, layout.TextSize,
                color, row);
        }
    }

    /// <summary>材料格：数量在格心下方，不够时标红。</summary>
    private void DrawMaterials(CraftingPanelContext context, (string Item, int Quantity)[] materials)
    {
        var bag = context.Bag;
        var layout = CraftingLayouts.Materials;

        for (var index = 0; index < materials.Length; index += 1)
        {
            var (item, quantity) = materials[index];
            var x = layout.X + index * layout.Stride;
            var available = bag.Count(item);
            var definition = context.Items.Items.GetValueOrDefault(item);

            PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), x, layout.Y,
                layout.SlotSize, layout.SlotSize, _content);
            PanelGfx.Image(context.Texture, definition?.Icon, x + layout.Icon.X,
                layout.Y + layout.Icon.Y, layout.Icon.Size, layout.Icon.Size, _content);
            PanelGfx.Centered($"{available}/{quantity}", x, layout.Count.Y, layout.SlotSize,
                layout.TextSize, available < quantity ? Short : AreaColor, _content);
        }
    }

    /// <summary>花费：拆成金／银／铜三枚币。</summary>
    private void DrawCost(CraftingPanelContext context, int cost)
    {
        var layout = CraftingLayouts.Cost;
        var coins = MoneyDisplay.SplitMoney(cost);
        var units = new (string Key, int Amount)[] { ("gold", coins.Gold), ("silver", coins.Silver), ("copper", coins.Copper) };
        for (var index = 0; index < units.Length; index += 1)
        {
            var x = layout.X + index * layout.Stride;
            PanelGfx.Image(context.Texture, context.Asset($"craft-money-{units[index].Key}"), x, layout.Y,
                layout.CoinWidth, layout.CoinHeight, _content);
            PanelGfx.Text(units[index].Amount.ToString(), x + layout.Digit.X, layout.Y + layout.Digit.Y,
                layout.TextSize, White, _content);
        }
    }

    /// <summary>「组合」：原版那张 229×82 的专用按钮图按原始尺寸盖在 205×62 的命中区上。</summary>
    private void DrawCraftButton(CraftingPanelContext context)
    {
        var box = CraftingLayouts.CraftButton;
        PanelGfx.NativeImageButton(context.Texture, context.Asset, "craft-button", box.X, box.Y, box.Width,
            box.Height, Begin, _content);
    }

    /// <summary>右栏：背包网格（四列，按侧边分类筛）、分类列、金额。版面直接借背包页的那一套。</summary>
    private void DrawBag(CraftingPanelContext context)
    {
        var bag = context.Bag;
        var layout = BagLayouts.Create();
        var grid = layout.Grid;
        var cells = CellsOf(bag, _filter);
        var (slotCount, slots) = InventoryViews.Layout(cells, _filter);
        var rows = (slotCount + grid.Columns - 1) / grid.Columns;

        var scroll = new ScrollContainer
        {
            Position = new Vector2(grid.X, grid.Y),
            Size = new Vector2(grid.Width, grid.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            // 原版的滚动区不画滚动条，靠滚轮；这里同样不画但滚轮可用。
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        _content.AddChild(scroll);

        var list = new Control
        {
            CustomMinimumSize = new Vector2(grid.Width, rows * grid.Stride),
            Size = new Vector2(grid.Width, rows * grid.Stride),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        for (var index = 0; index < slotCount; index += 1)
        {
            var cell = slots[index];
            var x = index % grid.Columns * grid.Stride;
            var y = index / grid.Columns * grid.Stride;

            if (cell.Entry is null)
            {
                var blank = PanelGfx.Hit(x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, () => { }, list);
                PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), 0f, 0f,
                    ItemLayout.SlotSize, ItemLayout.SlotSize, blank);
                _drops.Add(new DropTarget { Node = blank, View = cell.View, Cell = cell.Cell });
                continue;
            }

            var entry = cell.Entry;
            var item = context.Items.Items.GetValueOrDefault(entry.ItemId);
            var button = PanelGfx.Hit(x, y, ItemLayout.SlotSize, ItemLayout.SlotSize,
                () => Select(entry.Id), list);
            PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), 0f, 0f, ItemLayout.SlotSize,
                ItemLayout.SlotSize, button);
            PanelGfx.Image(context.Texture, item?.Icon, 5f, 5f, 64f, 64f, button);
            if (entry.Id == _target)
                PanelGfx.Image(context.Texture, context.Asset("inventory-selected"), -5f, -5f, 84f, 84f,
                    button);

            // 角标与背包页同口径：可堆叠的右下数量、强化等级左上。
            if (item is { Stackable: true })
            {
                var badge = new Label
                {
                    Text = entry.Quantity.ToString(),
                    Position = new Vector2(layout.Badge.X - 40f, layout.Badge.Y),
                    Size = new Vector2(40f, 20f),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                badge.AddThemeFontSizeOverride("font_size", 20);
                badge.AddThemeColorOverride("font_color", new Color(layout.Badge.Color));
                button.AddChild(badge);
            }

            if (entry.Enhancement != 0)
                PanelGfx.Text($"+{entry.Enhancement}", 2f, 2f, 17, Gold, button);

            var entryId = entry.Id;
            button.ButtonDown += () => BeginDrag(entryId);
            _drops.Add(new DropTarget { Node = button, EntryId = entryId, View = cell.View, Cell = cell.Cell });
        }

        scroll.ScrollVertical = _offset;
        scroll.GetVScrollBar().ValueChanged += value => _offset = (int)value;

        DrawSideFilters(context, layout);

        // 钱包：先币后数，单位间距 103，数字在币右侧 44、下移 6，白色。
        var money = layout.Money;
        var wallet = MoneyDisplay.SplitMoney(context.Session.Money);
        var walletUnits = new (string Key, int Amount)[]
        {
            ("gold", wallet.Gold), ("silver", wallet.Silver), ("copper", wallet.Copper),
        };
        for (var index = 0; index < walletUnits.Length; index += 1)
        {
            var x = money.X + index * money.Stride;
            PanelGfx.Image(context.Texture, context.Asset($"craft-money-{walletUnits[index].Key}"), x, money.Y,
                money.CoinWidth, money.CoinHeight, _content);
            PanelGfx.Text(walletUnits[index].Amount.ToString(), x + money.Digit.X, money.Y + money.Digit.Y,
                20, White, _content);
        }
    }

    /// <summary>背包栏右侧那六个分类按钮，与背包页、商店页同一列同一套画法。</summary>
    private void DrawSideFilters(CraftingPanelContext context, BagLayout layout)
    {
        var side = layout.SideButtons;
        var filters = InventoryViews.SideFilters;

        for (var index = 0; index < filters.Length; index += 1)
        {
            var filter = filters[index];
            var button = PanelGfx.Hit(side.X, side.Y + side.Offsets[index], side.Width, side.Height, () =>
            {
                _filter = filter;
                _offset = 0;
                Render();
            }, _content);

            PanelGfx.Image(context.Texture, context.Asset("page-button-frame"), -5f, -12f, 0f, 0f, button);
            if (_filter == filter)
                PanelGfx.Image(context.Texture, context.Asset("page-button-selected"), -5f, -12f, 0f, 0f,
                    button);
            PanelGfx.CenteredAt(InventoryViews.LabelOf(filter), side.Width / 2f, side.Height / 2f,
                side.Width - 6f, BagLayouts.SideFilterTextSize, Gold, button);
        }

        if (_filter == filters[0])
            PanelGfx.Image(context.Texture, context.Asset("column-cap-top"), side.X - 19f, side.Y - 12f, 21f,
                34f, _content);
        if (_filter == filters[^1])
            PanelGfx.Image(context.Texture, context.Asset("column-cap-bottom"), side.X - 19f,
                side.Y + side.Offsets[^1] + 38f, 21f, 34f, _content);
    }

    /// <summary>原生提示横带：提示只有一个「确认」，确认框是「是／否」，都居中铺满整屏。</summary>
    private void DrawMessage(CraftingPanelContext context)
    {
        var modal = new Control
        {
            Name = "Modal",
            MouseFilter = MouseFilterEnum.Ignore,
            Position = Vector2.Zero,
            Size = new Vector2(DesignWidth, DesignHeight),
        };
        _canvas.AddChild(modal);
        _modal = modal;

        // 弹层开着时整页按钮不该还能点（原版是 `surface.enabled` 里排除 modalOpen）。
        // 挡板先加、横带后加，横带自己的按钮仍然在上层、照常可点。
        var shield = new Control
        {
            Name = "Shield",
            Position = Vector2.Zero,
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Stop,
        };
        modal.AddChild(shield);

        var message = _message ?? context.Message("craft-confirm");
        PanelGfx.NativeMessage(context.Texture, context.Asset, message,
            accept: _message is not null ? Cancel : Confirm,
            cancel: _confirmation is not null || _fusionConfirmation is not null ? Cancel : null,
            parent: modal);
    }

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

    // ── 拖动（原版 startDrag / endDrag 的合成页那一份） ─────────────────────

    private void BeginDrag(string entryId)
    {
        if (_context is null || ModalOpen) return;

        CancelDrag();
        _drag = new DragState { EntryId = entryId, Start = _canvas.GetLocalMousePosition() };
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
        if (_drag is null) return;
        if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) return;

        if (_drag.Active) EndDrag();
        else CancelDrag();
    }

    private void ActivateDrag(DragState drag, Vector2 pointer)
    {
        if (_context is not { } context) return;
        if (context.Bag.Get(drag.EntryId) is not { } entry) { CancelDrag(); return; }

        drag.Active = true;
        Render();

        var item = context.Items.Items.GetValueOrDefault(entry.ItemId);
        var ghost = PanelGfx.Image(context.Texture, item?.Icon,
            pointer.X - DragGhostSize / 2f, pointer.Y - DragGhostSize / 2f, DragGhostSize, DragGhostSize,
            _canvas);
        if (ghost is null) return;

        ghost.Modulate = new Color(1f, 1f, 1f, .8f);
        drag.Ghost = ghost;
    }

    /// <summary>松手：丢进合成格就选目标，丢在格子上就换位（原版 <c>target.craft</c> 优先）。</summary>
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

        if (target.Craft)
        {
            Select(entryId);
            return;
        }

        if (target.Cell is { } cell && target.View is { } view)
        {
            context.Bag.PlaceInCell(entryId, view, cell);
            context.Changed?.Invoke();
            Render();
        }
    }

    private void CancelDrag()
    {
        if (_drag?.Ghost is { } ghost && GodotObject.IsInstanceValid(ghost))
        {
            _canvas.RemoveChild(ghost);
            ghost.QueueFree();
        }

        _drag = null;
    }

    /// <summary>调试用：把物品拖进合成格，走与真实拖动同一条落点判定。</summary>
    public bool DebugDrag(string entryId)
    {
        if (_context is null) return false;

        // 合成目标格只在加工区里建出来：菜单列表或混沌两档列表正开着时先切过去。
        if (_menuOpen || (IsChaosPage && _chaosList))
        {
            _menuOpen = false;
            if (IsChaosPage) _chaosList = false;
            Render();
        }

        var slot = _drops.FirstOrDefault(drop => drop.Craft);
        if (slot is null) return false;

        _drag = new DragState { EntryId = entryId, Active = true };
        EndDrag(slot.Node.GetGlobalRect().GetCenter());
        return _target == entryId;
    }

    /// <summary>调试用：当前页签清单（键、标题），核对是不是五档。</summary>
    public List<(string Key, string Label)> DebugTabs() =>
        _context is { } context ? Tabs(context) : [];

    /// <summary>调试用：菜单列表是否正开着（原版左栏那列五类合成）。</summary>
    public bool DebugMenuOpen => _menuOpen;

    /// <summary>调试用：某个页签下的配方条数。</summary>
    public int DebugRecipeCount(string tab)
    {
        if (_context?.Fusion is not { } bench) return 0;
        // 混沌合成页列的是两档，条数按 crafting.json 的档位数算。
        if (tab == FusionCatalog.ChaosMenu)
            return Tiers.Count(tier => _context.Crafting.Catalog.Operations.ContainsKey(tier));
        if (tab is CraftingCatalog.ChaosTier or CraftingCatalog.EpicChaosTier) return 1;
        return bench.Recipes(tab).Count;
    }

    /// <summary>调试用：混沌合成页是不是正列着两档。</summary>
    public bool DebugChaosList => _chaosList;

    /// <summary>调试用：切到某个页签并选中它第一条配方，返回选中的配方 id。</summary>
    public string? DebugPickFirst(string tab)
    {
        Choose(tab);
        if (_context?.Fusion is not { } bench) return null;
        var first = bench.Recipes(tab).FirstOrDefault();
        if (first is null) return null;
        Pick(first.Id);
        return _recipe;
    }

    /// <summary>调试用：当前提示文案（没有就是 <c>null</c>）。</summary>
    public string? DebugMessage => _message;
}
