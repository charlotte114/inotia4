using System;
using System.Collections.Generic;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Character;

/// <summary>
/// 人物面板。逐项照搬参照原型 <c>domain/character-stats.ts</c> 的 <c>calculateCharacter</c>。
///
/// 关键口径（这几条写错了数值就会整体偏掉）：
/// <list type="bullet">
/// <item>攻击力只从 <c>main-hand</c> 计入，防御所有槽位都算；</item>
/// <item>武器种类决定五维换算系数：双手 700‰、长剑／斧／锤 600‰、其余 500‰，徒手 500‰；</item>
/// <item>法杖 600‰、宝珠 700‰ 的智力，只有法杖与宝珠按 600‰ 折精力；徒手这两项都是 0；</item>
/// <item>暴击率、命中、盾挡是千分比加成，直接相加，不做乘法。</item>
/// </list>
/// </summary>
public sealed class CharacterPanel
{
    // 原版常量。千分比满额同时是各加成式的分母。
    private const int PerMille = 1000;

    /// <summary>武器类型给力量的加成率（千分比）。</summary>
    private const int StrengthRateTwoHanded = 700;
    private const int StrengthRateMartial = 600;
    private const int StrengthRateOther = 500;

    /// <summary>法杖与宝珠给智力的加成率（千分比）。</summary>
    private const int IntelligenceRateStaff = 600;
    private const int IntelligenceRateOrb = 700;

    /// <summary>法杖与宝珠给精力的加成率（千分比）。</summary>
    private const int MentalityRateCasting = 600;

    /// <summary>敏捷对物攻的贡献折半。</summary>
    private const int DexterityAttackDivisor = 2;

    private const int BaseHealth = 640;
    private const int HealthPerLevel = 72;
    private const int HealthPerVitality = 80;
    private const int BaseMaxMana = 200;

    /// <summary>命中基础 = 该系数 ×（敏捷 + 精力）。</summary>
    private const int HitBasePerPoint = 4;

    private const int RateCap = 750;

    private const int DefaultCriticalRate = 30;
    private const int DefaultCriticalDamage = 1000;
    private const int DefaultWeaponBlock = 30;

    private const int HitNumerator = 20000;
    private const int HitLevelOffset = 35;
    private const int HitDisplayBonus = 100;

    private const int DefenseWeightPerLevel = 20;
    private const int DefenseLevelOffset = 3;

    private const int EvasionLevelFactor = 5000;
    private const int EvasionConstant = 1000000;
    private const int EvasionLevelDivisor = 5;
    private const int EvasionDexterityOffset = 1200;

    public required PrimaryAttributes Attributes { get; init; }

    public int Level { get; init; }

    public int MaxHealth { get; init; }

    public int MaxMana { get; init; }

    public int PhysicalAttack { get; init; }

    public int MagicAttack { get; init; }

    /// <summary>装备与体力合计的原始防御；<see cref="Defense"/> 是乘过防御率后的有效值。</summary>
    public int BaseDefense { get; init; }

    public int Defense { get; init; }

    public int DefenseRate { get; init; }

    public int PhysicalResistance { get; init; }

    public int MagicResistance { get; init; }

    /// <summary>装备魔抗的有符号合计（未封顶）。战斗合并被动与 Buff 后再限制上界。</summary>
    public int BaseMagicResistance { get; init; }

    public int HitBase { get; init; }

    public int HitBonus { get; init; }

    public int HitRate { get; init; }

    public int EvasionBase { get; init; }

    public int EvasionBonus { get; init; }

    public int EvasionRate { get; init; }

    public int CriticalRate { get; init; }

    public int CriticalResistance { get; init; }

    public int CriticalDamage { get; init; }

    public int CriticalDamageResistance { get; init; }

    public int WeaponBlock { get; init; }

    public int ShieldBlock { get; init; }

    /// <summary>副手是否真的拿了盾；只有这种情况盾挡才有意义。</summary>
    public bool OffHandShield { get; init; }

    /// <summary>主手武器种类，空手是 <c>unarmed</c>。</summary>
    public string WeaponKind { get; init; } = "unarmed";

    /// <summary>
    /// 算出面板。<paramref name="allocated"/> 是玩家自己加的点，与职业基础五维相加；
    /// <paramref name="equipped"/> 为空即空手。
    /// </summary>
    public static CharacterPanel Calculate(
        CharacterStatsCatalog catalog,
        ItemCatalog items,
        string classId,
        int level,
        PrimaryAttributes? allocated = null,
        IReadOnlyDictionary<string, ItemInstance>? equipped = null)
    {
        if (!catalog.Classes.TryGetValue(classId, out var baseAttributes))
            throw new KeyNotFoundException($"职业数值不存在：{classId}");

        var equipment = equipped ?? new Dictionary<string, ItemInstance>();
        var bonus = allocated ?? new PrimaryAttributes();

        var strength = baseAttributes.Strength + bonus.Strength;
        var dexterity = baseAttributes.Dexterity + bonus.Dexterity;
        var vitality = baseAttributes.Vitality + bonus.Vitality;
        var intelligence = baseAttributes.Intelligence + bonus.Intelligence;
        var mentality = baseAttributes.Mentality + bonus.Mentality;

        var bonuses = new Dictionary<string, int>();
        var attack = 0;
        var magic = 0;
        var defense = 0;

        foreach (var (slot, entry) in equipment)
        {
            if (!catalog.Equipment.TryGetValue(entry.ItemId, out var numbers))
                throw new KeyNotFoundException($"装备数值不存在：{entry.ItemId}");

            var power = EquipmentPowerCalculator.Power(numbers, entry);

            // 只有主手的攻击计入面板；副手盾牌的攻击字段在内容里本来就是 0。
            if (slot == "main-hand")
            {
                attack += power.Attack;
                magic += power.MagicAttack;
            }

            defense += power.Defense;

            Add(bonuses, "criticalRate", numbers.CriticalRate);
            Add(bonuses, "hitBonus", numbers.HitBonus);
            Add(bonuses, "magicAttackRate", numbers.MagicAttackRate);
            Add(bonuses, "shieldBlock", numbers.ShieldBlock);

            if (entry.Numbers is null) continue;

            foreach (var modifier in entry.Numbers.Modifiers)
                ApplyModifier(modifier, bonuses, ref strength, ref dexterity, ref vitality,
                    ref intelligence, ref mentality);

            foreach (var modifier in entry.Numbers.GemModifiers)
                ApplyModifier(modifier, bonuses, ref strength, ref dexterity, ref vitality,
                    ref intelligence, ref mentality);
        }

        // 主手武器种类；空手返回 unarmed。面板的力量／智力系数按它取值。
        var weapon = equipment.TryGetValue("main-hand", out var mainHand)
            ? items.Get(mainHand.ItemId).Kind
            : "unarmed";
        var strengthRate = weapon switch
        {
            "two-handed" => StrengthRateTwoHanded,
            "longsword" or "axe" or "mace" => StrengthRateMartial,
            _ => StrengthRateOther,
        };

        var intelligenceRate = weapon switch
        {
            "unarmed" => 0,
            "staff" => IntelligenceRateStaff,
            "orb" => IntelligenceRateOrb,
            _ => PerMille,
        };

        var mentalityRate = weapon switch
        {
            "unarmed" => 0,
            "staff" or "orb" => MentalityRateCasting,
            _ => PerMille,
        };

        var physicalAttackRate = BonusOf(bonuses, "physicalAttackRate");
        var magicAttackRate = BonusOf(bonuses, "magicAttackRate");

        var physicalAttack = Math.Max(0, Truncate(
            (attack + Truncate(strength * (double)strengthRate / PerMille) +
             Truncate(dexterity / (double)DexterityAttackDivisor)) *
            (PerMille + physicalAttackRate) / (double)PerMille));

        var magicAttack = Math.Max(0, Truncate(
            (magic + Truncate(intelligence * (double)intelligenceRate / PerMille) +
             Truncate(mentality * (double)mentalityRate / PerMille)) *
            (PerMille + magicAttackRate) / (double)PerMille));

        var baseDefense = defense + vitality;
        var defenseRate = BonusOf(bonuses, "defenseRate");
        var effectiveDefense = Fighter.EffectiveDefense(baseDefense, defenseRate);

        var hitBase = HitBasePerPoint * (dexterity + mentality);
        var hitBonus = Math.Max(0, BonusOf(bonuses, "hitBonus"));
        var evasionBonus = Math.Max(0, Math.Min(RateCap, BonusOf(bonuses, "evasionBonus")));
        var baseMagicResistance = BonusOf(bonuses, "magicResistance");

        return new CharacterPanel
        {
            Level = level,
            Attributes = new PrimaryAttributes
            {
                Strength = strength,
                Dexterity = dexterity,
                Vitality = vitality,
                Intelligence = intelligence,
                Mentality = mentality,
            },
            MaxHealth = BaseHealth + HealthPerLevel * level + HealthPerVitality * vitality,
            MaxMana = BaseMaxMana + BonusOf(bonuses, "maxMana"),
            PhysicalAttack = physicalAttack,
            MagicAttack = magicAttack,
            BaseDefense = baseDefense,
            Defense = effectiveDefense,
            DefenseRate = defenseRate,
            PhysicalResistance = PhysicalResistanceFor(effectiveDefense, level),
            MagicResistance = Fighter.MagicResistanceLimit(baseMagicResistance),
            BaseMagicResistance = baseMagicResistance,
            HitBase = hitBase,
            HitBonus = hitBonus,
            HitRate = HitRateFor(hitBase, hitBonus, level),
            EvasionBase = dexterity,
            EvasionBonus = evasionBonus,
            EvasionRate = EvasionRateFor(evasionBonus, dexterity, level),
            CriticalRate = Math.Max(0, DefaultCriticalRate + BonusOf(bonuses, "criticalRate")),
            CriticalResistance = Math.Max(0, BonusOf(bonuses, "criticalResistance")),
            CriticalDamage = Math.Max(0, DefaultCriticalDamage + BonusOf(bonuses, "criticalDamage")),
            CriticalDamageResistance = Math.Max(0, BonusOf(bonuses, "criticalDamageResistance")),
            WeaponBlock = Math.Max(0, DefaultWeaponBlock + BonusOf(bonuses, "weaponBlock")),
            ShieldBlock = Math.Max(0, BonusOf(bonuses, "shieldBlock")),
            // 副手真的是盾时，盾挡才计入面板。
            OffHandShield = equipment.TryGetValue("off-hand", out var offHand) &&
                            items.Get(offHand.ItemId).Kind == "shield",
            WeaponKind = weapon,
        };
    }

    /// <summary>转成命中结算用的数值。攻击传原始值，伤害增幅由结算时乘一次。</summary>
    public Fighter ToFighter() => new Fighter
    {
        Level = Level,
        PhysicalAttack = PhysicalAttack,
        MagicAttack = MagicAttack,
        Defense = BaseDefense,
        DefenseRate = DefenseRate,
        PhysicalResistanceBonus = 0,
        MagicResistance = MagicResistance,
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
    }.Resolved();

    /// <summary>
    /// 把常驻被动叠到人物状态页上，对应原版 <c>effectiveCharacterPanel</c>。
    /// 只改显示用的派生字段：<see cref="BaseDefense"/> 与 <see cref="BaseMagicResistance"/>
    /// 保持原始值，战斗仍从基础值重新叠加，避免同一份被动算两次。
    /// </summary>
    public CharacterPanel WithPassives(int level, IReadOnlyList<AttributeModifier> modifiers)
    {
        static int Value(IReadOnlyList<AttributeModifier> list, string key, int value) =>
            AttributeModifier.Apply(key, value, list);

        var defense = Math.Max(0, Value(modifiers, "defense", BaseDefense));
        var defenseRate = Math.Max(0, Value(modifiers, "defenseRate", DefenseRate));
        var effectiveDefense = Fighter.EffectiveDefense(defense, defenseRate);
        var hitBase = Value(modifiers, "hitBase", HitBase);
        var hitBonus = Math.Max(0, Value(modifiers, "hitBonus", HitBonus));
        var evasionBonus = Math.Max(0, Math.Min(RateCap, Value(modifiers, "evasionBonus", EvasionBonus)));

        return new CharacterPanel
        {
            Attributes = Attributes,
            Level = Level,
            MaxHealth = Value(modifiers, "maxHealth", MaxHealth),
            MaxMana = Value(modifiers, "maxMana", MaxMana),
            PhysicalAttack = Math.Max(0, Value(modifiers, "physicalAttack", PhysicalAttack)),
            MagicAttack = Math.Max(0, Value(modifiers, "magicAttack", MagicAttack)),
            BaseDefense = BaseDefense,
            Defense = effectiveDefense,
            DefenseRate = defenseRate,
            PhysicalResistance = PhysicalResistanceFor(effectiveDefense, level) +
                                 Value(modifiers, "physicalResistanceBonus", 0),
            MagicResistance = Fighter.MagicResistanceLimit(Value(modifiers, "magicResistance", BaseMagicResistance)),
            HitBase = hitBase,
            HitBonus = hitBonus,
            HitRate = HitRateFor(hitBase, hitBonus, level),
            EvasionBase = EvasionBase,
            EvasionBonus = evasionBonus,
            EvasionRate = EvasionRateFor(evasionBonus, Attributes.Dexterity, level),
            CriticalRate = Math.Max(0, Value(modifiers, "criticalRate", CriticalRate)),
            CriticalResistance = Math.Max(0, Value(modifiers, "criticalResistance", CriticalResistance)),
            CriticalDamage = Math.Max(0, Value(modifiers, "criticalDamage", CriticalDamage)),
            CriticalDamageResistance = Math.Max(0,
                Value(modifiers, "criticalDamageResistance", CriticalDamageResistance)),
            WeaponBlock = Math.Max(0, Value(modifiers, "weaponBlock", WeaponBlock)),
            ShieldBlock = Math.Max(0, Value(modifiers, "shieldBlock", ShieldBlock)),
            OffHandShield = OffHandShield,
            WeaponKind = WeaponKind,
        };
    }

    private static void ApplyModifier(
        Modifier modifier,
        Dictionary<string, int> bonuses,
        ref int strength,
        ref int dexterity,
        ref int vitality,
        ref int intelligence,
        ref int mentality)
    {
        switch (modifier.Stat)
        {
            case "strength": strength += modifier.Value; return;
            case "dexterity": dexterity += modifier.Value; return;
            case "vitality": vitality += modifier.Value; return;
            case "intelligence": intelligence += modifier.Value; return;
            case "mentality": mentality += modifier.Value; return;
            default: Add(bonuses, modifier.Stat, modifier.Value); return;
        }
    }

    private static void Add(Dictionary<string, int> bonuses, string key, int value) =>
        bonuses[key] = bonuses.GetValueOrDefault(key) + value;

    private static int BonusOf(Dictionary<string, int> bonuses, string key) =>
        bonuses.GetValueOrDefault(key);

    private static int Truncate(double value) => (int)Math.Truncate(value);

    private static int HitRateFor(int hitBase, int hitBonus, int level) =>
        Truncate((hitBase * PerMille + HitNumerator) / (double)(hitBase + level + HitLevelOffset)) +
        Math.Max(0, hitBonus) + HitDisplayBonus;

    private static int PhysicalResistanceFor(int defense, int level) =>
        Truncate(PerMille * (double)defense / (defense + DefenseWeightPerLevel * (level + DefenseLevelOffset)));

    private static int EvasionRateFor(int evasionBonus, int dexterity, int level) =>
        Math.Min(RateCap, PerMille + Math.Max(0, Math.Min(RateCap, evasionBonus)) -
                         Truncate((EvasionLevelFactor * (double)level + EvasionConstant) /
                                  (EvasionLevelDivisor * level + dexterity + EvasionDexterityOffset)));
}
