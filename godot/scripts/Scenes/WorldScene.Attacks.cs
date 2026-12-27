using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private string CurrentStanceKey()
    {
        var equipment = _bag is null ? [] : _bag.EquipmentItems(_bag.EquipmentFor(PlayerCombatId));
        var main = equipment.GetValueOrDefault("main-hand") is { Length: > 0 } mainId &&
                   _loader.Items.Items.TryGetValue(mainId, out var mainItem) ? mainItem.Kind : "unarmed";
        var off = equipment.GetValueOrDefault("off-hand") is { Length: > 0 } offId &&
                  _loader.Items.Items.TryGetValue(offId, out var offItem) ? offItem.Kind : "empty";
        return $"{main}:{off}";
    }

    private int SkillRankOrZero(string skillId)
    {
        if (_skills is null || _classId is null) return 0;
        try
        {
            return _skills.SkillLevel(skillId);
        }
        catch (ArgumentException)
        {
            return 0;
        }
    }

    private ResolvedBasicAttack? ResolvePlayerAttack()
    {
        try
        {
            return EquipmentAttack(_player.Definition);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[combat] {_classId} 的普攻无法解析，主角按不能普攻处理：{error.Message}");
            return null;
        }
    }

    /// <summary>
    /// 某个角色当前装备的普攻：按换装配方取这组武器的规则，片段名是写死的四向攻击
    /// （人物动作本身由那一组武器的姿态给，所以匕首、双手剑、法杖、弓各有各的挥法）。
    /// </summary>
    private ResolvedBasicAttack EquipmentAttack(ActorDefinition actor, string memberId = PlayerCombatId,
        string? classId = null)
    {
        var recipe = CostumeRecipeFor(memberId, classId)
                     ?? throw new InvalidOperationException($"{memberId} 没有换装配方");
        if (recipe.Attack is not { } attack) throw new InvalidOperationException("这组武器缺少普攻规则");
        return BasicAttackRules.Resolve(new Dictionary<string, BasicAttackDefinition> { ["equipped"] = attack },
            actor, new BasicAttackBinding
            {
                ProfileId = "equipped",
                Clips = new Dictionary<string, string>
                {
                    ["north"] = "attack-north",
                    ["south"] = "attack-south",
                    ["east"] = "attack-east",
                    ["west"] = "attack-west",
                },
            }, followUps: recipe.AttackFollowUps.Select(step =>
                ResolveWardrobeAttack(step, "follow-up", actor)).ToArray());
    }

    private CostumeRecipe? CostumeRecipeFor(string id, string? classId = null)
    {
        try
        {
            // 换装配方要的是**物品 id**；背包槽位里存的是条目 id，必须经 EquipmentItems 换算。
            // 职业只影响技能姿态的覆盖，所以要按这名成员自己的职业取（伙伴不是主角那个职业）。
            return WardrobeRules.CostumeRecipe(_loader.Wardrobe, _loader.Items,
                _bag.EquipmentItems(_bag.EquipmentFor(id)), classId ?? _classId);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[combat] {id} 的换装配方无法计算：{error.Message}");
            return null;
        }
    }

    private ResolvedBasicAttack ResolveWardrobeAttack(WardrobeAttack attack, string profileId,
        ActorDefinition actor) =>
        BasicAttackRules.Resolve(new Dictionary<string, BasicAttackDefinition> { [profileId] = attack },
            actor, new BasicAttackBinding { ProfileId = profileId, Clips = attack.Clips });

    public BasicAttackSelection SelectPlayerBasicAttack(ResolvedBasicAttack normal) =>
        SelectBasicAttack(PlayerCombatId, _classId, normal);

    public BasicAttackSelection SelectBasicAttack(string memberId, string classId, ResolvedBasicAttack normal)
    {
        if (_bag is null) return BasicAttackSelection.Of(normal);
        var actor = ActorDefinitionOf(memberId) ?? _player.Definition;
        var offhand = _bag.EquippedItemId(memberId, "off-hand");
        // 副手拿的算不算「一件武器」看物品自己的 dualWield 标记（ 的
        // `rule.dualWield`）：双手剑、弓、法杖同样占 main-hand 槽，却不能拿来双持。
        var offhandIsMainHandWeapon = offhand is not null &&
            _loader.Items.Items.GetValueOrDefault(offhand)?.Equipment is { DualWield: true };

        if (EquipmentAttributes.ChooseDualWield(classId, offhandIsMainHandWeapon,
                _random.NextDouble, () => AttributeOf(memberId, "offhandAttackChance")))
        {
            var profile = CostumeRecipeFor(memberId, classId)?.DualWieldAttack;
            if (profile is null) return BasicAttackSelection.Of(normal);
            return BasicAttackSelection.Of(ResolveWardrobeAttack(profile, "dual-wield", actor));
        }

        if (AttributeOf(memberId, "frenzyAttackChance") <= 0) return BasicAttackSelection.Of(normal);
        var roll = (int)Math.Floor(_random.NextDouble() * 999) + 1;
        if (roll >= AttributeOf(memberId, "frenzyAttackChance")) return BasicAttackSelection.Of(normal);

        var frenzyRecipe = CostumeRecipeFor(memberId, classId);
        if (frenzyRecipe?.FrenzyAttack is null && frenzyRecipe?.FrenzyWaitFrames is null)
            throw new InvalidOperationException("当前装备缺少战栗的狂气动作定义");
        var durationFrames = _session.FrenzyAnimations.Select(memberId,
            frenzyRecipe?.FrenzyAttack?.CycleFrames,
            frenzyRecipe?.FrenzyWaitFrames ?? frenzyRecipe!.FrenzyAttack!.CycleFrames);
        return frenzyRecipe?.FrenzyAttack is { } frenzy
            ? BasicAttackSelection.Of(ResolveWardrobeAttack(frenzy, "frenzy", actor))
            : BasicAttackSelection.Wait(durationFrames);
    }

    public Action PlayCombatAction(CombatAction action, Action<int> frame, Action complete)
    {
        var node = ResolveActorNode(action.Caster.Id);
        if (node is null)
        {
            complete();
            return () => { };
        }

        if (action.Caster.Id == PlayerCombatId)
        {
            FacePlayer(action.Facing);
            _combatApproach = null;
        }

        action.GetAttackSpeedRate = () =>
            Conditions.Attribute(action.Caster.Id, "attackSpeedRate", 1000, PassivesOf(action.Caster.Id));

        var timing = new ActionTiming(1, CombatClock.LogicFrameMs);
        if (action.Skill is { } skill)
            timing = new ActionTiming(skill.SourceFrames(node.Definition, action.Facing), CombatClock.LogicFrameMs);
        else if (action.BasicAttack is { } attack)
        {
            node.BeginAttack(attack, action.Facing);
            var frames = attack.Clips.TryGetValue(action.Facing, out var name) &&
                         node.Definition.Clips.TryGetValue(name, out var clip) ? clip.Frames : 1;
            timing = new ActionTiming(frames, attack.FrameDurationMs);
        }

        var cancel = CombatRuntime.Play(action, timing, frame, () =>
        {
            if (GodotObject.IsInstanceValid(node)) node.EndAttack();
            complete();
        });

        return () =>
        {
            cancel();
            if (GodotObject.IsInstanceValid(node)) node.EndAttack();
        };
    }

    public void DispatchCombatFrame(CombatAction action, int index, Action<string, string?> contact,
        SkillUnitsReady unitsReady, Action? areaContact)
    {
        _actionPort ??= new SceneActionPort(this);
        _dispatcher ??= new CombatActionDispatcher(_actionPort);
        if (action.Caster.Id == PlayerCombatId) _playerDispatchedFrames += 1;

        _hits.Run(() =>
        {
            // 命中的表现反馈：震屏、震动与一条音效。
            // 音效只给玩家阵营的施法者——与原版口径一致，否则切走后怪物技能会静音。
            void Feedback(FeedbackEvent feedback)
            {
                if (feedback.Shake == true) _feedbackView?.StartShake();
                if (feedback.Sound is { } sound && PartySideOf(action.Caster.Id)) _audio?.Effect(sound);
            }

            void Dispatch(ActionDispatchDefinition definition, Action work, Action? afterDispatch)
            {
                _hits.Run(() =>
                {
                    ActionDispatch.Run(definition.BreaksStealth, new ActionDispatchPort(this, action.Caster.Id,
                        work, definition));
                    return true;
                });
                afterDispatch?.Invoke();
            }

            _dispatcher.Frame(action, index,
                (targetId, hand) => contact(targetId, hand), unitsReady,
                feedback: Feedback,
                dispatch: Dispatch,
                area: areaContact);
            return true;
        });
    }

    public void SettlePlayerContact(string targetId, string? hand)
    {
        _playerContacts += 1;
        Haptic(18);
        SettleBasicAttackContact(PlayerCombatId, targetId, hand, _playerAttack);
    }

    private void Haptic(int milliseconds)
    {
        if (_displaySettings is not { Haptics: true }) return;
        Input.VibrateHandheld(milliseconds);
    }

    private void SettleBasicAttackContact(string casterId, string targetId, string? hand,
        ResolvedBasicAttack? attack)
    {
        _hits.Run(() =>
        {
            RecordSummonContact(casterId, targetId);
            CountPartyHit(casterId, targetId);
            if (FindEnemy(targetId) is { } hitEnemy && !hitEnemy.Dead)
            {
                hitEnemy.Ai?.OnContact(casterId, targetId);
                hitEnemy.SummonAi?.OnContact(new AttackContact(casterId, targetId, Hand: hand));
            }
            if (_allies.FirstOrDefault(ally => ally.MemberId == targetId) is { } hitAlly)
                hitAlly.Ai.OnContact(new AttackContact(casterId, targetId, Hand: hand));

            if (!Conditions.CanLoseHealth(targetId))
            {
                ShowHitFeedback(new HitResult(HitKind.Hit, 0), targetId,
                    casterId, attack?.Definition.HitEffectStyle ?? "weapon");
                return true;
            }

            var source = FindFighter(casterId);
            var target = FindFighter(targetId);
            if (source is null || target is null || attack is null) return true;

            var damage = attack.Definition.Damage;
            var damageKind = string.IsNullOrEmpty(damage.Effect) ? "physical" : damage.Effect;
            var attributes = ActorAttributesOf(casterId);
            if (attributes is null) return true;

            var rear = damageKind == "physical" ? RearPenetrationBonus(casterId, targetId) : 0;

            var prepared = DamageFormula.Prepare(damage, 1, attributes.Value.Primary);
            var amount = prepared is null
                ? 0
                : BasicAttackRules.StrikeDamage(prepared, DamageSourceValue(attributes.Value, prepared.Source),
                    hand, _bag, casterId, _loader.Stats);

            var hit = damageKind == "magic"
                ? HitResolver.RollMagic(source, target, _random.NextDouble, amount)
                : HitResolver.RollPhysical(source, target, _random.NextDouble, amount, rear);

            hit = ResolveHitReactions(new AttackContact(casterId, targetId, Hand: hand, BasicAttack: attack),
                hit, damageKind, "basic-attack",
                FindCombatant(targetId)?.Position);
            SettleHit(casterId, targetId, hit, attack.Definition.HitEffectStyle ?? "weapon");

            if (targetId == PlayerCombatId && hit.Landed) Haptic(28);
            return true;
        });
    }

    public void ClearPlayerActionVisuals()
    {
        CombatRuntime.Cancel(PlayerCombatId);
        _player.EndAttack();
    }
}
