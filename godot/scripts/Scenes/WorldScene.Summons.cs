using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void RecordSummonContact(string sourceId, string targetId)
    {
        var source = FindCombatant(sourceId);
        var target = FindCombatant(targetId);
        if (source is null || target is null) return;
        var mappedSource = CombatWorldActor(source);
        var mappedTarget = CombatWorldActor(target);
        if (mappedSource.Team != mappedTarget.Team)
            SummonAwareness.Contact(mappedSource, mappedTarget, SummonNow);
    }

    private void ObserveSummonCombat()
    {
        var observations = new List<SummonCombatObservation>();
        if (_playerHealth > 0)
            observations.Add(new SummonCombatObservation(CombatWorldActor(PlayerCombatant()),
                _playerCombat?.ActiveAction()));
        foreach (var ally in _allies)
        {
            if (_party is not null && !_party.Alive(ally.MemberId)) continue;
            observations.Add(new SummonCombatObservation(
                CombatWorldActor(AllyCombatant(ally.Node)), ally.Ai.CombatController.ActiveAction()));
        }
        foreach (var enemy in _enemies)
        {
            if (enemy.Dead) continue;
            string? chasingTargetId = null;
            if (enemy.Ai is { } ai)
            {
                if (ai.ActionState() == "chasing") chasingTargetId = ai.CurrentTargetId();
            }
            else if (enemy.SummonAi is { } summon)
            {
                if (summon.ActionState() == "chasing") chasingTargetId = summon.CurrentTargetId();
            }
            observations.Add(new SummonCombatObservation(CombatWorldActor(EnemyCombatant(enemy)),
                enemy.Combat?.ActiveAction(), chasingTargetId));
        }
        SummonAwareness.Observe(SummonNow, observations);
    }

    /// <summary>
    /// 再次核对整队脱战、安全落点并移动实体。
    /// 原版的落点复查把主人排除在占位之外（canPlace 的 placements）；这个移植里
    /// 身体互不占位（CanStand 只看地形），所以直接用整盒地形判定。
    /// </summary>
    private bool TryRecallSummon(EnemyNode enemy)
    {
        var owner = enemy.SummonedBy is { } ownerId ? FindCombatant(ownerId) : null;
        var actor = FindCombatant(enemy.CombatId);
        if (owner is null || actor is null || _playerHealth <= 0 || enemy.Dead ||
            CombatRuntime.Paused || !CombatRuntime.Idle ||
            !Conditions.CanAct(enemy.CombatId) || !Conditions.CanMove(enemy.CombatId) || _storyPlaying) return false;
        var now = SummonNow;
        if (SummonAwareness.QuietFor(now) < 3000) return false;

        var hostiles = _enemies.Where(value =>
            !value.Dead && !(value.SummonedBy is { } summonOwner && summonOwner == PlayerCombatId)).ToList();
        foreach (var value in hostiles)
        {
            var snapshot = value.Ai?.Snapshot();
            var action = value.Combat?.ActiveAction();
            var target = snapshot is { State: "chasing" } chasing ? chasing.TargetId
                : action is { State: "attacking" } attacking ? attacking.TargetId
                : null;
            if (target is not null && FindCombatant(target) is { } targetActor &&
                CombatWorldActor(targetActor).Team == "party") return false;
        }

        bool Safe(Vec2 point)
        {
            foreach (var value in hostiles)
            {
                var position = new Vec2(value.Position.X, value.Position.Y);
                if (Math.Floor(Math.Max(Math.Abs(position.X - point.X), Math.Abs(position.Y - point.Y)) / 8) <=
                    value.EnemyInfo.Behavior.AwarenessRangeUnits) return false;
            }
            return true;
        }

        if (!Safe(owner.Position) || !Safe(actor.Position)) return false;
        var body = enemy.Definition.Collision;
        var seed = StableSeed.Of(enemy.CombatId);
        foreach (var radius in new[] { 24f, 32f, 40f, 48f })
        for (var index = 0; index < 8; index++)
        {
            var angle = (index + (int)(seed % 8)) % 8 * MathF.PI / 4;
            var point = new Vec2(owner.Position.X + MathF.Cos(angle) * radius,
                owner.Position.Y + MathF.Sin(angle) * radius);
            if (!CanSummonAt(point, body) || !Safe(point) || RecallSpotBlocked(point) ||
                !Pathfinding.CanTraverse(owner.Position, point, probe => CanSummonAt(probe, body))) continue;
            enemy.TeleportTo(new Vector2(point.X, point.Y));
            return true;
        }

        return false;
    }

    /// <summary>召回落点不能压出口（脚点半径 8）也不能贴着可交互物件（16 像素内）。</summary>
    private bool RecallSpotBlocked(Vec2 point)
    {
        foreach (var exit in _map.Exits)
            if (point.X + 8 > exit.X && point.X - 8 < exit.X + exit.Width &&
                point.Y + 8 > exit.Y && point.Y - 8 < exit.Y + exit.Height)
                return true;
        foreach (var entity in _map.Entities)
        {
            var dx = point.X - entity.X;
            var dy = point.Y - entity.Y;
            if (MathF.Sqrt(dx * dx + dy * dy) < 16) return true;
        }

        return false;
    }
}
