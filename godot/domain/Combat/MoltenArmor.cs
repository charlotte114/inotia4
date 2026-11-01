using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 魔焰装甲的反射与溅射（原版 <c>src/domain/molten-armor.ts</c>，整文件）。
/// </summary>
public static class MoltenArmor
{
    /// <summary>反射伤害的基数来源：怪物看物攻，角色看按防御率换算过的有效防御。</summary>
    public readonly record struct DefenseSource(string Kind, int PhysicalAttack, int Defense, int DefenseRate);

    public static int ReflectionDamage(DefenseSource source, int ratePerThousand)
    {
        var basis = source.Kind == "monster"
            ? Math.Max(0, source.PhysicalAttack)
            : Fighter.EffectiveDefense(Math.Max(0, source.Defense), Math.Max(0, source.DefenseRate));
        return (int)Math.Truncate(basis * (double)Math.Max(0, ratePerThousand) / 1000);
    }

    /// <summary>
    /// 掷一次溅射：零阈值照样消耗原版的 1..999 骰；零伤害也可能成功（溅出 0 点）。
    /// </summary>
    public static int? RollSplash(int reflection, int chanceThreshold, Func<double> random) =>
        1 + (int)Math.Floor(random() * 999) < chanceThreshold ? (int)Math.Truncate(reflection / 2.0) : null;

    /// <summary>
    /// 溅射目标按角色池顺序收集，再剔除原攻击者——他自己已经吃过直击的那份反射。
    /// </summary>
    public static List<Combatant> SplashTargets(Combatant source, Vec2 center,
        IReadOnlyList<Combatant> candidates, string attackerId) =>
        AttackSplash.Targets(source, center, candidates, 4)
            .Where(target => target.Id != attackerId).ToList();
}
