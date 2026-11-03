using System.Collections.Generic;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 装备对属性的直接贡献（对照 <c>src/domain/equipment-attack-procs.ts</c>、
/// <c>src/domain/equipment-threat.ts</c> 与 <c>src/domain/dual-wield.ts</c>，三个整文件）。
///
/// 它们都只读「已生成的实例 + 宝石词条」，合并后的钳位由宿主负责。
/// </summary>
public static class EquipmentAttributes
{
    /// <summary>宝石选项 → 属性键的映射（原版 <c>optionAttributes</c>）。</summary>
    private static readonly Dictionary<string, string> OptionAttributes = new()
    {
        ["fire"] = "fireSplashChance",
        ["wind"] = "windStrikeChance",
        ["freeze"] = "frostStrikeChance",
        ["divine"] = "divineStrikeChance",
        ["darkness"] = "darknessStrikeChance",
        ["poison"] = "poisonStrikeChance",
    };

    /// <summary>六种攻击附率的当前值。</summary>
    public readonly record struct AttackProcRates(
        int FireSplashChance,
        int WindStrikeChance,
        int FrostStrikeChance,
        int DivineStrikeChance,
        int DarknessStrikeChance,
        int PoisonStrikeChance)
    {
        public int Of(string key) => key switch
        {
            "fireSplashChance" => FireSplashChance,
            "windStrikeChance" => WindStrikeChance,
            "frostStrikeChance" => FrostStrikeChance,
            "divineStrikeChance" => DivineStrikeChance,
            "darknessStrikeChance" => DarknessStrikeChance,
            "poisonStrikeChance" => PoisonStrikeChance,
            _ => 0,
        };
    }

    /// <summary>
    /// 装备与宝石攒出的六种攻击附率。有符号阈值由宿主合并其它来源后钳位。
    /// </summary>
    public static AttackProcRates AttackProcs(IReadOnlyList<ItemInstance> equipped)
    {
        var fire = 0;
        var wind = 0;
        var frost = 0;
        var divine = 0;
        var darkness = 0;
        var poison = 0;

        foreach (var item in equipped)
        {
            if (item.Numbers is null) continue;
            foreach (var modifier in item.Numbers.Modifiers)
                if (OptionAttributes.TryGetValue(modifier.Stat, out var key)) Apply(key, modifier.Value);
            foreach (var modifier in item.Numbers.GemModifiers)
                if (OptionAttributes.TryGetValue(modifier.Stat, out var key)) Apply(key, modifier.Value);
        }

        return new AttackProcRates(fire, wind, frost, divine, darkness, poison);

        void Apply(string key, int value)
        {
            switch (key)
            {
                case "fireSplashChance": fire += value; break;
                case "windStrikeChance": wind += value; break;
                case "frostStrikeChance": frost += value; break;
                case "divineStrikeChance": divine += value; break;
                case "darknessStrikeChance": darkness += value; break;
                case "poisonStrikeChance": poison += value; break;
            }
        }
    }

    /// <summary>装备与宝石的减仇恨千分率（有符号），合并后由宿主统一钳位。</summary>
    public static int ThreatReduction(IReadOnlyList<ItemInstance> equipped)
    {
        var reduction = 0;
        foreach (var item in equipped)
        {
            if (item.Numbers is null) continue;
            foreach (var modifier in item.Numbers.Modifiers)
                if (modifier.Stat == "aggroReduction") reduction += modifier.Value;
            foreach (var modifier in item.Numbers.GemModifiers)
                if (modifier.Stat == "aggroReduction") reduction += modifier.Value;
        }

        return reduction;
    }

    /// <summary>
    /// 副手出手率只对双持两个职业生效：短剑 140、长剑 100、斧与锤 90，皮甲再 +50。
    /// </summary>
    public static int BaseOffhandAttackChance(string classId, string offhandKind, string armorKind)
    {
        if (classId != "assassin" && classId != "warrior") return 0;
        var weapon = offhandKind switch
        {
            "dagger" => 140,
            "longsword" => 100,
            "axe" or "mace" => 90,
            _ => 0,
        };
        return weapon + (armorKind == "leather" ? 50 : 0);
    }

    /// <summary>
    /// 有资格的攻击在读取当前副手率**之前**就掷骰，哪怕率是零也要消耗这次随机
    /// （原版注释强调这是为了随机序列稳定）。没资格时**连骰子都不取**——
    /// 所以随机与率都按回调传进来，取骰时机与原版一致。
    /// </summary>
    public static bool ChooseDualWield(string classId, bool hasOffhandWeapon,
        Func<double> random, Func<int> chance)
    {
        if ((classId != "assassin" && classId != "warrior") || !hasOffhandWeapon) return false;
        var roll = (int)Math.Floor(random() * 999) + 1;
        return roll < Math.Max(0, chance());
    }

    /// <summary>副手替换主武器的贡献，并把余下的原始攻减半。</summary>
    public static int OffhandPhysicalAttack(int physicalAttack, int mainHandPower, int offhandPower) =>
        (int)Math.Floor((physicalAttack - (double)mainHandPower) / 2) + offhandPower;

    /// <summary>
    /// 装备攒出的状态免疫值：睡抗（<c>sleepResistance</c>）与晕抗（<c>stunResistance</c>）两档，
    /// 其余状态没有对应词条（对照 <c>src/domain/equipment-state-immunity.ts</c>，整文件）。
    /// </summary>
    public static int StateImmunity(IReadOnlyList<ItemInstance> equipped, string state)
    {
        var option = state switch
        {
            "sleep" => "sleepResistance",
            "stun" => "stunResistance",
            _ => null,
        };
        if (option is null) return 0;

        var value = 0;
        foreach (var item in equipped)
        {
            if (item.Numbers is null) continue;
            foreach (var modifier in item.Numbers.Modifiers)
                if (modifier.Stat == option) value += modifier.Value;
            foreach (var modifier in item.Numbers.GemModifiers)
                if (modifier.Stat == option) value += modifier.Value;
        }

        return value;
    }

    /// <summary>装备攒出的三项恢复相关词条（对照 <c>src/domain/equipment-recovery.ts</c>，整文件）。</summary>
    public readonly record struct RecoveryModifiers(
        int LifeDrainPerThousand,
        int ManaRecoveryPerPulse,
        int ManaCostReductionRate);

    /// <summary>
    /// 吸血（<c>lifeSteal</c>）、回魔（<c>manaRegen</c>）与省魔（<c>spellExpert</c>）三条词条的合计；
    /// 吸血与省魔钳到非负，回魔保留原值（原版同口径）。
    /// </summary>
    public static RecoveryModifiers Recovery(IReadOnlyList<ItemInstance> equipped)
    {
        var lifeDrain = 0;
        var manaRecovery = 0;
        var manaCostReduction = 0;

        foreach (var item in equipped)
        {
            if (item.Numbers is null) continue;
            foreach (var modifier in item.Numbers.Modifiers) Apply(modifier.Stat, modifier.Value);
            foreach (var modifier in item.Numbers.GemModifiers) Apply(modifier.Stat, modifier.Value);
        }

        return new RecoveryModifiers(Math.Max(0, lifeDrain), manaRecovery, Math.Max(0, manaCostReduction));

        void Apply(string stat, int value)
        {
            switch (stat)
            {
                case "lifeSteal": lifeDrain += value; break;
                case "manaRegen": manaRecovery += value; break;
                case "spellExpert": manaCostReduction += value; break;
            }
        }
    }
}
