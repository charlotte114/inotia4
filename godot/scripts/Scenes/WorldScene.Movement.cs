using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private float MovementSpeed(string actorId, float baseSpeed, double speedMultiplier = 1.0)
    {
        const float gmMultiplier = 1f;

        var party = actorId == ControlledId || ActivePartySlots().Contains(actorId);

        var enemy = FindEnemy(actorId);
        var inWater = enemy?.EnemyInfo.WaterImmune != true &&
                      FindCombatant(actorId) is { } actor && _grid.IsWater(actor.Position);

        return MovementSpeedRule.Apply(baseSpeed, party ? gmMultiplier : 1f,
            AttributeOf(actorId, "moveSpeed"), inWater, speedMultiplier);
    }

    /// <summary>
    /// 按住普攻键的输入更新：只有按下那一刻就满足疾跑条件，这一次按住才允许跑。
    /// 中途条件不成立时门控会作废这次按住，必须松开再按。
    /// </summary>
    private void UpdateSprintInput(bool enabled)
    {
        var held = enabled && _actionControls?.AttackHeld == true;
        // 松键仍要通知门控，下一次按下才能重新起跑。
        _sprintGate.Update(held, held && SprintAllowed());
    }

    /// <summary>当前角色现在能不能被按住普攻键带疾跑。</summary>
    private bool SprintAllowed()
    {
        if (!CanControl()) return false;
        if (_nearNpc is not null) return false;
        if (_fallen.Contains(ControlledId) || _defeated) return false;
        if (!Conditions.CanMove(ControlledId)) return false;
        if (CombatRuntime.ActionState(ControlledId) != CombatState.Idle) return false;
        if (CombatRuntime.SelectedTargetId(ControlledId) is not null) return false;

        return SprintRule.Allowed(ControlPosition, SprintThreats());
    }

    /// <summary>把场上可能拦下疾跑的敌人收集成规则层的输入。</summary>
    private List<SprintThreat> SprintThreats()
    {
        var list = _sprintThreats;
        list.Clear();
        foreach (var enemy in _enemies)
        {
            if (enemy.Dead) continue;

            // 玩家侧召唤物归队伍阵营，不会拦自己人；景物怪（不会还手）也不需要拦。
            var hostile = !PartySideOf(enemy.CombatId);
            if (!hostile) continue;

            var behavior = enemy.EnemyInfo.Behavior;
            var awareness = EnemyEngagement.AwarenessRangeUnits(
                behavior, behavior.Engagement == "map-wide" ? _grid.Bounds : null);
            var targetId = enemy.Ai?.CurrentTargetId() ?? enemy.SummonAi?.CurrentTargetId();

            list.Add(new SprintThreat(
                new Vec2(enemy.Position.X, enemy.Position.Y), awareness,
                behavior.Aggression == "active", targetId is not null && PartySideOf(targetId), hostile));
        }

        return list;
    }

    /// <summary>
    /// 按这一帧是否真的按倍速走位，调整控制者的动作播放速度。
    /// 素材里只有走路动作，没有跑步动作，所以疾跑是「走路动作按倍率放快」；
    /// 死亡收尾的冻结由另一套机制管，这里只在它没生效时调整，不把倍速顶回去。
    /// </summary>
    private void SyncSprintPlayback()
    {
        // 死亡收尾的冻结（倒下淡出、倒地冻结）由 SyncDeathVisualPause 单独控制，
        // 疾跑不能把它顶回 1，也不能把它顶回 0。
        if (_deathVisualsPaused) return;

        var node = ControlledNode();
        var speed = _sprintApplied ? (float)SprintRule.SpeedMultiplier : 1f;
        if (MathF.Abs(node.Visual.SpeedScale - speed) > 0.0001f) node.Visual.SpeedScale = speed;
    }

    public void ApproachCombatTarget(Vec2 target)
    {
        _combatApproach = target;
        var delta = target - _position;
        if (delta.Length > 0.01f) FacePlayer(BasicAttackRules.FaceTarget(_position, target));
    }

    public void StopCombatApproach() => _combatApproach = null;

    public void FacePlayer(string facing) => _player.SetFacing(facing);

    public void PlacePlayer(Vec2 position)
    {
        _session.Moved(position, _player.Facing);
        _player.TeleportTo(new Vector2(position.X, position.Y));
    }

    /// <summary>主角的碰撞盒在这个位置能不能整盒站住。</summary>
    public bool CanPlayerStandAt(Vec2 position)
    {
        if (_grid is null) return false;
        var bounds = _player.Definition.Collision;
        return _grid.CanStandInRect(new Rect(position.X + bounds.X, position.Y + bounds.Y,
            bounds.Width, bounds.Height));
    }

    public bool CanPlacePlayerBody(Vec2 position) =>
        Navigation.CanPlaceBody(NavigationShape.Of(_player.Definition.Collision), position,
            new NavigationIgnore(PlayerCombatId));

    public bool CanPlayerReach(Vec2 position) =>
        CanReachSkillSpot(PlayerCombatId, _player.Definition.Collision, _position, position);

    // CHAR_FindCharacterBackLocation 会在找到能落脚的点后再查路。复用本图寻路，忽略施法者自身。
    private bool CanReachSkillSpot(object key, CollisionBox body, Vec2 from, Vec2 destination) =>
        Navigation.Path(NavigationShape.Of(body), from, destination,
            new NavigationIgnore(key), maxExpanded: 512) is not null;

    private void FollowCombatApproach(Vec2 target, float seconds)
    {
        var delta = target - _position;
        var distance = delta.Length;
        if (distance < 1e-4f)
        {
            _player.UpdateMotion(Vec2.Zero, false);
            return;
        }

        var direction = new Vec2(delta.X / distance, delta.Y / distance);
        var stepLength = MathF.Min(MovementSpeed(PlayerCombatId, PlayerSpeed) * seconds, distance);
        var moved = MovePlayer(direction * stepLength);
        _player.UpdateMotion(direction, moved);
    }

    public void TeleportPlayer(Vec2 position, string facing)
    {
        if (!_grid.CanStandOnTerrain(position.X, position.Y))
            position = FindStandable(_grid, position);
        else
            position = SettleLanding(NavigationShape.Of(_player.Definition.Collision), position,
                new NavigationIgnore(PlayerCombatId));

        _session.Moved(position, facing);
        _session.MovePlayer(new StoryLocation
        {
            Map = _map.Id,
            X = position.X,
            Y = position.Y,
            Facing = facing,
        });
        _player.TeleportTo(new Vector2(position.X, position.Y));
        _player.SetFacing(facing);
    }

    /// <summary>
    /// 挪某个角色一步：碰撞按**它自己**的盒子判，
    /// 位移写回**它自己**的节点。
    ///
    /// 这里必须显式指定给谁走，不能「谁被操控就挪谁」——操控切到伙伴时，主角的托管 AI
    /// 仍然要按跟随／追近自己走（<see cref="MovePlayer"/>），以前两条路共用一份
    /// 「挪被控者」的实现，托管 AI 一走就把**被控的伙伴**拖走，玩家看到的就是
    /// 「切换操控后，刚接手的那个人自己往某个地方走」。主角那条路同时给会话落账
    /// （存档与检查点的口径始终是主角）。
    /// </summary>
    private bool MoveActor(ActorNode node, Vec2 step, bool asHero)
    {
        var from = asHero ? _position : new Vec2(node.Position.X, node.Position.Y);
        var box = node.Definition.Collision;
        var applied = MovementSolver.Step(_grid, from, step,
            body: new Rect(box.X, box.Y, box.Width, box.Height));
        if (applied.X == 0f && applied.Y == 0f) return false;

        if (asHero)
        {
            _session.Moved(_position + applied, _player.Facing);
            _player.Position = new Vector2(_position.X, _position.Y);
        }
        else
        {
            node.Position += new Vector2(applied.X, applied.Y);
        }

        return true;
    }

    private bool Move(Vec2 step) => MoveActor(ControlledNode(), step, asHero: !ControllingAlly);

    private bool MovePlayer(Vec2 step) => MoveActor(_player, step, asHero: true);

    private void StepPlayerMotion(Vec2 axis, float seconds)
    {
        if (!Conditions.CanMove(PlayerCombatId)) return;
        if (_fallen.Contains(PlayerCombatId) || _defeated) return;
        if (_storyPlaying)
        {
            _route = null;
            _combatApproach = null;
            _heroFollow = null;
            _player.UpdateMotion(Vec2.Zero, false);
            return;
        }

        if (axis.X != 0f || axis.Y != 0f)
        {
            _route = null;
            _combatApproach = null;
            _heroFollow = null;
            _autoAttack.Release();

            if (CombatRuntime.IsCastingSkill(ControlledId)) return;
            if (!CombatRuntime.HasPendingBasicStrike(ControlledId))
            {
                CombatRuntime.CancelAttack(ControlledId);
                Conditions.ClearTemporary(ControlledId);
                CombatRuntime.ClearSelection(ControlledId);
            }
            if (CombatRuntime.ActionState(ControlledId) != CombatState.Idle)
            {
                _player.UpdateMotion(Vec2.Zero, false);
                return;
            }

            var step = MovementSpeed(PlayerCombatId, PlayerSpeed,
                _sprintGate.Sprinting ? SprintRule.SpeedMultiplier : 1.0) * seconds;
            var moved = MovePlayer(axis * step);
            _player.UpdateMotion(axis, moved);
            _sprintApplied = moved && _sprintGate.Sprinting;
        }
        else if (StandingAutoAttack())
        {
        }
        else if (_combatApproach is { } chase)
        {
            _route = null;
            FollowCombatApproach(chase, seconds);
        }
        else if (_route is not null)
        {
            FollowRoute(seconds * 1000f, seconds);
        }
        else if (_heroFollow?.Invoke() is { } waypoint)
        {
            var toTarget = waypoint - _position;
            var distance = toTarget.Length;
            if (distance <= 0.5f)
            {
                _player.UpdateMotion(Vec2.Zero, false);
                return;
            }

            var direction = new Vec2(toTarget.X / distance, toTarget.Y / distance);
            var step = MathF.Min(distance, MovementSpeed(PlayerCombatId, PlayerSpeed) * seconds);
            var moved = MovePlayer(direction * step);
            _player.UpdateMotion(direction, moved);
        }
        else
        {
            _player.UpdateMotion(Vec2.Zero, false);
        }
    }

    private void StepControlledMember(Vec2 axis, float seconds)
    {
        var allyNode = FindAllyNode(ControlledId);
        if (allyNode is not null && Conditions.CanMove(ControlledId) && !_fallen.Contains(ControlledId) && !_defeated)
        {
            if (axis.X != 0f || axis.Y != 0f)
            {
                var blocked = CombatRuntime.IsCastingSkill(ControlledId);
                if (!blocked)
                {
                    if (!CombatRuntime.HasPendingBasicStrike(ControlledId))
                    {
                        CombatRuntime.CancelAttack(ControlledId);
                        Conditions.ClearTemporary(ControlledId);
                        CombatRuntime.ClearSelection(ControlledId);
                    }
                    blocked = CombatRuntime.ActionState(ControlledId) != CombatState.Idle;
                }

                if (blocked)
                {
                    allyNode.UpdateMotion(Vec2.Zero, false);
                }
                else
                {
                    allyNode.HaltMotion();
                    var step = MovementSpeed(ControlledId, PlayerSpeed,
                        _sprintGate.Sprinting ? SprintRule.SpeedMultiplier : 1.0) * seconds;
                    var moved = Move(axis * step);
                    allyNode.UpdateMotion(axis, moved);
                    _sprintApplied = moved && _sprintGate.Sprinting;
                }
            }
            else if (_route is not null)
            {
                FollowRoute(seconds * 1000f, seconds);
            }
            else
            {
                allyNode.StepMotion(MovementSpeed(ControlledId, PlayerSpeed) * seconds);
            }
        }

        StepPlayerMotion(Vec2.Zero, seconds);
    }

    private void FollowRoute(float deltaMs, float seconds)
    {
        var waypoint = _route!.Next(ControlPosition, deltaMs);

        if (_route.State != WalkState.Walking)
        {
            if (_route.State == WalkState.Failed) GD.PushWarning($"走位失败：{_route.Error}");
            _route = null;
            ControlledNode().UpdateMotion(Vec2.Zero, false);
            return;
        }

        if (waypoint is null)
        {
            ControlledNode().UpdateMotion(Vec2.Zero, false);
            return;
        }

        var toTarget = waypoint.Value - ControlPosition;
        var distance = toTarget.Length;
        if (distance < 1e-4f) return;

        var direction = new Vec2(toTarget.X / distance, toTarget.Y / distance);
        var stepLength = MathF.Min(MovementSpeed(ControlledId, PlayerSpeed) * seconds, distance);

        var moved = Move(direction * stepLength);

        ControlledNode().UpdateMotion(direction, moved);
    }

    /// <summary>
    /// 从出口进来时脚点正压在回程出口上。必须真的走开一段距离，
    /// 那个出口才重新生效，否则会立刻被弹回上一张图。
    /// </summary>
    private void UpdateExitLock()
    {
        if (!_exitLocked) return;
        if (GoalQuery.Distance(ControlPosition, _exitLockAnchor) <= ExitLockRadius) return;
        _exitLocked = false;
    }

    private void CheckExits()
    {
        if (_exitLocked) return;
        // 演出期间出口必须关着（原版演出时整个世界冻结）。
        // 剧情区常常压在出口瓦片上：触发器先起剧情，同一帧的出口判定就会直接切图，
        // LoadMap 又会顺手 _stage.Release()——舞台演员当场消失、正文还在播。
        if (_storyPlaying) return;

        foreach (var exit in _map.Exits)
        {
            if (_loadingWorld || !_session.StoryWorld.ExitEnabled(_map.Id, exit)) continue;
            if (!OverlapsFoot(ControlPosition, exit)) continue;

            var spawn = new Vec2(exit.Spawn.X, exit.Spawn.Y);
            LoadMapWithTransition(exit.Destination, spawn, exit.Facing);
            _exitLocked = true;
            _exitLockAnchor = spawn;
            return;
        }
    }

    /// <summary>
    /// 脚底方框与出口格的相交判定。用的是整个 16×16 脚底而不是窄足底，
    /// 所以贴着出口边缘走过也会触发——原版就是这个口径。
    /// </summary>
    private static bool OverlapsFoot(Vec2 point, MapExit exit) =>
        point.X + FootRadius > exit.X && point.X - FootRadius < exit.X + exit.Width &&
        point.Y + FootRadius > exit.Y && point.Y - FootRadius < exit.Y + exit.Height;
}
