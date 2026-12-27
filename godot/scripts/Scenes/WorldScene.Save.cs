using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private SaveGame? CaptureSaveGame()
    {
        if (_map is null || _map.NoSave) return null;
        _session.StoryCursor = _story.CaptureCursor();
        var game = SaveGameStore.CaptureSaveGame(_session, null, SaveSummaryOf());
        game.World = CaptureWorldState(game.Session);
        return game;
    }

    private JsonNode? CaptureWorldState(SessionState? persistent = null)
    {
        var state = new WorldSnapshotState
        {
            Location = new WorldLocationSaved
            {
                Map = _map!.Id,
                X = _position.X,
                Y = _position.Y,
                Facing = _player.Facing,
            },
            Conditions = _conditions?.CaptureState(),
            Threat = _threat?.CaptureState(),
            Party = [],
            Enemies = [],
            FocusTargetId = _focusTargetId,
            DamageCount = _damageCount,
        };

        if (persistent is not null && state.Conditions is { } conditions)
            PartyScrolls.RemoveFromSave(conditions, persistent, id => BaseResourceCapacity(id).MaxHealth, PassivesOf);

        state.Party.Add(new WorldMemberSaved
        {
            Id = PlayerCombatId,
            X = _position.X,
            Y = _position.Y,
            Facing = _player.Facing,
            Fallen = _playerHealth <= 0,
        });
        foreach (var ally in _allies)
        {
            if (_party?.Get(ally.MemberId) is not { } member) continue;
            state.Party.Add(new WorldMemberSaved
            {
                Id = ally.MemberId,
                X = ally.Node.Position.X,
                Y = ally.Node.Position.Y,
                Facing = ally.Node.Facing,
                Fallen = !member.Alive,
                Ai = ally.Ai.CaptureState(),
            });
        }

        foreach (var enemy in _enemies)
        {
            state.Enemies.Add(new WorldEnemySaved
            {
                Id = enemy.CombatId,
                EnemyId = enemy.EnemyInfo.Id,
                X = enemy.Position.X,
                Y = enemy.Position.Y,
                Health = enemy.Health,
                SummonedBy = enemy.SummonedBy,
                SummonAttributes = enemy.SummonAttributes,
                Facing = enemy.Facing,
                SummonRemainingMs = enemy.SummonRemainingMs,
                EnemyAi = enemy.SummonAi is null ? enemy.Ai?.CaptureState() : null,
                SummonAi = enemy.SummonAi?.CaptureState(),
            });
        }

        state.GeneratedEntities = [.. _baseEntities.Select(entity => entity.WithActor(entity.Actor))];
        state.Scene = CaptureSceneSnapshot();
        if (_audio?.CaptureStoryAudio() is var (music, ambience) && (music is not null || ambience is not null))
            state.Audio = new StoryAudioSaved { Music = music, Ambience = ambience };

        return JsonSerializer.SerializeToNode(state, SaveGameStore.JsonOptions);
    }

    private SceneSnapshotSaved CaptureSceneSnapshot()
    {
        var scene = new SceneSnapshotSaved { Map = _map!.Id };
        scene.Actors.Add(new SceneActorSaved
        {
            Id = "player",
            Actor = _player.Definition.Id,
            CharacterId = null,
            X = _position.X,
            Y = _position.Y,
            Facing = _player.Facing,
            Visible = _player.Visible,
        });

        foreach (var record in _mapActors.ToArray())
        {
            if (!GodotObject.IsInstanceValid(record.Node))
            {
                _mapActors.Remove(record);
                continue;
            }

            scene.Actors.Add(new SceneActorSaved
            {
                Id = $"entity:{record.EntityId}",
                Actor = record.ActorId,
                CharacterId = record.CharacterId,
                WorldEntityId = record.EntityId,
                Authority = record.Authority,
                X = record.Node.Position.X,
                Y = record.Node.Position.Y,
                Facing = record.Node.Facing,
                Visible = record.Node.Visible,
                Flip = record.Flip,
                Alpha = record.Node.Modulate.A,
            });
        }

        return scene;
    }

    private WorldSnapshotState? ReadWorldSnapshot(SaveGame game)
    {
        if (game.World is null) return null;
        var state = JsonSerializer.Deserialize<WorldSnapshotState>(game.World, SaveGameStore.JsonOptions);
        if (state is null || !state.HasWorld) return null;

        // 用存档里的上阵名单校验，不能让当前队伍决定目标存档能否读取。
        var members = game.Session.Party?.Slots.OfType<string>().ToArray() ?? [];
        CombatSnapshotValidation.Validate(state,
            _loader.Battle.Enemies.Select(enemy => enemy.Id).ToHashSet(), members);
        return state;
    }

    private SaveSummary SaveSummaryOf()
    {
        var classId = _classId;
        var storyClass = _loader.StoryClasses.Class(classId);
        var portraits = _loader.MenuPanels.Character.Portraits;
        var portraitKey = _loader.World.Actors.TryGetValue(_loader.Campaign.Start.Actor, out var actor)
            ? actor.Portrait ?? "kiyan"
            : "kiyan";
        var portrait = portraits.GetValueOrDefault(portraitKey)?.Image
                       ?? portraits.GetValueOrDefault("kiyan")?.Image ?? string.Empty;
        return SaveGameStore.SaveSummary(_session, _map.Id, _map.Name, storyClass?.Name ?? classId, portrait);
    }

    private sealed class AutoSavePorts(WorldScene scene) : IAutoSavePorts
    {
        public SaveGame? Capture() => scene.CaptureSaveGame();

        public void Write(SaveGame game) => scene._saveSlots.Write(SaveSlotRef.Auto, game);

        public bool Enabled() => !scene._arena && scene._map is { NoSave: false };

        /// <summary>演出与菜单锁着时不抢写：等解锁后再写，免得存到一半的状态。</summary>
        /// <remarks>
        /// 全员倒下时也必须锁住。战败面板不在 <see cref="IsAnyPanelOpen"/> 里（它不是常规菜单），
        /// 早先只判演出与菜单，于是队伍倒下的那一刻照样落盘——下次读档直接是「已全灭」，
        /// 进图再记的检查点也是这份死现场，返回检查点只是把同一份状态重新载入，复活即再死。
        /// </remarks>
        // 首领已离场但下一段尚未开演时也要等，否则读档会丢失尚未接管的剧情。
        public bool Locked() => scene._storyPlaying || scene._storyResumeQueued ||
            scene._encounterPhase is not null || scene._defeated ||
            scene._defeatPanel is { IsOpen: true } || scene.IsAnyPanelOpen();
    }

    private void ResumeStoryFromSave()
    {
        var cursor = _session.ConsumePendingStoryCursor();
        if (cursor is null || _story.Active || _storyPlaying) return;
        if (cursor.Script.Length == 0 || cursor.Node.Length == 0) return;

        string? encounterId = null;
        var resumed = false;
        try
        {
            resumed = _story.Resume(cursor, out encounterId);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[story] 续播失败：{error.Message}");
        }

        if (!resumed)
        {
            if (cursor.EventId is { Length: > 0 } id)
            {
                _journal.RestartEvent(id);
                GD.Print($"[story] {id} 续不上，放回未触发，等条件重新起演");
            }

            return;
        }

        _storyEventId = cursor.EventId;
        _storyOwnerScript = cursor.Script;
        if (encounterId is { Length: > 0 })
        {
            _waitingEncounter = encounterId;
            GD.Print($"[story] 读档续上遭遇战 {encounterId}，打完再演");
            return;
        }

        GD.Print($"[story] 读档续播 {cursor.Script}:{cursor.Node}");
        ContinueStory();
    }

    private void CaptureCheckpoint()
    {
        if (_map is null) return;
        if (_party is { } living ? living.LivingIds.Count == 0 : _playerHealth <= 0) return;
        _ = Conditions;

        // 遭遇战期间检查点先于自动存档。抓取本场等待位置，否则回退后只有怪物复原，
        // 打赢也续不上剧情。初次读档尚未恢复导演时保留存档带来的位置。
        _session.StoryCursor = _session.PendingStoryCursor ??
            (_story.PendingEncounterId is null ? null : _story.CaptureCursor());
        _checkpoint.Capture(_session, new CheckpointLocation(_map.Id, _position.X, _position.Y),
            CaptureWorldState() is { } world
                ? JsonSerializer.Deserialize<WorldSnapshotState>(world.ToJsonString(), SaveGameStore.JsonOptions)!
                : new WorldSnapshotState());
        _checkpointPending = false;
        _checkpointCaptures++;
    }

    public void CheckpointStoryWorld()
    {
        if (_party is { } party ? party.LivingIds.Count == 0 : _playerHealth <= 0) return;
        try
        {
            CaptureCheckpoint();
        }
        catch (Exception error)
        {
            // 回退点没记下来不该毁掉正在演的剧情：这条是从剧情节点提交点（Next()）进来的，
            // 异常逃出去会让整段剧本提前收场——玩家看到的是一段没头没尾的演出。
            GD.PushWarning($"[story] 剧情检查点没记下来：{error}");
        }
    }

    private bool CanCheckpoint()
    {
        if (_defeated || _defeatPanel is { Visible: true } || _pendingDefeats.Count > 0) return false;
        if (_deathTweens.Count > 0) return false;
        if (CombatRuntime.ActionState(PlayerCombatId) != CombatState.Idle) return false;
        foreach (var ally in _allies)
            if (CombatRuntime.ActionState(ally.MemberId) != CombatState.Idle) return false;
        return _party is { } party ? party.LivingIds.Count > 0 : _playerHealth > 0;
    }

    private void MaybeCapturePendingCheckpoint()
    {
        if (!_checkpointPending) return;
        if (_storyPlaying || !CanControl() || !CanCheckpoint()) return;
        CaptureCheckpoint();
    }

    private void ApplyWorldRestore()
    {
        var state = _pendingWorldRestore;
        _pendingWorldRestore = null;
        if (state is null) return;

        CombatSnapshotValidation.Stationaryize(state);

        RestoreSummons(state.Enemies);

        if (state.Conditions is { } conditions) Conditions.RestoreState(conditions);
        if (state.Threat is { } threat) ThreatSystem.RestoreState(threat);

        _focusTargetId = state.FocusTargetId;
        _damageCount = state.DamageCount ?? 0;

        SyncAllies();
        foreach (var saved in state.Party)
        {
            if (saved.Id == PlayerCombatId) continue;
            var ally = _allies.FirstOrDefault(entry => entry.MemberId == saved.Id);
            if (ally is null) continue;
            var landing = NearestSummonSpot(new Vec2((float)saved.X, (float)saved.Y),
                ally.Node.Definition.Collision) ?? new Vec2((float)saved.X, (float)saved.Y);
            ally.Node.TeleportTo(new Vector2(landing.X, landing.Y));
            ally.Node.SetFacing(saved.Facing);
            if (saved.Ai is { } aiState) ally.Ai.RestoreState(aiState);
            if (saved.Fallen || _party is not { } party || !party.Alive(saved.Id))
            {
                ally.Fallen = true;
                MarkAlreadyFallen(saved.Id);
            }
        }

        foreach (var saved in state.Enemies)
        {
            var enemy = _enemies.FirstOrDefault(entry => entry.CombatId == saved.Id);
            if (enemy is null) continue;
            if (saved.X is { } x && saved.Y is { } y) enemy.TeleportTo(new Vector2((float)x, (float)y));
            enemy.SetFacing(saved.Facing);
            if (saved.Health is { } health) enemy.RestoreHealth(health);
            enemy.SummonRemainingMs = saved.SummonRemainingMs;
            if (saved.SummonAi is { } summonState)
            {
                enemy.SummonAi?.RestoreState(summonState);
            }
            else if (saved.EnemyAi is { } enemyState)
            {
                enemy.Ai?.RestoreState(enemyState);
            }
        }

        _summonsByOwner.Clear();
        foreach (var enemy in _enemies)
        {
            if (enemy.SummonedBy is not { Length: > 0 } owner) continue;
            if (!_summonsByOwner.TryGetValue(owner, out var list)) _summonsByOwner[owner] = list = [];
            if (!list.Contains(enemy.CombatId)) list.Add(enemy.CombatId);
        }

        RestoreSceneActors(state.Scene);

        if (state.Audio is { } audio)
        {
            try
            {
                _audio?.RestoreStoryAudio(audio.Music, audio.Ambience);
            }
            catch (InvalidOperationException error)
            {
                GD.PushWarning($"读档音轨不可用：{error.Message}");
            }
        }
    }

    /// <summary>
    /// 把场景快照里的人物摆回存档那一刻：
    /// 位置、朝向、显隐、透明度逐项铺，撤下的（<c>removed</c>）与没有落点的跳过。
    /// 主角不在这里——它的落点由 <c>LoadMap</c> 按存档位置摆好。
    ///
    /// 原版走 <c>movement.placeAll</c> 会顺带挤开重叠的人；Godot 版直接落位
    /// （<see cref="NodePlacement.TeleportTo"/>），重叠由存档那一刻的实际站位决定，
    /// 不会因为读档再挤一次。这是有意保留的已知差异（历史台账记过，文件已删、查 git 历史）。
    /// </summary>
    private void RestoreSceneActors(SceneSnapshotSaved? scene)
    {
        if (scene is null || _map is null || scene.Map != _map.Id) return;

        ActorCensus.AssertUnique(scene.Actors, "剧情舞台");

        var byEntity = _mapActors.ToDictionary(record => record.EntityId);
        foreach (var actor in scene.Actors)
        {
            if (actor.Removed == true || actor.Unpositioned == true) continue;
            if (actor.WorldEntityId is not { Length: > 0 } id || !byEntity.TryGetValue(id, out var record)) continue;

            record.Node.TeleportTo(new Vector2((float)actor.X, (float)actor.Y));
            record.Node.SetFacing(actor.Facing);
            if (actor.Alpha is { } alpha) record.Node.Modulate = new Color(1f, 1f, 1f, (float)alpha);
            record.Node.Visible = actor.Visible;
            // 建图时因为不可见而没进交互表的，这里补回去；
            // 可见性由 UpdateInteraction 每帧再查一次，补进去不会让不画的人可交互。
            if (actor.Visible && !_npcs.Contains(record.Npc)) _npcs.Add(record.Npc);
        }
    }

    private void RestoreSummons(IReadOnlyList<WorldEnemySaved> saved)
    {
        foreach (var entry in saved)
        {
            if (entry.SummonedBy is not { Length: > 0 } owner) continue;
            if (_enemies.Any(enemy => enemy.CombatId == entry.Id)) continue;
            if (string.IsNullOrEmpty(entry.EnemyId)) continue;

            var definition = _loader.Battle.Enemies.FirstOrDefault(enemy => enemy.Id == entry.EnemyId);
            if (definition?.Actor.Collision is null) continue;

            var node = new EnemyNode { Name = entry.Id };
            _entities.AddChild(node);
            node.SetupEnemy(definition!, _textures);
            if (entry.SummonAttributes is { } attributes) node.ApplySummonStats(attributes);
            node.SummonedBy = owner;
            var spot = new Vec2((float)(entry.X ?? 0), (float)(entry.Y ?? 0));
            node.TeleportTo(new Vector2(spot.X, spot.Y));
            node.Home = spot;
            _enemies.Add(node);
            AttachEnemyCombat(node);
            RememberSummonSerial(entry.Id);
        }
    }

    private void RememberSummonSerial(string id)
    {
        var dash = id.LastIndexOf('-');
        if (dash >= 0 && int.TryParse(id[(dash + 1)..], out var serial))
            _summonSerial = Math.Max(_summonSerial, serial);
    }
}
