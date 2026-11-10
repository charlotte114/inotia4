using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Character;

/// <summary>
/// 与参照原型 <c>itemRandom</c> 完全一致的确定性随机：FNV-1a 派生种子 + LCG 取值。
///
/// 同一件装备（同职业、同物品、同实例编号）永远掷出同一组词条。
/// 这不是为了「可预测」，而是因为面板每次重算都会重读实例——如果随机源不稳定，
/// 同一件装备的属性会在打开背包前后变来变去。
/// </summary>
public sealed class SeededRandom
{
    private uint _state = 2166136261u;

    public SeededRandom(string identity)
    {
        foreach (var character in identity)
            _state = unchecked((_state ^ (uint)character) * 16777619u);
    }

    /// <summary>闭区间取值，与原版 <c>min + floor(x * (max - min + 1))</c> 同口径。</summary>
    public int Next(int min, int max)
    {
        if (max < min) throw new ArgumentException($"取值区间无效：{min}..{max}");

        _state = unchecked(_state * 1664525u + 1013904223u);
        var unit = _state / 4294967296.0;
        return min + (int)Math.Floor(unit * (max - min + 1));
    }
}

/// <summary>一条已掷定的词条。</summary>
public sealed class Modifier
{
    public required string Stat { get; init; }

    public required int Value { get; init; }
}

/// <summary>强化规则，来自强化卷轴：每级加多少、超过阈值后每级再加多少。</summary>
public sealed class EnhancementRule
{
    [System.Text.Json.Serialization.JsonPropertyName("step")] public int Step { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("threshold")] public int Threshold { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("extra")] public int Extra { get; init; }

    /// <summary>
    /// 「再升一级」判定阈值的加成，只有特级卷轴有（原版 <c>+0x12c</c>，即 300）。
    /// 缺省表示没有这一档加成——原版 <c>bonusChance?:number</c> 的可选性。
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("bonusChance")] public int? BonusChance { get; init; }

    /// <summary>逐字段比较：原版判定「换了一张不同的卷轴」时比的就是这三项。</summary>
    public bool SameNumbers(EnhancementRule other) =>
        Step == other.Step && Threshold == other.Threshold && Extra == other.Extra;

    public EnhancementRule Clone() =>
        new() { Step = Step, Threshold = Threshold, Extra = Extra, BonusChance = BonusChance };
}

/// <summary>一件装备实例掷定后的数值。开局装备与将来的掉落共用这一套。</summary>
public sealed class ItemNumbers
{
    /// <summary>档位覆盖的基础攻击；为 <c>null</c> 时用定义里的值。</summary>
    public int? BaseAttack { get; set; }

    public int? BaseDefense { get; set; }

    /// <summary>品级索引。界面按它显示前缀（生锈的／锐利的……）。</summary>
    public int? Grade { get; set; }

    /// <summary>掷定时选中的品级名。商店按档卖，名称因此随档而变。</summary>
    public string? GradeName { get; set; }

    /// <summary>魔法占比，百分比。武器用它决定魔攻分量（长剑 80%）。</summary>
    public int MagicPercent { get; set; }

    public int Sockets { get; set; }

    public int EnhancementUses { get; set; }

    public EnhancementRule? EnhancementRule { get; set; }

    /// <summary>
    /// 第一张贴上去的强化卷轴。原版用它判「后面贴的必须是同一张（或同级的另一张）」，
    /// 混沌卷轴不写这个字段，也不消耗次数。
    /// </summary>
    public string? EnhancementScroll { get; set; }

    /// <summary>混沌合成写入的属性；净化会把它删掉。对应原版 <c>numbers.chaos</c>。</summary>
    public EquipmentChaos? Chaos { get; set; }

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<Modifier> Modifiers { get; } = [];

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<Modifier> GemModifiers { get; } = [];

    /// <summary>
    /// 完整复制。原版用 <c>structuredClone</c> 复制实例，数值也是独立的一份——
    /// 所以界面拿到的副本改词条不会影响背包里的那一件。
    /// </summary>
    public ItemNumbers Clone()
    {
        var copy = new ItemNumbers
        {
            BaseAttack = BaseAttack,
            BaseDefense = BaseDefense,
            Grade = Grade,
            GradeName = GradeName,
            MagicPercent = MagicPercent,
            Sockets = Sockets,
            EnhancementUses = EnhancementUses,
            EnhancementRule = EnhancementRule?.Clone(),
            EnhancementScroll = EnhancementScroll,
            Chaos = Chaos is null ? null : new EquipmentChaos(Chaos.Tier, Chaos.ValuePercent, Chaos.LevelOffset),
        };
        foreach (var modifier in Modifiers) copy.Modifiers.Add(new Modifier { Stat = modifier.Stat, Value = modifier.Value });
        foreach (var modifier in GemModifiers) copy.GemModifiers.Add(new Modifier { Stat = modifier.Stat, Value = modifier.Value });
        return copy;
    }
}

/// <summary>
/// 背包里的一件具体物品。<see cref="Id"/> 决定随机词条，换一件就是另一组数值。
/// 字段与参照原型 <c>ItemInstance</c> 一一对应。
/// </summary>
public sealed class ItemInstance
{
    public required string Id { get; init; }

    public required string ItemId { get; init; }

    /// <summary>这一格里的数量。不可堆叠物品恒为 1，一件一个实例。</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>强化等级，<c>+0</c> 起。</summary>
    public int Enhancement { get; set; }

    /// <summary>已镶嵌的宝石物品 id。一件装备的孔位与宝石是实例自己的事实。</summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<string> Gems { get; } = [];

    /// <summary>技能书学到的技能；同一物品按技能分成不同实例。</summary>
    public string? Skill { get; set; }

    public ItemNumbers? Numbers { get; set; }

    public ItemInstance Clone() => new()
    {
        Id = Id,
        ItemId = ItemId,
        Quantity = Quantity,
        Enhancement = Enhancement,
        Skill = Skill,
        // 原版一律 structuredClone：数值也是独立一份，界面改副本不会影响背包。
        Numbers = Numbers?.Clone(),
    };

    /// <summary>完整复制，连宝石与词条一起换新容器。存档与界面快照用。</summary>
    public ItemInstance DeepClone()
    {
        var copy = Clone();
        copy.Gems.AddRange(Gems);
        return copy;
    }
}

/// <summary>
/// 掷装备数值。逐条照搬参照原型 <c>rollEquipmentNumbers</c>：
/// 魔法占比掷两次取平均、强化次数掷两次加一、随机词条从池里抽且不重复、开槽先过 80% 再按权重定孔数。
/// 传了 <paramref name="grade"/> 就用档位覆盖攻防、词条数与孔上限。
/// </summary>
public static class EquipmentRoller
{
    /// <summary>没有写默认品级时使用的档位，与原版 <c>DEFAULT_EQUIPMENT_GRADE</c> 一致。</summary>
    public const int DefaultGrade = 2;

    /// <summary>开槽的第一次判定阈值，百分比。</summary>
    private const int SocketChancePercent = 80;

    /// <summary>孔数权重：依次累加决定 1～4 孔。</summary>
    private static readonly int[] SocketWeights = [35, 30, 20, 15];

    public static ItemNumbers Roll(EquipmentNumbers definition, SeededRandom random, bool withSockets = true,
        EquipmentGradeSeed? grade = null) =>
        Roll(definition, random.Next, withSockets, grade);

    /// <summary>同一次掷骰，随机源换成 <c>(min,max) =&gt; int</c>：商店的货架用的是可注入的掷骰器。</summary>
    public static ItemNumbers Roll(EquipmentNumbers definition, Func<int, int, int> random,
        bool withSockets = true, EquipmentGradeSeed? grade = null)
    {
        var numbers = new ItemNumbers
        {
            Grade = grade?.Grade ?? definition.DefaultGrade ?? DefaultGrade,
            GradeName = grade?.GradeName ?? definition.GradeName,
        };

        if (grade is not null)
        {
            numbers.BaseAttack = grade.Attack;
            numbers.BaseDefense = grade.Defense;
        }

        numbers.MagicPercent = TruncAverage(definition.MagicPercent, random);
        numbers.EnhancementUses = definition.FixedEnhancementUses
                                  ?? random(definition.EnhancementUses[0], definition.EnhancementUses[1])
                                  + random(definition.EnhancementUses[0], definition.EnhancementUses[1]) + 1;

        foreach (var range in definition.FixedOptions) numbers.Modifiers.Add(RollModifier(range, random));

        // 随机词条不重复：抽中一条就从池子里删掉。
        var pool = new List<ModifierRange>(definition.RandomOptions);
        var optionCount = grade?.OptionCount ?? definition.OptionCount;
        for (var index = 0; index < optionCount && pool.Count > 0; index++)
        {
            var picked = pool[random(0, pool.Count - 1)];
            pool.Remove(picked);
            numbers.Modifiers.Add(RollModifier(picked, random));
        }

        if (!withSockets || random(0, 99) >= SocketChancePercent) return numbers;

        var roll = random(0, 99);
        var threshold = 0;
        var socketLimit = grade?.SocketLimit ?? definition.SocketLimit;
        for (var sockets = 0; sockets < socketLimit; sockets++)
        {
            if (sockets >= SocketWeights.Length) break;
            threshold += SocketWeights[sockets];
            if (roll >= threshold) continue;
            numbers.Sockets = sockets + 1;
            break;
        }

        return numbers;
    }

    /// <summary>
    /// 造一件实例。身份串沿用原版格式：<c>battle:职业:物品:实例编号</c>。
    /// </summary>
    public static ItemInstance Create(
        CharacterStatsCatalog stats, string classId, string itemId, int index, bool withSockets = true)
    {
        var instance = new ItemInstance
        {
            Id = $"{classId}#{itemId}#{index}",
            ItemId = itemId,
        };

        instance.Numbers = Roll(
            stats.GetEquipment(itemId),
            new SeededRandom($"battle:{classId}:{itemId}:{instance.Id}"),
            withSockets);

        return instance;
    }

    private static Modifier RollModifier(ModifierRange range, Func<int, int, int> random) =>
        new() { Stat = range.Stat, Value = random(range.Min, range.Max) };

    private static int TruncAverage(int[] range, Func<int, int, int> random)
    {
        if (range.Length < 2) return range.Length == 1 ? range[0] : 0;
        return (random(range[0], range[1]) + random(range[0], range[1])) / 2;
    }
}

/// <summary>档位播种：选中的品级与它带来的攻防、词条数、孔上限。</summary>
public record EquipmentGradeSeed(
    int Grade, string GradeName, int Attack, int Defense, int OptionCount, int SocketLimit);

/// <summary>装备提供的三项基础值。攻击只从主手计入，防御所有槽位都算。</summary>
public readonly record struct EquipmentPower(int Attack, int MagicAttack, int Defense);

public static class EquipmentPowerCalculator
{
    /// <summary>
    /// 算一件装备的攻击／魔攻／防御。强化加成来自卷轴规则，没卷轴时恒为 0——
    /// 这一点和原版一致：装备不是凭空 <c>+10</c>，要先有强化用的卷轴。
    /// 混沌合成过的装备再乘一次数值百分比，攻击保底 1。
    /// </summary>
    public static EquipmentPower Power(EquipmentNumbers definition, ItemInstance entry)
    {
        var rule = entry.Numbers?.EnhancementRule;
        var bonus = rule is null
            ? 0
            : entry.Enhancement * rule.Step + Math.Max(0, entry.Enhancement - rule.Threshold + 1) * rule.Extra;

        var baseAttack = entry.Numbers?.BaseAttack ?? definition.Attack;
        var baseDefense = entry.Numbers?.BaseDefense ?? definition.Defense;

        var chaos = entry.Numbers?.Chaos;
        var rate = chaos?.ValuePercent ?? 100;

        var attack = baseAttack != 0
            ? chaos is not null
                ? Math.Max(1, (int)Math.Truncate((baseAttack + bonus) * (double)rate / 100))
                : baseAttack + bonus
            : 0;
        var magicPercent = entry.Numbers?.MagicPercent ?? 0;
        var defense = baseDefense != 0 ? (int)Math.Truncate((baseDefense + bonus) * (double)rate / 100) : 0;

        return new EquipmentPower(attack, (int)Math.Truncate(attack * (double)magicPercent / 100), defense);
    }
}
