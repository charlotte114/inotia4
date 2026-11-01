using System.Collections.Generic;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 扰乱被动的候选选取（原版 <c>src/domain/disturbance.ts</c>，整文件）。
/// </summary>
public static class Disturbance
{
    /// <summary>一名候选：身份、阵营、是不是防御者自己的召唤物、有效防御。</summary>
    public interface IActor : IPlacedRect
    {
        string Id { get; }

        bool SameCamp { get; }

        /// <summary>这个对象是防御者自己拥有的召唤物。</summary>
        bool OwnSummon { get; }

        int EffectiveDefense { get; }
    }

    /// <summary>
    /// 原版扰乱候选：遍历活动同阵营对象（排除自己），先过矩形格距这一关（格距 +2 ≤ 64），
    /// 遇到自己拥有的召唤物立刻选它；否则保留有效防御**严格高于**自己且最高者，相等保留先遇到的。
    /// </summary>
    public static string? Candidate(IActor self, IReadOnlyList<IActor> actors, int rangeUnits = 64)
    {
        IActor? best = null;
        foreach (var actor in actors)
        {
            if (actor.Id == self.Id || !actor.SameCamp) continue;
            if (RectDistance.Between(self, actor) + 2 > rangeUnits) continue;
            if (actor.OwnSummon) return actor.Id;
            if (actor.EffectiveDefense <= self.EffectiveDefense) continue;
            if (best is null || actor.EffectiveDefense > best.EffectiveDefense) best = actor;
        }

        return best?.Id;
    }
}
