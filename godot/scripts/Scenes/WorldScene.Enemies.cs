using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>
    /// 对一只怪造成伤害并把结果回写名册，供同图重建沿用。
    ///
    /// 伤害先交给剧情：跨过 30% 或致死一击时可能被换成捕捉目标。
    /// 返回 true 表示敌人已经被捕捉或因剧情转阶段而撤下，调用方不再结算击杀和奖励。
    /// </summary>
    private bool DamageEnemy(EnemyNode enemy, int damage)
    {
        var before = enemy.Health;
        var proposed = Math.Max(0, before - damage);

        var handled = false;
        string? captured = null;
        string? scriptId = null;
        if (damage > 0 && enemy.SpawnKey is { Length: > 0 } spawnKey)
        {
            var change = _story.HealthChanged(enemy.EnemyInfo.Id, before, proposed, enemy.Fighter.MaxHealth,
                new Session.EnemySource(spawnKey, _map.Id, enemy.Position.X, enemy.Position.Y));
            handled = change.Handled;
            captured = change.CapturedEnemy;
            scriptId = change.ScriptId;
        }

        if (captured is { } capturedKey)
        {
            if (_session.StoryWorld.Entity("quest-target:" + capturedKey) is { } entity)
                ApplyStoryCommand(new PlaceCommand(entity, VisitScope: true));
            RemoveMapEnemy(capturedKey);
            return true;
        }

        if (handled && scriptId is { Length: > 0 } script)
        {
            // 等当前战斗清场才能续播。若让转阶段的首领留在场上保底 1 血，
            // 结果分支和撤下首领的剧本就会永远互相等待。
            if (_waitingEncounter is { } encounter && enemy.SpawnKey is { } source &&
                _mapRoster?.WithdrawForStory(encounter, source, enemy.EnemyInfo.Id) == true)
            {
                _encounterPhase = script;
                RemoveMapEnemy(source);
                return true;
            }

            _journal.MarkEventStarted(script);
            Callable.From(() => PlayStory(script, script)).CallDeferred();
        }

        var remaining = handled ? Math.Max(1, proposed) : proposed;
        if (remaining < before) enemy.RestoreHealth(remaining);
        if (enemy.SpawnKey is { Length: > 0 } key)
            _mapRoster?.SetEnemyHealth(key, enemy.Health, enemy.EnemyInfo);
        return false;
    }

    private Combatant PlayerCombatant() =>
        new(PlayerCombatId, "party", _position, _player.Definition.Collision, _player.Facing,
            Conditions.ActiveStates(PlayerCombatId));

    /// <summary>
    /// 一只怪的战斗视图。玩家侧召唤物归到主人阵营（原版战斗世界的 friendly 判定），
    /// 否则它的控制器会把同类当目标、敌人的候选过滤也会把它当同类。
    /// </summary>
    private Combatant EnemyCombatant(EnemyNode enemy) =>
        new(enemy.CombatId,
            PartySideOf(enemy.CombatId) ? "party" : "hostile",
            new Vec2(enemy.Position.X, enemy.Position.Y),
            enemy.Definition.Collision, enemy.Facing, Conditions.ActiveStates(enemy.CombatId));

    private void AttachEnemyCombat(EnemyNode enemy)
    {
        var attack = TryResolveEnemyAttack(enemy.EnemyInfo);
        if (enemy.SummonedBy is { } owner && (owner == PlayerCombatId || _party?.Get(owner) is not null))
        {
            enemy.AttachSummonAi(enemy.EnemyInfo.Behavior, attack,
                new FriendlySummonPort(this, enemy, owner), owner,
                enemy.EnemyInfo.Id == "enemy-beast-companion-1"
                    ? FriendlySummonRole.Beast
                    : FriendlySummonRole.HellSoldier);
        }
        else enemy.AttachAi(enemy.EnemyInfo.Behavior, attack, new EnemyPort(this, enemy));
        if (enemy.Combat is { } combat) CombatRuntime.RegisterActor(enemy.CombatId, combat);
    }

    private ResolvedBasicAttack? TryResolveEnemyAttack(EnemyDefinition definition)
    {
        _battle ??= _loader.Battle;
        if (definition.BasicAttack is null) return null;

        try
        {
            return BasicAttackRules.Resolve(_battle.BasicAttacks, definition.Actor, definition.BasicAttack);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[combat] {definition.Id} 的普攻无法解析，按不出手处理：{error.Message}");
            return null;
        }
    }

    private class EnemyPort(WorldScene scene, EnemyNode enemy) : IEnemyPort
    {
        public Combatant? Actor(string id) => scene.FindCombatant(id);

        public IReadOnlyList<Combatant> Candidates() => scene.AllCombatants();

        public IReadOnlyList<PartyBuffSlot?>? PartySlots() => scene.PartyBuffSlots();

        public bool IsAlive(string id) => scene.IsCombatantAlive(id);

        public bool IsPaused() => scene.CombatRuntime.Paused;

        public IActorCooldownPort Cooldowns => scene.CooldownsFor(enemy.CombatId);

        public string Facing() => enemy.Facing;

        public void MoveToward(Vec2 position) => enemy.MoveToward(position);

        public void Stop() => enemy.HaltMotion();

        /// <summary>强制位移的整盒落位；敌人不会冲锋，这里只回答地形能不能站。</summary>
        public bool CanStand(Vec2 position, string? clearanceActorId = null) =>
            scene._grid.CanStandOnTerrain(position.X, position.Y);

        public Action Play(CombatAction action, Action<int> frame, Action complete) =>
            scene.PlayCombatAction(action, frame, complete);

        public void Frame(CombatAction action, int index, Action<string, string?> contact,
            SkillUnitsReady unitsReady, Action? areaContact = null) =>
            scene.DispatchCombatFrame(action, index, contact, unitsReady, areaContact);

        public void Contact(AttackContact contact)
        {
            if (contact.SkillId is not null)
            {
                scene.NotifySkillContact(contact);
                return;
            }

            scene.SettleEnemyContact(enemy, contact.TargetId, contact.Hand ?? "main-hand");
        }

        public SkillUnitOutcome Unit(SkillUnitHit hit) => scene.SkillUnit(hit);

        public PreparedDamage? PrepareUnit(SkillUnitStart start) => scene.PrepareSkillUnit(start);

        public void RunUnitSequence(Action work) => scene.RunInHitResolution(work);

        public void UnitFeedback(SkillUnitHit hit, SkillUnitOutcome outcome, SkillEffectCue cue) =>
            scene.ShowUnitFeedback(hit, outcome, cue);

        /// <summary>追近期间目标必须仍在仇恨账本上，否则收手。</summary>
        public bool CanFinishApproach(string targetId) =>
            scene.PartySideOf(enemy.CombatId) || scene.ThreatHas(enemy.CombatId, targetId);

        public void FollowPath(Func<Vec2?> nextWaypoint) => enemy.FollowPath(nextWaypoint);

        public Vec2 Home() => enemy.Home;

        public (int Current, int Maximum)? Health(string id) =>
            id == enemy.CombatId ? (enemy.Health, scene.ResourceCapacityOf(id, "maxHealth")) :
            scene.VitalsOf(id) is { } vitals ? (vitals.Health, scene.ResourceCapacityOf(id, "maxHealth")) : null;

        public Rect NavigationBounds() => scene._grid.Bounds;

        public PathBudget? PathBudget => scene._pathBudget;

        public IStandability? NavigationSnapshot() => scene._grid;

        public IEnemyThreatPort? Threat => scene.PartySideOf(enemy.CombatId) ? null : scene.EnemyThreatPortFor(enemy);

        public void Face(string facing) => enemy.SetFacing(facing);
    }

    private sealed class EnemyThreatPort(CombatThreatSystem threat, string ownerId) : IEnemyThreatPort
    {
        public string? Select(string? current) => threat.Select(ownerId, current);

        public void Notice(string source) => threat.Notice(ownerId, source);

        public bool Has(string source) => threat.Has(ownerId, source);

        public void Clear() => threat.ClearOwner(ownerId);
    }

    private sealed class FriendlySummonPort : EnemyPort, IFriendlySummonPort
    {
        private readonly WorldScene _scene;
        private readonly EnemyNode _enemy;
        private readonly string _ownerId;

        public FriendlySummonPort(WorldScene scene, EnemyNode enemy, string ownerId) : base(scene, enemy)
        {
            _scene = scene;
            _enemy = enemy;
            _ownerId = ownerId;
        }

        public SummonTactics Tactics() =>
            _scene.SummonAwareness.Tactics(_ownerId, _scene.ActivePartySlots(), _scene._focusTargetId);

        public bool TryRecall() => _scene.TryRecallSummon(_enemy);

        public bool AutonomousTarget(string id)
        {
            var target = _scene.FindEnemy(id);
            return target is not null && !target.Dead &&
                   target.EnemyInfo.Behavior.Aggression != "none";
        }
    }

    private sealed class ThreatPort(WorldScene scene) : ICombatThreatPort
    {
        public CombatThreatActor? Actor(string id) => scene.FindThreatActor(id);

        public IReadOnlyList<CombatThreatActor> Actors() => scene.AllThreatActors();

        public string? CurrentTarget(string ownerId) => scene.FindEnemy(ownerId)?.Ai?.CurrentTargetId();

        public long LogicTick() => scene._combatClock.Frame;

        public int GenerationRate(string sourceId) => scene.AttributeOf(sourceId, "threatGenerationRate");

        public int ReductionRate(string sourceId) => scene.AttributeOf(sourceId, "threatReductionRate");

        public (int Physical, int Magic) NormalDamage(string sourceId) =>
            scene.ActorAttributesOf(sourceId) is { } stats
                ? (DamageFormula.PhysicalNormalDamage(stats.PhysicalAttack, stats.PhysicalDamageRate, stats.StealthDamageRate),
                    DamageFormula.MagicNormalDamage(stats.MagicAttack, stats.MagicDamageRate))
                : (0, 0);

        public CombatConditions Conditions => scene.Conditions;

        public StateApplicationDecision ResolveTaunt(string sourceId, string targetId) =>
            StateApplication.Resolve(scene.StateApplicationRequestOf(sourceId, targetId, "taunted"), scene._random.NextDouble);

        public void CombatStarted(string ownerId) => scene.FindEnemy(ownerId)?.Ai?.OnThreatAdded();
    }

    private IEnemyThreatPort? EnemyThreatPortFor(EnemyNode enemy) =>
        new EnemyThreatPort(ThreatSystem, enemy.CombatId);

    private bool ThreatHas(string ownerId, string sourceId) => ThreatSystem.Has(ownerId, sourceId);

    private static Combatant CombatWorldActor(Combatant actor) =>
        actor;

    private EnemyNode? FindEnemy(string combatId)
    {
        foreach (var enemy in _enemies)
            if (enemy.CombatId == combatId) return enemy;
        return null;
    }

    private TargetStatus? CurrentTargetStatus()
    {
        var enemy = TargetOnMap(CombatRuntime.SelectedTargetId(ControlledId))
                    ?? TargetOnMap(PartySelectedTarget())
                    ?? TargetOnMap(SummonAwareness.Tactics(ControlledId, ActivePartySlots(), _focusTargetId)
                        .EngagedTargetIds.FirstOrDefault());
        return enemy is null ? null : TargetStatusOf(enemy, _mapRoster, _hero?.Level ?? 1);
    }

    private EnemyNode? TargetOnMap(string? combatId) =>
        combatId is { Length: > 0 } id ? _enemies.FirstOrDefault(enemy =>
            enemy.CombatId == id && !enemy.Dead) : null;

    private string? PartySelectedTarget()
    {
        foreach (var member in ActivePartySlots())
        {
            if (member == ControlledId) continue;
            if (CombatRuntime.SelectedTargetId(member) is { Length: > 0 } target) return target;
        }

        return null;
    }

    private TargetStatus TargetStatusOf(EnemyNode enemy, WorldEnemyRoster? roster, int playerLevel)
    {
        var snapshot = enemy.SpawnKey is { Length: > 0 } key
            ? roster?.EnemySnapshot(key, enemy.EnemyInfo, playerLevel)
            : null;

        return new TargetStatus(
            enemy.SpawnKey ?? enemy.CombatId,
            enemy.EnemyInfo.Name,
            snapshot?.Level ?? enemy.Fighter.Level,
            enemy.Health,
            snapshot?.MaxHealth ?? enemy.Fighter.MaxHealth,
            snapshot?.SceneLevel ?? false);
    }

    private CombatThreatActor? FindThreatActor(string id)
    {
        if (id == PlayerCombatId)
            return new CombatThreatActor
            {
                Id = PlayerCombatId,
                Team = "party",
                Position = _position,
                Bounds = _player.Definition.Collision,
                Active = _playerHealth > 0,
                Level = _playerFighter.Level,
                SightRangeUnits = 0,
                TracksThreat = false,
                Role = CombatThreatRole.Player,
            };

        var ally = FindAllyNode(id);
        if (ally is not null && _party?.Get(id) is { } member)
            return new CombatThreatActor
            {
                Id = id,
                Team = "party",
                Position = new Vec2(ally.Position.X, ally.Position.Y),
                Bounds = ally.Definition.Collision,
                Active = member.Alive,
                Level = member.Player.Level,
                SightRangeUnits = 0,
                TracksThreat = false,
                Role = CombatThreatRole.Member,
            };

        var enemy = FindEnemy(id);
        if (enemy is null) return null;

        var friendly = enemy.SummonedBy is { } owner &&
                       (owner == PlayerCombatId || _party?.Get(owner) is not null);
        return new CombatThreatActor
        {
            Id = enemy.CombatId,
            Team = friendly ? "party" : "hostile",
            Position = new Vec2(enemy.Position.X, enemy.Position.Y),
            Bounds = enemy.Definition.Collision,
            Active = !enemy.Dead,
            Level = enemy.Fighter.Level,
            SightRangeUnits = EnemyEngagement.AwarenessRangeUnits(
                enemy.EnemyInfo.Behavior,
                enemy.EnemyInfo.Behavior.Engagement == "map-wide" ? _grid.Bounds : null),
            TracksThreat = !friendly,
            Role = friendly ? CombatThreatRole.Summon : CombatThreatRole.Enemy,
        };
    }

    private IReadOnlyList<CombatThreatActor> AllThreatActors()
    {
        var list = new List<CombatThreatActor>();
        if (FindThreatActor(PlayerCombatId) is { } player) list.Add(player);
        foreach (var ally in _allies)
            if (FindThreatActor(ally.MemberId) is { } member) list.Add(member);
        foreach (var enemy in _enemies.ToArray())
            if (FindThreatActor(enemy.CombatId) is { } actor) list.Add(actor);

        return list;
    }

    private void KillEnemy(EnemyNode enemy, string? killerId = null)
    {
        CancelEnemyAction(enemy);
        _enemies.Remove(enemy);
        _threat?.RemoveActor(enemy.CombatId);
        ForgetFocusedEnemy(enemy.CombatId);
        foreach (var other in _enemies)
        {
            other.Ai?.TargetRemoved(enemy.CombatId);
            other.SummonAi?.TargetRemoved(enemy.CombatId);
        }
        _playerCombat?.TargetRemoved(enemy.CombatId);
        _audio?.MonsterDeath(enemy.EnemyInfo.Id);
        GD.Print($"[arena] 击倒 {enemy.EnemyInfo.Name}");

        var defeatKey = $"defeat:{enemy.EnemyInfo.Id}";
        if (_loader.Campaign.EventTable.Triggers.Any(trigger =>
                trigger.Source == "battle" && trigger.Key == defeatKey && !_journal.EventStarted(trigger.Id)))
            _pendingDefeats.Add(enemy.EnemyInfo.Id);

        var spawn = enemy.SpawnKey is { Length: > 0 } key ? _mapRoster?.Source(key) : null;
        if (enemy.SpawnKey is { Length: > 0 } spawnKey)
        {
            _session.MarkEnemyDefeated(spawnKey, spawn?.Respawn ?? true);
            _mapRoster?.RemoveEnemy(spawnKey);
        }

        foreach (var questId in _tracker.ReportDefeat(enemy.EnemyInfo.Id))
            GD.Print($"[quest] {questId} 目标完成，可以回去交付了");

        SettleDefeatDrops(enemy);

        GrantDefeatExperience(enemy, killerId);

        if (enemy.EnemyInfo.DefeatPresentation == "vanish" && _outcomes is { } outcomes)
        {
            outcomes.Vanish(enemy.CombatId, enemy, () => enemy.QueueFree());
            return;
        }

        enemy.QueueFree();
    }

    private void RebuildMapEnemies()
    {
        _mapRoster = new WorldEnemyRoster(_session, _map.Id, _map.EnemySpawns,
            [], _hero?.Level ?? 1, _map.BreakableSpawn, _questEnemyWatch,
            random: () => GD.Randf(), story: new StoryWorldEnemyWorld(_session.StoryWorld));

        foreach (var placed in _mapRoster.Enemies) SpawnMapEnemy(placed, "进场");
        GD.Print($"[enemies] {_map.Id}：{_map.EnemySpawns.Length} 个刷怪点，上场 {_enemies.Count} 只");
        SettleFinishedEncounters();
    }

    private void SettleFinishedEncounters()
    {
        foreach (var encounter in _session.StoryWorld.ActiveEncounters)
        {
            if (encounter.Map != _map.Id || encounter.Spawns.Count == 0) continue;
            // 正在等的这一场交给 UpdateStoryEncounter：它要接结果分支续播，不能在这里静默收尾。
            if (encounter.Id == _waitingEncounter) continue;

            var finished = encounter.Spawns.All(spawn =>
            {
                var state = _session.EnemyVitals(
                    WorldEnemyRoster.EncounterSpawnId(encounter.Id, spawn.Id));
                return (state.DeadPermanently || state.DeadUntilMs is not null) && state.Capture is null;
            });
            if (!finished) continue;

            _session.StoryWorld.Apply(new EncounterResultCommand(encounter.Id, "won"));
            GD.Print($"[encounter] {encounter.Id} 的怪已经全部倒下，补记胜利（结果原本没写回）");
        }
    }

    private void SyncMapEnemies(string? source = null)
    {
        if (_mapRoster is null) return;

        var (added, removed) = _mapRoster.Refresh();
        foreach (var key in removed) RemoveMapEnemy(key);
        foreach (var placed in added)
        {
            SpawnMapEnemy(placed, source ?? "名册");
            if (source is not null)
                GD.Print($"[enemies] {source}：{placed.EnemyId} 上场于 ({placed.X:F0}, {placed.Y:F0})");
        }
    }

    private void ApplyStoryEnemyRemovals()
    {
        var commands = _session.StoryWorld.PendingEnemyRemovals;
        if (commands.Count == 0) return;

        var placed = _enemies
            .Where(enemy => enemy.SpawnKey is not null)
            .Select(enemy => new StoryEnemyRemovalRules.Placed(enemy.SpawnKey!, enemy.EnemyInfo.Id))
            .ToList();
        var selection = StoryEnemyRemovalRules.Select(_map.Id,
            commands.Select(command => new StoryEnemyRemovalRules.Command(command.Map, command.EnemyId, command.All))
                .ToList(), placed);

        foreach (var key in selection)
        {
            var enemy = _enemies.FirstOrDefault(entry => entry.SpawnKey == key);
            if (enemy is null) continue;
            _session.RemoveStoryEnemy(key);
            CancelEnemyAction(enemy);
            _enemies.Remove(enemy);
            _threat?.RemoveActor(enemy.CombatId);
            ForgetFocusedEnemy(enemy.CombatId);
            enemy.QueueFree();
            GD.Print($"[enemies] 剧情移除 {enemy.EnemyInfo.Id}（{enemy.SpawnKey}）");
        }

        _session.StoryWorld.ConsumeEnemyRemovals();
    }

    private void SpawnMapEnemy(PlacedEnemy placed, string source)
    {
        _battle ??= _loader.Battle;
        var definition = _battle.Enemies.FirstOrDefault(enemy => enemy.Id == placed.EnemyId);
        if (definition is null)
        {
            GD.PushWarning($"[enemies] {source}：找不到敌人 {placed.EnemyId}，跳过");
            return;
        }

        if (_enemies.Any(enemy => enemy.SpawnKey == placed.Key)) return;

        var enemy = new EnemyNode { Name = $"Enemy-{placed.Key}", SpawnKey = placed.Key };
        _entities.AddChild(enemy);
        enemy.SetupEnemy(definition, _textures,
            definition.ToFighter(_hero?.Level ?? 1, _mapRoster?.PartySize ?? 1,
                placed.Elite ?? false, placed.Level));
        var home = PlaceOnMap(placed.Key, placed.X, placed.Y);
        enemy.TeleportTo(new Vector2(home.X, home.Y));
        enemy.Home = home;
        AttachEnemyCombat(enemy);
        if (placed.Health is { } health) enemy.RestoreHealth(health);
        _enemies.Add(enemy);
    }

    private Vec2 PlaceOnMap(string key, float x, float y)
    {
        var inside = ClampToMap(x, y);
        if (inside.X == x && inside.Y == y) return inside;

        if (_grid is null) return inside;

        var spot = LootLanding(inside);
        for (var step = 0; step < 8 && TakenSpot(spot); step += 1)
            spot = LootLanding(StepInside(spot));

        GD.Print($"[enemies] {key} 的刷怪点在图外 ({x:F0}, {y:F0})，折回 ({spot.X:F0}, {spot.Y:F0})");
        return spot;
    }

    private Vec2 ClampToMap(float x, float y) => new(
        Math.Clamp(x, 16f, Math.Max(16f, _map.Width - 16f)),
        Math.Clamp(y, 16f, Math.Max(16f, _map.Height - 16f)));

    private Vec2 StepInside(Vec2 point)
    {
        var toward = new Vec2(_map.Width / 2f, _map.Height / 2f);
        var direction = toward - point;
        var length = MathF.Max(1f, MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y));
        return ClampToMap(point.X + direction.X / length * 16f, point.Y + direction.Y / length * 16f);
    }

    private bool TakenSpot(Vec2 point) => _enemies.Any(enemy =>
        MathF.Abs(enemy.Position.X - point.X) < 12f && MathF.Abs(enemy.Position.Y - point.Y) < 12f);

    private void RemoveMapEnemy(string key)
    {
        var enemy = _enemies.FirstOrDefault(node => node.SpawnKey == key);
        if (enemy is null) return;
        CancelEnemyAction(enemy);
        _enemies.Remove(enemy);
        _threat?.RemoveActor(enemy.CombatId);
        ForgetFocusedEnemy(enemy.CombatId);
        var tween = CreateTween();
        tween.TweenProperty(enemy, "modulate:a", 0f, 0.45f);
        tween.TweenCallback(Callable.From(enemy.QueueFree));
    }
}
