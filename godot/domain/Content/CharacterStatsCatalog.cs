using System.Text.Json.Serialization;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Combat;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 角色数值表，对应 <c>public/content/character-stats.json</c> 里用到的部分。
/// 装备、宝石、强化规则等还没搬，字段先留着位置。
/// </summary>
public sealed class CharacterStatsCatalog
{
    [JsonPropertyName("maxLevel")] public int MaxLevel { get; init; } = 105;

    [JsonPropertyName("statPointsPerLevel")] public int StatPointsPerLevel { get; init; } = 3;

    [JsonPropertyName("skillPointsPerLevel")] public int SkillPointsPerLevel { get; init; } = 1;

    /// <summary>升到下一级所需经验，索引 0 表示 1 级到 2 级；满级那一项是 <c>null</c>。</summary>
    [JsonPropertyName("experience")] public int?[] Experience { get; init; } = [];

    /// <summary>职业基础五维。</summary>
    [JsonPropertyName("classes")] public Dictionary<string, ClassAttributes> Classes { get; init; } = new();

    /// <summary>按物品 id 索引的装备数值表。</summary>
    [JsonPropertyName("equipment")] public Dictionary<string, EquipmentNumbers> Equipment { get; init; } = new();

    /// <summary>
    /// 十五档品质：每档的稀有度与档内权重。地面掉落按它抽样，
    /// 商店则直接用档位索引（见 <c>ShopCatalog.Grades</c>，那张表另带防具称呼）。
    /// </summary>
    [JsonPropertyName("grades")] public GradeDefinition[] Grades { get; init; } = [];

    /// <summary>
    /// 词条说明表：词条键 → 中文名与「是不是千分比」。
    /// 说明面板按它把 <c>{stat:'hitBonus',value:35}</c> 写成「命中率: 3.5%」。
    /// </summary>
    [JsonPropertyName("modifiers")] public Dictionary<string, ModifierDescriptor> Modifiers { get; init; } = new();

    /// <summary>
    /// 宝石表：宝石物品 id → 若干组「可选词条」，掷骰时先抽一组、再在组里抽一条。
    /// 对应原版 <c>CharacterStatsCatalog.gems: Record&lt;string, ModifierRange[][]&gt;</c>。
    /// </summary>
    [JsonPropertyName("gems")]
    public Dictionary<string, ModifierRange[][]> Gems { get; init; } = new();

    /// <summary>
    /// 强化卷轴规则：卷轴物品 id → 装备种类（<c>longsword</c> / <c>plate</c> …）→ 每级加值规则。
    /// 原版用它判「这张卷轴能不能贴这件装备」以及每级加多少。
    /// </summary>
    [JsonPropertyName("enchantments")]
    public Dictionary<string, Dictionary<string, EnhancementRule>> Enchantments { get; init; } = new();

    public EquipmentNumbers GetEquipment(string itemId) =>
        Equipment.TryGetValue(itemId, out var numbers)
            ? numbers
            : throw new KeyNotFoundException($"装备数值不存在：{itemId}");

    /// <summary>这张卷轴对这件装备种类有没有规则；没有就是「与一般的强化卷轴不同」。</summary>
    public EnhancementRule? EnhancementRuleFor(string scrollId, string itemKind) =>
        Enchantments.TryGetValue(scrollId, out var kinds) && kinds.TryGetValue(itemKind, out var rule)
            ? rule
            : null;

    /// <summary>升到下一级所需经验；满级返回 <c>null</c>。</summary>
    public int? ExperienceToNext(int level) =>
        level >= 1 && level <= Experience.Length ? Experience[level - 1] : 0;
}

public sealed class ClassAttributes
{
    [JsonPropertyName("strength")] public int Strength { get; init; }

    [JsonPropertyName("dexterity")] public int Dexterity { get; init; }

    [JsonPropertyName("vitality")] public int Vitality { get; init; }

    [JsonPropertyName("intelligence")] public int Intelligence { get; init; }

    [JsonPropertyName("mentality")] public int Mentality { get; init; }

    public PrimaryAttributes ToPrimary() => new()
    {
        Strength = Strength,
        Dexterity = Dexterity,
        Vitality = Vitality,
        Intelligence = Intelligence,
        Mentality = Mentality,
    };
}

/// <summary>一档品质。<see cref="Index"/> 是数组里的位置，也就是档位号。</summary>
public sealed class GradeDefinition
{
    [JsonPropertyName("index")] public int Index { get; init; }

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("rarity")] public int Rarity { get; init; }

    [JsonPropertyName("weight")] public int Weight { get; init; }
}

/// <summary>一条词条的展示口径。<see cref="Percent"/> 为真时按千分比显示成 <c>3.5%</c>。</summary>
public sealed class ModifierDescriptor
{
    [JsonPropertyName("label")] public string Label { get; init; } = string.Empty;

    [JsonPropertyName("percent")] public bool Percent { get; init; }
}
