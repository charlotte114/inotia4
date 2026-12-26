using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    public void PoseCombatFrame(CombatAction action, int index)
    {
        var node = ResolveActorNode(action.Caster.Id);
        if (node is null) return;

        if (action.Skill is { } skill)
        {
            var name = skill.Clips?.GetValueOrDefault(action.Facing)
                       ?? SkillActionRules.SkillClipName(skill.Id, action.Facing);
            if (!node.Definition.HasClip(name)) return;
            if (node.Visual.Animation != name) node.Visual.Play(name);
            return;
        }

        if (action.BasicAttack is { } attack) node.DrawAttackFrame(attack, action.Facing, index);
    }

    private ActorNode? ResolveActorNode(string id)
    {
        if (id == PlayerCombatId) return _player;
        var ally = FindAllyNode(id);
        if (ally is not null) return ally;
        var enemy = FindEnemy(id);
        return enemy is { Dead: false } ? enemy : null;
    }

    public bool IsCombatantAlive(string id)
    {
        if (id == PlayerCombatId) return _playerHealth > 0;
        if (_party is not null && _party.Get(id) is not null) return _party.Alive(id);
        var enemy = FindEnemy(id);
        return enemy is { Dead: false };
    }

    public void SpawnAttackEffect(string name, string variant, Vec2 position, string? placement, string? recipientId = null)
    {
        EffectSpawnedHook?.Invoke(name, variant);
        var clip = BattleContent.EffectClip(name, variant);
        if (clip is null)
        {
            GD.PushWarning($"[effect] 战斗特效缺失：{name}（{variant}）");
            return;
        }

        var recipient = recipientId is not null ? ResolveActorNode(recipientId) : null;
        if (placement == "attached")
        {
            if (recipient is null) return;
            var anchor = BattleContent.AttackEffects.GetValueOrDefault(name)?.AttachmentPoint == "feet"
                ? new Vec2(0, 0)
                : recipient.Definition.EffectAnchor is { } point ? new Vec2(point.X, point.Y) : Vec2.Zero;
            position = anchor;
        }

        var sprite = EffectSprite.Create(clip, _mapLease!, position.X, position.Y);
        if (sprite is null) return;
        if (placement == "attached")
        {
            sprite.ZIndex = 1;
            recipient!.AddChild(sprite);
            return;
        }
        if (placement == "above-characters") sprite.ZIndex = AboveCharactersZIndex;
        else if (placement == "ground") sprite.ZIndex = -1;
        _mapRoot?.AddChild(sprite);
    }

    public void ApplyFlightEvent(FlightEvent flight)
    {
        switch (flight)
        {
            case FlightStartEvent start:
            {
                var sprite = SpawnFlightVisual(start.Effect, start.Position, start.Heading,
                    start.Directional, start.AboveCharacters);
                if (sprite is not null)
                    _flights[start.Id] = new FlightVisual(sprite, start.Effect, start.Directional,
                        start.Heading, start.AboveCharacters);
                break;
            }

            case FlightStepEvent step:
            {
                if (!_flights.TryGetValue(step.Id, out var moving)) break;

                if (moving.Directional && moving.Heading != step.Heading)
                {
                    if (GodotObject.IsInstanceValid(moving.Node)) moving.Node.QueueFree();
                    var rebuilt = SpawnFlightVisual(moving.Effect, step.Position, step.Heading,
                        moving.Directional, moving.AboveCharacters);
                    if (rebuilt is not null)
                        _flights[step.Id] = moving with { Node = rebuilt, Heading = step.Heading };
                    break;
                }

                if (GodotObject.IsInstanceValid(moving.Node))
                    moving.Node.Position = new Vector2(step.Position.X, step.Position.Y);
                break;
            }

            case FlightEndEvent end:
                if (!_flights.Remove(end.Id, out var done)) break;
                if (GodotObject.IsInstanceValid(done.Node)) done.Node.QueueFree();
                break;
        }
    }

    private readonly record struct FlightVisual(Node2D Node, string Effect, bool Directional, int Heading,
        bool AboveCharacters);

    /// <summary>
    /// 在途特效：照 取片段——定向弹道用 <c>heading-&lt;角度&gt;</c>，
    /// 其余用 <c>default</c>。
    ///
    /// 之前把角度折成四向（south/east/…）再取，可弓箭与魔法弹的素材只有
    /// <c>heading-0/45/…</c> 这一套角度键、四向一个都没有，于是整支箭／法术弹取不到片段，
    /// 表现就是「游侠和巫术师平 A 没特效」。四向只该用在人物动作上，弹道不能这么折。
    /// </summary>
    private Node2D? SpawnFlightVisual(string effect, Vec2 position, int heading, bool directional,
        bool aboveCharacters)
    {
        var variant = directional ? $"heading-{heading}" : "default";
        var clip = BattleContent.EffectClip(effect, variant);
        if (clip is null)
        {
            GD.PushWarning($"[effect] 在途特效缺失：{effect}（{variant}）");
            return null;
        }

        var sprite = EffectSprite.Create(clip, _mapLease!, position.X, position.Y, loop: true);
        if (sprite is null) return null;
        sprite.ZIndex = aboveCharacters ? AboveCharactersZIndex : (int)position.Y + 1;
        _mapRoot?.AddChild(sprite);
        return sprite;
    }

    public void FlashScreen(float transparency)
    {
        if (transparency <= 0f) return;
        var color = new Color(1f, 1f, 1f, Mathf.Clamp(transparency, 0f, 1f));
        _fadeTween?.Kill();
        _fade.Color = color;
        _fade.Modulate = new Color(1f, 1f, 1f, 1f);
        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(_fade, "modulate:a", 0f, .18f);
    }

    public void NotifyCombat(string name, IReadOnlyDictionary<string, object?> data)
    {
        if (!_combatNotices) return;
        GD.Print($"[combat] {name}：{string.Join("，", data.Select(pair => $"{pair.Key}={pair.Value}"))}");
    }

    public bool CanSummonAt(Vec2 position, CollisionBox bounds) =>
        _grid is not null && _grid.CanStandInRect(new Rect(
            position.X + bounds.X, position.Y + bounds.Y, bounds.Width, bounds.Height));

    public Vec2? NearestSummonSpot(Vec2 position, CollisionBox bounds, Vec2? preferred = null)
    {
        if (preferred is { } want && CanSummonAt(want, bounds)) return want;

        const int grid = 8;
        for (var radius = grid; radius <= 96; radius += grid)
        for (var dx = -radius; dx <= radius; dx += grid)
        for (var dy = -radius; dy <= radius; dy += grid)
        {
            if (Math.Abs(dx) != radius && Math.Abs(dy) != radius) continue;
            var spot = new Vec2(position.X + dx, position.Y + dy);
            if (CanSummonAt(spot, bounds)) return spot;
        }

        return null;
    }

    public void BeginSummons(string ownerId) => _summonsByOwner[ownerId] = [];

    public string? SummonCreature(string ownerId, string enemyId, Vec2 position, SummonStats? stats = null)
    {
        var definition = _loader.Battle.Enemies.FirstOrDefault(enemy => enemy.Id == enemyId);
        if (definition is null)
        {
            GD.PushWarning($"[summon] 找不到敌人定义：{enemyId}");
            return null;
        }

        var node = new EnemyNode { Name = $"summon-{++_summonSerial}" };
        _entities.AddChild(node);
        node.SetupEnemy(definition, _textures);
        if (stats is not null) node.ApplySummonStats(stats);
        node.SummonedBy = ownerId;
        node.TeleportTo(new Vector2(position.X, position.Y));
        node.Home = position;
        _enemies.Add(node);

        AttachEnemyCombat(node);
        var id = node.CombatId;
        if (!_summonsByOwner.TryGetValue(ownerId, out var list)) _summonsByOwner[ownerId] = list = [];
        list.Add(id);
        return id;
    }

    public void SetManaAbsolute(string id, int value)
    {
        if (id == PlayerCombatId)
        {
            _hero?.SetMana(value);
            return;
        }

        if (_party?.Get(id) is { } member)
        {
            member.SetMana(value);
            return;
        }

        var enemy = FindEnemy(id);
        if (enemy is null || enemy.Dead || enemy.SpawnKey is not { Length: > 0 } key) return;
        _mapRoster?.SetEnemyMana(key, value, enemy.EnemyInfo);
    }

    private void EnsurePlayerCombat()
    {
        if (_playerCombat is not null) return;

        _playerAttack = ResolvePlayerAttack();
        var port = new PlayerCombatPort(this);
        _playerCombat = new CombatController(PlayerCombatId, _playerAttack, port);
        CombatRuntime.RegisterActor(PlayerCombatId, _playerCombat);
        _heroAi ??= new PartyController(PlayerCombatId, new HeroPartyPort(this), _playerCombat);
    }

    public void NoticeSkillSound(SkillPlayback skill) => _audio?.PlayerSkill(skill.Id);

    public bool ActiveSummonsOf(string ownerId) =>
        _summonsByOwner.TryGetValue(ownerId, out var list) &&
        list.Any(id => FindEnemy(id) is { Dead: false });

    public bool SpendPlayerMana(int cost) => _hero is { } hero && hero.SpendMana(cost);

    public IActorCooldownPort CooldownsFor(string id) => _cooldowns.ForActor(id);

    public string? PlayerCastSkill(string skillId)
    {
        if (!CanControl()) return "busy";
        var catalog = _loader.Skills;
        var definition = catalog.Skills.ContainsKey(skillId)
            ? catalog.SkillForGrowth(skillId, ControlledId != PlayerCombatId) : null;
        if (definition?.Action is null) return "no-skill";

        if (ControlledId != PlayerCombatId)
        {
            var ally = FindPartyAlly(ControlledId);
            var member = _party?.Get(ControlledId);
            if (ally is null || member is null) return "unavailable";
            var memberLevel = member.Skills.Draft(catalog, member.ClassId).LevelOf(skillId);
            if (memberLevel < 1 || PartySkillManaCost(member.Id, skillId, memberLevel) is not { } manaCost)
                return "not-equipped";
            var memberPlayback = new SkillPlayback(skillId, definition.Action, memberLevel, manaCost);
            return ally.Ai.CombatController.RequestManualSkill(memberPlayback) switch
            {
                "busy" => "busy",
                "unavailable" => "unavailable",
                "no-mana" => "no-mana",
                "cooldown" => "cooldown",
                "no-target" => "no-target",
                _ => null,
            };
        }

        if (_skills is null || !_skills.IsEquipped(skillId)) return "not-equipped";

        EnsurePlayerCombat();
        var loadout = _skills.Draft(catalog, _classId);
        var level = loadout.LevelOf(skillId);
        if (level < 1) return "not-equipped";

        var playback = new SkillPlayback(skillId, definition.Action, level);
        return _playerCombat!.RequestManualSkill(playback) switch
        {
            "busy" => "busy",
            "unavailable" => "unavailable",
            "no-mana" => "no-mana",
            "cooldown" => "cooldown",
            "no-target" => "no-target",
            _ => null,
        };
    }

    public void NotifySkillContact(AttackContact contact)
    {
        CountPartyHit(contact.CasterId, contact.TargetId);
        var target = FindEnemy(contact.TargetId);
        target?.Ai?.OnContact(contact.CasterId, contact.TargetId);
    }

    public void SettleAreaContact(BasicAreaContact contact)
    {
        _hits.Run(() =>
        {
            var caster = FindCombatant(contact.CasterId);
            var targeting = contact.BasicAttack.Definition.Targeting;
            if (caster is null || targeting is null) return true;

            var rangeBonus = AttributeOf(contact.CasterId, "attackRangeBonusUnits");
            var cue = new SkillEffectCue
            {
                Target = targeting.Target,
                TargetRangePx = targeting.TargetRangePx,
                TargetRangeMetric = targeting.TargetRangeMetric,
            };
            var targets = CueTargets.Resolve(cue, caster, null, AllCombatants(), rangeBonusUnits: rangeBonus);
            foreach (var target in targets.Take(SkillUnitSequence.MaxSkillTargets))
                SettleBasicAttackContact(contact.CasterId, target.Id, "main-hand", contact.BasicAttack);
            return true;
        });
    }

    public void RunInHitResolution(Action work) => _hits.Run(() =>
    {
        work();
        return true;
    });

    public void ShowUnitFeedback(SkillUnitHit hit, SkillUnitOutcome outcome, SkillEffectCue cue)
    {
        if (outcome == SkillUnitOutcome.Skipped) return;
        if (outcome == SkillUnitOutcome.Failure && cue.UnitFeedbackPolicy != "always") return;

        foreach (var visual in cue.Effects)
        {
            var id = visual.Recipient == "caster" ? hit.CasterId : hit.TargetId;
            var actor = FindCombatant(id);
            if (actor is not null)
                SpawnAttackEffect(visual.Effect, "default", actor.Position, visual.Placement, id);
        }
    }
}
