namespace InotiaStory.Domain.Combat;

public enum HitKind
{
    Miss,
    ShieldBlock,
    WeaponBlock,
    Hit,
    Critical,
}

public readonly record struct HitResult(HitKind Kind, int Damage)
{
    public bool Landed => Kind is HitKind.Hit or HitKind.Critical;
}

/// <summary>
/// 命中结算。逐行照搬参照原型 <c>domain/physical-hit.ts</c>：
/// 先判闪避，再判盾挡、武器格挡，最后判暴击，然后才应用伤害加成与目标减伤。
///
/// 随机数由调用方注入，测试里可以给定固定序列，结果完全可复现。
/// </summary>
public static class HitResolver
{
    /// <summary>概率阈值统一在千分制上比较，随机数取 0..999。</summary>
    private static int Roll1000(Func<double> random) =>
        Math.Clamp((int)Math.Floor(random() * 1000), 0, 999);

    private static int Div(int a, int b) => (int)Math.Truncate(a / (double)b);

    /// <summary>
    /// 一次物理命中。
    ///
    /// <paramref name="baseDamage"/> 要传**原始**攻击力：伤害增幅在这里乘一次。
    /// 原版把增幅预先算进了 <c>fighter().physicalAttack</c>，再由这里乘第二次（容易踩的重复计算）；
    /// 本实现统一成「传原始值、只乘一次」。
    ///
    /// <paramref name="skillPhysicalAttack"/> 是隐身状态下技能额外吃的那一份物攻读取器：
    /// 原版只在施法者隐身且单元带 <c>usesSkillDamageBuff</c> 时才加，
    /// 加的量只乘隐身增幅（不再乘物理增幅与额外增幅）。
    /// </summary>
    public static HitResult RollPhysical(
        Fighter attacker, Fighter target, Func<double> random,
        int? baseDamage = null, int extraDamageRate = 0, int hitRateAdjustment = 0,
        Func<int>? skillPhysicalAttack = null)
    {
        var hitRate = Div(attacker.HitBase * 1000 + 20000, attacker.HitBase + target.EvasionBase + 25)
                      + Math.Max(0, attacker.HitBonus) + 100;
        var missChance = Math.Max(0, 1000 - hitRate + Math.Min(750, target.EvasionBonus) - hitRateAdjustment);

        var roll = Roll1000(random);
        if (roll < missChance) return new HitResult(HitKind.Miss, 0);

        var difference = attacker.Level - target.Level;
        var levelAdvantage = Math.Sign(difference) *
                             Div(Math.Abs(difference) * 1000, 100 + Math.Abs(difference));

        var kind = HitKind.Hit;
        var threshold = missChance;

        var shield = target.ShieldBlock > 0 ? Math.Max(0, target.ShieldBlock - levelAdvantage) : 0;
        var weapon = target.WeaponBlock > 0 ? Math.Max(0, target.WeaponBlock - levelAdvantage) : 0;

        threshold += shield;
        if (roll < threshold)
        {
            kind = HitKind.ShieldBlock;
        }
        else
        {
            threshold += weapon;
            if (roll < threshold) kind = HitKind.WeaponBlock;
            else if (attacker.CriticalRate + levelAdvantage - target.CriticalResistance > 0 &&
                     roll < threshold + attacker.CriticalRate + levelAdvantage - target.CriticalResistance)
                kind = HitKind.Critical;
        }

        var stealthRate = attacker.StealthAttackEnabled ? attacker.StealthDamageRate : 0;
        var damage = Div((baseDamage ?? attacker.PhysicalAttack) *
                         (1000 + attacker.PhysicalDamageRate + stealthRate + extraDamageRate), 1000);

        if (attacker.StealthAttackEnabled && skillPhysicalAttack is not null)
            damage += Div(skillPhysicalAttack() * (1000 + stealthRate), 1000);

        if (kind == HitKind.WeaponBlock) damage = Div(damage * 700, 1000);
        damage = Div(damage * (1000 - target.PhysicalResistance), 1000);
        if (kind == HitKind.ShieldBlock) damage = ShieldDamage(damage, target);
        if (kind == HitKind.Critical) damage = CriticalDamage(damage, attacker, target);

        return new HitResult(kind, Math.Max(0, damage));
    }

    /// <summary>魔法命中判闪避、盾挡和暴击；减伤读目标的魔抗。</summary>
    public static HitResult RollMagic(
        Fighter attacker, Fighter target, Func<double> random, int baseDamage, int extraDamageRate = 0)
    {
        var hitRate = Div(attacker.HitBase * 1000 + 20000, attacker.HitBase + target.EvasionBase + 25)
                      + Math.Max(0, attacker.HitBonus) + 100;
        var missChance = Math.Max(0, 1000 - hitRate + Math.Min(750, target.EvasionBonus));

        var roll = Roll1000(random);
        if (roll < missChance) return new HitResult(HitKind.Miss, 0);

        var difference = attacker.Level - target.Level;
        var advantage = 10 * Div(Math.Abs(difference), 100 + Math.Abs(difference));

        var kind = HitKind.Hit;
        var shield = target.ShieldBlock > 0 ? Math.Max(0, target.ShieldBlock - advantage) : 0;

        if (roll < missChance + shield) kind = HitKind.ShieldBlock;
        else if (attacker.CriticalRate + advantage - target.CriticalResistance > 0 &&
                 roll < missChance + shield + attacker.CriticalRate + advantage - target.CriticalResistance)
            kind = HitKind.Critical;

        var damage = Div(baseDamage * (1000 + attacker.MagicDamageRate + extraDamageRate), 1000);
        damage = Div(damage * (1000 - target.MagicResistance), 1000);
        if (kind == HitKind.ShieldBlock) damage = ShieldDamage(damage, target);
        if (kind == HitKind.Critical) damage = CriticalDamage(damage, attacker, target);

        return new HitResult(kind, Math.Max(0, damage));
    }

    private static int CriticalDamage(int damage, Fighter attacker, Fighter target) =>
        Div(Div(damage * (1000 + attacker.CriticalDamage), 1000) * (1000 - target.CriticalDamageResistance), 1000);

    private static int ShieldDamage(int damage, Fighter target)
    {
        damage -= Div(target.ShieldBlock, target.ShieldBlock + target.Level * 20 + 60);

        var defense = Div(target.ShieldBlock * 2 * (1000 + target.DefenseRate), 1000);
        var reduction = Div(1000 * defense, defense + 20 * (target.Level + 3));
        var product = damage * (1000 - reduction);

        return product >= -999 ? Div(product, 1000) : 1;
    }
}
