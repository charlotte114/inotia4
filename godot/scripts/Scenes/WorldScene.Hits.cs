using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void SettleEnemyContact(EnemyNode enemy, string targetId, string hand) =>
        SettleBasicAttackContact(enemy.CombatId, targetId, hand, enemy.Attack);

    private void SettleHit(string casterId, string targetId, HitResult hit,
        string style = "weapon", bool periodic = false, bool sound = true)
    {
        RecordSummonContact(casterId, targetId);
        if (FindEnemy(targetId) is { } hitEnemy && !hitEnemy.Dead)
        {
            hitEnemy.Ai?.OnContact(casterId, targetId);
            hitEnemy.SummonAi?.OnContact(new AttackContact(casterId, targetId));
        }
        if (_allies.FirstOrDefault(ally => ally.MemberId == targetId) is { } hitAlly)
            hitAlly.Ai.OnContact(new AttackContact(casterId, targetId));

        if (!Conditions.CanLoseHealth(targetId)) return;

        if (hit.Damage != 0)
        {
            if (hit.Damage > 0) Conditions.RemoveState(targetId, "sleep");

            if (targetId == PlayerCombatId)
            {
                var player = _hero?.Player;
                if (player is null) return;
                var wasAlive = player.Value.Health > 0;
                SetPlayerHealth(player.Value.Health - hit.Damage);
                if (wasAlive && _playerHealth == 0)
                    _hits.DeferDefeat(targetId, () => { if (_playerHealth == 0) MemberDefeated(PlayerCombatId); });
            }
            else if (_party?.Get(targetId) is { } hitMember)
            {
                hitMember.SetHealth(hitMember.Player.Health - hit.Damage);
                // 伙伴也要在这一击结算完就地倒下，不能等下一帧的生死账。
                if (hitMember.Player.Health == 0 && !_fallen.Contains(targetId))
                    _hits.DeferDefeat(targetId, () => { if (MemberHealth(targetId) == 0) MemberDefeated(targetId); });
            }
            else
            {
                var target = FindEnemy(targetId);
                if (target is null || target.Dead) return;
                if (DamageEnemy(target, hit.Damage)) return;
                _hits.DeferDefeat(targetId, () =>
                {
                    if (target.Dead) KillEnemy(target, casterId);
                });
            }

            if (hit.Damage > 0)
            {
                _dealtDamage.Add(casterId);
                _threat?.Damage(casterId, targetId, hit.Damage);
            }
        }

        if (sound)
        {
            if (casterId == PlayerCombatId)
                _audio?.PlayerHit(_panel.WeaponKind, HitKindName(hit.Kind),
                    FindEnemy(targetId)?.EnemyInfo.Id);
            if (hit.Kind == HitKind.ShieldBlock && targetId == PlayerCombatId) _audio?.ShieldBlock();
        }

        if (hit.Damage > 0 && casterId != PlayerCombatId)
        {
            var attacker = FindEnemy(casterId);
            if (attacker is not null) _audio?.MonsterAttack(attacker.EnemyInfo.Id);
        }

        ShowHitFeedback(hit, targetId, casterId, style, periodic);
    }

    private void ApplyPeriodicTick(PeriodicTick tick)
    {
        if (_hits.IsAwaitingDefeat(tick.TargetId)) return;
        var attributes = ActorAttributesOf(tick.SourceId);
        if (attributes is null && tick.Effect is not (NormalDamageTick or VisualTick or FixedDamageTick)) return;

        var source = attributes is { } values ? new PeriodicSource
        {
            ClassId = tick.SourceId == PlayerCombatId ? _classId : _party?.Get(tick.SourceId)?.ClassId,
            Attributes = new CombatActorAttributes
            {
                PhysicalAttack = values.PhysicalAttack,
                MagicAttack = values.MagicAttack,
                PhysicalDamageRate = values.PhysicalDamageRate,
                MagicDamageRate = values.MagicDamageRate,
                StealthDamageRate = values.StealthDamageRate,
                MaxHealth = values.MaxHealth,
                PrimaryAttributes = values.Primary,
            },
            LifeFeastRate = AttributeOf(tick.SourceId, "lifeFeastRate"),
            AttributeValue = key => AttributeOf(tick.SourceId, key),
        } : null;

        var commands = CombatPeriodic.Resolve(tick.Effect, new PeriodicContext
        {
            BuffId = tick.BuffId,
            StackCount = tick.StackCount,
            Source = source,
            TargetHealingRate = AttributeOf(tick.TargetId, "healingPowerRate"),
        });

        void Heal(string id, HealCommand command)
        {
            RestoreHealth(id, command.Amount);
            if (command.Effect is { } effect) ShowAttachedEffect(effect, id);
        }

        foreach (var command in commands)
        {
            if (command is PeriodicVisualCommand visual) ShowAttachedEffect(visual.EffectName, tick.TargetId);
            else if (command.Amount > 0)
            {
                switch (command)
                {
                    case HealTargetCommand heal: Heal(tick.TargetId, heal); break;
                    case HealSourceCommand heal: Heal(tick.SourceId, heal); break;
                    case HealPartyCommand heal:
                        foreach (var id in ActivePartySlots()) Heal(id, heal);
                        break;
                    case DamageTargetCommand damage:
                        SettleHit(tick.SourceId, tick.TargetId, new HitResult(HitKind.Hit, damage.Amount), periodic: true);
                        break;
                }
            }
        }
    }

    /// <summary>
    /// 一次命中之后的有序反应链（ →
    /// <see cref="CombatReactionPipeline.Resolve"/>）。
    /// 每一步的先后都不能挪：骰子按次序消耗。
    /// </summary>
    private HitResult ResolveHitReactions(AttackContact contact, HitResult hit, string damageKind,
        string actionId, Vec2? targetPosition) =>
        CombatReactionPipeline.Resolve(contact, hit, damageKind, actionId,
            new WorldReactionPort(this), targetPosition);

    private static int DamageSourceValue(
        (int PhysicalAttack, int MagicAttack, int PhysicalDamageRate, int MagicDamageRate,
            int StealthDamageRate, int MaxHealth, PrimaryAttributes Primary) attributes, string source) =>
        source switch
        {
            "physicalAttack" => attributes.PhysicalAttack,
            "magicAttack" => attributes.MagicAttack,
            "maxHealth" => attributes.MaxHealth,
            "bestNormalDamage" => DamageFormula.BestNormalDamage(
                attributes.PhysicalAttack, attributes.PhysicalDamageRate, attributes.StealthDamageRate,
                attributes.MagicAttack, attributes.MagicDamageRate),
            _ => 0,
        };

    private int RearPenetrationBonus(string attackerId, string targetId)
    {
        var rate = AttributeOf(attackerId, "rearPenetrationRate");
        if (rate <= 0) return 0;
        return CurrentTargetOf(targetId) == attackerId ? 0 : rate;
    }

    private string? CurrentTargetOf(string id)
    {
        if (id == PlayerCombatId) return _playerCombat?.SelectedTargetId;
        return FindEnemy(id)?.Ai?.CurrentTargetId();
    }

    private void React(SkillReactionEvent reaction)
    {
        if (reaction is BloodThirstEvent thirst)
        {
            SkillReactions.ExecuteBloodThirst(thirst, _random.NextDouble,
                () => AttributeOf(thirst.OwnerId, "bloodThirstLifeDrainPerThousand"),
                () => AttributeOf(thirst.OwnerId, "bloodThirstManaRecovery"),
                ApplyReactionCommand);
            return;
        }

        IReadOnlyList<SkillReaction> reactions = [];
        if (reaction is not PhysicalAttackEffectsEvent and not PhysicalRevengeEvent
            and not PhysicalInstinctEvent and not PhysicalDefenseInstinctEvent)
        {
            var member = _party?.Get(reaction.OwnerId);
            SkillConfiguration? configuration = reaction.OwnerId == PlayerCombatId ? _skills : member?.Skills;
            var classId = reaction.OwnerId == PlayerCombatId ? _classId : member?.ClassId;
            if (configuration is null || classId is null) return;
            var loadout = configuration.Draft(_loader.Skills, classId);
            var companion = reaction.OwnerId != PlayerCombatId;
            if (reaction is SummonPhysicalSuccessEvent { SummonId: { } summonId } hit)
                ThreatSystem.SummonPhysicalHit(summonId, hit.OpponentId,
                    SkillReactions.SummonTauntChance(_loader.Skills, loadout, companion), _random.NextDouble);
            reactions = SkillReactions.LearnedReactions(_loader.Skills, classId, loadout, companion);
        }

        var commands = SkillReactions.Resolve(reactions, reaction,
            new FixedRandomPorts(_random.NextDouble, (owner, skill) => LearnedReactionBuff(owner, skill)));
        foreach (var command in commands) ApplyReactionCommand(command);
    }

    private void ReactToBuff(BuffReactionEvent reaction)
    {
        foreach (var command in BuffReactions.Resolve(Conditions.BuffReactions(reaction.OwnerId), reaction))
        {
            switch (command)
            {
                case ApplyBuffReactionCommand buff:
                    ApplyActorBuff(buff.TargetId, buff.Buff.Key, buff.Buff.RankPriority, buff.Buff.Effect,
                        buff.SourceId);
                    break;

                case RestoreBuffManaCommand mana:
                    RestoreMana(mana.TargetId, mana.Amount);
                    break;

                case PlayBuffReactionEffectCommand effect:
                    ShowAttachedEffect(effect.Effect, effect.TargetId);
                    break;

                case RedistributeThreatCommand redistribute:
                    _threat?.RedistributeAfterPhysicalHit(redistribute.SourceId, redistribute.TargetId,
                        redistribute.Damage);
                    break;

                case ApplyBuffStateCommand state:
                    ApplyReactionState(state.AttributeOwner, state.TargetId, state.State, state.DurationAttribute);
                    break;
            }
        }
    }

    private void ApplyReactionState(string attributeOwner, string targetId, string state, string durationAttribute)
    {
        var duration = AttributeOf(attributeOwner, durationAttribute);
        if (duration <= 0) return;

        var request = StateApplicationRequestOf(attributeOwner, targetId, state);
        var decision = StateApplication.Resolve(request, _random.NextDouble);
        if (!decision.Allowed) return;

        var normal = (int)Math.Truncate(duration * 15 / 10.0);
        var shortened = (int)Math.Truncate((duration >> 1) * 15 / 10.0);
        if (Conditions.ApplyStateFrames(targetId, state,
                decision.DurationScale == 0.5 ? shortened : normal, attributeOwner))
            ApplyStateConsequences(targetId, [state]);
        ApplyStateConsequences(targetId, [state]);
    }

    private void ApplyReactionCommand(SkillReactionCommand command)
    {
        switch (command)
        {
            case RestoreReactionHealthCommand restore:
                RestoreHealth(restore.TargetId, restore.Amount);
                break;

            case RestoreReactionManaCommand mana:
                RestoreMana(mana.TargetId, mana.Amount);
                break;

            case PlayReactionEffectCommand effect:
                ShowAttachedEffect(effect.Effect, effect.TargetId);
                break;

            case ResetReactionCooldownsCommand reset:
                CombatRuntime.ResetSkillCooldowns(reset.TargetId);
                break;

            case ApplyPartyBuffCommand party:
                foreach (var id in ActivePartySlots())
                    ApplyActorBuff(id, party.Buff.Key, party.Buff.RankPriority, party.Buff.Effect, party.SourceId);
                break;

            case ApplyReactionBuffCommand buff:
                ApplyActorBuff(buff.TargetId, buff.Buff.Key, buff.Buff.RankPriority, buff.Buff.Effect, buff.SourceId);
                break;
        }
    }

    private void ShowAttachedEffect(string effect, string targetId)
    {
        var node = ResolveActorNode(targetId);
        var clip = BattleContent.EffectClip(effect, "default");
        if (node is null || clip is null) return;

        var anchor = node.Definition.EffectAnchor;
        var sprite = EffectSprite.Create(clip, _mapLease!, anchor?.X ?? 0f, anchor?.Y ?? 0f);
        if (sprite is null) return;
        sprite.ZIndex = 1;
        node.AddChild(sprite);
    }

    private IReadOnlyList<string> ActivePartySlots() => _party?.ActiveIds ?? [PlayerCombatId];
}
