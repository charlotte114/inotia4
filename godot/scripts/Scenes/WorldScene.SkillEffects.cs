using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    public SkillUnitOutcome SkillUnit(SkillUnitHit hit)
    {
        RecordSummonContact(hit.CasterId, hit.TargetId);
        return (_effectExecutor ??= new CombatEffectExecutor(_effectPort ??= new SceneEffectPort(this))).Execute(hit);
    }

    public PreparedDamage? PrepareSkillUnit(SkillUnitStart start)
    {
        var units = start.Skill.Action.CombatUnits;
        if (units is null || start.CueIndex >= units.Count) return null;
        if (units[start.CueIndex] is not NumericUnit unit) return null;

        var sourceId = ValueSourceIdOf(start.CasterId, unit);
        var attributes = ActorAttributesOf(sourceId);
        return attributes is { } source
            ? DamageFormula.Prepare(unit, start.Skill.Level ?? 1, source.Primary)
            : null;
    }

    private string ValueSourceIdOf(string casterId, ICombatUnit unit)
    {
        if (unit is not NumericUnit numeric || numeric.OwnerValues != true) return casterId;
        return FindEnemy(casterId)?.SummonedBy ?? casterId;
    }

    private SkillUnitOutcome CommandOwnedSummons(SkillUnitHit hit)
    {
        if (!IsPartyMember(hit.CasterId)) return SkillUnitOutcome.Failure;

        var caster = FindCombatant(hit.CasterId);
        if (caster is null) return SkillUnitOutcome.Failure;

        var commanded = false;
        foreach (var enemy in _enemies.ToList())
        {
            if (enemy.Dead || enemy.SummonedBy != hit.CasterId) continue;
            if (enemy.EnemyInfo.CommandAction is not { } command) continue;

            var current = enemy.SummonAi?.CurrentTargetId();
            var target = current is not null && FindCombatant(current) is { } candidate &&
                         CombatController.CanTargetCombatant(caster, candidate)
                ? current
                : null;
            if (enemy.SummonAi?.Command(command, target, hit.Skill.Level ?? 1,
                    companionOwner: hit.CasterId != PlayerCombatId) == true)
                commanded = true;
        }

        return commanded ? SkillUnitOutcome.Success : SkillUnitOutcome.Failure;
    }

    /// <summary>
    /// 从技能单元里召唤一只生物：按主人等级派生属性，
    /// 有主人侧换算规则的寿命在施放时按主人属性算，否则用本等级帧寿命。
    /// </summary>
    private SkillUnitOutcome SummonFromUnit(SkillUnitHit hit, SummonCombatUnit unit, int rank)
    {
        if (unit.Creature is null || !IsPartyMember(hit.CasterId)) return SkillUnitOutcome.Failure;

        var creature = _loader.Battle.Enemies.FirstOrDefault(enemy => enemy.Id == unit.Creature);
        var owner = FindCombatant(hit.CasterId);
        if (creature?.Actor.Collision is null || owner is null) return SkillUnitOutcome.Failure;

        var rankValues = rank >= 0 && rank < unit.Ranks.Count ? unit.Ranks[rank] : null;
        var derived = unit.OwnerDerived is { } derivation
            ? SummonStatsRules.OwnerStats(derivation,
                (rankValues?.AttackRatePerThousand, rankValues?.HealthRatePerThousand), MemberLevel(owner.Id),
                ActorAttributesOf(owner.Id)?.Primary)
            : null;

        var spot = NearestSummonSpot(owner.Position, creature.Actor.Collision,
            SkillGeometry.PlanSummonSpot(owner.Position, owner.Bounds, owner.Facing ?? "south",
                new SummonPlacement
                {
                    OffsetChoices = [new SummonOffset { X = 0, Y = 0 }],
                    SearchGapPx = 32,
                    SearchExtentPx = 48,
                    JitterPx = 0,
                },
                point => CanSummonAt(point, creature.Actor.Collision)));
        if (spot is null) return SkillUnitOutcome.Failure;

        var id = SummonCreature(hit.CasterId, unit.Creature, spot.Value, derived);
        if (id is null) return SkillUnitOutcome.Failure;

        foreach (var effect in unit.AppearanceEffects ?? [])
            SpawnAttackEffect(effect.Effect, "default", FindCombatant(id)?.Position ?? spot.Value, effect.Placement, id);

        // 寿命：有主人侧换算的按主人属性算帧，否则用本等级的毫秒寿命。
        var summon = FindEnemy(id);
        if (summon is not null)
        {
            summon.SummonRemainingMs = unit.LifetimeFromOwner is { } lifetime
                ? (SummonStatsRules.LifetimeFrames(lifetime, AttributeOf(hit.CasterId, lifetime.Attribute)) + 1) * CombatClock.LogicFrameMs
                : rankValues?.DurationMs;
        }

        return SkillUnitOutcome.Success;
    }

    private void DropMana(string casterId, int damage, Vec2? position, string? kind)
    {
        if (_mapLease is null || position is not { } target) return;

        var pickup = _loader.Items.Items.GetValueOrDefault("mana-gem")?.Pickup.AsManaPickup();
        if (pickup is null) return;

        var weaponKind = casterId == PlayerCombatId ? _panel.WeaponKind : null;
        var origin = casterId == PlayerCombatId ? _position : FindCombatant(casterId)?.Position ?? _position;
        var landing = ManaGems.RollManaGem(pickup, damage, kind ?? "weapon", weaponKind, target,
            point => CanSummonAt(point, new CollisionBox { X = -12, Y = -12, Width = 24, Height = 24 }) &&
                     Pathfinding.Find(origin, new GoalQuery(_grid, point), 256) is not null,
            _random.NextDouble);
        if (landing is null) return;

        var direction = pickup.HitDrop.Directions[landing.Direction];
        _session.GroundLoot.AddFlying(CurrentMapId, (target.X, target.Y),
            (landing.X, landing.Y, landing.Direction), "mana-gem",
            (int)(direction.Clip.Frames * 1000f / direction.Clip.FrameRate));
    }

    public int? HealScoreFor(string id)
    {
        var vitals = VitalsOf(id);
        if (vitals is not { } value) return null;
        return HealTarget.Score(value.Health, value.MaxHealth, _dealtDamage.Contains(id));
    }

    public IReadOnlyList<PartyBuffSlot?> PartyBuffSlots()
    {
        var slots = new List<PartyBuffSlot?>
        {
            new(PlayerCombatant(), _playerHealth > 0 || _hits.IsAwaitingDefeat(PlayerCombatId), true),
        };
        foreach (var ally in _allies)
            slots.Add(new PartyBuffSlot(AllyCombatant(ally.Node), _party?.Alive(ally.MemberId) ?? false, true));

        return slots;
    }

    public IReadOnlyList<HealSlot> HealCandidatesFor()
    {
        var slots = new List<HealSlot>();
        foreach (var slot in PartyBuffSlots())
            if (slot is { } entry) slots.Add(new HealSlot(entry.Actor, entry.Active, entry.HasDisplay, HealScoreFor(entry.Actor.Id)));
        foreach (var enemy in _enemies)
        {
            if (enemy.SummonedBy is not { } owner || !PartySideOf(owner)) continue;
            if (enemy.Dead && !_hits.IsAwaitingDefeat(enemy.CombatId)) continue;
            slots.Add(new HealSlot(EnemyCombatant(enemy), !enemy.Dead, true, HealScoreFor(enemy.CombatId)));
        }

        return slots;
    }

    public bool PartySideOf(string id)
    {
        if (id == PlayerCombatId) return true;
        if (_party?.Get(id) is not null) return true;
        return FindEnemy(id)?.SummonedBy is { } owner && PartySideOf(owner);
    }

    private sealed class SceneEffectPort(WorldScene scene) : ICombatEffectPort
    {
        public CombatConditions Conditions => scene.Conditions;

        public CombatThreatSystem? Threat => scene._threat;

        public double Random() => scene._random.NextDouble();

        public T Run<T>(Func<T> work) => scene._hits.Run(work);

        public bool Available(string id) => scene.IsCombatantAlive(id);

        public bool PartySide(string id) => scene.PartySideOf(id);

        public Fighter? Fighter(string id) => scene.FindFighter(id);

        public Vec2? Position(string id) => scene.FindCombatant(id)?.Position;

        public Vitals? Vitals(string id)
        {
            var value = scene.VitalsOf(id);
            return value is { } vital ? new Vitals(vital.Health, vital.Mana, vital.MaxMana) : null;
        }

        public int Attribute(string id, string key) => scene.AttributeOf(id, key);

        public string ValueSourceId(string id, ICombatUnit unit) => scene.ValueSourceIdOf(id, unit);

        public PreparedDamage? Prepare(SkillUnitHit hit) => scene.PrepareSkillUnit(hit);

        public bool ApplyBuff(string id, string buffId, int strength, BattleBuffEffect effect, string sourceId) =>
            scene.ApplyActorBuff(id, buffId, strength, effect, sourceId);

        public StateApplicationRequest StateRequest(string sourceId, string targetId, string state) =>
            scene.StateApplicationRequestOf(sourceId, targetId, state);

        public void StateAccepted(string targetId, string state) =>
            scene.ApplyStateConsequences(targetId, [state]);

        public SkillUnitOutcome CommandSummons(SkillUnitHit hit) => scene.CommandOwnedSummons(hit);

        public SkillUnitOutcome Summon(SkillUnitHit hit, SummonCombatUnit unit, int rank) =>
            scene.SummonFromUnit(hit, unit, rank);

        public void RestoreHealth(string id, int amount) => scene.RestoreHealth(id, amount);

        public void SetMana(string id, int value) => scene.SetManaAbsolute(id, value);

        public void HealAccepted(string sourceId, string targetId) =>
            scene.React(new DirectHealAcceptedEvent { OwnerId = sourceId, TargetId = targetId });

        public SkillReactionBuff? LearnedBuff(string id, string key) => scene.LearnedReactionBuff(id, key);

        public int RearBonus(string sourceId, string targetId) => scene.RearPenetrationBonus(sourceId, targetId);

        public HitResult Reactions(SkillUnitHit hit, HitResult result, string kind, Vec2? position) =>
            scene.ResolveHitReactions(new AttackContact(hit.CasterId, hit.TargetId, SkillId: hit.Skill.Id),
                result, kind, hit.Skill.Id, position);

        public void Hit(SkillUnitHit hit, HitResult result, HitPresentation presentation)
        {
            var damage = scene._skillDamageForCheck;
            var target = damage is not null && hit.CasterId == PlayerCombatId ? scene.FindEnemy(hit.TargetId) : null;
            var before = target?.Health ?? 0;
            scene.SettleHit(hit.CasterId, hit.TargetId, result, presentation.Style, periodic: false,
                sound: presentation.Sound);
            if (damage is not null && target is not null)
                damage[hit.Skill.Id] = damage.GetValueOrDefault(hit.Skill.Id) + before - target.Health;
        }

        public void DropMana(string id, int damage, Vec2? position, string? kind) =>
            scene.DropMana(id, damage, position, kind);

        public void ShowHit(SkillUnitHit hit, HitResult result, HitPresentation presentation) =>
            scene.ShowHitFeedback(result, hit.TargetId, hit.CasterId,
                presentation.Style);
    }

    private sealed class WorldReactionPort(WorldScene scene) : IHitReactionPort
    {
        public CombatConditions Conditions => scene.Conditions;

        public int ActorAttribute(string id, string key) => scene.AttributeOf(id, key);

        public void React(SkillReactionEvent action) => scene.React(action);

        public void ReactToBuff(BuffReactionEvent action) => scene.ReactToBuff(action);

        public void LightningOfHellReaction(string casterId, string targetId) =>
            scene.CombatFollowUp("lightning-of-hell", casterId, targetId);

        public void GodOfJusticeReaction(string casterId, string targetId) =>
            scene.CombatFollowUp("god-of-justice", casterId, targetId);

        public string? SummonerOf(string actorId) => scene.FindEnemy(actorId)?.SummonedBy;

        public void DisturbanceReaction(string casterId, string targetId) =>
            scene.DisturbanceReaction(casterId, targetId);

        public bool PartySide(string id) => scene.PartySideOf(id);

        public IReadOnlyList<string> ActivePartySlots() => scene.ActivePartySlots();

        public void PartyRevengeReactions(string casterId, string damageKind, string outcome) =>
            scene.PartyRevengeReactions(casterId, damageKind, outcome);

        public int EquipmentLifeDrainPerThousand(string id) => scene.EquipmentLifeDrainPerThousand(id);

        public bool IsTwoHanded(string id) => scene.IsTwoHanded(id);

        public void MoltenReflection(AttackContact contact, int rate) => scene.MoltenReflection(contact, rate);

        public HitResult HolySacrificeTransfer(AttackContact contact, HitResult hit, string damageKind) =>
            scene.HolySacrificeTransfer(contact, hit, damageKind);

        public void AttackProc(AttackContact contact, HitResult hit, Vec2? position = null) =>
            scene.AttackProc(contact, hit, position);
    }

    private sealed class FixedRandomPorts(Func<double> random, Func<string, string, SkillReactionBuff?> learnedBuff)
        : ISkillReactionPorts
    {
        public double Random() => random();

        public SkillReactionBuff? LearnedBuff(string ownerId, string skill) => learnedBuff(ownerId, skill);
    }
}
