using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private sealed class PartyWorldPort(WorldScene scene, PartyAllyNode node, string memberId) : IPartyPort
    {
        public PartyController? Ai;

        public int Followed;

        public int Stops;

        public Combatant? Actor(string id) =>
            id == memberId ? scene.AllyCombatant(node) : scene.FindCombatant(id);

        public IReadOnlyList<Combatant> Candidates() => scene.AllCombatants();

        public bool IsAlive(string id) => scene.IsCombatantAlive(id);

        public bool IsPaused() => scene.CombatRuntime.Paused;

        public BasicAttackSelection SelectBasicAttack(ResolvedBasicAttack normal) =>
            scene.SelectBasicAttack(memberId, scene.MemberClassId(memberId), normal);

        public bool CanSelectSkill(SkillPlayback skill) => scene.CanSelectPartySkill(memberId, skill.Action);

        public IReadOnlyList<PartyBuffSlot?>? PartySlots() => scene.PartyBuffSlots();

        public int RangeBonusUnits(string id) => scene.AttributeOf(id, "attackRangeBonusUnits");

        public int? HealScore(string id) => scene.HealScoreFor(id);

        public IReadOnlyList<HealSlot>? HealCandidates() => scene.HealCandidatesFor();

        public string Facing() => node.Facing;

        public void MoveToward(Vec2 position) => node.MoveToward(position);

        public void Stop()
        {
            Stops += 1;
            node.HaltMotion();
        }

        public bool CanStand(Vec2 position, string? clearanceActorId = null) =>
            scene._grid.CanStandOnTerrain(position.X, position.Y);

        public bool? CanPlaceBody(Vec2 position, string? clearanceActorId = null) =>
            scene.Navigation.CanPlaceBody(NavigationShape.Of(node.Definition.Collision), position,
                new NavigationIgnore(node));

        public bool? CanReach(Vec2 position) =>
            scene.CanReachSkillSpot(node, node.Definition.Collision,
                new Vec2(node.Position.X, node.Position.Y), position);

        Rect? ICombatPort.NavigationBounds() => NavigationBounds();

        public void Relocate(Vec2 position, string? clearanceActorId = null) =>
            node.TeleportTo(new Godot.Vector2(position.X, position.Y));

        public void Face(string direction) => node.SetFacing(direction);

        public Action Play(CombatAction action, Action<int> frame, Action complete)
        {
            node.SetFacing(action.Facing);
            return scene.PlayCombatAction(action, frame, complete);
        }

        public void Frame(CombatAction action, int index, Action<string, string?> contact,
            SkillUnitsReady unitsReady, Action? areaContact = null) =>
            scene.DispatchCombatFrame(action, index, contact, unitsReady, areaContact);

        public void AreaContact(BasicAreaContact contact) => scene.SettleAreaContact(contact);

        public void Contact(AttackContact contact)
        {
            if (contact.SkillId is not null)
            {
                scene.NotifySkillContact(contact);
                return;
            }

            scene.SettleBasicAttackContact(memberId, contact.TargetId, contact.Hand ?? "main-hand",
                contact.BasicAttack ?? scene.MemberAttackOf(memberId));
        }

        public SkillUnitOutcome Unit(SkillUnitHit hit) => scene.SkillUnit(hit);

        public PreparedDamage? PrepareUnit(SkillUnitStart start) => scene.PrepareSkillUnit(start);

        public void RunUnitSequence(Action work) => scene.RunInHitResolution(work);

        public void UnitFeedback(SkillUnitHit hit, SkillUnitOutcome outcome, SkillEffectCue cue) =>
            scene.ShowUnitFeedback(hit, outcome, cue);

        public void FollowPath(Func<Vec2?> nextWaypoint)
        {
            Followed += 1;
            node.FollowPath(nextWaypoint);
        }

        public Combatant? Leader() => scene.FindCombatant(PlayerCombatId);

        public string? FocusTarget() => scene._focusTargetId;

        public bool InCombat() =>
            scene._focusTargetId is not null || scene.SummonAwareness.InCombat(scene.SummonNow);

        public CounterattackMode Counterattack() =>
            (CounterattackMode)Math.Clamp(scene._party?.Counterattack(memberId) ?? 2, 0, 2);

        public int DamageCount() => scene._damageCount;

        public Rect NavigationBounds() => scene._grid.Bounds;

        public void Regroup()
        {
            Ai?.Cancel();
            scene.CatchUpFollower(node);
        }

        public IActorCooldownPort Cooldowns => scene.CooldownsFor(memberId);

        public IReadOnlyList<EnemyPlayableSkill> Skills() => scene.PartySkillsFor(memberId);

        public string? SkillKind(string id) => scene._party?.Catalog.AutoSkillKind(id);

        public bool CanSpendMana(int cost) =>
            scene.Conditions.IsInvincible(memberId) || (scene._party?.Get(memberId)?.Player.Mana ?? 0) >= cost;

        public bool SpendMana(int cost) =>
            scene.Conditions.IsInvincible(memberId) || (scene._party?.Get(memberId)?.SpendMana(cost) ?? false);

        public (int Health, int MaxHealth)? Vitals(string id)
        {
            if (scene._party?.Get(id) is { } member) return (member.Player.Health, member.Player.MaxHealth);
            if (id == WorldScene.PlayerCombatId)
            {
                var player = scene._hero?.Player;
                return player is null ? null : (player.Value.Health, player.Value.MaxHealth);
            }

            return null;
        }

        public bool Attacking(string id)
        {
            var controller = id == memberId
                ? Ai
                : scene._allies.FirstOrDefault(ally => ally.MemberId == id)?.Ai;
            return controller?.ActionState() == CombatState.Attacking;
        }

        public int AttackRange() => 4;

        public void SkillSounded(SkillPlayback skill) => scene.NoticeSkillSound(skill);
    }

    private sealed class HeroPartyPort(WorldScene scene) : IPartyPort
    {
        public Combatant? Actor(string id) => scene.FindCombatant(id);

        public IReadOnlyList<Combatant> Candidates() => scene.AllCombatants();

        public bool IsAlive(string id) => scene.IsCombatantAlive(id);

        public bool IsPaused() => scene.CombatRuntime.Paused;

        public IActorCooldownPort Cooldowns => scene.CooldownsFor(WorldScene.PlayerCombatId);

        public IReadOnlyList<PartyBuffSlot?>? PartySlots() => scene.PartyBuffSlots();

        public int RangeBonusUnits(string id) => scene.AttributeOf(id, "attackRangeBonusUnits");

        public int? HealScore(string id) => scene.HealScoreFor(id);

        public IReadOnlyList<HealSlot>? HealCandidates() => scene.HealCandidatesFor();

        public string Facing() => scene.PlayerFacing;

        public void MoveToward(Vec2 position) => scene.ApproachCombatTarget(position);

        public void Stop() => scene.StopCombatApproach();

        public bool CanStand(Vec2 position, string? clearanceActorId = null) =>
            scene.CanPlayerStandAt(position);

        public Rect NavigationBounds() => scene.MapBounds;

        public Action Play(CombatAction action, Action<int> frame, Action complete) =>
            scene.PlayCombatAction(action, frame, complete);

        public void Frame(CombatAction action, int index, Action<string, string?> contact,
            SkillUnitsReady unitsReady, Action? areaContact = null) =>
            scene.DispatchCombatFrame(action, index, contact, unitsReady, areaContact);

        public void Contact(AttackContact contact) =>
            scene.SettlePlayerContact(contact.TargetId, contact.Hand);

        public SkillUnitOutcome Unit(SkillUnitHit hit) => scene.SkillUnit(hit);

        public PreparedDamage? PrepareUnit(SkillUnitStart start) => scene.PrepareSkillUnit(start);

        public void RunUnitSequence(Action work) => scene.RunInHitResolution(work);

        public Combatant? Leader() => scene.FindCombatant(scene.ControlledId);

        public string? FocusTarget() => scene._focusTargetId;

        public bool InCombat() =>
            scene._focusTargetId is not null || scene.SummonAwareness.InCombat(scene.SummonNow);

        public CounterattackMode Counterattack() =>
            (CounterattackMode)Math.Clamp(scene._party?.HeroCounterattack ?? 2, 0, 2);

        public int DamageCount() => scene._damageCount;

        public void FollowPath(Func<Vec2?> nextWaypoint) => scene._heroFollow = nextWaypoint;

        public void Regroup()
        {
            scene._heroFollow = null;
            var leader = Leader();
            if (leader is null) return;
            var landing = scene.NearestSummonSpot(leader.Position, scene._player.Definition.Collision);
            if (landing is { } spot) scene.PlacePlayer(spot);
        }

        public IReadOnlyList<EnemyPlayableSkill> Skills() => scene.PartySkillsFor(WorldScene.PlayerCombatId);

        public string? SkillKind(string id) => scene._party?.Catalog.AutoSkillKind(id);

        public (int Health, int MaxHealth)? Vitals(string id) =>
            scene.VitalsOf(id) is { } vitals ? (vitals.Health, vitals.MaxHealth) : null;

        public bool Attacking(string id) =>
            id == WorldScene.PlayerCombatId
                ? scene.PlayerActionState == CombatState.Attacking
                : scene._allies.FirstOrDefault(ally => ally.MemberId == id)?.Ai.ActionState() == CombatState.Attacking;

        public int AttackRange() => 4;
    }
}
