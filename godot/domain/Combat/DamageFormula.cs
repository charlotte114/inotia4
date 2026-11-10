using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Combat;

/// <summary>角色的五维：力量、敏捷、体力、智力、精力。</summary>
public sealed class PrimaryAttributes
{
    public int Strength { get; init; }

    public int Dexterity { get; init; }

    public int Vitality { get; init; }

    public int Intelligence { get; init; }

    public int Mentality { get; init; }

    /// <summary>按内容里的字段名取值；权重表用的是同样的英文名。</summary>
    public int Get(string name) => name switch
    {
        "strength" => Strength,
        "dexterity" => Dexterity,
        "vitality" => Vitality,
        "intelligence" => Intelligence,
        "mentality" => Mentality,
        _ => 0,
    };
}

/// <summary>
/// 一条伤害公式的某一级：固定加值 + 一次运算。
/// 等级超出范围时取最近的一级（原版就是钳在两端）。
/// </summary>
public sealed class DamageRank
{
    [JsonPropertyName("fixedAddition")] public int FixedAddition { get; init; }

    [JsonPropertyName("operation")] public CombatOperationJson Operation { get; init; } = new();

    public CombatOperation ToOperation() => Operation.ToOperation();
}

/// <summary>
/// 内容里 <c>operation</c> 的原样形状：<c>{"kind":"increase-thousandth","ratePerThousand":250}</c>。
/// 字段可选，按 <see cref="Kind"/> 取用对应的那个。
/// </summary>
public sealed class CombatOperationJson
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = "keep";

    [JsonPropertyName("amount")] public int Amount { get; init; }

    [JsonPropertyName("factor")] public float Factor { get; init; }

    [JsonPropertyName("divisor")] public int Divisor { get; init; }

    [JsonPropertyName("ratePerThousand")] public int RatePerThousand { get; init; }

    public CombatOperation ToOperation() => new()
    {
        Kind = Kind,
        Amount = Amount,
        Factor = Factor,
        Divisor = Divisor,
        RatePerThousand = RatePerThousand,
    };
}

/// <summary>
/// 一个可计算的伤害单元（技能或普攻的一条伤害定义）。
/// <see cref="Source"/> 决定基础值取哪一项，其余靠权重和运算修正。
/// </summary>
public sealed class NumericUnit : ICombatUnit
{
    [JsonPropertyName("effect")] public string Effect { get; init; } = "";

    [JsonPropertyName("source")] public string Source { get; init; } = "none";

    [JsonPropertyName("attributeWeights")] public Dictionary<string, int> AttributeWeights { get; init; } = new();

    [JsonPropertyName("ranks")] public DamageRank[] Ranks { get; init; } = Array.Empty<DamageRank>();

    /// <summary>召唤物的私有命令动作：五维与原魔攻读主人，命中归属仍是召唤物自己。</summary>
    [JsonPropertyName("ownerValues")] public bool? OwnerValues { get; init; }

    /// <summary>只对自伤单元有意义：扣完血之后再给施法者自己叠一层这份已学被动。</summary>
    [JsonPropertyName("alsoAppliesLearnedBuff")] public string? AlsoAppliesLearnedBuff { get; init; }
}

/// <summary>准备阶段的产物：公式已经解析成一次可复用的计算。</summary>
public sealed record PreparedDamage(string Source, int WeightedAddition, int FixedAddition, CombatOperation Operation);

/// <summary>
/// 伤害公式。逐条对应参照原型 <c>action-damage.ts</c> 与 <c>combat-damage-source.ts</c>。
///
/// 分两步是刻意的：技能可能在多个目标上复用同一条公式，但基础值来自不同的施法者属性，
/// 所以先「准备」出与施法者无关的部分，再逐目标「结算」。
/// </summary>
public static class DamageFormula
{
    private static readonly string[] PrimaryNames = ["strength", "dexterity", "vitality", "intelligence", "mentality"];

    /// <summary>普通物理伤害：物攻先合并各种物理增幅，再取整。</summary>
    public static int PhysicalNormalDamage(int physicalAttack, int physicalDamageRate, int stealthDamageRate) =>
        (int)Math.Truncate(physicalAttack * (1000.0 + physicalDamageRate + stealthDamageRate) / 1000);

    public static int MagicNormalDamage(int magicAttack, int magicDamageRate) =>
        (int)Math.Truncate(magicAttack * (1000.0 + magicDamageRate) / 1000);

    /// <summary>技能基础值取物理、魔法两条候选中较大的一个。</summary>
    public static int BestNormalDamage(int physicalAttack, int physicalDamageRate, int stealthDamageRate,
        int magicAttack, int magicDamageRate) =>
        Math.Max(
            PhysicalNormalDamage(physicalAttack, physicalDamageRate, stealthDamageRate),
            MagicNormalDamage(magicAttack, magicDamageRate));

    /// <summary>
    /// 按职业取普攻基数：术士与牧师走魔法，其余走物理（原版 <c>normalDamageForClass</c>）。
    /// </summary>
    public static int NormalDamageForClass(int physicalAttack, int physicalDamageRate, int stealthDamageRate,
        int magicAttack, int magicDamageRate, string? classId) =>
        classId is "warlock" or "priest"
            ? MagicNormalDamage(magicAttack, magicDamageRate)
            : PhysicalNormalDamage(physicalAttack, physicalDamageRate, stealthDamageRate);

    /// <summary>按等级取公式、算五维贡献。等级越界时钳到最近的一级。</summary>
    public static PreparedDamage? Prepare(NumericUnit unit, int rank, PrimaryAttributes attributes)
    {
        if (unit.Ranks.Length == 0) return null;

        var index = Math.Clamp(rank - 1, 0, unit.Ranks.Length - 1);
        var formula = unit.Ranks[index];

        var weightedSum = 0;
        foreach (var name in PrimaryNames)
            weightedSum += unit.AttributeWeights.GetValueOrDefault(name, 0) * attributes.Get(name);

        return new PreparedDamage(
            unit.Source,
            (int)Math.Truncate(weightedSum / 10.0),
            // 治疗不吃固定加值：原版的治疗量完全由权重和运算决定。
            unit.Effect == "heal" ? 0 : formula.FixedAddition,
            formula.ToOperation());
    }

    /// <summary>把准备好的公式套到某个基础值上。</summary>
    public static int Resolve(PreparedDamage prepared, int sourceValue)
    {
        var baseValue = prepared.Source == "none" ? 0 : sourceValue;
        return CombatOperations.Apply(baseValue + prepared.WeightedAddition + prepared.FixedAddition, prepared.Operation);
    }
}
