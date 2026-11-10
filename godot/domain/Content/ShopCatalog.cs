using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 商店内容，对应 <c>public/content/shops.json</c> 与参照原型 <c>domain/shop.ts</c> 的 <c>ShopCatalog</c>。
///
/// 十八家店共用一张表：货架规则、品级与稀有度权重、按图定级的随机池、以及 662 条装备模板。
/// 模板的 <c>variants</c> 就是装备档位（十五档），商店按档报价、按档给词条数。
/// </summary>
public sealed class ShopCatalog
{
    [JsonPropertyName("shops")] public Dictionary<string, ShopDefinition> Shops { get; init; } = new();

    /// <summary>神灯商人（按主角等级开货）。</summary>
    [JsonPropertyName("lampShop")] public string LampShop { get; init; } = string.Empty;

    [JsonPropertyName("categories")] public Dictionary<string, ShopCategory> Categories { get; init; } = new();

    [JsonPropertyName("assets")] public Dictionary<string, string> Assets { get; init; } = new();

    /// <summary>地图 id 到随机池等级的映射：黑市按地图而不是按主角等级开货。</summary>
    [JsonPropertyName("mapShopLevels")] public Dictionary<string, int> MapShopLevels { get; init; } = new();

    [JsonPropertyName("profiles")] public Dictionary<string, ShopProfile> Profiles { get; init; } = new();

    /// <summary>装备模板。<c>Dictionary</c> 的枚举顺序就是 JSON 键序——随机货架取前 64 条，顺序参与结果。</summary>
    [JsonPropertyName("equipment")] public Dictionary<string, ShopEquipmentTemplate> Equipment { get; init; } = new();

    [JsonPropertyName("grades")] public ShopGrade[] Grades { get; init; } = [];

    [JsonPropertyName("rarityWeights")] public ShopRarityWeights RarityWeights { get; init; } = new();

    /// <summary>
    /// 解析并校验商店表。逐条对应原版 <c>parseShops</c>：十八家店、神灯商人在册、
    /// 十五档品质、价格倍率 1～300、分类与分类图存在、装备模板齐十五档与 128 级隐匿报价。
    /// </summary>
    public static ShopCatalog Parse(JsonElement value, CharacterStatsCatalog? stats = null)
    {
        var catalog = value.Deserialize<ShopCatalog>() ?? throw new InvalidOperationException("商店表无效");

        if (catalog.Shops.Count != 18) throw new InvalidOperationException("需要 18 个商店 NPC");
        if (!catalog.Shops.ContainsKey(catalog.LampShop)) throw new InvalidOperationException("缺少神灯商人");
        if (catalog.Grades.Length != 15 ||
            catalog.RarityWeights.Ordinary.Length != 5 || catalog.RarityWeights.Rare.Length != 5)
            throw new InvalidOperationException("品质规则不完整");

        foreach (var (id, shop) in catalog.Shops)
        {
            if (shop.PriceRatePercent is <= 0 or > 300) throw new InvalidOperationException($"{id}：商人价格倍率无效");

            foreach (var category in shop.Categories)
            {
                if (!catalog.Categories.ContainsKey(category) ||
                    !catalog.Assets.ContainsKey(category) ||
                    !catalog.Assets.ContainsKey($"{category}-selected"))
                    throw new InvalidOperationException($"{id}：分类或分类图片不存在");
            }

            foreach (var rule in shop.StockRules)
            {
                if (rule.Kind == ShopStockRule.KindLevelRange && rule.MinimumLevel > rule.MaximumLevel)
                    throw new InvalidOperationException($"{id}：等级范围无效");
                if (rule.Kind == ShopStockRule.KindRandomStock &&
                    (rule.Profile is null || !catalog.Profiles.ContainsKey(rule.Profile)))
                    throw new InvalidOperationException($"{id}：随机商品规则不存在");
            }
        }

        foreach (var (id, equipment) in catalog.Equipment)
        {
            equipment.Variants ??= DeriveVariants(id, stats);
            if (equipment.Variants.Length != 15 || equipment.DefaultGrade >= 15 ||
                equipment.ConcealedPrices.Length != 128)
                throw new InvalidOperationException($"{id}：装备品质或报价不完整");
        }

        foreach (var profile in catalog.Profiles.Values)
        {
            if (profile.UniqueChanceByLevel.Length != 128)
                throw new InvalidOperationException("珍稀物品概率不完整");

            foreach (var category in ShopProfile.RequiredPools)
                if (!profile.Pools.ContainsKey(category))
                    throw new InvalidOperationException("随机物品池缺失");

            foreach (var pool in profile.Pools.Values)
                if (pool.Sum(entry => entry.Weight) > 10000)
                    throw new InvalidOperationException("权重超过概率基数");
        }

        foreach (var key in new[] { "slot", "selection", "gold", "silver", "copper", "merchant-title" })
            if (!catalog.Assets.ContainsKey(key)) throw new InvalidOperationException($"缺少素材 {key}");

        return catalog;
    }

    /// <summary>生产内容包把模板拆到独立文件时，档位从角色数值表派生（原版 <c>parseShopEquipment</c>）。</summary>
    private static ShopGradeVariant[] DeriveVariants(string id, CharacterStatsCatalog? stats)
    {
        var variants = stats?.Equipment.GetValueOrDefault(id)?.GradeVariants;
        if (variants is null || variants.Length != 15)
            throw new InvalidOperationException($"{id}：装备品级需要 character-stats 派生");

        return variants.Select(variant => new ShopGradeVariant
        {
            Attack = variant.Attack,
            Defense = variant.Defense,
            GradeName = variant.Name,
            OptionCount = variant.OptionCount,
            SocketLimit = variant.SocketLimit,
        }).ToArray();
    }
}

/// <summary>一家店。<see cref="Categories"/> 非空表示这是「分类货架」，否则按固定商品与随机规则开。 </summary>
public sealed class ShopDefinition
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>价格倍率，百分比。珍品店 200、黑点奸商 300。</summary>
    [JsonPropertyName("priceRatePercent")] public int PriceRatePercent { get; init; } = 100;

    [JsonPropertyName("fixedStock")] public string[] FixedStock { get; init; } = [];

    [JsonPropertyName("categories")] public string[] Categories { get; init; } = [];

    [JsonPropertyName("stockRules")] public ShopStockRule[] StockRules { get; init; } = [];
}

/// <summary>
/// 一条上货规则。原版是三种互斥形状的联合类型，这里用可空字段收在一起，
/// 由 <see cref="Kind"/> 区分；只有对应种类会用到的字段才有值。
/// </summary>
public sealed class ShopStockRule
{
    public const string KindLevelRange = "level-range";
    public const string KindRandomStock = "random-stock";
    public const string KindRareEquipment = "rare-equipment";

    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    // level-range：按物品种类铺一整段等级。
    [JsonPropertyName("minimumLevel")] public int MinimumLevel { get; init; }

    [JsonPropertyName("maximumLevel")] public int MaximumLevel { get; init; }

    [JsonPropertyName("category")] public string? Category { get; init; }

    // random-stock 与 rare-equipment：掷几次。
    [JsonPropertyName("attempts")] public int Attempts { get; init; }

    // random-stock：等级半径与随机池。
    [JsonPropertyName("levelRadius")] public int LevelRadius { get; init; }

    [JsonPropertyName("profile")] public string? Profile { get; init; }

    public bool IsLevelRange => Kind == KindLevelRange;
    public bool IsRandomStock => Kind == KindRandomStock;
    public bool IsRareEquipment => Kind == KindRareEquipment;
}

/// <summary>商品分类：分类页签的名字与贴图组（武器／防具）。</summary>
public sealed class ShopCategory
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("group")] public string Group { get; init; } = "weapons";
}

/// <summary>随机池里的一项：直接给物品，或按等级给不同的物品。</summary>
public sealed class WeightedItem
{
    [JsonPropertyName("weight")] public int Weight { get; init; }

    [JsonPropertyName("item")] public string? Item { get; init; }

    [JsonPropertyName("tiers")] public ShopTier[]? Tiers { get; init; }
}

/// <summary>分档物品：到了某个等级就换成另一件（低级药水 → 高级药水）。</summary>
public sealed class ShopTier
{
    [JsonPropertyName("item")] public string? Item { get; init; }

    [JsonPropertyName("level")] public int Level { get; init; }
}

/// <summary>一套随机池：六个类别各自的物品池、命中概率（万分比）与珍稀概率曲线。</summary>
public sealed class ShopProfile
{
    /// <summary>原版 <c>randomOffer</c> 的固定尝试顺序，顺序会改变掷骰次数。</summary>
    public static readonly string[] PoolCategories =
        ["generic", "equipment", "consumable", "upgrade", "crafting", "misc"];

    /// <summary>除 <c>equipment</c> 外的五个池都必须存在；装备走模板表，不从池里抽。</summary>
    public static readonly string[] RequiredPools = ["generic", "consumable", "upgrade", "crafting", "misc"];

    [JsonPropertyName("pools")] public Dictionary<string, WeightedItem[]> Pools { get; init; } = new();

    [JsonPropertyName("chances")] public Dictionary<string, int> Chances { get; init; } = new();

    /// <summary>按等级逐步升高的珍稀装备概率，索引即等级（0～127）。</summary>
    [JsonPropertyName("uniqueChanceByLevel")] public int[] UniqueChanceByLevel { get; init; } = [];
}

/// <summary>装备模板：档位、掉落等级、随机组，以及 128 级的隐匿报价（不问价就看不见价格）。</summary>
public sealed class ShopEquipmentTemplate
{
    [JsonPropertyName("defaultGrade")] public int DefaultGrade { get; init; }

    [JsonPropertyName("randomGrade")] public bool RandomGrade { get; init; }

    [JsonPropertyName("dropLevel")] public int DropLevel { get; init; }

    /// <summary><c>weapon</c> / <c>armor</c> / <c>accessory</c> / <c>none</c>。</summary>
    [JsonPropertyName("randomGroup")] public string RandomGroup { get; init; } = "none";

    [JsonPropertyName("randomListed")] public bool RandomListed { get; init; }

    [JsonPropertyName("uniqueListed")] public bool UniqueListed { get; init; }

    [JsonPropertyName("variants")] public ShopGradeVariant[]? Variants { get; set; }

    [JsonPropertyName("concealedPrices")] public int[] ConcealedPrices { get; init; } = [];
}

/// <summary>一档装备。<c>gradeName</c> 是前缀，例如「锐利的」。</summary>
public sealed class ShopGradeVariant
{
    [JsonPropertyName("attack")] public int Attack { get; init; }

    [JsonPropertyName("defense")] public int Defense { get; init; }

    [JsonPropertyName("gradeName")] public string GradeName { get; init; } = string.Empty;

    [JsonPropertyName("optionCount")] public int OptionCount { get; init; }

    [JsonPropertyName("socketLimit")] public int SocketLimit { get; init; }
}

/// <summary>一档品质：稀有度与档内权重。<c>ArmorName</c> 是防具上的叫法。</summary>
public sealed class ShopGrade
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("armorName")] public string? ArmorName { get; init; }

    [JsonPropertyName("rarity")] public int Rarity { get; init; }

    [JsonPropertyName("weight")] public int Weight { get; init; }
}

/// <summary>两层抽样用的稀有度权重：普通货架与珍品货架各一套。</summary>
public sealed class ShopRarityWeights
{
    [JsonPropertyName("ordinary")] public int[] Ordinary { get; init; } = [];

    [JsonPropertyName("rare")] public int[] Rare { get; init; } = [];
}
