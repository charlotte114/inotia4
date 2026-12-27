using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private sealed record PartyAlly(PartyAllyNode Node, string MemberId, PartyController Ai, PartyWorldPort Port,
        OverheadStatus Overhead)
    {
        public bool Fallen;
    }

    private ActorNode ControlledNode() =>
        ControlledId == PlayerCombatId ? _player : FindAllyNode(ControlledId) ?? _player;

    public bool SwitchControl(string id)
    {
        if (_party is null || !_party.SwitchControl(id)) return false;
        _route = null;
        _combatApproach = null;
        _heroFollow = null;
        foreach (var ally in _allies)
        {
            ally.Ai.Cancel();
            ally.Node.HaltMotion();
        }

        _heroAi?.Cancel();
        _awaitingInputRelease = true;
        return true;
    }

    private void SyncAllies()
    {
        if (_party is null) return;
        var signature = string.Join('|', _party.ActiveIds);
        if (signature == _partySignature) return;
        _partySignature = signature;
        _outfitBagRevision = -1;

        var active = new HashSet<string>(_party.ActiveIds);
        foreach (var ally in _allies.ToList())
        {
            if (active.Contains(ally.MemberId) && GodotObject.IsInstanceValid(ally.Node)) continue;
            if (GodotObject.IsInstanceValid(ally.Node)) ally.Node.QueueFree();
            ally.Ai.Dispose();
            CombatRuntime.RemoveActor(ally.MemberId);
            _allies.Remove(ally);
        }

        foreach (var memberId in _party.ActiveIds)
        {
            if (memberId == PlayerCombatId) continue;
            if (_allies.Any(ally => ally.MemberId == memberId)) continue;
            var companion = _party.Get(memberId);
            if (companion is null) continue;
            var baseActor = _loader.World.Actors.GetValueOrDefault(companion.Definition.Actor);
            if (baseActor?.Collision is null) continue;

            // 换装外观：底稿是伙伴的本体素材，
            // 职业只通过配方里的技能姿态覆盖同名片段——所以不合并职业的人物片段。
            var outfit = _outfits is null || _bag is null
                ? null
                : _outfits.Prepare(baseActor, _bag.EquipmentItems(_bag.EquipmentFor(memberId)),
                    companion.ClassId, baseActor.Id, _outfits.ChannelFor($"member:{memberId}"));
            var appearance = outfit?.Actor ?? baseActor;

            var node = new PartyAllyNode { Name = $"ally-{memberId}", MemberId = memberId };
            node.Setup(appearance, _textures);
            var overhead = new OverheadStatus { Name = $"overhead-{memberId}" }
                .Build(_loader.StatusHud, _heroLease);
            node.AddChild(overhead);
            _entities.AddChild(node);

            var landing = PartyLanding(appearance.Collision, node) ?? _position;
            node.TeleportTo(new Vector2(landing.X, landing.Y));

            var port = new PartyWorldPort(this, node, memberId);
            // 普攻按他自己的装备取：换武器就换动作与特效，
            // 双持、狂气也照这条走；装备组合解析不出来才退回职业绑定，绝不让伙伴不能普攻。
            var attack = ResolveMemberAttack(memberId, companion.ClassId, appearance);
            if (attack is not null) _memberAttacks[memberId] = attack;
            var ai = new PartyController(memberId, port, new CombatController(memberId, attack, port));
            port.Ai = ai;
            CombatRuntime.RegisterActor(memberId, ai.CombatController);
            _allies.Add(new PartyAlly(node, memberId, ai, port, overhead));
            if (!companion.Alive) MarkAllyFallen(node);
        }
    }

    private void MarkAllyFallen(PartyAllyNode node)
    {
        node.HaltMotion();
        node.Visible = false;
    }

    private void SeparatePartyAllies()
    {
        if (_allies.Count < 2) return;
        if (_storyPlaying || _defeated) return;

        for (var i = 0; i < _allies.Count; i++)
        {
            var first = _allies[i];
            if (!CanShuffleAlly(first)) continue;
            for (var j = i + 1; j < _allies.Count; j++)
            {
                var second = _allies[j];
                if (!CanShuffleAlly(second)) continue;

                var delta = second.Node.Position - first.Node.Position;
                var distance = delta.Length();
                if (distance >= AllyMinSpacing) continue;

                var axis = distance > 0.01f ? delta / distance : Vector2.Right;
                var push = Mathf.Min((AllyMinSpacing - distance) * 0.5f, AllyNudgeStep);
                if (!TryNudgeAlly(second, axis * push)) TryNudgeAlly(first, -axis * push * 2f);
                else TryNudgeAlly(first, -axis * push);
            }
        }
    }

    /// <summary>
    /// 能不能被这次轻推动一下：上阵、活着、可见、不是当前被操控的那个，而且没在接近或出手。
    ///
    /// 最后这条是防抖：出手时两个人都往同一个目标身上凑，这时推开可能把人推出攻击距离，
    /// 下一步 AI 又走回来，来回就是可见的抽搐。战斗中宁可让他们叠着。
    /// </summary>
    private bool CanShuffleAlly(PartyAlly ally) =>
        GodotObject.IsInstanceValid(ally.Node) && !ally.Fallen && ally.Node.Visible &&
        ally.MemberId != ControlledId && Conditions.CanMove(ally.MemberId) &&
        ally.Ai.ActionState() == CombatState.Idle;

    private bool TryNudgeAlly(PartyAlly ally, Vector2 delta)
    {
        var target = ally.Node.Position + delta;
        if (!_grid.CanStandOnTerrain(target.X, target.Y)) return false;
        ally.Node.Position = target;
        return true;
    }

    public string MemberClassId(string memberId) =>
        memberId == PlayerCombatId ? _classId : _party?.Get(memberId)?.ClassId ?? _classId;

    public ResolvedBasicAttack? MemberAttackOf(string memberId) =>
        _memberAttacks.GetValueOrDefault(memberId);

    /// <summary>
    /// 伙伴普攻解析：按**他自己的装备**取这组武器的规则，
    /// 所以匕首、双手剑、法杖、弓各有各的动作与特效，双持与狂气也能落到伙伴身上。
    /// 装备组合没有普攻规则（或外观缺失）时退回职业绑定——原版遇到这种情形直接抛错，这里留一条退路，
    /// 免得一个内容缺口让整支队伍停止出手。
    /// </summary>
    private ResolvedBasicAttack? ResolveMemberAttack(string memberId, string classId, ActorDefinition actor)
    {
        try
        {
            return EquipmentAttack(actor, memberId, classId);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[combat] {memberId} 的装备普攻无法解析，退回职业绑定：{error.Message}");
        }

        _battle ??= _loader.Battle;
        var definition = _battle.Classes.FirstOrDefault(@class => @class.Id == classId);
        if (definition?.BasicAttack is null) return null;

        try
        {
            return BasicAttackRules.Resolve(_battle.BasicAttacks, definition.Actor, definition.BasicAttack);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[combat] {classId} 的普攻无法解析，伙伴按不能普攻处理：{error.Message}");
            return null;
        }
    }

    internal bool CanSelectPartySkill(string memberId, SkillAction action)
    {
        // 快捷栏也会调用。只在相应技能上查装备、召唤物和生命上限。
        var hasShield = action.RequiredOffhand == "shield" && (memberId == PlayerCombatId
            ? PlayerHasOffhandShield : _party?.Get(memberId)?.Panel.OffHandShield == true);
        var maxHealth = action.MinHealthRatePerThousand is null ? 0 : ResourceCapacityOf(memberId, "maxHealth");
        return SkillActionRules.CanSelectPartySkill(action, MemberHealth(memberId), maxHealth,
            hasShield, action.RequiresActiveSummon && ActiveSummonsOf(memberId));
    }

    internal int? PartySkillManaCost(string memberId, string skillId, int level, int? fallback = null)
    {
        if (!_loader.Skills.Skills.TryGetValue(skillId, out var skill)) return fallback;
        if (skill.BaseManaCost(level, companion: memberId != PlayerCombatId) is not { } cost) return null;
        return CombatResources.CalculateManaCost(cost,
            AttributeOf(memberId, "manaCostRate"), AttributeOf(memberId, "manaCostReductionRate"));
    }

    public IReadOnlyList<EnemyPlayableSkill> PartySkillsFor(string memberId)
    {
        var isPlayer = memberId == PlayerCombatId;
        var member = isPlayer ? null : _party?.Get(memberId);
        var classId = isPlayer ? _classId : member?.ClassId;
        _battle ??= _loader.Battle;
        var classDef = _battle.Classes.FirstOrDefault(@class => @class.Id == classId);
        if (classDef is null) return [];

        var loadout = isPlayer
            ? _skills?.Draft(_loader.Skills, _classId)
            : member!.Skills.Draft(_loader.Skills, member.ClassId);
        if (loadout is null) return [];

        var mana = isPlayer ? _hero?.Player.Mana ?? 0 : member!.Player.Mana;
        var frequencies = _party?.AiFrequency(memberId) ?? [];
        var skills = new List<EnemyPlayableSkill>();
        foreach (var skillId in classDef.SkillIds)
        {
            var skill = _loader.Skills.SkillForGrowth(skillId, companion: !isPlayer);
            var level = loadout.LevelOf(skillId);
            if (skill.Action is not { } action || level == 0) continue;

            var manaCost = PartySkillManaCost(memberId, skillId, level);
            skills.Add(new EnemyPlayableSkill
            {
                Id = skillId,
                Name = skill.Name,
                Action = action,
                Level = level,
                ManaCost = manaCost,
                Frequency = mana >= (manaCost ?? 0) ? frequencies.GetValueOrDefault(skillId, 1) : 0,
                Clips = SkillActionRules.SkillClips(skillId),
            });
        }

        return skills;
    }

    private void CatchUpFollower(PartyAllyNode node)
    {
        if (_party is not { } party || !party.Alive(node.MemberId)) return;
        var landing = PartyLanding(node.Definition.Collision, node);
        if (landing is null) return;
        node.TeleportTo(new Vector2(landing.Value.X, landing.Value.Y));
    }

    private IEnumerable<INavigationActor> EnumerateNavigationActors()
    {
        if (_player is not null)
            yield return new SceneNavigationActor(PlayerCombatId,
                () => _player.Definition.Collision, () => _position,
                () => !_fallen.Contains(PlayerCombatId), party: false, ghost: _storyPlaying || _defeated);

        foreach (var ally in _allies)
        {
            var captured = ally;
            yield return new SceneNavigationActor(captured.Node,
                () => captured.Node.Definition.Collision,
                () => new Vec2(captured.Node.Position.X, captured.Node.Position.Y),
                () => !captured.Fallen && captured.Node.Visible, party: true);
        }

        foreach (var enemy in _enemies)
        {
            var captured = enemy;
            yield return new SceneNavigationActor(captured,
                () => captured.Definition.Collision,
                () => new Vec2(captured.Position.X, captured.Position.Y),
                () => !captured.Dead && captured.Visible, party: captured.SummonedBy is not null);
        }

        foreach (var npc in _npcs)
        {
            var captured = npc;
            yield return new SceneNavigationActor(captured.Node,
                () => captured.Definition.Collision,
                () => new Vec2(captured.Node.Position.X, captured.Node.Position.Y),
                () => captured.Node.Visible, party: false);
        }
    }

    private Vec2? PartyLanding(CollisionBox box, PartyAllyNode moving) =>
        PartyPlacement.ChoosePartyLanding(Navigation, NavigationShape.Of(box), _position,
            new NavigationIgnore(moving, Party: true));

    private void SettleFriendlyUnitsAroundHero()
    {
        if (_map is null || _player is null) return;
        if (_loadingWorld || _storyPlaying || _defeated || _defeatPanel is { IsOpen: true }) return;
        // 锁定了攻击目标就不收拢：
        // 正在打的这一场没结束，伙伴不该被拉回主角身边。
        if (_focusTargetId is not null) return;
        if (!CanControl() || _pendingDefeats.Count > 0) return;

        foreach (var ally in _allies.ToList())
        {
            if (!GodotObject.IsInstanceValid(ally.Node) || ally.Fallen) continue;
            if (_party is { } party && !party.Alive(ally.MemberId)) continue;
            if (ally.Ai.ActionState() != CombatState.Idle || ally.Ai.SelectedTargetId() is not null) continue;
            var allyPosition = new Vec2(ally.Node.Position.X, ally.Node.Position.Y);
            if (!ShouldSettleFriendly(allyPosition, ally.Node.Definition.Collision, ally.Node)) continue;
            if (PartyLanding(ally.Node.Definition.Collision, ally.Node) is not { } landing) continue;

            ally.Ai.Cancel();
            ally.Node.TeleportTo(new Vector2(landing.X, landing.Y));
            var idle = "idle-" + ally.Node.Facing;
            if (ally.Node.Definition.HasClip(idle)) ally.Node.Visual.Play(idle);
        }

        foreach (var enemy in _enemies.ToList())
        {
            if (!GodotObject.IsInstanceValid(enemy) || enemy.Dead || !enemy.Visible) continue;
            if (enemy.SummonedBy is not { } owner || !PartySideOf(owner)) continue;
            if (_pendingDefeats.Contains(enemy.CombatId)) continue;
            if (enemy.SummonRemainingMs is <= 0) continue;
            if (enemy.SummonAi is { } summonAi && summonAi.ActionState() != FriendlySummonAiState.Idle) continue;
            var enemyPosition = new Vec2(enemy.Position.X, enemy.Position.Y);
            if (!ShouldSettleFriendly(enemyPosition, enemy.Definition.Collision, enemy)) continue;

            var shape = NavigationShape.Of(enemy.Definition.Collision);
            var landing = PartyPlacement.ChoosePartyLanding(Navigation, shape, _position,
                new NavigationIgnore(enemy, Party: true));
            if (landing is not { } spot) continue;

            enemy.SummonAi?.Cancel();
            enemy.HaltMotion();
            enemy.TeleportTo(new Vector2(spot.X, spot.Y));
            var idle = "idle-" + enemy.Facing;
            if (enemy.Definition.HasClip(idle)) enemy.Visual.Play(idle);
        }
    }

    private bool ShouldSettleFriendly(Vec2 position, CollisionBox box, object key)
    {
        if ((position - _position).Length > 64f) return true;
        if (!Navigation.TerrainFree(position)) return true;
        return !Navigation.CanPlaceBody(NavigationShape.Of(box), position, new NavigationIgnore(key, Party: true));
    }

    /// <summary>
    /// 落点修正：目标点站不住时就近换一个。
    /// 内容实体按窄足底口径找点；队伍单位还要整盒成立，口径与它们的移动一致。
    /// 附近找不到可站点时保留原点——落位是软约束，不该因为一个角色挡路中断剧情。
    /// </summary>
    private Vec2 SettleLanding(NavigationShape shape, Vec2 target, INavigationActor? ignore = null,
        bool strict = false)
    {
        var valid = strict
            ? Navigation.TerrainFree(target) && Navigation.CanPlaceBody(shape, target, ignore)
            : Navigation.CanPlace(shape, target, ignore);
        if (valid) return target;

        try
        {
            if (strict) return Navigation.NearestSettledBody(shape, target, ignore) ?? target;
            return Navigation.Nearest(shape, target, ignore);
        }
        catch (InvalidOperationException)
        {
            return target;
        }
    }

    /// <summary>
    /// 有人被摆到主角脚下时，主角就近让开。
    ///
    /// 主角在可位移名单里：内容给出的位置是权威的，玩家的走动或转场落点
    /// 不该把它顶掉，也不该让整组落位失败。伙伴与友方召唤物不参与——它们本就贴着主角站，
    /// 站位由队伍 AI 收拢（<see cref="NavigationIgnore"/> 的 <c>Party</c> 用来跳过它们）。
    /// </summary>
    private bool EvictPlayerFrom(Vec2 point, CollisionBox box, string actorId)
    {
        if (_player is null || actorId == _loader.Campaign.Start.Actor) return false;

        var playerBox = _player.Definition.Collision;
        if (!OverlapsBoxes(point, box, _position, playerBox)) return false;

        var landing = SettleLanding(NavigationShape.Of(playerBox), _position, new NavigationIgnore(PlayerCombatId));
        if (landing.X == _position.X && landing.Y == _position.Y) return false;

        TeleportPlayer(landing, _player.Facing);
        return true;
    }

    private static bool OverlapsBoxes(Vec2 a, CollisionBox boxA, Vec2 b, CollisionBox boxB) =>
        a.X + boxA.X < b.X + boxB.X + boxB.Width - 1e-4f &&
        a.X + boxA.X + boxA.Width > b.X + boxB.X + 1e-4f &&
        a.Y + boxA.Y < b.Y + boxB.Y + boxB.Height - 1e-4f &&
        a.Y + boxA.Y + boxA.Height > b.Y + boxB.Y + 1e-4f;

    private sealed class SceneNavigationActor(
        object key, Func<CollisionBox?> shape, Func<Vec2> position, Func<bool> enabled,
        bool party, bool ghost = false) : INavigationActor
    {
        public object Key => key;

        public NavigationShape Shape => NavigationShape.Of(shape());

        public Vec2 Position => position();

        public bool Enabled => enabled();

        public bool Party => party;

        public bool Ghost => ghost;

        public bool StrictTerrain => party;
    }

    private Combatant AllyCombatant(PartyAllyNode node) =>
        new(node.MemberId, "party", new Vec2(node.Position.X, node.Position.Y),
            node.Definition.Collision, node.Facing, Conditions.ActiveStates(node.MemberId));

    private void RemoveSummon(EnemyNode enemy)
    {
        foreach (var child in _enemies.Where(entry => entry.SummonedBy == enemy.CombatId).ToList())
            RemoveSummon(child);

        CancelEnemyAction(enemy);
        _enemies.Remove(enemy);
        _threat?.RemoveActor(enemy.CombatId);
        ForgetFocusedEnemy(enemy.CombatId);
        enemy.QueueFree();
    }

    private int MemberHealth(string id) =>
        id == PlayerCombatId ? _playerHealth : (_party?.Get(id)?.Player.Health ?? 0);

    private int MemberLevel(string id) =>
        id == PlayerCombatId ? _hero?.Player.Level ?? 1 : _party?.Get(id)?.Player.Level ?? 1;

    private void ClearMemberLimits(string id)
    {
        if (id == PlayerCombatId) _hero?.ClearCombatResourceLimits();
        else _party?.Get(id)?.ClearCombatResourceLimits();
    }

    private ActorNode? ActorNodeOf(string id) => id == PlayerCombatId ? _player : FindAllyNode(id);

    private PartyController? ControlOf(string id) =>
        id == PlayerCombatId ? _heroAi : _allies.FirstOrDefault(ally => ally.MemberId == id)?.Ai;

    private static void HaltActor(ActorNode node)
    {
        switch (node)
        {
            case PartyAllyNode ally:
                ally.HaltMotion();
                ally.UpdateMotion(Vec2.Zero, false);
                break;
            case EnemyNode enemy:
                enemy.HaltMotion();
                break;
            default:
                node.UpdateMotion(Vec2.Zero, false);
                break;
        }
    }
}
