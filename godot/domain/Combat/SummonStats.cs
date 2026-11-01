using System;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 召唤物按主人等级派生的属性；未列出的属性沿用召唤物自身的数据。
/// 对照 <c>src/domain/summon-stats.ts</c>（整文件）。
/// </summary>
public sealed record SummonStats
{
    public int MaxHealth { get; init; }

    public int? PhysicalAttack { get; init; }

    public int? MagicAttack { get; init; }

    public int PhysicalResistanceBonus { get; init; }

    public int MagicResistance { get; init; }

    /// <summary>五维取主人：私有动作的公式属性列与五维都按主人算，召唤物自己的五维是 0。</summary>
    public PrimaryAttributes? PrimaryAttributes { get; init; }
}

/// <summary>
/// 原版 <c>CHAR_GetAttrFromSummonMonster</c>：召唤物攻击取「每级×主人等级＋基础」
/// 再乘本等级倍率，生命上限取「每级×主人等级＋基础」，两项抗性直接取固定值。
/// 倍率本身不含 +1000。
/// </summary>
public static class SummonStatsRules
{
    public static SummonStats OwnerStats(SummonOwnerDerivation derivation,
        (int? AttackRatePerThousand, int? HealthRatePerThousand) rank, int ownerLevel,
        PrimaryAttributes? ownerAttributes)
    {
        var attack = (int)Math.Truncate(
            (derivation.Attack.PerLevel * ownerLevel + derivation.Attack.Flat) *
            (rank.AttackRatePerThousand ?? 1000) / 1000.0);
        var stats = new SummonStats
        {
            MaxHealth = (int)Math.Truncate(
                (derivation.Health.PerLevel * ownerLevel + derivation.Health.Flat) *
                (1000 + (rank.HealthRatePerThousand ?? 0)) / 1000.0),
            PhysicalResistanceBonus = derivation.PhysicalResistanceBonus,
            MagicResistance = derivation.MagicResistance,
            PrimaryAttributes = ownerAttributes,
        };
        return derivation.Attack.Attribute == "magicAttack"
            ? stats with { MagicAttack = attack }
            : stats with { PhysicalAttack = attack };
    }

    /// <summary>原版 <c>CHAR_Act_Summon</c> 的寿命输入：按主人属性线性换算，再乘 15/10 截断成帧。</summary>
    public static int LifetimeFrames(SummonLifetime rule, int ownerValue) =>
        (int)Math.Truncate(Math.Truncate((ownerValue * rule.PerPoint + rule.Base) / 1000.0) * 15 / 10.0);

    /// <summary>
    /// 自然之精灵那一条链的换算：直接在上限帧上乘 (1000+主人比例)/1000，只取整一次。
    /// 与兽的两次取整顺序不同，所以两者不能共用一个函数。
    /// </summary>
    public static int OwnerRateFrames(int baseFrames, int ownerRate) =>
        (int)Math.Truncate(baseFrames * (1000.0 + ownerRate) / 1000);
}
