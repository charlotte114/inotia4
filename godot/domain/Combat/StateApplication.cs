using System;
using System.Collections.Generic;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 目标的固有状态规则；装备免疫和实时抵抗数值由调用方另行提供。
/// 对应 <c>src/domain/state-application.ts</c> 的 <c>StateApplicationRules</c>。
/// </summary>
public sealed class StateApplicationRules
{
    public bool ImmuneToAllStates { get; init; }

    public IReadOnlyList<string>? ImmuneStates { get; init; }

    /// <summary>时长折算：1 或 0.5（原版是 <c>1|0.5</c> 联合类型）。</summary>
    public double DurationScale { get; init; } = 1;

    /// <summary>按状态分别给增益时长折算；缺省一律 1。</summary>
    public IReadOnlyDictionary<string, double>? BuffDurationScaleByState { get; init; }

    /// <summary>帧龄折算：1 或 0.5。</summary>
    public double FrameDurationScale { get; init; } = 1;
}

/// <summary>
/// 一次状态施加的请求。原版是「公共字段 + <c>kind</c> 判别」的交叉类型：
/// <c>action</c> 带概率门槛（来自动作单元），<c>buff</c> 没有门槛（增益附带的必定尝试）。
/// </summary>
public sealed class StateApplicationRequest
{
    public required string State { get; init; }

    /// <summary><c>hostile</c>／<c>friendly</c>／<c>none</c>；<c>none</c> 表示没有来源（动作单元直接失败）。</summary>
    public required string SourceRelation { get; init; }

    /// <summary><c>action</c> 或 <c>buff</c>。</summary>
    public required string Kind { get; init; }

    public StateApplicationRules? Rules { get; init; }

    /// <summary>装备或被动给的专项免疫值；大于 0 就免疫该状态。</summary>
    public int? SpecificImmunityValue { get; init; }

    /// <summary>实时抵抗阈値（千分比），只对敌对来源生效。</summary>
    public int? ResistanceThreshold { get; init; }

    /// <summary><c>action</c> 专用：命中门槛。</summary>
    public int ChanceThreshold { get; init; }

    public bool IsAction => Kind == "action";
}

/// <summary>
/// 状态施加的决定。只有 <c>allowed</c> 为真时其余三项才有意义：
/// 三个折算分别作用于状态时长、增益时长与帧龄。
/// </summary>
public sealed record StateApplicationDecision(
    bool Allowed,
    string? Reason,
    double DurationScale,
    double BuffDurationScale,
    double FrameDurationScale)
{
    public static StateApplicationDecision Reject(string reason) => new(false, reason, 1, 1, 1);

    public static StateApplicationDecision Accept(double durationScale, double buffDurationScale,
        double frameDurationScale) => new(true, null, durationScale, buffDurationScale, frameDurationScale);
}

/// <summary>
/// 状态施加的准入判定。对应 <c>resolveStateApplication</c>：只决定能否进入状态创建，
/// 刷新、来源关联和节点分配由状态容器（<see cref="CombatConditions"/>）负责。
/// </summary>
public static class StateApplication
{
    public static StateApplicationDecision Resolve(StateApplicationRequest request, Func<double> random)
    {
        if (request.IsAction)
        {
            if (request.SourceRelation == "none") return StateApplicationDecision.Reject("missing-source");
            if (!ActionStateRules.PassesChanceThreshold(request.ChanceThreshold, random))
                return StateApplicationDecision.Reject("chance");
        }

        var rules = request.Rules;
        if (rules?.ImmuneToAllStates == true ||
            rules?.ImmuneStates is { } immune && Contains(immune, request.State) ||
            (request.SpecificImmunityValue ?? 0) > 0)
            return StateApplicationDecision.Reject("immune");

        var resistance = request.ResistanceThreshold ?? 0;
        if (request.SourceRelation == "hostile" && resistance > 0 &&
            1 + (int)Math.Floor(random() * 999) < resistance)
            return StateApplicationDecision.Reject("resisted");

        return StateApplicationDecision.Accept(
            rules?.DurationScale ?? 1,
            request.Kind == "buff"
                ? rules?.BuffDurationScaleByState?.GetValueOrDefault(request.State) ?? 1
                : 1,
            rules?.FrameDurationScale ?? 1);
    }

    /// <summary>原版状态寿命换算：先按 15/10 截断，缩短分支先把原值折半再换算。</summary>
    public static StateDurationProfile FrameStateDurationProfile(int raw)
    {
        static int Age(int value) => (int)Math.Truncate(value * 15.0 / 10);
        return new StateDurationProfile
        {
            Normal = new StateDurationBound { LastActiveFrame = Age(raw) },
            TargetShortened = new StateDurationBound { LastActiveFrame = Age(raw >> 1) },
        };
    }

    /// <summary>导出阶段已保留各次取整；运行时只选择目标规则对应的最终帧龄。</summary>
    public static StateDurationBound SelectStateDurationProfile(StateDurationProfile profile,
        StateApplicationDecision decision)
    {
        var branch = decision.BuffDurationScale == 0.5
            ? decision.DurationScale == 0.5 ? "buffAndTargetShortened" : "buffShortened"
            : decision.DurationScale == 0.5 ? "targetShortened" : "normal";

        var timing = branch switch
        {
            "buffAndTargetShortened" => profile.BuffAndTargetShortened,
            "buffShortened" => profile.BuffShortened,
            "targetShortened" => profile.TargetShortened,
            _ => profile.Normal,
        };

        if (timing is null) throw new InvalidOperationException($"状态持续方案缺少 {branch}");
        return new StateDurationBound
        {
            LastActiveFrame = (int)Math.Truncate(timing.LastActiveFrame * decision.FrameDurationScale),
        };
    }

    private static bool Contains(IReadOnlyList<string> values, string state)
    {
        for (var index = 0; index < values.Count; index += 1)
            if (values[index] == state) return true;
        return false;
    }
}
