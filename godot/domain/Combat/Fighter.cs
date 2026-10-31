namespace InotiaStory.Domain.Combat;

/// <summary>
/// 参与命中结算的一方。字段名与内容里的敌人属性、面板属性一一对应，
/// 数值口径都是千分率：1000 表示 100%。
/// </summary>
public sealed class Fighter
{
    public int Level { get; init; } = 1;

    public int PhysicalAttack { get; init; }

    public int MagicAttack { get; init; }

    /// <summary>原始防御；为 <c>null</c> 表示这一方没有防御概念（直接读抗性字段）。</summary>
    public int? Defense { get; init; }

    /// <summary>防御率加成，千分比。<c>Defense</c> 非空时按 1000+DefenseRate 放大防御。</summary>
    public int DefenseRate { get; init; }

    public int PhysicalResistanceBonus { get; init; }

    /// <summary>最终物理减伤，千分比。由 <see cref="Resolved"/> 算出来，不直接填。</summary>
    public int PhysicalResistance { get; init; }

    public int MagicResistance { get; init; }

    public int MaxHealth { get; init; }

    public int HitBase { get; init; }

    public int HitBonus { get; init; }

    public int EvasionBase { get; init; }

    public int EvasionBonus { get; init; }

    public int CriticalRate { get; init; }

    public int CriticalResistance { get; init; }

    public int CriticalDamage { get; init; }

    public int CriticalDamageResistance { get; init; }

    public int WeaponBlock { get; init; }

    public int ShieldBlock { get; init; }

    public int PhysicalDamageRate { get; init; }

    public int MagicDamageRate { get; init; }

    /// <summary>魔法单元的条件增幅（千分率）：只有带 <c>usesSkillDamageBuff</c> 的技能才读它。</summary>
    public int ConditionalMagicDamageRate { get; init; }

    public bool StealthAttackEnabled { get; init; }

    public int StealthDamageRate { get; init; }

    /// <summary>
    /// 把「原始防御 + 防御率」算成最终减伤。
    ///
    /// 有防御值时，减伤 = 1000×有效防御 /(有效防御 + 20×(等级+3))，再加装备给的抗性；
    /// 没有防御概念的一方直接用自己的抗性字段。这一步在原版是 GetAttr20 的产物，
    /// 后面的命中结算只读结果。
    /// </summary>
    public Fighter Resolved()
    {
        var defense = Math.Max(0, Defense ?? 0);
        var defenseRate = Math.Max(0, DefenseRate);
        var effective = EffectiveDefense(defense, defenseRate);

        var resistance = Defense is null
            ? PhysicalResistanceBonus
            : (int)Math.Truncate(1000.0 * effective / (effective + 20 * (Level + 3))) + PhysicalResistanceBonus;

        return new Fighter
        {
            Level = Level,
            PhysicalAttack = (int)Math.Truncate(
                PhysicalAttack * (1000.0 + PhysicalDamageRate + (StealthAttackEnabled ? StealthDamageRate : 0)) / 1000),
            MagicAttack = MagicAttack,
            Defense = Defense,
            DefenseRate = defenseRate,
            PhysicalResistanceBonus = PhysicalResistanceBonus,
            PhysicalResistance = resistance,
            MagicResistance = MagicResistanceLimit(MagicResistance),
            MaxHealth = MaxHealth,
            HitBase = HitBase,
            HitBonus = HitBonus,
            EvasionBase = EvasionBase,
            EvasionBonus = EvasionBonus,
            CriticalRate = CriticalRate,
            CriticalResistance = CriticalResistance,
            CriticalDamage = CriticalDamage,
            CriticalDamageResistance = CriticalDamageResistance,
            WeaponBlock = WeaponBlock,
            ShieldBlock = ShieldBlock,
            PhysicalDamageRate = PhysicalDamageRate,
            MagicDamageRate = MagicDamageRate,
            ConditionalMagicDamageRate = ConditionalMagicDamageRate,
            StealthAttackEnabled = StealthAttackEnabled,
            StealthDamageRate = StealthDamageRate,
        };
    }

    /// <summary>原始防御和总防御率分别钳零，再做一次千分率乘法。</summary>
    public static int EffectiveDefense(int defense, int defenseRate) =>
        (int)Math.Truncate(Math.Max(0, defense) * (1000.0 + Math.Max(0, defenseRate)) / 1000);

    /// <summary>魔抗只限制上界；负抗性仍然会增加所受伤害。</summary>
    public static int MagicResistanceLimit(int resistance) => Math.Min(750, resistance);
}
