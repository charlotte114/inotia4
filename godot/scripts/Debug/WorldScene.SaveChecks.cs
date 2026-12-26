using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Combat;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginSaveCheck()
    {
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            GD.Print("[savecheck] 内容里没有伙伴定义");
            QuitGame(1);
            return;
        }

        try
        {
            _party?.JoinStory(definitionId);
        }
        catch (Exception error)
        {
            GD.Print($"[savecheck] 伙伴入队失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SyncAllies();
        var ally = _allies.FirstOrDefault();
        if (ally is null)
        {
            GD.Print("[savecheck] 伙伴实体没有上场");
            QuitGame(1);
            return;
        }

        var target = _enemies.FirstOrDefault(enemy => !enemy.Dead);
        if (target is null)
        {
            GD.Print("[savecheck] 本图没有活怪，快照往返缺敌人样本");
            QuitGame(1);
            return;
        }

        ally.Ai.OnContact(new AttackContact(target.CombatId, ally.MemberId));
        Conditions.ApplyStateFrames(ally.MemberId, "taunted", 600, target.CombatId);
        target.SetFacing("west");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var allyPosBefore = new Vec2(ally.Node.Position.X, ally.Node.Position.Y);

        var npcSample = _npcs.FirstOrDefault(npc => npc.ChestKind is null && npc.Node.Visible);
        var npcId = string.Empty;
        var npcSavedFacing = "north";
        var npcSavedPos = new Vec2();
        if (npcSample is not null)
        {
            npcId = npcSample.EntityId;
            npcSavedFacing = npcSample.Node.Facing == "south" ? "north" : "south";
            if (NearestSummonSpot(new Vec2(npcSample.Node.Position.X + 24f, npcSample.Node.Position.Y),
                    npcSample.Definition.Collision) is { } npcSpot)
                npcSample.Node.TeleportTo(new Vector2(npcSpot.X, npcSpot.Y));
            npcSample.Node.SetFacing(npcSavedFacing);
            npcSavedPos = new Vec2(npcSample.Node.Position.X, npcSample.Node.Position.Y);
        }

        var captured = CaptureSaveGame();
        if (captured is null)
        {
            GD.Print("[savecheck] 捕获失败");
            QuitGame(1);
            return;
        }
        var sceneCount = captured.World?["scene"]?["actors"]?.AsArray().Count ?? 0;
        var entityCount = captured.World?["generatedEntities"]?.AsArray().Count ?? 0;
        GD.Print($"[savecheck] 捕获完成：{captured.Summary.MapId}，" +
                 $"世界 {captured.World?.ToJsonString().Length ?? 0} 字节，场景 {sceneCount} 人，摆放 {entityCount} 条");

        var moved = false;
        for (var offset = 48f; offset <= 240f; offset += 8f)
        {
            var candidate = new Vec2(_position.X - offset, _position.Y);
            var snapped = NearestSummonSpot(candidate, ally.Node.Definition.Collision);
            if (snapped is not { } spot || GoalQuery.Distance(spot, _position) < 40f) continue;
            ally.Ai.Cancel();
            ally.Node.Position = new Vector2(spot.X, spot.Y);
            moved = true;
            break;
        }
        if (npcSample is not null &&
            NearestSummonSpot(new Vec2(npcSavedPos.X - 32f, npcSavedPos.Y), npcSample.Definition.Collision)
            is { } npcAway) npcSample.Node.TeleportTo(new Vector2(npcAway.X, npcAway.Y));
        Conditions.RemoveState(ally.MemberId, "taunted");
        target.SetFacing("north");
        for (var frame = 0; frame < 30; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[savecheck] 扰动完成：伙伴挪动 {moved}，条件已清，怪朝向 {target.Facing}");

        foreach (var entity in captured.World!["generatedEntities"]!.AsArray())
            entity!["x"] = entity["x"]!.GetValue<double>() + 7d;

        try
        {
            var prepared = SavedGameUpgrades.PrepareSavedGame(captured, _loader.StoryClasses, _loader.World);
            _story.Reset();
            SaveGameStore.RestoreSaveGame(_session, prepared.Game);
            ResetCombatRuntimeForRestore();
            _pendingWorldRestore = ReadWorldSnapshot(prepared.Game);
            LoadMap(prepared.MapId, new Vec2((float)prepared.X, (float)prepared.Y), prepared.Facing);
        }
        catch (Exception error)
        {
            GD.Print($"[savecheck] 恢复失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var allyAfter = _allies.FirstOrDefault(entry => entry.MemberId == ally.MemberId);
        var enemyAfter = _enemies.FirstOrDefault(entry => entry.CombatId == target.CombatId);
        var problems = new List<string>();

        if (allyAfter is null) problems.Add("伙伴没有重新上场");
        else
        {
            var allyPosAfter = new Vec2(allyAfter.Node.Position.X, allyAfter.Node.Position.Y);
            var drift = GoalQuery.Distance(allyPosAfter, allyPosBefore);
            if (drift > 24f) problems.Add($"伙伴位置漂移 {drift:F0}px");
            var retaliation = allyAfter.Ai.CaptureState().Retaliation;
            if (retaliation != target.CombatId) problems.Add($"反击记仇丢失（现为 {retaliation ?? "无"}）");
            var taunted = Conditions.Snapshot(ally.MemberId).Any(entry => entry.Id == "taunted");
            if (!taunted) problems.Add("嘲讽条件没有恢复");
        }

        if (enemyAfter is null) problems.Add("样本怪没有重建");
        else
        {
            if (enemyAfter.Facing != "west") problems.Add($"怪的朝向没有恢复（现为 {enemyAfter.Facing}）");

            // 读档后静止：重建的怪不该带着存档那一刻的
            // 追击路径或攻击阶段起身，否则玩家还没看清画面它就已经在跑了。
            // 严判在领域层（CombatSnapshotValidation 的用例）；这里只查接线有没有漏。
            if (enemyAfter.Ai?.CaptureState() is { } ai)
            {
                if (ai.Path.Count > 0) problems.Add($"读档后怪还带着 {ai.Path.Count} 个路径点");
                if (ai.State == "attacking") problems.Add("读档后怪仍停在 attacking");
            }
        }

        var savedEntities = captured.World?["generatedEntities"]?.AsArray() ?? [];
        if (savedEntities.Count == 0) problems.Add("存档没有带上进图掷骰结果");
        else if (savedEntities.Count != _baseEntities.Count)
            problems.Add($"读档重掷了摆放（{savedEntities.Count} 条 → {_baseEntities.Count} 条）");
        else
            for (var index = 0; index < _baseEntities.Count; index++)
            {
                var saved = savedEntities[index]!;
                var savedX = saved["x"]!.GetValue<double>();
                if (saved["id"]?.GetValue<string>() == _baseEntities[index].Id &&
                    Math.Abs(savedX - _baseEntities[index].X) <= 0.01d) continue;
                var id = saved["id"]?.GetValue<string>() ?? "?";
                problems.Add($"第 {index} 条摆放没有照存档铺（{id} @ {savedX:F1}）");
                break;
            }

        if (captured.World?["scene"] is null) problems.Add("存档没有带上场景快照");
        if (npcId.Length > 0)
        {
            var npcAfter = _npcs.FirstOrDefault(npc => npc.EntityId == npcId);
            if (npcAfter is null) problems.Add("场景里的 NPC 没有重新摆出来");
            else
            {
                var npcDrift = GoalQuery.Distance(
                    new Vec2(npcAfter.Node.Position.X, npcAfter.Node.Position.Y), npcSavedPos);
                if (npcDrift > 1f) problems.Add($"NPC 位置漂移 {npcDrift:F1}px");
                if (npcAfter.Node.Facing != npcSavedFacing)
                    problems.Add($"NPC 朝向没有恢复（现为 {npcAfter.Node.Facing}）");
            }
        }

        if (captured.World?["audio"]?["music"]?.GetValue<string>() is { Length: > 0 } savedMusic &&
            _audio is not null && _audio.CaptureStoryAudio().Music != savedMusic)
            problems.Add($"音乐没有恢复（{savedMusic} → {_audio.CaptureStoryAudio().Music ?? "无"}）");

        if (problems.Count == 0)
        {
            GD.Print("[savecheck] 通过");
            if (!_hold) QuitGame();
        }
        else
        {
            GD.Print($"[savecheck] 未通过：{string.Join("；", problems)}");
            QuitGame(1);
        }
    }
}
