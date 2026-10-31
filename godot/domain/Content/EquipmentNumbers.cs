using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 单件装备的数值定义，对应 <c>character-stats.json</c> 的 <c>equipment[id]</c>。
/// 与 <c>items.json</c> 分开存放：前者是「数值」，后者是「身份与可装备性」。
///
/// 档位变体（<c>gradeVariants</c>）按原版 15 档解析：攻击／防御随品级变化，
/// 词条数与孔上限也随品级变化。掉落与商店都从这里取档。
/// </summary>
public sealed record EquipmentNumbers
{
    [JsonPropertyName("attack")] public int Attack { get; init; }

    [JsonPropertyName("defense")] public int Defense { get; init; }

    /// <summary>不带档位前缀时的名称；商店模板会把它换成选中档的名字。</summary>
    [JsonPropertyName("gradeName")] public string GradeName { get; init; } = string.Empty;

    /// <summary>默认品级索引。<c>null</c> 时按 <see cref="EquipmentRoller.DefaultGrade"/>（2）。</summary>
    [JsonPropertyName("defaultGrade")] public int? DefaultGrade { get; init; }

    [JsonPropertyName("defaultRarity")] public int? DefaultRarity { get; init; }

    /// <summary>十五档的攻防与词条／孔上限，索引即品级。</summary>
    [JsonPropertyName("gradeVariants")] public EquipmentGradeVariant[] GradeVariants { get; init; } = [];

    [JsonPropertyName("magicPercent")] public int[] MagicPercent { get; init; } = [];

    /// <summary>暴击率加成，千分比。</summary>
    [JsonPropertyName("criticalRate")] public int CriticalRate { get; init; }

    /// <summary>命中加成，千分比。可以是负数。</summary>
    [JsonPropertyName("hitBonus")] public int HitBonus { get; init; }

    [JsonPropertyName("magicAttackRate")] public int MagicAttackRate { get; init; }

    /// <summary>盾挡，千分比。只有副手真的是盾时才计入面板。</summary>
    [JsonPropertyName("shieldBlock")] public int ShieldBlock { get; init; }

    /// <summary>必定出现的词条。</summary>
    [JsonPropertyName("fixedOptions")] public ModifierRange[] FixedOptions { get; init; } = [];

    /// <summary>随机词条池，按 <see cref="OptionCount"/> 抽取、不重复。</summary>
    [JsonPropertyName("randomOptions")] public ModifierRange[] RandomOptions { get; init; } = [];

    [JsonPropertyName("optionCount")] public int OptionCount { get; init; }

    [JsonPropertyName("socketLimit")] public int SocketLimit { get; init; }

    /// <summary>强化次数固定值；为 <c>null</c> 时才按 <see cref="EnhancementUses"/> 掷骰。</summary>
    [JsonPropertyName("fixedEnhancementUses")] public int? FixedEnhancementUses { get; init; }

    [JsonPropertyName("enhancementUses")] public int[] EnhancementUses { get; init; } = [];
}

/// <summary>一条词条的取值区间。<c>stat</c> 用内容里的英文键名。</summary>
public sealed class ModifierRange
{
    [JsonPropertyName("stat")] public string Stat { get; init; } = string.Empty;

    [JsonPropertyName("min")] public int Min { get; init; }

    [JsonPropertyName("max")] public int Max { get; init; }
}

/// <summary>
/// 一档装备。对应原版 <c>EquipmentGradeVariant</c>：档位既改攻防，也改词条条数与孔上限。
/// </summary>
public sealed class EquipmentGradeVariant
{
    [JsonPropertyName("attack")] public int Attack { get; init; }

    [JsonPropertyName("defense")] public int Defense { get; init; }

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("rarity")] public int Rarity { get; init; }

    [JsonPropertyName("optionCount")] public int OptionCount { get; init; }

    [JsonPropertyName("socketLimit")] public int SocketLimit { get; init; }
}
