using System;
using System.Collections.Generic;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Party;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private Fighter? FindFighter(string id)
    {
        var panel = id == PlayerCombatId ? _panel : _party?.Get(id)?.Panel;
        if (panel is not null)
        {
            if ((VitalsOf(id)?.Health ?? 0) <= 0 && !_hits.IsAwaitingDefeat(id)) return null;
            return Conditions.FighterView(id, new Fighter
            {
                Level = panel.Level,
                PhysicalAttack = panel.PhysicalAttack,
                MagicAttack = panel.MagicAttack,
                Defense = panel.BaseDefense,
                DefenseRate = panel.DefenseRate,
                PhysicalResistance = panel.PhysicalResistance,
                MagicResistance = panel.BaseMagicResistance,
                MaxHealth = panel.MaxHealth,
                HitBase = panel.HitBase,
                HitBonus = panel.HitBonus,
                EvasionBase = panel.EvasionBase,
                EvasionBonus = panel.EvasionBonus,
                CriticalRate = panel.CriticalRate,
                CriticalResistance = panel.CriticalResistance,
                CriticalDamage = panel.CriticalDamage,
                CriticalDamageResistance = panel.CriticalDamageResistance,
                WeaponBlock = panel.WeaponBlock,
                ShieldBlock = panel.ShieldBlock,
            }, PassivesOf(id), new FighterEquipment { OffhandShield = panel.OffHandShield });
        }

        var enemy = FindEnemy(id);
        return enemy is null || enemy.Dead && !_hits.IsAwaitingDefeat(id)
            ? null : Conditions.FighterView(id, enemy.Fighter);
    }

    public (int Health, int Mana, int MaxMana, int MaxHealth)? VitalsOf(string id)
    {
        if (id == PlayerCombatId)
        {
            var player = _hero?.Player;
            if (player is null) return null;
            return (player.Value.Health, player.Value.Mana, player.Value.MaxMana, player.Value.MaxHealth);
        }

        if (_party?.Get(id) is { } member)
            return (member.Player.Health, member.Player.Mana, member.Player.MaxMana, member.Player.MaxHealth);

        var enemy = FindEnemy(id);
        if (enemy is null) return null;
        // 召唤物没有地图出生点，生命上限取创建时按主人属性算出的值。
        if (enemy.SummonedBy is not null)
            return (enemy.Health, 0, enemy.EnemyInfo.Attributes.MaxMana, enemy.Fighter.MaxHealth);
        var snapshot = enemy.SpawnKey is { Length: > 0 } key
            ? _mapRoster?.EnemySnapshot(key, enemy.EnemyInfo, _hero?.Level ?? 1)
            : null;
        return snapshot is null ? null : (snapshot.Health, snapshot.Mana, snapshot.MaxMana, snapshot.MaxHealth);
    }

    /// <summary>
    /// 一条属性的当前值：容器里的临时修正优先，否则算基础值（面板／敌人战斗档／
    /// 默认表／装备词条），最后叠被动与增益。分支次序照搬。
    /// </summary>
    public int AttributeOf(string id, string key)
    {
        if (key is "maxHealth" or "maxMana") return ResourceCapacityOf(id, key);
        if (Conditions.CachedAttribute(id, key) is { } temporary) return temporary;

        var isPlayer = id == PlayerCombatId;
        var member = isPlayer ? null : _party?.Get(id);
        var isMember = isPlayer || member is not null;
        var panel = isPlayer ? _panel : member?.Panel;
        var enemy = isMember ? null : FindEnemy(id);
        var fighter = isPlayer ? _playerFighter : member?.Panel.ToFighter() ?? enemy?.Fighter;
        var level = isPlayer ? _hero?.Level ?? 1 : member?.Level ?? fighter?.Level ?? 0;
        var defaults = CombatResources.DefaultResourceAttributes(isMember ? "member" : "monster", level);

        if (key == "bestNormalDamage")
        {
            return fighter is null ? 0 : DamageFormula.BestNormalDamage(
                fighter.PhysicalAttack, fighter.PhysicalDamageRate, fighter.StealthDamageRate,
                fighter.MagicAttack, fighter.MagicDamageRate);
        }

        int original;
        if (Array.IndexOf(AttackProcKeys, key) >= 0)
        {
            original = isMember ? EquipmentAttributes.AttackProcs(EquippedInstances(id)).Of(key) : 0;
        }
        else if (key == "threatReductionRate")
        {
            original = isMember ? EquipmentAttributes.ThreatReduction(EquippedInstances(id)) : 0;
        }
        else if (key == "offhandAttackChance")
        {
            var bag = isPlayer ? _hero?.Bag : member?.Bag;
            original = EquipmentAttributes.BaseOffhandAttackChance(isPlayer ? _classId : member?.ClassId ?? "",
                bag?.EquippedItemId(id, "off-hand") is { Length: > 0 } offhand
                    ? _loader.Items.Items[offhand].Kind : "empty",
                bag?.EquippedItemId(id, "body") is { Length: > 0 } body
                    ? _loader.Items.Items[body].Kind : "");
        }
        else if (key == "threatGenerationRate")
        {
            original = 1000;
        }
        else if (key is "healthRecoveryPerPulse" or "manaRecoveryPerPulse" or "manaCostRate" or "manaCostReductionRate")
        {
            var recovery = isMember && key is ("manaRecoveryPerPulse" or "manaCostReductionRate")
                ? EquipmentAttributes.Recovery(isPlayer ? _hero?.Bag : member?.Bag, id) : default;
            original = key switch
            {
                "healthRecoveryPerPulse" => defaults.HealthRecoveryPerPulse,
                "manaRecoveryPerPulse" => defaults.ManaRecoveryPerPulse + recovery.ManaRecoveryPerPulse,
                "manaCostRate" => defaults.ManaCostRate,
                _ => defaults.ManaCostReductionRate + recovery.ManaCostReductionRate,
            };
        }
        else
        {
            original = key switch
            {
                "defense" => panel?.BaseDefense ?? fighter?.Defense ?? 0,
                "magicResistance" => panel?.BaseMagicResistance ?? fighter?.MagicResistance ?? 0,
                "healingPowerRate" or "moveSpeed" => 1000,
                _ => FighterValue(fighter, key),
            };
        }

        var value = Conditions.Attribute(id, key, original, PassivesOf(id));
        if (key == "magicResistance") return Conditions.CachedAttribute(id, key) ?? Fighter.MagicResistanceLimit(value);
        return Array.IndexOf(NonNegativeKeys, key) >= 0 ? Math.Max(0, value) : value;
    }

    private static int FighterValue(Fighter? fighter, string key) => fighter is null ? 0 : key switch
    {
        "criticalRate" => fighter.CriticalRate,
        "criticalResistance" => fighter.CriticalResistance,
        "criticalDamageResistance" => fighter.CriticalDamageResistance,
        "criticalDamage" => fighter.CriticalDamage,
        "physicalAttack" => fighter.PhysicalAttack,
        "physicalDamageRate" => fighter.PhysicalDamageRate,
        "magicAttack" => fighter.MagicAttack,
        "magicDamageRate" => fighter.MagicDamageRate,
        "conditionalMagicDamageRate" => fighter.ConditionalMagicDamageRate,
        "evasionBonus" => fighter.EvasionBonus,
        "evasionBase" => fighter.EvasionBase,
        "hitBonus" => fighter.HitBonus,
        "hitBase" => fighter.HitBase,
        "defenseRate" => fighter.DefenseRate,
        "weaponBlock" => fighter.WeaponBlock,
        "shieldBlock" => fighter.ShieldBlock,
        _ => 0,
    };

    private List<ItemInstance> EquippedInstances(string id)
    {
        var items = new List<ItemInstance>();
        var bag = id == PlayerCombatId ? _hero?.Bag : _party?.Get(id)?.Bag;
        if (bag is null) return items;

        foreach (var itemId in bag.EquipmentFor(id).Values)
        {
            var entry = bag.Get(itemId);
            if (entry is not null) items.Add(entry);
        }

        return items;
    }

    private IReadOnlyList<AttributeModifier> PassivesOf(string id) => PartyPassives(id);

    private IReadOnlyList<AttributeModifier> PartyPassives(string id)
    {
        var isPlayer = id == PlayerCombatId;
        var member = isPlayer ? null : _party?.Get(id);
        if (!isPlayer && member is null) return [];

        SkillConfiguration? configuration = isPlayer ? _skills : member!.Skills;
        var classId = isPlayer ? _classId : member!.ClassId;
        var panel = isPlayer ? _panel : member!.Panel;
        var health = isPlayer ? _playerHealth : member!.Player.Health;
        if (configuration is null || classId is null || panel is null) return [];

        var weapon = _bag.EquippedItemId(id, "main-hand") is { } main
            ? _loader.Items.Items.GetValueOrDefault(main)?.Kind ?? "unarmed"
            : "unarmed";
        var armor = _bag.EquippedItemId(id, "body") is { } body
            ? _loader.Items.Items.GetValueOrDefault(body)?.Kind ?? string.Empty
            : string.Empty;

        return PartyCombat.MemberCombatModifiers(new MemberCombatModifierInput
        {
            Catalog = _loader.Skills,
            ClassId = classId,
            Loadout = configuration.Draft(_loader.Skills, classId),
            WeaponKind = weapon,
            ArmorKind = armor,
            Health = health,
            MaxHealth = panel.MaxHealth,
            GroupEffects = _session.GroupModifiers(),
            Stealthed = Conditions.HasState(id, "stealthed"),
            Growth = isPlayer ? "hero" : "companion",
        });
    }
}
