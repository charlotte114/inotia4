using System;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 概率门槛与动作单元的等级取值。对应 <c>src/domain/action-state.ts</c>（整文件）。
/// </summary>
public static class ActionStateRules
{
    /// <summary>阈值为 1000 时必成；其余情况对 1–999 的随机整数做严格小于比较。</summary>
    public static bool PassesChanceThreshold(int threshold, Func<double> random) =>
        threshold == 1000 || (int)Math.Floor(random() * 999) + 1 < threshold;

    /// <summary>
    /// 从 <c>state</c> 单元里按等级取一档：门槛过了才施加，时长照配置。
    /// 等级越界时钳到两端；等级表为空则什么也不做（原版取到 <c>undefined</c>）。
    /// </summary>
    public static (bool Applies, int DurationMs) ResolveActionState(StateCombatUnit unit, int rank,
        Func<double> random)
    {
        if (unit.Ranks.Count == 0) return (false, 0);

        var index = Math.Min(unit.Ranks.Count - 1, Math.Max(0, rank - 1));
        var values = unit.Ranks[index];
        return (PassesChanceThreshold(values.ChanceThreshold, random), values.DurationMs);
    }
}
