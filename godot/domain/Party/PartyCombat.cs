using System;
using System.Collections.Generic;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Party;

/// <summary>
/// 角色常驻修正的组装输入（原版 <c>MemberCombatModifierInput</c>）。
/// </summary>
public sealed class MemberCombatModifierInput
{
    public required SkillCatalog Catalog { get; init; }

    public required string ClassId { get; init; }

    public required Character.SkillLoadout Loadout { get; init; }

    public required string WeaponKind { get; init; }

    public required string ArmorKind { get; init; }

    public required int Health { get; init; }

    public required int MaxHealth { get; init; }

    /// <summary>佣兵团技能给出的数值（效果名 → 数值）。</summary>
    public required IReadOnlyDictionary<string, int> GroupEffects { get; init; }

    public bool? Stealthed { get; init; }

    /// <summary><c>hero</c> 或 <c>companion</c>：伙伴用技能表里的伙伴成长块。</summary>
    public string? Growth { get; init; }
}

/// <summary>
/// 队伍战斗修正（对照 <c>src/domain/party-combat.ts</c>，整文件）：
/// 佣兵团的群体技能按武器、护甲与当前血量折算成属性修正，再与职业被动一起进求值链。
/// </summary>
public static class PartyCombat
{
    /// <summary>角色常驻修正的唯一组装入口：职业被动在前，佣兵团技能在后。</summary>
    public static List<AttributeModifier> MemberCombatModifiers(MemberCombatModifierInput input) =>
    [
        .. PassiveSkills.PassiveModifiers(input.Catalog, input.ClassId, input.Loadout, input.WeaponKind,
            input.Stealthed ?? false, companion: input.Growth == "companion"),
        .. PartyCombatModifiers(input.GroupEffects, input.WeaponKind, input.ArmorKind, input.Health,
            input.MaxHealth),
    ];

    public static List<AttributeModifier> PartyCombatModifiers(IReadOnlyDictionary<string, int> effects,
        string weapon, string armor, int health, int maxHealth)
    {
        var result = new List<AttributeModifier>();

        void Add(string attribute, int? value)
        {
            // 原版是 `if(value)`：0 与缺省不加，负值照样加入。
            if (value is null or 0) return;
            result.Add(new AttributeModifier
            {
                Attribute = attribute,
                Operation = new CombatOperation { Kind = "add", Amount = value.Value },
            });
        }

        // 血量低于三成时同时加物理与魔法抗性。
        if (health <= (int)Math.Floor(maxHealth * 30 / 100.0))
        {
            Add("physicalResistanceBonus", effects.GetValueOrDefault("low-health-resistance"));
            Add("magicResistance", effects.GetValueOrDefault("low-health-resistance"));
        }

        if (weapon == "longsword")
        {
            Add("physicalDamageRate", effects.GetValueOrDefault("sword-damage"));
            Add("magicDamageRate", effects.GetValueOrDefault("sword-damage"));
        }

        if (armor == "plate") Add("defenseRate", effects.GetValueOrDefault("plate-defense"));
        if (armor == "leather") Add("physicalDamageRate", effects.GetValueOrDefault("leather-physical-damage"));
        if (armor == "cloth") Add("magicDamageRate", effects.GetValueOrDefault("cloth-magic-damage"));
        if (weapon is "bow" or "crossbow") Add("physicalDamageRate", effects.GetValueOrDefault("bow-damage"));
        if (weapon == "two-handed") Add("physicalDamageRate", effects.GetValueOrDefault("two-hand-damage"));

        Add("magicDamageRate", effects.GetValueOrDefault("magic-damage"));
        Add("magicResistance", effects.GetValueOrDefault("magic-resistance"));
        Add("criticalDamage", effects.GetValueOrDefault("critical-damage"));
        return result;
    }

    /// <summary>队伍级概率判定：千分比阈值，掷 1..999。</summary>
    public static bool PartyProcSucceeds(int chance, Func<double> random) =>
        chance > 0 && 1 + (int)Math.Floor(random() * 999) < chance;
}
