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
    Func<string, FusionMaterialSources> MaterialSources,
    FusionBench? Fusion = null,
    Func<double>? Random = null,
    Action? Changed = null,
    Action<string>? UiSound = null,
    Func<Node2D>? Machine = null)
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

    private static readonly Color White = new("#ffffff");

    private static readonly Color AreaColor = new(ShopLayouts.AreaColor);

    private static readonly Color Short = new("#e07a6a");

    private static readonly Color ActionInk = new("#f5efe3");

    private static readonly Color PanelFill = new(0.075f, 0.06f, 0.048f, 0.9f);

    private static readonly Color BagPanelFill = new(0.068f, 0.055f, 0.045f, 0.92f);

    private static readonly Color ReadyColor = new("#afe8aa");
    private static readonly Color Divider = new("#967546");

    private static readonly Color ShadowColor = new(0f, 0f, 0f, 0.75f);

    private static readonly string[] Tiers = [CraftingCatalog.ChaosTier, CraftingCatalog.EpicChaosTier];

    private CraftingPanelContext? _context;

    private Control _canvas = null!;
    private Control _content = null!;
    private Control _left = null!;
    private Control _top = null!;
    private Control _categories = null!;
    private Control? _modal;
    private Control? _info;

    /// <summary>
    /// 当前菜单页：五类之一，取 <c>fusion.json</c> 的菜单 id。五类的先后与内存文本池里那五条
    /// 菜单文案一致（药水合成、宝石强化、宝石孔生成、混沌合成、传说装备，见 SO_REVERSE §17）。
    /// </summary>
    private string _page = FusionCatalog.ChaosMenu;

    private string _tab = CraftingCatalog.ChaosTier;

    private bool _showRecipes;
    private int _recipeOffset;

    private string? _recipe;

    private int _batch = 1;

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
        RecipeOf(context) is { } recipe && context.Fusion?.CanBatch(recipe) == true ? Math.Max(1, _batch) : 1;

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
        _categories = new Control { Name = "Categories", Size = _top.Size, MouseFilter = MouseFilterEnum.Ignore };
        _canvas.AddChild(_categories);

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
        _info is not null || _message is not null || _confirmation is not null || _fusionConfirmation is not null;

    public void Open(CraftingPanelContext context)
    {
        _context = context;
        _filter = InventoryViewKind.All;
        _offset = 0;
        _message = null;
        _confirmation = null;
        _fusionConfirmation = null;
        _committing = false;
        CancelDrag();
        Visible = true;
        LayoutCanvas();
        PanelGfx.Clear(_top);
        DrawMachine(context);
        Choose(Tabs(context).FirstOrDefault().Key ?? FusionCatalog.PotionMenu);
    }

    public void Close()
    {
        Visible = false;
        CloseInfo();
        PanelGfx.Clear(_top);
        _fusionConfirmation = null;
        _message = null;
        _confirmation = null;
        CancelDrag();
    }

    /// <summary>关闭键：有提示／确认框就先收它，否则关掉整页（Esc 走同一条次序）。</summary>
    public void Escape()
    {
        if (_info is not null)
        {
            CloseInfo();
            return;
        }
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

        _recipeOffset = 0;
        _showRecipes = NeedsRecipeList();
        if (!_showRecipes && _context is { } current && NeedsTargetOf(current)) ResetTargetView();
        PanelGfx.Clear(_categories);
        if (_context is { } context) DrawCategories(context);

        Cancel();
    }

    private bool NeedsRecipeList()
    {
        if (IsChaosPage) return Tiers.Count(tier => _context?.Crafting.Catalog.Operations.ContainsKey(tier) == true) > 1;
        return _context?.Fusion is { } bench && bench.Recipes(_tab).Count != 1;
    }

    private void ShowRecipes()
    {
        _showRecipes = true;
        _target = null;
        Render();
    }

    private void ResetTargetView()
    {
        _filter = InventoryViewKind.All;
        _offset = 0;
    }

    public void PickTier(string tier)
    {
        if (ModalOpen || _committing) return;
        _tab = tier;
        ResetTargetView();
        _showRecipes = false;
        _target = null;
        Render();
    }

    public void Pick(string recipeId)
    {
        if (ModalOpen || _committing) return;
        _recipe = recipeId;
        if (_context is { } current && NeedsTargetOf(current)) ResetTargetView();
        _batch = 1;
        _showRecipes = false;
        Render();
    }

    public void SetBatch(int times)
    {
        if (ModalOpen || _committing || _context is not { } context) return;
        if (RecipeOf(context) is not { } recipe || context.Fusion?.CanBatch(recipe) != true) return;
        _batch = Math.Clamp(times, 1, Math.Max(1, MaxBatchOf(context)));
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
        if (_showRecipes || !NeedsTargetOf(context)) return;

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
        if (_showRecipes) return;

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
            if (_showRecipes)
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
        var product = fusion is null ? null : context.Fusion?.Catalog.Recipe(fusion.RecipeId)?.Product;
        var previousCount = product is null ? 0 : context.Bag.Count(product);
        var equipmentId = quote?.Target ?? fusion?.Target;
        var previousEquipment = equipmentId is null ? null : context.Bag.Get(equipmentId)?.Clone();
        _target = null;

        var committed = false;
        try
        {
            if (quote is not null) context.Crafting.Commit(quote, context.Random ?? Random.Shared.NextDouble);
            else if (fusion is not null && context.Fusion is { } bench) bench.Commit(fusion);
            else throw new FusionError(CraftingCatalog.Notice.Target);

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
        if (committed && product is not null)
            ShowProduct(context, product, previousCount);
        else if (committed && previousEquipment is not null && context.Bag.Get(previousEquipment.Id) is { } current)
            ShowEquipmentResult(context, previousEquipment, current, quote?.Tier);
    }

    private void ShowEquipmentResult(CraftingPanelContext context, ItemInstance before, ItemInstance after, string? tier)
    {
        var item = context.Items.Get(after.ItemId);
        var changes = new List<(string Attribute, int Old, int Current, string Unit)>();
        if (tier is null)
        {
            changes.Add(("宝石孔", before.Numbers?.Sockets ?? 0, after.Numbers?.Sockets ?? 0, ""));
        }
        else
        {
            changes.Add(("装备等级", ChaosEquipment.EquipmentLevel(item.Level, before),
                ChaosEquipment.EquipmentLevel(item.Level, after), ""));
            changes.Add(("属性倍率", before.Numbers?.Chaos?.ValuePercent ?? 100,
                after.Numbers?.Chaos?.ValuePercent ?? 100, "%"));
            if (context.Stats.Equipment.TryGetValue(after.ItemId, out var stats))
            {
                var oldPower = EquipmentPowerCalculator.Power(stats, before);
                var power = EquipmentPowerCalculator.Power(stats, after);
                if (item.PriceKind == "weapon")
                {
                    changes.Add(("物理攻击", oldPower.Attack, power.Attack, ""));
                    changes.Add(("魔法攻击", oldPower.MagicAttack, power.MagicAttack, ""));
                }
                else changes.Add(("防御力", oldPower.Defense, power.Defense, ""));
            }
        }

        var card = InfoCard(context, "EquipmentResult", 184f + 40f * changes.Count);
        RevealIcon(context, card, item.Icon, new Vector2(74, 61));
        var title = tier is null ? "宝石孔生成" : context.Crafting.Catalog.Operations[tier].Name;
        Shadowed(PanelGfx.Text($"{title}完成", 140, 26, 22, GameTheme.PrimaryText, card));
        Shadowed(PanelGfx.Text(item.Name, 140, 62, 19, White, card));
        PanelGfx.Fill(32, 116, 460, 1, Divider, card);
        Shadowed(PanelGfx.CenteredAt("改造前", 200, 141, 100, 17, GameTheme.PrimaryText, card));
        Shadowed(PanelGfx.CenteredAt("改造后", 305, 141, 100, 17, GameTheme.PrimaryText, card));
        Shadowed(PanelGfx.CenteredAt("变化", 428, 141, 124, 17, GameTheme.PrimaryText, card));
        var y = 181f;
        foreach (var (attribute, old, current, unit) in changes)
        {
            var delta = current - old;
            var color = delta == 0 || attribute == "装备等级" ? White : delta > 0 ? ReadyColor : Short;
            var change = delta == 0 ? "—" : delta.ToString("+0;-0") + (unit == "%" ? " 个百分点" : "");
            Shadowed(PanelGfx.CenteredAt(attribute, 86, y, 114, 19, White, card));
            Shadowed(PanelGfx.CenteredAt($"{old}{unit}", 200, y, 100, 19, White, card));
            Shadowed(PanelGfx.CenteredAt($"{current}{unit}", 305, y, 100, 19, color, card));
            Shadowed(PanelGfx.CenteredAt(change, 428, y, 128, unit == "%" ? 16 : 19, color, card))
                .Name = $"Change-{attribute}";
            y += 40f;
        }
    }

    private static void RevealIcon(CraftingPanelContext context, Control parent, string? icon, Vector2 center)
    {
        var reveal = new Control
        {
            Position = center + new Vector2(0, 12), MouseFilter = MouseFilterEnum.Ignore,
            Scale = Vector2.One * .72f,
        };
        parent.AddChild(reveal);
        DrawGlow(reveal, Vector2.Zero, 54, new Color(.8f, .95f, 1f, .58f));
        PanelGfx.Image(context.Texture, icon, -32, -32, 64, 64, reveal);
        var appear = reveal.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        appear.TweenProperty(reveal, "position", center, .28);
        appear.TweenProperty(reveal, "scale", Vector2.One, .24);
    }

    private void ShowProduct(CraftingPanelContext context, string id, int previous)
    {
        var item = context.Items.Get(id);
        var count = context.Bag.Count(id);
        var result = new Panel
        {
            Name = "FusionResult", MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(36, 56), Size = new Vector2(410, 96),
        };
        using var surface = new StyleBoxFlat { BgColor = new Color("#201e1b") };
        surface.SetCornerRadiusAll(12);
        result.AddThemeStyleboxOverride("panel", surface);
        _left.AddChild(result);
        RevealIcon(context, result, item.Icon, new Vector2(64, 48));
        Shadowed(PanelGfx.CenteredAt($"{item.Name}  +{count - previous}", 252, 31, 308, 21, ReadyColor, result));
        var stock = Shadowed(PanelGfx.CenteredAt($"持有  {previous} → {count}", 252, 66, 308, 18, White, result));
        stock.Name = "StockChange";
        var fade = result.CreateTween();
        fade.TweenInterval(1.35);
        fade.TweenProperty(result, "modulate:a", 0f, .32);
        fade.TweenCallback(Callable.From(result.QueueFree));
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
        _showRecipes = false;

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
        _showRecipes = false;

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

        CloseInfo();
        PanelGfx.Clear(_content);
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
        _left = new Control { Name = "RecipeContent", Size = ContentSize, MouseFilter = MouseFilterEnum.Ignore };
        _content.AddChild(_left);
        DrawLeftColumn(context);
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

    private void DrawMachine(CraftingPanelContext context)
    {
        var center = MenuTabs.FirstX + MenuTabs.Width / 2f;
        if (context.Machine?.Invoke() is { } machine)
        {
            machine.Position = new Vector2(center, 91f);
            machine.Scale = Vector2.One * 2f;
            _top.AddChild(machine);
        }
        PanelGfx.TextPlate(context.Texture, context.Asset, center - 62f, 105f, 124f, _top);
        Shadowed(PanelGfx.CenteredAt(context.ActorName, center, 122f, 120f, 22, GameTheme.PrimaryText, _top));
        PanelGfx.Fill(center + 72f, 39f, 1f, 89f, Divider, _top);
    }

    private static void DrawGlow(Control parent, Vector2 center, float radius, Color tint)
    {
        var light = new GradientTexture2D
        {
            Width = 128, Height = 128,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1f, .5f),
            Gradient = new Gradient
            {
                Offsets = [0f, .48f, 1f],
                Colors = [tint, new Color(tint, tint.A * .7f), new Color(tint, 0f)],
            },
        };
        parent.AddChild(new TextureRect
        {
            Texture = light,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Position = center - Vector2.One * radius, Size = Vector2.One * radius * 2f,
            MouseFilter = MouseFilterEnum.Ignore,
        });
    }

    private void DrawCategories(CraftingPanelContext context)
    {
        var tabs = Tabs(context);
        for (var index = 0; index < tabs.Count; index++)
        {
            var (key, name) = tabs[index];
            var bounds = CraftingLayouts.Category(index);
            var selected = _page == key;
            var button = PanelGfx.Hit(bounds.X, bounds.Y, bounds.Width, bounds.Height,
                () =>
                {
                    var changed = key != _page;
                    Choose(key);
                    if (!changed) return;
                    _left.Modulate = new Color(White, .35f);
                    _left.CreateTween().TweenProperty(_left, "modulate:a", 1f, .15)
                        .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
                }, _categories);
            button.Name = $"Category-{key}";
            var center = bounds.Width / 2f;
            if (selected) DrawGlow(button, new Vector2(center, 44f), 66f, new Color(1f, .9f, .75f, .52f));
            var rim = PanelGfx.Image(context.Texture, context.Asset("craft-category"), center - 40f, 4f, 80f, 80f, button);
            if (rim is not null) rim.TextureFilter = TextureFilterEnum.Linear;
            PanelGfx.Image(context.Texture, MenuIconPath(context, key), center - 29f, 15f, 58f, 58f, button);
            PanelGfx.MenuCaption(name, center, 102f, bounds.Width, 20, selected ? GameTheme.GoldAccent : White, button);
            var idle = selected ? White : new Color(1, 1, 1, .72f);
            button.Modulate = idle;
            button.ButtonDown += () => button.Modulate = new Color(1.3f, 1.2f, 1.05f);
            button.ButtonUp += () => button.Modulate = idle;
            button.MouseExited += () => button.Modulate = idle;
        }
    }

    private static int AvailableBatch(CraftingPanelContext context, FusionBench bench, FusionRecipe recipe)
    {
        var count = bench.MaxBatch(recipe.Id);
        if (count == 0 || !recipe.NeedsTarget) return count;
        return context.Bag.Entries.Any(entry =>
            bench.TargetProblem(recipe, entry.Id) is null && Affords(context, entry.ItemId, recipe.CostPerLevel))
            ? count : 0;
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
            if (bench.Catalog.OfMenu(key).FirstOrDefault() is { } recipe)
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
        if (_showRecipes)
        {
            DrawRecipeList(context);
            return;
        }

        if (NeedsRecipeList())
        {
            var back = PanelGfx.Hit(26f, 7f, 100f, 48f, ShowRecipes, _left);
            back.Name = "BackToRecipes";
            PanelGfx.Image(context.Texture, CraftingLayouts.TargetArrowImage, 2f, 9f, 30f, 30f, back);
            PanelGfx.MenuCaption("配方", 59f, 24f, 60f, 18, GameTheme.PrimaryText, back);
        }

        var title = IsChaosPage ? context.Crafting.Catalog.Operations[_tab].Name : PageLabel(context);
        Shadowed(PanelGfx.CenteredAt(title, 241f, 31f, 230f, 22, GameTheme.PrimaryText, _left));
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

        PanelGfx.Fill(41f, 164f, 92f, 1f, Divider, _left);
        PanelGfx.Fill(349f, 164f, 92f, 1f, Divider, _left);
        var heading = materials.Length == 1 ? "所需材料" : "所需材料  ·  持有 / 需要";
        Shadowed(PanelGfx.CenteredAt(heading, 241f, 164f, 216f, 18, GameTheme.PrimaryText, _left));
        DrawMaterials(context, materials, _left, CraftingLayouts.Materials, times);

        var bag = context.Bag;
        var entry = _target is null ? null : bag.Get(_target);
        var perLevel = IsChaosPage ? operation?.CostPerLevel ?? 0 : recipe?.CostPerLevel ?? 0;
        var cost = entry is null ? 0 : context.Items.Get(entry.ItemId).Level * perLevel;
        if (cost > 0) DrawCost(context, cost);

        if (recipe is not null && context.Fusion?.CanBatch(recipe) == true && cost <= 0) DrawBatchRow(context, times);

        var enough = materials.All(material => bag.Count(material.Item) >= material.Quantity * times);
        var validTarget = !NeedsTargetOf(context) || TargetProblemOf(context, _target) is null;
        DrawCraftButton(times, enough && validTarget && context.Session.Money >= cost);
    }

    // 仅融合器使用这套按键。按钮本身负责按下、悬停和禁用状态，图形不拦截触摸。
    private static void StyleAction(Button button, bool primary = false)
    {
        button.Flat = false;
        void Face(string state, float fill, float edge)
        {
            using var style = new StyleBoxFlat
            {
                BgColor = new Color(ActionInk, fill),
                BorderColor = new Color(ActionInk, edge),
            };
            style.SetBorderWidthAll(1);
            style.SetCornerRadiusAll(primary ? 9 : 7);
            button.AddThemeStyleboxOverride(state, style);
        }
        Face("normal", primary ? .21f : .11f, primary ? .55f : .29f);
        Face("hover", primary ? .29f : .18f, primary ? .72f : .48f);
        Face("pressed", .06f, .66f);
        Face("disabled", .06f, .15f);
        if (button.Disabled) button.MouseDefaultCursorShape = CursorShape.Arrow;
    }

    private static void StepIcon(Button button, bool plus)
    {
        StyleAction(button);
        var center = button.Size / 2f;
        var ink = button.Disabled ? new Color(ActionInk, .38f) : ActionInk;
        PanelGfx.Fill(center.X - 10, center.Y - 1.5f, 20, 3, ink, button);
        if (plus) PanelGfx.Fill(center.X - 1.5f, center.Y - 10, 3, 20, ink, button);
    }

    private static Label ActionCaption(Button button, string text, int size)
    {
        var ink = button.Disabled ? new Color(ActionInk, .48f) : ActionInk;
        var label = PanelGfx.CenteredAt(text, button.Size.X / 2, button.Size.Y / 2, button.Size.X, size, ink, button);
        return Shadowed(label);
    }

    private void DrawBatchRow(CraftingPanelContext context, int times)
    {
        var layout = CraftingLayouts.Batch;
        var max = MaxBatchOf(context);

        var minus = PanelGfx.Hit(layout.X, layout.Y, layout.Step, layout.Height,
            () => SetBatch(times - 1), _left, disabled: times <= 1);
        minus.Name = "BatchMinus";
        StepIcon(minus, plus: false);

        var plus = PanelGfx.Hit(layout.X + layout.StepperWidth - layout.Step, layout.Y, layout.Step, layout.Height,
            () => SetBatch(times + 1), _left, disabled: times >= max);
        plus.Name = "BatchPlus";
        StepIcon(plus, plus: true);

        var quantity = max > 0 ? $"{times} / {max}" : "材料不足";
        Shadowed(PanelGfx.CenteredAt(quantity, layout.X + layout.StepperWidth / 2f,
            layout.Y + layout.Height / 2f, layout.StepperWidth - layout.Step * 2f - 8f, layout.TextSize,
            times > 1 ? GameTheme.GoldAccent : AreaColor, _left));

        var maximum = PanelGfx.Hit(layout.MaxX, layout.Y, layout.MaxWidth, layout.Height,
            () => SetBatch(max), _left, disabled: times >= max);
        maximum.Name = "BatchMax";
        maximum.TooltipText = max == 0 ? "材料不足" : $"本次最多合成 {max} 份";
        StyleAction(maximum);
        ActionCaption(maximum, "最大", layout.TextSize);
    }

    private void DrawProductBlock(CraftingPanelContext context, FusionRecipe? recipe, int times = 1)
    {
        var bag = context.Bag;
        var target = CraftingLayouts.Target;
        var entry = _target is null ? null : bag.Get(_target);
        var item = entry is null ? null : context.Items.Items.GetValueOrDefault(entry.ItemId);
        var productId = recipe?.Product;
        var product = productId is null ? null : context.Items.Items.GetValueOrDefault(productId);
        var needsTarget = recipe is null || recipe.NeedsTarget;

        var slot = PanelGfx.Hit(target.Slot.X, target.Slot.Y, target.Slot.Width, target.Slot.Height, () =>
        {
            if (!needsTarget || _target is null) return;
            _target = null;
            Render();
        }, _left);
        slot.Name = "ProductSlot";
        PanelGfx.ItemSlot(context.Texture, context.Asset("inventory-slot"), 0f, 0f, target.Slot.Width,
            target.Slot.Height, slot);
        var candidates = needsTarget ? TargetCandidates(context).Count : 0;
        if (needsTarget)
        {
            _drops.Add(new DropTarget { Node = slot, Craft = true });
            DrawTargetArrows(context, candidates);
        }

        if (product is not null && productId is not null)
        {
            PanelGfx.Image(context.Texture, product.Icon, 5f, 5f, 64f, 64f, slot);

            Shadowed(PanelGfx.CenteredAt(product.Name, target.Name.X, target.Name.Y,
                target.TextWidth, target.NameSize, GameTheme.PrimaryText, _left));
            var held = bag.Count(productId);
            var stock = MaxBatchOf(context) >= times ? $"持有 {held}    合成后 {held + times}" : $"持有 {held}";
            Shadowed(PanelGfx.CenteredAt(stock, target.Power.X, target.Power.Y, target.TextWidth,
                target.PowerSize, AreaColor, _left)).Name = "ProductStock";
            return;
        }

        if (item is not null)
        {
            PanelGfx.Image(context.Texture, item.Icon, 5f, 5f, 64f, 64f, slot);
            PanelGfx.Image(context.Texture, context.Asset("inventory-selected"), target.Slot.X - 5f,
                target.Slot.Y - 5f, 84f, 84f, _left);
        }

        if (item is null || entry is null)
        {
            if (!needsTarget) return;

            var prompt = candidates == 0 ? "背包中没有合适的装备" : "从背包选择装备";
            Shadowed(PanelGfx.CenteredAt(prompt, target.Name.X, target.Name.Y,
                target.TextWidth, target.NameSize, GameTheme.PrimaryText, _left));
            var hint = _tab switch
            {
                CraftingCatalog.EpicChaosTier => "需要混沌装备",
                CraftingCatalog.ChaosTier => "选择武器或防具",
                _ => "选择无孔的武器、防具或首饰",
            };
            Shadowed(PanelGfx.CenteredAt(hint, target.Power.X, target.Power.Y, target.TextWidth, target.PowerSize,
                AreaColor, _left));
            return;
        }

        var numbers = context.Stats.Equipment.GetValueOrDefault(entry.ItemId);
        var body = ItemDetailLines.Build(item, entry, numbers, context.Stats, context.Shops.Grades,
            new DescriptionMember(context.ClassId, context.Level), context.ClassNames);
        var name = Shadowed(PanelGfx.CenteredAt(body.Title, target.Name.X, target.Name.Y, target.TextWidth,
            target.NameSize, body.Color is null ? White : new Color(body.Color), _left));
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        slot.TooltipText = body.Title;

        if (numbers is null) return;

        var power = EquipmentPowerCalculator.Power(numbers, entry);
        var level = ChaosEquipment.EquipmentLevel(item.Level, entry);
        var text = item.PriceKind == "weapon"
            ? $"等级 {level}  物攻 {power.Attack}  魔攻 {power.MagicAttack}"
            : $"等级 {level}  防御力 {power.Defense}";
        Shadowed(PanelGfx.CenteredAt(text, target.Power.X, target.Power.Y,
            target.TextWidth, target.PowerSize, AreaColor, _left));
    }

    private void DrawTargetArrows(CraftingPanelContext context, int candidates)
    {
        var enabled = candidates > (_target is null ? 0 : 1);
        var size = Math.Min(CraftingLayouts.TargetPrev.Width, CraftingLayouts.TargetPrev.Height) - 10f;

        void Arrow(UiRect rect, bool flip, int direction, string tip)
        {
            var hit = PanelGfx.Hit(rect.X, rect.Y, rect.Width, rect.Height,
                () => CycleTarget(direction), _left, disabled: !enabled);
            hit.Name = flip ? "NextTarget" : "PreviousTarget";
            var icon = PanelGfx.Image(context.Texture, CraftingLayouts.TargetArrowImage,
                (rect.Width - size) / 2f, (rect.Height - size) / 2f, size, size, hit, flipH: flip);
            if (icon is not null && !enabled) icon.Modulate = new Color(1f, 1f, 1f, 0.45f);
            hit.TooltipText = tip;
        }

        Arrow(CraftingLayouts.TargetPrev, false, -1, "上一件可合成的道具");
        Arrow(CraftingLayouts.TargetNext, true, 1, "下一件可合成的道具");
    }

    private sealed record RecipeRow(string Key, string Name, string? Icon, int Available, Action Pick)
    {
        public bool Ready => Available > 0;
    }

    private void DrawRecipeList(CraftingPanelContext context)
    {
        var rows = new List<RecipeRow>();
        if (IsChaosPage)
        {
            foreach (var tier in Tiers)
            {
                if (!context.Crafting.Catalog.Operations.TryGetValue(tier, out var operation)) continue;
                var icon = context.Items.Get(operation.Materials[0].Item).Icon;
                rows.Add(new RecipeRow(tier, operation.Name, icon, ChaosTierReady(context, tier) ? 1 : 0, () => PickTier(tier)));
            }
        }
        else if (context.Fusion is { } bench)
        {
            foreach (var recipe in bench.Recipes(_tab))
            {
                var icon = context.Items.Get(recipe.Product ?? recipe.Materials[^1].Item).Icon;
                rows.Add(new RecipeRow(recipe.Id, recipe.Name, icon, AvailableBatch(context, bench, recipe),
                    () => Pick(recipe.Id)));
            }
        }

        var layout = CraftingLayouts.Recipes;
        var area = layout.Area;
        var ready = rows.Count(row => row.Ready);
        Shadowed(PanelGfx.Text(PageLabel(context), 48f, 18f, 22, GameTheme.PrimaryText, _left));
        Shadowed(PanelGfx.Right(rows.Count == 0 ? "暂无配方" : $"可合成 {ready} / {rows.Count}",
            434f, 22f, 17, ready > 0 ? ReadyColor : AreaColor, _left));
        PanelGfx.Fill(44f, 54f, 394f, 1f, Divider, _left);
        if (rows.Count == 0)
        {
            PanelGfx.Image(context.Texture, MenuIconPath(context, _page), 201f, 115f, 80f, 80f, _left);
            var hint = Shadowed(PanelGfx.Centered(context.Message(CraftingCatalog.Notice.NoRecipe).Trim(),
                area.X, 218f, area.Width, layout.TextSize, AreaColor, _left));
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return;
        }

        var scroll = new ScrollContainer
        {
            Name = "Recipes",
            Position = new Vector2(area.X, area.Y),
            Size = new Vector2(area.Width, area.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        _left.AddChild(scroll);

        var list = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(list);
        foreach (var row in rows.OrderByDescending(row => row.Ready))
        {
            var width = IsChaosPage ? area.Width : area.Width - 10f;
            var button = PanelGfx.Hit(0f, 0f, width, layout.RowHeight, row.Pick, list);
            button.Name = $"Recipe-{row.Key}";
            button.CustomMinimumSize = new Vector2(width, IsChaosPage ? area.Height / Tiers.Length : layout.RowHeight);
            if (IsChaosPage)
            {
                var materials = context.Crafting.Catalog.Operations[row.Key].Materials;
                var preview = CraftingLayouts.Materials with { X = CraftingLayouts.Materials.X - area.X, Y = layout.RowHeight + 3f };
                DrawMaterials(context, materials.Select(m => (m.Item, m.Quantity)).ToArray(), button, preview);
            }
            DrawRecipePlate(button, width, layout.RowHeight);
            var center = layout.RowHeight / 2f;
            PanelGfx.Image(context.Texture, row.Icon, 16f, center - 22f, 44f, 44f, button);
            Shadowed(PanelGfx.Text(row.Name, 76f, center - 14f, layout.TextSize, new Color("#f2eee8"), button));
            var status = row.Ready ? $"可合成 {row.Available} 份" : IsChaosPage ? "条件不足" : "缺材料";
            var statusColor = row.Ready ? ReadyColor : new Color("#c5bfb8");
            Shadowed(PanelGfx.Right(status, width - 22f, center - 12f, 17, statusColor, button, 120f));
        }
        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _recipeOffset);
        scroll.GetVScrollBar().ValueChanged += value => _recipeOffset = (int)value;
    }

    // 只给配方标题铺底，混沌材料图标单独响应点击。
    private static void DrawRecipePlate(Button button, float width, float height)
    {
        using var wash = new StyleBoxFlat { BgColor = new Color("#f5f1eb") };
        wash.SetCornerRadiusAll(6);
        var plate = new Panel
        {
            Name = "RecipePlate",
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(5f, 4f),
            Size = new Vector2(width - 10f, height - 8f),
        };
        plate.AddThemeStyleboxOverride("panel", wash);
        button.AddChild(plate);

        var idle = new Color(White, .11f);
        var hover = new Color(White, .17f);
        plate.SelfModulate = idle;
        button.MouseEntered += () => plate.SelfModulate = hover;
        button.MouseExited += () => plate.SelfModulate = idle;
        button.ButtonDown += () => plate.SelfModulate = new Color(White, .23f);
        button.ButtonUp += () => plate.SelfModulate = button.IsHovered() ? hover : idle;
    }

    private void DrawMaterials(CraftingPanelContext context, (string Item, int Quantity)[] materials,
        Control parent, CraftingMaterialRow layout, int times = 1)
    {
        var bag = context.Bag;
        var single = materials.Length == 1;
        var preview = parent is Button;
        if (!single && !preview) layout = layout with { Y = 180f };
        var spacing = materials.Length switch { 2 => 176f, 3 => 134f, _ => layout.Stride };

        for (var index = 0; index < materials.Length; index += 1)
        {
            var (item, quantity) = materials[index];
            var x = single ? CraftingLayouts.Target.Slot.X : layout.X + 1.5f * layout.Stride + (index - (materials.Length - 1) / 2f) * spacing;
            var available = bag.Count(item);
            var required = quantity * Math.Max(1, times);
            var definition = context.Items.Items.GetValueOrDefault(item);

            PanelGfx.ItemSlot(context.Texture, context.Asset("inventory-slot"), x, layout.Y,
                layout.SlotSize, layout.SlotSize, parent);
            PanelGfx.Image(context.Texture, definition?.Icon, x + layout.Icon.X,
                layout.Y + layout.Icon.Y, layout.Icon.Size, layout.Icon.Size, parent);

            var name = definition?.Name ?? item;
            var missing = required - available;
            var color = missing > 0 ? Short : ReadyColor;
            if (single)
            {
                // 单种材料与上方产物共用两列，整行都能查看来源。
                var target = CraftingLayouts.Target;
                Shadowed(PanelGfx.CenteredAt(name, target.Name.X, layout.Y + 19, target.TextWidth, 20, GameTheme.PrimaryText, parent));
                Shadowed(PanelGfx.CenteredAt(MaterialCount(available, required), target.Power.X,
                    layout.Y + 54, target.TextWidth, 17, color, parent));
            }
            else
            {
                var count = preview && missing > 0 ? $"还差 {missing}" : $"{available}/{required}";
                PanelGfx.Fill(x + 2f, layout.Y + layout.Count.Y, layout.SlotSize - 4f, 24f,
                    new Color(0f, 0f, 0f, .72f), parent);
                var center = x + layout.Count.X;
                Shadowed(PanelGfx.CenteredAt(count, center, layout.Y + layout.Count.Y + 12f,
                    layout.SlotSize, layout.TextSize, color, parent));
                Shadowed(PanelGfx.CenteredAt(name, center, layout.Y + layout.SlotSize + 13f,
                    spacing - 2f, 17, GameTheme.PrimaryText, parent));
                if (!preview && missing > 0)
                    Shadowed(PanelGfx.CenteredAt($"还差 {missing} 个", center, layout.Y + layout.SlotSize + 34f,
                        spacing - 2f, 15, Short, parent));
            }
            if (definition is null) continue;
            var hit = PanelGfx.Hit(x, layout.Y, single ? 364f : layout.SlotSize, layout.SlotSize + (single ? 0 : 26f),
                () => ShowMaterial(context, item, required), parent);
            hit.Name = $"Material-{item}";
            hit.TooltipText = "查看材料与获取途径";
        }
    }

    private static string MaterialCount(int held, int required) =>
        $"持有 {held}   需要 {required}" + (held < required ? $"   还差 {required - held} 个" : "");

    private void CloseInfo()
    {
        if (_info is null) return;
        _canvas.RemoveChild(_info);
        _info.QueueFree();
        _info = null;
    }

    private Control InfoCard(CraftingPanelContext context, string name, float height)
    {
        CancelDrag();
        var layer = new Control { Name = name, Size = new Vector2(DesignWidth, DesignHeight) };
        _canvas.AddChild(layer);
        _info = layer;
        PanelGfx.Fill(0, 0, DesignWidth, DesignHeight, new Color(0, 0, 0, .56f), layer);
        PanelGfx.Hit(0, 0, DesignWidth, DesignHeight, CloseInfo, layer);

        const float width = 524f;
        var card = new Panel
        {
            Position = new Vector2((DesignWidth - width) / 2f, (DesignHeight - height) / 2f),
            Size = new Vector2(width, height),
            MouseFilter = MouseFilterEnum.Stop,
        };
        using var surface = new StyleBoxFlat { BgColor = new Color("#171411") };
        surface.SetCornerRadiusAll(20);
        card.AddThemeStyleboxOverride("panel", surface);
        layer.AddChild(card);
        PanelGfx.Border(context.Texture, context.Asset, 0, 0, width, height, card);
        var back = PanelGfx.Hit(width - 126f, 26f, 96f, 48f, CloseInfo, card);
        back.Name = "InfoBack";
        StyleAction(back);
        ActionCaption(back, "返回", 19);
        return card;
    }

    private void ShowMaterial(CraftingPanelContext context, string id, int required)
    {
        if (ModalOpen) return;
        var item = context.Items.Get(id);
        var source = context.MaterialSources(id);
        var held = context.Bag.Count(id);
        var card = InfoCard(context, "MaterialInfo", 454f);
        PanelGfx.ItemSlot(context.Texture, context.Asset("inventory-slot"), 30, 25, 74, 74, card);
        PanelGfx.Image(context.Texture, item.Icon, 35, 30, 64, 64, card);
        Shadowed(PanelGfx.Text(item.Name, 122, 25, 23, GameTheme.PrimaryText, card));
        Shadowed(PanelGfx.Text(MaterialCount(held, required), 122, 62, 17,
            held >= required ? ReadyColor : Short, card));
        PanelGfx.Fill(32, 116, 460, 1, Divider, card);

        var scroll = new ScrollContainer
        {
            Position = new Vector2(34, 132), Size = new Vector2(458, 295),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        card.AddChild(scroll);
        var lines = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 9);
        scroll.AddChild(lines);
        void Line(string text, Color color)
        {
            var label = PanelGfx.Text(text, 0, 0, 18, color, lines);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }

        Line(item.Description.Trim(), White);
        Line("获取途径", GameTheme.PrimaryText);
        if (source.Recipe is { } recipe)
            Line("融合制作    " + string.Join("、", recipe.Materials.Select(m =>
                $"{context.Items.Get(m.Item).Name} ×{m.Quantity}")), White);
        if (source.Shops.Length > 0) Line("商店购买    " + string.Join("、", source.Shops), White);
        if (source.Breakables.Length > 0) Line("破坏物件    " + string.Join("、", source.Breakables), White);
        foreach (var enemy in source.Enemies.Take(2))
        {
            var location = enemy.Location is { } place ? $"  ·  {place.MapName}" : "";
            Line($"怪物掉落    {enemy.Name}{location}", White);
        }
        if (source.FromChest) Line("开启宝箱    有机会获得，掉落随等级变化", White);
        if (source.RandomShops.Length > 0) Line("随机进货    " + string.Join("、", source.RandomShops), White);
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
                layout.CoinWidth, layout.CoinHeight, _left);
            Shadowed(PanelGfx.Text(units[index].Amount.ToString(), x + layout.Digit.X,
                layout.Y + layout.Digit.Y, layout.TextSize, White, _left));
        }
    }

    private static void Spark(Control parent, Vector2 center, float radius)
    {
        parent.AddChild(new Polygon2D
        {
            Position = center,
            Scale = new Vector2(radius * .8f, radius),
            Color = ActionInk,
            Antialiased = true,
            Polygon = [new(0, -1), new(.25f, -.25f), new(1, 0), new(.25f, .25f),
                new(0, 1), new(-.25f, .25f), new(-1, 0), new(-.25f, -.25f)],
        });
    }

    private void DrawCraftButton(int times, bool ready)
    {
        var box = CraftingLayouts.CraftButton;
        // 变暗时仍可点按，沿用报价流程解释缺少的条件。
        var button = PanelGfx.Hit(box.X, box.Y, box.Width, box.Height, Begin, _left);
        button.Name = "Craft";
        StyleAction(button, primary: ready);
        var caption = ActionCaption(button, $"合成 ×{times}", 23);
        caption.Name = "CraftCount";
        var iconWidth = 38f;
        caption.Position += new Vector2(iconWidth / 2f, 0);
        var center = new Vector2((box.Width - caption.GetMinimumSize().X - iconWidth) / 2f + 11f, box.Height / 2f);
        Spark(button, center, 13f);
        Spark(button, center + new Vector2(11f, -8f), 6f);
        if (!ready) button.Modulate = new Color(White, .65f);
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
            Name = "BagItems",
            Position = new Vector2(grid.X, grid.Y),
            Size = new Vector2(grid.Width + 15f, grid.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        _content.AddChild(scroll);

        var list = new Control
        {
            CustomMinimumSize = new Vector2(grid.Width, Math.Max(0, rows - 1) * grid.Stride + ItemLayout.SlotSize),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);

        // 只重排显示用的格子。每格仍保留背包的实际格号，拖放仍交给原有的背包逻辑。
        var candidates = !_showRecipes && NeedsTargetOf(context) ? TargetCandidates(context).ToHashSet() : null;
        if (candidates is { Count: > 0 })
            slots = slots.OrderByDescending(cell => cell.Entry is { } entry && candidates.Contains(entry.Id)).ToList();
        for (var index = 0; index < slotCount; index += 1)
        {
            var cell = slots[index];
            var x = index % grid.Columns * grid.Stride;
            var y = index / grid.Columns * grid.Stride;

            if (cell.Entry is null)
            {
                var blank = PanelGfx.Hit(x, y, ItemLayout.SlotSize, ItemLayout.SlotSize, () => { }, list);
                PanelGfx.ItemSlot(context.Texture, context.Asset("inventory-slot"), 0f, 0f,
                    ItemLayout.SlotSize, ItemLayout.SlotSize, blank, empty: true);
                _drops.Add(new DropTarget { Node = blank, View = cell.View, Cell = cell.Cell });
                continue;
            }

            var entry = cell.Entry;
            var item = context.Items.Items.GetValueOrDefault(entry.ItemId);
            var button = PanelGfx.Hit(x, y, ItemLayout.SlotSize, ItemLayout.SlotSize,
                () => Select(entry.Id), list);
            button.Name = $"BagEntry-{entry.Id}";
            PanelGfx.ItemSlot(context.Texture, context.Asset("inventory-slot"), 0f, 0f, ItemLayout.SlotSize,
                ItemLayout.SlotSize, button);
            PanelGfx.Image(context.Texture, item?.Icon, 5f, 5f, 64f, 64f, button);
            if (candidates is not null && !candidates.Contains(entry.Id))
                button.Modulate = new Color(1, 1, 1, .48f);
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
                Shadowed(PanelGfx.Text($"+{entry.Enhancement}", 2f, 2f, 17, GameTheme.GoldAccent, button));

            var entryId = entry.Id;
            button.ButtonDown += () => BeginDrag(entryId);
            _drops.Add(new DropTarget { Node = button, EntryId = entryId, View = cell.View, Cell = cell.Cell });
        }

        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _offset);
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
                side.Width - 6f, BagLayouts.SideFilterTextSize, _filter == filter ? GameTheme.GoldAccent : GameTheme.MutedText, button));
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

        if (_message is null)
        {
            if (_fusionConfirmation is { } pending && RecipeOf(context) is { } recipe)
                message = $"{recipe.Name}{(pending.Batch > 1 ? $" ×{pending.Batch}" : "")}\n{message}";
            else if (_confirmation is { } quote && context.Bag.Get(quote.Target) is { } entry)
                message = $"{context.Crafting.Catalog.Operations[quote.Tier].Name} · {context.Items.Get(entry.ItemId).Name}\n{message}";
        }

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

        if (_showRecipes)
        {
            _showRecipes = false;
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

    public bool DebugRecipeList => _showRecipes;

    public int DebugRecipeCount(string tab)
    {
        if (_context?.Fusion is not { } bench) return 0;
        if (tab == FusionCatalog.ChaosMenu)
            return Tiers.Count(tier => _context.Crafting.Catalog.Operations.ContainsKey(tier));
        if (tab is CraftingCatalog.ChaosTier or CraftingCatalog.EpicChaosTier) return 1;
        return bench.Recipes(tab).Count;
    }

    public bool DebugChaosList => _showRecipes && IsChaosPage;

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
