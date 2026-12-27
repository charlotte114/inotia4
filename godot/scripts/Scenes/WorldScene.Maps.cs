using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private static Vec2 FindStandable(CollisionGrid grid, Vec2 preferred)
    {
        if (grid.CanStandOnTerrain(preferred.X, preferred.Y)) return preferred;

        for (var ring = 1; ring < 64; ring++)
        {
            for (var step = 0; step < ring * 8; step++)
            {
                var angle = step / (ring * 8f) * Mathf.Tau;
                var candidate = new Vec2(
                    preferred.X + Mathf.Cos(angle) * ring * grid.TileSize,
                    preferred.Y + Mathf.Sin(angle) * ring * grid.TileSize);

                if (grid.CanStandOnTerrain(candidate.X, candidate.Y)) return candidate;
            }
        }

        return preferred;
    }

    /// <summary>
    /// 换一张图：丢掉旧的三个图层，建新的，再把主角挪进来。
    /// 主角节点不重建——否则切图会重置动画，看起来像「人物闪了一下」。
    /// </summary>
    private void LoadMap(string mapId, Vec2 spawn, string facing)
    {
        var previousRoot = _mapRoot;
        var previousLease = _mapLease;

        _map = _loader.LoadMap(mapId);
        _grid = new CollisionGrid(_map);
        // 出口和旧档都可能把人放在墙内。进图记账、自动存档和回程保护用同一个落点。
        // 过场的站位由演出控制，保留脚本指定的位置。
        if (!_storyPlaying) spawn = _grid.ResolveArrival(spawn);
        if (_exitLocked) _exitLockAnchor = spawn;
        _nameBanner?.Setup(_map.Name);
        _navigation = null;
        _route = null;
        _spawnedActors = 0;
        // 换图不该继承上一张图的镜头滚动（否则落地后镜头还从旧位置滑过来）。
        _cameraPan = null;

        _story.CurrentMap = mapId;

        if (_stage.Active) _stage.Release();
        RevealWorld();

        _mapLease = _textures.Lease();

        _mapRoot = new Node2D { Name = "Map" };
        AddChild(_mapRoot);

        // 进图先记剧情落点：换图会开新的一次访问，
        // 只活一次访问的过场人物与临时敌人随之作废——所以必须早于人物投影。
        _session.StoryWorld.Apply(new TravelCommand(new StoryLocation
        {
            Map = mapId,
            X = spawn.X,
            Y = spawn.Y,
            Facing = facing,
        }));

        // 会话进图：宝箱、商店、敌人状态各自按「换没换图」结算，同样要早于投影——
        // 否则投影看到的还是上一张图的宝箱开启记录与访问序号。
        _session.EnterMap(mapId, spawn, facing, _map.EnemySpawns, _map.QuestItemSpawns);

        // 进图换 BGM／环境音。.enterMap 在场景转场时调；地图记录里两项都为 null
        // 表示「保留当前」，所以只在该图有配置时才换。
        _audio?.EnterMap(mapId);

        var entities = MapLayerRenderer.Build(_map, _loader.PropFiles(), _mapLease, _mapRoot);
        WeatherLayer.Mount(_map, _mapRoot, _mapLease, _displaySettings);
        _entities = entities;
        SpawnMapActors(entities);

        _groundLootView = new Inotia4.Rendering.GroundLootView { Name = "GroundLoot", ZIndex = -1 }
            .TextureOf(path => _mapLease.Texture(path))
            .Items(_loader.Items)
            .FlightEffectOf((clip, x, y, startFrame) => EffectSprite.Create(clip, _mapLease!, x, y,
                destroyOnFinish: false)?.StartAt(startFrame));
        _mapRoot.AddChild(_groundLootView);
        _groundLootRevision = -1;

        _pickupMessages = new Inotia4.Rendering.PickupMessages { Name = "PickupMessages" }
            .AnchorOf(id => ActorNodeOf(id) is not { } node
                ? null
                : (new Vec2(node.Position.X, node.Position.Y),
                    node.Definition.HeadAnchor?.X ?? 0f, node.Definition.HeadAnchor?.Y ?? 0f))
            .TextureOf(path => _mapLease.Texture(path))
            .Items(_loader.Items)
            .Presentation(1f / CameraZoom, () =>
            {
                var half = GetViewportRect().Size.X / 2f / CameraZoom;
                var center = GetViewport().GetCamera2D()?.GetScreenCenterPosition() ?? Vector2.Zero;
                return (center.X - half, half * 2f);
            });
        _mapRoot.AddChild(_pickupMessages);

        _lootTally.Clear();
        _lootMoney = 0;
        _lootMissed.Clear();
        _lootMissedSeen.Clear();
        _lootHudUntilMs = 0;

        _feedbackView?.Clear();
        _feedbackView = new Inotia4.Rendering.CombatFeedbackView(
            entities, () => BattleContent, _mapLease, _camera);

        _outcomes?.Clear();
        _outcomes = new Inotia4.Rendering.CombatOutcomeView(
            entities, () => BattleContent, _mapLease);

        if (_player.GetParent() is null) entities.AddChild(_player);
        else _player.Reparent(entities);
        foreach (var ally in _allies)
        {
            ally.Ai.Cancel();
            CombatRuntime.RemoveActor(ally.MemberId);
        }
        _allies.Clear();
        _partySignature = string.Empty;

        _fallen.Clear();
        foreach (var tween in _deathTweens.Values) tween.Kill();
        _deathTweens.Clear();
        _partyDefeatWork.Clear();
        _defeated = false;
        _defeatPending = false;
        _wipeoutPosition = null;
        // 换图/重建等于新建一份世界战斗：锁定目标与受击计数也一并归零（原版世界战斗整体重建），
        // 「打出过伤害」的名单同样重建——原版每张图新建 world-combat，dealtDamage 跟着清空，
        // 否则上一张图里打过人的成员会让新图第一帧就判「全队已交战」，受击计数永远归零。
        _focusTargetId = null;
        _damageCount = 0;
        _dealtDamage.Clear();

        SyncAllies();

        // 剧情战败北会让「主角倒下、佣兵活着」；这种状态下过版，控制者可能仍停在
        // 倒下的主角身上（切图清了 _fallen 却没清 party 的控制者），落地后控制一个
        // 0 血角色就迈不开腿——表现就是「进下一版卡在门口不能动」。
        // 与单人复活路径同一口径：控制者倒下就交给还站着的上阵队员。
        if (_party is { } travelParty && !travelParty.Alive(travelParty.ControlledId) &&
            travelParty.LivingIds.FirstOrDefault() is { } livingId)
            travelParty.SwitchControl(livingId);

        _player.TeleportTo(new Vector2(spawn.X, spawn.Y));
        _player.SetFacing(facing);
        // 队友会排在主角旁边。出口检查跟随操控者，不能让站位偏移把他放回门里。
        if (!_storyPlaying && ControllingAlly && _map.Exits.Any(exit => exit.OverlapsFoot(ControlPosition)) &&
            !_map.Exits.Any(exit => exit.OverlapsFoot(spawn)))
            ControlledNode().TeleportTo(_player.Position);
        _awaitingInputRelease = true;
        if (_skipMapEntryAutoSave) _skipMapEntryAutoSave = false;
        else _autoSaver.Request(AutoSaveReason.MapEntry, (long)Time.GetTicksMsec());
        PlayFadeIn();

        UpdateCameraLimits();

        // 没有刷怪点的敌人用节点名作战斗标识，必须在释放旧地图前取消它们的动作。
        ClearPlaybacks();
        if (previousRoot is not null)
        {
            RemoveChild(previousRoot);
            previousRoot.Free();
        }

        previousLease?.Dispose();

        GD.Print($"[world] {_map.Id} {_map.Width}×{_map.Height}，" +
                 $"{_map.Features.Length} 个景物，{_spawnedActors} 个人物" +
                 $"（可见 {_npcs.Count}），贴图 {_textures.Count} 张");

        _enemies.Clear();
        _threat?.Clear();
        _summonAwareness = new SummonCombatAwareness(SummonNow);
        RebuildMapEnemies();
        if (_arena) SpawnArena();
        EnsurePlayerCombat();
        ApplyWorldRestore();

        if (!_checkpoint.Available)
        {
            CaptureCheckpoint();
            _checkpointPending = true;
        }

        if (_map.NoSave) ShowHudNotice("此处无法存档，离开后可继续保存。");
        ResumeStoryFromSave();
    }

    /// <summary>
    /// 等地图铺满画面再切换场景，显示目的地后从中央揭开新场景。
    ///
    /// <para>
    /// 演出中的换图（<see cref="_storyPlaying"/>）不走地名卡：剧本下一步可能立刻要出对白或走位，
    /// 不能扣住它等一段转场；这种路径保持原来的「下一帧直接换图」。
    /// </para>
    /// </summary>
    private async void LoadMapWithTransition(string mapId, Vec2 spawn, string facing, string? caption = null)
    {
        if (_loadingWorld) return;
        _loadingWorld = true;
        if (_storyPlaying || _transition is null)
        {
            Callable.From(() =>
            {
                _loadingWorld = false;
                LoadMap(mapId, spawn, facing);
            }).CallDeferred();
            return;
        }

        var destinationName = _loader.LoadMap(mapId).Name;
        var transition = _transition;
        try
        {
            transition.SetCaption(caption ?? "前　往");
            await transition.CoverAsync(destinationName);
            LoadMap(mapId, spawn, facing);
            // 全屏地名卡已经报过这张图，顶部名条别再重复报一遍。
            _nameBanner?.SuppressMapAnnouncement();
            await transition.RevealAsync();
        }
        finally
        {
            _loadingWorld = false;
        }
    }

    /// <summary>
    /// 从世界地图点选一个去过的主要地点：落点是上次离开时的站位与朝向；
    /// 上次站位压着出口时就近落在门外，还没在入口地图站定过时用入口默认点。换图本身不调 Moved，
    /// 所以默认出生点不会冲掉旧站位记录。
    /// </summary>
    private void TravelTo(string placeId)
    {
        if (_map is null || _storyPlaying || _defeated || _loadingWorld) return;
        if (!_session.Travel.TryResolve(placeId, out var landing)) return;

        _worldMapPanel?.Close();
        var spawn = landing.ResolvePosition(_loader.LoadMap(landing.MapId));
        LoadMapWithTransition(landing.MapId, spawn, landing.Facing, "快速传送");
    }

    private void SpawnMapActors(Node2D entities)
    {
        _npcs.Clear();
        _mapActors.Clear();
        _baseEntities.Clear();

        var authored = _loader.Campaign.PlacementTable
            .Where(placement => placement.Map == _map.Id).ToArray();
        var activeAuthored = authored.Where(IsAuthoredActive).ToArray();

        var candidates = new List<MapEntity>(_map.Entities.Length + activeAuthored.Length);
        if (PendingGeneratedEntities() is { } prepared)
        {
            candidates.AddRange(prepared);
        }
        else
        {
            var sites = _map.Entities.Where(raw =>
                !activeAuthored.Any(placement => ReplacesMapEntity(placement, raw)));
            // --npccheck 要实际按到拔剑交互，固定进图骰点以免自检偶发缺少目标。
            var npcCheck = OS.GetCmdlineUserArgs().Contains("--npccheck");
            candidates.AddRange(ChestPlacement.RollSites(sites, _map.NoSave, npcCheck ? () => 0 : _random.NextDouble));

            foreach (var placement in activeAuthored)
            {
                candidates.Add(new MapEntity
                {
                    Id = placement.Id,
                    Actor = placement.Actor,
                    CharacterId = placement.CharacterId,
                    X = placement.X,
                    Y = placement.Y,
                    Authority = PlacementAuthority.Of(placement.Id, null),
                });
            }

            // 泉水按主角等级换成本次能喝到的那一档。
            // 掷骰发生在静态与剧情摆放合并之后，顺序不能反过来。
            for (var index = 0; index < candidates.Count; index++)
                candidates[index] = RollSpringActor(candidates[index]);
        }

        _baseEntities.AddRange(candidates);

        var definitions = authored.Select(placement => new MapEntity
        {
            Id = placement.Id,
            Actor = placement.Actor,
            CharacterId = placement.CharacterId,
            X = placement.X,
            Y = placement.Y,
            Authority = PlacementAuthority.Of(placement.Id, null),
        }).ToArray();

        var projected = _session.StoryWorld.ProjectEntities(
            _map.Id, candidates, definitions, _session.StoryWorld.Visit);
        GD.Print($"[project] {_map.Id} 候选 {candidates.Count}（静态＋剧情摆放），" +
                 $"投影 {projected.Count}，其中剧情登记 {projected.Count(entity => _session.StoryWorld.IsPlaced(entity.Id))}");
        foreach (var entity in projected)
        {
            var appearance = entity.Spring && _session.Springs.IsEmpty(_map.Id, entity.Id)
                ? _loader.Springs.Empty
                : _session.StoryWorld.ActorAppearance(entity.Actor);
            if (!_loader.World.Actors.TryGetValue(appearance, out var definition))
            {
                GD.PushWarning($"地图实体 {entity.Id} 引用了不存在的角色 {appearance}，已跳过。");
                continue;
            }

            var actor = new ActorNode { Name = entity.Id };
            entities.AddChild(actor);
            // 朝向：剧情登记过的按登记的，否则沿用「翻转且朝东片段存在就朝东」的老口径（原版同上）。
            var facing = _session.StoryWorld.Entity(entity.Id)?.Facing
                         ?? (entity.Flip && definition.HasClip("idle-east") ? "east" : "south");
            actor.Setup(definition, _mapLease!, facing, entity.Flip);
            actor.TeleportTo(new Vector2(entity.X, entity.Y));
            _spawnedActors++;

            var oneTime = _session.StoryWorld.IsPlaced(entity.Id);
            var npc = new MapNpc(actor, entity.Id, entity.Actor, entity.CharacterId, definition, oneTime,
                entity.Objective, entity.Hint, entity.Spring);
            _mapActors.Add(new MapActorRecord(entity.Id, entity.Actor, entity.CharacterId,
                PlacementAuthority.Of(entity.Id, entity.Authority), entity.Flip, actor, npc));
            if (!IsEntityVisible(entity, definition, oneTime))
            {
                actor.Visible = false;
                continue;
            }

            _npcs.Add(npc);
        }
    }

    /// <summary>
    /// 读档/回检查点时该用的摆放。
    /// 只有「待恢复的快照就是当前这张图」才算数，否则照常重掷。
    /// </summary>
    private IReadOnlyList<MapEntity>? PendingGeneratedEntities()
    {
        var state = _pendingWorldRestore;
        // 空数组也是掷骰结果，只有没有记录的旧存档才重新生成。
        if (state?.GeneratedEntities is not { } entities) return null;
        return _map is not null && state.Location.Map == _map.Id ? entities : null;
    }

    private bool IsAuthoredActive(ActorPlacement placement) =>
        _session.StoryWorld.Visible(placement.Id) && _story.Evaluate(placement.Condition);

    private static bool ReplacesMapEntity(ActorPlacement authored, MapEntity entity) =>
        !string.IsNullOrEmpty(authored.CharacterId) && !string.IsNullOrEmpty(entity.CharacterId)
            ? authored.CharacterId == entity.CharacterId
            : authored.Actor == entity.Actor;

    /// <summary>
    /// 这个人物该不该画：
    /// 剧情可见性、本图在场标记，以及「开过的一次性宝箱不再出现」。
    /// </summary>
    private bool IsEntityVisible(MapEntity entity, ActorDefinition definition, bool oneTime) =>
        _session.StoryWorld.Visible(entity.Id) &&
        _session.StoryWorld.ActorVisible(_map.Id, entity.Actor, entity.CharacterId) &&
        !(definition.Chest is not null && _session.Chests.IsOpened(_map.Id, entity.Id, oneTime)) &&
        !_session.Props.IsConsumed(_map.Id, entity.Id);

    private HashSet<string> QuestActors()
    {
        if (_questActors is not null) return _questActors;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var quest in _loader.Campaign.Quests)
        foreach (var value in new[] { quest.Giver, quest.Delivery, quest.GiverCharacterId, quest.DeliveryCharacterId })
            if (!string.IsNullOrEmpty(value)) set.Add(value);
        return _questActors = set;
    }

    private bool HasInteractionContent(MapNpc npc)
    {
        var questActors = QuestActors();
        if (questActors.Contains(npc.ActorId)) return true;
        if (npc.CharacterId is { Length: > 0 } characterId && questActors.Contains(characterId)) return true;
        if (npc.ChestKind is not null || npc.Spring) return true;
        if (npc.Objective is not null || npc.Hint is { Length: > 0 }) return true;
        if (_loader.Shops.Shops.ContainsKey(npc.ActorId)) return true;
        if (_loader.NpcFunctions.ActionOf(npc.CharacterId) is not null) return true;
        if (IsFusionMachine(npc.ActorId)) return true;
        if (_journal.WaitingGoals(npc.ActorId, npc.CharacterId).Count > 0) return true;
        return npc.Definition.Description is { Length: > 0 };
    }
}
