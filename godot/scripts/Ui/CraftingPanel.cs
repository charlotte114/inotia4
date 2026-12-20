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
/// 合成页要用的外部依赖：合成规则、物品与属性表、品质表、面板文案、会话与主角身份。
/// 标题前的「太古的」「死亡」这类前缀靠品质分档表取，所以整份 <see cref="ShopCatalog"/>
/// 也要传进来。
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
    public string? Asset(string key) => Panels.Asset(key);

    public string Message(string key) => Panels.Message(key);

    public Bag Bag => Fusion?.Bag ?? Crafting.Bag;
}

public partial class CraftingPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private static readonly Color Gold = new("#f3deb0");

    private static readonly Color White = new("#ffffff");

    private static readonly Color AreaColor = new(ShopLayouts.AreaColor);

    private static readonly Color Short = new("#e07a6a");

    private static readonly Color Muted = new(1f, 1f, 1f, 0.32f);

    private static readonly Color PanelFill = new(0.075f, 0.06f, 0.048f, 0.9f);

    private static readonly Color BagPanelFill = new(0.068f, 0.055f, 0.045f, 0.92f);

    private static readonly Color SectionFill = new(1f, 0.9f, 0.72f, 0.07f);

    private static readonly Color ShadowColor = new(0f, 0f, 0f, 0.75f);

    private static readonly string[] Tiers = [CraftingCatalog.ChaosTier, CraftingCatalog.EpicChaosTier];

    private CraftingPanelContext? _context;

    private Control _canvas = null!;
    private Control _content = null!;
    private Control _top = null!;
    private Control? _modal;

    /// <summary>
    /// 当前菜单页：五类之一，取 <c>fusion.json</c> 的菜单 id。五类的先后与内存文本池里那五条
    /// 菜单文案一致（药水合成、宝石强化、宝石孔生成、混沌合成、传说装备，见 SO_REVERSE §17）。
    /// </summary>
    private string _page = FusionCatalog.ChaosMenu;

    private string _tab = CraftingCatalog.ChaosTier;

    /// <summary>
    /// 左栏当前是哪一副面孔。三套控件叠在同一块区域、靠显隐切换（依据：反汇编读出的控件树，
    /// 见 SO_REVERSE §17.11）：先看五类菜单，选一类看这一类的配方，
    /// 选中一条才看加工区。
    /// </summary>
    private LeftView _view = LeftView.Menu;

    private string? _recipe;

    private int _batch = 1;

    private enum LeftView
    {
        Menu,
        Recipes,
        Detail,
    }

    private string? _target;
    private InventoryViewKind _filter = InventoryViewKind.All;
    private int _offset;

    private string? _message;

    private CraftingQuote? _confirmation;

    private FusionQuote? _fusionConfirmation;

    private bool _committing;

    private bool IsChaosPage => _page == FusionCatalog.ChaosMenu;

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

    private bool NeedsTargetOf(CraftingPanelContext context) =>
        IsChaosPage || RecipeOf(context) is { NeedsTarget: true };

    private int BatchTimes(CraftingPanelContext context) =>
        RecipeOf(context) is { Product: not null } ? Math.Max(1, _batch) : 1;

    private int MaxBatchOf(CraftingPanelContext context) =>
        RecipeOf(context) is { Product: not null } recipe && context.Fusion is { } bench
            ? bench.MaxBatch(recipe.Id)
            : 1;

    private sealed class DropTarget
    {
        public Control Node = null!;
        public string? EntryId;
        public InventoryViewKind? View;
        public int? Cell;
        public bool Craft;
    }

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
        DesignStage.Center(_canvas);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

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

    public bool ModalOpen =>
        _message is not null || _confirmation is not null || _fusionConfirmation is not null;

    public void Open(CraftingPanelContext context)
    {
        _context = context;
        _page = FusionCatalog.PotionMenu;
        _tab = CraftingCatalog.ChaosTier;
        _recipe = null;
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

    /// <summary>关闭键：有提示／确认框就先收它，否则关掉整页（Esc 走同一条次序）。</summary>
    public void Escape()
    {
        if (ModalOpen)
        {
            Cancel();
            return;
        }

        Close();
    }

    public void Choose(string tab)
    {
        _page = tab;
        _target = null;
        _recipe = null;
        _batch = 1;
        _tab = IsChaosPage ? CraftingCatalog.ChaosTier : tab;

        if (_context?.Fusion is { } bench && !IsChaosPage && bench.Recipes(tab) is { Count: 1 } single)
            _recipe = single[0].Id;

        _view = NeedsRecipeList() ? LeftView.Recipes : LeftView.Detail;

        Cancel();
    }

    private bool NeedsRecipeList()
    {
        if (IsChaosPage) return Tiers.Count(tier => _context?.Crafting.Catalog.Operations.ContainsKey(tier) == true) > 1;
        return _context?.Fusion is { } bench && bench.Recipes(_tab).Count > 1;
    }

    public void OpenMenu()
    {
        if (ModalOpen || _committing) return;
        _view = LeftView.Menu;
        Render();
    }

    public void PickTier(string tier)
    {
        if (ModalOpen || _committing) return;
        _tab = tier;
        _view = LeftView.Detail;
        _target = null;
        Render();
    }

    public void Pick(string recipeId)
    {
        if (ModalOpen || _committing) return;
        _recipe = recipeId;
        _batch = 1;
        _view = LeftView.Detail;
        Render();
    }

    public void SetBatch(int times)
    {
        if (ModalOpen || _committing || _context is not { } context) return;
        if (RecipeOf(context) is not { Product: not null }) return;
        _batch = Math.Clamp(times, 1, MaxBatchOf(context));
        Render();
    }

    /// <summary>
    /// 现在能当目标的道具（背包里的顺序）。目标格两侧那两枚三角就在这份名单里循环：
    /// 三角本身只做序号 ±1 回绕，真正的「能不能用」仍由 <see cref="TargetProblemOf"/> 判，
    /// 这里先筛掉不能用的，免得转过一圈全是提示。
    /// </summary>
    private List<string> TargetCandidates(CraftingPanelContext context) =>
        context.Bag.Entries
            .Where(entry => TargetProblemOf(context, entry.Id) is null)
            .Select(entry => entry.Id)
            .ToList();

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

    public void Begin()
    {
        if (_context is not { } context) return;
        if (ModalOpen || _committing) return;

        if (IsChaosPage)
        {
            if (_view != LeftView.Detail)
            {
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

        if (committed)
        {
            _batch = Math.Clamp(_batch, 1, Math.Max(1, MaxBatchOf(context)));
            context.Changed?.Invoke();
        }

        Render();
    }

    public void Cancel()
    {
        _message = null;
        _confirmation = null;
        _fusionConfirmation = null;
        Render();
    }

    public bool SelectById(string id)
    {
        if (_context?.Bag.Get(id) is null) return false;
        Select(id);
        return _target == id;
    }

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

    public bool DebugQuote()
    {
        if (_context is not { } context) return false;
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

        if (_target is not null && context.Bag.Entries.All(entry => entry.Id != _target))
            _target = null;

        DrawFrames(context);
        DrawHeader(context);
        if (_view == LeftView.Menu) DrawMenuList(context);
        else DrawLeftColumn(context);
        DrawBag(context);

        if (ModalOpen) DrawMessage(context);
    }

    private static Label Shadowed(Label label)
    {
        label.AddThemeColorOverride("font_shadow_color", ShadowColor);
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        return label;
    }

    /// <summary>
    /// 圆角暖色底板：四角用界面现成的 15×15 圆角件压成指定颜色，五条边与中心用纯色块补齐。
    /// 图框只画外圈 24 像素、内部是透的，先铺一层深色底板，文字才不会被世界画面吃掉。
    /// </summary>
    private void Backdrop(CraftingPanelContext context, float x, float y, float width, float height,
        Color color)
    {
        const float edge = 15f;
        var tint = new Color(color.R / (111f / 255f), color.G / (111f / 255f), color.B / (111f / 255f),
            color.A);

        void Corner(string key, float cx, float cy)
        {
            if (PanelGfx.Image(context.Texture, context.Asset(key), cx, cy, edge, edge, _content) is { } corner)
                corner.Modulate = tint;
        }

        Corner("round-nw", x, y);
        Corner("round-ne", x + width - edge, y);
        Corner("round-sw", x, y + height - edge);
        Corner("round-se", x + width - edge, y + height - edge);

        foreach (var (left, top, bandWidth, bandHeight) in new (float, float, float, float)[]
                 {
                     (x + edge, y, width - edge * 2f, edge),
                     (x + edge, y + height - edge, width - edge * 2f, edge),
                     (x, y + edge, edge, height - edge * 2f),
                     (x + width - edge, y + edge, edge, height - edge * 2f),
                     (x + edge, y + edge, width - edge * 2f, height - edge * 2f),
                 })
            PanelGfx.Fill(left, top, bandWidth, bandHeight, color, _content);
    }

    private void DrawFrames(CraftingPanelContext context)
    {
        var left = CraftingLayouts.LeftFrame;
        var bag = CraftingLayouts.BagFrame;
        Backdrop(context, left.X, left.Y, left.Width, left.Height, PanelFill);
        Backdrop(context, bag.X, bag.Y, bag.Width, bag.Height, BagPanelFill);
        PanelGfx.Border(context.Texture, context.Asset, left.X, left.Y, left.Width, left.Height, _content);
        PanelGfx.Border(context.Texture, context.Asset, bag.X, bag.Y, bag.Width, bag.Height, _content);
    }

    private void DrawHeader(CraftingPanelContext context)
    {
        var tiers = CraftingLayouts.Tiers;
        PanelGfx.TextPlate(context.Texture, context.Asset, tiers.Name.X - 190f, tiers.Name.Y - 17f, 380f,
            _top);
        Shadowed(PanelGfx.CenteredAt(context.ActorName, tiers.Name.X, tiers.Name.Y, 360f,
            tiers.NameSize, Gold, _top));
    }

    private void DrawMenuList(CraftingPanelContext context)
    {
        var menus = CraftingLayouts.Menus;
        var area = menus.Area;
        var tabs = Tabs(context);
        var stride = menus.RowHeight + menus.RowGap;
        var left = Math.Max(0f, (area.Width - menus.RowWidth) / 2f);
        var centerX = area.X + area.Width / 2f;

        // 标题下面压一条细金线，中间嵌一枚小菱形，把标题和菜单收成一组。
        Shadowed(PanelGfx.CenteredAt("选择合成菜单", centerX, 25f, 320f, 20,
            new Color(AreaColor.R, AreaColor.G, AreaColor.B, 0.86f), _content));
        var rule = new Color(0.95f, 0.82f, 0.58f, 0.24f);
        PanelGfx.Fill(centerX - 122f, 45f, 112f, 1f, rule, _content);
        PanelGfx.Fill(centerX + 10f, 45f, 112f, 1f, rule, _content);
        Diamond(_content, centerX, 45.5f, 6f, new Color(0.97f, 0.82f, 0.54f, 0.72f));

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

        var blockHeight = Math.Max(1, tabs.Count) * stride;
        var topOffset = Math.Max(0f, (area.Height - blockHeight) / 2f);
        var list = new Control
        {
            CustomMinimumSize = new Vector2(area.Width, area.Height),
            Size = new Vector2(area.Width, area.Height),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        for (var index = 0; index < tabs.Count; index += 1)
        {
            var (key, label) = tabs[index];
            var top = topOffset + index * stride;
            var selected = _page == key;
            var button = PanelGfx.Hit(left, top, menus.RowWidth, menus.RowHeight, () => Choose(key), list);
            var (ready, total) = MenuProgress(context, key);
            DrawMenuCard(context, button, menus.RowWidth, menus.RowHeight, label, selected,
                MenuIconPath(context, key), ready, total, menus.TextSize);
        }
    }

    /// <summary>这一行菜单现在有几条能直接做：材料够，需要目标的还得背包里有合适的装备。</summary>
    private static (int Ready, int Total) MenuProgress(CraftingPanelContext context, string key)
    {
        if (context.Fusion is { } bench)
        {
            if (key == FusionCatalog.ChaosMenu)
            {
                var tiers = Tiers
                    .Where(tier => context.Crafting.Catalog.Operations.ContainsKey(tier))
                    .ToArray();
                return (tiers.Count(tier => ChaosTierReady(context, tier)), tiers.Length);
            }

            var recipes = bench.Recipes(key);
            return (recipes.Count(recipe => FusionRecipeReady(context, recipe)), recipes.Count);
        }

        if (context.Crafting.Catalog.Operations.ContainsKey(key))
            return (ChaosTierReady(context, key) ? 1 : 0, 1);

        return (0, 0);
    }

    private static bool FusionRecipeReady(CraftingPanelContext context, FusionRecipe recipe)
    {
        if (!recipe.Materials.All(material => context.Bag.Count(material.Item) >= material.Quantity))
            return false;
        if (!recipe.NeedsTarget) return true;
        if (context.Fusion is not { } bench) return false;
        return context.Bag.Entries.Any(entry =>
            bench.TargetProblem(recipe, entry.Id) is null && Affords(context, entry.ItemId, recipe.CostPerLevel));
    }

    private static bool ChaosTierReady(CraftingPanelContext context, string tier)
    {
        if (!context.Crafting.Catalog.Operations.TryGetValue(tier, out var operation)) return false;
        if (!operation.Materials.All(material => context.Bag.Count(material.Item) >= material.Quantity))
            return false;
        return context.Bag.Entries.Any(entry =>
            context.Crafting.TargetProblem(tier, entry.Id) is null &&
            Affords(context, entry.ItemId, operation.CostPerLevel));
    }

    /// <summary>改造一件装备要按它的等级收手工费，和确认时的算法一致；金币不够就不算「可做」。</summary>
    private static bool Affords(CraftingPanelContext context, string itemId, int costPerLevel) =>
        context.Session.Money >= context.Items.Get(itemId).Level * costPerLevel;

    /// <summary>菜单行的代表图标：有产物用第一条配方的产物，改造类用配方最后一种材料。</summary>
    private static string? MenuIconPath(CraftingPanelContext context, string key)
    {
        string? material = null;

        if (context.Fusion is { } bench)
        {
            if (bench.Recipes(key).FirstOrDefault() is { } recipe)
            {
                if (recipe.Product is { } product)
                    return context.Items.Items.GetValueOrDefault(product)?.Icon;
                material = recipe.Materials.LastOrDefault()?.Item;
            }
        }

        if (material is null && context.Crafting.Catalog.Operations.TryGetValue(key, out var operation))
            material = operation.Materials.LastOrDefault()?.Item;

        return material is null ? null : context.Items.Items.GetValueOrDefault(material)?.Icon;
    }

    /// <summary>
    /// 一张分类卡片：深色圆角底、淡金细边；左边徽章托着类别图标，中间左对齐名称，
    /// 右边写「可做 x / y」和一枚小箭头。选中项更暖、更亮，左边多一条金条；悬停只轻提一层。
    /// </summary>
    private void DrawMenuCard(CraftingPanelContext context, Control row, float width, float height,
        string label, bool selected, string? iconPath, int ready, int total, int textSize)
    {
        const float inset = 3f;
        const float iconBox = 46f;
        const float iconArt = 36f;
        var cardWidth = width - inset * 2f;
        var cardHeight = height - inset * 2f;

        var card = new Panel
        {
            Name = "Card",
            Position = new Vector2(inset, inset),
            Size = new Vector2(cardWidth, cardHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        card.AddThemeStyleboxOverride("panel", MenuCardStyle(selected, hovered: false));
        row.AddChild(card);

        Panel? hover = null;
        if (!selected)
        {
            hover = new Panel
            {
                Name = "CardHover",
                Position = new Vector2(inset, inset),
                Size = new Vector2(cardWidth, cardHeight),
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            hover.AddThemeStyleboxOverride("panel", MenuCardStyle(false, hovered: true));
            row.AddChild(hover);
        }

        if (selected)
            PanelGfx.Fill(inset + 8f, inset + 11f, 3f, cardHeight - 22f,
                new Color(0.97f, 0.82f, 0.54f, 0.95f), row);

        var iconX = inset + 14f;
        var iconY = inset + (cardHeight - iconBox) / 2f;
        var medallion = new Panel
        {
            Name = "IconPlate",
            Position = new Vector2(iconX, iconY),
            Size = new Vector2(iconBox, iconBox),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        medallion.AddThemeStyleboxOverride("panel", MenuIconStyle(selected));
        row.AddChild(medallion);

        if (iconPath is not null)
        {
            var art = PanelGfx.Image(context.Texture, iconPath, iconX + (iconBox - iconArt) / 2f,
                iconY + (iconBox - iconArt) / 2f, iconArt, iconArt, row);
            if (art is not null && !selected) art.Modulate = new Color(1f, 1f, 1f, 0.88f);
        }
        else
        {
            Diamond(row, iconX + iconBox / 2f, iconY + iconBox / 2f, 10f,
                selected ? new Color(0.97f, 0.82f, 0.54f, 0.85f) : new Color(0.91f, 0.83f, 0.66f, 0.5f));
        }

        var textX = iconX + iconBox + 14f;
        var textColor = selected ? Gold : new Color(AreaColor.R, AreaColor.G, AreaColor.B, 0.92f);
        var text = PanelGfx.Text(label, textX, (height - textSize - 8f) / 2f, textSize, textColor, row);
        text.Size = new Vector2(width - 190f - textX, textSize + 8f);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.ClipText = true;
        Shadowed(text);

        var progressText = total > 0 ? $"可做 {ready} / {total}" : "—";
        var progressColor = selected
            ? new Color(0.97f, 0.85f, 0.62f, 0.92f)
            : ready > 0 ? new Color(0.92f, 0.83f, 0.65f, 0.72f) : new Color(0.86f, 0.78f, 0.62f, 0.40f);
        var progress = PanelGfx.Text(progressText, width - 45f - 110f, (height - 20f) / 2f, 14,
            progressColor, row);
        progress.Size = new Vector2(110f, 20f);
        progress.HorizontalAlignment = HorizontalAlignment.Right;
        progress.VerticalAlignment = VerticalAlignment.Center;
        Shadowed(progress);

        Chevron(row, width - 26f, height / 2f,
            selected ? new Color(0.97f, 0.82f, 0.54f, 0.9f) : new Color(0.91f, 0.83f, 0.66f, 0.32f));

        if (hover is not null)
        {
            var idleText = textColor;
            var idleProgress = progressColor;
            var hotText = new Color(0.98f, 0.92f, 0.79f, 1f);
            var hotProgress = new Color(0.96f, 0.88f, 0.72f, 0.9f);
            row.MouseEntered += () =>
            {
                hover.Visible = true;
                text.AddThemeColorOverride("font_color", hotText);
                progress.AddThemeColorOverride("font_color", hotProgress);
            };
            row.MouseExited += () =>
            {
                hover.Visible = false;
                text.AddThemeColorOverride("font_color", idleText);
                progress.AddThemeColorOverride("font_color", idleProgress);
            };
        }
    }

    private static StyleBoxFlat MenuCardStyle(bool selected, bool hovered, int radius = 14)
    {
        var style = new StyleBoxFlat
        {
            BgColor = selected
                ? new Color(0.22f, 0.165f, 0.105f, 0.97f)
                : hovered ? new Color(0.155f, 0.122f, 0.09f, 0.96f)
                : new Color(0.105f, 0.085f, 0.066f, 0.94f),
            BorderColor = selected
                ? new Color(0.97f, 0.82f, 0.54f, 0.82f)
                : hovered ? new Color(0.95f, 0.85f, 0.66f, 0.42f)
                : new Color(0.95f, 0.85f, 0.66f, 0.20f),
            AntiAliasing = true,
            ShadowColor = selected
                ? new Color(0.95f, 0.75f, 0.40f, 0.16f)
                : new Color(0f, 0f, 0f, 0.35f),
            ShadowSize = selected ? 5 : 2,
            ShadowOffset = selected ? Vector2.Zero : new Vector2(0f, 1f),
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(radius);
        return style;
    }

    private static StyleBoxFlat MenuIconStyle(bool selected, int radius = 10)
    {
        var style = new StyleBoxFlat
        {
            BgColor = selected ? new Color(0.32f, 0.24f, 0.145f, 1f) : new Color(0.20f, 0.155f, 0.11f, 0.98f),
            BorderColor = selected ? new Color(0.97f, 0.82f, 0.54f, 0.72f) : new Color(0.95f, 0.85f, 0.66f, 0.24f),
            AntiAliasing = true,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(radius);
        return style;
    }

    private static ColorRect Diamond(Control parent, float cx, float cy, float size, Color color)
    {
        var rect = new ColorRect
        {
            Position = new Vector2(cx - size / 2f, cy - size / 2f),
            Size = new Vector2(size, size),
            PivotOffset = new Vector2(size / 2f, size / 2f),
            Rotation = MathF.PI / 4f,
            Color = color,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        parent.AddChild(rect);
        return rect;
    }

    private static void Chevron(Control parent, float cx, float cy, Color color, bool pointsLeft = false)
    {
        const float width = 2f;
        const float height = 10f;

        void Stroke(float offsetY, float angle)
        {
            var bar = new ColorRect
            {
                Position = new Vector2(cx - width / 2f, cy + offsetY - height / 2f),
                Size = new Vector2(width, height),
                PivotOffset = new Vector2(width / 2f, height / 2f),
                Rotation = angle,
                Color = color,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            parent.AddChild(bar);
        }

        // 朝右时上下两笔在右侧合拢；朝左把角度镜像，合拢点换到左侧。
        var lean = pointsLeft ? 1f : -1f;
        Stroke(-3f, lean * MathF.PI / 4f);
        Stroke(3f, -lean * MathF.PI / 4f);
    }

    private List<(string Key, string Label)> Tabs(CraftingPanelContext context)
    {
        var tabs = new List<(string Key, string Label)>();

        if (context.Fusion is { } bench)
        {
            foreach (var menu in bench.Catalog.Menus)
            {
                if (menu.Id != FusionCatalog.LegendaryMenu && bench.Recipes(menu.Id).Count == 0) continue;
                tabs.Add((menu.Id, menu.Name));
            }

            return tabs;
        }

        foreach (var tier in Tiers)
            if (context.Crafting.Catalog.Operations.TryGetValue(tier, out var operation))
                tabs.Add((tier, operation.Name));

        return tabs;
    }

    private void DrawLeftColumn(CraftingPanelContext context)
    {
        DrawBackButton();

        var frame = CraftingLayouts.LeftFrame;
        var page = PageLabel(context);
        if (page.Length > 0)
            Shadowed(PanelGfx.CenteredAt(page, frame.X + frame.Width / 2f, 24f, 300f, 20,
                AreaColor, _content));

        if (_view == LeftView.Recipes)
        {
            if (IsChaosPage) DrawChaosTierList(context);
            else DrawRecipeList(context);
            return;
        }

        DrawDetail(context);
    }

    private string PageLabel(CraftingPanelContext context)
    {
        foreach (var (key, label) in Tabs(context))
            if (key == _page) return label;
        return string.Empty;
    }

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

        // 原料区与上面的目标区分成两块浅底板；「所需材料」压在最上面，和材料格只留一点缝。
        Backdrop(context, 24f, 206f, 434f, 148f, SectionFill);
        Shadowed(PanelGfx.Text("所需材料", CraftingLayouts.Materials.X, 208f, 14,
            new Color(Gold.R, Gold.G, Gold.B, 0.82f), _content));

        // 材料格上的「已有／需要」按批量放大：做 3 次就要 9 片叶子，玩家看到的必须是 9。
        DrawMaterials(context, materials, times);

        var bag = context.Bag;
        var entry = _target is null ? null : bag.Get(_target);
        var perLevel = IsChaosPage ? operation?.CostPerLevel ?? 0 : recipe?.CostPerLevel ?? 0;
        var cost = entry is null ? 0 : context.Items.Get(entry.ItemId).Level * perLevel;
        if (cost > 0) DrawCost(context, cost);

        // 批量那一行只给固定产出类：改造类（宝石孔）一次只能改一件装备。
        // 材料组现在到 302 为止、花费行从 306 起；批量行 318 与花费行仍然同带，
        // 而固定产出类的 costPerLevel 目前全是 0（合成免费），所以不会真的撞上；
        // 日后要收费就把花费挪到材料组右侧再打开批量。
        if (recipe is { Product: not null } && cost <= 0) DrawBatchRow(context, times);

        DrawCraftButton(context);
    }

    private void DrawBatchRow(CraftingPanelContext context, int times)
    {
        var layout = CraftingLayouts.Batch;
        var max = MaxBatchOf(context);

        // 整行先铺一条深色圆角底带，三个控件看起来是一组的；两端按钮仍用菜单行那枚胶囊。
        Backdrop(context, layout.X, layout.Y, layout.Width, layout.Height, new Color(0f, 0f, 0f, 0.28f));

        static void SmallButton(CraftingPanelContext context, float x, float y, float width,
            float height, string glyph, Color color, Action action, Control parent)
        {
            var hit = PanelGfx.Hit(x, y, width, height, action, parent);
            PanelGfx.Patch(context.Texture, CraftingMenuRow.Image, width, height, hit, 10f);
            Shadowed(PanelGfx.CenteredAt(glyph, width / 2f, height / 2f, width - 6f, 24, color, hit));
        }

        SmallButton(context, layout.X, layout.Y, layout.Step, layout.Height, "−",
            times > 1 ? Gold : Muted, () => SetBatch(times - 1), _content);
        SmallButton(context, layout.X + layout.Width - layout.Step, layout.Y, layout.Step,
            layout.Height, "＋", times < max ? Gold : Muted, () => SetBatch(times + 1), _content);

        var middle = PanelGfx.Hit(layout.X + layout.Step, layout.Y,
            layout.Width - layout.Step * 2f, layout.Height, () => SetBatch(max), _content);
        middle.TooltipText = $"材料够做 {max} 次（点这里直接跳到上限）";
        Shadowed(PanelGfx.CenteredAt($"批量 ×{times}", (layout.Width - layout.Step * 2f) / 2f,
            layout.Height / 2f, layout.Width - layout.Step * 2f - 8f, layout.TextSize,
            times > 1 ? Gold : AreaColor, middle));
    }

    private void DrawChaosTierList(CraftingPanelContext context)
    {
        var layout = CraftingLayouts.Recipes;
        var area = layout.Area;

        var tiers = Tiers
            .Where(tier => context.Crafting.Catalog.Operations.ContainsKey(tier))
            .Select(tier => (Key: tier, context.Crafting.Catalog.Operations[tier]))
            .ToArray();

        // 条数少时在列表区里竖向居中，和菜单列表一样不贴着顶边。
        var blockHeight = tiers.Length * layout.RowHeight;
        var topOffset = Math.Max(0f, (area.Height - blockHeight) / 2f);
        var listHeight = Math.Max(area.Height, blockHeight);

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
            CustomMinimumSize = new Vector2(area.Width, listHeight),
            Size = new Vector2(area.Width, listHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        for (var index = 0; index < tiers.Length; index += 1)
        {
            var (tier, operation) = tiers[index];
            var y = topOffset + index * layout.RowHeight;
            // 两档的材料末尾都是混沌鳞片，取第一种材料当图标才分得清是哪一档。
            var iconItem = operation.Materials.FirstOrDefault()?.Item;
            DrawListRow(context, list, y, area.Width, layout.RowHeight, layout.TextSize, operation.Name,
                iconItem is null ? null : context.Items.Items.GetValueOrDefault(iconItem)?.Icon,
                ChaosTierReady(context, tier), _tab == tier, () => PickTier(tier));
        }
    }

    /// <summary>
    /// 左栏右上角的返回键：和分类卡片同一套圆角深底、淡金细边，左侧一枚小徽章托着左向箭头，
    /// 右侧写「返回」。悬停整块提亮，按下换成选中态并让内容下沉 1 像素，不铺通用按钮皮。
    /// </summary>
    private void DrawBackButton()
    {
        var frame = CraftingLayouts.LeftFrame;
        const float width = 100f, height = 36f, y = 6f, rightInset = 20f, inset = 2f;
        var button = PanelGfx.Hit(frame.X + frame.Width - rightInset - width, y, width, height,
            OpenMenu, _content);

        var card = new Panel
        {
            Name = "Card",
            Position = new Vector2(inset, inset),
            Size = new Vector2(width - inset * 2f, height - inset * 2f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(card);

        var group = new Control
        {
            Name = "Content",
            Size = new Vector2(width, height),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(group);

        const float plateSize = 24f;
        const float gap = 6f;
        const float textWidth = 36f;
        var plateX = (width - (plateSize + gap + textWidth)) / 2f;
        var plateY = (height - plateSize) / 2f;

        var plate = new Panel
        {
            Name = "IconPlate",
            Position = new Vector2(plateX, plateY),
            Size = new Vector2(plateSize, plateSize),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        group.AddChild(plate);

        var arrow = new Control
        {
            Name = "Arrow",
            Position = new Vector2(plateX, plateY),
            Size = new Vector2(plateSize, plateSize),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        group.AddChild(arrow);
        Chevron(arrow, plateSize / 2f, plateSize / 2f, White, pointsLeft: true);

        var idleText = new Color(AreaColor.R, AreaColor.G, AreaColor.B, 0.92f);
        var idleArrow = new Color(0.95f, 0.85f, 0.66f, 0.68f);
        var hotText = new Color(0.98f, 0.92f, 0.79f, 1f);
        var hotArrow = new Color(0.97f, 0.82f, 0.54f, 0.95f);

        var text = PanelGfx.Text("返回", plateX + plateSize + gap, (height - 24f) / 2f, 18,
            idleText, group);
        text.Size = new Vector2(textWidth, 24f);
        text.VerticalAlignment = VerticalAlignment.Center;
        Shadowed(text);

        var idleCard = MenuCardStyle(selected: false, hovered: false, radius: 11);
        var hoverCard = MenuCardStyle(selected: false, hovered: true, radius: 11);
        var pressCard = MenuCardStyle(selected: true, hovered: false, radius: 11);
        var idlePlate = MenuIconStyle(selected: false, radius: 8);
        var hotPlate = MenuIconStyle(selected: true, radius: 8);

        var inside = false;

        void Show(bool hovered, bool pressed)
        {
            card.AddThemeStyleboxOverride("panel", pressed ? pressCard : hovered ? hoverCard : idleCard);
            plate.AddThemeStyleboxOverride("panel", hovered || pressed ? hotPlate : idlePlate);
            arrow.Modulate = pressed ? Gold : hovered ? hotArrow : idleArrow;
            text.AddThemeColorOverride("font_color", pressed ? Gold : hovered ? hotText : idleText);
            group.Position = pressed ? new Vector2(0f, 1f) : Vector2.Zero;
        }

        Show(hovered: false, pressed: false);
        button.MouseEntered += () =>
        {
            inside = true;
            Show(hovered: true, pressed: false);
        };
        button.MouseExited += () =>
        {
            inside = false;
            Show(hovered: false, pressed: false);
        };
        button.ButtonDown += () => Show(hovered: inside, pressed: true);
        button.ButtonUp += () => Show(hovered: inside, pressed: false);
        button.TooltipText = "回到合成菜单";
    }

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

        Backdrop(context, 24f, 48f, 434f, 154f, SectionFill);
        Shadowed(PanelGfx.Text(product is not null ? "合成产物" : "合成目标", 40f, 56f, 14,
            new Color(Gold.R, Gold.G, Gold.B, 0.82f), _content));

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

        if (product is not null)
        {
            PanelGfx.Image(context.Texture, product.Icon, 5f, 5f, 64f, 64f, slot);

            if (times > 1)
                Shadowed(PanelGfx.Text($"×{times}", target.Slot.Width - 30f, target.Slot.Height - 24f,
                    16, Gold, slot));

            Shadowed(PanelGfx.Centered(product.Name, target.Name.X - target.TextWidth / 2f,
                target.Name.Y, target.TextWidth, target.NameSize, Gold, _content));
            return;
        }

        if (item is not null)
        {
            PanelGfx.Image(context.Texture, item.Icon, 5f, 5f, 64f, 64f, slot);
            PanelGfx.Image(context.Texture, context.Asset("inventory-selected"), target.Slot.X - 5f,
                target.Slot.Y - 5f, 84f, 84f, _content);
        }

        if (item is null || entry is null)
        {
            if (!needsTarget) return;

            var hint = Shadowed(PanelGfx.Centered(context.Message(CraftingCatalog.Notice.Target).Trim(),
                target.Name.X - target.TextWidth / 2f, target.Name.Y - 4f, target.TextWidth, 18,
                new Color(AreaColor.R, AreaColor.G, AreaColor.B, 0.72f), _content));
            hint.Size = new Vector2(target.TextWidth, 56f);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return;
        }

        var numbers = context.Stats.Equipment.GetValueOrDefault(entry.ItemId);
        var body = ItemDetailLines.Build(item, entry, numbers, context.Stats, context.Shops.Grades,
            new DescriptionMember(context.ClassId, context.Level), context.ClassNames);
        Shadowed(PanelGfx.Centered(body.Title, target.Name.X - target.TextWidth / 2f, target.Name.Y,
            target.TextWidth, target.NameSize,
            body.Color is null ? White : new Color(body.Color), _content));

        if (numbers is null) return;

        var power = EquipmentPowerCalculator.Power(numbers, entry);
        var text = item.PriceKind == "weapon"
            ? $"等级 {ChaosEquipment.EquipmentLevel(item.Level, entry)}　" +
              $"物理攻击 {power.Attack}　魔法攻击 {power.MagicAttack}"
            : $"等级 {ChaosEquipment.EquipmentLevel(item.Level, entry)}　防御力 {power.Defense}";
        Shadowed(PanelGfx.Centered(text, target.Power.X - target.TextWidth / 2f, target.Power.Y,
            target.TextWidth, target.PowerSize, AreaColor, _content));
    }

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

    private void DrawRecipeList(CraftingPanelContext context)
    {
        var layout = CraftingLayouts.Recipes;
        var recipes = _context?.Fusion is { } bench ? bench.Recipes(_tab) : [];
        var area = layout.Area;

        if (recipes.Count == 0)
        {
            var hint = Shadowed(PanelGfx.Centered(context.Message(CraftingCatalog.Notice.NoRecipe).Trim(),
                area.X, area.Y + area.Height / 2f - 36f, area.Width, layout.TextSize, AreaColor, _content));
            hint.Size = new Vector2(area.Width, layout.RowHeight * 3f);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return;
        }

        // 条数少时在列表区里竖向居中，和菜单列表一样不贴着顶边。
        var blockHeight = recipes.Count * layout.RowHeight;
        var topOffset = Math.Max(0f, (area.Height - blockHeight) / 2f);
        var listHeight = Math.Max(area.Height, blockHeight);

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
            CustomMinimumSize = new Vector2(area.Width, listHeight),
            Size = new Vector2(area.Width, listHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        for (var index = 0; index < recipes.Count; index += 1)
        {
            var recipe = recipes[index];
            var y = topOffset + index * layout.RowHeight;
            // 有产物用产物图标；宝石孔这类没有产物的配方取最后一种材料。
            var iconItem = recipe.Product ?? recipe.Materials.LastOrDefault()?.Item;
            DrawListRow(context, list, y, area.Width, layout.RowHeight, layout.TextSize, recipe.Name,
                iconItem is null ? null : context.Items.Items.GetValueOrDefault(iconItem)?.Icon,
                FusionRecipeReady(context, recipe), recipe.Id == _recipe, () => Pick(recipe.Id));
        }
    }

    /// <summary>
    /// 配方／档位列表的一行：和菜单卡片同一套样子——圆角深色底、淡金细边；左边徽章托着产物
    /// （没有产物的配方和混沌档位取材料）图标，中间左对齐名称，右边用「可合成／缺材料」把状态
    /// 写出来，不靠红绿颜色单独区分。选中项更暖、更亮，左边多一条金条；悬停只轻提一层。
    /// </summary>
    private void DrawListRow(CraftingPanelContext context, Control list, float y, float width,
        float height, int textSize, string name, string? iconPath, bool ready, bool selected, Action action)
    {
        const float inset = 3f;
        const float iconBox = 40f;
        const float iconArt = 30f;
        var cardWidth = width - inset * 2f;
        var cardHeight = height - inset * 2f;
        var row = PanelGfx.Hit(0f, y, width, height, action, list);

        var card = new Panel
        {
            Name = "Card",
            Position = new Vector2(inset, inset),
            Size = new Vector2(cardWidth, cardHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        card.AddThemeStyleboxOverride("panel", MenuCardStyle(selected, hovered: false, radius: 12));
        row.AddChild(card);

        Panel? hover = null;
        if (!selected)
        {
            hover = new Panel
            {
                Name = "CardHover",
                Position = new Vector2(inset, inset),
                Size = new Vector2(cardWidth, cardHeight),
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            hover.AddThemeStyleboxOverride("panel", MenuCardStyle(false, hovered: true, radius: 12));
            row.AddChild(hover);
        }

        if (selected)
            PanelGfx.Fill(inset + 7f, inset + 10f, 3f, cardHeight - 20f,
                new Color(0.97f, 0.82f, 0.54f, 0.95f), row);

        var iconX = inset + 11f;
        var iconY = inset + (cardHeight - iconBox) / 2f;
        var medallion = new Panel
        {
            Name = "IconPlate",
            Position = new Vector2(iconX, iconY),
            Size = new Vector2(iconBox, iconBox),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        medallion.AddThemeStyleboxOverride("panel", MenuIconStyle(selected, radius: 9));
        row.AddChild(medallion);

        if (iconPath is not null)
        {
            var art = PanelGfx.Image(context.Texture, iconPath, iconX + (iconBox - iconArt) / 2f,
                iconY + (iconBox - iconArt) / 2f, iconArt, iconArt, row);
            if (art is not null && !selected) art.Modulate = new Color(1f, 1f, 1f, 0.88f);
        }
        else
        {
            Diamond(row, iconX + iconBox / 2f, iconY + iconBox / 2f, 9f,
                selected ? new Color(0.97f, 0.82f, 0.54f, 0.85f) : new Color(0.91f, 0.83f, 0.66f, 0.5f));
        }

        var textX = iconX + iconBox + 12f;
        var textColor = selected
            ? Gold
            : ready ? new Color(AreaColor.R, AreaColor.G, AreaColor.B, 0.92f)
            : new Color(AreaColor.R, AreaColor.G, AreaColor.B, 0.62f);
        var text = PanelGfx.Text(name, textX, (height - textSize - 8f) / 2f, textSize, textColor, row);
        text.Size = new Vector2(width - 82f - textX, textSize + 8f);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.ClipText = true;
        Shadowed(text);

        var statusColor = selected
            ? new Color(0.97f, 0.85f, 0.62f, 0.92f)
            : ready ? new Color(0.92f, 0.83f, 0.65f, 0.82f) : new Color(0.86f, 0.78f, 0.62f, 0.52f);
        var status = PanelGfx.Text(ready ? "可合成" : "缺材料", width - 12f - 60f, (height - 20f) / 2f, 14,
            statusColor, row);
        status.Size = new Vector2(60f, 20f);
        status.HorizontalAlignment = HorizontalAlignment.Right;
        status.VerticalAlignment = VerticalAlignment.Center;
        Shadowed(status);

        if (hover is not null)
        {
            var idleText = textColor;
            var idleStatus = statusColor;
            var hotText = new Color(0.98f, 0.92f, 0.79f, 1f);
            var hotStatus = new Color(0.96f, 0.88f, 0.72f, 0.9f);
            row.MouseEntered += () =>
            {
                hover.Visible = true;
                text.AddThemeColorOverride("font_color", hotText);
                status.AddThemeColorOverride("font_color", hotStatus);
            };
            row.MouseExited += () =>
            {
                hover.Visible = false;
                text.AddThemeColorOverride("font_color", idleText);
                status.AddThemeColorOverride("font_color", idleStatus);
            };
        }
    }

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

            // 数字压一条深色小底，图标再花也读得清；数量不足时用柔和红而不是刺眼的正红。
            PanelGfx.Fill(x + 3f, layout.Y + layout.Count.Y - 2f, layout.SlotSize - 6f, 22f,
                new Color(0f, 0f, 0f, 0.55f), _content);
            Shadowed(PanelGfx.Centered($"{available}/{required}", x, layout.Y + layout.Count.Y,
                layout.SlotSize, layout.TextSize, available < required ? Short : AreaColor, _content));
        }
    }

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
            Shadowed(PanelGfx.Text(units[index].Amount.ToString(), x + layout.Digit.X,
                layout.Y + layout.Digit.Y, layout.TextSize, White, _content));
        }
    }

    private void DrawCraftButton(CraftingPanelContext context)
    {
        var box = CraftingLayouts.CraftButton;
        PanelGfx.NativeImageButton(context.Texture, context.Asset, "craft-button", box.X, box.Y, box.Width,
            box.Height, Begin, _content);
    }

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
                Shadowed(badge);
                button.AddChild(badge);
            }

            if (entry.Enhancement != 0)
                Shadowed(PanelGfx.Text($"+{entry.Enhancement}", 2f, 2f, 17, Gold, button));

            var entryId = entry.Id;
            button.ButtonDown += () => BeginDrag(entryId);
            _drops.Add(new DropTarget { Node = button, EntryId = entryId, View = cell.View, Cell = cell.Cell });
        }

        scroll.ScrollVertical = _offset;
        scroll.GetVScrollBar().ValueChanged += value => _offset = (int)value;

        DrawSideFilters(context, layout);

        var money = layout.Money;
        Backdrop(context, money.Plate.X - 8f, money.Y - 2f, money.Plate.Width + 16f,
            money.CoinHeight + 4f, new Color(0f, 0f, 0f, 0.35f));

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
            Shadowed(PanelGfx.Text(walletUnits[index].Amount.ToString(), x + money.Digit.X,
                money.Y + money.Digit.Y, 20, White, _content));
        }
    }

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
            Shadowed(PanelGfx.CenteredAt(InventoryViews.LabelOf(filter), side.Width / 2f, side.Height / 2f,
                side.Width - 6f, BagLayouts.SideFilterTextSize, Gold, button));
        }

        if (_filter == filters[0])
            PanelGfx.Image(context.Texture, context.Asset("column-cap-top"), side.X - 19f, side.Y - 12f, 21f,
                34f, _content);
        if (_filter == filters[^1])
            PanelGfx.Image(context.Texture, context.Asset("column-cap-bottom"), side.X - 19f,
                side.Y + side.Offsets[^1] + 38f, 21f, 34f, _content);
    }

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

        // 弹层开着时整页按钮不该还能点（所以底下先铺一层挡板）。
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

    public bool DebugDrag(string entryId)
    {
        if (_context is null) return false;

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

    public List<(string Key, string Label)> DebugTabs() =>
        _context is { } context ? Tabs(context) : [];

    public bool DebugMenuOpen => _view == LeftView.Menu;

    public int DebugRecipeCount(string tab)
    {
        if (_context?.Fusion is not { } bench) return 0;
        if (tab == FusionCatalog.ChaosMenu)
            return Tiers.Count(tier => _context.Crafting.Catalog.Operations.ContainsKey(tier));
        if (tab is CraftingCatalog.ChaosTier or CraftingCatalog.EpicChaosTier) return 1;
        return bench.Recipes(tab).Count;
    }

    public bool DebugChaosList => _view == LeftView.Recipes && IsChaosPage;

    public string? DebugPickFirst(string tab)
    {
        Choose(tab);
        if (_context?.Fusion is not { } bench) return null;
        var first = bench.Recipes(tab).FirstOrDefault();
        if (first is null) return null;
        Pick(first.Id);
        return _recipe;
    }

    public string? DebugMessage => _message;

    public string? DebugTarget => _target;

    public bool DebugCycleTarget(int direction)
    {
        var before = _target;
        CycleTarget(direction);
        return _target is not null && _target != before;
    }

    public int DebugTargetCount()
    {
        if (_context is not { } context) return 0;
        return TargetCandidates(context).Count;
    }
}
