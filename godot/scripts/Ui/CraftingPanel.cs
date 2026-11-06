using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using InotiaStory.Domain;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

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
    Func<double>? Random = null,
    Action? Changed = null,
    Action<string>? UiSound = null)
{
    /// <summary>菜单面板的图片键 → 路径。</summary>
    public string? Asset(string key) => Panels.Asset(key);

    /// <summary>提示键 → 文案（合成被拒的理由都从这里取）。</summary>
    public string Message(string key) => Panels.Message(key);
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
    private ColorRect _backdrop = null!;

    /// <summary>弹层（原生提示横带）挂在画布上，铺满整屏；重画时单独释放。</summary>
    private Control? _modal;

    private string _tier = CraftingCatalog.ChaosTier;
    private string? _target;
    private InventoryViewKind _filter = InventoryViewKind.All;
    private int _offset;

    /// <summary>当前提示（合成被拒的理由）。有它时原生提示只有一个「确认」。</summary>
    private string? _message;

    /// <summary>待确认的报价。有它时原生提示是「是／否」。</summary>
    private CraftingQuote? _confirmation;

    /// <summary>提交中：原版用它挡住重入。</summary>
    private bool _committing;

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

        // 遮罩只建一次，重画不再往画布上叠层。
        _backdrop = new ColorRect
        {
            Name = "Backdrop",
            Position = Vector2.Zero,
            Size = new Vector2(DesignWidth, DesignHeight),
            Color = new Color(0f, 0f, 0f, .65f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_backdrop);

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
    public bool ModalOpen => _message is not null || _confirmation is not null;

    public void Open(CraftingPanelContext context)
    {
        _context = context;
        _tier = CraftingCatalog.ChaosTier;
        _target = null;
        _filter = InventoryViewKind.All;
        _offset = 0;
        _message = null;
        _confirmation = null;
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

    /// <summary>切档：清掉目标，原版 <c>choose</c> 就是这样连带 <c>cancel()</c>。</summary>
    public void Choose(string tier)
    {
        _tier = tier;
        _target = null;
        Cancel();
    }

    /// <summary>选目标：先问能不能合成这一档，不能就把理由放进提示。</summary>
    public void Select(string target)
    {
        if (_context is not { } context) return;
        if (ModalOpen || _committing) return;

        var problem = context.Crafting.TargetProblem(_tier, target);
        if (problem is not null) _message = context.Message(problem);
        else _target = target;

        Render();
    }

    /// <summary>「组合」：出报价，进确认框；被拒就把理由放进提示。</summary>
    public void Begin()
    {
        if (_context is not { } context) return;
        if (ModalOpen || _committing) return;

        try
        {
            _confirmation = context.Crafting.Quote(_tier, _target);
        }
        catch (CraftingError error)
        {
            _message = context.Message(error.Notice);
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
        if (quote is null || _committing) return;

        _committing = true;
        _confirmation = null;
        var target = _target;
        _target = null;

        var committed = false;
        try
        {
            context.Crafting.Commit(quote, context.Random ?? Random.Shared.NextDouble);
            committed = true;
            // 原版合成面板把 `audio.ui('craft')` 挂在提交成功的回调上。
            context.UiSound?.Invoke("craft");
        }
        catch (CraftingError error)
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
        Render();
    }

    /// <summary>调试用：按物品 id 选目标，与点格子走同一条判定。</summary>
    public bool SelectById(string id)
    {
        if (_context?.Crafting.Bag.Get(id) is null) return false;
        Select(id);
        return _target == id;
    }

    /// <summary>调试用：选背包里第一件能合成的装备（不出报价），核对左栏的名称行与数值行。</summary>
    public bool DebugSelect()
    {
        if (_context is not { } context) return false;

        foreach (var entry in context.Crafting.Bag.Entries)
            if (context.Crafting.TargetProblem(_tier, entry.Id) is null)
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

        foreach (var entry in context.Crafting.Bag.Entries)
            if (context.Crafting.TargetProblem(_tier, entry.Id) is null)
            {
                _target = entry.Id;
                Begin();
                return _confirmation is not null;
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
        if (_target is not null && context.Crafting.Bag.Entries.All(entry => entry.Id != _target))
            _target = null;

        DrawFrames(context);
        DrawTiers(context);
        DrawLeftColumn(context);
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
    /// 顶上那行 NPC 名，与两个 184×54 的档位页签（选中档的亮图常亮）。
    /// 这两样在原版是画在**整块 1024 画布**上的（<c>story-ui.ts</c> 里 <c>const v=this.surface</c>），
    /// 不在内容块里，所以坐标是屏幕坐标，不随内容块那 32 像素的偏移走。
    /// </summary>
    private void DrawTiers(CraftingPanelContext context)
    {
        var tiers = CraftingLayouts.Tiers;
        PanelGfx.Centered(context.ActorName, tiers.Name.X - 300f, tiers.Name.Y, 600f, tiers.NameSize,
            Gold, _top);

        var operations = context.Crafting.Catalog.Operations;
        for (var index = 0; index < Tiers.Length; index += 1)
        {
            var tier = Tiers[index];
            if (!operations.TryGetValue(tier, out var operation)) continue;

            var button = PanelGfx.Hit(tiers.X + index * tiers.Stride, tiers.Y, tiers.Width, tiers.Height,
                () => Choose(tier), _top);
            PanelGfx.ButtonSkin(context.Texture, tiers.Width, tiers.Height, button, _tier == tier);
            PanelGfx.CenteredAt(operation.Name, tiers.Width / 2f, tiers.Height / 2f, tiers.Width - 12f, 22,
                Gold, button);
        }
    }

    private void DrawLeftColumn(CraftingPanelContext context)
    {
        var bag = context.Crafting.Bag;
        var target = CraftingLayouts.Target;
        var entry = _target is null ? null : bag.Get(_target);
        var item = entry is null ? null : context.Items.Items.GetValueOrDefault(entry.ItemId);

        // 合成目标格：点一下清空，也可以把背包里的物品拖进来。
        var slot = PanelGfx.Hit(target.Slot.X, target.Slot.Y, target.Slot.Width, target.Slot.Height, () =>
        {
            if (_target is null) return;
            _target = null;
            Render();
        }, _content);
        PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), 0f, 0f, target.Slot.Width,
            target.Slot.Height, slot);
        if (item is not null)
            PanelGfx.Image(context.Texture, item.Icon, 5f, 5f, 64f, 64f, slot);
        _drops.Add(new DropTarget { Node = slot, Craft = true });

        if (item is not null && entry is not null)
        {
            var numbers = context.Stats.Equipment.GetValueOrDefault(entry.ItemId);
            var body = ItemDetailLines.Build(item, entry, numbers, context.Stats, context.Shops.Grades,
                new DescriptionMember(context.ClassId, context.Level), context.ClassNames);
            PanelGfx.Centered(body.Title, target.Name.X - target.TextWidth / 2f, target.Name.Y,
                target.TextWidth, target.NameSize, body.Color is null ? White : new Color(body.Color), _content);

            if (numbers is not null)
            {
                var power = EquipmentPowerCalculator.Power(numbers, entry);
                var text = item.PriceKind == "weapon"
                    ? $"等级 {ChaosEquipment.EquipmentLevel(item.Level, entry)}　" +
                      $"物理攻击 {power.Attack}　魔法攻击 {power.MagicAttack}"
                    : $"等级 {ChaosEquipment.EquipmentLevel(item.Level, entry)}　防御力 {power.Defense}";
                PanelGfx.Centered(text, target.Power.X - target.TextWidth / 2f, target.Power.Y,
                    target.TextWidth, target.PowerSize, AreaColor, _content);
            }
        }

        var operation = context.Crafting.Catalog.Operations.GetValueOrDefault(_tier);
        if (operation is null) return;

        // 四个材料格：数量在格心下方，不够时标红。
        var materials = CraftingLayouts.Materials;
        for (var index = 0; index < operation.Materials.Length; index += 1)
        {
            var material = operation.Materials[index];
            var x = materials.X + index * materials.Stride;
            var available = bag.Count(material.Item);
            var definition = context.Items.Items.GetValueOrDefault(material.Item);

            PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), x, materials.Y,
                materials.SlotSize, materials.SlotSize, _content);
            PanelGfx.Image(context.Texture, definition?.Icon, x + materials.Icon.X,
                materials.Y + materials.Icon.Y, materials.Icon.Size, materials.Icon.Size, _content);
            PanelGfx.Centered($"{available}/{material.Quantity}", x, materials.Count.Y, materials.SlotSize,
                materials.TextSize, available < material.Quantity ? Short : AreaColor, _content);
        }

        // 花费：装备等级 × 每级费用，拆成金／银／铜三枚币。
        var cost = CraftingLayouts.Cost;
        var coins = MoneyDisplay.SplitMoney(item is null ? 0 : item.Level * operation.CostPerLevel);
        var units = new (string Key, int Amount)[] { ("gold", coins.Gold), ("silver", coins.Silver), ("copper", coins.Copper) };
        for (var index = 0; index < units.Length; index += 1)
        {
            var x = cost.X + index * cost.Stride;
            PanelGfx.Image(context.Texture, context.Asset($"craft-money-{units[index].Key}"), x, cost.Y,
                cost.CoinWidth, cost.CoinHeight, _content);
            PanelGfx.Text(units[index].Amount.ToString(), x + cost.Digit.X, cost.Y + cost.Digit.Y,
                cost.TextSize, White, _content);
        }

        // 「组合」：原版那张 229×82 的专用按钮图按原始尺寸盖在 205×62 的命中区上。
        var box = CraftingLayouts.CraftButton;
        PanelGfx.NativeImageButton(context.Texture, context.Asset, "craft-button", box.X, box.Y, box.Width,
            box.Height, Begin, _content);
    }

    /// <summary>右栏：背包网格（四列，按侧边分类筛）、分类列、金额。版面直接借背包页的那一套。</summary>
    private void DrawBag(CraftingPanelContext context)
    {
        var bag = context.Crafting.Bag;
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
            cancel: _confirmation is not null ? Cancel : null,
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
        if (context.Crafting.Bag.Get(drag.EntryId) is not { } entry) { CancelDrag(); return; }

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
            context.Crafting.Bag.PlaceInCell(entryId, view, cell);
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
        var slot = _drops.FirstOrDefault(drop => drop.Craft);
        if (slot is null) return false;

        _drag = new DragState { EntryId = entryId, Active = true };
        EndDrag(slot.Node.GetGlobalRect().GetCenter());
        return _target == entryId;
    }
}
