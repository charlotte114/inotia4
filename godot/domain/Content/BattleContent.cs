using System.Text.Json.Serialization;
using InotiaStory.Domain.Combat;

namespace InotiaStory.Domain.Content;

/// <summary>battle.json 里战斗相关的部分。目前只取敌人，技能与普攻表后续再接。</summary>
public sealed class BattleContent
{
    [JsonPropertyName("enemies")] public EnemyDefinition[] Enemies { get; init; } = Array.Empty<EnemyDefinition>();
}

public sealed class EnemyDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>树丛、罐子这类可破坏物没有等级，解析成 <c>null</c>。</summary>
    [JsonPropertyName("level")] public int? Level { get; init; }

    [JsonPropertyName("maxHealth")] public int MaxHealth { get; init; }

    [JsonPropertyName("attributes")] public EnemyAttributes Attributes { get; init; } = new();

    [JsonPropertyName("actor")] public ActorDefinition Actor { get; init; } = new();

    [JsonPropertyName("behavior")] public EnemyBehavior Behavior { get; init; } = new();

    /// <summary>
    /// 转成命中结算用的数值。
    ///
    /// 命中基值与闪避基值在原版来自等级表，敌人内容里只存「加成」，所以这里用一组固定基值
    /// （命中基值 100、闪避基值 50）。等 <c>character-stats</c> 搬过来以后要改成按等级取。
    /// </summary>
    public Fighter ToFighter() => new Fighter
    {
        Level = Level ?? 1,
        PhysicalAttack = Attributes.PhysicalAttack,
        MagicAttack = Attributes.MagicAttack,
        Defense = Attributes.Defense,
        DefenseRate = Attributes.DefenseRate,
        PhysicalResistanceBonus = Attributes.PhysicalResistanceBonus,
        MagicResistance = Attributes.MagicResistance,
        MaxHealth = MaxHealth,
        HitBase = 100,
        HitBonus = Attributes.HitBonus,
        EvasionBase = 50,
        EvasionBonus = Attributes.EvasionBonus,
        CriticalRate = Attributes.CriticalRate,
        CriticalResistance = Attributes.CriticalResistance,
        CriticalDamage = Attributes.CriticalDamage,
        CriticalDamageResistance = Attributes.CriticalDamageResistance,
        WeaponBlock = Attributes.WeaponBlock,
        ShieldBlock = Attributes.ShieldBlock,
    }.Resolved();
}

public sealed class EnemyAttributes
{
    [JsonPropertyName("maxMana")] public int MaxMana { get; init; }

    [JsonPropertyName("physicalAttack")] public int PhysicalAttack { get; init; }

    [JsonPropertyName("magicAttack")] public int MagicAttack { get; init; }

    [JsonPropertyName("defense")] public int Defense { get; init; }

    [JsonPropertyName("defenseRate")] public int DefenseRate { get; init; }

    [JsonPropertyName("physicalResistanceBonus")] public int PhysicalResistanceBonus { get; init; }

    [JsonPropertyName("magicResistance")] public int MagicResistance { get; init; }

    [JsonPropertyName("hitBonus")] public int HitBonus { get; init; }

    [JsonPropertyName("evasionBonus")] public int EvasionBonus { get; init; }

    [JsonPropertyName("criticalRate")] public int CriticalRate { get; init; }

    [JsonPropertyName("criticalResistance")] public int CriticalResistance { get; init; }

    [JsonPropertyName("criticalDamage")] public int CriticalDamage { get; init; }

    [JsonPropertyName("criticalDamageResistance")] public int CriticalDamageResistance { get; init; }

    [JsonPropertyName("weaponBlock")] public int WeaponBlock { get; init; }

    [JsonPropertyName("shieldBlock")] public int ShieldBlock { get; init; }
}

public sealed class EnemyBehavior
{
    [JsonPropertyName("aggression")] public string Aggression { get; init; } = "passive";

    /// <summary>察觉距离，单位是「单位」——1 单位 = 8 像素。</summary>
    [JsonPropertyName("awarenessRangeUnits")] public int AwarenessRangeUnits { get; init; }

    [JsonPropertyName("moveSpeedPxPerSecond")] public float MoveSpeedPxPerSecond { get; init; }

    [JsonPropertyName("canMove")] public bool CanMove { get; init; }
}
