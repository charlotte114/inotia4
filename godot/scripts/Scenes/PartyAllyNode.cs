using System;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

/// <summary>
/// 一名上阵伙伴的世界实体（原版 world-combat 的 <c>MapAlly</c> 视觉与移动部分）：
/// 在普通人物之上加了跟随移动意图——路径点由队伍 AI 给出，物理步消费。
/// 战斗结算（受击、伤害链）下一轮接入。
/// </summary>
public partial class PartyAllyNode : ActorNode
{
    /// <summary>成员 id（原版 MapAlly.id，与名册里的伙伴 id 一致）。</summary>
    public string MemberId { get; set; } = string.Empty;

    private Vec2? _moveTarget;
    private Func<Vec2?>? _waypoints;

    /// <summary>交给物理系统一条路径：每个物理步回调一次取下一个路径点。</summary>
    public void FollowPath(Func<Vec2?> nextWaypoint)
    {
        _waypoints = nextWaypoint;
        _moveTarget = null;
    }

    /// <summary>直接朝一点走（原版 <c>movement.toward</c>）。</summary>
    public void MoveToward(Vec2 target)
    {
        _moveTarget = target;
        _waypoints = null;
    }

    /// <summary>停下（原版 <c>movement.stop</c>）：清掉当前的移动意图。</summary>
    public void HaltMotion()
    {
        _moveTarget = null;
        _waypoints = null;
    }

    /// <summary>物理步要走的下一站；没有移动意图时返回 <c>null</c>。</summary>
    public Vec2? NextMotionTarget() => _waypoints is not null ? _waypoints() : _moveTarget;

    /// <summary>物理步推进位移与动画。伙伴移动速度与主角相同（原版 PLAYER_MOVE_SPEED）。</summary>
    public void StepMotion(float speed)
    {
        var target = NextMotionTarget();
        if (target is null)
        {
            UpdateMotion(Vec2.Zero, false);
            return;
        }

        var from = new Vec2(Position.X, Position.Y);
        var delta = target.Value - from;
        var distance = delta.Length;
        if (distance <= 0.001f)
        {
            UpdateMotion(Vec2.Zero, false);
            return;
        }

        var direction = new Vec2(delta.X / distance, delta.Y / distance);
        // 最后一步不越过目标点：原版按「剩余距离与速度取小」算这一步的位移。
        var step = MathF.Min(distance, speed);
        Position = new Vector2(from.X + direction.X * step, from.Y + direction.Y * step);
        // 这里**不能**调 SetFacing：它会立刻切到 idle-<朝向>，而下一步 UpdateMotion 又要切回 walk，
        // 于是每个物理步「待机 → 行走」来回换一次，行走片段永远停在第 1 帧——表现就是走路时脚不动。
        // 朝向交给 UpdateMotion 统一决定（主角走的是同一条路，所以主角一直是正常的）。
        UpdateMotion(direction, true);
    }
}
