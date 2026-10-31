using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 技能触发项（cue）的选人：从 <c>src/domain/combat.ts</c> 的 <c>resolveCueTargets</c>
/// 与 <c>resolveTargetArea</c> 逐条搬过来。原版把这两个函数放在控制器文件里，
/// 这里单独成文件，方便判断「选人」这一层不依赖控制器状态。
/// </summary>
public static class CueTargets
{
    /// <summary>范围选点结果：收集到的目标与被就地改写成的选中目标。</summary>
    public readonly record struct AreaSelection(List<Combatant> Targets, string? SelectedTargetId);

    /// <summary>当前目标即使在候选查询之外也仍然可用。</summary>
    public static AreaSelection ResolveTargetArea(
        Combatant caster,
        Combatant? current,
        IReadOnlyList<Combatant> candidates,
        int rangeUnits,
        Vec2? fallbackCenter = null)
    {
        var pool = current is not null ? new List<Combatant> { current } : candidates.ToList();
        var selection = AttackSplash.SelectCenter(caster, pool, rangeUnits, current?.Id);
        var center = selection.TargetId is not null ? selection.Center : fallbackCenter ?? caster.Position;
        return new AreaSelection(AttackSplash.Targets(caster, center, candidates, rangeUnits), selection.TargetId);
    }

    public static List<Combatant> Resolve(
        SkillEffectCue cue,
        Combatant caster,
        Combatant? selected,
        IReadOnlyList<Combatant> candidates,
        IReadOnlyList<PartyBuffSlot?>? partySlots = null,
        int rangeBonusUnits = 0,
        Func<string, int?>? healScore = null,
        IReadOnlyList<HealSlot>? healCandidates = null) =>
        Resolve(cue.Target, cue.TargetRangePx, cue.TargetRangeMetric, caster, selected, candidates,
            partySlots, rangeBonusUnits, healScore, healCandidates);

    public static List<Combatant> Resolve(
        string target,
        float targetRangePx,
        string? targetRangeMetric,
        Combatant caster,
        Combatant? selected,
        IReadOnlyList<Combatant> candidates,
        IReadOnlyList<PartyBuffSlot?>? partySlots = null,
        int rangeBonusUnits = 0,
        Func<string, int?>? healScore = null,
        IReadOnlyList<HealSlot>? healCandidates = null)
    {
        // 射程加成按原版距离单位给，一个单位 8 像素；只放宽搜索范围，不改变已选定的目标。
        if (rangeBonusUnits > 0) targetRangePx += rangeBonusUnits * 8;

        var slots = partySlots ?? [];

        if (target == "self") return [caster];
        if (target == "none") return [];
        if (target == "party") return PartyBuffTargets.Resolve(caster, slots, (int)MathF.Floor(targetRangePx / 8));

        // 三队伍槽但排除施法者自己：圣徒之牺牲只能保护别的队友。
        if (target == "party-ally")
            return PartyBuffTargets.Resolve(caster, slots, (int)MathF.Floor(targetRangePx / 8))
                .Where(actor => actor.Id != caster.Id).ToList();

        // 治疗只落一个人：按原版评分取最低，取不到就落回施法者自己。
        if (target == "ally-heal")
        {
            var pool = healCandidates ?? BuildHealSlots(slots, healScore);
            return [HealTarget.Select(caster, pool, (int)MathF.Floor(targetRangePx / 8))];
        }

        if (target == "target-area")
            return ResolveTargetArea(caster, selected, candidates, (int)MathF.Floor(targetRangePx / 8)).Targets;

        if (selected is not null && !CombatController.CanTargetCombatant(caster, selected)) selected = null;

        var center = caster.Position;
        var rangeUnits = (int)MathF.Floor(targetRangePx / 8);
        bool WithinRange(Combatant actor) => targetRangeMetric == "octagonal-grid"
            ? BasicAttackRules.TargetDistance(center, actor.Position) / 8 <= rangeUnits
            : MathF.Sqrt(MathF.Pow(center.X - actor.Position.X, 2f) + MathF.Pow(center.Y - actor.Position.Y, 2f)) <=
              targetRangePx;

        if (target is "current" or "enemy") return selected is not null ? [selected] : [];

        var allies = target == "ally";
        return candidates
            .Where(actor => (allies ? actor.Team == caster.Team : actor.Team != caster.Team) &&
                            CombatController.CanTargetCombatant(caster, actor) && WithinRange(actor))
            .ToList();
    }

    private static List<HealSlot> BuildHealSlots(IReadOnlyList<PartyBuffSlot?> slots, Func<string, int?>? healScore)
    {
        var pool = new List<HealSlot>();
        foreach (var slot in slots)
        {
            if (slot is null) continue;
            var score = healScore?.Invoke(slot.Actor.Id);
            if (score is not { } value) continue;
            pool.Add(new HealSlot(slot.Actor, slot.Active, slot.HasDisplay, value));
        }

        return pool;
    }
}
