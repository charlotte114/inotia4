using System;
using System.Collections.Generic;

namespace InotiaStory.Domain.Combat;

/// <summary>一件角色在恢复脉冲上的四项资源属性。</summary>
public readonly record struct ResourceAttributes(
    int HealthRecoveryPerPulse,
    int ManaRecoveryPerPulse,
    int ManaCostRate,
    int ManaCostReductionRate);

/// <summary>
/// 战斗资源（对应 <c>src/domain/combat-resources.ts</c>，整文件）。
///
/// 两件事：恢复脉冲（每 31 个逻辑帧给在场角色回一次生命与魔力），
/// 以及法力消耗的千分率换算。数值默认值按原版：成员每脉冲回
/// <c>trunc((960 + 36×等级) ÷ 10)</c> 点生命与 8 点魔力，怪物不回血只回魔。
/// </summary>
public static class CombatResources
{
    public const int RecoveryIntervalFrames = 31;

    public const long RecoveryIntervalMs = RecoveryIntervalFrames * CombatClock.LogicFrameMs;

    /// <summary>装备、技能和 Buff 修饰前的基础值；恢复量以每次共用脉冲的点数表示。</summary>
    public static ResourceAttributes DefaultResourceAttributes(string kind, int level) => new(
        HealthRecoveryPerPulse: kind == "member" ? (int)Math.Truncate((960 + 36 * level) / 10.0) : 0,
        ManaRecoveryPerPulse: 8,
        ManaCostRate: kind == "member" ? 1000 : 0,
        ManaCostReductionRate: 0);

    /// <summary>两个修正均为千分率；整数除法向零截断，保留原版允许的负成本。</summary>
    public static int CalculateManaCost(int baseManaCost, int manaCostRate, int manaCostReductionRate)
    {
        var cost = (int)Math.Truncate(baseManaCost * (manaCostRate - manaCostReductionRate) / 1000.0);
        return cost == 0 ? 0 : cost;
    }
}

/// <summary>一次脉冲要给某个角色加多少。</summary>
public sealed record ResourceRecoveryActor(
    string ActorId,
    bool Alive,
    int Level,
    int HealthRecoveryPerPulse,
    int ManaRecoveryPerPulse,
    bool EmergencyRecovery = false);

public sealed record ResourceRecoveryAmount(string ActorId, int HealthAmount, int ManaAmount);

public sealed class ResourceRecoveryPulse
{
    /// <summary>当前战斗时钟的毫秒位置。资源上限由调用者应用每次脉冲时处理。</summary>
    public required long AtMs { get; init; }

    public required IReadOnlyList<ResourceRecoveryAmount> Amounts { get; init; }
}

public sealed class CombatResourceRecoveryState
{
    public required long ElapsedMs { get; init; }

    /// <summary>原版在当前逻辑帧严格大于这个截止帧时恢复资源。</summary>
    public required long DeadlineTick { get; init; }
}

/// <summary>
/// 活跃游戏时间共用一个恢复时钟（原版 <c>CombatResourceRecovery</c>）；
/// 地图和角色切换要么沿用同一实例，要么恢复快照。
/// </summary>
public sealed class CombatResourceRecovery
{
    private long _elapsedMs;
    private long _deadlineTick = CombatResources.RecoveryIntervalFrames - 1;

    public long CurrentTick => _elapsedMs / CombatClock.LogicFrameMs;

    public long MillisecondsUntilNextPulse =>
        (_deadlineTick + 1) * CombatClock.LogicFrameMs - _elapsedMs;

    public CombatResourceRecoveryState CaptureState() =>
        new() { ElapsedMs = _elapsedMs, DeadlineTick = _deadlineTick };

    public void RestoreState(CombatResourceRecoveryState state)
    {
        _elapsedMs = state.ElapsedMs;
        _deadlineTick = state.DeadlineTick;
    }

    /// <summary>共有战斗时钟完成角色处理后，在当前帧结算恢复。</summary>
    public IReadOnlyList<ResourceRecoveryPulse> AdvanceToFrame(
        long frame, IReadOnlyList<ResourceRecoveryActor> actors)
    {
        if (frame < CurrentTick) throw new InvalidOperationException("资源恢复帧无效");
        return Advance(frame * CombatClock.LogicFrameMs - _elapsedMs, actors);
    }

    /// <summary>该逻辑帧是否会触发一次脉冲；调用方可在构建整队恢复属性前早退。</summary>
    public bool PulseDueAtFrame(long frame)
    {
        if (frame < 0) throw new InvalidOperationException("资源恢复帧无效");
        return _deadlineTick < frame;
    }

    public void ResetDeadline(long frame)
    {
        if (frame < 0) throw new InvalidOperationException("资源恢复帧无效");
        _deadlineTick = frame + CombatResources.RecoveryIntervalFrames - 1;
    }

    public IReadOnlyList<ResourceRecoveryPulse> Advance(
        long deltaMs, IReadOnlyList<ResourceRecoveryActor> actors)
    {
        if (deltaMs <= 0) return [];

        _elapsedMs += deltaMs;
        var currentTick = _elapsedMs / CombatClock.LogicFrameMs;
        var pulses = new List<ResourceRecoveryPulse>();

        while (_deadlineTick < currentTick)
        {
            var amounts = new List<ResourceRecoveryAmount>();
            foreach (var actor in actors)
            {
                if (!actor.Alive) continue;

                amounts.Add(new ResourceRecoveryAmount(
                    actor.ActorId,
                    actor.HealthRecoveryPerPulse + (actor.EmergencyRecovery ? 3 * actor.Level : 0),
                    actor.ManaRecoveryPerPulse));
            }

            pulses.Add(new ResourceRecoveryPulse
            {
                AtMs = (_deadlineTick + 1) * CombatClock.LogicFrameMs,
                Amounts = amounts,
            });

            // 沿用上一截止帧推进，跨过多个脉冲时保留原相位。
            _deadlineTick += CombatResources.RecoveryIntervalFrames;
        }

        return pulses;
    }
}
