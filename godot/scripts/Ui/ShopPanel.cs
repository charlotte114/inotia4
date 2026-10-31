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
/// 商店页要用的外部依赖。<see cref="Asset"/> 取的是 <c>shops.json</c> 那批商店图（货架格、分类页签、
/// 币图、编号按钮），<see cref="Frame"/> 取的是 <c>menu-panels.json</c> 那批通用图框与圆钮——
/// 原版也是这样分两处：商店面板构造时收 <c>shops.assets</c>，图框走 <c>menuPanels.assets</c>。
/// </summary>
public sealed record ShopPanelContext(
    Storefront Store,
    ShopCatalog Catalog,
    ItemCatalog Items,
    CharacterStatsCatalog Stats,
    MenuPanelsCatalog Panels,
    Session Session,
    string ClassId,
    int Level,
    string ClassName,
    IReadOnlyDictionary<string, string> ClassNames,
    Func<string, Texture2D?> Texture,
    Action? Changed = null)
{
    /// <summary>商店自己的图（<c>shops.json</c> 的 assets）。</summary>
    public string? Asset(string key) => Catalog.Assets.GetValueOrDefault(key);

    /// <summary>通用图框、圆钮、分页按钮（<c>menu-panels.json</c> 的 assets）。</summary>
    public string? Frame(string key) => Panels.Asset(key);
}

/// <summary>
/// 商店页，逐条对照 <c>src/ui/phaser/shop-panel.ts</c> 与 <c>src/ui/shop-layout.ts</c>：
/// 左栏是商人货架（分类店多一条 88 宽的分类列），右栏是玩家背包与余额，
/// 点货架格买、点背包格卖，都先弹物品说明面板，再由底部按钮进数量框或确认框。
///
/// 与原版一样，说明面板画在主画布上（只占一层），数量框与确认框才另起一层居中的弹层画布。
/// 版面数值全部来自 <see cref="ShopLayouts"/> 与 <see cref="TradeLayouts"/>，这一层只负责贴图与命中区。
/// </summary>
public partial class ShopPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private static readonly Color Gold = new("#f3deb0");

    private static readonly Color White = new("#ffffff");

    /// <summary>商店页区域文字色 <c>AREA_COLOR</c>。</summary>
    private static readonly Color AreaColor = new(ShopLayouts.AreaColor);

    /// <summary>确认框里那行提示文字的颜色（原版 <c>#e9a08a</c>）。</summary>
    private static readonly Color Notice = new("#e9a08a");

    private ShopPanelContext? _context;
    private ShopTrade? _trade;

    private Control? _modal;

    private Control _canvas = null!;
    private Control _content = null!;
    private Control _overlay = null!;
    private ColorRect _backdrop = null!;

    private InventoryViewKind _filter = InventoryViewKind.All;
    private int _bagOffset;
    private int _categoryOffset;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);

        // 遮罩只建一次：先前每次重画都往画布上再叠一层全屏黑。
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

        // 说明面板单独一层：它比货架栏宽，且要压住底下那一栏的图。
        _overlay = new Control
        {
            Name = "Overlay",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_overlay);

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

    /// <summary>交易停在哪一步（说明／数量／确认／提示）。开着才算。</summary>
    public TradeStep Step => _trade?.Step ?? TradeStep.Description;

    public void Open(ShopPanelContext context)
    {
        _context = context;
        _trade = new ShopTrade(context.Store, context.Session);
        _filter = InventoryViewKind.All;
        _bagOffset = 0;
        _categoryOffset = 0;
        Visible = true;
        LayoutCanvas();
        Render();
    }

    public void Close()
    {
        Visible = false;
        _trade?.Cancel();
    }

    /// <summary>关闭键逐级退回：先退交易，再关面板。</summary>
    public void Escape()
    {
        if (_trade is { Active: true })
        {
            _trade.Cancel();
            Render();
            return;
        }

        Close();
    }

    /// <summary>调试用：直接摆到某个交易步骤，跳过点击链路（截图核对弹层用）。</summary>
    public bool DebugTrade(TradeStep step, TradeKind kind = TradeKind.Buy)
    {
        if (_trade is null) return false;
        var ok = _trade.DebugTrade(step, kind);
        if (ok) Render();
        return ok;
    }

    // ── 整页 ──────────────────────────────────────────────────────────────

    public void Render()
    {
        if (_context is not { } context || _trade is not { } trade) return;

        PanelGfx.Clear(_content);
        PanelGfx.Clear(_overlay);
        // 弹层挂在画布上而不是内容块上，所以单独清。
        if (_modal is not null)
        {
            _canvas.RemoveChild(_modal);
            _modal.QueueFree();
            _modal = null;
        }

        var classified = context.Store.Shop.Categories.Length > 0;
        var layout = ShopLayouts.Create(classified);

        DrawFrames(context, layout, classified);
        DrawShelf(context, layout, trade);
        DrawBag(context, layout, trade);
        DrawMoney(context, layout);
        DrawSideButtons(context, layout);

        if (!trade.Active) return;
        if (trade.Step == TradeStep.Description) DrawDescription(context, layout, trade);
        else DrawModal(context, trade);
    }

    private void DrawFrames(ShopPanelContext context, ShopLayout layout, bool classified)
    {
        // 两栏都只有图框：原版只调 `UI_DrawBorderRect`，面板里看到的是遮罩下的世界画面。
        PanelGfx.Border(context.Texture, context.Frame,
            layout.LeftFrame.X, layout.LeftFrame.Y, layout.LeftFrame.Width, layout.LeftFrame.Height, _content);
        PanelGfx.Border(context.Texture, context.Frame,
            layout.BagFrame.X, layout.BagFrame.Y, layout.BagFrame.Width, layout.BagFrame.Height, _content);

        var title = layout.Title;
        PanelGfx.Image(context.Texture, context.Asset("merchant-title"), title.X, title.Y, title.Width,
            title.Height, _content);
        PanelGfx.CenteredAt(context.Store.Shop.Name, layout.TitleName.X, layout.TitleName.Y, 230f, 26,
            AreaColor, _content);

        if (!classified) return;

        // 分类列自己的修饰：上下两块端盖夹住一条竖条，把这一列圈成独立的格子。
        var column = layout.CategoryColumn;
        PanelGfx.Image(context.Texture, context.Asset("category-cap-top"),
            column.Cap.X, column.Cap.Y, column.Cap.Width, column.Cap.Height, _content);
        PanelGfx.Image(context.Texture, context.Asset("category-cap-bottom"),
            column.Cap.X, column.Cap.Bottom, column.Cap.Width, column.Cap.Height, _content);
        PanelGfx.Image(context.Texture, context.Asset("category-divider"),
            column.Divider.X, column.Divider.Y, column.Divider.Width, column.Divider.Height, _content);

        var category = layout.Category;
        var categories = context.Store.Shop.Categories;
        var (scroll, list) = NewScroll(category.Scroll, categories.Length * category.Button.Stride, _content);

        for (var index = 0; index < categories.Length; index += 1)
        {
            var name = categories[index];
            var selected = context.Store.Category == name;
            var button = PanelGfx.Hit(0f, index * category.Button.Stride, category.Button.Width,
                category.Button.Height, () =>
                {
                    context.Store.SelectCategory(name);
                    Render();
                }, list);
            PanelGfx.Image(context.Texture, context.Asset(selected ? $"{name}-selected" : name),
                0f, 0f, category.Button.Width, category.Button.Height, button);
        }

        scroll.ScrollVertical = _categoryOffset;
        scroll.GetVScrollBar().ValueChanged += value => _categoryOffset = (int)value;

        PanelGfx.TextPlate(context.Texture, context.Asset, category.Plate.X, category.Plate.Y,
            category.Plate.Width, _content);
        var current = context.Store.Category;
        PanelGfx.CenteredAt(current is null ? string.Empty : context.Catalog.Categories.GetValueOrDefault(current)?.Name ?? current,
            category.Name.X, category.Name.Y, 290f, 22, AreaColor, _content);
    }

    /// <summary>货架十六格：四列四行，编号 0 在左上。卖掉的格位留空。</summary>
    private void DrawShelf(ShopPanelContext context, ShopLayout layout, ShopTrade trade)
    {
        var slot = layout.Slot;
        var offers = context.Store.Offers;

        for (var index = 0; index < ShopLayouts.ShelfSlots; index += 1)
        {
            var x = layout.Shelf.X + index % 4 * slot.Stride;
            var y = layout.Shelf.Y + index / 4 * slot.Stride;
            PanelGfx.Image(context.Texture, context.Asset("slot"), x, y, slot.Size, slot.Size, _content);

            var offer = index < offers.Count ? offers[index] : null;
            if (offer is null || offer.Sold) continue;

            var item = context.Items.Items.GetValueOrDefault(offer.Instance.ItemId);
            var button = PanelGfx.Hit(x, y, slot.Size, slot.Size, () =>
            {
                if (trade.Select(TradeKind.Buy, offer.Id)) Render();
            }, _content);

            PanelGfx.Image(context.Texture, item?.Icon, slot.Icon.X, slot.Icon.Y, slot.Icon.Size,
                slot.Icon.Size, button);
            if (trade.Kind == TradeKind.Buy && trade.Id == offer.Id)
                PanelGfx.Image(context.Texture, context.Asset("selection"), slot.Selection.X,
                    slot.Selection.Y, slot.Selection.Size, slot.Selection.Size, button);
        }
    }

    /// <summary>背包栏：按侧边六个按钮筛出来的那一类，四列铺开，最少十六格。</summary>
    private void DrawBag(ShopPanelContext context, ShopLayout layout, ShopTrade trade)
    {
        var bag = context.Session.Bag;
        if (bag is null) return;

        var grid = layout.Bag;
        var entries = bag.Entries
            .Where(entry => InventoryViews.Matches(context.Items.Items.GetValueOrDefault(entry.ItemId), _filter))
            .ToList();
        var slots = Math.Max(ShopLayouts.ShelfSlots, (entries.Count + grid.Columns - 1) / grid.Columns * grid.Columns);
        var rows = (slots + grid.Columns - 1) / grid.Columns;

        var rect = new UiRect(grid.X, grid.Y, grid.Width, grid.Height);
        var (scroll, list) = NewScroll(rect, rows * grid.Stride, _content);
        var slot = layout.Slot;

        for (var index = 0; index < slots; index += 1)
        {
            var x = index % grid.Columns * grid.Stride;
            var y = index / grid.Columns * grid.Stride;
            PanelGfx.Image(context.Texture, context.Asset("slot"), x, y, slot.Size, slot.Size, list);

            // 网格向下铺满整个滚动区，空格也画格子——与原版一样逐格贴。
            if (index >= entries.Count) continue;

            var entry = entries[index];
            var item = context.Items.Items.GetValueOrDefault(entry.ItemId);
            var button = PanelGfx.Hit(x, y, slot.Size, slot.Size, () =>
            {
                if (trade.Select(TradeKind.Sell, entry.Id)) Render();
            }, list);

            PanelGfx.Image(context.Texture, item?.Icon, slot.Icon.X, slot.Icon.Y, slot.Icon.Size,
                slot.Icon.Size, button);
            // 角标挂在格子容器上，坐标相对格子左上角。
            if (entry.Quantity > 1)
            {
                var badge = new Label
                {
                    Text = entry.Quantity.ToString(),
                    Position = new Vector2(layout.Badge.X - 40f, layout.Badge.Y),
                    Size = new Vector2(40f, 22f),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                badge.AddThemeFontSizeOverride("font_size", 20);
                badge.AddThemeColorOverride("font_color", new Color(layout.Badge.Color));
                button.AddChild(badge);
            }

            if (trade.Kind == TradeKind.Sell && trade.Id == entry.Id)
                PanelGfx.Image(context.Texture, context.Asset("selection"), slot.Selection.X,
                    slot.Selection.Y, slot.Selection.Size, slot.Selection.Size, button);
        }

        scroll.ScrollVertical = _bagOffset;
        scroll.GetVScrollBar().ValueChanged += value => _bagOffset = (int)value;
    }

    /// <summary>金额：先画币再画数字，单位间距 103，数字左对齐于币右侧 44、下移 6、白色。</summary>
    private void DrawMoney(ShopPanelContext context, ShopLayout layout)
    {
        var money = layout.Money;
        PanelGfx.TextPlate(context.Texture, context.Asset, money.Plate.X, money.Plate.Y, money.Plate.Width,
            _content);
        MoneyRow(context, _content, context.Session.Money, money.X, money.Y);
    }

    /// <summary>
    /// 背包栏右侧那 6 个按钮，与背包页是同一列、同一套画法。原版用它们切换背包分类，
    /// 所以卖东西时看到的就是筛出来的那一类。
    /// </summary>
    private void DrawSideButtons(ShopPanelContext context, ShopLayout layout)
    {
        var side = layout.SideButtons;
        var filters = InventoryViews.SideFilters;

        for (var index = 0; index < filters.Length; index += 1)
        {
            var filter = filters[index];
            var button = PanelGfx.Hit(side.X, side.Y + side.Offsets[index], side.Width, side.Height, () =>
            {
                _filter = filter;
                _bagOffset = 0;
                Render();
            }, _content);

            PanelGfx.Image(context.Texture, context.Frame("page-button-frame"), -5f, -12f, 0f, 0f, button);
            if (_filter == filter)
                PanelGfx.Image(context.Texture, context.Frame("page-button-selected"), -5f, -12f, 0f, 0f, button);
            PanelGfx.CenteredAt(InventoryViews.LabelOf(filter), side.Width / 2f, side.Height / 2f,
                side.Width - 6f, BagLayouts.SideFilterTextSize, Gold, button);
        }

        if (_filter == filters[0])
            PanelGfx.Image(context.Texture, context.Frame("column-cap-top"), side.X - 19f, side.Y - 12f, 21f,
                34f, _content);
        if (_filter == filters[^1])
            PanelGfx.Image(context.Texture, context.Frame("column-cap-bottom"), side.X - 19f,
                side.Y + side.Offsets[^1] + 38f, 21f, 34f, _content);
    }

    // ── 说明面板 ─────────────────────────────────────────────────────────

    /// <summary>
    /// 物品说明面板：图标、名称、类型与等级、说明文字，装备再补适用职业，底部一枚「购买／出售」、
    /// 右上角一枚关闭。面板盖住点选来源的对面那一栏，宽度就跟那一栏一样：
    /// **买入落背包栏、卖出落货架栏**（<c>UIDesc_SetItemDescControlRect</c> 的 mode 1／mode 0）。
    /// </summary>
    private void DrawDescription(ShopPanelContext context, ShopLayout layout, ShopTrade trade)
    {
        var instance = trade.Instance;
        if (instance is null)
        {
            trade.Cancel();
            return;
        }

        var buying = trade.Kind == TradeKind.Buy;
        var covered = buying ? layout.BagFrame : layout.LeftFrame;
        // 盖背包栏时右边缘让开右侧那一列分类按钮，与背包页同一套规则。
        var panel = BagLayouts.DescriptionPanel(buying ? BagLayouts.BagDescriptionWidth : covered.Width);
        var left = covered.X;
        var top = panel.Y;

        PanelGfx.Fill(left + panel.Inset, top + panel.Inset, panel.Width - panel.Inset * 2,
            panel.Height - panel.Inset * 2, new Color(0f, 0f, 0f, panel.BackgroundAlpha), _overlay);
        PanelGfx.Border(context.Texture, context.Frame, left, top, panel.Width, panel.Height, _overlay);

        var item = context.Items.Get(instance.ItemId);
        var body = ItemDetailLines.Build(item, instance, context.Stats.Equipment.GetValueOrDefault(instance.ItemId),
            context.Stats, context.Catalog.Grades,
            new DescriptionMember(context.ClassId, context.Level), context.ClassNames,
            instance.Skill is { } skill && context.Items.SkillDescriptions.TryGetValue(skill, out var info)
                ? new DescriptionSkill(info.Name, info.ClassName)
                : null,
            trade.Concealed);

        PanelGfx.Text(body.Title, left + panel.Title.X, top + panel.Title.Y, (int)panel.Title.Size,
            body.Color is null ? White : new Color(body.Color), _overlay);

        BodyText(context, string.Join("\n", body.Rows.Select(row => BuildBbcode(row).TrimEnd('\n'))
            .Where(text => text.Length > 0)), panel, left, top);

        // 右上角那枚 67×67 的圆钮，比面板顶边高 6 像素。
        var close = panel.Close;
        var closeButton = PanelGfx.Hit(left + close.X, top + close.Y, close.Width, close.Height, () =>
        {
            trade.Cancel();
            Render();
        }, _overlay);
        PanelGfx.Image(context.Texture, context.Frame("close"), 0f, 0f, close.Width, close.Height, closeButton);

        // 底部那枚「购买／出售」：可一次买多件的进数量框，其余直接确认。
        var offset = panel.Menu.Offsets[1];
        var action = PanelGfx.Hit(left + panel.Menu.X + offset, top + panel.Menu.Y, panel.Menu.ButtonWidth,
            panel.Menu.ButtonHeight, () =>
            {
                trade.BeginTrade();
                Render();
            }, _overlay);
        TextButton(context, action, buying ? "购买" : "出售", panel.Menu.ButtonWidth, panel.Menu.ButtonHeight);
    }

    private void BodyText(ShopPanelContext context, string bbcode, DescriptionPanelLayout panel,
        float left, float top)
    {
        if (bbcode.Length == 0) return;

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

    // ── 弹层：数量框与确认框 ──────────────────────────────────────────────

    private void DrawModal(ShopPanelContext context, ShopTrade trade)
    {
        var instance = trade.Instance;
        if (instance is null)
        {
            trade.Cancel();
            return;
        }

        var buying = trade.Kind == TradeKind.Buy;
        var verb = buying ? "购买" : "出售";
        var item = context.Items.Get(instance.ItemId);

        if (trade.Step == TradeStep.Notice)
        {
            // 不可出售：只有一行提示，确定居中。
            DrawBox(context, ["此物品无法出售"], () =>
            {
                trade.Cancel();
                Render();
            }, cancel: false);
            return;
        }

        var total = trade.Total();

        if (trade.Step == TradeStep.Quantity)
        {
            DrawQuantity(context, trade, total, item?.Icon);
            return;
        }

        var insufficient = trade.Insufficient();
        var lines = new List<string?>
        {
            $"确定{verb} {item?.Name ?? instance.ItemId}{(trade.Quantity > 1 ? $" × {trade.Quantity}" : string.Empty)}？",
            trade.Error ?? (insufficient ? "金币不足" : null),
        };

        DrawBox(context, lines, () =>
        {
            // 成功时会话通知已经重画过；只有失败需要本地重画来显示错误。
            if (trade.Confirm() is not null) Render();
            else
            {
                context.Changed?.Invoke();
                Render();
            }
        }, total: total, disabled: insufficient);
    }

    /// <summary>
    /// 数量框：框内先铺黑底，计数区左边是物品图标、右边是数量，下方是带文本底板的金额，
    /// 底部两枚按钮确定在左、取消在右。
    /// </summary>
    private void DrawQuantity(ShopPanelContext context, ShopTrade trade, int total, string? icon)
    {
        var box = TradeLayouts.Quantity;
        var modal = NewModal(box.Width, box.Height);
        PanelGfx.PopupPanel(context.Texture, context.Frame, box.Width, box.Height, modal);

        PanelGfx.Image(context.Texture, icon, box.Icon.X, box.Icon.Y, box.Icon.Size, box.Icon.Size, modal);

        var maximum = trade.Maximum();
        var minus = PanelGfx.Hit(box.Field.X + box.Step.Left, box.Field.Y, box.Step.Width, box.Step.Height,
            () =>
            {
                trade.Adjust(-1);
                Render();
            }, modal, trade.Quantity <= 1);
        PanelGfx.Image(context.Texture, context.Asset("count-left"), 0f, 0f, box.Step.Width,
            box.Step.Height, minus);

        var plus = PanelGfx.Hit(box.Field.X + box.Step.Right, box.Field.Y, box.Step.Width, box.Step.Height,
            () =>
            {
                trade.Adjust(1);
                Render();
            }, modal, trade.Quantity >= maximum);
        PanelGfx.Image(context.Texture, context.Asset("count-right"), 0f, 0f, box.Step.Width, box.Step.Height,
            plus);

        PanelGfx.Text(trade.Quantity.ToString(), box.Count.X, box.Count.Y, 30, new Color(box.CountColor), modal);

        PanelGfx.TextPlate(context.Texture, context.Asset, box.TextPlate.X, box.TextPlate.Y, box.TextPlate.Width,
            modal);
        MoneyRow(context, modal, total, box.Money.X, box.Money.Y);

        var confirm = PanelGfx.Hit(box.Button.Left, box.Button.Y, box.Button.Width, box.Button.Height, () =>
        {
            trade.ToConfirm();
            Render();
        }, modal);
        TextButton(context, confirm, "确定", box.Button.Width, box.Button.Height);

        var cancel = PanelGfx.Hit(box.Button.Right, box.Button.Y, box.Button.Width, box.Button.Height, () =>
        {
            trade.Cancel();
            Render();
        }, modal);
        TextButton(context, cancel, "取消", box.Button.Width, box.Button.Height);
    }

    /// <summary>
    /// 确认框：与原版一样只有文字、金额和按钮——框内铺黑底，金额带文本底板，
    /// 有取消时两枚并排（确定在左、取消在右），没有取消时确定居中。高度按内容算。
    /// </summary>
    private void DrawBox(ShopPanelContext context, IEnumerable<string?> lines, Action confirm,
        int total = 0, bool disabled = false, bool cancel = true)
    {
        var shown = lines.Where(line => !string.IsNullOrEmpty(line)).Select(line => line!).ToList();
        var box = TradeLayouts.Message(shown.Count, total > 0);
        var modal = NewModal(box.Width, box.Height);
        PanelGfx.PopupPanel(context.Texture, context.Frame, box.Width, box.Height, modal);

        for (var index = 0; index < shown.Count; index += 1)
        {
            var value = shown[index];
            var question = value.Contains('？');
            // 纵向原点取顶边：布局里的 text.y 是问题行的上沿，与黑底的上边同一行。
            var label = new Label
            {
                Text = value,
                Position = new Vector2(box.Text.X - 205f, box.Text.Y + index * box.TextStep),
                Size = new Vector2(410f, (question ? 26 : 22) + 6f),
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", question ? 26 : 22);
            label.AddThemeColorOverride("font_color", question ? Gold : Notice);
            modal.AddChild(label);
        }

        if (total > 0)
        {
            PanelGfx.TextPlate(context.Texture, context.Asset, box.TextPlate.X, box.TextPlate.Y,
                box.TextPlate.Width, modal);
            MoneyRow(context, modal, total, box.Money.X, box.Money.Y);
        }

        if (cancel)
        {
            var no = PanelGfx.Hit(box.Button.Right, box.Button.Y, box.Button.Width, box.Button.Height, () =>
            {
                _trade?.Cancel();
                Render();
            }, modal);
            TextButton(context, no, "取消", box.Button.Width, box.Button.Height);
        }

        var x = cancel ? box.Button.Left : (box.Width - box.Button.Width) / 2f;
        var yes = PanelGfx.Hit(x, box.Button.Y, box.Button.Width, box.Button.Height, confirm, modal, disabled);
        TextButton(context, yes, "确定", box.Button.Width, box.Button.Height);
    }

    /// <summary>弹层画布：按内容尺寸在整块设计画布上居中（原版 <c>centerModal</c> 对齐 surface）。</summary>
    private Control NewModal(float width, float height)
    {
        var modal = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2((DesignWidth - width) / 2f, (DesignHeight - height) / 2f),
        };
        _canvas.AddChild(modal);
        _modal = modal;
        return modal;
    }

    // ── 小工具 ────────────────────────────────────────────────────────────

    /// <summary>滚动区：不画滚动条（原版也没有，靠滚轮与拖动），返回滚动区与它的内容容器。</summary>
    private (ScrollContainer Scroll, Control Content) NewScroll(UiRect rect, float contentHeight, Control parent)
    {
        var scroll = new ScrollContainer
        {
            Position = new Vector2(rect.X, rect.Y),
            Size = new Vector2(rect.Width, rect.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        parent.AddChild(scroll);

        var list = new Control
        {
            CustomMinimumSize = new Vector2(rect.Width, contentHeight),
            Size = new Vector2(rect.Width, contentHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);
        return (scroll, list);
    }

    /// <summary>金额排版：先画币再画数字，单位间距 103，数字左对齐于币右侧 44、下移 6、白色。</summary>
    private static void MoneyRow(ShopPanelContext context, Control parent, int amount, float x, float y)
    {
        var money = ItemLayout.Money;
        var value = MoneyDisplay.SplitMoney(amount);
        var units = new (string Key, int Amount)[]
            { ("gold", value.Gold), ("silver", value.Silver), ("copper", value.Copper) };

        for (var index = 0; index < units.Length; index += 1)
        {
            var left = x + index * money.Stride;
            PanelGfx.Image(context.Texture, context.Asset(units[index].Key), left, y, money.CoinWidth,
                money.CoinHeight, parent);
            PanelGfx.Text(units[index].Amount.ToString(), left + money.DigitX, y + money.DigitY, 21, White,
                parent);
        }
    }

    /// <summary>文字按钮：三段式按钮皮 + 居中的金色字（原版 <c>v.button(label, …)</c> 的默认画法）。</summary>
    private void TextButton(ShopPanelContext context, Button button, string label, float width, float height)
    {
        PanelGfx.ButtonSkin(context.Texture, width, height, button);
        PanelGfx.CenteredAt(label, width / 2f, height / 2f, width - 12f,
            (int)Math.Min(22f, height * .42f), Gold, button);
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
