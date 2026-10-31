using System;
using System.Collections.Generic;

namespace InotiaStory.Domain.Combat;

/// <summary>一个结算单元对某个目标的结果。</summary>
public enum SkillUnitOutcome
{
    Success,
    Failure,

    /// <summary>没有尝试：目标已经离开战斗，或同一目标前面已经失败过。</summary>
    Skipped,
}

/// <summary>一条已结算的记录：第几个单元、打在谁身上、结果如何。</summary>
public sealed record ResolvedSkillUnit(int CueIndex, string TargetId, SkillUnitOutcome Outcome);

/// <summary>
/// 一次技能结算的宿主：谁提供目标、怎么结算、结算完做什么。
/// 对应 <c>skill-unit-sequence.ts</c> 的 <c>SkillUnitSequencePort</c>，后两个钩子可省略。
/// </summary>
public interface ISkillUnitSequencePort
{
    /// <summary>这个触发项开始时问一次；选敌与复用由调用方负责。</summary>
    IReadOnlyList<string> Targets(int cueIndex);

    /// <summary>目标选完之后、任何一次尝试之前调用（包括空表或复用的情况）。</summary>
    void Prepare(int cueIndex)
    {
    }

    SkillUnitOutcome Unit(int cueIndex, string targetId);

    /// <summary>下一个目标或下一个触发项之前调用，跳过时也会调。</summary>
    void Resolved(ResolvedSkillUnit result)
    {
    }
}

/// <summary>
/// 按「单元 → 目标」两层展开一次技能结算。对应 <c>resolveSkillUnitSequence</c>。
///
/// 同一目标在一个单元里失败之后，后续单元直接跳过它——但设置／清除属性的单元不受这条限制
/// （它们不是命中判定）。一次结算最多处理 16 个目标，重复命中的目标同样占名额。
/// </summary>
public static class SkillUnitSequence
{
    /// <summary>一次技能结算最多处理的目标数，包含重复命中的目标。</summary>
    public const int MaxSkillTargets = 16;

    public static List<ResolvedSkillUnit> Resolve(IReadOnlyList<ICombatUnit> units, ISkillUnitSequencePort port)
    {
        var failedTargets = new List<string>();
        var results = new List<ResolvedSkillUnit>();
        for (var cueIndex = 0; cueIndex < units.Count; cueIndex += 1)
        {
            var unit = units[cueIndex];
            var bypassFailure = unit is SetAttributeUnit or ClearAttributeUnit;
            var targets = port.Targets(cueIndex);
            var limit = Math.Min(targets.Count, MaxSkillTargets);
            port.Prepare(cueIndex);
            for (var index = 0; index < limit; index += 1)
            {
                var targetId = targets[index];
                var outcome = !bypassFailure && failedTargets.Contains(targetId)
                    ? SkillUnitOutcome.Skipped
                    : port.Unit(cueIndex, targetId);

                // 无视失败状态的单元可以再次失败；重复的目标同样占用名额。
                if (outcome == SkillUnitOutcome.Failure && failedTargets.Count < MaxSkillTargets)
                    failedTargets.Add(targetId);

                var result = new ResolvedSkillUnit(cueIndex, targetId, outcome);
                results.Add(result);
                port.Resolved(result);
            }
        }

        return results;
    }
}
