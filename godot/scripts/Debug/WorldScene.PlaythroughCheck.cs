using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    // 从新局连续推进，用真实路线、人物交互和战斗控制器。无头模式自动翻页、选择对话、快速播放演出。
    private async void BeginPlaythroughCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        _suppressEncounterAutoWin = true;
        var tree = GetTree();
        var startingSlots = _saveSlots;
        DirectoryInfo? temporary = null;
        const string TrainingRoom = "shadow-training-dungeon-2-a6b8293b";
        const string TrainingEntrance = "shadow-training-dungeon1-5e8c19b4";
        var stage = "开局";
        var ticks = 0;
        var skill = _skills?.ActiveSkills(_loader.Skills, _classId).FirstOrDefault();

        void Fight(EnemyNode enemy, double healBelow)
        {
            if (_playerHealth < PlayerMaxHealth * healBelow && !_session.Recovery.Cooldown().Cooling &&
                _autoPotion.Choose(_bag, _playerHealth, PlayerMaxHealth, 65) is { } potion)
                UseRecoveryItem(potion, ControlledId);
            if (CombatRuntime.ActionState(ControlledId) != CombatState.Idle) return;
            EnsurePlayerCombat();
            if (skill is null || PlayerCastSkill(skill) is not null)
                CombatRuntime.Request(ControlledId, targetId: enemy.CombatId);
        }

        async Task Step(string label, Func<bool> arrived, Action? act = null)
        {
            stage = label;
            GD.Print($"[playthrough] {stage} {_map.Id} {_position.X:F0},{_position.Y:F0} 血 {_playerHealth}/{PlayerMaxHealth}");
            for (var i = 0; i < 30000; i++)
            {
                await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
                ticks++;
                if (ChooseNpcAnswer("现在没事了。")) _choice.AutoPick = true;
                if (_defeated) throw new InvalidOperationException("全队倒地");
                if (!CanControl() || _storyResumeQueued) continue;
                if (_waitingEncounter is { } battle)
                {
                    var enemy = _enemies.Where(e => !e.Dead && e.SpawnKey?.StartsWith(battle + ":", StringComparison.Ordinal) == true)
                        .MinBy(e => e.Position.DistanceTo(_player.Position));
                    if (enemy is not null) Fight(enemy, 0.5);
                    continue;
                }
                if (arrived()) return;
                act?.Invoke();
            }
            throw new TimeoutException("等待时间过长");
        }

        void Walk(Vec2 target)
        {
            if (_route is not null) return;
            _route = new WalkRoute(_grid, ControlPosition, target, MovementSpeed(ControlledId, PlayerSpeed));
        }

        Task Gate(string destination) => Step($"前往 {destination}", () => _map.Id == destination, () =>
        {
            var exit = _map.Exits.FirstOrDefault(e => e.Destination == destination && _session.StoryWorld.ExitEnabled(_map.Id, e))
                       ?? throw new InvalidOperationException("此处无对应出口");
            Walk(new Vec2(exit.X + exit.Width / 2f, exit.Y + exit.Height / 2f));
        });

        Task Talk(string actor, string quest) => Step($"交谈 {actor}", () => _journal.StatusOf(quest) == QuestStatus.Completed, () =>
        {
            if (_nearNpc?.ActorId == actor)
            {
                _route = null;
                TryInteract();
                return;
            }
            var npc = _npcs.FirstOrDefault(n => n.ActorId == actor && n.Node.Visible)
                      ?? throw new InvalidOperationException($"附近人物 {string.Join(",", _npcs.Where(n => n.Node.Visible).Select(n => n.ActorId))}");
            Walk(new Vec2(npc.Node.Position.X, npc.Node.Position.Y));
        });

        try
        {
            if (!OS.GetCmdlineUserArgs().Contains("--autoplay") || _map.Id != "shadow-camp" || _loadedFromSave)
                throw new InvalidOperationException("自检需要 --autoplay，从新局出发");
            await Step("开场", () => _journal.EventDone("event-0"));
            await Gate("shadow-forest-west");
            await Gate("shadow-forest-east");
            await Talk("barricade-a1eb664e", "quest-381");
            await Gate("silent-cave-entrance");
            await Gate("silent-cave-depths");
            await Step("击败格里普顿伯爵", () => _journal.EventDone("event-5"));
            await Gate("silent-cave-entrance");
            await Gate("shadow-forest-east");
            await Gate("shadow-forest-west");
            await Gate("shadow-camp");
            _choice.AutoPick = false;
            await Talk("darius", "grafton-mission");
            await Step("向卓拉德复命", () => _journal.EventDone("event-6"));
            await Step("接受教主的差事", () => _journal.EventDone("event-411"));
            await Gate("shadow-hall");
            await Gate("berkel-capital");
            await Gate("sanctus-church");
            await Talk("janus", "cardinal-summons");
            await Step("与贝伦多会面", () => _journal.EventDone("event-8"));
            await Gate("shadow-hall");
            await Talk("portia", "meet-portia");
            await Step("接受骑士服任务", () => _journal.EventDone("event-9") &&
                _journal.StatusOf("knight-uniform") == QuestStatus.Active);

            // 通过正式存档和读档入口往返，测试档物理隔离，不覆盖玩家的任何槽位。
            stage = "礼堂存档并读回";
            temporary = Directory.CreateTempSubdirectory("inotia-playthrough-");
            _saveSlots = new SaveSlots(new FileSaveStorage(temporary.FullName));
            _saveSlots.Write(0, CaptureSaveGame() ?? throw new InvalidOperationException("无法保存"));
            var oldMap = _mapRoot;
            if (LoadFromSlot(0) is string failure) throw new InvalidOperationException(failure);
            if (!_loadedFromSave || oldMap == _mapRoot || _map.Id != "shadow-hall" ||
                _journal.StatusOf("knight-uniform") != QuestStatus.Active || _bag.Count("ectoplasm") != 0)
                throw new InvalidOperationException("读回地图、任务或物品与预期不符");
            GD.Print("[playthrough] 读档成功，仍在礼堂，灵魂物质 0/5");
            await Gate(TrainingEntrance);
            await Gate(TrainingRoom);
            await Step("收集五个灵魂物质", () => _bag.Count("ectoplasm") >= 5, () =>
            {
                if (_map.Id != TrainingRoom) throw new InvalidOperationException("离开训练场");
                var loot = _session.GroundLoot.ForMap(_map.Id)
                    .FirstOrDefault(d => d.Reward is Drops.DropReward.ItemDrop { Item: "ectoplasm" });
                if (loot is not null)
                {
                    Walk(new Vec2(loot.X, loot.Y));
                    return;
                }
                // 路上先处理靠近的蚊子。在没有追兵的地方等回血，避免拉上整群再打精灵。
                var mob = _enemies.Where(e => !e.Dead &&
                        (e.EnemyInfo.Id == "enemy-reagents-1" || e.Position.DistanceTo(_player.Position) < 120))
                    .MinBy(e => e.Position.DistanceTo(_player.Position));
                if (mob is null) return;
                if (_playerHealth < PlayerMaxHealth * .92 && _enemies.All(e => e.Dead || e.Position.DistanceTo(_player.Position) > 128))
                {
                    _route = null;
                    return;
                }
                if (mob.Position.DistanceTo(_player.Position) > 110)
                {
                    Walk(new Vec2(mob.Position.X, mob.Position.Y));
                    return;
                }
                _route = null;
                Fight(mob, 0.65);
            });
            var collected = _bag.Count("ectoplasm");
            GD.Print($"[playthrough] 灵魂物质 {collected}/5，返回礼堂交付");
            await Gate(TrainingEntrance);
            await Gate("shadow-hall");
            await Talk("portia", "knight-uniform");
            await Step("交付骑士服", () => _journal.EventDone("event-10"));
            if (_bag.Count("ectoplasm") != collected - 5)
                throw new InvalidOperationException("交付物未正确扣除");
            GD.Print($"[playthrough] 通过，{ticks} 步");
            QuitGame();
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[playthrough] 失败 {stage} {_map.Id} {_position}，战斗 {_waitingEncounter}，{ex.Message}");
            QuitGame(1);
        }
        finally
        {
            _saveSlots = startingSlots;
            temporary?.Delete(recursive: true);
        }
    }
}
