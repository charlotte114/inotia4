using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private bool ApplyActorBuff(string targetId, string key, int priority, BattleBuffEffect effect, string sourceId)
    {
        var enemy = FindEnemy(targetId);
        if (enemy is not null && enemy.EnemyInfo.AcceptsBuffs == false) return false;

        var applied = effect;
        if (effect.DurationRateFromOwner is { } rate)
        {
            var frames = (int)Math.Truncate(rate.BaseFrames * (1000.0 + AttributeOf(sourceId, rate.Attribute)) / 1000);
            applied = WithLifetimeFrames(applied, frames);
        }

        if (applied.DurationFramesFromOwner is { } bonus && applied.SimulationFrames is not null)
        {
            var frames = (int)Math.Truncate(AttributeOf(sourceId, bonus.Attribute) * 15 / 10.0);
            applied = WithLifetimeFrames(applied, applied.SimulationFrames.LastActiveFrame + frames);
        }

        var initialized = new List<string>();
        var accepted = Conditions.ApplyBuff(targetId, key, priority, applied, sourceId, state =>
        {
            var decision = StateApplication.Resolve(StateApplicationRequestOf(sourceId, targetId, state),
                _random.NextDouble);
            if (!decision.Allowed) return null;

            var profile = applied.StateDurationProfiles?.GetValueOrDefault(state);
            if (profile is null) throw new InvalidOperationException($"增益缺少状态寿命：{key}/{state}");
            initialized.Add(state);
            return StateApplication.SelectStateDurationProfile(profile, decision);
        });
        if (!accepted) return false;

        ApplyAcceptedBuffEffects(sourceId, targetId, applied);

        if (targetId == PlayerCombatId || _party?.Get(targetId) is not null)
        {
            ResourceCapacityOf(targetId, "maxHealth");
            ResourceCapacityOf(targetId, "maxMana");
        }

        ApplyStateConsequences(targetId,
            initialized.Where(state => Conditions.HasState(targetId, state)).ToList());
        return true;
    }

    private void ApplyAcceptedBuffEffects(string sourceId, string targetId, BattleBuffEffect effect)
    {
        foreach (var accepted in effect.OnAccepted ?? [])
        {
            var child = LearnedReactionBuff(sourceId, accepted.Skill);
            if (child is null) continue;

            BattleBuffEffect inherited = child.Effect;
            if (accepted.Skill is "bard-of-destruction" or "deep-breath")
            {
                var parentKey = accepted.Skill == "bard-of-destruction" ? "summon-bard" : "energy-bodhi";
                if (Conditions.BuffLifetimeFrames(sourceId, parentKey) is { } parentCap)
                    inherited = WithLifetimeFrames(child.Effect, parentCap);
            }

            var recipient = accepted.Target == "source" ? sourceId : targetId;
            ApplyActorBuff(recipient, child.Key, child.RankPriority, inherited, sourceId);
        }
    }

    private static BattleBuffEffect WithLifetimeFrames(BattleBuffEffect effect, int lastActiveFrame) =>
        effect.Copy(
            durationMs: (lastActiveFrame + 1) * CombatClock.LogicFrameMs,
            simulationFrames: new BuffSimulationFrames
            {
                LastActiveFrame = lastActiveFrame,
                PulseIntervalFrames = effect.SimulationFrames?.PulseIntervalFrames,
                PulseAfterAgeIncrement = effect.SimulationFrames?.PulseAfterAgeIncrement,
            });

    private StateApplicationRequest StateApplicationRequestOf(string sourceId, string targetId, string state)
    {
        var sourceIsPlayer = sourceId == PlayerCombatId;
        var targetIsPlayer = targetId == PlayerCombatId;
        var sourceExists = sourceIsPlayer || FindEnemy(sourceId) is not null;
        var targetExists = targetIsPlayer || FindEnemy(targetId) is not null;

        var sourceParty = sourceIsPlayer;
        var targetParty = targetIsPlayer;
        var equipped = targetIsPlayer ? EquippedInstances(targetId) : [];
        var immunity = EquipmentAttributes.StateImmunity(equipped, state);
        var immunityAttribute = state == "sleep" ? "sleepImmunity" : state == "stun" ? "stunImmunity" : null;
        var passives = PassivesOf(targetId);

        return new StateApplicationRequest
        {
            State = state,
            Kind = "buff",
            SourceRelation = !sourceExists || !targetExists
                ? "none"
                : sourceParty == targetParty ? "friendly" : "hostile",
            Rules = targetIsPlayer ? null : FindEnemy(targetId)?.EnemyInfo.StateRules,
            SpecificImmunityValue = immunityAttribute is null
                ? 0
                : Conditions.Attribute(targetId, immunityAttribute, immunity, passives),
            ResistanceThreshold = targetIsPlayer
                ? 0
                : Conditions.Attribute(targetId, "stateResistance", 0, passives),
        };
    }

    private void ApplyStateConsequences(string targetId, IReadOnlyList<string> states)
    {
        var disables = false;
        foreach (var state in states)
            if (state is "immobilized" or "stun" or "sleep") disables = true;

        if (!disables) return;
        if (targetId == PlayerCombatId)
        {
            _playerCombat?.Cancel();
            return;
        }

        var enemy = FindEnemy(targetId);
        if (enemy is not null) CancelEnemyAction(enemy);
    }

    private SkillReactionBuff? LearnedReactionBuff(string ownerId, string skillId)
    {
        var catalog = _loader.Skills;
        var member = _party?.Get(ownerId);
        SkillConfiguration? configuration = ownerId == PlayerCombatId ? _skills : member?.Skills;
        var classId = ownerId == PlayerCombatId ? _classId : member?.ClassId;
        if (configuration is null || classId is null || !catalog.Skills.ContainsKey(skillId)) return null;
        var loadout = configuration.Draft(catalog, classId);
        var level = loadout.LevelOf(skillId);
        if (level < 1) return null;

        var definition = catalog.SkillForGrowth(skillId, ownerId != PlayerCombatId);

        if (skillId is "armor-penetration" or "revenge-incarnate" or "bard-of-destruction"
            or "deep-breath" or "sniping" or "blood-revenge")
        {
            var ranks = definition?.ReactionsByRank;
            var index = Math.Min(level, ranks?.Count ?? 0) - 1;
            if (ranks is null || index < 0 || ranks[index] is not { } tier) return null;
            return tier.FirstOrDefault(reaction => reaction.Kind == skillId) is global::Inotia4.Domain.Combat.ISkillReactionWithBuff
                { } withBuff ? withBuff.Buff : null;
        }

        if (skillId == "whist")
        {
            var unit = definition?.Action?.CombatUnits?.OfType<BuffCombatUnit>().FirstOrDefault();
            if (unit is null || unit.Ranks.Count == 0) return null;
            var rank = unit.Ranks[Math.Min(level, unit.Ranks.Count) - 1];
            return new SkillReactionBuff(unit.Buff, rank.Strength, rank.Effect);
        }

        return null;
    }

    private void CombatFollowUp(string kind, string casterId, string targetId) =>
        CombatFollowUps.Run(kind, casterId, targetId, new WorldFollowUpPort(this));

    private sealed class ActionDispatchPort(WorldScene scene, string casterId, Action work,
        ActionDispatchDefinition definition) : IActionDispatchPort
    {
        private bool _stealthed;

        public bool IsStealthed()
        {
            _stealthed = scene.Conditions.HasState(casterId, "stealthed");
            return _stealthed;
        }

        public void Work()
        {
            work();
            if (definition.Shake == true) scene._feedbackView?.StartShake();
        }

        public void RemoveStealth()
        {
            scene.Conditions.RemoveState(casterId, "stealthed");
            if (scene.ActorNodeOf(casterId) is { } node) node.Visual.SetStealth(false);
        }

        public void AfterStealthBreak() =>
            scene.React(new ActionStealthBreakEvent { OwnerId = casterId });

        public void Sound()
        {
            if (definition.Sound is { } sound && scene.PartySideOf(casterId)) scene._audio?.Effect(sound);
        }
    }

    private sealed class WorldFollowUpPort(WorldScene scene) : ICombatFollowUpPort
    {
        public SkillCatalog Catalog => scene._loader.Skills;

        public CombatRuntime Runtime => scene.CombatRuntime;

        public (string ClassId, SkillLoadout Skills)? Loadout(string id)
        {
            if (id != WorldScene.PlayerCombatId || scene._skills is null) return null;
            return (scene._classId, scene._skills.Draft(scene._loader.Skills, scene._classId));
        }

        public Func<double> Random => scene._random.NextDouble;

        public bool Active() => !scene.StoryPlaying;

        public Combatant? Actor(string id) => scene.FindCombatant(id);

        public void CasterStrikes(string casterId, CasterStrikes strikes)
        {
            scene._actionPort ??= new SceneActionPort(scene);
            scene._dispatcher ??= new CombatActionDispatcher(scene._actionPort);
            scene._dispatcher.CasterStrikes(casterId, strikes);
        }

        public ITransitionPort Flight => new FollowUpTransitionPort(scene);

        public void Execute(string casterId, string? targetId, string skillId, int level, SkillAction action,
            Vec2? origin) =>
            scene.RunFollowUpUnits(casterId, targetId, skillId, level, action, origin);
    }

    private sealed class FollowUpTransitionPort(WorldScene scene) : ITransitionPort
    {
        public Combatant? Actor(string id) => scene.FindCombatant(id);

        public void Emit(FlightEvent flight) => scene.ApplyFlightEvent(flight);

        public void Effect(string name, Vec2 position) => scene.SpawnAttackEffect(name, "default", position, null);
    }

    private void RunFollowUpUnits(string casterId, string? targetId, string skillId, int level,
        SkillAction action, Vec2? origin)
    {
        var cue = action.Events.FirstOrDefault(item => item is UnitsEvent) as UnitsEvent;
        CombatUnitExecution.ExecuteSkillUnits(new SkillExecution
        {
            CasterId = casterId,
            Skill = new SkillPlayback(skillId, action, level),
            Cues = cue?.Cues ?? [],
            Origin = origin,
            SelectedTargetId = targetId,
        }, new SkillExecutionPort
        {
            Port = new PlayerCombatPort(this),
            SelectTarget = _ => { },
        });
    }

    private void SummonOwnerReactions(AttackContact contact, HitResult hit, string damageKind)
    {
        _ = (contact, hit, damageKind);
    }

    private void DisturbanceReaction(string attackerId, string defenderId)
    {
        if (defenderId != PlayerCombatId || _skills is null) return;

        var catalog = _loader.Skills;
        var threshold = SkillReactions.LearnedReactions(catalog, _classId, _skills.Draft(catalog, _classId))
            .OfType<DisturbanceReaction>().FirstOrDefault()?.ChanceThreshold ?? 0;
        if (!(threshold > 0) || (int)(_random.NextDouble() * 999) + 1 >= threshold) return;

        var self = FindCombatant(defenderId);
        if (self is null) return;

        var selfDefense = Fighter.EffectiveDefense(
            Math.Max(0, AttributeOf(defenderId, "defense")), Math.Max(0, AttributeOf(defenderId, "defenseRate")));
        var candidates = new List<Disturbance.IActor>();
        foreach (var actor in AllCombatants())
        {
            var defense = Fighter.EffectiveDefense(
                Math.Max(0, AttributeOf(actor.Id, "defense")), Math.Max(0, AttributeOf(actor.Id, "defenseRate")));
            candidates.Add(new DisturbanceCandidate(actor, actor.Team == self.Team,
                OwnSummon: false, defense));
        }

        var candidateId = Disturbance.Candidate(
            new DisturbanceCandidate(self, SameCamp: true, OwnSummon: false, selfDefense), candidates);
        if (candidateId is null || candidateId == CurrentTargetOf(attackerId)) return;
        _threat?.Taunt(candidateId, attackerId);
    }

    private sealed record DisturbanceCandidate(
        Combatant Actor, bool SameCamp, bool OwnSummon, int EffectiveDefense)
        : Disturbance.IActor
    {
        public string Id => Actor.Id;

        public Vec2 Position => Actor.Position;

        public CollisionBox Bounds => Actor.Bounds;
    }

    /// <summary>
    /// 血之复仇：每个学过它的队伍槽各判一次自己的已学等级；
    /// 来源就是该队员自己，所以不经过被攻击者。
    /// </summary>
    private void PartyRevengeReactions(string attackerId, string damageKind, string outcome)
    {
        foreach (var id in ActivePartySlots())
            React(new BloodRevengeEvent
            {
                OwnerId = id,
                OpponentId = attackerId,
                DamageKind = damageKind,
                Outcome = outcome,
            });
    }

    private void MoltenReflection(AttackContact contact, int ratePerThousand)
    {
        var defenderId = contact.TargetId;
        var attackerId = contact.CasterId;
        var defender = FindEnemy(defenderId);
        var isMonster = defender is not null;
        var source = isMonster
            ? new MoltenArmor.DefenseSource("monster", PhysicalAttack: AttributeOf(defenderId, "physicalAttack"), 0, 0)
            : new MoltenArmor.DefenseSource("character", 0,
                Defense: AttributeOf(defenderId, "defense"), DefenseRate: AttributeOf(defenderId, "defenseRate"));
        var damage = MoltenArmor.ReflectionDamage(source, ratePerThousand);
        MoltenDirectDamage(defenderId, attackerId, damage);

        var splash = MoltenArmor.RollSplash(damage, AttributeOf(defenderId, "fireSplashChance"), _random.NextDouble);
        if (splash is { } amount)
        {
            var defenderNode = ResolveActorNode(defenderId);
            if (defenderNode is not null && FindCombatant(defenderId) is { } sourceCombatant)
            {
                var selection = AttackSplash.SelectCenter(sourceCombatant, AllCombatants(), 4,
                    CurrentTargetOf(defenderId));
                foreach (var target in MoltenArmor.SplashTargets(sourceCombatant, selection.Center,
                             AllCombatants(), attackerId))
                    MoltenDirectDamage(defenderId, target.Id, amount);
            }
        }

        React(new MoltenReflectionCompletedEvent { OwnerId = defenderId, OpponentId = attackerId });
    }

    private void MoltenDirectDamage(string casterId, string targetId, int damage)
    {
        if (damage <= 0 || !Conditions.CanLoseHealth(targetId)) return;
        SettleHit(casterId, targetId, new HitResult(HitKind.Hit, damage));
    }

    private void HolySacrificeTransfer(AttackContact contact, HitResult hit, string damageKind)
    {
        var rate = AttributeOf(contact.TargetId, "damageTransferPerThousand");
        if (rate <= 0) return;

        var protector = Conditions.Snapshot(contact.TargetId)
            .FirstOrDefault(condition => condition.Kind == "buff" && condition.Id == "holy-sacrifice")?.SourceId;
        if (protector is null || !IsCombatantAlive(protector)) return;

        var damage = hit.Damage;
        var transferred = (int)Math.Truncate(damage * (double)rate / 1000);
        if (damageKind == "physical" && damage * rate < 1000) return;
        if (transferred >= damage) return;

        var protectorFighter = FindFighter(protector);
        if (protectorFighter is null) return;
        var resistance = damageKind == "physical"
            ? protectorFighter.PhysicalResistance
            : protectorFighter.MagicResistance;
        var damageToProtector = (int)Math.Truncate(transferred * (1000 - resistance) / 1000.0);
        hit = hit with { Damage = damage - transferred };
        if (damageToProtector > 0 && Conditions.CanLoseHealth(protector))
            SettleHit(contact.CasterId, protector, new HitResult(HitKind.Hit, damageToProtector));
    }

    private void AttackProc(AttackContact contact, HitResult hit, Vec2? targetPosition = null)
    {
        if (hit.Kind == HitKind.Miss) return;
        if (hit.Damage <= 0) return;

        var attributes = ActorAttributesOf(contact.CasterId);
        if (attributes is null) return;
        var classId = contact.CasterId == PlayerCombatId ? _classId : FindEnemy(contact.CasterId)?.EnemyInfo.Id;
        var baseDamage = DamageFormula.NormalDamageForClass(
            attributes.Value.PhysicalAttack, attributes.Value.PhysicalDamageRate, attributes.Value.StealthDamageRate,
            attributes.Value.MagicAttack, attributes.Value.MagicDamageRate, null);

        _attackProcs.Execute(baseDamage, new AttackProcPort(this, contact));
    }

    private void AttackProcDamage(string casterId, string targetId, int amount)
    {
        if (amount <= 0 || FindCombatant(targetId) is null || !Conditions.CanLoseHealth(targetId)) return;
        SettleHit(casterId, targetId, new HitResult(HitKind.Hit, amount));
    }

    private Vec2 AttackSplashCenter(Combatant source, IReadOnlyList<Combatant> candidates, int rangeUnits)
    {
        var selection = AttackSplash.SelectCenter(source, candidates, rangeUnits,
            CurrentTargetOf(source.Id));
        if (selection.TargetId is { } targetId && targetId != CurrentTargetOf(source.Id))
            _playerCombat?.SetReactionTarget(targetId);
        return selection.Center;
    }

    private int EquipmentLifeDrainPerThousand(string id) =>
        EquipmentAttributes.Recovery(id == PlayerCombatId ? _hero?.Bag : _party?.Get(id)?.Bag, id).LifeDrainPerThousand;

    private bool IsTwoHanded(string id)
    {
        if (id != PlayerCombatId || _hero is null) return false;
        var mainHand = _hero.Bag.EquippedItemId(PlayerCombatId, "main-hand");
        return mainHand is { Length: > 0 } &&
               _loader.Items.Items.GetValueOrDefault(mainHand)?.Equipment?.TwoHanded == true;
    }

    private sealed class AttackProcPort(WorldScene scene, AttackContact contact)
        : AttackProcExecutor.IAttackProcPort
    {
        public Func<double>? Random => scene._random.NextDouble;

        public int ReadChance(string key) => scene.AttributeOf(contact.CasterId, key);

        public void ApplyDamage(int amount) =>
            scene.AttackProcDamage(contact.CasterId, contact.TargetId, amount);

        public void ApplyBuff(string key)
        {
            var effect = scene.BattleContent.StatusAttackBuffs?.GetValueOrDefault(key);
            if (effect is not null)
                scene.ApplyActorBuff(contact.TargetId, key, 0, effect, contact.CasterId);
        }

        public int FireSplash(int amount)
        {
            var source = scene.FindCombatant(contact.CasterId);
            if (source is null) return 0;
            var candidates = scene.AllCombatants();
            var center = scene.AttackSplashCenter(source, candidates, 3);
            var targets = AttackSplash.Targets(source, center, candidates, 3);
            foreach (var target in targets)
                scene.AttackProcDamage(contact.CasterId, target.Id, amount);
            return targets.Count;
        }
    }
}
