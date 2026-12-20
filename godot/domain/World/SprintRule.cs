using System;
using System.Collections.Generic;
using Inotia4.Domain.Combat;

namespace Inotia4.Domain.World;

/// <summary>
/// 判断「现在能不能疾跑」时一只敌人的现场信息。
/// 距离与察觉范围的单位跟怪物 AI 一致：八像素一格、按察觉值算。
/// </summary>
/// <param name="Position">敌人的脚点。</param>
/// <param name="AwarenessRangeUnits">已经按全图参战折算过的察觉范围（格）。</param>
/// <param name="ActivelyHunts">是不是主动怪（会自己找目标的那一类）。</param>
/// <param name="TargetsParty">是不是正盯着队伍里的某个人。</param>
/// <param name="Hostile">是不是敌对阵营（玩家侧召唤物为假）。</param>
public readonly record struct SprintThreat(
    Vec2 Position,
    int AwarenessRangeUnits,
    bool ActivelyHunts,
    bool TargetsParty,
    bool Hostile);

/// <summary>
/// 疾跑的判定与倍率。
///
/// 按住普攻键能不能跑由两只门槛组成：
/// <list type="bullet">
/// <item>主动怪在察觉范围内就不让跑——它下一步就会扑过来；</item>
/// <item>任何敌人在盯着队伍里的人也不让跑——不管它原来是主动还是被动。</item>
/// </list>
/// 被动怪待在范围里不挡（没挨打不会还手），玩家侧召唤物、不会还手的景物怪也不算。
/// </summary>
public static class SprintRule
{
    /// <summary>疾跑时基准速度的倍率。</summary>
    public const double SpeedMultiplier = 1.5;

    public static bool Allowed(Vec2 playerPosition, IReadOnlyList<SprintThreat> threats)
    {
        foreach (var threat in threats)
        {
            if (!threat.Hostile) continue;
            if (threat.TargetsParty) return false;
            if (!threat.ActivelyHunts) continue;
            if (InAwareness(playerPosition, threat)) return false;
        }

        return true;
    }

    /// <summary>与 <see cref="EnemyAi"/> 的察觉判定同一口径：按距离除以八格向下取整。</summary>
    private static bool InAwareness(Vec2 playerPosition, SprintThreat threat) =>
        (int)Math.Floor(BasicAttackRules.TargetDistance(playerPosition, threat.Position) / 8.0) <=
        threat.AwarenessRangeUnits;
}

/// <summary>
/// 按住普攻键疾跑的门控。
///
/// 只有按下那一刻就满足条件，这一次按住才会进入疾跑；
/// 中途一旦条件不成立（例如敌人进入察觉范围），必须松开再按一次才会重新生效。
/// 这样被打断后按住不放不会自动出手，也不会等敌人走开又自己跑起来。
/// </summary>
public sealed class SprintGate
{
    private bool _held;
    private bool _armed;

    public bool Sprinting { get; private set; }

    public void Update(bool held, bool allowed)
    {
        if (!held)
        {
            _held = false;
            _armed = false;
            Sprinting = false;
            return;
        }

        if (!_held) _armed = allowed;
        else if (_armed && !allowed) _armed = false;

        _held = true;
        Sprinting = _armed;
    }
}