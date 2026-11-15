using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.World;

namespace Inotia4.Domain.Combat;

/// <summary>
/// 魔焰装甲：挨打时按比例把伤害反射回去，还有机会向周围溅射反射量的一半。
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
    /// 掷一次溅射：先掷 1..999 的骰，小于阈值才溅出反射量的一半。
    /// 阈值为 0 时骰子照样掷（随机序列照样往前走），只是永远不中；
    /// 反射本身是 0 时仍可能判定成功，溅出去的是 0 点。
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
