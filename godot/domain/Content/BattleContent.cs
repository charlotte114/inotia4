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
    /// 转成命中结算用的数值：走 <see cref="EnemyStatsCalculator"/> 的同一套公式
    /// （等级、精英、队伍人数都在那里算），命中／闪避基值也按等级取，不再用固定值。
    /// </summary>
    public Fighter ToFighter(int playerLevel = 1, int partySize = 1, bool elite = false, int? level = null)
    {
        var stats = EnemyStatsCalculator.Calculate(this, new EnemyStatsOptions(
            Level: level, PartySize: partySize, PlayerLevel: playerLevel, Elite: elite));

        // 防御率由 Fighter.Resolved() 统一放大，所以这里给原始防御与防御率，
        // 不能把已经乘过防御率的 EnemyStats.Defense 再填一遍。
        return new Fighter
        {
            Level = stats.Level,
            PhysicalAttack = stats.PhysicalAttack,
            MagicAttack = stats.MagicAttack,
            Defense = Attributes.Defense,
            DefenseRate = Attributes.DefenseRate,
            PhysicalResistanceBonus = Attributes.PhysicalResistanceBonus,
            MagicResistance = stats.MagicResistance,
            MaxHealth = stats.MaxHealth,
            HitBase = stats.HitBase,
            HitBonus = Attributes.HitBonus,
            EvasionBase = stats.EvasionBase,
            EvasionBonus = stats.EvasionBonus,
            CriticalRate = Attributes.CriticalRate,
            CriticalResistance = Attributes.CriticalResistance,
            CriticalDamage = Attributes.CriticalDamage,
            CriticalDamageResistance = Attributes.CriticalDamageResistance,
            WeaponBlock = Attributes.WeaponBlock,
            ShieldBlock = Attributes.ShieldBlock,
        }.Resolved();
    }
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
