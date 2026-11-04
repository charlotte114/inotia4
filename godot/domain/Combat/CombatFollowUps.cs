using System;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>私有追击要的外部能力（对照 <c>src/domain/combat-follow-ups.ts</c> 的 CombatFollowUpPort）。</summary>
public interface ICombatFollowUpPort
{
    SkillCatalog Catalog { get; }

    CombatRuntime Runtime { get; }

    /// <summary>施法者的已学配置；不在队伍里的角色返回 <c>null</c>。</summary>
    (string ClassId, SkillLoadout Skills)? Loadout(string id);

    Func<double> Random { get; }

    bool Active();

    Combatant? Actor(string id);

    /// <summary>施法者自身的逐帧雷击（原版走派发器的 casterStrikes）。</summary>
    void CasterStrikes(string casterId, CasterStrikes strikes);

    /// <summary>过渡用的飞行表现端口。</summary>
    ITransitionPort Flight { get; }

    void Execute(string casterId, string? targetId, string skillId, int level, SkillAction action, Vec2? origin);
}

/// <summary>
/// 私有追击沿原版顺序抽样；其延迟与主动作分开持有，不再消耗蓝量和冷却。
/// 地狱之落雷走 <c>followUpAction</c>（等级恒 1），神之定义走 <c>action</c> 并按已学等级。
/// </summary>
public static class CombatFollowUps
{
    public static void Run(string kind, string casterId, string? targetId, ICombatFollowUpPort port)
    {
        var learned = port.Loadout(casterId);
        if (learned is not { } loadout) return;

        var companion = casterId != "player";
        int chance = 0;
        // 原版用 find 取第一条同类反应；重复登记时仍以先出现的那条为准。
        foreach (var reaction in SkillReactions.LearnedReactions(port.Catalog, loadout.ClassId, loadout.Skills, companion))
        {
            if (reaction is LightningOfHellReaction lightning && kind == "lightning-of-hell")
            {
                chance = lightning.ChanceThreshold;
                break;
            }

            if (reaction is GodOfJusticeReaction justice && kind == "god-of-justice")
            {
                chance = justice.ChanceThreshold;
                break;
            }
        }

        if (!(chance > 0) || (int)Math.Floor(port.Random() * 999) + 1 >= chance) return;

        var skillId = kind == "god-of-justice" ? "celestial-lightning" : "lightning-of-hell";
        var level = kind == "god-of-justice" ? loadout.Skills.LevelOf(skillId) : 1;
        if (level < 1) return;

        var definition = port.Catalog.SkillForGrowth(skillId, companion);
        var action = kind == "god-of-justice" ? definition?.Action : definition?.FollowUpAction;
        if (action is null || (kind == "god-of-justice" && (action.CombatUnits?.Count ?? 0) == 0)) return;

        void Settle()
        {
            if (!port.Active()) return;
            var target = port.Actor(targetId ?? "");
            port.Execute(casterId, target?.Id, skillId, level, action, target?.Position);
        }

        if (kind == "god-of-justice")
        {
            if (action.Transition?.CasterStrikes is { } strikes) port.CasterStrikes(casterId, strikes);
            var delay = action.Transition?.SwitchFrame ?? 0;
            if (delay > 0) port.Runtime.Schedule(casterId, delay, Settle);
            else Settle();
        }
        else if (action.Transition is { } transition)
        {
            var caster = port.Actor(casterId);
            if (caster is not null)
                port.Runtime.Transition(casterId, transition, port.Actor(targetId ?? ""), caster.Position,
                    port.Flight, _ => Settle());
        }
        else
        {
            Settle();
        }
    }
}
