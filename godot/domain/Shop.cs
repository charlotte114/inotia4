using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain;

/// <summary>
/// 商店的价格口径，对应参照原型 <c>domain/shop.ts</c> 的 <c>itemValue</c> / <c>saleValue</c>。
///
/// 装备的价值按「掷定后的攻防」算，不是按定义里的基础值——同一件装备洗出好词条就更值钱，
/// 这也是商店报价与说明面板必须共用同一份数值的原因。
/// </summary>
public static class ShopValues
{
    /// <summary>向下取整并夹到 0，与原版 <c>whole</c> 一致。</summary>
    public static int Whole(double value) => Math.Max(0, (int)Math.Truncate(value));

    /// <summary>
    /// 一件物品值多少钱。<paramref name="instance"/> 决定词条数与实际攻防；
    /// 不给实例时按模板的满词条数估价（商店进货报费用得上）。
    /// </summary>
    public static int ItemValue(ItemCatalog items, CharacterStatsCatalog stats, string id, ItemInstance? instance = null)
    {
        if (!items.Items.TryGetValue(id, out var item)) throw new InvalidOperationException("物品不存在");
        if (item.Equipment is null) return item.BasePrice;

        var source = stats.Equipment.TryGetValue(id, out var found)
            ? found
            : throw new InvalidOperationException("装备数值不存在");

        var entry = instance ?? new ItemInstance { Id = "quote", ItemId = id };
        var power = EquipmentPowerCalculator.Power(source, entry);
        var level = item.Level;
        var kind = item.PriceKind ?? (source.Attack != 0 ? "weapon" : source.Defense != 0 ? "armor" : "accessory");
        var options = instance?.Numbers?.Modifiers.Count ?? (source.OptionCount + source.FixedOptions.Length);

        var value = kind switch
        {
            "weapon" => Whole(power.Attack * (level + 140) / 10.0),
            "armor" => Whole(power.Defense * (level + 140) / 50.0),
            _ => Whole((level + 5) * (level + 140 + options * 50) / 40.0),
        };

        return item.PricePremium ? value * 8 + 30000 : value;
    }

    /// <summary>回收价：约两成，零价物品仍是零。</summary>
    public static int SaleValue(int value) => value == 0 ? 0 : (int)Math.Floor(value * 2 / 11.0) + 1;
}

/// <summary>货架上的一件商品。限购商品卖掉后货位留着，界面按位置显示。</summary>
public sealed class ShopOffer
{
    public required string Id { get; init; }

    public required ItemInstance Instance { get; init; }

    /// <summary>限量（掷出来的货／装备）只能买一件；常驻堆叠商品可以买一组。</summary>
    public required bool Limited { get; init; }

    /// <summary>隐匿报价：不点开问价就看不到价格（珍品店与黑市）。</summary>
    public required bool Concealed { get; init; }

    public bool Sold { get; set; }

    public ShopOffer DeepClone() => new()
    {
        Id = Id,
        Instance = Instance.DeepClone(),
        Limited = Limited,
        Concealed = Concealed,
        Sold = Sold,
    };
}

/// <summary>存档里的一次商店访问：哪张图的货、掷到第几个编号。</summary>
public sealed class ShopVisitsState
{
    public string? MapId { get; init; } = null;

    /// <summary>原版是 <c>entries()</c> 数组对（<c>[shopId, offers]</c>）；KeyValuePair 序列化成同形状。</summary>
    public List<KeyValuePair<string, List<ShopOffer>>> Stock { get; init; } = [];
}

/// <summary>
/// 限定库存：换图之前，十八家店共用十六个货位。
/// 对应参照原型 <c>ShopVisits</c>——先进店的先占位，后来者能开几个算几个。
/// </summary>
public sealed class ShopVisits
{
    /// <summary>整张地图的限定货位总数。</summary>
    private const int Capacity = 16;

    public string? MapId { get; private set; }

    private readonly Dictionary<string, List<ShopOffer>> _stock = new();
    private int _serial;

    public ShopVisitsState CaptureState() => new()
    {
        MapId = MapId,
        Stock = _stock.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Select(offer => offer.DeepClone()).ToList())).ToList(),
    };

    public void RestoreState(ShopVisitsState state)
    {
        MapId = state.MapId;
        _stock.Clear();
        foreach (var (shopId, offers) in state.Stock)
            _stock[shopId] = offers.Select(offer => offer.DeepClone()).ToList();
    }

    /// <summary>换图即清空：上一张图的限定货不会跟进下一张图。</summary>
    public void EnterMap(string map)
    {
        if (map == MapId) return;
        _stock.Clear();
        MapId = map;
    }

    /// <summary>商品实例的身份串。<c>merchandise-</c> 前缀让存档里能分清货架来源。</summary>
    public string Identity() => $"merchandise-{++_serial}";

    /// <summary>
    /// 开店取货位。第一次进这家店才上货，<paramref name="create"/> 拿到的是剩余货位数；
    /// 之后再进同一家店拿到的是同一批货（已经卖掉的位置也还在）。
    /// </summary>
    public List<ShopOffer> Open(string id, Func<int, List<ShopOffer>> create)
    {
        if (_stock.TryGetValue(id, out var offers)) return offers;

        var occupied = _stock.Values.Sum(entries => entries.Count);
        offers = create(Math.Max(0, Capacity - occupied));
        _stock[id] = offers;
        return offers;
    }
}

/// <summary>
/// 一个柜台。对应参照原型 <c>Storefront</c>：构造函数里就把货上齐，
/// 分类店按分类重铺，其余按固定商品 + 随机规则铺，最后只留四十八个货位、界面显示前十六个。
/// </summary>
public sealed class Storefront
{
    private readonly ShopCatalog _catalog;
    private readonly ItemCatalog _items;
    private readonly CharacterStatsCatalog _stats;
    private readonly Session _session;
    private readonly Func<double> _random;
    private List<ShopOffer> _stock = [];

    public ShopDefinition Shop { get; }

    /// <summary>当前分类页；分类店才有值。</summary>
    public string? Category { get; private set; }

    public Storefront(ShopCatalog catalog, ItemCatalog items, CharacterStatsCatalog stats, Session session,
        string shopId, string mapId, Func<double>? random = null)
    {
        if (!catalog.Shops.TryGetValue(shopId, out var shop)) throw new InvalidOperationException("商店不存在");

        Shop = shop;
        _catalog = catalog;
        _items = items;
        _stats = stats;
        _session = session;
        _random = random ?? Random.Shared.NextDouble;

        var map = !string.IsNullOrEmpty(mapId) ? mapId
            : !string.IsNullOrEmpty(session.Shops.MapId) ? session.Shops.MapId!
            : session.StartMap;
        session.Shops.EnterMap(map);

        if (shop.Categories.Length > 0)
        {
            SelectCategory(shop.Categories[0]);
            return;
        }

        _stock = shop.FixedStock
            .Where(id => items.Items.TryGetValue(id, out var item) && !item.IsPickup)
            .Select(id => CreateOffer(id, false))
            .ToList();

        var rules = shop.StockRules.Where(rule => !rule.IsLevelRange).ToList();
        if (rules.Count > 0)
            _stock.AddRange(session.Shops.Open(shopId, capacity =>
            {
                var offers = new List<ShopOffer>();
                foreach (var rule in rules)
                {
                    var range = rule.IsRareEquipment ? RareRange() : default;
                    for (var attempt = 0; attempt < rule.Attempts && offers.Count < capacity; attempt++)
                    {
                        var offer = rule.IsRareEquipment ? RareOffer(range) : RandomOffer(rule);
                        if (offer is not null) offers.Add(offer);
                    }
                }

                return offers;
            }));

        _stock = _stock.Take(48).ToList();
    }

    /// <summary>卖掉的位置留在原处；界面只显示前十六格。</summary>
    public IReadOnlyList<ShopOffer> Offers => _stock.Take(16).ToList();

    /// <summary>说明面板要按同一份装备数值算攻击／防御，报价与详情因此不会各算一套。</summary>
    public CharacterStatsCatalog CharacterStats => _stats;

    /// <summary>按 id 取物品定义。界面问「这件能不能叠加」时用它，别自己再查一遍目录。</summary>
    public ItemDefinition? Item(string id) => _items.Items.GetValueOrDefault(id);

    /// <summary>切分类页：整段等级区间按物品 id 顺序铺，满四十八格为止。</summary>
    public void SelectCategory(string category)
    {
        if (Array.IndexOf(Shop.Categories, category) < 0) throw new InvalidOperationException("商品分类不存在");
        if (Category == category) return;

        Category = category;
        _stock = [];

        foreach (var rule in Shop.StockRules)
        {
            if (!rule.IsLevelRange) continue;

            foreach (var (id, item) in _items.Items)
            {
                if (item.Kind == category && item.StoreListed && item.Level >= rule.MinimumLevel &&
                    item.Level <= rule.MaximumLevel)
                    _stock.Add(CreateOffer(id, false));

                if (_stock.Count >= 48) break;
            }
        }
    }

    private int Roll(int min, int max)
    {
        var value = _random();
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value >= 1)
            throw new InvalidOperationException("随机结果无效");

        return min + (int)Math.Floor(value * (max - min + 1));
    }

    /// <summary>按权重抽一个下标；权重全零时返回 -1。</summary>
    private int Weighted(IReadOnlyList<int> weights, int? total = null)
    {
        var sum = total ?? weights.Sum();
        if (sum == 0) return -1;

        var draw = Roll(0, sum - 1);
        for (var index = 0; index < weights.Count; index++)
        {
            draw -= weights[index];
            if (draw < 0) return index;
        }

        return -1;
    }

    private int Grade(string mode)
    {
        var rarity = Weighted(mode == "rare" ? _catalog.RarityWeights.Rare : _catalog.RarityWeights.Ordinary);
        return Weighted(_catalog.Grades.Select(grade => grade.Rarity == rarity ? grade.Weight : 0).ToArray());
    }

    /// <summary>
    /// 上架一件商品。装备要按档掷数值：档位同时改攻防、词条数与孔上限，
    /// 所以先把选中档写进 definition（<c>defaultGrade</c>），再掷骰，最后把攻防写回实例。
    /// </summary>
    private ShopOffer CreateOffer(string item, bool limited, int? grade = null, bool concealed = false,
        bool withSockets = true)
    {
        var id = _session.Shops.Identity();
        var instance = new ItemInstance { Id = id, ItemId = item };

        if (_catalog.Equipment.TryGetValue(item, out var template))
        {
            var selectedGrade = grade ?? (limited && template.RandomGrade ? Grade("ordinary") : template.DefaultGrade);
            var variant = template.Variants![selectedGrade];

            // 选中的品级要写进 definition 本身：商店模板的变体只带 gradeName，不带 defaultGrade，
            // 而 Roll 是按 defaultGrade 写实例品级的。不写的话它会用主模板的原生品级，
            // 然后这里再覆盖一次——品级因此有两个写入点，改一处不影响另一处，也没有报错。
            var definition = _stats.GetEquipment(item) with
            {
                Attack = variant.Attack,
                Defense = variant.Defense,
                GradeName = variant.GradeName,
                DefaultGrade = selectedGrade,
                OptionCount = limited ? variant.OptionCount : 0,
                SocketLimit = variant.SocketLimit,
            };

            var numbers = EquipmentRoller.Roll(definition, (min, max) => Roll(min, max), limited && withSockets);
            numbers.BaseAttack = variant.Attack;
            numbers.BaseDefense = variant.Defense;
            instance.Numbers = numbers;
        }
        else
        {
            // 宝石之类「带实例状态」的商品，和地面掉落走同一个初始化器。
            var prepared = _session.Bag?.PrepareDrop(item);
            if (prepared?.Numbers is not null) instance.Numbers = prepared.Numbers;
        }

        return new ShopOffer { Id = id, Instance = instance, Limited = limited, Concealed = concealed };
    }

    /// <summary>随机装备：七成防具、两成武器、一成饰品，按掉落等级落在区间内，只看前 64 条。</summary>
    private ShopOffer? EquipmentOffer(int minimum, int maximum, int? grade = null, bool concealed = false)
    {
        var draw = Roll(0, 99);
        var group = draw < 20 ? "weapon" : draw < 70 ? "armor" : "accessory";
        var candidates = _catalog.Equipment
            .Where(pair => pair.Value.RandomListed && pair.Value.RandomGroup == group &&
                           pair.Value.DropLevel >= minimum && pair.Value.DropLevel <= maximum)
            .Select(pair => pair.Key)
            .Take(64)
            .ToList();

        if (candidates.Count == 0) return null;
        return CreateOffer(candidates[Roll(0, candidates.Count - 1)], true, grade, concealed);
    }

    /// <summary>珍稀装备固定第 10 档，且不开孔（原版自定义装备的孔要靠镶嵌卷轴）。</summary>
    private ShopOffer? UniqueOffer(int level, bool concealed = false)
    {
        var candidates = _catalog.Equipment
            .Where(pair => pair.Value.UniqueListed && _items.Items[pair.Key].Level <= level)
            .Select(pair => pair.Key)
            .ToList();

        if (candidates.Count == 0) return null;
        return CreateOffer(candidates[Roll(0, candidates.Count - 1)], true, 10, concealed, false);
    }

    /// <summary>珍品区间：两次掷骰取平均，往下偏五级再放宽两级。</summary>
    private (int Minimum, int Maximum) RareRange()
    {
        var level = _session.PlayerLevel;
        var lower = Math.Max(level, 6) - 5;
        var average = (Roll(lower, level + 5) + Roll(lower, level + 5)) / 2;
        var minimum = Math.Max(average, 6) - 5;
        return (minimum, Math.Max(average + 2, minimum));
    }

    private ShopOffer? RareOffer((int Minimum, int Maximum) range)
    {
        var grade = Grade("rare");
        return grade == 10 ? UniqueOffer(range.Maximum, true) : EquipmentOffer(range.Minimum, range.Maximum, grade, true);
    }

    /// <summary>
    /// 随机货架：按 <c>generic → equipment → consumable → upgrade → crafting → misc</c> 的顺序
    /// 逐类掷概率，命中就在该类池子里抽；最后再掷一次珍稀装备。
    /// </summary>
    private ShopOffer? RandomOffer(ShopStockRule rule)
    {
        var profile = _catalog.Profiles[rule.Profile!];
        var level = rule.Profile == "lamp"
            ? _session.PlayerLevel
            : _catalog.MapShopLevels.GetValueOrDefault(_session.Shops.MapId ?? string.Empty);

        var minimum = Math.Max(1, level - rule.LevelRadius);
        var maximum = level + rule.LevelRadius;

        foreach (var category in ShopProfile.PoolCategories)
        {
            if (Roll(0, 9999) >= profile.Chances.GetValueOrDefault(category)) continue;

            for (var attempt = 0; attempt < 100; attempt++)
            {
                if (category == "equipment")
                {
                    var offer = EquipmentOffer(minimum, maximum);
                    if (offer is not null) return offer;
                    continue;
                }

                var pool = profile.Pools[category];
                var index = Weighted(pool.Select(entry => entry.Weight).ToArray(), 10000);
                var choice = index >= 0 && index < pool.Length ? pool[index] : null;
                var id = choice?.Tiers is not null
                    ? choice.Tiers.FirstOrDefault(tier => tier.Level <= level)?.Item
                    : choice?.Item;
                if (id is not null && _items.Items.TryGetValue(id, out var definition) && !definition.IsPickup)
                    return CreateOffer(id, true);
            }
        }

        if (Roll(0, 9999) < profile.UniqueChanceByLevel[Math.Min(127, level)]) return UniqueOffer(level);
        return null;
    }

    private ShopOffer Offer(string id) =>
        Offers.FirstOrDefault(offer => offer.Id == id) is { Sold: false } offer
            ? offer
            : throw new InvalidOperationException("这件商品已不在货架上");

    /// <summary>问价。隐匿商品按等级表直接报，看得见的商品按估价 × 店家倍率。</summary>
    public int BuyPrice(string id)
    {
        var offer = Offer(id);
        var price = offer.Concealed
            ? _catalog.Equipment[offer.Instance.ItemId].ConcealedPrices[Math.Min(127, _session.PlayerLevel)]
            : ShopValues.Whole(ShopValues.ItemValue(_items, _stats, offer.Instance.ItemId, offer.Instance) *
                               (double)Shop.PriceRatePercent / 100);

        var discount = _session.GroupModifiers().GetValueOrDefault("buy-discount");
        return price - ShopValues.Whole(price * (double)discount / 1000);
    }

    public int SellPrice(ItemInstance entry)
    {
        if (!_items.Items.TryGetValue(entry.ItemId, out var item) || item.Category == "quest" || !item.Sellable)
            return 0;

        var price = ShopValues.SaleValue(ShopValues.ItemValue(_items, _stats, entry.ItemId, entry));
        var bonus = _session.GroupModifiers().GetValueOrDefault("sell-price");
        return price + ShopValues.Whole(price * (double)bonus / 1000);
    }

    /// <summary>
    /// 买。限购商品一次只能买一件；常驻堆叠商品最多一组九十九。
    /// 先入包再扣钱——入包失败就不该扣钱，而扣钱本身不会失败。
    /// </summary>
    public int Buy(string id, int quantity)
    {
        var offer = Offer(id);
        var item = _items.Get(offer.Instance.ItemId);
        var maximum = !offer.Limited && item.Stackable ? 99 : 1;
        if (quantity < 1 || quantity > maximum) throw new InvalidOperationException("购买数量无效");

        var total = (long)BuyPrice(id) * quantity;
        if (total < 1 || total > int.MaxValue) throw new InvalidOperationException("商品价格无效");
        if (_session.Money < total) throw new InvalidOperationException("金币不足");

        var bag = RequireBag();
        for (var index = 0; index < quantity; index++) bag.ReceiveDrop(offer.Instance);
        if (offer.Limited) offer.Sold = true;

        _session.SpendMoney((int)total);
        return (int)total;
    }

    /// <summary>卖。穿在身上的东西不能卖，得先卸下来。</summary>
    public int Sell(string entryId, int quantity)
    {
        var bag = RequireBag();
        var entry = bag.Get(entryId);
        if (entry is null || !bag.Entries.Any(item => item.Id == entryId))
            throw new InvalidOperationException("请先卸下装备，或重新选择物品");
        if (quantity < 1 || quantity > entry.Quantity) throw new InvalidOperationException("出售数量无效");

        var total = (long)SellPrice(entry) * quantity;
        if (total < 1 || _session.Money + total > int.MaxValue) throw new InvalidOperationException("此物品无法出售");

        bag.Take(entryId, quantity, false);
        _session.GainMoney((int)total);
        return (int)total;
    }

    private Character.Bag RequireBag() =>
        _session.Bag ?? throw new InvalidOperationException("会话没有背包，无法交易");
}
