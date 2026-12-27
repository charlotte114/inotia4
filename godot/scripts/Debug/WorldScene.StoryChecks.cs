using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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
    private async void BeginStoryCheck()
    {
        var ok = true;
        var map = _map.Id;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var actor = _loader.World.Actors.ContainsKey("shadow-soldier") ? "shadow-soldier" : "kiyan";
        const string entityId = "story-check-npc";
        const string characterId = "story-check-char";
        var place = new StoryLocation { Map = map, X = _position.X + 32f, Y = _position.Y };
        ApplyStoryCommand(new PlaceCommand(new StoryEntityState
        {
            Id = entityId,
            Map = map,
            Actor = actor,
            CharacterId = characterId,
            Authority = PlacementAuthority.Registered,
            X = place.X,
            Y = place.Y,
            Visible = true,
        }));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var spawned = _npcs.FirstOrDefault(npc => npc.EntityId == entityId);
        ok &= spawned is not null;
        GD.Print($"[storycheck] 登记物件：{(spawned is null ? "未上场" : "已上场")}" +
                 $"，世界记录 {_session.StoryWorld.Entity(entityId)?.Id ?? "无"}");

        // ② 重进图：登记物件必须由投影重新摆出来（而不是靠场景里那份残留）。
        LoadMap(map, new Vec2(_position.X, _position.Y), _player.Facing);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var afterReload = _npcs.FirstOrDefault(npc => npc.EntityId == entityId);
        ok &= afterReload is not null;
        GD.Print($"[storycheck] 重进图后登记物件：{(afterReload is null ? "丢失" : "还在")}");

        // ③ 在场标记：actor-visibility 关掉之后，本图这个人物的剧情实例与静态副本都不该出现。
        ApplyStoryCommand(new ActorVisibilityCommand(map, actor, characterId, false));
        LoadMap(map, new Vec2(_position.X, _position.Y), _player.Facing);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var absent = _npcs.FirstOrDefault(npc => npc.EntityId == entityId);
        ok &= absent is null;
        GD.Print($"[storycheck] 角色不在场标记：{(absent is null ? "生效" : "没生效")}");
        ApplyStoryCommand(new ActorVisibilityCommand(map, actor, characterId, true));
        LoadMap(map, new Vec2(_position.X, _position.Y), _player.Facing);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var back = _npcs.FirstOrDefault(npc => npc.EntityId == entityId);
        ok &= back is not null;
        GD.Print($"[storycheck] 恢复在场：{(back is null ? "没回来" : "回来了")}");

        var slot = _mapRoster?.Spawns.FirstOrDefault(spawn => !spawn.BreakableEligible) ??
                   _mapRoster?.Spawns.FirstOrDefault();
        if (slot is not null)
        {
            ApplyStoryCommand(new EnemyAvailabilityCommand(map, slot.EnemyId, false));
            SyncMapEnemies();
            var disabled = _enemies.Count(enemy => enemy.SpawnKey == slot.Id);
            ok &= disabled == 0;
            GD.Print($"[storycheck] 敌人禁用：槽 {slot.Id}（{slot.EnemyId}）剩 {disabled} 只");

            ApplyStoryCommand(new EnemyAvailabilityCommand(map, slot.EnemyId, true));
            SyncMapEnemies();
            var enabled = _enemies.Count(enemy => enemy.SpawnKey == slot.Id);
            ok &= enabled > 0;
            GD.Print($"[storycheck] 敌人恢复：槽 {slot.Id} 回到 {enabled} 只");

            ApplyStoryCommand(new EnemyLocationCommand(slot.EnemyId,
                new StoryLocation { Map = map, X = _position.X + 56f, Y = _position.Y + 56f }));
            SyncMapEnemies();
            var located = _enemies.FirstOrDefault(enemy =>
                enemy.SpawnKey == "story-located-" + slot.EnemyId);
            ok &= located is not null;
            GD.Print($"[storycheck] 剧情换位：{(located is null ? "未上场" : "已上场")}" +
                     $"（{located?.Position.X:F0}, {located?.Position.Y:F0}）");

            ApplyStoryCommand(new RemoveEnemyCommand(slot.EnemyId, map, true));
            ApplyStoryEnemyRemovals();
            var left = _enemies.Count(enemy => enemy.EnemyInfo.Id == slot.EnemyId);
            ok &= left == 0;
            GD.Print($"[storycheck] 按名移除：{slot.EnemyId} 剩 {left} 只");
        }
        else
        {
            GD.Print($"[storycheck] {map} 没有在场的刷怪槽，跳过敌人三项");
        }

        if (_map.Exits.FirstOrDefault() is { } exit)
        {
            var exitId = StoryWorldState.StoryExitId(map, exit);
            ApplyStoryCommand(new ExitCommand(exitId, false));
            ok &= !_session.StoryWorld.ExitEnabled(map, exit);
            GD.Print($"[storycheck] 出口关闭：{exitId}，" +
                     $"可走={_session.StoryWorld.ExitEnabled(map, exit)}");
            ApplyStoryCommand(new ExitCommand(exitId, true));
        }

        var json = JsonSerializer.Serialize(_session.CaptureState(), SaveGameStore.JsonOptions);
        var snapshot = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
        _session.RestoreState(snapshot);
        ResetCombatRuntimeForRestore();
        LoadMap(map, new Vec2(_position.X, _position.Y), _player.Facing);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var survived = _npcs.Any(npc => npc.EntityId == entityId);
        ok &= survived;
        GD.Print($"[storycheck] 存档往返：登记物件 {(survived ? "仍在" : "丢失")}，" +
                 $"快照 {json.Length} 字节");

        // ⑦ 黑场：进图那条「黑 → 透明」的淡出补间不该盖掉剧本的 fade(opacity=1)。
        // 开场旁白走的正是这条链（地图刚加载完的淡出还在跑，剧本紧接着把黑场拉满），
        // 之前两边的补间同时写 modulate:a，最后停在 0，旁白就压在舞台画面上。
        PlayFadeIn();
        using (var fadeItem = JsonDocument.Parse("{\"opacity\":1,\"color\":0,\"durationMs\":0}"))
            await PlayFadeAsync(fadeItem.RootElement);
        await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
        var black = _fade.Modulate.A;
        ok &= black >= 0.99f;
        GD.Print($"[storycheck] 旁白黑场：进图淡出之后仍为 {black:F2}（应为 1.00）");

        GD.Print($"[storycheck] 通过：{ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginEncounterCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        if (_mapRoster is null)
        {
            GD.Print($"[encountercheck] 这张图没有名册，无法验证");
            QuitGame(1);
            return;
        }

        _battle ??= _loader.Battle;
        var enemyId = _mapRoster.Spawns.Select(spawn => spawn.EnemyId).FirstOrDefault()
                      ?? _battle.Enemies.FirstOrDefault()?.Id ?? string.Empty;
        if (enemyId.Length == 0)
        {
            GD.Print("[encountercheck] 找不到可用的敌人定义");
            QuitGame(1);
            return;
        }

        const string id = "check:encounter";
        _session.StoryWorld.Apply(new EncounterCommand(new StoryEncounter
        {
            Id = id,
            DefinitionId = "check-encounter",
            Map = _map.Id,
            Status = "active",
            Spawns =
            [
                new StoryEncounterSpawn { Id = "e0", EnemyId = enemyId, X = _position.X + 240f, Y = _position.Y },
                new StoryEncounterSpawn { Id = "e1", EnemyId = enemyId, X = _position.X + 240f, Y = _position.Y + 32f },
            ],
        }));

        for (var frame = 0; frame < 4; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        string Key(string spawn) => WorldEnemyRoster.EncounterSpawnId(id, spawn);
        var spawned = _enemies.Count(enemy => enemy.SpawnKey is not null && enemy.SpawnKey.StartsWith(id + ":", StringComparison.Ordinal));
        var completedBefore = _mapRoster.CompletedEncounters.Count;
        GD.Print($"[encountercheck] 登场 {spawned}/2，已打计数 {completedBefore}");
        var ok = spawned == 2 && completedBefore == 0;

        foreach (var spawn in new[] { "e0", "e1" })
        {
            var enemy = _enemies.FirstOrDefault(node => node.SpawnKey == Key(spawn));
            if (enemy is null)
            {
                ok = false;
                continue;
            }

            KillEnemy(enemy);
        }

        for (var frame = 0; frame < 4; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var completed = _mapRoster.CompletedEncounters.Any(encounter => encounter.Id == id);
        GD.Print($"[encountercheck] 全灭后判完成={(completed ? "是" : "否")}");
        ok &= completed;

        _session.StoryWorld.Apply(new EncounterResultCommand(id, "won"));
        for (var frame = 0; frame < 4; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var left = _enemies.Count(enemy => enemy.SpawnKey is not null && enemy.SpawnKey.StartsWith(id + ":", StringComparison.Ordinal));
        var stillSpawned = _mapRoster.Spawns.Any(spawn => spawn.Id.StartsWith(id + ":", StringComparison.Ordinal));
        GD.Print($"[encountercheck] 结算后残敌 {left}，刷怪点{(stillSpawned ? "仍在（错）" : "已清")}");
        ok &= left == 0 && !stillSpawned;

        GD.Print($"[encountercheck] 通过：{ok}");
        QuitGame(ok ? 0 : 1);
    }

    /// <summary>
    /// <c>--encounterrecover</c>：造一份「怪全死了、结果却没写回」的遭遇，重建地图时
    /// 必须把结果补成 <c>won</c>。影子丛林2（shadow-forest-east）的 <c>event-13</c> 在存档里
    /// 就是这个状态：遭遇停在 active，三只怪全是永久死亡，进图后名册把它们算成「在场」
    /// 却又生成不出来——玩家看到的是一场空，剧情也再推不动。
    /// 配 <c>--map shadow-forest-east --encounterrecover</c> 跑。
    /// </summary>
    private async void BeginEncounterRecover()
    {
        if (_mapRoster is null)
        {
            GD.Print("[encounterrecover] 这张图没有名册，无法验证");
            QuitGame(1);
            return;
        }

        _battle ??= _loader.Battle;
        var enemyId = _mapRoster.Spawns.Select(spawn => spawn.EnemyId).FirstOrDefault()
                      ?? _battle.Enemies.FirstOrDefault()?.Id ?? string.Empty;
        if (enemyId.Length == 0)
        {
            GD.Print("[encounterrecover] 找不到可用的敌人定义");
            QuitGame(1);
            return;
        }

        const string id = "check:recover";
        _session.StoryWorld.Apply(new EncounterCommand(new StoryEncounter
        {
            Id = id,
            DefinitionId = "check-recover",
            Map = _map.Id,
            Status = "active",
            Spawns =
            [
                new StoryEncounterSpawn { Id = "e0", EnemyId = enemyId, X = _position.X + 160f, Y = _position.Y },
                new StoryEncounterSpawn { Id = "e1", EnemyId = enemyId, X = _position.X + 192f, Y = _position.Y + 32f },
                new StoryEncounterSpawn { Id = "e2", EnemyId = enemyId, X = _position.X + 224f, Y = _position.Y },
            ],
        }));

        for (var frame = 0; frame < 4; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var spawned = _enemies.Count(enemy => enemy.SpawnKey is not null &&
                                              enemy.SpawnKey.StartsWith(id + ":", StringComparison.Ordinal));
        GD.Print($"[encounterrecover] 登场 {spawned}/3");

        foreach (var enemy in _enemies
                     .Where(node => node.SpawnKey is not null &&
                                    node.SpawnKey.StartsWith(id + ":", StringComparison.Ordinal))
                     .ToArray())
            KillEnemy(enemy);

        var beforeStatus = _session.StoryWorld.Encounter(id)?.Status;
        LoadMap(_map.Id, _position, _player.Facing);
        for (var frame = 0; frame < 4; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var status = _session.StoryWorld.Encounter(id)?.Status;
        var listed = _mapRoster?.Spawns.Count(spawn =>
            spawn.Id.StartsWith(id + ":", StringComparison.Ordinal)) ?? -1;
        var left = _enemies.Count(enemy => enemy.SpawnKey is not null &&
                                           enemy.SpawnKey.StartsWith(id + ":", StringComparison.Ordinal));
        GD.Print($"[encounterrecover] 重建前 {beforeStatus}，重建后 {status}；" +
                 $"名册仍列 {listed} 个刷怪点，场上 {left} 只");

        var ok = spawned == 3 && beforeStatus == "active" && status == "won" && listed == 0 && left == 0;
        GD.Print($"[encounterrecover] 通过：{ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginActorRemoveCheck()
    {
        var npc = _npcs.FirstOrDefault();
        if (npc is null)
        {
            GD.Print("[actorremovecheck] 这张图没有地图人物，换一张有人的图跑");
            QuitGame(1);
            return;
        }

        var entityId = npc.EntityId;
        var node = npc.Node;
        ToggleStoryEntity(new ToggleEntityCommand("remove", entityId));
        for (var frame = 0; frame < 3; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var listed = _mapActors.Count(record => ReferenceEquals(record.Node, node));
        var disposed = !GodotObject.IsInstanceValid(node);
        GD.Print($"[actorremovecheck] 撤下 {entityId}：快照表残留 {listed} 条，节点已释放={disposed}");
        var ok = listed == 0 && disposed;

        try
        {
            CheckpointStoryWorld();
            GD.Print("[actorremovecheck] 撤人后记检查点：没抛异常");
        }
        catch (Exception error)
        {
            ok = false;
            GD.Print($"[actorremovecheck] 撤人后记检查点抛了 {error.GetType().Name}");
        }

        var snapshot = CaptureSceneSnapshot();
        var leaked = snapshot.Actors.Any(actor => actor.WorldEntityId == entityId);
        GD.Print($"[actorremovecheck] 快照里{(leaked ? "仍有" : "已无")} {entityId}，共 {snapshot.Actors.Count} 人");
        ok &= !leaked;

        GD.Print($"[actorremovecheck] 通过：{ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async System.Threading.Tasks.Task<bool> CheckEncounterPhase(string script, string id)
    {
        var (phase, next) = script switch
        {
            "event-54" => ("event-55", ""),
            "event-152" => ("event-153", ""),
            "event-336" => ("event-337", ""),
            "event-359" => ("event-360", "event-361"),
            "event-369" => ("event-370", "event-371"),
            _ => ("", ""),
        };
        EnemyNode? Boss(string battle) => _enemies.FirstOrDefault(node =>
            node.SpawnKey?.StartsWith(battle + ":", StringComparison.Ordinal) == true);
        if (phase.Length == 0 || Boss(id) is not { } boss) return false;

        // 先打到临界点上方，再用非致死伤害或一击清空测试接管。不能走击杀奖励。
        var threshold = boss.Fighter.MaxHealth * 3 / 10;
        if (DamageEnemy(boss, boss.Health - threshold - 1) || boss.Health != threshold + 1) return false;
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--stalledphase") >= 0)
        {
            var cursor = _story.CaptureCursor();
            if (cursor is null || !_story.Resume(cursor, out var saved) || saved != id) return false;
            _journal.MarkEventStarted(phase);
            boss.RestoreHealth(1);
        }
        if (!DamageEnemy(boss, script == "event-336" ? boss.Health : 1) || Boss(id) is not null) return false;
        if (!new AutoSavePorts(this).Locked()) return false;

        var secondDefeated = false;
        for (var frame = 0; frame < 1800; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (next.Length > 0 && !secondDefeated && _waitingEncounter is { } battle &&
                battle.StartsWith(phase + ":", StringComparison.Ordinal) && Boss(battle) is { } second)
            {
                if (DamageEnemy(second, second.Health) || !second.Dead) return false;
                KillEnemy(second);
                secondDefeated = true;
            }
            if (_journal.EventDone(phase) && (next.Length == 0 || _journal.EventDone(next)) &&
                !_storyPlaying && !_storyResumeQueued && _waitingEncounter is null) break;
        }
        var won = _session.StoryWorld.Encounter(id)?.Status == "won";
        GD.Print($"[encounterphase] {script} 胜利={won}，{phase} 完成={_journal.EventDone(phase)}，" +
                 $"第二阶段击败={secondDefeated}，后续={next}，可操作={CanControl()}");
        if (script == "event-336" && _journal.StatusOf("quest-265") != QuestStatus.Completed) return false;
        if (script == "event-359" && _journal.StatusOf("quest-312") != QuestStatus.Completed) return false;
        return won && _journal.EventDone(phase) && (next.Length == 0 || secondDefeated && _journal.EventDone(next)) &&
               _waitingEncounter is null && !_story.Active && !_stage.Active && CanControl();
    }

    private async void BeginEncounterPlay(string scriptId)
    {
        _autoStory = true;               // 对白自动翻页、走位直接落位
        _hold = true;                    // 续播结束也别自己退出，这里要自己判
        _suppressEncounterAutoWin = true; // 遭遇战要真的挂起等清场

        for (var wait = 0; wait < 3600 && _storyPlaying; wait += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var retryCheck = Array.IndexOf(OS.GetCmdlineUserArgs(), "--encounterretry") >= 0;
        if (retryCheck) _autoSaver.Suspend();
        var phaseCheck = Array.IndexOf(OS.GetCmdlineUserArgs(), "--encounterphase") >= 0;
        if (phaseCheck)
        {
            _autoSaver.Suspend();
            SetInvincible(PlayerCombatId, true);
            if (scriptId == "event-336") _journal.Accept("quest-265", "script");
            if (scriptId == "event-359") _journal.Accept("quest-312", "script");
        }

        var chain = scriptId.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var index = 0; index + 1 < chain.Length; index += 1)
        {
            PlayStory(chain[index]);
            for (var wait = 0; wait < 3600 && _storyPlaying; wait += 1)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }

        scriptId = chain.Length > 0 ? chain[^1] : scriptId;
        PlayStory(scriptId);

        var guard = 0;
        while (_waitingEncounter is null && _storyPlaying && guard++ < 3600)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var id = _waitingEncounter;
        if (id is null)
        {
            GD.Print($"[encounterplay] {scriptId} 没停在遭遇战（剧情播放中={_storyPlaying}）");
            QuitGame(1);
            return;
        }

        var encounter = _session.StoryWorld.Encounter(id);
        var expected = encounter?.Spawns.Count ?? 0;
        GD.Print($"[encounterplay] 停在 {id}：{expected} 个生成点，地图 {encounter?.Map}");

        var prefix = id + ":";
        guard = 0;
        while (guard++ < 120 &&
               !_enemies.Any(enemy => enemy.SpawnKey is not null &&
                                      enemy.SpawnKey.StartsWith(prefix, StringComparison.Ordinal)))
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var spawned = _enemies.Count(enemy => enemy.SpawnKey is not null &&
                                              enemy.SpawnKey.StartsWith(prefix, StringComparison.Ordinal));
        GD.Print($"[encounterplay] 上场 {spawned}/{expected}");
        var ok = expected > 0 && spawned == expected;
        // event-11 的三名士兵既有地点登记又参加遭遇。把普通刷怪也算进来，避免漏掉重复上场。
        int CountForestSoldiers() => _enemies.Count(enemy => !enemy.Dead &&
            enemy.EnemyInfo.Id is "enemy-berkel-soldier-3" or "enemy-berkel-soldier-4" or "enemy-berkel-soldier-5");
        if (scriptId == "event-11")
        {
            var soldiers = CountForestSoldiers();
            GD.Print($"[encounterplay] 西部森林在场士兵 {soldiers}/3");
            ok &= soldiers == 3;
        }

        // 死亡后默认回退到战斗开始前。场上有怪还不够，导演和场景都要等同一场战斗。
        if (retryCheck)
        {
            var previousMap = _mapRoot;
            SetPlayerHealth(0);
            // 有上阵伙伴时先等主角的死亡动画结束，确认队友接手后剧情仍在等这一仗。
            if (_party is { } party && !party.IsWipedOut)
            {
                // 单场自检从 1 级开始，保护队友直到交接完成，免得被后期敌人一击打倒。
                var protectedAllies = party.LivingIds.Where(member => !IsInvincible(member)).ToArray();
                foreach (var member in protectedAllies) SetInvincible(member, true);
                for (var frame = 0; frame < 120 && ControlledId == PlayerCombatId; frame++)
                    await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                foreach (var member in protectedAllies) SetInvincible(member, false);
                var continued = previousMap == _mapRoot && ControlledId != PlayerCombatId && party.Alive(ControlledId) &&
                    CanControl() && _waitingEncounter == id && _story.PendingEncounterId == id &&
                    _session.StoryWorld.Encounter(id)?.Status == "active";
                GD.Print($"[encounterretry] 主角倒下后由 {ControlledId} 接手，继续战斗={continued}");
                ok &= continued;
                foreach (var member in party.LivingIds)
                    party.Get(member)?.SetHealth(0);
            }
            else if (scriptId == "event-260")
            {
                GD.Print("[encounterretry] 鑫迪未能上阵接手");
                ok = false;
            }
            for (var frame = 0; frame < 600 && (previousMap == _mapRoot || !CanControl()); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            var alive = _enemies.Count(node => !node.Dead &&
                node.SpawnKey?.StartsWith(prefix, StringComparison.Ordinal) == true);
            var resumed = previousMap != _mapRoot && _playerHealth > 0 && alive == expected &&
                _waitingEncounter == id && _story.PendingEncounterId == id && _story.Active;
            GD.Print($"[encounterretry] 回退后敌人 {alive}/{expected}，同一场战斗等待结算={resumed}");
            ok &= resumed;
        }

        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--encounterdefer") >= 0)
        {
            PlayStory("event-14");
            for (var frame = 0; frame < 4; frame += 1)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            var deferred = _encounterDeferredStory;
            var stillActive = _session.StoryWorld.Encounter(id)?.Status == "active";
            GD.Print($"[encounterplay] 等待期间起剧本：暂缓={(deferred is null ? "无（错）" : deferred.Value.Script)}，" +
                     $"遭遇状态仍 {(stillActive ? "active" : "变了（错）")}");
            ok &= deferred is not null && stillActive;
        }

        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--encountershot") >= 0)
        {
            for (var frame = 0; frame < 20; frame += 1)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            GD.Print($"[encounterplay] 现场 {_enemies.Count} 只：" + string.Join("，",
                _enemies.Select(enemy =>
                    $"{enemy.EnemyInfo.Id}@({enemy.Position.X:F0},{enemy.Position.Y:F0})" +
                    $"{(enemy.Visible ? "" : "（不可见）")}")));
            SaveShot();
            return;
        }

        if (phaseCheck)
        {
            ok &= await CheckEncounterPhase(scriptId, id);
            GD.Print($"[encounterplay] 通过：{ok}");
            QuitGame(ok ? 0 : 1);
            return;
        }

        foreach (var enemy in _enemies
                     .Where(node => node.SpawnKey is not null &&
                                    node.SpawnKey.StartsWith(prefix, StringComparison.Ordinal))
                     .ToArray())
            KillEnemy(enemy);

        guard = 0;
        while (guard++ < 3600 && (_waitingEncounter is not null || _storyPlaying || _story.Active))
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var status = _session.StoryWorld.Encounter(id)?.Status;
        GD.Print($"[encounterplay] 续播结束：遭遇状态 {status}，剧本运行中={_story.Active}");
        ok &= status == "won";
        if (scriptId == "event-11") ok &= CountForestSoldiers() == 0;

        // 暂缓的那段剧本要在结算后被接上，不能就此丢掉。
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--encounterdefer") >= 0)
        {
            GD.Print($"[encounterplay] 结算后暂缓剧本" +
                     $"{(_encounterDeferredStory is null ? "已续上" : "还挂着（错）")}");
            ok &= _encounterDeferredStory is null;
        }

        // 收尾后必须回到正式世界：舞台释放、主角与地图可见、能继续操作。
        // 之前舞台表里残留已释放演员会让收尾抛异常，RevealWorld 被跳过，
        // 表现就是演出结束后人物看不见、镜头像卡住。
        var worldVisible = _player.Visible && _mapRoot.Visible;
        GD.Print($"[encounterplay] 收尾可见性：主角 {_player.Visible}，地图 {_mapRoot.Visible}，" +
                 $"舞台 {(_stage.Active ? "仍开着" : "已释放")}，可操作 {CanControl()}");
        ok &= worldVisible && !_stage.Active && CanControl();

        GD.Print($"[encounterplay] 通过：{ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginChestCheck()    {
        // 宝箱全都有出现判定（每次进图 1..99 掷一次），所以没掷出来就重进一次图。
        MapNpc? chest = null;
        for (var attempt = 0; attempt < 20 && chest is null; attempt += 1)
        {
            if (attempt > 0) LoadMap(_map.Id, new Vec2(_position.X, _position.Y), _player.Facing);
            UpdateInteraction();
            chest = _npcs.FirstOrDefault(npc => npc.ChestKind is not null);
        }

        if (chest is null)
        {
            GD.Print($"[chestcheck] {_map.Id} 连续 20 次进图都没掷出宝箱");
            QuitGame(1);
            return;
        }

        var target = new Vec2(chest.Node.Position.X, chest.Node.Position.Y);
        GD.Print($"[chestcheck] {_map.Id} 的宝箱 {chest.EntityId}（{chest.ChestKind}）在 ({target.X:F0}, {target.Y:F0})");

        var south = new Vec2(target.X, target.Y + 24f);
        var east = new Vec2(target.X + 24f, target.Y);
        string facing;
        Vec2 spot;
        if (_grid.CanStandOnTerrain(south.X, south.Y)) { spot = south; facing = "north"; }
        else if (_grid.CanStandOnTerrain(east.X, east.Y)) { spot = east; facing = "west"; }
        else { spot = target; facing = "south"; }

        _session.Moved(spot, facing);
        _player.Position = new Vector2(spot.X, spot.Y);
        _player.SetFacing(facing);
        UpdateInteraction();

        if (_nearNpc is null)
        {
            GD.Print("[chestcheck] 没选中宝箱");
            QuitGame(1);
            return;
        }

        var rewardsBefore = _session.GroundLoot.ForMap(_map.Id).Count;
        TryInteract();
        await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);

        var opened = _session.Chests.IsOpened(_map.Id, chest.EntityId, chest.OneTime);
        var landed = _session.GroundLoot.ForMap(_map.Id).Count - rewardsBefore;
        GD.Print($"[chestcheck] 开箱记录={(opened ? "已开" : "未开")}，" +
                 $"地面掉落 +{landed}，场上敌人 {_enemies.Count}，生成记录 {_session.Chests.Spawns.Count}");

        // 同图重建：开过的那个箱子不应该再出现，也不该重新记一次。
        var visitBefore = _session.Chests.Visit;
        LoadMap(_map.Id, spot, facing);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var stillOpenable = _npcs.Any(npc => npc.EntityId == chest.EntityId);
        GD.Print($"[chestcheck] 重进图：访问序号 {visitBefore}→{_session.Chests.Visit}，" +
                 $"原箱子{(stillOpenable ? "又可开了（错）" : "不再出现")}");

        QuitGame(opened && landed > 0 && !stillOpenable ? 0 : 1);
    }

    private void CompleteNodeCheck(string scriptId)
    {
        var captures = _checkpointCaptures - _nodeCheckStartCaptures;
        var peek = _checkpoint.Peek();
        var session = peek is null ? string.Empty : JsonSerializer.Serialize(peek.Session, SaveGameStore.JsonOptions);
        var moved = peek is not null && session != _nodeCheckStartSession;
        var newer = peek is not null && peek.Session.GameTimeMs >= _nodeCheckStartTime;

        var runsBefore = _story.CaptureRuns();
        var json = JsonSerializer.Serialize(_session.CaptureState(), SaveGameStore.JsonOptions);
        var reloaded = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
        _session.RestoreState(reloaded);
        var runsAfter = _story.CaptureRuns();
        var runsOk = runsAfter.Sequence == runsBefore.Sequence &&
                     runsAfter.CompletedEvents.Count == runsBefore.CompletedEvents.Count;

        var ok = captures >= 2 && moved && newer && runsBefore.Sequence > 0 && runsOk;
        GD.Print($"[nodecheck] {scriptId}：演出期间记了 {captures} 次检查点，" +
                 $"回退点会话已更新={moved}、时间 {peek?.Session.GameTimeMs ?? -1}（开演 {_nodeCheckStartTime}），" +
                 $"落点 {(peek is null ? "无" : $"{peek.Location.Map} ({peek.Location.X:F0},{peek.Location.Y:F0})")}；" +
                 $"运行表序号 {runsBefore.Sequence} → 往返后 {runsAfter.Sequence}（已完成 {runsAfter.CompletedEvents.Count} 条）→ " +
                 $"{(ok ? "通过" : "失败")}");
        QuitGame(ok ? 0 : 1);
    }

    private void CompletePlacementCheck()
    {
        LoadMap(StartMapId, StartPosition, "south");

        var placed = _npcs.Where(npc => npc.ActorId == "darius").ToList();
        GD.Print(placed.Count > 0
            ? $"[placementcheck] 卓拉德在营地 ({placed[0].Node.Position.X:F0}, {placed[0].Node.Position.Y:F0})，通过"
            : "[placementcheck] 卓拉德没出现，失败");
        QuitGame(placed.Count > 0 ? 0 : 1);
    }

    private void BeginPlacementCheck()
    {
        var problems = new List<string>();

        var person = _loader.World.Actors.Values.FirstOrDefault(actor =>
            actor.Id != _loader.Campaign.Start.Actor &&
            actor.Collision.Width > 0f && actor.Collision.Height > 0f);
        if (person is null)
        {
            GD.Print("[placementcheck] 内容里找不到可摆的人物");
            QuitGame(1);
            return;
        }

        StoryEntityState Entity(string id, float x, float y) => new()
        {
            Id = id,
            Map = _map.Id,
            Actor = person.Id,
            X = x,
            Y = y,
            Facing = "south",
            Visible = true,
        };

        var playerBefore = _position;
        PlaceStoryActor(new PlaceCommand(Entity("check-placement-a", playerBefore.X, playerBefore.Y)));
        var placedA = _npcs.FirstOrDefault(npc => npc.EntityId == "check-placement-a");
        if (placedA is null) problems.Add("没有摆出第一个人");
        else
        {
            var spot = new Vec2(placedA.Node.Position.X, placedA.Node.Position.Y);
            GD.Print($"[placementcheck] 摆位 {spot.X:F0},{spot.Y:F0}；主角 " +
                     $"{playerBefore.X:F0},{playerBefore.Y:F0} → {_position.X:F0},{_position.Y:F0}");
            if (OverlapsBoxes(spot, person.Collision, _position, _player.Definition.Collision))
                problems.Add("主角仍压在摆上来的人身上");
            if (_position.X == playerBefore.X && _position.Y == playerBefore.Y)
                problems.Add("主角没有让位");
            if (spot.X != playerBefore.X || spot.Y != playerBefore.Y)
                problems.Add($"权威落位被挪走了（{spot.X:F0},{spot.Y:F0}）");
        }

        Vec2? blocked = null;
        for (var y = 16f; y < _grid.Bounds.Height - 16f && blocked is null; y += 16f)
        {
            for (var x = 16f; x < _grid.Bounds.Width - 16f; x += 16f)
            {
                if (!_grid.CanStandOnTerrain(x, y)) { blocked = new Vec2(x, y); break; }
            }
        }

        if (blocked is not { } wall)
        {
            GD.Print("[placementcheck] 这张图上找不到阻挡格，跳过第二条");
        }
        else
        {
            PlaceStoryActor(new PlaceCommand(Entity("check-placement-b", wall.X, wall.Y)));
            var placedB = _npcs.FirstOrDefault(npc => npc.EntityId == "check-placement-b");
            if (placedB is null) problems.Add("没有摆出第二个人");
            else
            {
                var spot = new Vec2(placedB.Node.Position.X, placedB.Node.Position.Y);
                GD.Print($"[placementcheck] 阻挡格 {wall.X:F0},{wall.Y:F0} 的落点修正到 {spot.X:F0},{spot.Y:F0}");
                if (!_grid.CanStandOnTerrain(spot.X, spot.Y)) problems.Add("修正后的落点仍然站不住");
                if (spot.X == wall.X && spot.Y == wall.Y) problems.Add("压在地形上的落点没有被修正");
            }
        }

        _stage.ShowStageMap(_map.Id, _position, "south");
        var same = new Vec2(_position.X + 96f, _position.Y + 48f);
        _stage.PlaceFromWorld(new WorldPlace("check-stage-a", _map.Id, person.Id, null,
            same.X, same.Y, "south", true, null));
        _stage.PlaceFromWorld(new WorldPlace("check-stage-b", _map.Id, person.Id, null,
            same.X, same.Y, "south", true, null));

        var stageA = _stage.ActorFor(StoryStage.EntityKey("check-stage-a"));
        var stageB = _stage.ActorFor(StoryStage.EntityKey("check-stage-b"));
        if (stageA is null || stageB is null) problems.Add("舞台演员没有建出来");
        else
        {
            var a = new Vec2(stageA.Position.X, stageA.Position.Y);
            var b = new Vec2(stageB.Position.X, stageB.Position.Y);
            GD.Print($"[placementcheck] 舞台 {a.X:F0},{a.Y:F0} 与 {b.X:F0},{b.Y:F0}");
            if (Overlaps(a, b, person.Collision)) problems.Add("舞台上两名演员重叠");
            if (a.X != same.X || a.Y != same.Y) problems.Add("先摆的演员不该动");
            if (b.X == same.X && b.Y == same.Y) problems.Add("后摆的演员没有让开");
        }

        _stage.RemoveByCharacterId(null);
        _stage.Release();

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[placementcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[placementcheck] 通过：主角让位、非法落点修正、舞台后摆者让开");

        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") >= 0) return;
        QuitGame(0);
    }

    private static bool Overlaps(Vec2 a, Vec2 b, CollisionBox box) => OverlapsBoxes(a, box, b, box);

    private async void BeginBuffCheck()
    {
        var problems = new List<string>();
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var skin = _loader.StatusHud.BuffIcons;
        if (skin.Size <= 0f || skin.Step <= 0f || skin.Catalog.Count == 0)
        {
            GD.Print("[buffcheck] 皮肤里没有可用的 buffIcons 段");
            QuitGame(1);
            return;
        }

        var battle = _battle ??= _loader.Battle;
        var effects = battle.StatusAttackBuffs ?? new Dictionary<string, BattleBuffEffect>();
        var buffs = effects.Keys.Where(key => skin.Catalog.ContainsKey(key)).Take(2).ToList();
        var stateId = skin.Catalog.Keys.FirstOrDefault(key => !effects.ContainsKey(key));
        if (buffs.Count < 2 || stateId is null)
        {
            GD.Print($"[buffcheck] 内容里凑不出两个带图的增益（{buffs.Count}）");
            QuitGame(1);
            return;
        }

        var actor = ControlledId;
        Conditions.Remove(actor);
        _statusHud!.Refresh();
        if (_statusHud.PlayerIconsDebug.Any(icon => icon.Visible)) problems.Add("没有条件时不该有图标");

        Conditions.ApplyBuff(actor, buffs[0], 1, effects[buffs[0]], "check");
        _statusHud.Refresh();
        var icons = _statusHud.PlayerIconsDebug;
        if (icons.Count < 1 || !icons[0].Visible) problems.Add("增益没有画出图标");
        else
        {
            var (x, y) = BuffIconRules.Position(skin.Size, skin.Step, _loader.StatusHud.Player.Height, 0);
            if (!icons[0].Position.IsEqualApprox(new Vector2(x, y)))
                problems.Add($"第一枚图标应在 ({x:F0},{y:F0})，实为 ({icons[0].Position.X:F0},{icons[0].Position.Y:F0})");
            if (icons[0].Texture is null) problems.Add("图标没有贴图");
        }

        Conditions.ApplyBuff(actor, buffs[1], 1, effects[buffs[1]], "check");
        _statusHud.Refresh();
        icons = _statusHud.PlayerIconsDebug;
        if (icons.Count < 2 || !icons[1].Visible) problems.Add("第二个增益没有画出图标");
        else
        {
            var (x, y) = BuffIconRules.Position(skin.Size, skin.Step, _loader.StatusHud.Player.Height, 1);
            if (!icons[1].Position.IsEqualApprox(new Vector2(x, y)))
                problems.Add($"第二枚图标应在 ({x:F0},{y:F0})，实为 ({icons[1].Position.X:F0},{icons[1].Position.Y:F0})");
        }

        // ③ 大面板只收增益：加一个带图的状态，可见图标数不该变。
        Conditions.ApplyState(actor, stateId, 5000);
        _statusHud.Refresh();
        var visible = _statusHud.PlayerIconsDebug.Count(icon => icon.Visible);
        GD.Print($"[buffcheck] 两个增益 + 一个状态：大面板 {visible} 枚（应为 2）");
        if (visible != 2) problems.Add($"状态不该画到大面板上（可见 {visible} 枚）");

        var memberProblem = string.Empty;
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is not null)
        {
            try { _party?.JoinStory(definitionId); }
            catch (Exception error) { memberProblem = $"伙伴入队失败：{error.Message}"; }

            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            SyncAllies();
            _statusHud.Refresh();

            var memberId = _party?.ActiveIds.FirstOrDefault(id => id != actor);
            if (memberId is null) memberProblem = "队友没有进队伍";
            else if (_statusHud.MemberIconsDebug(0).All(icon => !icon.Visible))
            {
                Conditions.ApplyState(memberId, stateId, 5000);
                _statusHud.Refresh();
                var memberIcons = _statusHud.MemberIconsDebug(0);
                if (memberIcons.All(icon => !icon.Visible)) memberProblem = "队友面板没有画出状态图标";
                else
                {
                    var (mx, my) = BuffIconRules.Position(skin.Size, skin.Step, _loader.StatusHud.Member.Height, 0);
                    GD.Print($"[buffcheck] 队友面板图标 {memberIcons[0].Position.X:F0},{memberIcons[0].Position.Y:F0}" +
                             $"（应为 {mx:F0},{my:F0}）");
                    if (!memberIcons[0].Position.IsEqualApprox(new Vector2(mx, my)))
                        memberProblem = $"队友面板图标位置不对（{memberIcons[0].Position.X:F0},{memberIcons[0].Position.Y:F0}）";
                }

                Conditions.Remove(memberId);
            }
            else memberProblem = "队友面板在加状态前就有图标";
        }
        else memberProblem = "内容里没有剧情伙伴";

        if (memberProblem.Length > 0) problems.Add(memberProblem);

        Conditions.Remove(actor);
        _statusHud.Refresh();
        if (_statusHud.PlayerIconsDebug.Any(icon => icon.Visible)) problems.Add("清掉条件后图标没有收起");

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[buffcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[buffcheck] 通过：增益按序往左排、状态不上大面板、清条件后收起");

        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") >= 0)
        {
            Conditions.ApplyBuff(actor, buffs[0], 1, effects[buffs[0]], "check");
            Conditions.ApplyBuff(actor, buffs[1], 1, effects[buffs[1]], "check");
            return;
        }

        QuitGame(0);
    }

    private async void BeginCinematicCheck()
    {
        var problems = new List<string>();
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        JsonElement Point(float x, float y) =>
            JsonDocument.Parse($"{{\"type\":\"camera-point\",\"x\":{x},\"y\":{y}}}").RootElement;

        SnapCamera();
        var from = _camera.GlobalPosition;
        _stage.Point(Point(from.X + 240f, from.Y));
        var ms = PanCamera();
        var expected = StoryCamera.DurationMs(240);
        GD.Print($"[cinematiccheck] 240 像素滚动 {ms} 毫秒（公式 {expected}）");
        if (ms != expected) problems.Add($"滚 240 像素应为 {expected} 毫秒，实为 {ms}");

        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var moved = _camera.GlobalPosition.X - from.X;
        GD.Print($"[cinematiccheck] 两帧后镜头走了 {moved:F1} 像素");
        if (moved <= 0.5f) problems.Add("镜头没有开始滚动");
        if (moved >= 239.5f) problems.Add($"镜头是跳过去的（{moved:F1} 像素），不是滚过去");
        if (_cameraPan is null) problems.Add("滚动状态没有建起来");

        _stage.Point(Point(from.X + 400f, from.Y));
        SnapCamera();
        if (MathF.Abs(_camera.GlobalPosition.X - (from.X + 400f)) > 0.5f)
            problems.Add($"cut 没有立刻到位（{_camera.GlobalPosition.X - from.X:F1}）");
        if (_cameraPan is not null) problems.Add("cut 之后还留着滚动");

        var crossMap = EntryStageMap("event-104");
        if (crossMap is null || crossMap == _map.Id) problems.Add($"event-104 的入口舞台不该是当前图（{crossMap}）");
        if (EntryStageMap("event-0") != _map.Id) problems.Add($"event-0 的入口舞台应当是当前图（{EntryStageMap("event-0")}）");

        _fade.Modulate = new Color(1f, 1f, 1f, 0f);
        _initialCurtain = false;
        ShowInitialCurtain("event-104");
        if (!_initialCurtain || _fade.Modulate.A < 0.99f) problems.Add("跨图剧本开场没有压黑幕");

        ClearInitialCurtain();
        if (_fade.Modulate.A > 0.01f) problems.Add("收尾没有把黑幕撤掉");

        ShowInitialCurtain("event-0");
        if (_initialCurtain) problems.Add("同图剧本不该压黑幕");

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[cinematiccheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[cinematiccheck] 通过：镜头按距离匀速滚、cut 直落、跨图压黑幕且收尾可撤");
        QuitGame(0);
    }

    private async void BeginPortraitCheck()
    {
        var problems = new List<string>();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        JsonElement Line(string json) => JsonDocument.Parse(json).RootElement;

        var explicitKey = DialoguePortraitPath(Line("""{"type":"dialogue","actor":"kiyan","portrait":"saint"}"""), "kiyan");
        var saintPath = _loader.Interface.Portraits.GetValueOrDefault("saint");
        if (explicitKey != saintPath) problems.Add($"行内 portrait 没生效（{explicitKey}）");

        // ② 行里写成 null：这一句就是不要立绘，不能回退到人物定义。
        var nullKey = DialoguePortraitPath(Line("""{"type":"dialogue","actor":"kiyan","portrait":null}"""), "kiyan");
        if (nullKey is not null) problems.Add($"portrait 为 null 时不该回退（{nullKey}）");

        var fallback = DialoguePortraitPath(Line("""{"type":"dialogue","actor":"kiyan"}"""), "kiyan");
        var kiyanKey = _loader.World.Actors.TryGetValue("kiyan", out var kiyan) ? kiyan.Portrait : null;
        var kiyanPath = kiyanKey is null ? null : _loader.Interface.Portraits.GetValueOrDefault(kiyanKey);
        if (fallback != kiyanPath) problems.Add($"没写 portrait 时该用人物定义（{fallback}）");

        var viewportWidth = GetViewportRect().Size.X;
        if (kiyanPath is null) problems.Add("主角没有立绘路径");
        else
        {
            _dialogue.DebugPortrait(kiyanPath, true);
            var rect = _dialogue.PortraitBounds;
            GD.Print($"[portraitcheck] 主角立绘 {rect.Position.X:F0},{rect.Position.Y:F0} {rect.Size.X:F0}×{rect.Size.Y:F0}");
            if (!_dialogue.PortraitVisible) problems.Add("主角立绘没画出来");
            if (MathF.Abs(rect.Position.X - 56f) > 0.5f) problems.Add($"主角立绘该左对齐到 56，实为 {rect.Position.X:F0}");
            if (MathF.Abs(rect.End.Y - 606f) > 0.5f) problems.Add($"立绘底边该是 606，实为 {rect.End.Y:F0}");
            if (MathF.Abs(rect.Size.Y - 516f) > 0.5f) problems.Add($"立绘高该是 516，实为 {rect.Size.Y:F0}");
        }

        var otherPath = _loader.Interface.Portraits.GetValueOrDefault("darius");
        if (otherPath is null) problems.Add("内容里没有 darius 立绘");
        else
        {
            _dialogue.DebugPortrait(otherPath, false);
            var rect = _dialogue.PortraitBounds;
            GD.Print($"[portraitcheck] 他人立绘 {rect.Position.X:F0},{rect.Position.Y:F0} {rect.Size.X:F0}×{rect.Size.Y:F0}");
            if (!_dialogue.PortraitVisible) problems.Add("他人立绘没画出来");
            if (MathF.Abs(rect.End.X - (viewportWidth - 56f)) > 0.5f)
                problems.Add($"他人立绘该右对齐到 {viewportWidth - 56f:F0}，实为 {rect.End.X:F0}");
            if (MathF.Abs(rect.End.Y - 606f) > 0.5f) problems.Add($"他人立绘底边该是 606，实为 {rect.End.Y:F0}");
        }

        _dialogue.DebugPortrait("assets/ui/story/portrait-does-not-exist.png", true);
        if (_dialogue.PortraitVisible) problems.Add("缺图时立绘该收起");

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[portraitcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[portraitcheck] 通过：取图三种情况正确，主人左侧／他人右侧、底边 606、高 516，缺图收起");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") >= 0) return;
        QuitGame(0);
    }
}
