using System;
using System.Collections.Generic;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>命中种类 → 原版字符串（<c>miss</c>／<c>hit</c>／<c>critical</c>／<c>weapon-block</c>／<c>shield-block</c>）。</summary>
public static class HitKindNames
{
    public static string Of(HitKind kind) => kind switch
    {
        HitKind.Miss => "miss",
        HitKind.ShieldBlock => "shield-block",
        HitKind.WeaponBlock => "weapon-block",
        HitKind.Critical => "critical",
        _ => "hit",
    };
}

/// <summary>
/// 反应链需要宿主提供的东西（原版 <c>HitReactionPort</c>）。
/// 一半是查属性，一半是「这条支路交给谁去做」——追击、反伤、转移、召唤物主人链。
/// </summary>
public interface IHitReactionPort
{
    CombatConditions Conditions { get; }

    int ActorAttribute(string id, string key);

    void React(SkillReactionEvent action);

    void ReactToBuff(BuffReactionEvent action);

    void LightningOfHellReaction(string casterId, string targetId);

    void GodOfJusticeReaction(string casterId, string targetId);

    void SummonOwnerReactions(AttackContact contact, HitResult hit, string damageKind);

    void DisturbanceReaction(string casterId, string targetId);

    bool PartySide(string id);

    IReadOnlyList<string> ActivePartySlots();

    void PartyRevengeReactions(string casterId, string damageKind, string outcome);

    /// <summary>装备提供的吸血千分率。</summary>
    int EquipmentLifeDrainPerThousand(string id);

    bool IsTwoHanded(string id);

    void MoltenReflection(AttackContact contact, int rate);

    void HolySacrificeTransfer(AttackContact contact, HitResult hit, string damageKind);

    void AttackProc(AttackContact contact, HitResult hit, Vec2? position = null);
}

/// <summary>
/// 一次命中之后的有序反应链（原版 <c>combat-reaction-pipeline.ts</c> 整文件）。
///
/// 每一步的先后都不能挪：骰子是按次序消耗的，挪一步后面的判定就会拿到不同的随机数。
/// 外层命中事务要等整条链跑完才提交死亡检查。
/// </summary>
public static class CombatReactionPipeline
{
    public static void Resolve(
        AttackContact contact,
        HitResult hit,
        string damageKind,
        string actionId,
        IHitReactionPort port,
        Vec2? targetPosition = null)
    {
        var outcome = HitKindNames.Of(hit.Kind);

        port.ReactToBuff(new PhysicalAvoidanceEvent
        {
            OwnerId = contact.TargetId,
            DamageKind = damageKind,
            Outcome = outcome,
        });

        if (damageKind == "physical" && (hit.Kind == HitKind.Miss || hit.Kind == HitKind.WeaponBlock))
        {
            var fortitudeChance = port.ActorAttribute(contact.TargetId, "defenseCooldownResetChance");
            if (fortitudeChance > 0)
            {
                port.React(new PhysicalDefenseInstinctEvent
                {
                    OwnerId = contact.TargetId,
                    OpponentId = contact.CasterId,
                    DamageKind = damageKind,
                    Outcome = outcome,
                    ChanceThreshold = fortitudeChance,
                });
            }
        }

        if (hit.Kind == HitKind.Miss || (damageKind == "magic" && hit.Kind == HitKind.ShieldBlock)) return;

        // 地狱之落雷：魔法暴击的落雷判定在成功链最前，落雷自己的暴击也会再进来。
        if (damageKind == "magic" && hit.Kind == HitKind.Critical)
            port.LightningOfHellReaction(contact.CasterId, contact.TargetId);

        // 神之定义：神圣一击与天罚之锤的暴击也在这里判，两类伤害都算。
        if (hit.Kind == HitKind.Critical && (actionId == "divine-strike" || actionId == "hammer-of-wrath"))
            port.GodOfJusticeReaction(contact.CasterId, contact.TargetId);

        // 召唤物命中的主人链在原版成功函数里，位于受击方扰乱之前；主伤害在整条链之后才提交。
        port.SummonOwnerReactions(contact, hit, damageKind);

        // 扰乱：成功命中之后由受击方抽一次，抽中交给候选去嘲讽攻击者。
        port.DisturbanceReaction(contact.CasterId, contact.TargetId);

        // 血之复仇：同阵营（含队伍召唤物）挨打后，三个活动队伍槽里学过的人各自给自己叠一层。
        if (port.PartySide(contact.TargetId))
            port.PartyRevengeReactions(contact.CasterId, damageKind, outcome);

        if (damageKind == "physical" && hit.Kind == HitKind.WeaponBlock)
        {
            // 原版先处理生存本能的眩晕，再处理绝命格挡的反制减益。
            port.ReactToBuff(new WeaponBlockStunEvent
            {
                OwnerId = contact.TargetId,
                OpponentId = contact.CasterId,
                DamageKind = damageKind,
                Outcome = outcome,
            });
            port.ReactToBuff(new WeaponBlockCounterEvent
            {
                OwnerId = contact.TargetId,
                OpponentId = contact.CasterId,
                DamageKind = damageKind,
                Outcome = outcome,
            });
        }

        if (damageKind == "physical" && (hit.Kind == HitKind.WeaponBlock || hit.Kind == HitKind.ShieldBlock))
            port.React(new PhysicalBlockEvent { OwnerId = contact.TargetId });

        // 技能（不是普攻）的成功命中：魔法之眼在这一步判定，与伤害是否为正无关。
        if (actionId != "basic-attack")
        {
            port.React(new SkillAttackSuccessEvent
            {
                OwnerId = contact.CasterId,
                OpponentId = contact.TargetId,
                DamageKind = damageKind,
                Outcome = outcome,
            });
        }

        // 原版把剑之灵魂与吸血之剑的恢复放在残影之前，所以残影的骰子在这里才消耗。
        port.React(new AttackSuccessEvent
        {
            OwnerId = contact.CasterId,
            OpponentId = contact.TargetId,
            DamageKind = damageKind,
            Outcome = outcome,
            HitDamage = hit.Damage,
            OtherLifeDrainPerThousand = port.EquipmentLifeDrainPerThousand(contact.CasterId),
        });

        if (damageKind == "physical")
        {
            port.React(new PhysicalFlareEvent
            {
                OwnerId = contact.CasterId,
                OpponentId = contact.TargetId,
                DamageKind = damageKind,
                Outcome = outcome,
                Hand = contact.Hand,
            });
        }

        if (damageKind == "physical")
        {
            var armorBreakChance = port.ActorAttribute(contact.CasterId, "armorBreakChance");
            if (armorBreakChance > 0)
            {
                port.React(new PhysicalAttackEffectsEvent
                {
                    OwnerId = contact.CasterId,
                    OpponentId = contact.TargetId,
                    DamageKind = damageKind,
                    Outcome = outcome,
                    ArmorBreakChance = armorBreakChance,
                });
            }

            var bloodThirstChance = port.ActorAttribute(contact.CasterId, "bloodThirstChance");
            if (bloodThirstChance >= 200)
            {
                port.React(new BloodThirstEvent
                {
                    OwnerId = contact.CasterId,
                    OpponentId = contact.TargetId,
                    DamageKind = damageKind,
                    Outcome = outcome,
                    HitDamage = hit.Damage,
                    ChanceThreshold = bloodThirstChance,
                });
            }

            foreach (var reaction in port.Conditions.BuffReactions(contact.CasterId))
            {
                if (reaction.Kind != "physical-success-party") continue;
                port.ReactToBuff(new PhysicalSuccessPartyEvent
                {
                    OwnerId = contact.CasterId,
                    DamageKind = damageKind,
                    Outcome = outcome,
                    PartyIds = port.ActivePartySlots(),
                });
                break;
            }

            var revengeChance = port.ActorAttribute(contact.TargetId, "revengeChance");
            if (revengeChance > 0)
            {
                port.React(new PhysicalRevengeEvent
                {
                    OwnerId = contact.TargetId,
                    OpponentId = contact.CasterId,
                    DamageKind = damageKind,
                    Outcome = outcome,
                    ChanceThreshold = revengeChance,
                });
            }

            var cooldownResetChance = port.ActorAttribute(contact.CasterId, "cooldownResetChance");
            if (cooldownResetChance > 0)
            {
                port.React(new PhysicalInstinctEvent
                {
                    OwnerId = contact.CasterId,
                    OpponentId = contact.TargetId,
                    DamageKind = damageKind,
                    Outcome = outcome,
                    ChanceThreshold = cooldownResetChance,
                    MainHandTwoHanded = port.IsTwoHanded(contact.CasterId),
                });
            }

            var reflectionRate = port.ActorAttribute(contact.TargetId, "moltenReflectionPerThousand");
            if (reflectionRate > 0) port.MoltenReflection(contact, reflectionRate);

            port.ReactToBuff(new PhysicalSuccessThreatEvent
            {
                OwnerId = contact.CasterId,
                OpponentId = contact.TargetId,
                DamageKind = damageKind,
                Outcome = outcome,
                HitDamage = hit.Damage,
            });
        }

        port.React(new AttackEffectsEvent
        {
            OwnerId = contact.CasterId,
            OpponentId = contact.TargetId,
            DamageKind = damageKind,
            Outcome = outcome,
            ActionId = actionId,
            HasMoltenArmor = port.ActorAttribute(contact.CasterId, "moltenReflectionPerThousand") > 0,
        });

        // 圣徒之牺牲：原版在灼热反伤之后、黑暗之怒与灵魂之刃回蓝之前切走转移量。
        port.HolySacrificeTransfer(contact, hit, damageKind);

        if (damageKind == "physical")
            port.React(new PhysicalHitReceivedEvent { OwnerId = contact.TargetId });

        // 灵魂之刃的回魔在原版位于黑暗之怒之后、正伤门与属性攻击之前。
        port.ReactToBuff(new PhysicalSuccessEvent
        {
            OwnerId = contact.CasterId,
            DamageKind = damageKind,
            Outcome = outcome,
        });

        if (hit.Damage > 0) port.Conditions.RemoveState(contact.TargetId, "sleep");

        port.AttackProc(contact, hit, targetPosition);
    }
}
