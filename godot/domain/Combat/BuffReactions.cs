using System;
using System.Collections.Generic;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 一个「当前生效的增益」在命中链上发出的阶段。对应 <c>src/domain/buff-reactions.ts</c> 的
/// <c>BuffReactionEvent</c>。与技能反应分开：这里的反应来自增益本身，不查已学等级。
/// </summary>
public abstract class BuffReactionEvent
{
    public abstract string Kind { get; }

    public required string OwnerId { get; init; }

    /// <summary><c>physical</c> 或 <c>magic</c>；非物理一律不结算。</summary>
    public string DamageKind { get; init; } = "physical";

    /// <summary><c>miss</c>／<c>hit</c>／<c>critical</c>／<c>weapon-block</c>／<c>shield-block</c>。</summary>
    public string Outcome { get; init; } = "hit";
}

/// <summary>防守方判定结果之后、命中反应链之前。</summary>
public sealed class PhysicalAvoidanceEvent : BuffReactionEvent
{
    public override string Kind => "physical-avoidance";
}

/// <summary>攻击方本次物理命中成立之后；落空不产生该事件，魔法不进入。</summary>
public sealed class PhysicalSuccessEvent : BuffReactionEvent
{
    public override string Kind => "physical-success";
}

/// <summary>受击方以武器格挡住一次物理攻击；减益以受击者为来源施加给攻击方。</summary>
public sealed class WeaponBlockCounterEvent : BuffReactionEvent
{
    public override string Kind => "weapon-block-counter";

    public required string OpponentId { get; init; }
}

/// <summary>武器格挡时的反晕，排在反制减益之前；时长取受击方自身属性。</summary>
public sealed class WeaponBlockStunEvent : BuffReactionEvent
{
    public override string Kind => "weapon-block-stun";

    public required string OpponentId { get; init; }
}

/// <summary>攻击方吸血结算之后；宿主按队伍槽顺序提供仍在战斗中的成员。</summary>
public sealed class PhysicalSuccessPartyEvent : BuffReactionEvent
{
    public override string Kind => "physical-success-party";

    public required IReadOnlyList<string> PartyIds { get; init; }
}

/// <summary>熔岩反应结束后，按本次物理伤害重新分配被击者的仇恨。</summary>
public sealed class PhysicalSuccessThreatEvent : BuffReactionEvent
{
    public override string Kind => "physical-success-threat";

    public required string OpponentId { get; init; }

    public int HitDamage { get; init; }
}

/// <summary>增益反应结算产出的一条命令（原版 <c>BuffReactionCommand</c>）。</summary>
public abstract class BuffReactionCommand
{
    public abstract string Kind { get; }
}

public sealed class ApplyBuffReactionCommand : BuffReactionCommand
{
    public override string Kind => "apply-buff";

    public required string SourceId { get; init; }

    public required string TargetId { get; init; }

    public required BuffReactionBuff Buff { get; init; }
}

public sealed class RestoreBuffManaCommand : BuffReactionCommand
{
    public override string Kind => "restore-mana";

    public required string TargetId { get; init; }

    public required int Amount { get; init; }
}

public sealed class PlayBuffReactionEffectCommand : BuffReactionCommand
{
    public override string Kind => "play-effect";

    public required string TargetId { get; init; }

    public required string Effect { get; init; }
}

public sealed class RedistributeThreatCommand : BuffReactionCommand
{
    public override string Kind => "redistribute-threat";

    public required string SourceId { get; init; }

    public required string TargetId { get; init; }

    public required int Damage { get; init; }
}

/// <summary>直接施加一个状态；时长取 <see cref="AttributeOwner"/> 身上的该属性。</summary>
public sealed class ApplyBuffStateCommand : BuffReactionCommand
{
    public override string Kind => "apply-state";

    public required string AttributeOwner { get; init; }

    public required string TargetId { get; init; }

    public required string State { get; init; }

    public required string DurationAttribute { get; init; }
}

/// <summary>
/// 增益反应结算（原版 <c>buff-reactions.ts</c> 整文件）。
/// 输入只包含当前生效的配置；不查已学技能、也不保留母子节点移除关系。
/// </summary>
public static class BuffReactions
{
    /// <summary>三队伍槽（原版 <c>ACTIVE_PARTY_SLOT_COUNT</c>）。</summary>
    public const int ActivePartySlotCount = 3;

    public static IReadOnlyList<BuffReactionCommand> Resolve(
        IReadOnlyList<BuffReaction> reactions, BuffReactionEvent action)
    {
        var commands = new List<BuffReactionCommand>();
        if (action.DamageKind != "physical") return commands;

        switch (action)
        {
            case WeaponBlockStunEvent stun:
            {
                if (stun.Outcome != "weapon-block") return commands;
                foreach (var reaction in reactions)
                {
                    if (reaction is not WeaponBlockStunReaction rule) continue;
                    commands.Add(new ApplyBuffStateCommand
                    {
                        AttributeOwner = stun.OwnerId,
                        TargetId = stun.OpponentId,
                        State = rule.State,
                        DurationAttribute = rule.DurationAttribute,
                    });
                }

                return commands;
            }

            case WeaponBlockCounterEvent counter:
            {
                if (counter.Outcome != "weapon-block") return commands;
                foreach (var reaction in reactions)
                {
                    if (reaction is not WeaponBlockCounterReaction rule) continue;
                    commands.Add(new ApplyBuffReactionCommand
                    {
                        SourceId = counter.OwnerId,
                        TargetId = counter.OpponentId,
                        Buff = rule.Buff,
                    });
                }

                return commands;
            }

            case PhysicalSuccessEvent success:
            {
                if (success.Outcome == "miss") return commands;
                foreach (var reaction in reactions)
                {
                    if (reaction is not ManaOnPhysicalSuccessReaction rule) continue;
                    commands.Add(new RestoreBuffManaCommand
                    {
                        TargetId = success.OwnerId,
                        Amount = rule.Amount,
                    });
                    commands.Add(new PlayBuffReactionEffectCommand
                    {
                        TargetId = success.OwnerId,
                        Effect = rule.Effect,
                    });
                }

                return commands;
            }

            case PhysicalSuccessThreatEvent threat:
            {
                if (threat.Outcome == "miss") return commands;
                foreach (var reaction in reactions)
                {
                    if (reaction is not PhysicalSuccessThreatReaction) continue;
                    commands.Add(new RedistributeThreatCommand
                    {
                        SourceId = threat.OwnerId,
                        TargetId = threat.OpponentId,
                        Damage = threat.HitDamage,
                    });
                }

                return commands;
            }
        }

        // 剩下的两支只按「谁挨了/谁挨打」展开目标：回避类只在未命中或格挡时给防守方，
        // 成功队伍类在命中时给前三槽。
        List<string> targets;
        if (action is PhysicalAvoidanceEvent)
        {
            var avoided = action.Outcome is "miss" or "weapon-block" or "shield-block";
            targets = avoided ? [action.OwnerId] : [];
        }
        else
        {
            targets = [];
            if (action is PhysicalSuccessPartyEvent party && action.Outcome != "miss")
            {
                var count = Math.Min(ActivePartySlotCount, party.PartyIds.Count);
                for (var index = 0; index < count; index += 1) targets.Add(party.PartyIds[index]);
            }
        }

        foreach (var reaction in reactions)
        {
            if (reaction is not IBuffReactionWithBuff holder || reaction.Kind != action.Kind) continue;
            foreach (var targetId in targets)
            {
                commands.Add(new ApplyBuffReactionCommand
                {
                    SourceId = action.OwnerId,
                    TargetId = targetId,
                    Buff = holder.Buff,
                });
            }
        }

        return commands;
    }
}
