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
/// 融合器的装备合成页，逐条对照原版与 <c>src/ui/crafting-layout.cs</c>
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

    /// <summary>当前菜单页：五类之一，取 <c>fusion.json</c> 的菜单 id（原版文本池 35290–35294 的顺序）。</summary>
    private string _page = FusionCatalog.ChaosMenu;

    /// <summary>
    /// 当前页签。非混沌页就是所在页本身；混沌合成页则是档位 key（混沌／深渊混沌）——
    /// 原版只有一行「混沌合成」，两档是同一页里的两条配方，规则仍走
    /// <see cref="EquipmentCrafting"/>（<c>crafting.json</c>）。
    /// </summary>
    private string _tab = CraftingCatalog.ChaosTier;

    /// <summary>
    /// 左栏当前是哪一副面孔。原版这三套控件叠在同一块区域、靠显隐切换（见 SO_REVERSE §17.11）：
    /// 先看五类菜单，选一类看这一类的配方，选中一条才看加工区。
    /// </summary>
    private LeftView _view = LeftView.Menu;

    /// <summary>融合器配方 id（药水、宝石、宝石孔这三类用）。</summary>
    private string? _recipe;

    /// <summary>
    /// 批量次数：固定产出类（药水、宝石、传说装备）可以一次连着做多份。
    /// 改造类（宝石孔）每批只能改一次，这时这个值不参与（见 <see cref="BatchTimes"/>）。
    /// </summary>
    private int _batch = 1;

    /// <summary>左栏三副面孔：五类菜单／这一类的配方／某一项的加工区。</summary>
    private enum LeftView
    {
        Menu,
        Recipes,
        Detail,
    }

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

    /// <summary>
    /// 这一次要连着做几份。只有固定产出类（有 <c>Product</c>）才认批量；
    /// 改造类（宝石孔）每批只能改同一件装备一次，恒为 1。
    /// </summary>
    private int BatchTimes(CraftingPanelContext context) =>
        RecipeOf(context) is { Product: not null } ? Math.Max(1, _batch) : 1;

    /// <summary>当前配方材料够做几次（上限给「＋」和提示文案用）。</summary>
    private int MaxBatchOf(CraftingPanelContext context) =>
        RecipeOf(context) is { Product: not null } recipe && context.Fusion is { } bench
            ? bench.MaxBatch(recipe.Id)
            : 1;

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
        // 手机横向比 3:2 宽时视口会变宽（stretch/aspect=expand），画布要钉在屏幕中央。
        DesignStage.Center(_canvas);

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
        _page = FusionCatalog.PotionMenu;
        _tab = CraftingCatalog.ChaosTier;
        _recipe = null;
        // 一进来先给左栏那列五类菜单，选完一类才换。
        _view = LeftView.Menu;
        _target = null;
        _batch = 1;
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
    public void Choose(string tab)
    {
        _page = tab;
        _target = null;
        _recipe = null;
        _batch = 1;
        _tab = IsChaosPage ? CraftingCatalog.ChaosTier : tab;

        // 只有一条配方的页签（宝石孔）直接选中，省一次点击。
        if (_context?.Fusion is { } bench && !IsChaosPage && bench.Recipes(tab) is { Count: 1 } single)
            _recipe = single[0].Id;

        // 有配方列表的先看列表（混沌合成那页列的是两档），只有一条的直接进加工区。
        _view = NeedsRecipeList() ? LeftView.Recipes : LeftView.Detail;

        Cancel();
    }

    /// <summary>
    /// 这一类要不要先出列表：混沌合成列的是两档，其余页看配方条数——超过一条就列出来让人挑，
    /// 只有一条（宝石孔）直接进加工区。
    /// </summary>
    private bool NeedsRecipeList()
    {
        if (IsChaosPage) return Tiers.Count(tier => _context?.Crafting.Catalog.Operations.ContainsKey(tier) == true) > 1;
        return _context?.Fusion is { } bench && bench.Recipes(_tab).Count > 1;
    }

    /// <summary>把菜单列表叫回来（原版 <c>UIMix_ButtonRecipeListOpenExe</c> 的效果）。</summary>
    public void OpenMenu()
    {
        if (ModalOpen || _committing) return;
        _view = LeftView.Menu;
        Render();
    }

    /// <summary>选混沌的一档（混沌合成页里的两条配方）。</summary>
    public void PickTier(string tier)
    {
        if (ModalOpen || _committing) return;
        _tab = tier;
        _view = LeftView.Detail;
        _target = null;
        Render();
    }

    /// <summary>选配方（药水、宝石那两类）。</summary>
    public void Pick(string recipeId)
    {
        if (ModalOpen || _committing) return;
        _recipe = recipeId;
        _batch = 1;
        _view = LeftView.Detail;
        Render();
    }

    /// <summary>
    /// 改批量次数（「−／＋」和点中间那个数字都走这里）。夹在 1 与「材料够做几次」之间：
    /// 材料只够做 2 次时最多就到 2，免得点出一串红字再去猜为什么做不出来。
    /// </summary>
    public void SetBatch(int times)
    {
        if (ModalOpen || _committing || _context is not { } context) return;
        if (RecipeOf(context) is not { Product: not null }) return;
        _batch = Math.Clamp(times, 1, MaxBatchOf(context));
        Render();
    }

    /// <summary>
    /// 现在能当目标的道具（背包里的顺序）。目标格两侧那两枚三角就在这份名单里循环——
    /// 原版 <c>UIMix_ButtonUpExe</c>/<c>DownExe</c> 只做序号 ±1 回绕，真正的「能不能用」
    /// 仍由各处 <see cref="TargetProblemOf"/> 判，这里先筛掉不能用的，免得转过一圈全是提示。
    /// </summary>
    private List<string> TargetCandidates(CraftingPanelContext context) =>
        context.Bag.Entries
            .Where(entry => TargetProblemOf(context, entry.Id) is null)
            .Select(entry => entry.Id)
            .ToList();

    /// <summary>
    /// 按 −1／+1 切换目标。没选过时按方向取首尾（往上＝最后一件，往下＝第一件），
    /// 到头回绕——与反汇编里的 <c>index = index % count + 1</c>、`−1 回绕` 同义。
    /// </summary>
    public void CycleTarget(int direction)
    {
        if (_context is not { } context || ModalOpen || _committing) return;
        if (_view != LeftView.Detail || !NeedsTargetOf(context)) return;

        var candidates = TargetCandidates(context);
        if (candidates.Count == 0) return;

        var index = _target is null ? -1 : candidates.IndexOf(_target);
        var next = index < 0
            ? (direction >= 0 ? 0 : candidates.Count - 1)
            : ((index + direction) % candidates.Count + candidates.Count) % candidates.Count;

        _target = candidates[next];
        Render();
    }

    /// <summary>调试用：直接摆到某个批量次数（截图与自检用）。</summary>
    public bool DebugBatch(int times)
    {
        if (_context is not { } context || RecipeOf(context) is not { Product: not null }) return false;
        SetBatch(times);
        return _batch == times;
    }

    /// <summary>选目标：先问能不能合成这一档，不能就把理由放进提示。</summary>
    public void Select(string target)
    {
        if (_context is not { } context) return;
        if (ModalOpen || _committing) return;

        // 药水、宝石两页是「选配方」而不是「选装备」，点背包格子不该弹「请选择道具」。
        // 混沌合成还停在两档列表上时同理：那一格还没出来。
        if (!NeedsTargetOf(context)) return;
        if (_view != LeftView.Detail) return;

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
            if (_view != LeftView.Detail)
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
                _fusionConfirmation = bench.Quote(recipe.Id, recipe.NeedsTarget ? _target : null,
                    BatchTimes(context));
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

        // 做完一批材料就少了：把次数夹回「现在还够做几次」，免得界面上挂着一个做不出来的 ×5。
        if (committed)
        {
            _batch = Math.Clamp(_batch, 1, Math.Max(1, MaxBatchOf(context)));
            context.Changed?.Invoke();
        }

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
        _view = LeftView.Detail;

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
        _view = LeftView.Detail;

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
        if (_view == LeftView.Menu) DrawMenuList(context);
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

        // 原版 UIMix_CreateMainControl 的建行循环正好建 5 行（cmp r6,#0x14 配 adds r6,#4），
        // 顺序就是文本池 35290–35294：药水合成、宝石强化、宝石孔生成、混沌合成、传说装备。
        if (context.Fusion is { } bench)
        {
            foreach (var menu in bench.Catalog.Menus)
            {
                if (menu.Id != FusionCatalog.LegendaryMenu && bench.Recipes(menu.Id).Count == 0) continue;
                tabs.Add((menu.Id, menu.Name));
            }

            return tabs;
        }

        // 没有融合器目录时退化成分档列表（正常进融合器不会走到这里）。
        foreach (var tier in Tiers)
            if (context.Crafting.Catalog.Operations.TryGetValue(tier, out var operation))
                tabs.Add((tier, operation.Name));

        return tabs;
    }

    private void DrawLeftColumn(CraftingPanelContext context)
    {
        DrawMenuButton(context);

        if (_view == LeftView.Recipes)
        {
            if (IsChaosPage) DrawChaosTierList(context);
            else DrawRecipeList(context);
            return;
        }

        DrawDetail(context);
    }

    /// <summary>加工区：合成格（产物或选中的装备）、材料组、组合钮。</summary>
    private void DrawDetail(CraftingPanelContext context)
    {
        var recipe = RecipeOf(context);
        var times = BatchTimes(context);
        DrawProductBlock(context, recipe, times);

        var operation = IsChaosPage ? context.Crafting.Catalog.Operations.GetValueOrDefault(_tab) : null;
        var materials = IsChaosPage
            ? operation?.Materials.Select(material => (material.Item, material.Quantity)).ToArray()
            : recipe?.Materials.Select(material => (material.Item, material.Quantity)).ToArray();
        if (materials is null) return;

        // 材料格上的「已有／需要」按批量放大：做 3 次就要 9 片叶子，玩家看到的必须是 9。
        DrawMaterials(context, materials, times);

        var bag = context.Bag;
        var entry = _target is null ? null : bag.Get(_target);
        var perLevel = IsChaosPage ? operation?.CostPerLevel ?? 0 : recipe?.CostPerLevel ?? 0;
        var cost = entry is null ? 0 : context.Items.Get(entry.ItemId).Level * perLevel;
        if (cost > 0) DrawCost(context, cost);

        // 批量那一行只给固定产出类：改造类（宝石孔）一次只能改一件装备。
        // 它和花费行抢同一条带（花费在 306、批量在 318），而固定产出类的 costPerLevel 目前
        // 全是 0（合成免费），所以不会真的撞上；日后要收费就把花费挪到材料组右侧再打开批量。
        if (recipe is { Product: not null } && cost <= 0) DrawBatchRow(context, times);

        DrawCraftButton(context);
    }

    /// <summary>
    /// 批量合成那一行：左边「−」、中间「批量 ×N」、右边「＋」。点中间的数字一次跳到材料
    /// 够做的上限，省得连点十几下。文字在材料不够时标红（与材料格同一口径）。
    /// </summary>
    private void DrawBatchRow(CraftingPanelContext context, int times)
    {
        var layout = CraftingLayouts.Batch;
        var max = MaxBatchOf(context);

        // 两端用菜单行那枚深色胶囊的小号版（cap 收到 10）：通用按钮皮的 cap 是 80，
        // 铺到 34 宽会被压成两个小圆点，看不清是按钮。
        static void SmallButton(CraftingPanelContext context, float x, float y, float width,
            float height, string glyph, Color color, Action action, Control parent)
        {
            var hit = PanelGfx.Hit(x, y, width, height, action, parent);
            PanelGfx.Patch(context.Texture, CraftingMenuRow.Image, width, height, hit, 10f);
            PanelGfx.CenteredAt(glyph, width / 2f, height / 2f, width - 6f, 24, color, hit);
        }

        SmallButton(context, layout.X, layout.Y, layout.Step, layout.Height, "−",
            times > 1 ? Gold : Short, () => SetBatch(times - 1), _content);
        SmallButton(context, layout.X + layout.Width - layout.Step, layout.Y, layout.Step,
            layout.Height, "＋", times < max ? Gold : Short, () => SetBatch(times + 1), _content);

        // 中间那块：点一下跳到「材料够做的上限」。
        var middle = PanelGfx.Hit(layout.X + layout.Step, layout.Y,
            layout.Width - layout.Step * 2f, layout.Height, () => SetBatch(max), _content);
        middle.TooltipText = $"材料够做 {max} 次（点这里直接跳到上限）";
        PanelGfx.CenteredAt($"批量 ×{times}", (layout.Width - layout.Step * 2f) / 2f,
            layout.Height / 2f, layout.Width - layout.Step * 2f - 8f, layout.TextSize,
            times > 1 ? Gold : AreaColor, middle);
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

    /// <summary>
    /// 成品框：固定产出的配方就亮出产物，改造类（混沌、宝石孔）亮出战中的那件装备，
    /// 什么都没选时摆一个空格。改造类同时是拖放落点，点一下清空。
    /// </summary>
    private void DrawProductBlock(CraftingPanelContext context, FusionRecipe? recipe, int times = 1)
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
        if (needsTarget)
        {
            _drops.Add(new DropTarget { Node = slot, Craft = true });
            DrawTargetArrows(context);
        }

        // 固定产出类：成品就是配方产物，不参与选装备。
        if (product is not null)
        {
            PanelGfx.Image(context.Texture, product.Icon, 5f, 5f, 64f, 64f, slot);

            // 批量时在格内右下角标「×N」，一眼看出这一次出几份。
            if (times > 1)
                PanelGfx.Text($"×{times}", target.Slot.Width - 30f, target.Slot.Height - 24f, 16,
                    Gold, slot);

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
    /// 目标格两侧的切换三角（原版 <c>UIMix_ButtonUpExe</c>/<c>DownExe</c>）：在可当目标的
    /// 道具之间循环，不用回背包点。只有一个候选时压暗，点了也不会有变化。
    /// </summary>
    private void DrawTargetArrows(CraftingPanelContext context)
    {
        var enabled = TargetCandidates(context).Count > 1;
        var size = Math.Min(CraftingLayouts.TargetPrev.Width, CraftingLayouts.TargetPrev.Height) - 10f;

        void Arrow(UiRect rect, bool flip, int direction, string tip)
        {
            var hit = PanelGfx.Hit(rect.X, rect.Y, rect.Width, rect.Height,
                () => CycleTarget(direction), _content);
            var icon = PanelGfx.Image(context.Texture, CraftingLayouts.TargetArrowImage,
                (rect.Width - size) / 2f, (rect.Height - size) / 2f, size, size, hit, flipH: flip);
            if (icon is not null && !enabled) icon.Modulate = new Color(1f, 1f, 1f, 0.45f);
            hit.TooltipText = tip;
        }

        Arrow(CraftingLayouts.TargetPrev, false, -1, "上一件可合成的道具");
        Arrow(CraftingLayouts.TargetNext, true, 1, "下一件可合成的道具");
    }

    /// <summary>
    /// 配方列表：一行一条，选中那条高亮；材料凑不齐的行把名字压暗，和材料格上的红字同口径。
    /// 列表占掉原本「目标格＋名称行」那块，材料格与按钮不动。
    /// </summary>
    private void DrawRecipeList(CraftingPanelContext context)
    {
        var layout = CraftingLayouts.Recipes;
        var recipes = _context?.Fusion is { } bench ? bench.Recipes(_tab) : [];
        var bag = context.Bag;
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
            var ready = recipe.Materials.All(material => bag.Count(material.Item) >= material.Quantity);

            var row = PanelGfx.Hit(0f, y, area.Width, layout.RowHeight, () => Pick(recipe.Id), list);

            // 选中那条用亮色，材料不齐的用红色（与材料格上的红字同口径），其余是区域色。
            var color = recipe.Id == _recipe ? Gold : ready ? AreaColor : Short;
            PanelGfx.Text(recipe.Name, 12f, (layout.RowHeight - layout.TextSize) / 2f, layout.TextSize,
                color, row);
        }
    }

    /// <summary>材料格：数量在格心下方，不够时标红；批量时「需要」按次数累计。</summary>
    private void DrawMaterials(CraftingPanelContext context, (string Item, int Quantity)[] materials,
        int times = 1)
    {
        var bag = context.Bag;
        var layout = CraftingLayouts.Materials;

        for (var index = 0; index < materials.Length; index += 1)
        {
            var (item, quantity) = materials[index];
            var x = layout.X + index * layout.Stride;
            var available = bag.Count(item);
            var required = quantity * Math.Max(1, times);
            var definition = context.Items.Items.GetValueOrDefault(item);

            PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), x, layout.Y,
                layout.SlotSize, layout.SlotSize, _content);
            PanelGfx.Image(context.Texture, definition?.Icon, x + layout.Icon.X,
                layout.Y + layout.Icon.Y, layout.Icon.Size, layout.Icon.Size, _content);
            // 组高就是格子高，没有多余的竖排空间，数量写在格内下沿。
            PanelGfx.Centered($"{available}/{required}", x, layout.Y + layout.Count.Y, layout.SlotSize,
                layout.TextSize, available < required ? Short : AreaColor, _content);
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
        var layout = BagLayouts.Create(CraftingLayouts.BagFrame.X);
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

        // 批量时把次数写在第二行——原版那句「是否以当前的配方来合成？」一个字不改。
        if (_message is null && _fusionConfirmation is { Batch: > 1 } pending)
            message = $"{message}\n连续合成 {pending.Batch} 次";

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
        if (_view != LeftView.Detail)
        {
            _view = LeftView.Detail;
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
    public bool DebugMenuOpen => _view == LeftView.Menu;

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
    public bool DebugChaosList => _view == LeftView.Recipes && IsChaosPage;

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

    /// <summary>调试用：当前选中的目标道具 id。</summary>
    public string? DebugTarget => _target;

    /// <summary>调试用：按方向切一次目标，返回是否切到了新的（没候选时为 false）。</summary>
    public bool DebugCycleTarget(int direction)
    {
        var before = _target;
        CycleTarget(direction);
        return _target is not null && _target != before;
    }

    /// <summary>调试用：当前能当目标的道具件数。</summary>
    public int DebugTargetCount()
    {
        if (_context is not { } context) return 0;
        return TargetCandidates(context).Count;
    }
}
