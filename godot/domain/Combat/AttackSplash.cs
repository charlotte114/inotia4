using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 范围普攻／目标区域技能的选点与收集
/// （原版 <c>src/domain/attack-splash.ts</c>，整文件）。
/// </summary>
public static class AttackSplash
{
    /// <summary>选点结果：中心、被选中的目标、以及这一次是否消耗了凝视目标。</summary>
    public readonly record struct SplashSelection(Vec2 Center, string? TargetId, bool ConsumedGaze);

    /// <summary>敌方且可见（隐身的敌人不参与范围收集）。</summary>
    private static bool HostileVisible(Combatant source, Combatant target) =>
        source.Team != target.Team && (target.States is null || !target.States.Contains("stealthed"));

    /// <summary>
    /// 已有目标与凝视目标先判可达性；只有完全没有目标时才按评分搜一次。
    /// </summary>
    public static SplashSelection SelectCenter(
        Combatant source,
        IReadOnlyList<Combatant> candidates,
        int rangeUnits,
        string? currentTargetId = null,
        string? gazeTargetId = null,
        bool retainCurrentTarget = false)
    {
        var current = candidates.FirstOrDefault(target => target.Id == currentTargetId);
        var consumedGaze = gazeTargetId is not null && !(retainCurrentTarget && current is not null);
        Combatant? target = consumedGaze
            ? candidates.FirstOrDefault(value => value.Id == gazeTargetId)
            : current;

        if (target is null && !consumedGaze && current is null)
        {
            var score = 0f;
            var origin = new Vec2((int)source.Position.X, (int)source.Position.Y);
            foreach (var candidate in candidates.Take(100))
            {
                if (!HostileVisible(source, candidate)) continue;
                var position = new Vec2((int)candidate.Position.X, (int)candidate.Position.Y);
                var value = BasicAttackRules.TargetScore(origin, position, source.Facing ?? "south", rangeUnits * 8f);
                if (value > score)
                {
                    target = candidate;
                    score = value;
                }
            }
        }

        if (target is not null &&
            BasicAttackRules.AttackDistance(source.Position, source.Bounds, target.Position, target.Bounds) <= rangeUnits)
            return new SplashSelection(target.Position, target.Id, consumedGaze);

        return new SplashSelection(source.Position, null, consumedGaze);
    }

    /// <summary>按角色池顺序收集敌方脚点范围；免伤目标仍占用名额。</summary>
    public static List<Combatant> Targets(
        Combatant source, Vec2 center, IReadOnlyList<Combatant> candidates, int rangeUnits)
    {
        var selected = new List<Combatant>();
        foreach (var candidate in candidates.Take(100))
        {
            if (!HostileVisible(source, candidate) ||
                BasicAttackRules.TargetDistance(center, candidate.Position) / 8 > rangeUnits)
                continue;

            selected.Add(candidate);
            if (selected.Count == SkillUnitSequence.MaxSkillTargets) break;
        }

        return selected;
    }
}
