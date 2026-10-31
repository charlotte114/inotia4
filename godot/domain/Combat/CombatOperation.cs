namespace InotiaStory.Domain.Combat;

/// <summary>
/// 一条数值运算。原版所有加成都是「对某个数做一次确定运算」，
/// 顺序和取整方式都是规则的一部分——所以这里不做归一化，见到什么执行什么。
/// </summary>
public sealed class CombatOperation
{
    [System.Text.Json.Serialization.JsonPropertyName("kind")]
    public string Kind { get; init; } = "keep";

    [System.Text.Json.Serialization.JsonPropertyName("amount")]
    public int Amount { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("factor")]
    public float Factor { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("divisor")]
    public int Divisor { get; init; }

    /// <summary>千分比，例如 250 表示 25%。</summary>
    [System.Text.Json.Serialization.JsonPropertyName("ratePerThousand")]
    public int RatePerThousand { get; init; }

    public static CombatOperation Keep() => new() { Kind = "keep" };
}

public static class CombatOperations
{
    /// <summary>
    /// 整数除法一律向零截断，和原版的整数运算一致。
    /// 用 <see cref="Math.Truncate(double)"/> 而不是默认的浮点除法再取整，
    /// 是为了让负数也按同一规则截断。
    /// </summary>
    public static int Apply(int current, CombatOperation operation) => operation.Kind switch
    {
        "keep" => current,
        "set" => operation.Amount,
        "add" => current + operation.Amount,
        "subtract" => current - operation.Amount,
        "multiply" => (int)Math.Truncate(current * (double)operation.Factor),
        "divide" => operation.Divisor != 0 ? (int)Math.Truncate(current / (double)operation.Divisor) : 0,
        "multiply-thousandth" => (int)Math.Truncate(current * (double)operation.RatePerThousand / 1000),
        "increase-thousandth" => (int)Math.Truncate(current * (1000.0 + operation.RatePerThousand) / 1000),
        "decrease-thousandth" => (int)Math.Truncate(current * (1000.0 - operation.RatePerThousand) / 1000),
        _ => throw new ArgumentOutOfRangeException(nameof(operation), $"未知的运算类型：{operation.Kind}"),
    };

    /// <summary>按顺序叠加同一属性的常驻修正；面板和战斗共用这一份顺序。</summary>
    public static int ApplyModifiers(int baseValue, IEnumerable<(string Attribute, CombatOperation Operation)> modifiers,
        string attribute)
    {
        var value = baseValue;
        foreach (var (name, operation) in modifiers)
        {
            if (name == attribute) value = Apply(value, operation);
        }

        return value;
    }
}

/// <summary>
/// 一条常驻修正：对哪个属性、做什么运算。对应原版 <c>AttributeModifier</c>
/// （<c>src/domain/combat-operation.ts</c>）。被动技能与常驻 Buff 都产出这个形状。
/// </summary>
public sealed class AttributeModifier
{
    [System.Text.Json.Serialization.JsonPropertyName("attribute")]
    public required string Attribute { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("operation")]
    public required CombatOperation Operation { get; init; }

    /// <summary>原版 <c>applyAttributeModifiers</c>：按次序叠加同一属性的修正。</summary>
    public static int Apply(string attribute, int baseValue, IReadOnlyList<AttributeModifier> modifiers)
    {
        var value = baseValue;
        foreach (var modifier in modifiers)
            if (modifier.Attribute == attribute) value = CombatOperations.Apply(value, modifier.Operation);

        return value;
    }
}
