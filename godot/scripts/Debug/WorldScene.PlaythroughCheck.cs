using System;
using System.Collections.Generic;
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
        var args = OS.GetCmdlineUserArgs();
        Func<Task>? continuation = null;
        var rescue = args.Contains("--rescuecheck");
        var testAttack = 1000;
        string? memoryAnswer = null;
        var boostAttack = false;
        var stage = "开局";
        var ticks = 0;
        var skill = _skills?.ActiveSkills(_loader.Skills, _classId).FirstOrDefault();

        void Fight(EnemyNode enemy, double healBelow)
        {
            if (_playerHealth < PlayerMaxHealth * healBelow && !_session.Recovery.Cooldown().Cooling &&
                _autoPotion.Choose(_bag, _playerHealth, PlayerMaxHealth, 65) is { } potion)
                UseRecoveryItem(potion, ControlledId);
            if (CombatRuntime.ActionState(ControlledId) != CombatState.Idle) return;
            if (boostAttack && Conditions.CachedAttribute(PlayerCombatId, "physicalAttack") is null)
                Conditions.SetTemporaryAttribute(PlayerCombatId, "physicalAttack", testAttack);
            EnsurePlayerCombat();
            if (skill is null || PlayerCastSkill(skill) is not null)
                CombatRuntime.Request(ControlledId, targetId: enemy.CombatId);
        }

        async Task Step(string label, Func<bool> arrived, Action? act = null, int limit = 30000)
        {
            stage = label;
            GD.Print($"[playthrough] {stage} {_map.Id} {_position.X:F0},{_position.Y:F0} 血 {_playerHealth}/{PlayerMaxHealth}");
            // 只在遭遇战确实造成伤害时延长等待，避免追击卡住后一直空等。
            EnemyNode? opponent = null;
            var previousHealth = 0;
            var lastHit = 0;
            for (var i = 0; i < limit; i++)
            {
                await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
                ticks++;
                if (rescue) SetInvincible(PlayerCombatId, true);
                if (!_choice.AutoPick && _choice.Visible)
                {
                    var answer = memoryAnswer ?? _storyEventId switch
                    {
                        "event-426" => "黑色",
                        "event-427" => "白色",
                        "event-428" => "紫色",
                        "event-429" => "深蓝色",
                        "event-573" => "3.是动物医院。",
                        "event-574" => "2.二",
                        "event-575" => "3.在做梦",
                        "event-576" => "3.跑去抓老鼠。",
                        _ => null,
                    };
                    if (answer is not null && ChooseNpcAnswer(answer))
                        GD.Print($"[playthrough] 对话选择 {answer}");
                    else if (ChooseNpcAnswer("现在没事了。")) _choice.AutoPick = true;
                }
                if (_defeated) throw new InvalidOperationException("全队倒地");
                if (!CanControl() || _storyResumeQueued) continue;
                if (_waitingEncounter is { } battle)
                {
                    var enemy = _enemies.Where(e => !e.Dead && e.SpawnKey?.StartsWith(battle + ":", StringComparison.Ordinal) == true)
                        .MinBy(e => e.Position.DistanceTo(_player.Position));
                    if (enemy is not null)
                    {
                        if (enemy != opponent || enemy.Health < previousHealth) lastHit = i;
                        if (rescue && enemy == opponent && enemy.Health < previousHealth)
                            limit = Math.Max(limit, Math.Min(i + 30000, 420000));
                        opponent = enemy;
                        previousHealth = enemy.Health;
                        if (rescue && i % 6000 == 0)
                            GD.Print($"[playthrough] {enemy.EnemyInfo.Name} 剩余生命 {enemy.Health}，普攻已触发 {_playerContacts} 次");
                        if (rescue && i - lastHit > 180 && enemy.Position.DistanceTo(_player.Position) > 35)
                            ApproachByPath(enemy);
                        else
                            Fight(enemy, 0.5);
                    }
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

        void ApproachByPath(EnemyNode enemy)
        {
            // 直线追击会被墙角挡住。取消未出手的追击，改用点击地面的寻路。
            if (CombatRuntime.IsCastingSkill(ControlledId) || CombatRuntime.HasPendingBasicStrike(ControlledId)) return;
            if (_combatApproach is not null)
            {
                CombatRuntime.CancelAttack(ControlledId);
                CombatRuntime.ClearSelection(ControlledId);
                StopCombatApproach();
            }
            Walk(new Vec2(enemy.Position.X, enemy.Position.Y));
        }

        Task Hunt(string label, string quest, string species) =>
            Pursue(label, species, () => _journal.StatusOf(quest) is QuestStatus.Ready or QuestStatus.Completed);

        Task Gather(string label, string species, string item, int quantity) =>
            Pursue(label, species, () => _bag.Count(item) >= quantity, item);

        Task Pursue(string label, string species, Func<bool> complete, string? item = null)
        {
            EnemyNode? target = null;
            var stalled = new Queue<string>();
            var lastDamage = 0;
            var lastHealth = 0;
            return Step(label, complete, () =>
            {
                if (item is not null && _session.GroundLoot.ForMap(_map.Id)
                    .FirstOrDefault(d => d.Reward is Drops.DropReward.ItemDrop drop && drop.Item == item) is { } loot)
                {
                    Walk(new Vec2(loot.X, loot.Y));
                    return;
                }
                // 隔墙看得见但打不到的敌人，先换目标，避免一直对着墙普攻。
                if (target is null || target.Dead || ticks - lastDamage > 1200)
                {
                    _route = null;
                    // 逐个试过同类目标再重试，避免来回追两只隔墙的怪。
                    if (target is { Dead: false }) stalled.Enqueue(target.CombatId);
                    var available = _enemies.Where(e => !e.Dead && e.EnemyInfo.Id == species);
                    // 灵界一分成三块，隔着传送点无法直接追击。
                    if (_map.Id == "eternal-world-1-e47b51f2")
                        available = available.Where(e => e.Home.X > 350 && e.Home.Y < 400);
                    target = available.Where(e => !stalled.Contains(e.CombatId))
                        .MinBy(e => e.Position.DistanceTo(ControlledNode().Position));
                    while (target is null && stalled.TryDequeue(out var retry))
                        target = available.FirstOrDefault(e => e.CombatId == retry);
                    lastDamage = ticks;
                    lastHealth = target?.Health ?? 0;
                    if (target is null) return; // 掉落不足时等同图怪物重新出现。
                    var count = item is null ? "" : $" 已拾取 {_bag.Count(item)}";
                    GD.Print($"[playthrough] {label}{count} 目标 {target.CombatId} 角色 {_position.X:F0},{_position.Y:F0} 目标位置 {target.Position.X:F0},{target.Position.Y:F0}");
                }
                if (target.Health < lastHealth)
                {
                    lastHealth = target.Health;
                    lastDamage = ticks;
                }
                if (target.Position.DistanceTo(ControlledNode().Position) > (ticks - lastDamage > 180 ? 32 : 85))
                    ApproachByPath(target);
                else
                {
                    _route = null;
                    Fight(target, .65);
                }
            }, limit: continuation is not null ? 420000 : 30000);
        }

        Task Gate(string destination) => Step($"前往 {destination}", () => _map.Id == destination,
            () => WalkToGate(destination));

        void WalkToGate(string destination)
        {
            var exit = _map.Exits.FirstOrDefault(e => e.Destination == destination && _session.StoryWorld.ExitEnabled(_map.Id, e))
                       ?? throw new InvalidOperationException("此处无对应出口");
            Walk(new Vec2(exit.X + exit.Width / 2f, exit.Y + exit.Height / 2f));
        }

        Task Talk(string actor, string quest, QuestStatus expected = QuestStatus.Completed) =>
            Interact(actor, () => _journal.StatusOf(quest) == expected);

        Task Interact(string actor, Func<bool> done) => Step($"交谈 {actor}", done, () =>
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

        void VerifyCheckpoint(string map, string quest, QuestStatus expected = QuestStatus.Active)
        {
            // 所有分段都在这里恢复战斗属性，再写入隔离存档。
            SetInvincible(PlayerCombatId, false);
            if (boostAttack && Conditions.CachedAttribute(PlayerCombatId, "physicalAttack") == testAttack)
                Conditions.ClearTemporaryAttribute(PlayerCombatId, "physicalAttack");
            var checkpoint = CaptureSaveGame() ?? throw new InvalidOperationException("走查进度无法保存");
            _saveSlots.Write(1, checkpoint);
            if (LoadFromSlot(1) is string error) throw new InvalidOperationException(error);
            if (_map.Id != map || _journal.StatusOf(quest) != expected ||
                IsInvincible(PlayerCombatId) ||
                (boostAttack && Conditions.CachedAttribute(PlayerCombatId, "physicalAttack") == testAttack))
                throw new InvalidOperationException("重读走查进度后地图、任务或临时战斗属性有误");
            if (OS.GetCmdlineUserArgs().Contains("--keepcheck"))
            {
                var folder = Path.Combine(OS.GetUserDataDir(), "playthrough", Guid.NewGuid().ToString("N"));
                new SaveSlots(new FileSaveStorage(folder)).Write(0, checkpoint);
                GD.Print($"[playthrough] 独立续跑存档 {folder}");
            }
        }

        Task Collect(string label, string item, int quantity) =>
            Step($"拾取{label}", () => _bag.Count(item) >= quantity, () =>
            {
                var nearest = _session.GroundLoot.ForMap(_map.Id)
                    .Where(d => d.Reward is Drops.DropReward.ItemDrop drop && drop.Item == item)
                    .MinBy(d => _player.Position.DistanceTo(new Vector2(d.X, d.Y)));
                if (nearest is not null) Walk(new Vec2(nearest.X, nearest.Y));
            });

        async Task RunChapelRoute()
        {
            if (!_loadedFromSave || _map.Id != "steel-orc-elder-s-house-8c51a1ae" ||
                _journal.StatusOf("quest-125") != QuestStatus.Active)
                throw new InvalidOperationException("需要护送长老回村后的存档");
            const string MainHall = "noxious-sanctum-main-hall-2e80d907";
            const string Basement = "noxious-sanctum-basement-1-d0edc449";
            await Gate("steel-orc-village-57c67f8c");
            await Gate("steel-swamp-2-2dae7d1a");
            await Gate("steel-swamp-1-4b04cba4");
            await Gate("secret-sanctum-2-4e041f9e");
            await Step("解除封印", () => _journal.EventDone("event-114"), () => Walk(new Vec2(104, 152)));
            await Gate(MainHall);
            await Step("击退被污染的祭司", () => _journal.EventDone("event-116"), () => Walk(new Vec2(344, 104)));
            await Gate("noxious-sanctum-basement-1-15574f1e");
            await Talk("bloody-den-68a7be08", "quest-127");
            await Step("查看书房记录", () => _journal.EventDone("event-117"));
            await Gate(MainHall);
            await Gate(Basement);
            await Gate("noxious-sanctum-basement-2-c853be2b");
            await Gather("礼堂钥匙", "enemy-lunatic-guard-1", "chapel-key", 1);
            await Gate(Basement);
            await Gate(MainHall);
            await Gate("noxious-sanctum-hall-94557645");
            await Talk("chapel-s-steel-door-257", "quest-128");
            await Step("打开礼堂", () => _journal.EventDone("event-118"));
            await Gate("noxious-sanctum-chapel-0f48cdaf");
            await Step("击败变异院长", () => _journal.EventDone("event-120"), () => Walk(new Vec2(184, 392)));
            await Step("前往人类领地", () => _journal.EventDone("event-121"), () => Walk(new Vec2(184, 24)));
            await Step("打听过境消息", () => _journal.EventDone("event-126"));
            VerifyCheckpoint("border-gateway-67e044a2", "quest-75", QuestStatus.Ready);
        }

        async Task RunPendrikRoute()
        {
            if (!_loadedFromSave || _map.Id != "border-gateway-67e044a2" ||
                _journal.StatusOf("quest-75") != QuestStatus.Ready)
                throw new InvalidOperationException("需要在国境关口打听到贝恩消息的存档");
            const string Plains = "pendrik-northern-plains-e7377ecb";
            const string Village = "pendrik-village-14276a64";
            const string Mansion = "ben-s-mansion-6cab4760";
            const string Marsh = "delos-swamps-1-00698303";
            const string Ben = "ben-a380d77f";
            await Gate(Plains);
            await Gate(Village);
            await Gate(Mansion);
            await Talk(Ben, "quest-75");
            await Step("寻找被抢的交易品", () => _journal.EventDone("event-129"));
            await Gate(Village);
            await Gate(Plains);
            await Gate(Marsh);
            await Gate("delos-cave-9172c82a");
            await Gather("贝恩的交易品", "enemy-sly-mimic-1", "ben-s-goods", 10);
            await Gate(Marsh);
            await Gate(Plains);
            await Gate(Village);
            await Gate(Mansion);
            await Talk(Ben, "quest-76");
            await Step("击退沼泽蛇", () => _journal.EventDone("event-130"));
            await Gate(Village);
            await Gate(Plains);
            await Gate(Marsh);
            await Gate("delos-swamps-2-a4b229dc");
            await Hunt("消灭十二只沼泽蛇", "quest-77", "enemy-delos-swamp-snake-1");
            await Gate(Marsh);
            await Gate(Plains);
            await Gate(Village);
            await Gate(Mansion);
            await Talk(Ben, "quest-77");
            await Step("追查红帽盗贼团", () => _journal.EventDone("event-132"));
            VerifyCheckpoint(Village, "quest-78");
        }

        async Task RunRedhoodRoute()
        {
            const string Village = "pendrik-village-14276a64";
            const string Highlands = "delos-highlands-fe5f9057";
            const string Hideout = "redhoods-hideout-59b7c357";
            if (!_loadedFromSave || _map.Id != Village || _journal.StatusOf("quest-78") != QuestStatus.Active)
                throw new InvalidOperationException("需要贝恩委托刺杀盗贼团首领后的村庄存档");

            // 高原内部各平台互不连通。同图出口要等走到另一端，不能只按地图名判断。
            Task Passage(int x, int y, int arrivalX, int arrivalY) =>
                Step($"高原通道 {x},{y}", () => _map.Id == Highlands &&
                    Math.Abs(_position.X - arrivalX) <= 24 && Math.Abs(_position.Y - arrivalY) <= 24,
                    () => Walk(new Vec2(x, y)));

            await Gate("pendrik-northern-plains-e7377ecb");
            await Gate("delos-swamps-1-00698303");
            await Gate("delos-swamps-2-a4b229dc");
            await Gate(Highlands);
            await Step("高原伏击", () => _journal.EventDone("event-133"), () => Walk(new Vec2(184, 232)));
            await Passage(136, 72, 408, 88);
            await Passage(232, 152, 760, 280);
            await Passage(648, 264, 440, 376);
            await Passage(360, 568, 760, 104);
            await Gate(Hideout);
            await Step("进入山寨地下室", () => _journal.EventDone("event-123"), () => Walk(new Vec2(536, 24)));
            var switches = _loader.Campaign.FindQuest("quest-150")?.Goals
                ?? throw new InvalidOperationException("缺少山寨机关目标");
            foreach (var goal in switches)
                await Interact(goal.Target, () => _journal.Book.State("quest-150")?.GoalCount(goal.Id) == 1);
            await Talk("bandit-door-295", "quest-150");
            await Step("打开山寨地下之门", () => _journal.EventDone("event-124"));
            await Gate("redhoods-boss-room-c9f73fd1");
            await Step("击败红帽首领", () => _journal.EventDone("event-135"), () => Walk(new Vec2(136, 264)));
            if (_bag.Count("redhoods-boss-bandanna") < 1)
                throw new InvalidOperationException("战后未取得首领头巾");
            await Gate(Hideout);
            await Gate(Highlands);
            await Passage(760, 88, 376, 584);
            await Passage(424, 360, 664, 280);
            await Passage(760, 264, 248, 168);
            await Passage(408, 72, 136, 88);
            await Gate("delos-swamps-2-a4b229dc");
            await Gate("delos-swamps-1-00698303");
            await Gate("pendrik-northern-plains-e7377ecb");
            await Gate(Village);
            await Gate("ben-s-mansion-6cab4760");
            await Talk("ben-a380d77f", "quest-79");
            await Step("与贝恩协商", () => _journal.EventDone("event-138"));
            VerifyCheckpoint(Village, "quest-80");
        }

        async Task RunGuardpostRoute()
        {
            const string Village = "pendrik-village-14276a64";
            const string House = "pendrik-s-deserted-house-29903441";
            const string Passage = "guardpost-secret-entrance-828ed5f5";
            if (!_loadedFromSave || _map.Id != Village || _journal.StatusOf("quest-80") != QuestStatus.Active)
                throw new InvalidOperationException("需要交付红帽头巾并与贝恩协商后的存档");
            await Gate(House);
            await Gate(Passage);
            await Gate("underground-prison-guardpost-358b2781");
            await Gate("guardpost-floor-1-6dd871eb");
            await Gate("guardpost-floor-2-8ffd8a17");
            await Gate("guardpost-floor-3-de2fa89d");
            await Step("击败追击队长和四名警卫", () => _journal.EventDone("event-141"),
                () => Walk(new Vec2(152, 232)));
            if (_journal.StatusOf("quest-98") != QuestStatus.Completed ||
                _journal.StatusOf("quest-82") != QuestStatus.Completed ||
                _journal.StatusOf("quest-80") != QuestStatus.Completed)
                throw new InvalidOperationException("逃出监狱后哨所任务未完成");
            await Gate(Passage);
            await Gate(House);
            await Gate(Village);
            await Step("前往安全住宅", () => _journal.EventDone("event-142"), () => Walk(new Vec2(88, 200)));
            await Gate("pendrik-village-safehouse-b26c31d1");
            await Talk("story-eara-e221699c", "quest-83");
            await Step("救出圣女", () => _journal.EventDone("event-143"));
            await Gate(Village);
            await Gate("south-pendrik-6312caf9");
            await Step("贝恩的伏兵", () => _journal.EventDone("event-144"), () => Walk(new Vec2(376, 376)));
            await Talk("ben-a380d77f", "quest-90");
            await Step("找到秘密通道", () => _journal.EventDone("event-145"));
            await Talk("boulder-blocking-the-cave-fc43f63b", "quest-466");
            await Step("穿过巨石", () => _journal.EventDone("event-147"));
            await Gate("smugglers-secret-entrance-2-4fe1a00d");
            await Step("进入古老地下城", () => _journal.EventDone("event-148"), () => Walk(new Vec2(232, 248)));
            VerifyCheckpoint("land-of-exile-1-8e5e8e5e", "quest-85");
        }

        async Task RunExileRoute()
        {
            if (!_loadedFromSave || _map.Id != "land-of-exile-1-8e5e8e5e" ||
                _journal.StatusOf("quest-85") != QuestStatus.Active)
                throw new InvalidOperationException("需要掉入古老地下城后的存档");
            await Gate("land-of-exile-2-859138cb");
            await Step("寻找地下城出口", () => _journal.EventDone("event-149"), () => Walk(new Vec2(472, 72)));
            await Gate("land-of-exile-4-dffe6d0c");
            await Step("被困三日", () => _journal.EventDone("event-150"), () => Walk(new Vec2(168, 104)));
            await Step("打开地下通道", () => _journal.EventDone("event-151"), () => Walk(new Vec2(168, 40)));
            await Gate("land-of-exile-6-d87a215d");
            await Gate("land-of-exile-7-78b5df46");
            await Gate("land-of-exile-8-0cb03742");
            await Gate("land-of-exile-9-1c78a4b7");
            await Step("地下城首领撤退", () => _journal.EventDone("event-153"), () => Walk(new Vec2(88, 296)));
            await Step("抵达海哥特草原", () => _journal.EventDone("event-154"), () => Walk(new Vec2(232, 24)));
            await Step("重返首都", () => _journal.EventDone("event-156"), () => Walk(new Vec2(664, 440)));
            if (_journal.StatusOf("quest-85") != QuestStatus.Completed ||
                _journal.StatusOf("quest-96") != QuestStatus.Completed ||
                _journal.StatusOf("quest-97") != QuestStatus.Completed)
                throw new InvalidOperationException("返回首都后地下城或草原任务未结算");
            VerifyCheckpoint("divine-berkelen-knights-5824a33e", "quest-99", QuestStatus.Ready);
        }

        async Task RunLeidenRoute()
        {
            if (!_loadedFromSave || _map.Id != "divine-berkelen-knights-5824a33e" ||
                _journal.StatusOf("quest-99") != QuestStatus.Ready)
                throw new InvalidOperationException("需要重返帝国首都后的存档");
            const string Hall = "shadow-hall";
            const string Warehouse = "shadow-warehouse-364a26cb";
            const string Leiden = "story-leiden-the-alchemist-599a73ef";
            const string Dungeon = "closed-dungeon-1-61475d35";
            await Gate("berkel-capital");
            await Gate(Hall);
            await Gate("cardinal-study");
            await Talk("janus", "quest-99");
            await Step("贝伦多的差事", () => _journal.EventDone("event-157"));
            await Gate(Hall);
            await Gate(Warehouse);
            await Talk(Leiden, "quest-100");
            await Talk(Leiden, "quest-102", QuestStatus.Active);
            await Gate(Hall);
            await Gate(TrainingEntrance);
            await Gate(Dungeon);
            await Gather("黑色蛆虫蛋", "enemy-black-giant-maggots-1", "black-giant-maggot-eggs", 10);
            await Gate("closed-dungeon-2-563efc16");
            await Collect("被污染的百年草", "contaminated-cactus", 10);
            await Gather("幽灵的灵魂石", "enemy-ghost-2", "phantom-soul-stone", 10);
            await Gate(Dungeon);
            await Gate(TrainingEntrance);
            await Gate(Hall);
            await Gate(Warehouse);
            await Talk(Leiden, "quest-102");
            await Step("交付雷顿的材料", () => _journal.EventDone("event-158"));
            VerifyCheckpoint("kiyan-s-room-3b44ed56", "quest-103", QuestStatus.Ready);
        }

        async Task RunTraineeRoute()
        {
            const string Hall = "shadow-hall";
            const string Kane = "dark-sorcerer-kane-369ccd17";
            const string Leader = "trainees-leader-324";
            if (!_loadedFromSave || _map.Id != "kiyan-s-room-3b44ed56" ||
                _journal.StatusOf("quest-103") != QuestStatus.Ready)
                throw new InvalidOperationException("需要雷顿收下材料后的存档");
            await Gate(Hall);
            await Talk(Kane, "quest-103");
            await Step("调查地下训练场", () => _journal.EventDone("event-159"));
            await Gate(TrainingEntrance);
            await Gate(TrainingRoom);
            await Talk(Leader, "quest-104");
            await Talk(Leader, "quest-105", QuestStatus.Active);
            await Pursue("击退骷髅士兵", "enemy-black-skeleton-1",
                () => _journal.Book.State("quest-105")?.GoalCount("objective") >= 10);
            await Hunt("击败骷髅士兵头领", "quest-105", "enemy-boss-skeleton-1");
            await Talk(Leader, "quest-105");
            await Step("救出训练兵", () => _journal.EventDone("event-160"));
            await Gate(TrainingEntrance);
            await Gate(Hall);
            await Talk(Kane, "quest-106");
            await Step("寻找失踪的雷顿", () => _journal.EventDone("event-161"));
            await Gate(Hall);
            await Gate("berkel-capital");
            await Gate("training-dungeon-one");
            await Gate("hanun-forest-3-3a1017a4");
            await Gate("leiden-s-house-42b05b3c");
            await Step("击退抓走雷顿的士兵", () => _journal.EventDone("event-163"),
                () => Walk(new Vec2(56, 328)));
            // 雷顿之家禁止存档。完成剧情后从正常出口前往丛林再留档。
            await Gate("hanun-forest-3-3a1017a4");
            VerifyCheckpoint("hanun-forest-3-3a1017a4", "quest-109");
        }

        async Task RunMonasteryRoute()
        {
            const string House = "leiden-s-house-42b05b3c";
            const string Forest = "hanun-forest-3-3a1017a4";
            const string East = "hanun-forest-4-3a7b18ae";
            const string Entrance = "berkel-church-monastery-1-16c1f7e2";
            if (!_loadedFromSave || _map.Id != Forest || _journal.StatusOf("quest-109") != QuestStatus.Active)
                throw new InvalidOperationException("需要接到降灵术任务并离开雷顿之家的存档");
            await Collect("红色草药", "red-herbs", 7);
            await Gather("红蛇的舌头", "enemy-red-snake-1", "red-serpent-s-tongue", 10);
            await Gather("黑狼的心脏", "enemy-black-wolf-1", "black-wolf-s-heart", 5);
            await Gate(House);
            await Talk("portia", "quest-109");
            await Step("查明雷顿下落", () => _journal.EventDone("event-164"));
            await Gate(Forest);
            await Gate(East);
            await Gate(Entrance);
            await Gate("berkel-church-monastery-2-9be24245");
            await Gate("berkel-church-monastery-3-2a901d11");
            await Gate("berkel-church-monastery-4-73f46059");
            await Step("救出雷顿", () => _journal.EventDone("event-166"), () => Walk(new Vec2(184, 376)));
            await Gate(Entrance);
            await Gate(East);
            await Gate(Forest);
            await Step("护送雷顿回家", () => _journal.EventDone("event-167"), () => Walk(new Vec2(552, 88)));
            await Gate(Forest);
            VerifyCheckpoint(Forest, "quest-139");
        }

        async Task RunBaronRoute()
        {
            if (!_loadedFromSave || _map.Id != "hanun-forest-3-3a1017a4" ||
                _journal.StatusOf("quest-139") != QuestStatus.Active)
                throw new InvalidOperationException("需要护送雷顿回家并接到调查博鲁扎男爵任务后的存档");
            await Gate("training-dungeon-one");
            await Gate("berkel-capital");
            // 追踪剧情在出口前一格触发，演出会将队伍移到下一张地图。
            await Step("在广场发现博鲁扎男爵", () => _journal.EventDone("event-168"), () => Walk(new Vec2(40, 696)));
            await Step("追入首都小巷一", () => _journal.EventDone("event-169"), () => Walk(new Vec2(24, 440)));
            await Step("追入首都小巷二", () => _journal.EventDone("event-170"), () => Walk(new Vec2(24, 360)));
            await Step("追入首都小巷三", () => _journal.EventDone("event-171"), () => Walk(new Vec2(360, 408)));
            await Gate("empire-capital-alley-4-6f3073bb");
            await Step("击败博鲁扎男爵和贝勒塞士兵", () => _journal.EventDone("event-172"),
                () => Walk(new Vec2(56, 56)));
            await Step("发现证据被毁", () => _journal.EventDone("event-173"));
            if (_map.Id != "empire-capital-alley-3-b7bc4d6b" || _journal.StatusOf("quest-142") != QuestStatus.Ready)
                throw new InvalidOperationException("击败男爵后未回到小巷三或未接到向费罗赛普妮报告的任务");
            await Gate("empire-capital-alley-2-fedba5da");
            await Gate("empire-capital-alley-1-81ac0655");
            await Gate("berkel-capital-square-3807c990");
            await Gate("berkel-capital");
            await Gate("shadow-hall");
            await Talk("portia", "quest-142");
            // 事件174的第一项同意回房休息并结束本章网络任务，随后事件176切换到骑士团总部。
            await Step("回房休息并接到守护圣女的任务", () => _journal.EventDone("event-176"));
            VerifyCheckpoint("berkelen-knights-headquarters-8ee0e218", "quest-144");
        }

        async Task RunKnightsRoute()
        {
            const string Knights = "divine-berkelen-knights-5824a33e";
            const string Capital = "berkel-capital";
            if (!_loadedFromSave || _map.Id != "berkelen-knights-headquarters-8ee0e218" ||
                _journal.StatusOf("quest-144") != QuestStatus.Active || !_journal.EventDone("event-176"))
                throw new InvalidOperationException("需要在骑士团总部接到守护圣女任务后的存档");
            await Gate(Knights);
            await Gate(Capital);
            await Step("前往广场守护圣女", () => _journal.EventDone("event-178"), () => Walk(new Vec2(40, 696)));
            await Step("追击护卫骑士", () => _journal.EventDone("event-179"), () => Walk(new Vec2(568, 440)));
            await Step("追至小巷四并返回广场", () => _journal.EventDone("event-180"), () => Walk(new Vec2(8, 344)));
            await Step("离开广场", () => _journal.EventDone("event-181"), () => Walk(new Vec2(440, 120)));
            await Step("前往神圣骑士团", () => _journal.EventDone("event-182"), () => Walk(new Vec2(488, 24)));
            await Gate(Capital);
            await Step("向费罗赛普妮报告", () => _journal.EventDone("event-183"), () => Walk(new Vec2(56, 136)));
            await Gate(Capital);
            await Gate(Knights);
            await Step("与追击队会合", () => _journal.EventDone("event-219"), () => Walk(new Vec2(200, 472)));
            VerifyCheckpoint("piolren-meadows-1-b925efce", "quest-189");
        }

        async Task RunMeadowsRoute()
        {
            const string Camp = "piolren-meadows-1-b925efce";
            const string Mountain = "piolren-rocky-mountain-d5173358";
            if (!_loadedFromSave || _map.Id != Camp || _journal.StatusOf("quest-189") != QuestStatus.Active)
                throw new InvalidOperationException("需要在比奥利安草原接到侦察任务后的存档");
            await Gate(Mountain);
            await Step("从石山侦察圣女的位置", () => _journal.EventDone("event-220"), () => Walk(new Vec2(280, 696)));
            // 侦察结束时站在草原二北侧的出口。这片高地只能原路折返石山。
            await Step("离开石山出口", () => ControlPosition.Y >= 32, () => Walk(new Vec2(520, 40)));
            await Gate(Mountain);
            await Gate(Camp);
            await Talk("story-tindalrose-3aed1899", "quest-190");
            await Step("向丁达罗斯报告", () => _journal.EventDone("event-221"));
            await Gate("piolren-meadows-2-3af4c9e5");
            await Step("击退卡娜召唤的精灵", () => _journal.EventDone("event-222"), () => Walk(new Vec2(376, 424)));
            await Step("绕过巨石", () => _journal.EventDone("event-223"));
            await Gate("piolren-meadows-3-c38ac6b1");
            await Gate("piolren-meadows-4-391c0785");
            await Step("击败越狱犯", () => _journal.EventDone("event-224"), () => Walk(new Vec2(296, 504)));
            await Step("继续追击圣女", () => _journal.EventDone("event-225"));
            await Gate("piolren-meadows-5-0f858895");
            await Gate("maze-of-death-1-516dea72");
            await Step("陷入蝎群", () => _journal.EventDone("event-226"), () => Walk(new Vec2(104, 24)));
            await Hunt("击败十只艾伦尼猛毒蝎子", "quest-196", "enemy-arnen-s-poisonous-scorpion-1");
            await Step("打开迷宫栅栏", () => _journal.EventDone("event-424"));
            await Gate("maze-of-death-3-9ec0d0d0");
            await Gate("maze-of-death-4-d1ddaa6a");
            await Step("击败召唤的牛头怪", () => _journal.EventDone("event-227"), () => Walk(new Vec2(120, 280)));
            await Step("解除迷宫出口的封锁", () => _journal.EventDone("event-228"));
            await Gate("piolren-meadows-6-24b3a457");
            await Step("接受收集解毒剂材料的任务", () => _journal.EventDone("event-229"), () => Walk(new Vec2(216, 536)));
            VerifyCheckpoint("piolren-meadows-6-24b3a457", "quest-197");
        }

        async Task RunAntidoteRoute()
        {
            const string Camp = "piolren-meadows-6-24b3a457";
            if (!_loadedFromSave || _map.Id != Camp || _journal.StatusOf("quest-197") != QuestStatus.Active)
                throw new InvalidOperationException("需要在比奥利安草原六接到解毒剂材料任务后的存档");
            await Gate("takal-woods-51810b26");
            await Collect("小勾儿茶之根", "supplejack-roots", 5);
            await Gather("蓝色树丛蜘蛛的毒牙", "enemy-blue-bushspider-1", "blue-bushspider-s-fangs", 10);
            await Talk("well-dc439825", "quest-198");
            await Gate(Camp);
            await Talk("story-chasers-medic-2d56c4c6", "quest-197");
            await Step("交付解毒剂材料", () => _journal.EventDone("event-230"));
            await Gate("piolren-underground-cave-1-c52909b2");
            await Gate("piolren-underground-cave-2-39c07842");
            await Gate("piolren-meadows-7-4c61d9fe");
            await Step("击败沙暴队", () => _journal.EventDone("event-231"), () => Walk(new Vec2(472, 408)));
            await Step("追击圣女到卢安克悬崖", () => _journal.EventDone("event-232"));
            await Step("击败悬崖的狼人和炮龟", () => _journal.EventDone("event-233"), () => Walk(new Vec2(280, 24)));
            await Step("寻找昏迷的士兵", () => _journal.EventDone("event-234"));
            await Talk("story-fainted-arnen-soldier-9c962b05", "quest-203");
            await Step("获得烽火台的线索", () => _journal.EventDone("event-235"));
            VerifyCheckpoint("ronarck-cliffs-4f1b6c32", "quest-204");
        }

        async Task RunBeaconRoute()
        {
            const string Cliffs = "ronarck-cliffs-4f1b6c32";
            const string CanyonOne = "ronarck-canyon-1-ae9578a7";
            const string CanyonTwo = "ronarck-canyon-2-8b7ae7cb";
            const string First = "beacon-hill-floor-1-7f80ae24";
            const string Second = "beacon-hill-floor-2-62359518";
            const string Third = "beacon-hill-floor-3-d41d0a7d";
            if (!_loadedFromSave || _map.Id != Cliffs || _journal.StatusOf("quest-204") != QuestStatus.Active)
                throw new InvalidOperationException("需要在卢安克悬崖接到前往烽火台任务后的存档");
            await Gate(CanyonOne);
            await Gate(CanyonTwo);
            await Gate(First);
            await Step("寻找太阳之水晶", () => _journal.EventDone("event-236"), () => Walk(new Vec2(280, 616)));
            await Gate(Second);
            await Gate(Third);
            await Step("击败烽火台守卫", () => _journal.EventDone("event-237"), () => Walk(new Vec2(296, 312)));
            await Step("取得太阳之水晶", () => _journal.EventDone("event-238"));
            await Gate("beacon-hill-rooftop-bdd50817");
            await Talk("torch-427", "quest-205");
            await Step("点燃烽火台", () => _journal.EventDone("event-239"));
            await Gate(Third);
            await Gate(Second);
            await Gate(First);
            await Gate(CanyonTwo);
            await Gate(CanyonOne);
            await Gate(Cliffs);
            await Talk("story-chasers-adjutant-c69e578f", "quest-207");
            await Step("与追击队副官会合", () => _journal.EventDone("event-240"));
            await Gate("piolren-meadows-7-4c61d9fe");
            await Gate("piolren-meadows-8-15074cb1");
            await Gate("piolren-meadows-9-8fb6c766");
            await Gate("eldorn-gateway-ccbaaf87");
            await Step("追至艾多伦关口", () => _journal.EventDone("event-241"), () => Walk(new Vec2(328, 408)));
            VerifyCheckpoint("eldorn-gateway-ccbaaf87", "quest-209");
        }

        async Task RunReunionRoute()
        {
            if (!_loadedFromSave || _map.Id != "eldorn-gateway-ccbaaf87" ||
                _journal.StatusOf("quest-209") != QuestStatus.Active)
                throw new InvalidOperationException("需要通过艾多伦关口并接到再会任务后的存档");
            await Gate("eldorn-forest-1-2ed30fcf");
            await Gate("eldorn-forest-2-88398fe9");
            await Gate("eldorn-forest-3-6672bfd8");
            await Step("追上圣女与护卫骑士", () => _journal.EventDone("event-242"), () => Walk(new Vec2(72, 264)));
            await Step("击退丁达罗斯与追击队", () => _journal.EventDone("event-264"));
            await Step("进入灵界", () => _journal.EventDone("event-198"));
            VerifyCheckpoint("eternal-world-1-0d80e2c5", "quest-175");
        }

        async Task RunSpiritRoute()
        {
            if (!_loadedFromSave || _map.Id != "eternal-world-1-0d80e2c5" ||
                _journal.StatusOf("quest-175") != QuestStatus.Active)
                throw new InvalidOperationException("需要进入灵界并接到收集肉身碎片任务后的存档");
            await Gather("肉身的碎片", "enemy-evil-creatures-1", "flesh-fragment", 12);
            await Talk("bowl-of-flesh-8437464e", "quest-175");
            await Step("填满肉体之容器", () => _journal.EventDone("event-199"));
            await Step("进入灵界二", () => _journal.EventDone("event-200"), () => Walk(new Vec2(120, 24)));
            await Gather("灵魂碎片", "enemy-sin-carrier-1", "soul-fragment", 4);
            await Talk("bowl-of-soul-63903c00", "quest-176");
            await Step("填满灵魂之容器", () => _journal.EventDone("event-201"));
            await Gate("eternal-world-3-a8c872e8");
            await Step("击败掌管因果的守护灵", () => _journal.EventDone("event-202"), () => Walk(new Vec2(312, 360)));
            await Step("返回艾多伦丛林", () => _journal.EventDone("event-203"));
            VerifyCheckpoint("eldorn-forest-4-280f2bf7", "quest-179");
            if (_journal.StatusOf("quest-178") != QuestStatus.Ready ||
                _journal.StatusOf("quest-473") != QuestStatus.Active)
                throw new InvalidOperationException("离开灵界后守护灵目标或罗尼恩丛林的隐藏任务状态有误");
        }

        async Task RunRinoenRoute()
        {
            const string Forest = "eldorn-forest-4-280f2bf7";
            const string Clearing = "eldorn-forest-clearings-9c7ba488";
            if (!_loadedFromSave || _map.Id != Forest || _journal.StatusOf("quest-179") != QuestStatus.Active)
                throw new InvalidOperationException("需要返回艾多伦丛林并接到小精灵与项链任务后的存档");
            await Gate(Clearing);
            await Step("击退黑帽盗贼团", () => _journal.EventDone("event-206"), () => Walk(new Vec2(232, 376)));
            await Step("接受小精灵的委托", () => _journal.EventDone("event-207"));
            await Gate(Forest);
            await Collect("野草莓", "raspberries", 10);
            await Gate(Clearing);
            await Talk("story-yirien-27c6ae81", "quest-183");
            await Step("送给小精灵野草莓", () => _journal.EventDone("event-208"));
            await Gate(Forest);
            await Gate("eldorn-forest-5-952a3f2b");
            await Gate("west-rinoen-4886d4f6");
            await Step("进入罗尼恩村", () => _journal.EventDone("event-209"), () => Walk(new Vec2(632, 152)));
            await Gate("rinoen-mayor-s-house-31c42422");
            await Talk("rinoen-village-mayor-6e9c7cb7", "quest-185");
            await Step("向村长打听圣女的去向", () => _journal.EventDone("event-210"));
            await Talk("village-woman-828eb08e", "quest-186");
            await Step("接下寻找补给品的委托", () => _journal.EventDone("event-211"));
            VerifyCheckpoint("rinoen-village-07e6707c", "quest-187");
        }

        async Task RunBlackhoodRoute()
        {
            const string Hideout = "blackhoods-hideout-86afa206";
            const string Dormitory = "blackhoods-stronghold-1-734bd36d";
            if (!_loadedFromSave || _map.Id != "rinoen-village-07e6707c" ||
                _journal.StatusOf("quest-187") != QuestStatus.Active || _journal.StatusOf("quest-473") != QuestStatus.Active)
                throw new InvalidOperationException("需要已接到寻找补给品任务且德普尼恩道路尚未开放的存档");
            await Gate("rinoen-forest-4e3bc80a");
            await Step("确认德普尼恩方向仍有路障", () => _journal.EventDone("event-262"),
                () => Walk(new Vec2(568, 408)));
            await Step("进入黑帽盗贼团根据地", () => _journal.EventDone("event-212"), () => Walk(new Vec2(520, 24)));
            await Hunt("击败十名黑帽盗贼", "quest-188", "enemy-blackhood-thieves-2");
            await Step("调查仓库钥匙", () => _journal.EventDone("event-213"));
            await Gate(Dormitory);
            await Gate("blackhoods-stronghold-2-4dc049d1");
            await Interact("switch-6d46d3c1", () => _journal.EventDone("event-243"));
            await Interact("switch-006515f8", () => _journal.EventDone("event-244"));
            await Step("打开宿舍铁门", () => _journal.EventDone("event-245"));
            await Gate("blackhoods-boss-room-2b6ae48c");
            await Step("击败黑帽盗贼团头领", () => _journal.EventDone("event-214"), () => Walk(new Vec2(216, 328)));
            await Step("取得仓库钥匙", () => _journal.EventDone("event-215"));
            await Gate(Dormitory);
            await Gate(Hideout);
            await Talk("barricade-a1eb664e", "quest-467");
            await Step("打开黑帽盗贼团仓库", () => _journal.EventDone("event-247"));
            await Gate("blackhoods-storage-0bf7e1a1");
            await Talk("supplies-46445ec0", "quest-468");
            await Step("收回补给品", () => _journal.EventDone("event-216"));
            VerifyCheckpoint("blackhoods-storage-0bf7e1a1", "quest-212", QuestStatus.Ready);
        }

        async Task RunDeponinRoute()
        {
            const string Village = "deponin-village-7e425d51";
            const string Apothecary = "deponin-s-herbhouse-b551b38c";
            const string Mabel = "herbal-pharmicist-mabel-10b5f0ef";
            if (!_loadedFromSave || _map.Id != "blackhoods-storage-0bf7e1a1" ||
                _journal.StatusOf("quest-212") != QuestStatus.Ready || _journal.StatusOf("quest-473") != QuestStatus.Active)
                throw new InvalidOperationException("需要在黑帽盗贼团仓库取回补给品后的存档");
            await Gate("blackhoods-hideout-86afa206");
            await Gate("rinoen-forest-4e3bc80a");
            await Gate("rinoen-village-07e6707c");
            await Talk("captain-of-arnen-chasers-c9df1bc7", "quest-212");
            await Step("交还补给品", () => _journal.EventDone("event-217"));
            await Gate("rinoen-safehouse-109e5fcb");
            await Talk("story-eara-e221699c", "quest-213");
            await Step("领取鑫迪的处方", () => _journal.EventDone("event-218"));
            if (_journal.StatusOf("quest-473") != QuestStatus.Completed || _bag.Count("prescription") < 1)
                throw new InvalidOperationException("与圣女会面后未解除路障或未拿到处方");
            await Gate("rinoen-village-07e6707c");
            await Gate("rinoen-forest-4e3bc80a");
            await Gate("western-deponin-9159ab84");
            await Gate(Village);
            await Gate(Apothecary);
            await Talk(Mabel, "quest-214");
            await Talk(Mabel, "quest-215", QuestStatus.Active);
            await Gate(Village);
            await Gate("southern-deponin-2c09661f");
            await Gather("沼泽植物之根", "enemy-swamp-plants-1", "swamp-plant-roots", 7);
            await Gather("沼泽蛇之毒", "enemy-swamp-snakes-1", "swamp-snake-s-poison", 7);
            await Gather("潮湿粘液怪之果冻", "enemy-damp-slime-1", "damp-slime-jelly", 7);
            await Gate(Village);
            await Gate(Apothecary);
            await Talk(Mabel, "quest-215");
            await Talk(Mabel, "quest-216", QuestStatus.Active);
            VerifyCheckpoint(Apothecary, "quest-216");
        }

        async Task RunOogleRoute()
        {
            const string Apothecary = "deponin-s-herbhouse-b551b38c";
            const string Village = "deponin-village-7e425d51";
            const string Entrance = "oogle-habitat-1-f4a8baa3";
            if (!_loadedFromSave || _map.Id != Apothecary || _journal.StatusOf("quest-216") != QuestStatus.Active ||
                _journal.StatusOf("quest-384") != QuestStatus.Active)
                throw new InvalidOperationException("需要药剂师委托取得眼球怪女王魔力袋后的存档");
            await Gate(Village);
            await Gate("southern-deponin-2c09661f");
            await Gate(Entrance);
            await Gate("oogle-habitat-2-92d8a154");
            await Gate("oogle-habitat-3-85b56ac1");
            await Interact("trigger-0d07cb12", () => _journal.EventDone("event-249"));
            await Interact("switch-e4c96085", () => _journal.EventDone("event-250"));
            await Interact("switch-4771fd96", () => _journal.EventDone("event-251"));
            await Hunt("击败眼球怪近卫兵", "quest-217", "enemy-oogle-guardsman-1");
            await Step("用近卫兵的眼睛移开巨石", () => _journal.EventDone("event-252"));
            await Gate("oogle-queen-s-room-e76e8b18");
            await Step("击败眼球怪女王", () => _journal.EventDone("event-253"), () => Walk(new Vec2(280, 376)));
            await Step("取得女王的魔力袋", () => _journal.EventDone("event-254"));
            await Gate(Entrance);
            await Step("离开眼球怪栖息地", () => _journal.EventDone("event-255"), () => Walk(new Vec2(24, 424)));
            await Gate(Village);
            await Gate(Apothecary);
            await Talk("herbal-pharmicist-mabel-10b5f0ef", "quest-216");
            await Step("取得鑫迪的治疗药", () => _journal.EventDone("event-451"));
            if (_bag.Count("shin-s-healing-potion") < 1)
                throw new InvalidOperationException("药剂师未交付鑫迪的治疗药");
            VerifyCheckpoint(Apothecary, "quest-219", QuestStatus.Ready);
        }

        async Task RunCrossingRoute()
        {
            if (!_loadedFromSave || _map.Id != "deponin-s-herbhouse-b551b38c" ||
                _journal.StatusOf("quest-219") != QuestStatus.Ready || _bag.Count("shin-s-healing-potion") < 1)
                throw new InvalidOperationException("需要在德普尼恩药店取得鑫迪治疗药后的存档");
            await Gate("deponin-village-7e425d51");
            await Gate("western-deponin-9159ab84");
            await Gate("rinoen-forest-4e3bc80a");
            await Gate("rinoen-village-07e6707c");
            await Step("回安全住宅治疗鑫迪", () => _journal.EventDone("event-256"), () => Walk(new Vec2(152, 216)));
            await Talk("shinty", "quest-414");
            // 选择已经准备好出发。鑫迪在侦察队战斗前入队，过关后离队。
            await Step("与鑫迪一同击退侦察队", () => _journal.EventDone("event-260"));
            await Step("穿越至永恒之森入口", () => _journal.EventDone("event-261"));
            if (_party?.Get("story-mercenary-shin") is not null)
                throw new InvalidOperationException("进入永恒之森后鑫迪仍在队中");
            VerifyCheckpoint("eternal-forest-entrance-e878e87b", "quest-221", QuestStatus.Completed);
        }

        async Task RunForestRoute()
        {
            const string Forest = "eternal-forest-1-9dc5139f";
            const string Clearing = "eternal-forest-1-1-bd658e2a";
            const string Sailen = "eternal-forest-1-2-2e9426f3";
            const string Bounds = "eternal-forest-bounds-1-ee91af66";
            const string Tree = "spiritual-tree-fc28bf35";
            if (!_loadedFromSave || _map.Id != "eternal-forest-entrance-e878e87b" ||
                _journal.StatusOf("quest-221") != QuestStatus.Completed || !_journal.EventDone("event-261"))
                throw new InvalidOperationException("需要在鑫迪离队后抵达永恒之森入口的存档");
            await Gate(Forest);
            await Gate(Clearing);
            await Step("发现森林幻影", () => _journal.EventDone("event-267"), () => Walk(new Vec2(24, 376)));
            // 267 的演出落在 1-2，268 的触发区仍在 1-1。沿刚打开的通道绕回。
            if (_map.Id == Sailen && !_journal.EventDone("event-268"))
            {
                await Gate(Forest);
                await Gate(Clearing);
            }
            await Step("遇见塞伊莲", () => _journal.EventDone("event-268"), () => Walk(new Vec2(40, 392)));
            await Gate(Forest);
            await Hunt("击败蜘蛛女王", "quest-235", "enemy-queen-spider-2");
            await Gate(Sailen);
            await Talk("story-sailen-81e5bc90", "quest-235");
            await Step("接下寻找精灵之树的任务", () => _journal.EventDone("event-269"));
            await Gate("eternal-forest-2-a10ecefa");
            await Gate(Bounds);
            await Talk(Tree, "quest-236");
            await Step("接下找回种子的委托", () => _journal.EventDone("event-270"));
            await Gate("eternal-forest-cave-a23ae3ff");
            await Gather("夺回种子", "enemy-large-wing-bat-1", "seeds", 12);
            await Gate(Bounds);
            await Talk(Tree, "quest-237");
            await Step("接受打开第一个结界石的任务", () => _journal.EventDone("event-271"));
            await Gather("收集永恒之结晶", "enemy-vicious-bear-1", "eternal-crystal", 10);
            await Talk("enchanted-stone-9ecf10f5", "quest-238");
            await Step("打开第一个结界石", () => _journal.EventDone("event-272"));
            VerifyCheckpoint(Bounds, "quest-239", QuestStatus.Ready);
        }

        async Task RunDrowRoute()
        {
            const string Forest = "eternal-forest-4-b171b16c";
            const string Wall = "sealed-dungeon-barrier-eaae1bdd";
            const string District = "drow-s-soul-district-1-0a15bce1";
            const string Leader = "drow-leader-412";
            const string Fortress = "drow-fortress-1-b648f447";
            const string Bounds = "eternal-forest-bounds-2-ab6dcdea";
            if (!_loadedFromSave || _map.Id != "eternal-forest-bounds-1-ee91af66" ||
                _journal.StatusOf("quest-239") != QuestStatus.Ready)
                throw new InvalidOperationException("需要打开第一个结界石后的存档");
            await Gate("eternal-forest-3-2956520c");
            await Gate(Forest);
            await Talk(Wall, "quest-239");
            await Step("发现防御墙和暗精灵副官", () => _journal.EventDone("event-273"));
            await Talk("story-drow-adjutant-579de5c2", "quest-240", QuestStatus.Ready);
            await Step("打听暗精灵队长的位置", () => _journal.EventDone("event-274"));
            await Gate(District);
            await Talk(Leader, "quest-240");
            await Step("向队长打听钥匙", () => _journal.EventDone("event-275"));
            await Gate("drow-s-soul-district-2-6eb82a4a");
            await Gather("收集暗精灵的钥匙碎片", "enemy-drow-s-soul-1", "drow-s-key-piece", 4);
            await Gate(District);
            await Talk(Leader, "quest-241");
            await Step("接下打开暗精灵之门的任务", () => _journal.EventDone("event-561"));
            await Talk("barricade-a1eb664e", "quest-474");
            await Step("打开暗精灵之门", () => _journal.EventDone("event-276"));
            await Gate(Fortress);
            await Gate("drow-fortress-2-36d4fdda");
            await Gate("drow-fortress-3-ed91ddeb");
            await Step("击败暗精灵副队长", () => _journal.EventDone("event-277"), () => Walk(new Vec2(200, 344)));
            await Step("破坏黑色灵魂之石", () => _journal.EventDone("event-278"));
            await Gate(Fortress);
            await Gate(District);
            await Talk(Leader, "quest-257");
            await Step("取得暗精灵魔法短剑", () => _journal.EventDone("event-279"));
            await Gate(Forest);
            await Talk(Wall, "quest-258");
            await Step("解除防御墙", () => _journal.EventDone("event-280"));
            await Gate(Bounds);
            await Talk("enchanted-stone-3509eb9a", "quest-481");
            await Step("击退守护结界的眼球怪", () => _journal.EventDone("event-281"));
            await Step("打开第二个结界石", () => _journal.EventDone("event-282"));
            // 第二结界内禁存档，走过刚打开的通道再留档。
            await Gate("eternal-forest-5-b4c4967b");
            VerifyCheckpoint("eternal-forest-5-b4c4967b", "quest-260", QuestStatus.Ready);
        }

        async Task RunFeyRoute()
        {
            const string Forest = "eternal-forest-6-ea15883d";
            const string Leader = "fey-leader-434";
            const string Body = "story-fey-s-body-240d653d";
            if (!_loadedFromSave || _map.Id != "eternal-forest-5-b4c4967b" ||
                _journal.StatusOf("quest-260") != QuestStatus.Ready)
                throw new InvalidOperationException("需要打开第二个结界石后的存档");
            await Gate(Forest);
            await Talk(Leader, "quest-260");
            await Gate("eternal-forest-7-1bc06bd6");
            // 亡灵受重创才会变成可安葬的精灵。每次交互后检查任务计数。
            bool BodyVisible() => _npcs.Any(n => n.ActorId == Body && n.Node.Visible);
            for (var i = 0; i < 8 && _journal.StatusOf("quest-261") == QuestStatus.Active; i++)
            {
                var count = _journal.GoalCount("quest-261", "objective");
                if (!BodyVisible())
                {
                    var enemy = _enemies.Where(e => !e.Dead &&
                            e.EnemyInfo.Id is "enemy-elves-wrath-1" or "enemy-elven-archer-wrath-1")
                        .MinBy(e => e.Position.DistanceTo(_player.Position));
                    await Pursue("平息精灵亡灵", enemy?.EnemyInfo.Id ?? "enemy-elves-wrath-1", BodyVisible);
                }
                await Interact(Body, () => _journal.GoalCount("quest-261", "objective") > count);
            }
            if (_journal.StatusOf("quest-261") != QuestStatus.Ready)
                throw new InvalidOperationException("未完成八次精灵安葬");
            await Gate(Forest);
            await Talk(Leader, "quest-261");
            await Step("获得第三个结界石的线索", () => _journal.EventDone("event-283"));
            await Gate("eternal-forest-bounds-3-422e3aba");
            await Interact("enchanted-stone-418e8345", () => _journal.EventDone("event-284"));
            await Step("击败守护石魔，打开最后的结界", () => _journal.EventDone("event-285"));
            await Gate("eternal-forest-8-94f20a7d");
            await Step("离开永恒之森", () => _journal.EventDone("event-286"), () => Walk(new Vec2(520, 24)));
            VerifyCheckpoint("snowfield-1-2c795118", "quest-265");
        }

        async Task RunCrossroadsRoute()
        {
            const string First = "snowfield-1-2c795118";
            const string Junction = "snowfield-crossroad-fde2eab2";
            if (!_loadedFromSave || _map.Id != First || _journal.StatusOf("quest-265") != QuestStatus.Active)
                throw new InvalidOperationException("需要离开永恒之森后到达雪原一的存档");
            await Step("抵达雪原二", () => _journal.EventDone("event-287"), () => Walk(new Vec2(24, 312)));
            await Step("穿过驻军前哨", () => _journal.EventDone("event-288"), () => Walk(new Vec2(264, 616)));
            await Step("将圣女安置在雪原洞穴", () => _journal.EventDone("event-289"), () => Walk(new Vec2(520, 168)));
            await Step("引诱追击队", () => _journal.EventDone("event-290"), () => Walk(new Vec2(168, 664)));
            await Step("将追击队引向岔路", () => _journal.EventDone("event-291"), () => Walk(new Vec2(264, 616)));
            await Gate(First);
            await Step("在雪原岔路分散追兵", () => _journal.EventDone("event-292"), () => Walk(new Vec2(360, 24)));
            await Gate("snowfield-east-crossroad-45fcbc15");
            await Step("击退东路追击队", () => _journal.EventDone("event-296"), () => Walk(new Vec2(24, 200)));
            await Gate(Junction);
            await Gate("snowfield-north-crossroad-1ebeeab2");
            await Step("击退北路追击队", () => _journal.EventDone("event-297"), () => Walk(new Vec2(184, 376)));
            await Gate(Junction);
            // 西路清场后 298 结算任务 272。三路都清完时，299 会把主角带回岔路。
            await Step("击退西路追击队", () => _journal.EventDone("event-298"), () =>
            {
                if (_map.Id == Junction) WalkToGate("snowfield-west-crossroad-c7b20634");
                else Walk(new Vec2(376, 184));
            });
            await Step("三路追击队全部败退", () => _journal.EventDone("event-299"));
            VerifyCheckpoint(Junction, "quest-273");
        }

        async Task RunCliffsRoute()
        {
            const string Second = "snowfield-2-669b8e3a";
            if (!_loadedFromSave || _map.Id != "snowfield-crossroad-fde2eab2" ||
                _journal.StatusOf("quest-273") != QuestStatus.Active)
                throw new InvalidOperationException("需要在雪原岔路击退三路追击队后的存档");
            await Gate("snowfield-1-2c795118");
            await Step("潜入追击队驻地", () => _journal.EventDone("event-300"), () => Walk(new Vec2(184, 440)));
            await Collect("爆竹", "firecracker", 5);
            await Pursue("收集火药", "enemy-chasers-soldier-1",
                () => _bag.Count("powder") >= 10 || _journal.EventDone("event-301"), "powder");
            await Step("备齐爆破物品", () => _journal.EventDone("event-301"));
            await Gate(Second);
            await Step("在雪原山丘安装火药", () => _journal.EventDone("event-302"), () => Walk(new Vec2(344, 24)));
            await Gate(Second);
            await Step("回雪原洞穴接圣女", () => _journal.EventDone("event-303"), () => Walk(new Vec2(520, 168)));
            await Gate(Second);
            await Gate("snowfield-3-62da5337");
            await Gate("snowfield-4-70e9d02f");
            await Step("击退悬崖的六名追兵", () => _journal.EventDone("event-335"), () => Walk(new Vec2(120, 280)));
            await Step("迎战亚历山大并抵达雪之精灵部落", () => _journal.EventDone("event-337"));
            if (_journal.StatusOf("quest-265") != QuestStatus.Completed)
                throw new InvalidOperationException("击退亚历山大后未完成前往雪之精灵部落的任务");
            VerifyCheckpoint("snow-fey-village-b6acd59c", "quest-298");
        }

        async Task RunClinicRoute()
        {
            if (!_loadedFromSave || _map.Id != "snow-fey-village-b6acd59c" ||
                !_journal.EventDone("event-337") || _journal.StatusOf("quest-298") != QuestStatus.Active)
                throw new InvalidOperationException("需要击退亚历山大并接到任务 298 的存档");
            await Step("前往诊疗室求助", () => _journal.EventDone("event-265"), () => Walk(new Vec2(312, 200)));
            VerifyCheckpoint("cure-room-f01a2e90", "quest-243");
            if (_journal.StatusOf("quest-298") != QuestStatus.Completed)
                throw new InvalidOperationException("抵达诊疗室后任务 298 未结算");
        }

        async Task RunHealerRoute()
        {
            const string Clinic = "cure-room-f01a2e90";
            const string House = "healer-s-house-d95340da";
            const string Village = "snow-fey-village-b6acd59c";
            const string First = "white-valley-1-d6c55108";
            const string Second = "white-valley-2-4d816430";
            if (!_loadedFromSave || _map.Id != Clinic || _journal.StatusOf("quest-243") != QuestStatus.Active)
                throw new InvalidOperationException("需要在雪之精灵部落诊疗室接到应急治疗任务后的存档");
            await Gate(House);
            await Gate(Village);
            await Gate(First);
            await Gather("透明粘液怪之结晶", "enemy-invisible-wing-slime-1", "invisible-wingslime-crystal", 10);
            await Gate(Second);
            await Gather("万年雪毒蛇的牙齿", "enemy-snowy-snake-1", "snowy-snakefangs", 5);
            await Gate(First);
            await Gate(Village);
            await Gate(House);
            await Gate(Clinic);
            await Talk("story-healer-0ea2b701", "quest-243");
            await Step("从治愈师处打听仙人的下落", () => _journal.EventDone("event-304"));
            await Gate(House);
            await Gate(Village);
            await Gate(First);
            await Gate(Second);
            await Step("前往莲花池寻找仙人", () => _journal.EventDone("event-305"), () => Walk(new Vec2(776, 200)));
            await Talk("carp-sage-7311190b", "quest-244");
            await Step("接受收集蜜汁的委托", () => _journal.EventDone("event-306"));
            VerifyCheckpoint("sage-s-house-e9fc38c1", "quest-245");
        }

        async Task RunSageRoute()
        {
            const string House = "sage-s-house-e9fc38c1";
            const string Valley = "white-valley-2-4d816430";
            const string Sage = "carp-sage-7311190b";
            if (!_loadedFromSave || _map.Id != House || _journal.StatusOf("quest-245") != QuestStatus.Active)
                throw new InvalidOperationException("需要在仙人的居所接到收集蜜汁任务后的存档");
            await Gate(Valley);
            await Gather("冰雪马蜂的蜜汁", "enemy-blizzard-wasphive-1", "blizzard-wasp-s-honey", 5);
            await Gate(House);
            await Talk(Sage, "quest-245");
            await Step("接受收集冰元素结晶的委托", () => _journal.EventDone("event-307"));
            await Gate(Valley);
            await Gate("ice-fortress-cde704d5");
            await Gather("冰元素结晶", "enemy-ice-elementals-1", "ice-elemental-crystal", 10);
            await Gate(Valley);
            await Gate(House);
            await Talk(Sage, "quest-246");
            await Step("打听制粉业者的下落", () => _journal.EventDone("event-308"));
            await Gate(Valley);
            await Gate("northern-winds-forest-9e4c10fe");
            await Gate("miller-s-house-92326c07");
            await Talk("goblin-miller-a1aeb5aa", "quest-247");
            await Step("接受捕捉锯齿老鼠的委托", () => _journal.EventDone("event-309"));
            VerifyCheckpoint("miller-s-house-92326c07", "quest-248");
        }

        async Task RunMillerRoute()
        {
            const string House = "miller-s-house-92326c07";
            const string Miller = "goblin-miller-a1aeb5aa";
            const string Forest = "northern-winds-forest-9e4c10fe";
            const string Marsh = "eternal-winter-swamps-40e6e0d1";
            const string Rat = "story-jagged-teeth-rats-2a4711e7";
            const string Valley = "white-valley-2-4d816430";
            if (!_loadedFromSave || _map.Id != House || _journal.StatusOf("quest-248") != QuestStatus.Active)
                throw new InvalidOperationException("需要在制粉业者之家接到捕鼠任务后的存档");
            await Gate(Forest);
            await Gate(Marsh);
            // 湿地仅有六处老鼠出现点。打到虚弱后逐只交互捕捉，中途重新进图补足七只。
            for (var i = _journal.GoalCount("quest-248", "objective"); i < 7; i++)
            {
                if (i == 4)
                {
                    await Gate(Forest);
                    // 先走离落点，等过图防连跳解除，再从同一出口返回。
                    await Step("离开湿地出口", () => ControlPosition.X < 616, () => Walk(new Vec2(600, 296)));
                    await Gate(Marsh);
                }
                await Pursue($"捕捉第{i + 1}只锯齿老鼠", "enemy-jagged-teeth-rats-1",
                    () => _npcs.Any(n => n.ActorId == Rat && n.Node.Visible));
                await Interact(Rat, () => _journal.GoalCount("quest-248", "objective") > i);
            }
            await Gate(Forest);
            await Gate(House);
            await Talk(Miller, "quest-248");
            await Step("打开通往清霜平原的道路", () => _journal.EventDone("event-310"));
            await Gate("clear-frost-plains-bda4aeea");
            await Collect("麦", "wheat", 12);
            await Gate(Forest);
            await Gate(House);
            await Talk(Miller, "quest-249");
            await Step("取回精制的麦粉", () => _journal.EventDone("event-475"));
            await Gate(Forest);
            await Gate(Valley);
            await Gate("sage-s-house-e9fc38c1");
            await Talk("carp-sage-7311190b", "quest-250");
            await Step("取得特制的鲤鱼饼", () => _journal.EventDone("event-311"));
            if (_bag.Count("special-fishcake") < 1)
                throw new InvalidOperationException("仙人没有交付特制的鲤鱼饼");
            VerifyCheckpoint(Valley, "quest-251");
        }

        async Task RunPurificationRoute()
        {
            const string Valley = "white-valley-1-d6c55108";
            const string First = "purification-cave-1-9fd1733b";
            const string Second = "purification-cave-2-464c743f";
            if (!_loadedFromSave || _map.Id != "white-valley-2-4d816430" ||
                _journal.StatusOf("quest-251") != QuestStatus.Active || _bag.Count("special-fishcake") < 1)
                throw new InvalidOperationException("需要取得鲤鱼饼并返回白色山谷二的存档");
            await Gate(Valley);
            await Gate(First);
            await Gate(Second);
            await Gate("purification-cave-3-f9fbfeae");
            await Step("用鲤鱼饼引开牛头怪", () => _journal.EventDone("event-312"), () => Walk(new Vec2(232, 376)));
            await Talk("well-dc439825", "quest-252");
            await Step("取得净化之泉水", () => _journal.EventDone("event-313"));
            await Gate(Second);
            await Gate(First);
            await Gate(Valley);
            await Gate("snow-fey-village-b6acd59c");
            await Gate("healer-s-house-d95340da");
            await Gate("cure-room-f01a2e90");
            await Talk("story-healer-0ea2b701", "quest-253");
            await Step("唤醒圣女并接受长老的帮助", () => _journal.EventDone("event-314"));
            await Step("离开诊疗室", () => _journal.EventDone("event-315"), () => Walk(new Vec2(264, 168)));
            await Step("前往万年雪丛林", () => _journal.EventDone("event-316"), () => Walk(new Vec2(424, 24)));
            await Step("发现熊的尸体", () => _journal.EventDone("event-339"), () => Walk(new Vec2(104, 24)));
            await Talk("bear-s-body-403c5c60", "quest-305");
            await Step("寻找猎手的踪迹", () => _journal.EventDone("event-340"));
            await Gate("eternal-snowy-forest-3-d519c1d9");
            await Talk("story-hunter-a227ec65", "quest-306");
            await Step("随猎手回家取暖", () => _journal.EventDone("event-341"));
            VerifyCheckpoint("hunter-s-house-41096fbb", "quest-307");
        }

        async Task RunHunterRoute()
        {
            const string House = "hunter-s-house-41096fbb";
            const string Hunter = "story-hunter-a227ec65";
            const string Forest = "eternal-snowy-forest-3-d519c1d9";
            const string Mist = "mist-forest-1-897898be";
            const string Village = "mist-village-1b503cf0";
            const string Claude = "claude-e6e221a8";
            if (!_loadedFromSave || _map.Id != House || _journal.StatusOf("quest-307") != QuestStatus.Active)
                throw new InvalidOperationException("需要在猎手之家接到取暖和制衣委托后的存档");
            await Gate(Forest);
            await Gather("收集狼皮", "enemy-snowfield-wolf-1", "wolfskin", 10);
            await Gather("收集火之结晶", "enemy-ghostfire-1", "fire-crystal", 10);
            await Gate(House);
            await Talk(Hunter, "quest-307");
            await Step("随猎手前往修桥", () => _journal.EventDone("event-342"));
            // 两张丛林图都会刷新木材，峡谷内没有木材生成点。
            await Collect("修桥用的木材", "thick-wood", 10);
            await Gate("eternal-snowy-forest-2-b7e43e5f");
            await Gate("eternal-snowy-valley-f39c6607");
            await Talk(Hunter, "quest-317");
            await Step("修复峡谷断桥", () => _journal.EventDone("event-343"));
            await Gate("eternal-snowy-forest-4-6952252e");
            await Gate("eternal-snowy-forest-5-295d94f6");
            await Step("接受女人的项链", () => _journal.EventDone("event-344"), () => Walk(new Vec2(24, 152)));
            await Gate(Mist);
            await Step("进入浓雾村庄", () => _journal.EventDone("event-345"), () => Walk(new Vec2(296, 24)));
            await Talk(Claude, "quest-320");
            await Step("打听村庄的封印", () => _journal.EventDone("event-346"));
            await Gate(Mist);
            await Step("尝试原路返回", () => _journal.EventDone("event-347"), () => Walk(new Vec2(616, 552)));
            await Gate(Mist);
            await Gate("forest-graveyard-5c61d015");
            await Talk("ivan-451", "quest-322");
            await Step("离开坟场", () => _journal.EventDone("event-348"));
            await Gate(Village);
            await Talk(Claude, "quest-323");
            await Gate("mist-village-clearings-c1defcd5");
            await Talk("dominique-850ecc9b", "quest-324");
            await Step("取得第一枚封印石和东部洞穴钥匙", () => _journal.EventDone("event-350"));
            VerifyCheckpoint("mist-village-clearings-c1defcd5", "quest-325");
        }

        async Task RunEastSealRoute()
        {
            const string Village = "mist-village-1b503cf0";
            const string Woods = "mist-forest-2-3df7a201";
            const string Entrance = "sealed-dungeon-1-1-78024c9d";
            const string Clinic = "mist-village-healing-center-dcf13e21";
            if (!_loadedFromSave || _map.Id != "mist-village-clearings-c1defcd5" ||
                _journal.StatusOf("quest-325") != QuestStatus.Active || _bag.Count("sealed-dungeon-key-1") < 1)
                throw new InvalidOperationException("需要从多米尼克处取得东部洞穴钥匙后的存档");
            await Gate(Village);
            await Gate(Woods);
            await Gate(Entrance);
            await Interact("barricade-a1eb664e", () => _journal.EventDone("event-351"));
            await Gate("sealed-dungeon-1-2-c824bb14");
            await Step("进入东部洞穴机关室", () => _journal.EventDone("event-406"), () => Walk(new Vec2(88, 168)));
            await Interact("trigger-0d07cb12", () => _journal.EventDone("event-403"));
            await Interact("switch-e4c96085", () => _journal.EventDone("event-404"));
            await Interact("switch-4771fd96", () => _journal.EventDone("event-405"));
            await Gate("sealed-dungeon-1-3-3275afd4");
            await Interact("sealed-altar-5a136b94", () => _journal.EventDone("event-373"));
            // 祭坛把守护者放在当前地图上，战斗由任务击杀计数结算。
            await Hunt("击败精灵封印守护者", "quest-326", "enemy-elf-seal-protector-1");
            await Step("取得第二枚封印石", () => _journal.EventDone("event-374"));
            await Gate(Entrance);
            await Gate(Woods);
            await Gate(Village);
            await Gate(Clinic);
            await Talk("healer-franz-478", "quest-327");
            await Step("把多米尼克送到医生处", () => _journal.EventDone("event-375"));
            VerifyCheckpoint(Clinic, "quest-328");
        }

        async Task RunNorthSealRoute()
        {
            const string Village = "mist-village-1b503cf0";
            const string Entrance = "sealed-dungeon-2-1-d239bb43";
            if (!_loadedFromSave || _map.Id != "mist-village-healing-center-dcf13e21" ||
                _journal.StatusOf("quest-328") != QuestStatus.Active || _bag.Count("sealed-dungeon-key-2") < 1)
                throw new InvalidOperationException("需要在医生处取得北部洞穴钥匙后的存档");
            await Gate(Village);
            await Gate("mist-forest-3-371a9766");
            await Gate(Entrance);
            await Interact("barricade-4ae2c96a", () => _journal.EventDone("event-376"));
            await Gate("sealed-dungeon-2-2-db892f3d");
            await Gate("sealed-dungeon-2-3-cdbbbb1d");
            // 祭坛本体占据不可行走的地格，站到正前方触发靠近事件。
            await Step("调查北部洞穴祭坛", () => _journal.EventDone("event-377"), () => Walk(new Vec2(184, 184)));
            await Gate(Entrance);
            await Step("带着撕碎的纸条离开洞穴", () => _journal.EventDone("event-378"), () => Walk(new Vec2(312, 616)));
            await Gate(Village);
            await Step("夜间潜入村长之家", () => _journal.EventDone("event-379"), () => Walk(new Vec2(472, 184)));
            await Talk("bookshelf-1963f09b", "quest-330");
            await Step("找到通往地下室的暗门", () => _journal.EventDone("event-380"));
            VerifyCheckpoint("mayor-s-house-7dcaf242", "quest-331");
        }

        async Task RunBasementRoute()
        {
            const string House = "mayor-s-house-7dcaf242";
            const string Basement = "mayor-s-house-basement-1-474a8755";
            if (!_loadedFromSave || _map.Id != House || _journal.StatusOf("quest-331") != QuestStatus.Active)
                throw new InvalidOperationException("需要在村长之家找到地下室暗门后的存档");

            // 走近雕像或祭坛就会弹出选项。对话显示时 CanControl 为 false，所以在 Step 等待期间按按钮。
            async Task AnswerPuzzle(string actor, string quest)
            {
                var auto = _choice.AutoPick;
                _choice.AutoPick = false;
                try
                {
                    await Interact(actor, () => _journal.StatusOf(quest) == QuestStatus.Completed);
                }
                finally
                {
                    _choice.AutoPick = auto;
                }
            }

            await Gate(Basement);
            await Gate("mayor-s-house-basement-2-6c2f1a8c");
            await Step("查看地下室的雕像", () => _journal.EventDone("event-590"), () => Walk(new Vec2(392, 456)));
            await AnswerPuzzle("polar-bear-statue-c47c59b2", "quest-367");
            await AnswerPuzzle("black-bear-statue-fc3b28a8", "quest-368");
            await AnswerPuzzle("brown-bear-statue-cd37cbc0", "quest-369");
            await AnswerPuzzle("red-bear-statue-f9a0d0af", "quest-370");
            await Step("打开地下室第三层入口", () => _journal.EventDone("event-430"));
            await Gate("mayor-s-house-basement-3-b330d29e");
            await Step("击退艾尔凡的召唤兽", () => _journal.EventDone("event-381"), () => Walk(new Vec2(184, 328)));
            await Step("取得第三枚封印石", () => _journal.EventDone("event-382"));
            await Gate(Basement);
            await Gate(House);
            await Step("离开村长之家", () => _journal.EventDone("event-383"), () => Walk(new Vec2(104, 408)));
            await Step("向法兰兹打听多米尼克", () => _journal.EventDone("event-384"), () => Walk(new Vec2(584, 504)));
            await Gate("mist-village-1b503cf0");
            await Gate("mist-village-clearings-c1defcd5");
            await Talk("rummy-5ae20bb9", "quest-335");
            await Step("得知旧宅的位置", () => _journal.EventDone("event-407"));
            await Gate("mist-village-deserted-house-1-bd53f732");
            await Gate("mist-village-deserted-house-2-cfd8b6d3");
            await Step("查看旧宅的祭坛", () => _journal.EventDone("event-591"), () => Walk(new Vec2(392, 440)));
            await AnswerPuzzle("sealed-altar-40c37439", "quest-484");
            await AnswerPuzzle("sealed-altar-d775d77f", "quest-485");
            await AnswerPuzzle("sealed-altar-b6f9cbc1", "quest-486");
            await AnswerPuzzle("sealed-altar-4bc5d7a9", "quest-487");
            await Step("打开旧宅第三层入口", () => _journal.EventDone("event-577"));
            await Step("找到多米尼克的日志和第三把钥匙", () => _journal.EventDone("event-385"), () => Walk(new Vec2(392, 24)));
            VerifyCheckpoint("mist-village-deserted-house-3-cb62c9f2", "quest-337");
        }

        async Task RunGraveyardRoute()
        {
            const string Village = "mist-village-1b503cf0";
            const string Woods = "mist-forest-4-5479c20f";
            const string Entrance = "sealed-dungeon-3-1-91c5d116";
            const string Maze = "sealed-dungeon-3-2-c961dc79";
            if (!_loadedFromSave || _map.Id != "mist-village-deserted-house-3-cb62c9f2" ||
                _journal.StatusOf("quest-337") != QuestStatus.Active || _bag.Count("sealed-dungeon-key-3") < 1)
                throw new InvalidOperationException("需要在旧宅取得第三把封印地下城钥匙后的存档");
            await Gate("mist-village-deserted-house-2-cfd8b6d3");
            await Gate("mist-village-deserted-house-1-bd53f732");
            await Gate("mist-village-clearings-c1defcd5");
            await Gate(Village);
            await Gate(Woods);
            await Gate(Entrance);
            await Gate(Maze);
            // 封印地下城3-2的四次传送都在同一张地图，按出口另一侧的落点判断。
            Task Passage(int x, int y, int arrivalX, int arrivalY) =>
                Step($"地下城通道 {x},{y}", () => _map.Id == Maze &&
                    Math.Abs(_position.X - arrivalX) <= 24 && Math.Abs(_position.Y - arrivalY) <= 24,
                    () => Walk(new Vec2(x, y)));
            await Passage(568, 584, 488, 312);
            await Passage(376, 568, 712, 248);
            await Passage(568, 296, 248, 584);
            await Passage(152, 488, 520, 136);
            await Gate("sealed-dungeon-3-3-11ff2101");
            await Step("击败艾尔凡及其手下", () => _journal.EventDone("event-386"), () => Walk(new Vec2(56, 264)));
            await Step("解除栅栏并寻找艾尔凡", () => _journal.EventDone("event-387"));
            await Gate(Entrance);
            await Gate(Woods);
            // 先向东离开洞口，直接向东北走会穿过相邻的第二个入口。
            await Step("绕开地下城入口", () => ControlPosition.X >= 144, () => Walk(new Vec2(152, 472)));
            await Gate(Village);
            await Gate("mist-forest-1-897898be");
            await Step("来到森林深处坟场", () => _journal.EventDone("event-388"), () => Walk(new Vec2(24, 248)));
            await Interact("gravestone-3635b2b6", () => _journal.EventDone("event-389"));
            await Step("穿越至最后的封印之中心", () => _journal.EventDone("event-391"));
            VerifyCheckpoint("final-seal-s-center-93cc4231", "quest-340");
        }

        async Task RunFinalSealRoute()
        {
            const string Center = "final-seal-s-center-93cc4231";
            if (!_loadedFromSave || _map.Id != Center || _journal.StatusOf("quest-340") != QuestStatus.Active)
                throw new InvalidOperationException("需要进入最后的封印之中心后的存档");
            await Gate("sealed-room-east-eeb848fc");
            await Interact("sealed-altar-40c37439", () => _journal.EventDone("event-396"));
            await Gate(Center);
            await Gate("sealed-room-south-52aee6b4");
            await Interact("sealed-altar-d775d77f", () => _journal.EventDone("event-397"));
            await Gate(Center);
            await Gate("sealed-room-west-a0be4dae");
            await Interact("sealed-altar-b6f9cbc1", () => _journal.EventDone("event-398"));
            await Gate(Center);
            await Gate("sealed-room-north-83f01435");
            await Interact("sealed-altar-4bc5d7a9", () => _journal.EventDone("event-399"));
            await Step("解除四方封印", () => _journal.EventDone("event-400"));
            await Gate(Center);
            await Interact("sealed-altar-5a136b94", () => _journal.EventDone("event-401"));
            await Step("抵达古代精灵神殿", () => _journal.EventDone("event-402"));
            if (_journal.StatusOf("quest-340") != QuestStatus.Completed || _journal.StatusOf("quest-345") != QuestStatus.Completed)
                throw new InvalidOperationException("封印守护者战斗未结算");
            VerifyCheckpoint("elven-sanctuary-entrance-36976f1d", "quest-318", QuestStatus.Completed);
        }

        async Task RunRealityRoute()
        {
            const string Hall = "hall-of-reality-bf3cc6de";
            const string Mechanism = "engine-room-of-reality-a06620c7";
            const string Ivan = "story-ivan-8dc12928";
            if (!_loadedFromSave || _map.Id != "elven-sanctuary-entrance-36976f1d" ||
                _journal.StatusOf("quest-318") != QuestStatus.Completed || !_journal.EventDone("event-402"))
                throw new InvalidOperationException("需要抵达古代精灵神殿入口后的存档");
            await Gate(Hall);
            await Step("调查现世之关大厅", () => _journal.EventDone("event-320"), () => Walk(new Vec2(312, 152)));
            await Gate(Mechanism);
            await Interact("trigger-cb2455aa", () => _journal.EventDone("event-321"));
            await Pursue("击败七尊古代精灵蜡像", "enemy-elven-figure-1",
                () => _journal.GoalCount("quest-285", "objective") >= 7);
            await Hunt("击败七只眼球怪标本", "quest-285", "enemy-moving-oogle-doll-1");
            await Talk(Ivan, "quest-285");
            await Step("打开先王墓室", () => _journal.EventDone("event-476"));
            await Gate("royal-burial-chamber-2733bc39");
            await Step("击败先王墓室的守卫", () => _journal.EventDone("event-322"), () => Walk(new Vec2(72, 184)));
            await Step("取得王室项链", () => _journal.EventDone("event-323"));
            await Gate(Mechanism);
            await Talk(Ivan, "quest-286");
            await Step("打开现世之关铁门", () => _journal.EventDone("event-477"));
            await Gate(Hall);
            await Gate("styx-road-f5f4e846");
            await Step("沿冥河之路抵达深渊之关", () => _journal.EventDone("event-324"), () => Walk(new Vec2(280, 648)));
            VerifyCheckpoint("hall-of-abyss-f7a501f5", "quest-287", QuestStatus.Ready);
        }

        async Task RunAbyssRoute()
        {
            const string Hall = "hall-of-abyss-f7a501f5";
            const string Mechanism = "abyss-engine-room-be5a127f";
            if (!_loadedFromSave || _map.Id != Hall || _journal.StatusOf("quest-287") != QuestStatus.Ready)
                throw new InvalidOperationException("需要抵达深渊之关大厅后的存档");
            await Talk("collapsed-berkel-soldier-2c527b41", "quest-287");
            await Step("向幸存士兵打听情况", () => _journal.EventDone("event-325"));
            await Gate(Mechanism);
            await Interact("trigger-cb2455aa", () => _journal.EventDone("event-326"));
            await Gate(Hall);
            await Gate("abyss-warehouse-806a3779");
            await Collect("齿轮", "gear", 5);
            await Gate(Hall);
            await Gate(Mechanism);
            await Talk("dominique-632", "quest-289");
            await Step("打开第二间墓室", () => _journal.EventDone("event-327"));
            await Gate("royal-burial-chamber-2-c16d9342");
            await Step("击败第二间墓室的守卫", () => _journal.EventDone("event-328"), () => Walk(new Vec2(376, 184)));
            await Step("取得王室手镯", () => _journal.EventDone("event-329"));
            await Gate(Mechanism);
            await Talk("dominique-632", "quest-290");
            await Step("打开深渊之关铁门", () => _journal.EventDone("event-558"));
            await Gate(Hall);
            await Gate("styx-road-2-f4d7dc4d");
            await Gate("styx-road-3-4d009abf");
            await Step("击退追击队士兵", () => _journal.EventDone("event-330"), () => Walk(new Vec2(472, 472)));
            await Step("抵达黄泉之关", () => _journal.EventDone("event-331"));
            VerifyCheckpoint("hall-of-afterlife-0780bd4c", "quest-292");
        }

        async Task RunAfterlifeRoute()
        {
            const string Hall = "hall-of-afterlife-0780bd4c";
            const string West = "west-room-of-afterlife-a247174f";
            const string Guardian = "wrecked-guardian-846f6da3";
            if (!_loadedFromSave || _map.Id != Hall || _journal.StatusOf("quest-292") != QuestStatus.Active)
                throw new InvalidOperationException("需要在黄泉之关大厅击退追击队后的存档");
            await Gate("east-room-of-afterlife-1a5eb722");
            await Step("找到破碎的石巨人", () => _journal.EventDone("event-332"), () => Walk(new Vec2(232, 376)));
            await Talk(Guardian, "quest-293");
            await Step("接受石巨人的委托", () => _journal.EventDone("event-333"));
            await Gather("魔力之核", "enemy-greedy-chaser-1", "charm-core", 5);
            await Talk(Guardian, "quest-294");
            await Step("寻找王室短剑", () => _journal.EventDone("event-334"));
            await Gate("south-room-of-afterlife-49a62d06");
            await Gate(West);
            await Gate("royal-burial-chamber-3-3572199d");
            await Step("击败精灵王之魂与卫兵", () => _journal.EventDone("event-352"), () => Walk(new Vec2(232, 200)));
            await Step("取得王室短剑", () => _journal.EventDone("event-353"));
            await Gate(West);
            await Talk("altar-of-covenant-e803f6da", "quest-295");
            await Step("解除黄泉之关的防御魔法", () => _journal.EventDone("event-354"));
            await Gate(Hall);
            await Step("进入转生之关", () => _journal.EventDone("event-355"), () => Walk(new Vec2(312, 696)));
            VerifyCheckpoint("hall-of-resurrection-0784afc3", "quest-309");
        }

        async Task RunRebirthRoute()
        {
            const string Death = "room-of-death-e4cb9150";
            const string Regression = "room-of-regression-e6dc8769";
            const string Life = "room-of-life-ec807886";
            if (!_loadedFromSave || _map.Id != "hall-of-resurrection-0784afc3" ||
                _journal.StatusOf("quest-309") != QuestStatus.Active)
                throw new InvalidOperationException("需要抵达转生之关大厅后的存档");
            await Gate(Death);
            await Gate(Regression);
            await Step("击败大长老与神殿守卫", () => _journal.EventDone("event-356"),
                () => Walk(new Vec2(472, 168)));
            await Step("接受挽救神殿的委托", () => _journal.EventDone("event-357"));
            await Gate(Death);
            await Collect("存在之碎片", "existence-fragment", 15);
            await Gate(Regression);
            await Gate(Life);
            await Gather("盛着力量的杯子", "enemy-royal-family-s-knight-1", "power-cup", 5);
            await Gate(Regression);
            await Talk("senior-elf-497", "quest-311");
            await Step("开启转生之屋", () => _journal.EventDone("event-358"));
            await Gate(Life);
            await Gate("room-of-patience-1cfb7d72");
            VerifyCheckpoint("room-of-patience-1cfb7d72", "quest-312");
        }

        async Task RunRenewalRoute()
        {
            if (!_loadedFromSave || _map.Id != "room-of-patience-1cfb7d72" ||
                _journal.StatusOf("quest-312") != QuestStatus.Active)
                throw new InvalidOperationException("需要前往转生之屋前在忍耐之屋留下的存档");
            await Gate("room-of-resurrection-394abb48");
            await Step("迎战多巴洛克", () => _journal.EventDone("event-359"), () => Walk(new Vec2(248, 376)));
            await Step("多巴洛克变身", () => _journal.EventDone("event-360"));
            await Step("击败变成巨龙的多巴洛克", () => _journal.EventDone("event-361"));
            await Gate("new-way-of-life-a1b9d47f");
            await Gate("road-of-renewal-01db105a");
            await Step("抵达宁静平原", () => _journal.EventDone("event-362"), () => Walk(new Vec2(408, 168)));
            await Gather("熊肉", "enemy-bigfoot-bear-1", "bear-meat", 10);
            await Talk("story-veteran-eaf2cb52", "quest-314");
            await Step("向退役骑士询问失去的记忆", () => _journal.EventDone("event-363"));
            VerifyCheckpoint("lonely-plains-2171f652", "quest-315");
        }

        async Task RunTrialsRoute()
        {
            if (!_loadedFromSave || _map.Id != "lonely-plains-2171f652" ||
                _journal.StatusOf("quest-315") != QuestStatus.Active)
                throw new InvalidOperationException("需要在宁静平原接到寻找被忘却的某物任务后的存档");
            await Gate("forest-of-enlightenment-b4fad832");
            await Step("击败四名黑暗骑士", () => _journal.EventDone("event-364"), () => Walk(new Vec2(424, 152)));
            await Step("离开领悟之森", () => _journal.EventDone("event-414"));
            await Gate("noxious-sanctum-floor-b1-047319bf");
            await Gate("noxious-sanctum-floor-b2-06be5919");
            await Step("迎战卓拉德", () => _journal.EventDone("event-365"), () => Walk(new Vec2(216, 88)));
            await Step("通过神殿地下二层", () => _journal.EventDone("event-366"));
            await Gate("noxious-sanctum-floor-b3-a2b38108");
            await Gate("noxious-sanctum-floor-b4-17f15794");
            await Step("迎战费罗赛普妮", () => _journal.EventDone("event-367"), () => Walk(new Vec2(296, 104)));
            await Step("通过神殿地下四层", () => _journal.EventDone("event-368"));
            await Gate("road-of-crusade-86f796ae");
            await Gate("room-of-trials-14ea25e4");
            await Step("迎战自身镜像", () => _journal.EventDone("event-369"), () => Walk(new Vec2(248, 376)));
            await Step("镜像转入第二场战斗", () => _journal.EventDone("event-370"));
            await Step("完成最后的试炼", () => _journal.EventDone("event-371"));
            await Gate("road-of-truth-4458f0db");
            await Step("找回记忆并抵达梦幻之森", () => _journal.EventDone("event-372"), () => Walk(new Vec2(248, 184)));
            if (_journal.StatusOf("quest-316") != QuestStatus.Completed)
                throw new InvalidOperationException("镜像战斗未结算");
            VerifyCheckpoint("phantom-forest-1-bbe4caac", "quest-315", QuestStatus.Completed);
        }

        async Task RunEndingRoute()
        {
            if (!_loadedFromSave || _map.Id != "phantom-forest-1-bbe4caac" ||
                _journal.StatusOf("quest-315") != QuestStatus.Completed || !_journal.EventDone("event-372"))
                throw new InvalidOperationException("需要完成最后的试炼并进入梦幻之森后的存档");
            await Gate("phantom-forest-2-19d246f5");
            await Step("穿过梦幻之森", () => _journal.EventDone("event-412"), () => Walk(new Vec2(216, 24)));
            await Gate("sellen-meadows-2-8fee3900");
            await Step("抵达瑟林湖", () => _journal.EventDone("event-413"), () => Walk(new Vec2(536, 24)));
            await Step("播放制作人员名单", () => _journal.EventDone("event-559"));
            // 片尾会自动进入通关后引导，回首都后停在记忆之门外。
            await Step("回到帝国首都", () => _journal.EventDone("event-445"));
            VerifyCheckpoint("berkel-capital", "quest-472");
            if (!_journal.EventDone("event-413") || !_journal.EventDone("event-559") ||
                !_journal.EventDone("event-445") || _journal.EventDone("event-560") ||
                _journal.StatusOf("quest-315") != QuestStatus.Completed ||
                _journal.StatusOf("quest-316") != QuestStatus.Completed)
                throw new InvalidOperationException("重读通关存档后，试炼、片尾或记忆之门的状态有误");
        }

        async Task MemoryArea(int quest, int boss, string first, string second, string last,
            string altar, string guide, string? nextAnswer, int nextQuest)
        {
            var hub = _map.Id;
            var kills = $"quest-{quest + 2}";
            var pieces = $"quest-{quest + 1}";
            var goals = _loader.Campaign.FindQuest(kills)?.Goals
                ?? throw new InvalidOperationException("缺少记忆区域击杀目标");
            var drop = _loader.Campaign.FindQuest(pieces)?.Goals.Single()
                ?? throw new InvalidOperationException("缺少记忆碎片目标");
            if (!_loadedFromSave || _journal.StatusOf(kills) != QuestStatus.Active ||
                _journal.StatusOf(pieces) != QuestStatus.Active)
                throw new InvalidOperationException($"需要已接取 {kills} 和 {pieces} 的存档");
            foreach (var map in new[] { first, second })
            {
                await Gate(map);
                if (map == "eternal-world-1-e47b51f2")
                    await Step("穿过灵界东侧传送点", () => _position.X > 650 && _position.Y < 400,
                        () => Walk(new Vec2(424, 248)));
                foreach (var goal in goals.Where(g => _map.EnemySpawns.Any(p => p.EnemyId == g.Target)))
                    await Pursue($"清理 {goal.Target}", goal.Target,
                        () => _journal.GoalCount(kills, goal.Id) >= goal.Quantity, drop.Target);
            }
            var source = goals.Last(g => _map.EnemySpawns.Any(p => p.EnemyId == g.Target));
            await Gather("收齐记忆碎片", source.Target, drop.Target, drop.Quantity);
            await Gate(last);
            if (_journal.StatusOf(kills) != QuestStatus.Ready || _journal.StatusOf(pieces) != QuestStatus.Ready)
                throw new InvalidOperationException($"祭坛前置任务未就绪 {kills} {_journal.StatusOf(kills)} {pieces} {_journal.StatusOf(pieces)} {_bag.Count(drop.Target)}");
            await Talk(altar, $"quest-{boss}");
            await Gate(second);
            await Gate(first);
            if (first == "eternal-world-1-e47b51f2")
                await Step("返回灵界中央传送点", () => _position.X < 480 && _position.Y > 235,
                    () => Walk(new Vec2(760, 312)));
            await Gate(hub);
            memoryAnswer = nextAnswer;
            _choice.AutoPick = nextAnswer is null;
            await Talk(guide, $"quest-{nextQuest}", QuestStatus.Active);
            VerifyCheckpoint(hub, $"quest-{nextQuest}");
            foreach (var id in new[] { quest, quest + 1, quest + 2, boss })
                if (_journal.StatusOf($"quest-{id}") != QuestStatus.Completed)
                    throw new InvalidOperationException($"记忆区域任务 {id} 未结算");
        }

        async Task RunMemorySpiritRoute()
        {
            if (_map.Id != "berkel-capital" || !_journal.EventDone("event-445"))
                throw new InvalidOperationException("需要主线通关后在首都的存档");
            await Interact("door-of-memories-1d4383e7", () => _journal.EventDone("event-560"));
            await Step("接取灵界任务", () => _journal.EventDone("event-446"));
            await MemoryArea(372, 386, "eternal-world-1-e47b51f2", "eternal-world-2-918657cd",
                "eternal-world-3-9676ac48", "sealed-altar-40c37439", "story-elinia-8ac11fea", "黑暗降临的丛林", 377);
        }

        Task RunMemoryWoodsRoute() =>
            MemoryArea(375, 387, "dark-woods-1-bc45ec02", "dark-woods-2-02c7c690",
                "dark-woods-3-2bda69eb", "sealed-altar-d775d77f", "story-elinia-8ac11fea", "哥布林巢穴", 380);

        Task RunMemoryGoblinRoute() =>
            MemoryArea(378, 388, "goblin-s-lair-1-8c747b73", "goblin-s-lair-2-50b32f60",
                "goblin-s-lair-3-c47d6e5f", "sealed-altar-b6f9cbc1", "story-elinia-8ac11fea", null, 385);

        async Task RunMemoryMinesRoute()
        {
            await Interact("story-2nd-altar-layer-entry-d646234d", () => _journal.EventDone("event-456"));
            await Step("接取被遗弃的矿山任务", () => _journal.StatusOf("quest-392") == QuestStatus.Active);
            await MemoryArea(390, 411, "abandoned-mines-1-b31ae85e", "abandoned-mines-2-2fa7e35c",
                "abandoned-mines-3-219fbb39", "sealed-altar-4bc5d7a9", "elinia-603", "燃烧的沙漠", 395);
        }

        Task RunMemoryDesertRoute() =>
            MemoryArea(393, 412, "blazing-desert-1-f2552cd7", "blazing-desert-2-0c8b8e59",
                "blazing-desert-3-c9bdc250", "sealed-altar-c5d0d023", "elinia-603", "寂静的高原", 398);

        Task RunMemoryPlateauRoute() =>
            MemoryArea(396, 413, "lonely-plateaus-1-4717fad8", "lonely-plateaus-2-07b3e47c",
                "lonely-plateaus-3-949e4555", "sealed-altar-ad21dbce", "elinia-603", null, 409);

        async Task RunMemoryCastleRoute()
        {
            await Interact("story-3rd-altar-layer-entry-9465eabe", () => _journal.EventDone("event-472"));
            await Step("接取古旧的城堡任务", () => _journal.StatusOf("quest-418") == QuestStatus.Active);
            await MemoryArea(416, 430, "wrecked-castle-1-c941aa51", "wrecked-castle-2-7ccec265",
                "wrecked-castle-3-8c106224", "sealed-altar-1ebf618b", "elinia-604", "死亡之地", 421);
        }

        Task RunMemoryDeathRoute() =>
            MemoryArea(419, 431, "land-of-death-1-acf5623d", "land-of-death-2-d10d46f2",
                "land-of-death-3-69219137", "sealed-altar-d3ef350e", "elinia-604", "幻影之森", 424);

        Task RunMemoryForestRoute() =>
            MemoryArea(422, 432, "spiritual-forest-1-03adf4d5", "spiritual-forest-2-0dc60bc8",
                "spiritual-forest-3-972c267b", "sealed-altar-e809d4cf", "elinia-604", null, 429);

        async Task RunMemorySnowRoute()
        {
            await Interact("story-4th-altar-layer-entry-34d08712", () => _journal.EventDone("event-497"));
            await Step("接取无际的雪原任务", () => _journal.StatusOf("quest-435") == QuestStatus.Active);
            await MemoryArea(433, 448, "endless-snowfield-1-8ea71cda", "endless-snowfield-2-3f6ae6b6",
                "endless-snowfield-3-7aae3af7", "sealed-altar-1a9d7014", "elinia-605", "试炼之洞穴", 438);
        }

        Task RunMemoryTrialsRoute() =>
            MemoryArea(436, 449, "cave-of-trials-1-769fa4fb", "cave-of-trials-2-c1a862a7",
                "cave-of-trials-3-e9363ac6", "sealed-altar-4bc6df84", "elinia-605", "被遗忘的遗迹", 441);

        Task RunMemoryRuinsRoute() =>
            MemoryArea(439, 450, "forgotten-ruins-1-1f0b614a", "forgotten-ruins-2-a502bdcc",
                "forgotten-ruins-3-39193752", "sealed-altar-c8cb6be7", "elinia-605", null, 447);

        async Task RunMemoryFinalRoute()
        {
            const string Hall = "kiyan-s-final-memory-layer-1-3f5f502a";
            const string Door = "kiyan-s-final-memory-layer-2-ecc3d1ca";
            const string Darius = "kiyan-s-final-memory-layer-3-2d9382f1";
            const string Portia = "kiyan-s-final-memory-layer-4-a5a86c30";
            const string Shadow = "kiyan-s-final-memory-layer-5-b43f5857";
            if (!_loadedFromSave || _map.Id != "kiyan-s-memory-layer-4-d2d5bba8" ||
                _journal.StatusOf("quest-447") != QuestStatus.Active)
                throw new InvalidOperationException("需要第四层三个祭坛全部结算后的存档");
            await Interact("story-last-altar-layer-entry-2d922c16", () => _journal.EventDone("event-516"));
            await Step("接取最后的记忆", () => _journal.StatusOf("quest-482") == QuestStatus.Active);
            await Gate(Door);
            var goals = _loader.Campaign.FindQuest("quest-482")?.Goals
                ?? throw new InvalidOperationException("缺少最后的记忆铁门目标");
            foreach (var goal in goals)
                await Pursue($"清理 {goal.Target}", goal.Target,
                    () => _journal.GoalCount("quest-482", goal.Id) >= goal.Quantity);
            await Interact("steel-door-430a2b1b", () => _journal.EventDone("event-563"));

            // 三间首领房都禁止存档，打完沿原路回大厅交任务。
            await Gate(Darius);
            await Step("击败卓拉德", () => _journal.EventDone("event-540"));
            await Gate(Portia);
            await Step("击败费罗赛普妮", () => _journal.EventDone("event-542"));
            await Gate(Shadow);
            await Step("击败黑暗的影子", () => _journal.EventDone("event-546"));
            if (_journal.StatusOf("quest-453") != QuestStatus.Ready)
                throw new InvalidOperationException("最后的记忆尚未满足三场首领战目标");
            await Gate(Portia);
            await Gate(Darius);
            await Gate(Door);
            await Gate(Hall);
            await Interact("elinia-606", () => _journal.Book.CompletedCycles("quest-453") > 0);
            await Step("结束最后的记忆并返回首都", () => _journal.EventDone("event-548"));
            VerifyCheckpoint("berkel-capital", "quest-459");
            // 首次结局会重置任务 453，读档后要核对已交付次数。
            if (!_journal.EventDone("event-548") || _journal.Book.CompletedCycles("quest-453") != 1 ||
                _journal.StatusOf("quest-452") != QuestStatus.Active ||
                _journal.StatusOf("quest-453") != QuestStatus.Available)
                throw new InvalidOperationException("最后的记忆交付或再次进入条件有误");
            foreach (var id in new[] { 454, 455, 456, 457, 458, 482 })
                if (_journal.StatusOf($"quest-{id}") != QuestStatus.Completed)
                    throw new InvalidOperationException($"最后的记忆任务 {id} 未结算");
        }

        async Task RunFortRoute()
        {
            if (!_loadedFromSave || _map.Id != "bone-orc-district-2-33ebe13c" ||
                _journal.StatusOf("quest-121") != QuestStatus.Active)
                throw new InvalidOperationException("需要通过骨之兽人警卫后的存档");
            const string Prison = "fort-of-screams-floor-3-c78c50b3";
            await Gate("fort-of-screams-floor-1-c9fd5293");
            await Step("进入悲鸣要塞", () => _journal.EventDone("event-108"), () => Walk(new Vec2(120, 424)));
            await Gate("fort-of-screams-floor-2-17b0bc2d");
            var horns = _loader.Campaign.FindQuest("quest-121")?.Goals
                ?? throw new InvalidOperationException("缺少号角任务目标");
            foreach (var goal in horns)
                await Interact(goal.Target, () => _journal.Book.State("quest-121")?.GoalCount(goal.Id) == 1);
            await Gate(Prison);
            await Step("找到长老", () => _journal.EventDone("event-109"), () => Walk(new Vec2(344, 552)));
            await Gather("悲鸣监狱钥匙", "enemy-prison-of-screams-headguard-1", "scream-dungeon-key", 1);
            await Talk("steel-door-430a2b1b", "quest-122");
            await Step("救出长老", () => _journal.EventDone("event-110"));
            await Gate("fort-of-screams-top-floor-91c86054");
            await Talk("zahad-kuruhatt-319", "quest-123");
            await Step("阻止诅咒", () => _journal.EventDone("event-112"));
            await Gate(Prison);
            await Talk("steel-orc-s-elder-318", "quest-124");
            await Step("护送长老", () => _journal.EventDone("event-113"));
            VerifyCheckpoint("steel-orc-elder-s-house-8c51a1ae", "quest-125");
        }

        async Task RunCanyonRoute()
        {
            if (!_loadedFromSave || _map.Id != "steel-orc-village-guardpost-296888b5" ||
                _journal.StatusOf("quest-116") != QuestStatus.Ready)
                throw new InvalidOperationException("需要影子沼泽返回哨所后的存档");
            const string Canyon = "hwagan-canyon-2-c2fa2ee1";
            const string Stranger = "story-stranger-of-hwagan-b390b261";
            await Gate("steel-orc-village-57c67f8c");
            await Gate("steel-swamp-2-2dae7d1a");
            await Gate("hwagan-canyon-1-a557cd60");
            await Gate(Canyon);
            await Step("遇见怪人", () => _journal.EventDone("event-97"), () => Walk(new Vec2(648, 520)));
            await Talk(Stranger, "quest-116");
            await Step("怪人的剑", () => _journal.EventDone("event-98"));
            await Gate("hwagan-canyon-3-3ce58aef");
            await Collect("钛金", "orichalcum", 5);
            await Gate(Canyon);
            await Gate("stranger-s-house-b201c183");
            await Talk(Stranger, "quest-117");
            await Step("修复刀刃", () => _journal.EventDone("event-99"));
            await Gate(Canyon);
            await Gate("hwagan-canyon-4-2fa90a5c");
            await Gate("hwagan-canyon-cave-1-bdaaf954");
            await Gate("hwagan-canyon-cave-2-db7ab085");
            await Gate("hwagan-canyon-cave-3-65c295e1");
            await Gate("hwagan-canyon-cave-4-229b88ec");
            await Step("击败石魔", () => _journal.EventDone("event-101"), () => Walk(new Vec2(312, 376)));
            await Gate("bone-orc-district-1-e7b02a4c");
            await Step("准备伪装", () => _journal.EventDone("event-102"), () => Walk(new Vec2(504, 504)));
            await Collect("怪味的泥土", "whiffy-mud", 7);
            await Gather("红爪熊的头骨", "enemy-red-claw-bear-1", "red-claw-bear-s-skull", 7);
            await Talk("story-clear-spring-waters-d6162db3", "quest-119");
            await Step("伪装成骨之兽人", () => _journal.EventDone("event-103"));
            await Gate("bone-orc-district-2-33ebe13c");
            await Talk("bone-orc-guard-315", "quest-120");
            await Step("悲鸣要塞", () => _journal.EventDone("event-107"));
            VerifyCheckpoint("bone-orc-district-2-33ebe13c", "quest-121");
        }

        async Task RunSanctumRoute()
        {
            if (!_loadedFromSave || _map.Id != "kamuran-wilderness-cave-018dc18d" ||
                _journal.StatusOf("quest-60") != QuestStatus.Active || _journal.StatusOf("quest-154") != QuestStatus.Ready)
                throw new InvalidOperationException("需要点燃仓库后回到洞穴的存档");
            const string SwampOne = "steel-swamp-1-4b04cba4";
            const string SwampTwo = "steel-swamp-2-2dae7d1a";
            const string Village = "steel-orc-village-57c67f8c";
            const string Guardpost = "steel-orc-village-guardpost-296888b5";
            await Gate("kamuran-wilderness-d37060c8");
            await Gate("leap-gate-district-1da2f793");
            await Talk("leap-gate-253891b2", "quest-154");
            await Step("穿越次元之门", () => _journal.EventDone("event-89"));
            if (_journal.StatusOf("quest-60") != QuestStatus.Completed || _journal.StatusOf("quest-110") != QuestStatus.Active)
                throw new InvalidOperationException("逃离卡姆兰后未接到寺院任务");
            await Gate("secret-sanctum-2-4e041f9e");
            await Step("被污染的寺院", () => _journal.EventDone("event-90"), () => Walk(new Vec2(360, 152)));
            await Gate(SwampOne);
            await Gate(SwampTwo);
            await Gate(Village);
            await Step("拜访钢之兽人", () => _journal.EventDone("event-92"), () => Walk(new Vec2(88, 456)));
            await Gate(Village);
            await Gate(SwampTwo);
            await Gate("steel-altar-a048555a");
            await Step("寻找兽人长老", () => _journal.EventDone("event-93"), () => Walk(new Vec2(296, 184)));
            await Gate(SwampTwo);
            await Gate(SwampOne);
            await Gate("shadow-swamp-7f52a3b0");
            await Step("影子沼泽的埋伏", () => _journal.EventDone("event-95"), () => Walk(new Vec2(424, 136)));
            await Gate(SwampOne);
            await Gate(SwampTwo);
            await Gate(Village);
            await Gate(Guardpost);
            await Talk("story-chief-guard-marduk-9f22e5ce", "quest-115");
            await Step("长老的起居", () => _journal.EventDone("event-96"));
            VerifyCheckpoint(Guardpost, "quest-116", QuestStatus.Ready);
        }

        async Task RunWarehouseRoute()
        {
            const string Cave = "kamuran-wilderness-cave-018dc18d";
            const string Wilderness = "kamuran-wilderness-d37060c8";
            if (!_loadedFromSave || _map.Id != Cave || _journal.StatusOf("quest-58") != QuestStatus.Active)
                throw new InvalidOperationException("需要躲入卡姆兰荒野洞穴后的存档");
            await Gate(Wilderness);
            await Gather("毒刺仙人掌之油", "enemy-poisonous-cactus-1", "poisonous-cactus-oil", 10);
            await Gate(Cave);
            await Talk("nirniti-3c3ca603", "quest-58");
            await Step("制作浓缩液", () => _journal.EventDone("event-71"));
            await Gate(Wilderness);
            await Gate("east-kamuran-b52d2b0e");
            await Step("突破防线", () => _journal.EventDone("event-72"), () => Walk(new Vec2(88, 392)));
            await Talk("barricade-221", "quest-61");
            await Step("翻过路障", () => _journal.EventDone("event-80"));
            await Talk("bundle-of-straw-at-the-storage-3be2dd3c", "quest-62");
            await Step("点燃仓库", () => _journal.EventDone("event-81"));
            await Gate(Wilderness);
            await Step("返回洞穴", () => _journal.EventDone("event-84"), () => Walk(new Vec2(88, 248)));
            VerifyCheckpoint(Cave, "quest-60");
        }

        async Task RunMineRoute()
        {
            var keys = _bag.Count("west-mine-key");
            if (!_loadedFromSave || _map.Id != "dwarf-village-f9a49628" ||
                _journal.StatusOf("quest-48") != QuestStatus.Ready || keys < 1)
                throw new InvalidOperationException("需要领取西区钥匙后的矮人村存档");
            const string West = "mines-west-section-b1-92dc85b5";
            const string Dolpe = "mine-specialist-dolpe-9e540a7c";
            await Gate("mine-undergrounds-b1-2a701c06");
            await Talk("barricade-a63be1c1", "quest-50");
            await Step("打开西区", () => _journal.EventDone("event-63"));
            if (_bag.Count("west-mine-key") != keys - 1)
                throw new InvalidOperationException("西区钥匙未消耗");
            await Gate(West);
            await Talk(Dolpe, "quest-48");
            await Talk(Dolpe, "quest-49", QuestStatus.Active);
            await Gate("mines-west-section2-b1-83d7f81e");
            await Collect("铜块", "lumps-of-copper", 5);
            await Gather("铅块", "enemy-rigid-wing-slime-1", "lumps-of-zinc", 10);
            await Gate(West);
            await Talk(Dolpe, "quest-49");
            await Step("启动升降机", () => _journal.EventDone("event-64"));
            await Gate("mine-undergrounds-b3-36207370");
            await Gate("mine-undergrounds-b4-c02a1615");
            await Gate("mines-lowest-floor-22a46945");
            await Talk("purity-stone-0db733e6", "quest-51");
            await Step("净化石守护灵", () => _journal.EventDone("event-66"));
            await Gate("werewolf-lair-43f5b4c5");
            await Talk("amarok-walter-197", "quest-53");
            await Step("狼人恢复", () => _journal.EventDone("event-67"));
            await Gate("mine-undergrounds-b2-9407459c");
            await Gate("mine-undergrounds-b1-2a701c06");
            await Gate("dwarf-village-f9a49628");
            await Gate("dwarf-village-mayor-s-house-7d3aec06");
            await Talk("dwarf-village-mayor-c541de1b", "quest-54");
            await Step("收下魔法石", () => _journal.EventDone("event-68"));
            await Gate("dwarf-village-east-30be1f8e");
            await Gate("south-kamuran-078a9df3");
            await Gate("kamuran-village-ea786378");
            await Gate("nirniti-s-house-96a77301");
            await Talk("nirniti-3c3ca603", "quest-55");
            await Step("准备修门", () => _journal.EventDone("event-73"));
            await Gate("kamuran-village-ea786378");
            await Gate("kamuran-wilderness-d37060c8");
            await Step("出现伏兵", () => _journal.EventDone("event-69"), () => Walk(new Vec2(88, 24)));
            await Gate("kamuran-wilderness-d37060c8");
            await Step("躲进洞穴", () => _journal.EventDone("event-70"), () => Walk(new Vec2(88, 248)));
            VerifyCheckpoint("kamuran-wilderness-cave-018dc18d", "quest-58");
        }

        async Task RunCaptainRoute()
        {
            if (!_loadedFromSave || _map.Id != "goblin-prison-1-cee53ab6" ||
                _journal.StatusOf("quest-35") != QuestStatus.Active ||
                _journal.StatusOf("quest-151") != QuestStatus.Active)
                throw new InvalidOperationException("需要从救出俘虏后的独立存档出发");
            await Gate("goblin-prison-2-27ab25e1");
            await Gate("goblin-s-lair-1-85ba48c0");
            await Gate("goblin-s-lair-2-49c1710f");
            await Step("发现机关", () => _journal.EventDone("event-35"), () => Walk(new Vec2(264, 552)));
            await Gate("goblin-s-lair-1-85ba48c0");
            await Gate("goblins-store-ee1cf9e6");
            await Gate("goblin-s-lair-2-49c1710f");
            await Talk("switch-6d46d3c1", "quest-151");
            await Gate("goblins-store-ee1cf9e6");
            await Gate("goblin-s-lair-1-85ba48c0");
            await Gate("goblin-s-lair-2-49c1710f");
            await Interact("switch-006515f8", () => _journal.EventDone("event-38"));
            await Gate("goblin-s-lair-3-c6e77244");
            await Step("哥布林队长", () => _journal.EventDone("event-42"), () => Walk(new Vec2(216, 440)));
            if (_journal.StatusOf("quest-35") != QuestStatus.Completed)
                throw new InvalidOperationException("队长战后未救出圣女");
            await Gate("hakan-desert-5-5067c1d3");
            await Step("离开沙漠", () => _journal.EventDone("event-43"), () => Walk(new Vec2(568, 344)));
            await Step("卡姆兰荒野", () => _journal.EventDone("event-44"), () => Walk(new Vec2(88, 8)));
            await Talk("story-lehman-7f389159", "quest-153");
            await Step("次元之门", () => _journal.EventDone("event-45"));
            await Gate("kamuran-village-ea786378");
            await Gate("nirniti-s-house-96a77301");
            await Talk("nirniti-3c3ca603", "quest-38");
            await Step("魔法石", () => _journal.EventDone("event-58"));
            const string Village = "dwarf-village-f9a49628";
            const string House = "dwarf-village-mayor-s-house-7d3aec06";
            const string Mayor = "dwarf-village-mayor-c541de1b";
            const string Guard = "dwarf-village-guard-8826e45e";
            const string MineOne = "mine-undergrounds-b1-2a701c06";
            const string MineTwo = "mine-undergrounds-b2-9407459c";
            await Gate("south-kamuran-078a9df3");
            await Gate("dwarf-village-east-30be1f8e");
            await Talk(Guard, "quest-44");
            if (_journal.StatusOf("quest-45") != QuestStatus.Ready)
                throw new InvalidOperationException("警卫未交代前往村长家");
            await Gate(Village);
            await Gate(House);
            await Talk(Mayor, "quest-45");
            await Step("接受驱赶狼人", () => _journal.EventDone("event-59"));
            await Gate(Village);
            await Gate(MineOne);
            await Gate(MineTwo);
            await Gate("werewolf-lair-43f5b4c5");
            await Step("击败狼王", () => _journal.EventDone("event-61"), () => Walk(new Vec2(312, 152)));
            await Gate(MineTwo);
            await Gate(MineOne);
            await Gate(Village);
            await Gate(House);
            await Talk(Mayor, "quest-47");
            await Step("矿山西区钥匙", () => _journal.EventDone("event-62"));
            VerifyCheckpoint(Village, "quest-48", QuestStatus.Ready);
            if (_bag.Count("west-mine-key") < 1 || _journal.StatusOf("quest-46") != QuestStatus.Completed)
                throw new InvalidOperationException("未保留矿山钥匙或狼王任务进度");
        }

        try
        {
            // 按剧情顺序登记，供 playthrough_chain.py 从新局依次启动。单进程只选命令行首个匹配项。
            foreach (var arg in args)
            {
                continuation = arg switch
                {
                    "--captaincheck" => RunCaptainRoute,
                    "--minecheck" => RunMineRoute,
                    "--warehousecheck" => RunWarehouseRoute,
                    "--sanctumcheck" => RunSanctumRoute,
                    "--canyoncheck" => RunCanyonRoute,
                    "--fortcheck" => RunFortRoute,
                    "--chapelcheck" => RunChapelRoute,
                    "--pendrikcheck" => RunPendrikRoute,
                    "--redhoodcheck" => RunRedhoodRoute,
                    "--guardpostcheck" => RunGuardpostRoute,
                    "--exilecheck" => RunExileRoute,
                    "--leidencheck" => RunLeidenRoute,
                    "--traineecheck" => RunTraineeRoute,
                    "--monasterycheck" => RunMonasteryRoute,
                    "--baroncheck" => RunBaronRoute,
                    "--knightscheck" => RunKnightsRoute,
                    "--meadowscheck" => RunMeadowsRoute,
                    "--antidotecheck" => RunAntidoteRoute,
                    "--beaconcheck" => RunBeaconRoute,
                    "--reunioncheck" => RunReunionRoute,
                    "--spiritcheck" => RunSpiritRoute,
                    "--rinoencheck" => RunRinoenRoute,
                    "--blackhoodcheck" => RunBlackhoodRoute,
                    "--deponincheck" => RunDeponinRoute,
                    "--ooglecheck" => RunOogleRoute,
                    "--crossingcheck" => RunCrossingRoute,
                    "--forestcheck" => RunForestRoute,
                    "--drowcheck" => RunDrowRoute,
                    "--feycheck" => RunFeyRoute,
                    "--crossroadscheck" => RunCrossroadsRoute,
                    "--cliffscheck" => RunCliffsRoute,
                    "--cliniccheck" => RunClinicRoute,
                    "--healercheck" => RunHealerRoute,
                    "--sagecheck" => RunSageRoute,
                    "--millercheck" => RunMillerRoute,
                    "--purificationcheck" => RunPurificationRoute,
                    "--huntercheck" => RunHunterRoute,
                    "--eastsealcheck" => RunEastSealRoute,
                    "--northsealcheck" => RunNorthSealRoute,
                    "--basementcheck" => RunBasementRoute,
                    "--graveyardcheck" => RunGraveyardRoute,
                    "--finalsealcheck" => RunFinalSealRoute,
                    "--realitycheck" => RunRealityRoute,
                    "--abysscheck" => RunAbyssRoute,
                    "--afterlifecheck" => RunAfterlifeRoute,
                    "--rebirthcheck" => RunRebirthRoute,
                    "--renewalcheck" => RunRenewalRoute,
                    "--trialscheck" => RunTrialsRoute,
                    "--endingcheck" => RunEndingRoute,
                    "--memoryspiritcheck" => RunMemorySpiritRoute,
                    "--memorywoodscheck" => RunMemoryWoodsRoute,
                    "--memorygoblincheck" => RunMemoryGoblinRoute,
                    "--memoryminescheck" => RunMemoryMinesRoute,
                    "--memorydesertcheck" => RunMemoryDesertRoute,
                    "--memoryplateaucheck" => RunMemoryPlateauRoute,
                    "--memorycastlecheck" => RunMemoryCastleRoute,
                    "--memorydeathcheck" => RunMemoryDeathRoute,
                    "--memoryforestcheck" => RunMemoryForestRoute,
                    "--memorysnowcheck" => RunMemorySnowRoute,
                    "--memorytrialscheck" => RunMemoryTrialsRoute,
                    "--memoryruinscheck" => RunMemoryRuinsRoute,
                    "--memoryfinalcheck" => RunMemoryFinalRoute,
                    _ => null
                };
                if (continuation is null) continue;
                if (arg.StartsWith("--memory", StringComparison.Ordinal)) testAttack = 30000;
                break;
            }
            rescue |= continuation is not null;
            boostAttack = continuation is not null && args.Contains("--boostcheck");
            if (boostAttack) GD.Print($"[playthrough] 走查开启主角免伤，临时物理攻击 {testAttack}，留档前清除");
            else if (rescue) GD.Print("[playthrough] 走查开启主角免伤，保留攻击伤害和任务条件");
            if (continuation is not null)
            {
                temporary = Directory.CreateTempSubdirectory("inotia-playthrough-");
                _saveSlots = new SaveSlots(new FileSaveStorage(temporary.FullName));
                await continuation();
                GD.Print($"[playthrough] 通过，{ticks} 步");
                QuitGame();
                return;
            }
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
                // 在训练场战败会退回礼堂的存档点，按原路线重新进入。
                if (_map.Id is "shadow-hall" or TrainingEntrance)
                {
                    WalkToGate(_map.Id == "shadow-hall" ? TrainingEntrance : TrainingRoom);
                    return;
                }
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
            if (rescue)
            {
                const string Wizard = "wizard-grumman-fe20dafb";
                const string Forest = "training-dungeon-one";
                const string Wolves = "training-dungeon-two";
                await Talk("darius", "quest-168", QuestStatus.Active);
                var emblem = _bag.Entries.First(item => item.ItemId == "shadow-mercenary-emblem");
                if (_party is null) throw new InvalidOperationException("未建立队伍");
                _party.Recruit(emblem.Id);

                _choice.AutoPick = false;
                await Talk("darius", "quest-168");
                await Step("领取推荐书", () => _journal.EventDone("event-418") &&
                    _journal.StatusOf("quest-9") == QuestStatus.Active);
                await Gate("berkel-capital");
                await Gate(Forest);
                await Step("与救援队汇合", () => _journal.EventDone("event-47"), () => Walk(new Vec2(312, 392)));
                await Gate(Wolves);
                await Talk(Wizard, "quest-10");
                if (_journal.StatusOf("quest-11") != QuestStatus.Active)
                    throw new InvalidOperationException("未接到驱赶野狼任务");
                await Hunt("驱赶五只野狼", "quest-11", "enemy-wild-wolf-1");
                await Talk(Wizard, "quest-11");
                await Step("带格鲁曼返回", () => _journal.EventDone("event-15"));
                await Gate(Forest);
                await Step("救援队遇袭", () => _journal.EventDone("event-48"), () => Walk(new Vec2(424, 616)));
                await Talk("story-lehman-90989efd", "quest-12");
                await Step("次元之门", () => _journal.EventDone("event-49"));
                const string Outside = "northwest-side-of-arnen-castle-1b3a4e22";
                const string Castle = "inside-arnen-castle01-8b6ce276";
                await Gate(Outside);
                await Step("进入城堡", () => _journal.EventDone("event-50"), () => Walk(new Vec2(104, 104)));
                await Gate(Castle);
                await Hunt("击倒八名哨兵", "quest-39", "enemy-arnen-sentinel-1");
                await Step("接取单独潜入", () => _journal.EventDone("event-51"));
                if (_journal.StatusOf("quest-40") != QuestStatus.Active || _journal.EventDone("event-52"))
                    throw new InvalidOperationException("单独潜入接取顺序错误");
                await Gate("inside-arnen-castle02-9a1430d7");
                await Step("解救圣女", () => _journal.EventDone("event-52"), () => Walk(new Vec2(568, 24)));
                await Gate(Castle);
                await Step("与莱曼会合", () => _journal.EventDone("event-53"), () => Walk(new Vec2(200, 280)));
                if (_journal.StatusOf("quest-40") != QuestStatus.Completed)
                    throw new InvalidOperationException("单独潜入未结算");
                await Gate(Outside);
                await Gate("old-sanctuary-54cffd62");
                await Step("返回次元之门", () => _journal.EventDone("event-19"), () => Walk(new Vec2(104, 88)));
                if (_map.Id != "hakan-desert-1-f08340a0" || _journal.StatusOf("quest-23") != QuestStatus.Active)
                    throw new InvalidOperationException("未进入哈坎沙漠或未接到秘密基地任务");
                await Gate("hakan-desert-2-95444e0c");
                await Gate("hakan-desert-3-60e61eaf");
                await Gate("hakan-desert-4-7c711a9e");
                await Step("寻找圣女", () => _journal.EventDone("event-22"), () => Walk(new Vec2(392, 392)));
                await Gate("goblin-s-lair-1-2fddb530");
                const string Kitchen = "goblin-s-lair-2-86774f0b";
                const string Bats = "goblin-s-lair-3-82cc1474";
                const string Chef = "chef-robbie-3401d91d";
                await Gate(Kitchen);
                await Talk(Chef, "quest-29", QuestStatus.Active);
                await Gather("石灰洞蛆虫肉", "enemy-calcareous-maggots-1", "calcareous-maggot-flesh", 5);
                await Gate(Bats);
                await Gather("吸血蝙蝠之脆骨", "enemy-vampire-bat-1", "vampire-bat-s-softbones", 5);
                await Gate(Kitchen);
                await Talk(Chef, "quest-29");
                await Step("通过哥布林厨房", () => _journal.EventDone("event-26"));
                await Gate("spider-s-lair-1-bd2e620c");
                await Gate("spider-s-lair-2-ba4a24b9");
                await Step("蜘蛛女王", () => _journal.EventDone("event-28"), () => Walk(new Vec2(216, 264)));
                if (_map.Id != "spider-s-lair-2-ba4a24b9")
                    throw new InvalidOperationException("开门演出跳过了监狱入口任务");
                await Gate("goblin-prison-1-cee53ab6");
                if (!_journal.EventDone("event-29") || _journal.StatusOf("quest-32") != QuestStatus.Active)
                    throw new InvalidOperationException("进入监狱时未接到营救俘虏任务");
                await Gather("监狱钥匙", "enemy-goblin-warder-1", "prison-key", 1);
                await Talk("prison-gates-0d7bba14", "quest-32");
                await Step("救出俘虏", () => _journal.EventDone("event-32"));
                if (_journal.StatusOf("quest-32") != QuestStatus.Completed ||
                    _journal.StatusOf("quest-35") != QuestStatus.Active)
                    throw new InvalidOperationException("营救俘虏后未接续下一项任务");

                VerifyCheckpoint("goblin-prison-1-cee53ab6", "quest-35");
            }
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
