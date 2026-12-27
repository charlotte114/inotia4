using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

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
    public string? Asset(string key) => Catalog.Assets.GetValueOrDefault(key);

    public string? Frame(string key) => Panels.Asset(key);
}

public partial class ShopPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private static readonly Color White = new("#ffffff");

    private static readonly Color AreaColor = new(ShopLayouts.AreaColor);

    private static readonly Color Notice = new("#e9a08a");

    private ShopPanelContext? _context;
    private ShopTrade? _trade;

    private Control? _modal;

    /// <summary>一键出售弹层停在哪一步：先选品质，再出确认；确认后回到品质页并刷新账单。</summary>
    private BulkStep _bulk;

    /// <summary>一键出售的装备评分上限：0 普通、1 优良、2 高级、3 珍稀。</summary>
    private int _bulkRating;

    /// <summary>「仅出售装备」打开后，排除消耗品和材料。</summary>
    private bool _bulkEquippedOnly;

    /// <summary>一键出售完成后的反馈行，品质页顶部显示一次，再点任意按钮就清掉。</summary>
    private string? _bulkNote;

    /// <summary>出售失败时将反馈行改为警示色。</summary>
    private bool _bulkNoteIsError;

    private enum BulkStep
    {
        Off,
        Choose,
        Confirm,
    }

    private Control _canvas = null!;
    private Control _content = null!;
    private Control _overlay = null!;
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
        DesignStage.Center(_canvas);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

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

    public string? DebugShopName => _context?.Store.Shop.Name ?? null;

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
        _bulk = BulkStep.Off;
        ClearBulkNote();
    }

    public void Escape()
    {
        if (_bulk != BulkStep.Off)
        {
            _bulk = _bulk == BulkStep.Confirm ? BulkStep.Choose : BulkStep.Off;
            ClearBulkNote();
            if (_bulk == BulkStep.Choose && _context is { } context) DrawBulk(context);
            else ClearModal();
            return;
        }

        if (_trade is { Active: true })
        {
            _trade.Cancel();
            Render();
            return;
        }

        Close();
    }

    public bool DebugTrade(TradeStep step, TradeKind kind = TradeKind.Buy)
    {
        if (_trade is null) return false;
        var ok = _trade.DebugTrade(step, kind);
        if (ok) Render();
        return ok;
    }

    /// <summary>
    /// 自检入口：直接摆出一键出售弹层（品质页）。
    /// 只给调试场景用，走的是与点「一键出售」按钮同一条路。
    /// </summary>
    public bool DebugBulk()
    {
        if (_context is null || _overlay.FindChild("BulkSell", true, false) is not Button button) return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    /// <summary>自检入口：按下品质页里指定的品质按钮（走真实按钮信号）。</summary>
    public bool DebugChooseBulkRating(int rating) => PressBulkButton($"BulkRating{rating}");

    /// <summary>自检入口：从筛选进入核对清单。</summary>
    public bool DebugOpenBulkConfirm() => PressBulkButton("BulkOpenConfirm");

    public int DebugBulkRating => _bulkRating;

    public bool DebugBulkChoiceDrawn =>
        _modal is not null && _modal.FindChild("BulkRating0", true, false) is Button;

    private bool PressBulkButton(string name)
    {
        if (_modal?.FindChild(name, true, false) is not Button { Disabled: false } button) return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    public void Render()
    {
        if (_context is not { } context || _trade is not { } trade) return;

        PanelGfx.Clear(_content);
        PanelGfx.Clear(_overlay);
        ClearModal();

        var classified = context.Store.Shop.Categories.Length > 0;
        var layout = ShopLayouts.Create(classified);

        var showingDetails = _bulk == BulkStep.Off && trade.Step == TradeStep.Description;
        DrawFrames(context, layout, classified, showingDetails && trade.Kind == TradeKind.Sell);
        DrawShelf(context, layout, trade);
        DrawBag(context, layout, trade);
        DrawSideButtons(context, layout);
        if (showingDetails) DrawDescription(context, layout, trade);
        DrawMoney(context, layout);
        DrawBulkButton(context, layout);

        if (_bulk != BulkStep.Off) DrawBulk(context);
        else if (trade.Active && trade.Step != TradeStep.Description) DrawModal(context, trade);
    }

    private void DrawFrames(ShopPanelContext context, ShopLayout layout, bool classified, bool selling)
    {
        PanelGfx.Border(context.Texture, context.Frame,
            layout.LeftFrame.X, layout.LeftFrame.Y, layout.LeftFrame.Width, layout.LeftFrame.Height, _content);
        PanelGfx.Border(context.Texture, context.Frame,
            layout.BagFrame.X, layout.BagFrame.Y, layout.BagFrame.Width, layout.BagFrame.Height, _content);

        var title = layout.Title;
        // 出售详情会盖住左栏，店名随标题框一起上移，让开物品名称与关闭按钮。
        var titleY = selling ? layout.LeftFrame.Y - title.Height : title.Y;
        PanelGfx.Image(context.Texture, context.Asset("merchant-title"), title.X, titleY, title.Width,
            title.Height, _content);
        PanelGfx.CenteredAt(context.Store.Shop.Name, layout.TitleName.X, layout.TitleName.Y + (titleY - title.Y), 230f, 26,
            AreaColor, _content);

        if (!classified) return;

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

    private void DrawShelf(ShopPanelContext context, ShopLayout layout, ShopTrade trade)
    {
        var slot = layout.Slot;
        var offers = context.Store.Offers;

        for (var index = 0; index < ShopLayouts.ShelfSlots; index += 1)
        {
            var x = layout.Shelf.X + index % 4 * slot.Stride;
            var y = layout.Shelf.Y + index / 4 * slot.Stride;
            var offer = index < offers.Count ? offers[index] : null;
            PanelGfx.ItemSlot(context.Texture, context.Asset("slot"), x, y, slot.Size, slot.Size, _content,
                empty: offer is null || offer.Sold);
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
            PanelGfx.ItemSlot(context.Texture, context.Asset("slot"), x, y, slot.Size, slot.Size, list, empty: index >= entries.Count);

            if (index >= entries.Count) continue;

            var entry = entries[index];
            var item = context.Items.Items.GetValueOrDefault(entry.ItemId);
            var button = PanelGfx.Hit(x, y, slot.Size, slot.Size, () =>
            {
                if (trade.Select(TradeKind.Sell, entry.Id)) Render();
            }, list);

            PanelGfx.Image(context.Texture, item?.Icon, slot.Icon.X, slot.Icon.Y, slot.Icon.Size,
                slot.Icon.Size, button);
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

            if (entry.Locked)
                PanelGfx.Text(item?.Equipment is null ? "锁" : "★", slot.Icon.X, slot.Icon.Y - 4f, 18,
                    item?.Equipment is null ? Notice : GameTheme.PrimaryText, button);
        }

        scroll.ScrollVertical = _bagOffset;
        scroll.GetVScrollBar().ValueChanged += value => _bagOffset = (int)value;
    }

    private void DrawMoney(ShopPanelContext context, ShopLayout layout)
    {
        var money = layout.Money;
        PanelGfx.TextPlate(context.Texture, context.Asset, money.Plate.X, money.Plate.Y, money.Plate.Width,
            _overlay);
        MoneyRow(context, _overlay, context.Session.Money, money.X, money.Y, money.Stride);
    }

    /// <summary>
    /// 背包栏右侧那 6 个按钮，与背包页是同一列、同一套画法。它们切换背包分类，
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
                side.Width - 6f, BagLayouts.SideFilterTextSize, GameTheme.PrimaryText, button);
        }

        if (_filter == filters[0])
            PanelGfx.Image(context.Texture, context.Frame("column-cap-top"), side.X - 19f, side.Y - 12f, 21f,
                34f, _content);
        if (_filter == filters[^1])
            PanelGfx.Image(context.Texture, context.Frame("column-cap-bottom"), side.X - 19f,
                side.Y + side.Offsets[^1] + 38f, 21f, 34f, _content);
    }

    /// <summary>
    /// 「一键出售」按钮与品质弹层。品质沿用说明面板标题的稀有度配色；
    /// 打开「仅出售装备」后，消耗品与材料都保留。
    /// </summary>
    private void DrawBulkButton(ShopPanelContext context, ShopLayout layout)
    {
        var bulk = layout.Bulk;
        var button = PanelGfx.Hit(bulk.X, bulk.Y, bulk.Width, bulk.Height, OpenBulk, _overlay,
            hitRadius: bulk.Width / 2f);
        button.Name = "BulkSell";
        PanelGfx.RoundIcon(context.Texture, context.Frame("bulk-sell"), button);
        button.TooltipText = "一键出售（选择品质后确认）";
    }

    private void OpenBulk()
    {
        _trade?.Cancel();
        ClearBulkNote();
        _bulk = BulkStep.Choose;
        Render();
    }

    /// <summary>清掉上次的反馈行与它的成功／失败标记。</summary>
    private void ClearBulkNote()
    {
        _bulkNote = null;
        _bulkNoteIsError = false;
    }

    private static readonly Color[] RatingColors = [White, new("#75d9ff"), new("#ffe600"), new("#d799ff")];

    // 筛选和确认共用同一块皮面。纹理固定在弹窗坐标上，缩放时跟着原有的金框走。
    private const string BulkBackdropShader = """
        shader_type canvas_item;
        uniform vec2 panel_size;
        uniform float footer_y;

        void fragment() {
            vec2 p = UV * panel_size;
            vec2 edge = min(p, panel_size - p);
            float inset = min(min(edge.x, edge.y), (edge.x + edge.y - 12.0) * 0.7071);
            float grain = fract(52.982 * fract(dot(floor(p), vec2(0.06711, 0.00584)))) - 0.5;
            float light = (1.0 - smoothstep(0.0, 0.36, UV.y)) * (1.0 - abs(UV.x - 0.5));
            float foot = smoothstep(footer_y - 2.0, footer_y + 3.0, p.y);
            vec3 leather = vec3(0.058, 0.055, 0.051) + grain * 0.019;
            leather += vec3(0.18, 0.15, 0.112) * (light + 0.30 * foot);
            leather *= 0.34 + 0.66 * smoothstep(1.0, 35.0, inset);

            // 内圈在四角收成斜切边，底栏中线刻一枚小菱形。
            vec3 brass = vec3(0.76, 0.63, 0.45);
            float rim = 1.0 - smoothstep(0.4, 1.2, abs(inset - 11.0));
            float corner = 1.0 - smoothstep(30.0, 100.0, max(edge.x, edge.y));
            leather = mix(leather, brass, rim * (0.23 + 0.45 * corner));
            vec2 delta = abs(p - vec2(panel_size.x * 0.5, footer_y));
            float line = (1.0 - smoothstep(0.2, 1.3, delta.y)) * smoothstep(8.0, 12.0, delta.x);
            float diamond = 1.0 - smoothstep(0.4, 1.4, abs(delta.x + delta.y - 5.0));
            float rule = line * smoothstep(18.0, 90.0, edge.x) * 0.5 + diamond * 0.86;
            COLOR = vec4(mix(leather, brass, rule), smoothstep(2.0, 5.0, inset));
        }
        """;

    private ShaderMaterial? _bulkBackdrop;

    // 出售弹窗的标题牌沿用皮面和底栏的菱形刻纹，商人店名仍使用原贴图。
    private const string BulkTitleShader = """
        shader_type canvas_item;
        void fragment() {
            vec2 p = (UV - 0.5) * vec2(288.0, 66.0);
            vec2 d = abs(p);
            float inset = min(28.0 - d.y, (134.0 - d.x - d.y * 0.74) * 0.804);
            float grain = fract(52.982 * fract(dot(floor(p), vec2(0.06711, 0.00584)))) - 0.5;
            vec3 face = mix(vec3(0.236, 0.206, 0.17), vec3(0.105, 0.092, 0.085), UV.y);
            face += grain * 0.027 + 0.055 * (1.0 - smoothstep(-3.0, 1.0, p.y));
            vec3 gold = mix(vec3(0.54, 0.4, 0.30), vec3(0.95, 0.82, 0.59), 1.0 - UV.y);
            float bevel = 1.0 - smoothstep(0.65, 1.85, abs(inset - 3.0));
            float trim = 1.0 - smoothstep(0.2, 1.0, abs(inset - 7.0));
            float diamond = abs(d.x - 91.0) + d.y;
            float engraving = 1.0 - smoothstep(0.55, 1.5, abs(diamond - 7.0));
            float line = (1.0 - smoothstep(0.1, 1.0, d.y)) * smoothstep(63.0, 83.0, d.x);
            vec3 base = mix(vec3(0.06, 0.039, 0.025), face, smoothstep(4.0, 10.0, inset));
            float detail = max(engraving, line * smoothstep(6.0, 10.0, diamond)) * smoothstep(6.0, 10.0, inset);
            COLOR = vec4(mix(base, gold, max(bevel, max(trim * 0.42, detail))), smoothstep(0.0, 1.0, inset));
        }
        """;

    private ShaderMaterial? _bulkTitle;

    // 两栏标题和合计沿用商店文字底板的高度，铜色细线和底纹在两端淡出。
    private const string BulkBandShader = """
        shader_type canvas_item;
        void fragment() {
            float fade = smoothstep(0.0, 0.11, min(UV.x, 1.0 - UV.x));
            float rim = 1.0 - smoothstep(0.012, 0.048, min(UV.y, 1.0 - UV.y));
            vec3 bronze = mix(vec3(0.31, 0.26, 0.20), vec3(0.15, 0.13, 0.11), UV.y);
            COLOR = vec4(mix(bronze, vec3(0.76, 0.62, 0.44), rim), fade * 0.80);
        }
        """;

    private ShaderMaterial? _bulkBand;

    private void DrawBulkBand(Control modal, float x, float y, float width)
    {
        _bulkBand ??= new ShaderMaterial { Shader = new Shader { Code = BulkBandShader } };
        modal.AddChild(new ColorRect
        {
            Material = _bulkBand, MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(x, y), Size = new Vector2(width, ItemLayout.Money.PlateOffset.Height),
        });
    }

    private void DrawBulkBackdrop(Control modal, TradeBulkLayout box)
    {
        if (_bulkBackdrop is null)
        {
            _bulkBackdrop = new ShaderMaterial { Shader = new Shader { Code = BulkBackdropShader } };
            _bulkBackdrop.SetShaderParameter("panel_size", modal.Size);
            _bulkBackdrop.SetShaderParameter("footer_y", (box.List.Y + box.List.Height + box.Button.Y) / 2);
        }
        modal.AddChild(new ColorRect
        {
            Name = "BulkBackdrop", Material = _bulkBackdrop, Size = modal.Size, MouseFilter = MouseFilterEnum.Ignore,
        });
        DrawBulkBand(modal, box.Filters.X, box.Filters.Y, box.Filters.Width);
        DrawBulkBand(modal, box.List.X, box.Filters.Y, box.List.Width);
    }

    private static Label BulkText(Control parent, string text, float x, float centerY, float width,
        int size, Color color, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var label = PanelGfx.Text(text, x, centerY - (size + 10) / 2f, size, color, parent);
        label.Size = new Vector2(width, size + 10);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.HorizontalAlignment = align;
        label.ClipText = true;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        return label;
    }

    private void DrawBulk(ShopPanelContext context)
    {
        // 切换筛选和核对清单时，只更换弹窗，保留货架和背包的滚动位置。
        ClearModal();
        var box = TradeLayouts.Bulk;
        var modal = NewModal(box.Width, box.Height);
        modal.Name = "BulkSale";
        modal.Size = new Vector2(box.Width, box.Height);
        // 拦住弹窗外的点击和滚轮，避免隔着账单选中背包格。
        var shade = new ColorRect
        {
            Name = "Shade", Color = new Color(0f, 0f, 0f, .55f), MouseFilter = MouseFilterEnum.Stop,
            MouseForcePassScrollEvents = false,
        };
        modal.AddChild(shade);
        void FitShade()
        {
            shade.Position = -_canvas.Position / _canvas.Scale - modal.Position;
            shade.Size = GetViewportRect().Size / _canvas.Scale;
        }
        FitShade();
        Resized += FitShade;
        shade.TreeExiting += () => Resized -= FitShade;
        PanelGfx.PopupPanel(context.Texture, context.Frame, box.Width, box.Height, modal);
        DrawBulkBackdrop(modal, box);

        var quote = QuoteBulk(context);
        var confirming = _bulk == BulkStep.Confirm;
        var center = box.Width / 2f;
        _bulkTitle ??= new ShaderMaterial { Shader = new Shader { Code = BulkTitleShader } };
        modal.AddChild(new ColorRect
        {
            Name = "BulkTitle", Material = _bulkTitle, MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(center - 144, -25), Size = new Vector2(288, 66),
        });
        PanelGfx.CenteredAt(confirming ? "确认出售" : "一键出售", center, 6, 230, 26, AreaColor, modal);
        var protectedItems = quote.Locked > 0 ? $"已保留 {quote.Locked} 件锁定物品和身上装备" : "已穿戴和已锁定的物品会保留";
        BulkText(modal, _bulkNote ?? protectedItems, box.Filters.X, 56, box.Width - box.Filters.X * 2, 18,
            _bulkNoteIsError ? Notice : GameTheme.SecondaryText, HorizontalAlignment.Center).Name = "BulkStatus";

        var filters = box.Filters;
        var dividerX = (filters.X + filters.Width + box.List.X) / 2f;
        PanelGfx.Image(context.Texture, context.Asset("category-divider"), dividerX - 7, filters.Y, 14, filters.Height, modal);
        BulkText(modal, confirming ? "出售范围" : "装备品质上限", filters.X, filters.Y + 17, filters.Width,
            21, White, HorizontalAlignment.Center);
        if (confirming) DrawBulkReview(modal, quote);
        else DrawBulkFilters(context, modal);
        DrawBulkItems(context, modal, quote);

        var buttons = box.Button;
        var totalY = buttons.Y + buttons.Height / 2;
        var plate = ItemLayout.Money.PlateOffset;
        var priceX = filters.X + 100;
        BulkText(modal, "出售合计", filters.X, totalY, 100, 21, White);
        DrawBulkBand(modal, priceX, totalY - plate.Height / 2, plate.Width);
        MoneyRow(context, modal, (int)Math.Min(quote.Total, int.MaxValue), priceX,
            totalY - ItemLayout.Money.CoinHeight / 2, ItemLayout.Money.Stride);

        var back = PanelGfx.Hit(buttons.Right, buttons.Y, buttons.Width, buttons.Height, Escape, modal);
        back.Name = "BulkBack";
        TextButton(context, back, confirming ? "返回修改" : "取消", buttons.Width, buttons.Height);
        var confirm = PanelGfx.Hit(buttons.Left, buttons.Y, buttons.Width, buttons.Height, () =>
        {
            if (confirming) CompleteBulkSale(context, quote);
            else
            {
                ClearBulkNote();
                _bulk = BulkStep.Confirm;
                DrawBulk(context);
            }
        }, modal, disabled: quote.Count == 0);
        confirm.Name = confirming ? "BulkConfirm" : "BulkOpenConfirm";
        TextButton(context, confirm, confirming ? "确认出售" : "核对清单", buttons.Width, buttons.Height);
        if (confirm.Disabled)
        {
            confirm.Modulate = new Color(1f, 1f, 1f, .45f);
            confirm.MouseDefaultCursorShape = CursorShape.Arrow;
        }
    }

    // 四档共用一张切角铜框。未选中时用文字同色的菱形，选中时在同一位置放商店的勾。
    private const string BulkRatingShader = """
        shader_type canvas_item;
        uniform vec2 button_size;
        uniform bool selected;
        void fragment() {
            vec2 p = (UV - 0.5) * button_size;
            vec2 edge = button_size * 0.5 - abs(p) - vec2(4.0, 3.0);
            float inset = min(min(edge.x, edge.y), (edge.x + edge.y - 10.0) * 0.7071);
            vec3 brass = mix(vec3(0.90, 0.76, 0.53), vec3(0.46, 0.34, 0.25), UV.y);
            vec3 face = mix(vec3(0.22, 0.20, 0.18), vec3(0.085, 0.075, 0.07), UV.y);
            face += 0.045 * (1.0 - smoothstep(-3.0, 0.0, p.y));
            if (selected) {
                face += vec3(0.19, 0.104, 0.023);
                brass *= 1.35;
            }
            float rim = 1.0 - smoothstep(selected ? 0.8 : 0.25, 1.5, abs(inset - 2.5));
            float trim = 1.0 - smoothstep(0.15, 1.0, abs(inset - 5.5));
            vec3 surface = mix(vec3(0.05, 0.035, 0.02), face, smoothstep(3.5, 7.0, inset));
            surface = mix(surface, brass, max(rim, trim * (selected ? 0.55 : 0.22)));
            if (!selected) {
                vec2 gem = p + vec2(36.0, 0.0);
                float dist = abs(gem.x) + abs(gem.y);
                float facet = gem.y < -abs(gem.x) ? 1.3 : (gem.y > abs(gem.x) ? 0.52 : 0.88);
                surface = mix(surface, brass, 1.0 - smoothstep(0.3, 1.25, abs(dist - 11.0)));
                surface = mix(surface, COLOR.rgb * facet, 1.0 - smoothstep(6.5, 8.0, dist));
            }
            COLOR = vec4(surface, smoothstep(0.0, 1.0, inset) * COLOR.a);
        }
        """;

    private ShaderMaterial? _ratingIdle;
    private ShaderMaterial? _ratingSelected;

    private void DrawRatingButton(ShopPanelContext context, Button button, int rating)
    {
        if (_ratingIdle is null || _ratingSelected is null)
        {
            var shader = new Shader { Code = BulkRatingShader };
            _ratingIdle = new ShaderMaterial { Shader = shader };
            _ratingSelected = new ShaderMaterial { Shader = shader };
            _ratingIdle.SetShaderParameter("button_size", button.Size);
            _ratingSelected.SetShaderParameter("button_size", button.Size);
            _ratingSelected.SetShaderParameter("selected", true);
        }

        var selected = _bulkRating == rating;
        var skin = new ColorRect
        {
            Size = button.Size, Color = RatingColors[rating], MouseFilter = MouseFilterEnum.Ignore,
            Material = selected ? _ratingSelected : _ratingIdle,
        };
        button.AddChild(skin);
        button.ButtonDown += () => skin.SelfModulate = new Color(1f, 1f, 1f, .62f);
        button.ButtonUp += () => skin.SelfModulate = White;
        button.MouseExited += () => skin.SelfModulate = White;
        var center = button.Size / 2;
        if (selected)
            PanelGfx.Image(context.Texture, context.Frame("confirm"), center.X - 52, center.Y - 16, 32, 32, button);
        PanelGfx.MenuCaption(ItemRating.LabelOf(rating), center.X + 14, center.Y,
            button.Size.X - 60, 21, RatingColors[rating], button);
    }

    private void DrawBulkFilters(ShopPanelContext context, Control modal)
    {
        var area = TradeLayouts.Bulk.Filters;
        var width = area.Width / 2;
        for (var i = 0; i <= ItemRating.MaxRating; i++)
        {
            var rating = i;
            var choice = PanelGfx.Hit(area.X + i % 2 * width, area.Y + 42 + i / 2 * 64, width, 56, () =>
            {
                _bulkRating = rating;
                ClearBulkNote();
                DrawBulk(context);
            }, modal);
            choice.Name = $"BulkRating{rating}";
            DrawRatingButton(context, choice, rating);
        }
        var scope = _bulkRating switch
        {
            0 => "装备只选普通品质",
            ItemRating.MaxRating => "包含所有品质的装备",
            _ => $"包含{ItemRating.LabelOf(_bulkRating)}及以下品质的装备",
        };
        BulkText(modal, scope, area.X, area.Y + 183, area.Width, 18, GameTheme.SecondaryText, HorizontalAlignment.Center);

        var toggle = PanelGfx.Hit(area.X, area.Y + 220, area.Width, 53, () =>
        {
            _bulkEquippedOnly = !_bulkEquippedOnly;
            ClearBulkNote();
            DrawBulk(context);
        }, modal);
        toggle.Name = "EquipmentOnly";
        BulkText(toggle, "仅出售装备", 12, 26, 130, 21, White);
        var enabled = _bulkEquippedOnly;
        PanelGfx.Image(context.Texture, context.Asset("count-left"), area.Width - 130, 4, 40, 45, toggle);
        PanelGfx.Image(context.Texture, context.Asset("count-right"), area.Width - 44, 4, 40, 45, toggle);
        BulkText(toggle, enabled ? "开" : "关", area.Width - 90, 26, 46, 20, White, HorizontalAlignment.Center);
        BulkText(modal, enabled ? "保留消耗品和材料" : "消耗品和材料也会出售",
            area.X, area.Y + 288, area.Width, 18, enabled ? GameTheme.SecondaryText : Notice, HorizontalAlignment.Center);
    }

    private static void DrawBulkReview(Control modal, Storefront.BulkSale quote)
    {
        var area = TradeLayouts.Bulk.Filters;
        var equipment = quote.Items.Where(item => item.Rating.HasValue).Sum(item => item.Quantity);
        void Summary(string category, int count, float y)
        {
            BulkText(modal, category, area.X, y, 190, 18, White);
            BulkText(modal, $"{count} 件", area.X + 190, y, area.Width - 190, 18, White, HorizontalAlignment.Right);
        }
        Summary("装备", equipment, area.Y + 70);
        Summary("消耗品和材料", quote.Count - equipment, area.Y + 122);
        BulkText(modal, "请核对右侧物品和售价", area.X, area.Y + 191, area.Width, 19, White, HorizontalAlignment.Center);
        BulkText(modal, "确认后将卖出清单内的物品", area.X, area.Y + 230, area.Width, 18, Notice, HorizontalAlignment.Center);
        if (quote.LockedContainsUnsellable)
            BulkText(modal, "锁定物品中含不可出售的物品", area.X, area.Y + 275, area.Width, 16, GameTheme.MutedText, HorizontalAlignment.Center);
    }

    private void DrawBulkItems(ShopPanelContext context, Control modal, Storefront.BulkSale quote)
    {
        var box = TradeLayouts.Bulk;
        var area = box.List;
        var headerY = box.Filters.Y + 17;
        BulkText(modal, "待售物品", area.X + 14, headerY, 112, 21, White);
        BulkText(modal, $"{quote.Items.Count} 种  ·  {quote.Count} 件", area.X + 126, headerY, area.Width - 140, 18,
            White, HorizontalAlignment.Right).Name = "SaleCount";
        if (quote.Count == 0)
        {
            BulkText(modal, quote.EmptyReason ?? "没有可以出售的物品", area.X, area.Y + area.Height / 2,
                area.Width, 18, GameTheme.MutedText, HorizontalAlignment.Center).Name = "EmptySale";
            return;
        }

        var (scroll, rows) = NewScroll(area, box.RowHeight * quote.Items.Count, modal, showBar: true);
        scroll.Name = "SaleItems";
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        var width = rows.CustomMinimumSize.X;
        for (var i = 0; i < quote.Items.Count; i++)
        {
            var line = quote.Items[i];
            var item = context.Items.Get(line.ItemId);
            var y = i * box.RowHeight;
            var color = line.Rating is { } rating ? RatingColors[rating] : White;
            PanelGfx.ItemSlot(context.Texture, context.Asset("slot"), 3, y + 4, 58, 58, rows);
            PanelGfx.Image(context.Texture, item.Icon, 7, y + 8, 50, 50, rows);
            BulkText(rows, item.Name, 74, y + 20, width - 146, 19, color).Name = $"SaleItem{i}";
            BulkText(rows, $"×{line.Quantity}", width - 72, y + 20, 62, 18, White, HorizontalAlignment.Right);
            BulkText(rows, line.Rating is { } grade ? $"{ItemRating.LabelOf(grade)}装备" : item.TypeName,
                74, y + 47, 148, 16, GameTheme.MutedText);
            DrawBulkItemPrice(context, rows, line.Income, width - 10, y + 47);
        }
    }

    private static void DrawBulkItemPrice(ShopPanelContext context, Control parent, long income, float right, float y)
    {
        var value = MoneyDisplay.SplitMoney((int)Math.Min(income, int.MaxValue));
        // 从右往左排，明细只显示非零的币种。
        void Unit(string key, int amount)
        {
            if (amount == 0) return;
            const int size = 27;
            var digits = amount.ToString();
            right -= size + digits.Length * 11;
            PanelGfx.Image(context.Texture, context.Asset(key), right, y - size / 2f, size, size, parent);
            BulkText(parent, digits, right + size, y, digits.Length * 11 + 4, 17, White);
            right -= 8;
        }
        Unit("copper", value.Copper);
        Unit("silver", value.Silver);
        Unit("gold", value.Gold);
    }

    private void CompleteBulkSale(ShopPanelContext context, Storefront.BulkSale quote)
    {
        long earned;
        try
        {
            earned = context.Store.SellBulk(_bulkRating, _bulkEquippedOnly);
        }
        catch (Exception error)
        {
            _bulk = BulkStep.Choose;
            _bulkNote = $"出售失败：{error.Message}";
            _bulkNoteIsError = true;
            Render();
            GD.PushWarning($"一键出售失败：{error.Message}");
            return;
        }

        var value = MoneyDisplay.SplitMoney((int)Math.Min(earned, int.MaxValue));
        _bulkNote = $"已出售 {quote.Count} 件，获得 {value.Gold} 金 {value.Silver} 银 {value.Copper} 铜";
        _bulkNoteIsError = false;
        _bulk = BulkStep.Choose;
        context.Changed?.Invoke();
        Render();
    }

    private Storefront.BulkSale QuoteBulk(ShopPanelContext context) =>
        context.Store.QuoteBulkSale(_bulkRating, _bulkEquippedOnly);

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
        var panel = BagLayouts.DescriptionPanel(buying ? BagLayouts.BagDescriptionWidth : covered.Width);
        if (buying)
        {
            // 购买详情和余额共用右栏，整行保留给钱币和一键出售。
            var menuTop = layout.Bulk.Y - panel.Menu.Height - 6f;
            panel = panel with
            {
                Menu = panel.Menu with { Y = menuTop },
                Scroll = panel.Scroll with { Height = menuTop - panel.Scroll.Y - 8f },
            };
        }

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

        PanelGfx.ItemTitle(body.Title, body.Color is null ? White : new Color(body.Color),
            panel, left, top, _overlay);

        PanelGfx.ItemBody(string.Join("\n", body.Rows.Select(row => BuildBbcode(row).TrimEnd('\n'))
            .Where(text => text.Length > 0)), panel, left, top, _overlay);

        var close = panel.Close;
        var closeButton = PanelGfx.Hit(left + close.X, top + close.Y, close.Width, close.Height, () =>
        {
            trade.Cancel();
            Render();
        }, _overlay);
        PanelGfx.RoundIcon(context.Texture, context.Frame("close"), closeButton);

        var label = buying ? "购买" : "出售";
        var bounds = panel.ActionRow(label)[0];
        var action = PanelGfx.Hit(left + bounds.X, top + bounds.Y, bounds.Width, bounds.Height, () =>
        {
            trade.BeginTrade();
            Render();
        }, _overlay);
        PanelGfx.MenuAction(context.Texture, action, label);
    }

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
            // 不可出售／已锁定：只有一行提示，确定居中。
            DrawBox(context, [trade.NoticeMessage], () =>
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
            if (trade.Confirm() is not null) Render();
            else
            {
                context.Changed?.Invoke();
                Render();
            }
        }, total: total, disabled: insufficient);
    }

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
            var label = new Label
            {
                Text = value,
                Position = new Vector2(box.Text.X - 205f, box.Text.Y + index * box.TextStep),
                Size = new Vector2(410f, (question ? 26 : 22) + 6f),
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", question ? 26 : 22);
            label.AddThemeColorOverride("font_color", question ? GameTheme.PrimaryText : Notice);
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

    private void ClearModal()
    {
        if (_modal is null) return;
        _canvas.RemoveChild(_modal);
        _modal.QueueFree();
        _modal = null;
    }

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

    private (ScrollContainer Scroll, Control Content) NewScroll(UiRect rect, float contentHeight, Control parent, bool showBar = false)
    {
        var scroll = new ScrollContainer
        {
            Position = new Vector2(rect.X, rect.Y),
            Size = new Vector2(rect.Width, rect.Height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = showBar ? ScrollContainer.ScrollMode.Auto : ScrollContainer.ScrollMode.ShowNever,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        parent.AddChild(scroll);

        var width = showBar && contentHeight > rect.Height
            ? rect.Width - scroll.GetVScrollBar().GetCombinedMinimumSize().X - 4 : rect.Width;
        var list = new Control
        {
            CustomMinimumSize = new Vector2(width, contentHeight),
            Size = new Vector2(width, contentHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(list);
        return (scroll, list);
    }

    private static void MoneyRow(ShopPanelContext context, Control parent, int amount, float x, float y,
        float? footerStride = null)
    {
        var money = ItemLayout.Money;
        var value = MoneyDisplay.SplitMoney(amount);
        var units = new (string Key, int Amount)[]
            { ("gold", value.Gold), ("silver", value.Silver), ("copper", value.Copper) };

        // 银、铜各占两位。底栏遇到多位金币时，给每个额外数字让出一个字宽。
        var extra = footerStride.HasValue ? Math.Max(0, value.Gold.ToString().Length - 2) * 12f : 0f;
        var stride = (footerStride ?? money.Stride) - extra / units.Length;
        for (var index = 0; index < units.Length; index += 1)
        {
            var left = x + index * stride + (index == 0 ? 0f : extra);
            PanelGfx.Image(context.Texture, context.Asset(units[index].Key), left, y, money.CoinWidth,
                money.CoinHeight, parent);
            PanelGfx.Text(units[index].Amount.ToString(), left + money.DigitX, y + money.DigitY, 21, White,
                parent);
        }
    }

    private void TextButton(ShopPanelContext context, Button button, string label, float width, float height)
    {
        PanelGfx.ButtonSkin(context.Texture, width, height, button);
        PanelGfx.CenteredAt(label, width / 2f, height / 2f, width - 12f,
            (int)Math.Min(22f, height * .42f), GameTheme.PrimaryText, button);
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
