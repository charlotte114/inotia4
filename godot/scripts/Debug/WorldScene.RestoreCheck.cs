using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Rendering;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private sealed class RestoreCheckStorage : ISaveStorage
    {
        private readonly Dictionary<string, string> _slots = [];
        public string? GetItem(string key) => _slots.GetValueOrDefault(key);
        public void SetItem(string key, string value) => _slots[key] = value;
        public void RemoveItem(string key) => _slots.Remove(key);
    }

    /// <summary>在内存中准备独立存档，验证坏档留在原场景、跨职业切换和切回自动档。</summary>
    private async void BeginRestoreCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        var parent = GetParent();
        var tree = GetTree();
        var current = this;
        try
        {
            static void Check(bool valid, string problem)
            {
                if (!valid) throw new InvalidOperationException(problem);
            }

            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            _saveSlots = new SaveSlots(new RestoreCheckStorage());
            _currentSaveSlot = 2;
            _bag.Add("healing-potion-m", 2);
            var original = CaptureSaveGame() ?? throw new InvalidOperationException("开局无法捕获存档");
            _saveSlots.Write(SaveSlotRef.Auto, original);

            var other = new BattleCharacter("assassin", _loader.Stats, _loader.Items);
            other.AddExperience(900);
            other.Bag.Add("healing-potion-m", 9);
            var skills = new StorySkillProgression(other, _loader.Skills);
            var weapon = other.Bag.WornInstances["main-hand"].ItemId;
            var starter = skills.ActiveSkills(_loader.Skills, other.ClassId).First();
            var source = new Session
            {
                Hero = other, Bag = other.Bag, Skills = skills, Journal = new QuestJournal(_loader.Campaign),
                Party = new PartyRoster(other, _loader.Stats, _loader.Items, _loader.Companions, () => { }),
            };
            var game = SaveGameStore.CaptureSaveGame(source, original.World,
                SaveGameStore.SaveSummary(source, original.Summary.MapId, original.Summary.MapName, "忍者", ""));
            game.Summary.SavedAt = 1;
            _saveSlots.Write(3, game);
            game.Session.QuestBook.RunningQuestIds.Add("unknown");
            game.Summary.SavedAt = 100;
            _saveSlots.Write(4, game);
            game.Session.QuestBook.RunningQuestIds.Clear();
            game.Session.Runtime = new StoryRunSnapshot { Sequence = -1 };
            game.Summary.SavedAt = 200;
            _saveSlots.Write(5, game);

            ToggleSystem(SystemPanel.PageLoad);
            // 先让首次打开菜单的操作提示写入进度，再逐字段比较两次失败的读取。
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var before = JsonSerializer.Serialize(_session.CaptureState(), SaveGameStore.JsonOptions);
            var modal = _systemPanel.GetNode("Canvas/Modal");
            // 两个坏档按时间排在最前。实际点击行和确认键，核对玩家能看到失败原因。
            for (var index = 0; index < 2; index++)
            {
                await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                var center = _systemPanel.CanvasPointToViewport(new Vector2(512f,
                    SaveBoard.ListTop + SaveBoard.RowStep * index + SaveBoard.FrameHeight / 2f));
                if (TopmostControlAt(_systemPanel, center) is not Button row)
                    throw new InvalidOperationException("没有找到存档行");
                row.EmitSignal(BaseButton.SignalName.Pressed);
                modal.GetChildren().OfType<Button>().First().EmitSignal(BaseButton.SignalName.Pressed);
                for (var tick = 0; _loadingWorld && tick < 60; tick++)
                    await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                var reason = modal.GetChildren().OfType<Label>().FirstOrDefault()?.Text;
                Check(reason?.Contains(index == 0 ? "剧情" : "任务") == true, $"未提示失败原因 {reason}");
                modal.GetChildren().OfType<Button>().Single().EmitSignal(BaseButton.SignalName.Pressed);
                Check(_audio is { } audio && PanelGfx.UiSound == audio.Ui, "失败后菜单音效丢失");
                Check(_systemPanel.IsOpen && _camera.IsCurrent() && _currentSaveSlot == new SaveSlotRef(2),
                    "失败后读档页、镜头或手动槽丢失");
                Check(_session.MapId == original.Summary.MapId && _classId == "dark-knight" &&
                      JsonSerializer.Serialize(_session.CaptureState(), SaveGameStore.JsonOptions) == before,
                    "读档失败后当前角色、任务或地图状态被覆盖");
            }

            async System.Threading.Tasks.Task<WorldScene> Load(WorldScene prior, SaveSlotRef slot)
            {
                var error = await prior.LoadFromMenuAsync(slot);
                Check(error is null, error ?? string.Empty);
                var next = parent.GetChildren().OfType<WorldScene>().Single(scene => !scene.IsQueuedForDeletion());
                next._autoSaver.Suspend();
                await next.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                next.RefreshShortcutPage();
                Check(parent.GetChildren().OfType<WorldScene>().Count() == 1 && next._camera.IsCurrent(),
                    "场景交接后旧场景仍在运行或新镜头未启用");
                Check(next._audio is { } audio && PanelGfx.UiSound == audio.Ui, "新场景的菜单音效丢失");
                Check(next._playerOutfit is { } outfit && outfit.TextureKeys.All(ComposedTextures.Has),
                    "旧角色退出导致新角色贴图丢失");
                return next;
            }

            current = await Load(this, 3);
            Check(current._classId == "assassin" && current._hero?.Level == other.Level &&
                  current._currentSaveSlot == new SaveSlotRef(3) && current._bag.Count("healing-potion-m") == 9 &&
                  current._bag.WornInstances["main-hand"].ItemId == weapon && current._skills?.ClassId == "assassin" &&
                  current._actionControls.Slots.Any(entry => entry.Entry?.Id == starter),
                "忍者的职业、等级、装备、技能或手动槽错误");
            current = await Load(current, SaveSlotRef.Auto);
            Check(current._classId == "dark-knight" && current._currentSaveSlot is null &&
                  current._bag.Count("healing-potion-m") == 2, "切回黑暗骑士的自动档后进度或槽位错误");
            current.TitleRequest?.Invoke();
            await parent.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Check(!parent.GetChildren().OfType<WorldScene>().Any() && parent.GetChildren().OfType<TitleScene>().Any(),
                "读档后未能返回标题页");
            GD.Print("[restorecheck] 通过，坏档显示原因且保留现场，黑暗骑士与忍者往返后装备、技能和槽位正确，可返回标题页");
            if (parent is Main main) main.QuitGame();
            else tree.Quit();
        }
        catch (Exception error)
        {
            GD.Print($"[restorecheck] 失败 {error}");
            if (IsInstanceValid(current)) current.QuitGame(1);
            else if (parent is Main main) main.QuitGame(1);
            else tree.Quit(1);
        }
    }
}
