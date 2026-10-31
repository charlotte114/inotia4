namespace InotiaStory.Domain.Combat;

/// <summary>
/// 战斗规则与内容共用的那几组概念键：属性、状态、增益。
/// 对应 <c>src/domain/battle-semantics.ts</c> 的三个 <c>as const</c> 数组。
///
/// 原版是字符串联合类型，编译期就挡住写错的键；C# 这边是字符串，所以另给一份名单，
/// 让内容加载与调试断言能查出来。次序与原版一致——它出现在报错信息和面板行里。
/// </summary>
public static class BattleSemantics
{
    /// <summary>战斗属性键（<c>BATTLE_STAT_KEYS</c>）。</summary>
    public static readonly string[] StatKeys =
    [
        "criticalRate", "criticalResistance", "criticalDamageResistance", "criticalDamage",
        "physicalAttack", "physicalDamageRate", "physicalResistanceBonus", "magicAttack",
        "magicDamageRate", "conditionalMagicDamageRate", "magicResistance", "evasionBonus",
        "evasionBase", "hitBonus", "hitBase", "defense", "defenseRate", "weaponBlock",
        "shieldBlock", "attackSpeedRate", "fireSplashChance", "windStrikeChance", "frostStrikeChance",
        "divineStrikeChance", "darknessStrikeChance", "poisonStrikeChance", "maxHealth",
        "maxMana", "skillDamageBonus", "healingPowerRate", "assassinSwordHitAdjustment",
        "stealthAttackEnabled", "stealthDamageRate",
        "summonDurationBonus", "moveSpeed", "rearPenetrationRate", "bestNormalDamage",
        "lifeFeastRate", "attackRangeBonusUnits", "damageTransferPerThousand", "godOfJusticeChance",
        "healthRecoveryPerPulse", "manaRecoveryPerPulse", "manaCostRate", "manaCostReductionRate",
        "moltenReflectionPerThousand", "weaponBlockCounterStunDuration", "sleepImmunity", "stunImmunity",
        "stateResistance", "threatGenerationRate", "threatReductionRate", "sightBonusUnits",
        "armorBreakChance", "bloodThirstChance", "bloodThirstLifeDrainPerThousand",
        "bloodThirstManaRecovery", "offhandAttackChance", "revengeChance", "cooldownResetChance",
        "frenzyAttackChance", "defenseCooldownResetChance", "deepBreathDurationBonus",
    ];

    /// <summary>状态键（<c>BATTLE_STATE_KEYS</c>）。</summary>
    public static readonly string[] StateKeys =
        ["sleep", "stun", "immobilized", "stealthed", "ambush", "damage-immune", "taunted"];

    /// <summary>增益键（<c>BATTLE_BUFF_KEYS</c>）。</summary>
    public static readonly string[] BuffKeys =
    [
        "dark-strike", "phantom-clash", "curse-of-screams", "demon-s-shield",
        "guardian-of-darkness", "molten-armor", "blood-curse", "pain-overture",
        "spell-redemption", "summon-bard", "spiritual-blade", "poison-touch",
        "whist", "blade-deflection", "blade-deflection-weaken", "energy-bodhi", "apostles-of-light",
        "light-command", "celestial-armor", "holy-sacrifice", "aimed-shot",
        "ambush", "ambush-recovery", "net-shackles", "spirit-of-nature", "survival-instinct", "sniping",
        "shouts-of-threat", "armor-penetration", "armor-break", "weapon-hitback", "blood-thirst",
        "storm-of-frenzy", "storm-of-frenzy-power", "enrage", "rampage", "attack-stun", "attack-slow",
        "divine-defense-break", "poisoned", "darkness-strike-impact", "monster-landshake-stun",
        "monster-strong-stun", "monster-hammer-stun", "monster-web-fire",
        "monster-haste", "monster-sleep", "monster-enrage",
        "monster-emergency-recovery", "monster-recovery", "monster-companion-attack",
        "monster-companion-blessing", "monster-blazing-armor", "freeze-extreme",
        "fire-offering", "critical-hit-stun", "blunt-hit-stun",
        "shield-of-rage", "shield-of-trust", "blood-revenge", "bard-of-destruction", "deep-breath",
        "ordination-prayer", "magic-insight", "disturbanceThreshold", "flares-of-pain",
        "wrath-of-darkness", "mana-recovery", "dark-sense", "revenge-incarnate",
        // 恢复泉水给的五个属性增益。同表的三条状态增益（无法用药水／药效削弱／无法用技能）
        // 原版机制未确证，没有收进来，见 work/findings/chest-spawn-and-springs-2026-10-12.md。
        "story-trap", "spring-mana-recovery", "spring-health-recovery", "spring-mana-cost",
        "spring-power-up", "spring-frenzy",
    ];

    /// <summary>
    /// 由已学等级提供子增益的那几个被动（<c>LEARNED_REACTION_SKILLS</c>）。
    /// 双向：<see cref="AcceptedLearnedBuffSkillIds"/> 只列其中会被 <c>onAccepted</c> 引用的三个。
    /// </summary>
    public static readonly string[] LearnedReactionSkillIds =
        ["bard-of-destruction", "deep-breath", "sniping", "blood-revenge"];

    /// <summary>会被增益的 <c>onAccepted</c> 引用的三个；血之复仇走自伤单元的 <c>alsoAppliesLearnedBuff</c>。</summary>
    public static readonly string[] AcceptedLearnedBuffSkillIds =
        ["bard-of-destruction", "deep-breath", "sniping"];

    private static readonly HashSet<string> StatKeySet = [.. StatKeys];

    private static readonly HashSet<string> StateKeySet = [.. StateKeys];

    private static readonly HashSet<string> BuffKeySet = [.. BuffKeys];

    public static bool IsStatKey(string key) => StatKeySet.Contains(key);

    public static bool IsStateKey(string key) => StateKeySet.Contains(key);

    public static bool IsBuffKey(string key) => BuffKeySet.Contains(key);
}
