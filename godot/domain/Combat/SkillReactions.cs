using System;
using System.Collections.Generic;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 一门技能在某一级携带的一条「命中之后追加什么」的规则。
/// 对应 <c>src/domain/skill-reactions.ts</c> 的 <c>SkillReaction</c> 联合类型（二十一种）。
///
/// 原版是字符串判别联合；这里同样一支一个类型，判别键是 <see cref="Kind"/>。
/// 结算见 <see cref="SkillReactions.Resolve"/>。
/// </summary>
public abstract class SkillReaction
{
    public abstract string Kind { get; }
}

/// <summary>带一份子增益的反应（等级越高的那一档优先）。</summary>
public interface ISkillReactionWithBuff
{
    SkillReactionBuff Buff { get; }
}

/// <summary>灵魂之剑：命中抽一次概率，给自己的增益与两道特效。</summary>
public sealed class SoulSwordReaction : SkillReaction
{
    public override string Kind => "soul-sword";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }

    /// <summary>子增益来自这一门已学被动（原版固定 <c>dark-strike</c>）。</summary>
    [System.Text.Json.Serialization.JsonPropertyName("buffFromLearnedSkill")]
    public required string BuffFromLearnedSkill { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("physicalEffects")]
    public required IReadOnlyList<string> PhysicalEffects { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("magicEffects")]
    public required IReadOnlyList<string> MagicEffects { get; init; }
}

/// <summary>血之剑：物理命中按伤害的千分率回血，不抽概率。</summary>
public sealed class BloodSwordReaction : SkillReaction
{
    public override string Kind => "blood-sword";

    [System.Text.Json.Serialization.JsonPropertyName("lifeDrainPerThousand")]
    public required int LifeDrainPerThousand { get; init; }
}

/// <summary>愤怒之盾：格挡成功即给。</summary>
public sealed class ShieldOfRageReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "shield-of-rage";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>痛苦火焰：成功命中后抽概率，命中火焰风暴或身上有熔岩护甲才施加。</summary>
public sealed class FlaresOfPainReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "flares-of-pain";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>黑暗之怒：受击后抽概率给自己。</summary>
public sealed class WrathOfDarknessReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "wrath-of-darkness";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>暗之感知：隐身被打破时无条件给自己。</summary>
public sealed class DarkSenseReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "dark-sense";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>破甲：物理命中按施法者的破甲概率抽一次，给受击者。</summary>
public sealed class ArmorPenetrationReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "armor-penetration";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>复仇化身：被打之后抽概率给自己。</summary>
public sealed class RevengeIncarnateReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "revenge-incarnate";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>嗜血：物理命中抽概率吸血并回魔；两段特效由宿主播放。</summary>
public sealed class BloodThirstReaction : SkillReaction
{
    public override string Kind => "blood-thirst";

    [System.Text.Json.Serialization.JsonPropertyName("lifeEffect")]
    public required string LifeEffect { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("manaEffect")]
    public required string ManaEffect { get; init; }
}

/// <summary>残影：命中抽概率进入隐身；没学过残影时用固定那份增益。</summary>
public sealed class FlareReaction : SkillReaction
{
    public override string Kind => "flare";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("offhandChanceThreshold")]
    public required int OffhandChanceThreshold { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("stealthFromLearnedSkill")]
    public required string StealthFromLearnedSkill { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("effect")]
    public required string Effect { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("unlearnedStealth")]
    public required SkillReactionBuff UnlearnedStealth { get; init; }
}

/// <summary>机灵鬼：召唤物物理命中抽概率，抽中就把主人的技能冷却清零。</summary>
public sealed class CleverFellowReaction : SkillReaction
{
    public override string Kind => "clever-fellow";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }
}

/// <summary>吸血脚爪：召唤物命中后给主人回定值魔力。</summary>
public sealed class OwnerManaRestoreReaction : SkillReaction
{
    public override string Kind => "owner-mana-restore";

    [System.Text.Json.Serialization.JsonPropertyName("amount")]
    public required int Amount { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("effect")]
    public required string Effect { get; init; }
}

/// <summary>信念之盾：武器或盾格挡后给固定三槽各施加一层。</summary>
public sealed class ShieldOfTrustReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "shield-of-trust";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>血之复仇：同阵营挨打后，学过的人各自给自己叠一层。</summary>
public sealed class BloodRevengeReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "blood-revenge";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>破灭之魔甲：只提供子增益本体，何时建它由魔甲的接受结果决定。</summary>
public sealed class BardOfDestructionReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "bard-of-destruction";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>深呼吸：只提供子增益本体，由隐之觉醒的接受结果决定何时建它。</summary>
public sealed class DeepBreathReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "deep-breath";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>狙击：只提供子增益本体，由埋伏的接受结果决定何时建它。</summary>
public sealed class SnipingReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "sniping";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>凝神之咒：直接治疗被接受之后按概率给受术者一层。</summary>
public sealed class OrdinationPrayerReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "ordination-prayer";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>魔法之眼：技能命中成功后给受击者一层魔抗削减，不抽概率也不看伤害。</summary>
public sealed class MagicInsightReaction : SkillReaction, ISkillReactionWithBuff
{
    public override string Kind => "magic-insight";

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>扰乱：受击方抽一次，抽中让同阵营里更扛打的人去拉走攻击者。</summary>
public sealed class DisturbanceReaction : SkillReaction
{
    public override string Kind => "disturbance";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }
}

/// <summary>地狱之落雷：魔法暴击后抽一次，追加私有追击。</summary>
public sealed class LightningOfHellReaction : SkillReaction
{
    public override string Kind => "lightning-of-hell";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }
}

/// <summary>神之定义：神圣一击与天罚之锤暴击后抽一次，追加天界之雷。</summary>
public sealed class GodOfJusticeReaction : SkillReaction
{
    public override string Kind => "god-of-justice";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public required int ChanceThreshold { get; init; }
}

/// <summary>
/// 一次命中链上的一个反应阶段。原版在「提交主伤害之前」按攻击顺序依次发出这些阶段，
/// 每个阶段只结算属于它的反应。对应 <c>SkillReactionEvent</c>。
/// </summary>
public abstract class SkillReactionEvent
{
    public abstract string Kind { get; }

    [System.Text.Json.Serialization.JsonPropertyName("ownerId")]
    public required string OwnerId { get; init; }
}

/// <summary>带「谁打谁、什么伤害、什么结果」的那一类阶段。</summary>
public abstract class AttackReactionEvent : SkillReactionEvent
{
    public string OpponentId { get; init; } = string.Empty;

    /// <summary><c>physical</c> 或 <c>magic</c>。</summary>
    public string DamageKind { get; init; } = "physical";

    /// <summary><c>miss</c>／<c>hit</c>／<c>critical</c>／<c>weapon-block</c>／<c>shield-block</c>。</summary>
    public string Outcome { get; init; } = "hit";
}

/// <summary>命中成立之后（物理与魔法都进）。</summary>
public sealed class AttackSuccessEvent : AttackReactionEvent
{
    public override string Kind => "attack-success";

    [System.Text.Json.Serialization.JsonPropertyName("hitDamage")]
    public int HitDamage { get; init; }

    /// <summary>装备提供的吸血千分率，与血之剑相加。</summary>
    [System.Text.Json.Serialization.JsonPropertyName("otherLifeDrainPerThousand")]
    public int OtherLifeDrainPerThousand { get; init; }
}

/// <summary>物理命中之后的破甲判定。</summary>
public sealed class PhysicalAttackEffectsEvent : AttackReactionEvent
{
    public override string Kind => "physical-attack-effects";

    [System.Text.Json.Serialization.JsonPropertyName("armorBreakChance")]
    public int ArmorBreakChance { get; init; }
}

/// <summary>受击方的复仇判定。</summary>
public sealed class PhysicalRevengeEvent : AttackReactionEvent
{
    public override string Kind => "physical-revenge";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public int ChanceThreshold { get; init; }
}

/// <summary>攻击方的本能判定：双手武器时阈值按 15/10 放大。</summary>
public sealed class PhysicalInstinctEvent : AttackReactionEvent
{
    public override string Kind => "physical-instinct";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public int ChanceThreshold { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("mainHandTwoHanded")]
    public bool MainHandTwoHanded { get; init; }
}

/// <summary>防御方的本能判定：物理落空或武器格挡后抽一次。</summary>
public sealed class PhysicalDefenseInstinctEvent : AttackReactionEvent
{
    public override string Kind => "physical-defense-instinct";

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public int ChanceThreshold { get; init; }
}

/// <summary>残影判定；副手先抽额外那一档。</summary>
public sealed class PhysicalFlareEvent : AttackReactionEvent
{
    public override string Kind => "physical-flare";

    [System.Text.Json.Serialization.JsonPropertyName("hand")]
    public string? Hand { get; init; }
}

/// <summary>嗜血判定。</summary>
public sealed class BloodThirstEvent : AttackReactionEvent
{
    public override string Kind => "blood-thirst";

    [System.Text.Json.Serialization.JsonPropertyName("hitDamage")]
    public int HitDamage { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("chanceThreshold")]
    public int ChanceThreshold { get; init; }
}

/// <summary>动作级追加效果判定（痛苦火焰）。</summary>
public sealed class AttackEffectsEvent : AttackReactionEvent
{
    public override string Kind => "attack-effects";

    [System.Text.Json.Serialization.JsonPropertyName("actionId")]
    public required string ActionId { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("hasMoltenArmor")]
    public bool HasMoltenArmor { get; init; }
}

/// <summary>主人召唤物命中的主人链。</summary>
public sealed class SummonAttackSuccessEvent : AttackReactionEvent
{
    public override string Kind => "summon-attack-success";
}

/// <summary>主人召唤物的物理命中（机灵鬼）。</summary>
public sealed class SummonPhysicalSuccessEvent : AttackReactionEvent
{
    public override string Kind => "summon-physical-success";
}

/// <summary>格挡成功（物理武器格挡或盾格挡）。</summary>
public sealed class PhysicalBlockEvent : SkillReactionEvent
{
    public override string Kind => "physical-block";
}

/// <summary>熔岩反伤结算完成。</summary>
public sealed class MoltenReflectionCompletedEvent : SkillReactionEvent
{
    public override string Kind => "molten-reflection-completed";

    public string OpponentId { get; init; } = string.Empty;
}

/// <summary>挨了一次物理命中（黑暗之怒）。</summary>
public sealed class PhysicalHitReceivedEvent : SkillReactionEvent
{
    public override string Kind => "physical-hit-received";
}

/// <summary>同阵营挨打（血之复仇）。</summary>
public sealed class BloodRevengeEvent : AttackReactionEvent
{
    public override string Kind => "blood-revenge";
}

/// <summary>动作打断了隐身（暗之感知）。</summary>
public sealed class ActionStealthBreakEvent : SkillReactionEvent
{
    public override string Kind => "action-stealth-break";
}

/// <summary>直接治疗被接受之后（满血也算）。</summary>
public sealed class DirectHealAcceptedEvent : SkillReactionEvent
{
    public override string Kind => "direct-heal-accepted";

    [System.Text.Json.Serialization.JsonPropertyName("targetId")]
    public required string TargetId { get; init; }
}

/// <summary>技能（不是普攻）的成功命中（魔法之眼）。</summary>
public sealed class SkillAttackSuccessEvent : AttackReactionEvent
{
    public override string Kind => "skill-attack-success";
}

/// <summary>反应结算产出的一条命令。施加与排期都归宿主（原版 <c>SkillReactionCommand</c>）。</summary>
public abstract class SkillReactionCommand
{
    public abstract string Kind { get; }
}

public sealed class ApplyReactionBuffCommand : SkillReactionCommand
{
    public override string Kind => "apply-buff";

    [System.Text.Json.Serialization.JsonPropertyName("sourceId")]
    public required string SourceId { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("targetId")]
    public required string TargetId { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

/// <summary>接收者是固定三槽的一批角色，由宿主展开成逐个 <see cref="ApplyReactionBuffCommand"/>。</summary>
public sealed class ApplyPartyBuffCommand : SkillReactionCommand
{
    public override string Kind => "apply-party-buff";

    [System.Text.Json.Serialization.JsonPropertyName("sourceId")]
    public required string SourceId { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("buff")]
    public required SkillReactionBuff Buff { get; init; }
}

public sealed class RestoreReactionHealthCommand : SkillReactionCommand
{
    public override string Kind => "restore-health";

    [System.Text.Json.Serialization.JsonPropertyName("targetId")]
    public required string TargetId { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("amount")]
    public required int Amount { get; init; }
}

public sealed class RestoreReactionManaCommand : SkillReactionCommand
{
    public override string Kind => "restore-mana";

    [System.Text.Json.Serialization.JsonPropertyName("targetId")]
    public required string TargetId { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("amount")]
    public required int Amount { get; init; }
}

public sealed class ResetReactionCooldownsCommand : SkillReactionCommand
{
    public override string Kind => "reset-skill-cooldowns";

    [System.Text.Json.Serialization.JsonPropertyName("targetId")]
    public required string TargetId { get; init; }
}

public sealed class PlayReactionEffectCommand : SkillReactionCommand
{
    public override string Kind => "play-effect";

    [System.Text.Json.Serialization.JsonPropertyName("targetId")]
    public required string TargetId { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("effect")]
    public required string Effect { get; init; }
}

/// <summary>宿主提供给反应结算的两件事：骰子与「已学被动对应的那份增益」。</summary>
public interface ISkillReactionPorts
{
    double Random();

    SkillReactionBuff? LearnedBuff(string ownerId, string skill);
}

/// <summary>
/// 反应结算（原版 <c>skill-reactions.ts</c> 整文件）。
///
/// 这一层不查已学等级、不施加增益、也不排增益到期；它只把「哪个阶段、抽中了没有」
/// 翻译成一串命令，施加与排期归宿主。
/// </summary>
public static class SkillReactions
{
    /// <summary>
    /// 学过的技能带来的反应表（原版 <c>learnedSkillReactions</c>）：
    /// 按职业技能表顺序遍历，取「等级那一档」的反应，等级超出时用最后一档。
    /// </summary>
    public static IReadOnlyList<SkillReaction> LearnedReactions(
        SkillCatalog catalog, string classId, SkillLoadout loadout, bool companion = false)
    {
        var list = new List<SkillReaction>();
        foreach (var id in catalog.SkillsOf(classId))
        {
            var level = loadout.Levels.GetValueOrDefault(id);
            if (level <= 0) continue;
            if (!catalog.Skills.TryGetValue(id, out var skill)) continue;
            var ranks = catalog.SkillForGrowth(id, companion).ReactionsByRank;
            if (ranks is null) continue;
            var picked = ranks[Math.Min(level, ranks.Count) - 1];
            if (picked is null) continue;
            list.AddRange(picked);
        }

        return list;
    }

    /// <summary>
    /// 一门技能在任意等级上会用到的全部特效名（原版 <c>skillReactionEffects</c>）。
    /// 资源清单要在建目录时就收齐，所以逐档遍历而不是只看当前等级。
    /// </summary>
    public static IReadOnlyList<string> Effects(SkillDefinition skill)
    {
        var names = new List<string>();
        void Add(string name)
        {
            if (!names.Contains(name)) names.Add(name);
        }

        foreach (var rank in skill.ReactionsByRank ?? [])
        {
            foreach (var reaction in rank ?? [])
            {
                switch (reaction)
                {
                    case SoulSwordReaction soul:
                        foreach (var name in soul.PhysicalEffects) Add(name);
                        foreach (var name in soul.MagicEffects) Add(name);
                        break;
                    case BloodSwordReaction:
                        Add("life-drain");
                        break;
                    case BloodThirstReaction thirst:
                        Add(thirst.LifeEffect);
                        Add(thirst.ManaEffect);
                        break;
                    case FlareReaction flare:
                        Add(flare.Effect);
                        foreach (var name in SkillActionRules.BuffEffectNames(flare.UnlearnedStealth.Effect)) Add(name);
                        break;
                    case CleverFellowReaction:
                    case DisturbanceReaction:
                    case LightningOfHellReaction:
                    case GodOfJusticeReaction:
                        break;
                    case OwnerManaRestoreReaction mana:
                        Add(mana.Effect);
                        break;
                    case ISkillReactionWithBuff holder:
                        foreach (var name in SkillActionRules.BuffEffectNames(holder.Buff.Effect)) Add(name);
                        break;
                }
            }
        }

        return names;
    }

    /// <summary>概率门槛：1000 以内、且严格小于阈值才算抽中（原版 <c>succeeds</c>）。</summary>
    public static bool Succeeds(int threshold, double random) =>
        threshold > 0 && Math.Floor(random * 999) + 1 < threshold;

    /// <summary>成功命中：落空不算；魔法被盾挡也不算。</summary>
    public static bool SuccessfulAttack(AttackReactionEvent attack) =>
        attack.Outcome != "miss" && !(attack.DamageKind == "magic" && attack.Outcome == "shield-block");

    /// <summary>
    /// 嗜血反应（原版 <c>executeBloodThirstReaction</c>）：先恢复生命并播特效，
    /// 再读当前的回魔属性决定要不要回魔——顺序不能反，属性可能被刚才那段改变。
    /// </summary>
    public static void ExecuteBloodThirst(
        BloodThirstEvent action,
        Func<double> random,
        Func<int> lifeDrainPerThousand,
        Func<int> manaRecovery,
        Action<SkillReactionCommand> apply)
    {
        if (action.DamageKind != "physical" || !SuccessfulAttack(action)) return;
        if (action.ChanceThreshold < 200 || !Succeeds(action.ChanceThreshold, random())) return;

        var rate = Math.Max(0, lifeDrainPerThousand());
        apply(new RestoreReactionHealthCommand
        {
            TargetId = action.OwnerId,
            Amount = (int)Math.Truncate(action.HitDamage * (long)rate / 1000.0),
        });
        apply(new PlayReactionEffectCommand { TargetId = action.OwnerId, Effect = "life-drain" });

        var mana = manaRecovery();
        if (mana <= 0) return;
        apply(new RestoreReactionManaCommand { TargetId = action.OwnerId, Amount = mana });
        apply(new PlayReactionEffectCommand { TargetId = action.OwnerId, Effect = "mana-recovery" });
    }

    /// <summary>只结算这一阶段；施加命令与增益排期归宿主（原版 <c>resolveSkillReactions</c>）。</summary>
    public static IReadOnlyList<SkillReactionCommand> Resolve(
        IReadOnlyList<SkillReaction> reactions, SkillReactionEvent action, ISkillReactionPorts ports)
    {
        var commands = new List<SkillReactionCommand>();

        void Apply(SkillReactionBuff buff, string targetId) => commands.Add(new ApplyReactionBuffCommand
        {
            SourceId = action.OwnerId,
            TargetId = targetId,
            Buff = buff,
        });

        void Effect(string targetId, string effect) =>
            commands.Add(new PlayReactionEffectCommand { TargetId = targetId, Effect = effect });

        switch (action)
        {
            case AttackSuccessEvent success:
            {
                if (!SuccessfulAttack(success)) return commands;

                foreach (var reaction in reactions)
                {
                    if (reaction is not SoulSwordReaction soul) continue;
                    if (!Succeeds(soul.ChanceThreshold, ports.Random())) continue;

                    var buff = ports.LearnedBuff(success.OwnerId, soul.BuffFromLearnedSkill);
                    if (buff is not null) Apply(buff, success.OwnerId);

                    var effects = success.DamageKind == "physical" ? soul.PhysicalEffects : soul.MagicEffects;
                    foreach (var name in effects) Effect(success.OwnerId, name);
                }

                if (success.DamageKind != "physical") break;

                var rate = success.OtherLifeDrainPerThousand;
                foreach (var reaction in reactions)
                    if (reaction is BloodSwordReaction sword) rate += sword.LifeDrainPerThousand;

                if (rate <= 0) break;
                commands.Add(new RestoreReactionHealthCommand
                {
                    TargetId = success.OwnerId,
                    Amount = (int)Math.Truncate(success.HitDamage * (long)rate / 1000.0),
                });
                Effect(success.OwnerId, "life-drain");
                break;
            }

            case PhysicalAttackEffectsEvent effects:
            {
                if (effects.DamageKind != "physical" || !SuccessfulAttack(effects)) return commands;
                if (!Succeeds(effects.ArmorBreakChance, ports.Random())) return commands;
                var buff = ports.LearnedBuff(effects.OwnerId, "armor-penetration");
                if (buff is not null) Apply(buff, effects.OpponentId);
                break;
            }

            case PhysicalRevengeEvent revenge:
            {
                if (revenge.DamageKind != "physical" || !SuccessfulAttack(revenge)) return commands;
                if (!Succeeds(revenge.ChanceThreshold, ports.Random())) return commands;
                var buff = ports.LearnedBuff(revenge.OwnerId, "revenge-incarnate");
                if (buff is not null) Apply(buff, revenge.OwnerId);
                break;
            }

            case SummonAttackSuccessEvent summon:
            {
                // 吸血脚爪：物理或魔法成功（魔法盾挡不算）都按固定值给主人回魔，不抽概率、正值才执行。
                if (!SuccessfulAttack(summon)) return commands;
                foreach (var reaction in reactions)
                {
                    if (reaction is not OwnerManaRestoreReaction mana || mana.Amount <= 0) continue;
                    commands.Add(new RestoreReactionManaCommand
                    {
                        TargetId = summon.OwnerId,
                        Amount = mana.Amount,
                    });
                    Effect(summon.OwnerId, mana.Effect);
                }

                break;
            }

            case SummonPhysicalSuccessEvent clever:
            {
                if (clever.DamageKind != "physical" || !SuccessfulAttack(clever)) return commands;
                foreach (var reaction in reactions)
                {
                    if (reaction is not CleverFellowReaction fellow || fellow.ChanceThreshold <= 0) continue;
                    if (!Succeeds(fellow.ChanceThreshold, ports.Random())) continue;
                    commands.Add(new ResetReactionCooldownsCommand { TargetId = clever.OwnerId });
                }

                break;
            }

            case PhysicalInstinctEvent instinct:
            {
                if (instinct.DamageKind != "physical" || !SuccessfulAttack(instinct)) break;
                if (instinct.ChanceThreshold <= 0) break;
                // 双手武器的概率按 15/10 放大，其余照原值。
                var threshold = instinct.MainHandTwoHanded
                    ? (int)Math.Truncate(instinct.ChanceThreshold * 15 / 10.0)
                    : instinct.ChanceThreshold;
                if (!Succeeds(threshold, ports.Random())) break;
                commands.Add(new ResetReactionCooldownsCommand { TargetId = instinct.OwnerId });
                break;
            }

            case PhysicalFlareEvent flare:
            {
                // 副手先抽额外阈值、失败再抽一般阈值；两者为 0 也照抽，所以不经过 Succeeds 的短路。
                if (flare.DamageKind != "physical" || !SuccessfulAttack(flare)) break;

                int Draw() => (int)Math.Floor(ports.Random() * 999) + 1;

                var flares = new List<FlareReaction>();
                foreach (var reaction in reactions)
                    if (reaction is FlareReaction item) flares.Add(item);

                // 原版这一段无条件抽样：没学残影时阈值是 0，骰子照样消耗，
                // 后面的反伤扩散、痛苦火焰与黑暗之怒才会拿到同一序号。
                if (flares.Count == 0)
                {
                    if (flare.Hand == "offhand") Draw();
                    Draw();
                    return commands;
                }

                foreach (var reaction in flares)
                {
                    var gained = flare.Hand == "offhand"
                        ? Draw() < reaction.OffhandChanceThreshold || Draw() < reaction.ChanceThreshold
                        : Draw() < reaction.ChanceThreshold;
                    if (!gained) continue;

                    var learned = ports.LearnedBuff(flare.OwnerId, reaction.StealthFromLearnedSkill);
                    commands.Add(new ApplyReactionBuffCommand
                    {
                        SourceId = flare.OwnerId,
                        TargetId = flare.OwnerId,
                        Buff = learned ?? reaction.UnlearnedStealth,
                    });
                    Effect(flare.OwnerId, reaction.Effect);
                }

                break;
            }

            case PhysicalDefenseInstinctEvent defense:
            {
                // 防御方的物理落空或武器格挡：阈值来自被动写入，非零才抽样，严格小于才触发。
                if (defense.DamageKind != "physical") break;
                if (defense.Outcome != "miss" && defense.Outcome != "weapon-block") break;
                if (!Succeeds(defense.ChanceThreshold, ports.Random())) break;
                commands.Add(new ResetReactionCooldownsCommand { TargetId = defense.OwnerId });
                break;
            }

            case PhysicalBlockEvent block:
            {
                foreach (var reaction in reactions)
                {
                    if (reaction is ShieldOfRageReaction rage) Apply(rage.Buff, block.OwnerId);
                    // 信念之盾发给固定三槽；具体是哪三个由宿主按队伍状态展开（见 apply-party-buff）。
                    else if (reaction is ShieldOfTrustReaction trust)
                        commands.Add(new ApplyPartyBuffCommand
                        {
                            SourceId = block.OwnerId,
                            Buff = trust.Buff,
                        });
                }

                break;
            }

            case AttackEffectsEvent effects:
            {
                if (!SuccessfulAttack(effects)) return commands;
                foreach (var reaction in reactions)
                {
                    if (reaction is not FlaresOfPainReaction pain) continue;
                    if (!Succeeds(pain.ChanceThreshold, ports.Random())) continue;
                    // 概率先抽，再判动作与熔岩护甲。
                    if (effects.ActionId == "firestorm" || effects.HasMoltenArmor)
                        Apply(pain.Buff, effects.OpponentId);
                }

                break;
            }

            case MoltenReflectionCompletedEvent molten:
            {
                foreach (var reaction in reactions)
                    if (reaction is FlaresOfPainReaction pain &&
                        Succeeds(pain.ChanceThreshold, ports.Random()))
                        Apply(pain.Buff, molten.OpponentId);
                break;
            }

            case ActionStealthBreakEvent stealth:
            {
                foreach (var reaction in reactions)
                    if (reaction is DarkSenseReaction sense) Apply(sense.Buff, stealth.OwnerId);
                break;
            }

            case SkillAttackSuccessEvent skill:
            {
                if (!SuccessfulAttack(skill)) return commands;
                foreach (var reaction in reactions)
                    if (reaction is MagicInsightReaction insight) Apply(insight.Buff, skill.OpponentId);
                break;
            }

            case DirectHealAcceptedEvent heal:
            {
                foreach (var reaction in reactions)
                    if (reaction is OrdinationPrayerReaction prayer &&
                        Succeeds(prayer.ChanceThreshold, ports.Random()))
                        Apply(prayer.Buff, heal.TargetId);
                break;
            }

            case PhysicalHitReceivedEvent received:
            {
                foreach (var reaction in reactions)
                    if (reaction is WrathOfDarknessReaction wrath &&
                        Succeeds(wrath.ChanceThreshold, ports.Random()))
                        Apply(wrath.Buff, received.OwnerId);
                break;
            }

            case BloodRevengeEvent revenge:
            {
                // 没有概率抽样：成功的物理或非盾挡魔法落在同阵营身上，学过的人各叠一层，来源就是自己。
                if (!SuccessfulAttack(revenge)) return commands;
                foreach (var reaction in reactions)
                    if (reaction is BloodRevengeReaction blood) Apply(blood.Buff, revenge.OwnerId);
                break;
            }
        }

        return commands;
    }
}
