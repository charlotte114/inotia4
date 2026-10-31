namespace InotiaStory.Domain.Combat;

/// <summary>
/// 一个治疗候选槽（原版 <c>HealSlot</c>）。
/// <c>Active</c>：仍在场上，HP 归零但还在等判定的也算；
/// <c>HasDisplay</c>：有显示形态才参与候选；
/// <c>Score</c>：原版评分，越低越优先，缺省表示这个槽不参与治疗候选。
/// </summary>
public sealed record HealSlot(Combatant Actor, bool Active, bool HasDisplay, int? Score);

/// <summary>
/// 治疗选人（原版 <c>src/domain/heal-target.ts</c>，整文件）。
/// </summary>
public static class HealTarget
{
    /// <summary>原版治疗选人评分：生命百分比，打出过伤害的角色按 13/10 放大。</summary>
    public static int Score(int health, int maxHealth, bool hasDealtDamage)
    {
        if (maxHealth == 0) return 0;
        return (int)Math.Truncate(
            Math.Truncate(health * 100.0 / maxHealth) * (hasDealtDamage ? 13 : 10) / 10.0);
    }

    /// <summary>
    /// 枚举角色池里同阵营、在场上、有显示形态、矩形格距 +2 不超过范围的角色，
    /// 取评分最低者，相等保留先遇到的；一个都没有时回到施法者自己。
    /// </summary>
    public static Combatant Select(Combatant caster, IReadOnlyList<HealSlot?> slots, int rangeUnits)
    {
        Combatant? best = null;
        var bestScore = int.MaxValue;

        foreach (var slot in slots)
        {
            if (slot is null || !slot.Active || !slot.HasDisplay) continue;
            if (slot.Actor.Team != caster.Team) continue;
            if (slot.Score is not { } score) continue;
            if (RectDistance.Between(caster, slot.Actor) + 2 > rangeUnits) continue;
            if (score < bestScore)
            {
                best = slot.Actor;
                bestScore = score;
            }
        }

        return best ?? caster;
    }
}
