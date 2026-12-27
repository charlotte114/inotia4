namespace Inotia4.Domain.Tests;

using static TestData;

internal static class SaveGameTests
{
    public static void Register(Harness run)
    {
        SaveGame MakeGame()
        {
            var game = new SaveGame
            {
                Format = SaveGameStore.SaveFormat,
                Summary = new SaveSummary
                {
                    ClassId = "dark-knight",
                    ClassName = "黑暗骑士",
                    Portrait = "portrait.png",
                    Level = 3,
                    MapId = "shadow-camp",
                    MapName = "黑暗骑士团营地",
                },
                Session = new SessionState
                {
                    ClassId = "dark-knight",
                    Money = 1200,
                    GameTimeMs = 45678,
                    Bag = new BagState
                    {
                        Instances = [],
                        Shortcuts = [new BagOwnerShortcuts("player",
                            new List<ShortcutEntry?>(new ShortcutEntry?[12]))],
                    },
                    Shops = new ShopVisitsState { Stock = [] },
                },
                World = new JsonObject { ["location"] = new JsonObject { ["map"] = "shadow-camp" } },
            };
            return game;
        }

        run.Case("存档名字只保留中文、英文和数字，超长截断", () =>
        {
            run.Equal("暗黑骑士Kiyan01", SaveGameStore.SanitizeSaveName(" 暗黑骑士！Kiyan－01 "));
            run.Equal(12, SaveGameStore.SanitizeSaveName(new string('甲', 20)).Length, "超长截断到 12 字");
            run.Equal("", SaveGameStore.SanitizeSaveName("!!!"), "全部被过滤时返回空串");
        });

        run.Case("存档槽键名固定，越界与自动槽受保护", () =>
        {
            var storage = new MemorySaveStorage();
            var slots = new SaveSlots(storage);
            slots.Write(0, MakeGame());
            run.True(storage.Items.ContainsKey("inotia4.story.v1.slot0"), "手动槽键形如 inotia4.story.v1.slot0");
            slots.Write(SaveSlotRef.Auto, MakeGame());
            run.True(storage.Items.ContainsKey("inotia4.story.v1.auto"), "自动槽键是 inotia4.story.v1.auto");

            run.Throws(() => slots.Write(10, MakeGame()), "存档槽编号无效");
            run.Throws(() => slots.Erase(SaveSlotRef.Auto), "自动存档不能删除或改名");
            run.Throws(() => slots.Rename(SaveSlotRef.Auto, "x"), "自动存档不能删除或改名");
        });

        run.Case("读槽三态：空、坏内容、版本不符各按各的口径", () =>
        {
            var storage = new MemorySaveStorage();
            var slots = new SaveSlots(storage);
            run.True(slots.Peek(0) is SlotSummaryReading.Empty);
            run.True(slots.Inspect(0) is SlotReading.Empty);

            storage.Items["inotia4.story.v1.slot0"] = "{not json";
            run.True(slots.Peek(0) is SlotSummaryReading.Unreadable badJson &&
                badJson.Reason == "存档内容不是有效 JSON");

            storage.Items["inotia4.story.v1.slot0"] = "42";
            run.True(slots.Peek(0) is SlotSummaryReading.Unreadable notObject &&
                notObject.Reason == "存档内容不是对象");

            storage.Items["inotia4.story.v1.slot0"] =
                """{"format":32,"summary":{"classId":"dark-knight","mapId":"shadow-camp","level":1},"session":{},"world":{}}""";
            run.True(slots.Peek(0) is SlotSummaryReading.Empty, "format 32 不在可读清单里按空槽显示");

            storage.Items["inotia4.story.v1.slot0"] =
                "{\"format\":" + (SaveGameStore.SaveFormat + 1) +
                ",\"summary\":{\"classId\":\"dark-knight\",\"mapId\":\"shadow-camp\",\"level\":1},\"session\":{},\"world\":{}}";
            run.True(slots.Peek(0) is SlotSummaryReading.Empty, "比当前格式更新的版本按空槽显示");

            storage.Items["inotia4.story.v1.slot0"] =
                """{"format":"37","summary":{"classId":"dark-knight","mapId":"shadow-camp","level":1},"session":{},"world":{}}""";
            run.True(slots.Inspect(0) is SlotReading.Unreadable badFormat &&
                badFormat.Reason == "存档缺少有效版本", "format 不是数字按缺少有效版本");

            storage.Items["inotia4.story.v1.slot0"] =
                """{"format":37,"summary":{"classId":"dark-knight","mapId":"shadow-camp","level":1},"session":{}}""";
            run.True(slots.Inspect(0) is SlotReading.Unreadable noWorld &&
                noWorld.Reason == "存档缺少会话或世界状态");

            storage.Items["inotia4.story.v1.slot0"] =
                """{"format":37,"summary":{"classId":"dark-knight","mapId":"shadow-camp","level":"三"},"session":{},"world":{}}""";
            run.True(slots.Inspect(0) is SlotReading.Unreadable badSummary &&
                badSummary.Reason == "存档摘要无效", "level 不是数字按摘要无效");
        });

        run.Case("写读改擦：覆盖沿用旧名、改名过滤、缓存随写失效", () =>
        {
            var storage = new MemorySaveStorage();
            var slots = new SaveSlots(storage);
            var game = MakeGame();
            game.Summary.Name = "骑士甲";
            slots.Write(0, game);
            run.True(slots.Peek(0) is SlotSummaryReading.Ok first && first.Summary.Name == "骑士甲");

            slots.Write(0, MakeGame());
            run.True(slots.Peek(0) is SlotSummaryReading.Ok kept &&
                kept.Summary.Name == "骑士甲", "覆盖旧档时沿用自定义名字");

            run.Null(slots.Rename(0, "###"));
            run.True(slots.Peek(0) is SlotSummaryReading.Ok cleared && cleared.Summary.Name is null,
                "空名清掉自定义名字");

            run.Equal("abcdef", slots.Rename(0, "abc!!def"));
            run.True(slots.Peek(0) is SlotSummaryReading.Ok renamed && renamed.Summary.Name == "abcdef");

            slots.Erase(0);
            run.True(slots.Peek(0) is SlotSummaryReading.Empty);
            run.Throws(() => slots.Rename(0, "x"), "这个存档槽里没有可以改名的存档");
        });

        run.Case("升级链 33→当前格式：版本逐级推进，34→35 把同一技能收敛到最后一格", () =>
        {
            var game = MakeGame();
            game.Format = 33;
            game.Session.Bag.Shortcuts =
            [
                new("player", new List<ShortcutEntry?>
                {
                    new("skill", "slash"), new("skill", "guard"),
                    new("skill", "slash"), null,
                    new("item", "healing-potion-m"), null,
                    new("skill", "guard"), null, null, null, null, null,
                }),
            ];

            var upgraded = SavedGameUpgrades.Upgrade(game);
            run.Equal(SaveGameStore.SaveFormat, upgraded.Format, "旧版本逐级推进到当前格式");

            var row = upgraded.Session.Bag.Shortcuts[0].Row;
            run.Null(row[0], "第一次登记的 slash 被最后一次覆盖");
            run.Null(row[1], "第一次登记的 guard 被最后一次覆盖");
            run.Equal("slash", row[2]?.Id, "slash 保留最后一格");
            run.Equal("item", row[4]?.Kind, "物品沿用可占多格规则");
            run.Equal("guard", row[6]?.Id, "guard 保留最后一格");

            run.Throws(() => SavedGameUpgrades.Upgrade(new SaveGame { Format = 32 }),
                "存档版本不受支持");
            run.Throws(() => SavedGameUpgrades.Upgrade(new SaveGame { Format = SaveGameStore.SaveFormat + 1 }),
                "存档版本不受支持", "未来版本同样拒绝");
        });

        run.Case("已删除道具迁移：扩容背包换成药水，其余丢弃并清格位与快捷栏", () =>
        {
            var game = MakeGame();
            game.Session.Bag.Instances =
            [
                new ItemInstance { Id = "i1", ItemId = "handbag", Quantity = 1 },
                new ItemInstance { Id = "i2", ItemId = "novice-dice", Quantity = 1 },
                new ItemInstance { Id = "i3", ItemId = "healing-potion-m", Quantity = 3 },
            ];
            game.Session.Bag.Pouches = new Dictionary<string, List<string?>>
            {
                ["consumable"] = ["i3", "i2", null],
                ["etc"] = ["i1"],
            };
            game.Session.Bag.AllCells = ["i3", "i2", "i1", null];
            game.Session.Bag.Shortcuts = [new BagOwnerShortcuts("player",
            [
                new ShortcutEntry("item", "standard-dice"), new ShortcutEntry("item", "small-bag"),
                null, null, null, null, null, null, null, null, null, null,
            ])];
            game.Session.Shops = new ShopVisitsState
            {
                Stock =
                [
                    KeyValuePair.Create("shop-1", new List<ShopOffer>
                    {
                        new()
                        {
                            Id = "merchandise-1",
                            Instance = new ItemInstance { Id = "m1", ItemId = "chaos-dice", Quantity = 1 },
                            Limited = true,
                            Concealed = false,
                        },
                        new()
                        {
                            Id = "merchandise-2",
                            Instance = new ItemInstance { Id = "m2", ItemId = "healing-potion-m", Quantity = 5 },
                            Limited = false,
                            Concealed = false,
                        },
                    }),
                ],
            };

            var migrated = SavedGameUpgrades.MigrateLegacyItems(game);
            var items = migrated.Session.Bag.Instances;
            run.Equal(2, items.Count, "骰子实例被丢弃");
            run.Equal("healing-potion-m", items.Single(entry => entry.Id == "i1").ItemId,
                "handbag 换成中瓶治疗药水");
            run.Equal("healing-potion-m", items.Single(entry => entry.Id == "i3").ItemId);

            var consumable = migrated.Session.Bag.Pouches["consumable"];
            run.Equal("i3", consumable[0]);
            run.Null(consumable[1], "丢弃的骰子格位清空");
            var allCells = migrated.Session.Bag.AllCells;
            run.Equal("i3", allCells[0]);
            run.Equal("i1", allCells[1]);
            run.Null(allCells[2], "末尾补位空格");
            run.Null(migrated.Session.Bag.Shortcuts[0].Row[0], "快捷栏里的骰子清掉");
            run.Equal("healing-potion-l", migrated.Session.Bag.Shortcuts[0].Row[1]?.Id, "small-bag 换成大瓶药水");

            var stock = migrated.Session.Shops.Stock[0].Value;
            run.Equal(1, stock.Count, "货架上的骰子下架");
            run.Equal("healing-potion-m", stock[0].Instance.ItemId);

            var clean = MakeGame();
            run.True(ReferenceEquals(clean, SavedGameUpgrades.MigrateLegacyItems(clean)),
                "没有旧道具时原样返回同一份存档");
        });

        run.Case("会话状态抓取与恢复：金币、时间、背包、技能、队伍、任务簿往返", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            var skills = new StorySkillProgression(hero, ReadSkills(root));
            var campaign = JsonSerializer.Deserialize<CampaignContent>(
                File.ReadAllText(Path.Combine(root, "content", "campaign.json")))!;
            var journal = new QuestJournal(campaign);
            var session = new Session { Bag = hero.Bag, Hero = hero, Party = party, Skills = skills, Journal = journal };

            session.GainMoney(500);
            session.Advance(32100);
            hero.AddExperience(900);
            hero.Bag.Add("healing-potion-m", 2);
            skills.RestoreState(skills.CaptureState());
            session.Shops.EnterMap("shadow-camp");

            var captured = session.CapturePersistentState();
            run.Equal(500, captured.Money);
            run.Equal(32100L, captured.GameTimeMs);
            run.Equal("dark-knight", captured.ClassId);
            run.True(captured.Hero is not null && captured.Hero.Level == hero.Level);
            run.True(captured.Bag.Instances.Any(entry => entry.ItemId == "healing-potion-m"),
                "背包里的药水进了快照");
            run.True(captured.Party is not null, "名册进了快照");

            var json = JsonSerializer.Serialize(captured, SaveGameStore.JsonOptions);
            var roundTrip = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
            run.Equal(JsonSerializer.Serialize(roundTrip, SaveGameStore.JsonOptions), json, "会话快照 JSON 往返逐字一致");

            var (freshHero, freshParty) = ReadParty(root, "dark-knight");
            var freshSkills = new StorySkillProgression(freshHero, ReadSkills(root));
            var fresh = new Session
            {
                Bag = freshHero.Bag, Hero = freshHero, Party = freshParty,
                Skills = freshSkills, Journal = new QuestJournal(campaign),
            };
            fresh.RestoreState(roundTrip);
            run.Equal(500, fresh.Money);
            run.Equal(32100L, fresh.GameTimeMs);
            run.Equal(hero.Level, freshHero.Level, "等级跟着存档走");
            run.Equal(hero.Bag.Count("healing-potion-m"), freshHero.Bag.Count("healing-potion-m"),
                "药水数量跟着存档走");

            var recaptured = JsonSerializer.Serialize(fresh.CapturePersistentState(), SaveGameStore.JsonOptions);
            run.Equal(json, recaptured, "恢复后再抓一份与最初逐字一致");
        });

        run.Case("存档写出与读回：SaveSlots 全链路", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Party = party, Journal = new QuestJournal() };
            session.GainMoney(77);
            var summary = SaveGameStore.SaveSummary(session, "shadow-camp", "黑暗骑士团营地", "黑暗骑士", "p.png");
            var game = SaveGameStore.CaptureSaveGame(session, new JsonObject { ["note"] = "world" }, summary);
            run.Equal(SaveGameStore.SaveFormat, game.Format);
            run.True(game.Summary.SavedAt is not null, "写档时刻进了摘要");

            var storage = new MemorySaveStorage();
            var slots = new SaveSlots(storage);
            slots.Write(2, game);

            run.Equal("存档槽 3", SaveGameStore.SaveSlotLabel(2));
            run.Equal("自动存档", SaveGameStore.SaveSlotLabel(SaveSlotRef.Auto));

            var reading = slots.Inspect(2);
            run.True(reading is SlotReading.Ok ok, "写进去的槽能整份读回");
            var restored = ((SlotReading.Ok)reading).Game;
            run.Equal(77, restored.Session.Money);
            run.Equal("shadow-camp", restored.Summary.MapId);
            run.Equal("world", restored.World?["note"]?.GetValue<string>(), "世界 JSON 原样透传");

            var (freshHero, freshParty) = ReadParty(root, "dark-knight");
            var fresh = new Session
            {
                Bag = freshHero.Bag, Hero = freshHero, Party = freshParty, Journal = new QuestJournal(),
            };
            SaveGameStore.RestoreSaveGame(fresh, restored);
            run.Equal(77, fresh.Money, "读档后金币跟着存档走");
        });

        run.Case("场景快照校验：结构完整才收，坏档逐条拒绝", () =>
        {
            JsonObject Actor(string id = "entity:a", string facing = "south") => new()
            {
                ["id"] = id,
                ["actor"] = "kiyan",
                ["x"] = 10,
                ["y"] = 20,
                ["facing"] = facing,
                ["visible"] = true,
            };
            JsonObject Snapshot(params JsonNode?[] actors) => new()
            {
                ["map"] = "shadow-camp",
                ["actors"] = new JsonArray(actors),
            };

            SceneSnapshotRules.Validate(Snapshot(Actor()));
            SceneSnapshotRules.Validate(null);

            run.Throws(() => SceneSnapshotRules.Validate(new JsonObject { ["actors"] = new JsonArray() }),
                "缺少地图或对象列表");
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(Actor(), Actor())), "id 重复");
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(Actor(facing: "up"))), "facing 无效");
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(new JsonObject { ["id"] = "x" })), "actor 必须是非空字符串");

            var noVisible = Actor();
            noVisible.Remove("visible");
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(noVisible)), "visible 必须是布尔值");

            var badAlpha = Actor();
            badAlpha["alpha"] = 1.5;
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(badAlpha)), "alpha 必须在 0..1");

            var badClip = Actor();
            badClip["clip"] = "idle";
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(badClip)), "clip 必须以朝向结尾");

            var okClip = Actor();
            okClip["clip"] = "attack-east";
            okClip["alpha"] = 0.4;
            SceneSnapshotRules.Validate(Snapshot(okClip));

            var badAuthority = Actor();
            badAuthority["authority"] = "mystery";
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(badAuthority)), "authority 无效");

            var textX = Actor();
            textX["x"] = "10";
            run.Throws(() => SceneSnapshotRules.Validate(Snapshot(textX)), "x/y 必须是有限数字");
        });

        run.Case("演员实例查重与引用：来源键有优先级，重复可见演员在边界被拒", () =>
        {
            SceneActorSaved Actor(string id, string? worldEntityId = null, string? memberId = null,
                string? enemyKey = null, bool visible = true, bool? stageHidden = null, bool? removed = null) => new()
            {
                Id = id, Actor = "kiyan", X = 1, Y = 2, Facing = "south",
                Visible = visible, WorldEntityId = worldEntityId, MemberId = memberId,
                EnemyKey = enemyKey, StageHidden = stageHidden, Removed = removed,
            };

            run.Equal("world:chest-1", ActorCensus.InstanceKey(Actor("a", worldEntityId: "chest-1", memberId: "m")), "world 优先");
            run.Equal("member:m1", ActorCensus.InstanceKey(Actor("a", memberId: "m1", enemyKey: "e1")), "member 次之");
            run.Equal("enemy:e1", ActorCensus.InstanceKey(Actor("a", enemyKey: "e1")), "enemy 再次");
            run.Equal("story:a", ActorCensus.InstanceKey(Actor("a")), "剧情替身兜底");

            var duplicates = ActorCensus.DuplicateVisibleActors(
                [Actor("a", worldEntityId: "t1"), Actor("b", worldEntityId: "t1"),
                 Actor("ghost", worldEntityId: "t1", visible: false),
                 Actor("c", worldEntityId: "t1", stageHidden: true),
                 Actor("gone", worldEntityId: "t1", removed: true)]);
            run.True(duplicates.ContainsKey("world:t1") && duplicates["world:t1"].Count == 2, "只数可见的那两个");

            run.Equal(0, ActorCensus.DuplicateVisibleActors(
                [Actor("a", worldEntityId: "t1"), Actor("b", worldEntityId: "t2")]).Count, "不同实例不算重复");

            run.Throws(() => ActorCensus.AssertUnique(
                    [Actor("a", worldEntityId: "t1"), Actor("b", worldEntityId: "t1")], "剧情舞台"),
                "剧情舞台演员实例重复：world:t1 → a, b", "查重报在边界前缀上");

            run.Equal("world|m1|e1", ActorRef.Key(new ActorRef.World("m1", "e1")), "world 键带地图");
            run.Equal("combat|m1||e1", ActorRef.Key(new ActorRef.Combat("m1", null, "e1")), "无遭遇的 combat 键留空段");
            run.Equal("story|run-7|s1", ActorRef.Key(new ActorRef.Story("run-7", "s1")), "story 键带运行");

            var context = new ActorRefContext("m1", RunId: "run-7", EncounterId: "enc-1");
            run.Equal(ActorRef.Key(new ActorRef.Party("p1")),
                ActorRef.Key(ActorRefs.FromState(Actor("a", memberId: "p1", enemyKey: "e1"), context)), "队员优先于敌人");
            run.Equal(ActorRef.Key(new ActorRef.Combat("m1", "enc-1", "e1")),
                ActorRef.Key(ActorRefs.FromState(Actor("a", enemyKey: "e1", worldEntityId: "w1"), context)), "敌人优先于摆放");
            run.Equal(ActorRef.Key(new ActorRef.World("m1", "w1")),
                ActorRef.Key(ActorRefs.FromState(Actor("a", worldEntityId: "w1"), context)), "摆放再次");
            run.Equal(ActorRef.Key(new ActorRef.Story("run-7", "a")),
                ActorRef.Key(ActorRefs.FromState(Actor("a"), context)), "替身带运行");
            run.Equal("scene", ((ActorRef.Story)ActorRefs.FromState(Actor("a"),
                new ActorRefContext("m1"))).RunId, "无运行时替身用 scene");

            var scene = new SceneSnapshotSaved
            {
                Map = "m1",
                Actors = [Actor("a", worldEntityId: "t1"), Actor("b", worldEntityId: "t1")],
            };
            run.Throws(() => ActorCensus.AssertUnique(scene.Actors, "剧情场景快照"),
                "剧情场景快照演员实例重复", "快照边界同样拒");
        });

        run.Case("场景计划与差量：别名绑定、可见分组与 appear/update/remove", () =>
        {
            SceneActorSaved Actor(string id, string? worldEntityId = null, double x = 0,
                bool visible = true, bool? unpositioned = null) => new()
            {
                Id = id, Actor = "kiyan", X = x, Y = 0, Facing = "south",
                Visible = visible, WorldEntityId = worldEntityId, Unpositioned = unpositioned,
            };

            var scene = new SceneSnapshotSaved
            {
                Map = "m1",
                Actors = [Actor("a", worldEntityId: "w1", x: 1), Actor("b", worldEntityId: "w2", visible: false)],
            };

            // ① 计划：别名按演员 id 归组；不可见的演员不进可见分组。
            var plan = ScenePlans.Plan(scene, [("hero", "a"), ("lead", "a")], runId: "run-1");
            run.Equal(2, plan.Actors.Count, "计划收录全部演员");
            run.Equal("world|m1|w1", plan.Actors[0].RefKey, "计划里带引用键");
            run.Equal("hero,lead", string.Join(",", plan.Actors[0].Aliases), "别名归到同一演员");
            run.Equal(1, plan.Visible.Count, "可见演员进分组（单例也算）");
            run.Equal(1, plan.Visible["world|m1|w1"].Count, "单例分组只有它自己");

            run.Throws(() => ScenePlans.Assert(ScenePlans.Plan(new SceneSnapshotSaved
            {
                Map = "m1",
                Actors = [Actor("a", worldEntityId: "w1"), Actor("b", worldEntityId: "w1")],
            })), "场景计划演员实例重复：world|m1|w1 → a, b", "计划拒重复可见");

            run.Throws(() => ScenePlans.Assert(ScenePlans.Plan(scene, [("hero", "nobody")])),
                "场景计划绑定缺失：hero → nobody", "绑定指到存在的演员");
            run.Throws(() => ScenePlans.Assert(ScenePlans.Plan(scene, [("hero", "a"), ("lead", "a")])),
                "场景计划演员重复绑定：hero 与 lead → a", "一个演员至多一个别名");

            var before = new SceneSnapshotSaved
            {
                Map = "m1",
                Actors = [Actor("a", worldEntityId: "w1", x: 1), Actor("gone", worldEntityId: "w9")],
            };
            var after = new SceneSnapshotSaved
            {
                Map = "m1",
                Actors = [Actor("a", worldEntityId: "w1", x: 5), Actor("new", worldEntityId: "w3")],
            };
            var delta = SceneDiffs.Diff(before, after, runId: "run-1");
            run.Equal("m1", delta.Map, "差量带地图");
            run.Equal("update,appear,remove", string.Join(",", delta.Changes.Select(change => change.Kind)),
                "三种变化都在");
            run.Equal("world|m1|w1", ActorRef.Key(delta.Changes[0].Ref), "更新项带引用");
            run.Equal(1, delta.Changes[0].Before!.X, "更新项带基线");
            run.Equal(5, delta.Changes[0].After!.X, "更新项带现值");
            run.Equal("w9", delta.Changes[2].Before!.WorldEntityId, "移除项按基线顺序产出");

            var still = new SceneSnapshotSaved
            {
                Map = "m1",
                Actors =
                [
                    new SceneActorSaved
                    {
                        Id = "a", Actor = "kiyan", X = 1, Y = 0, Facing = "south", Visible = true,
                        WorldEntityId = "w1", Clip = "walk-east", Alpha = 0.5,
                    },
                    Actor("gone", worldEntityId: "w9"),
                ],
            };
            run.Equal(0, SceneDiffs.Diff(before, still).Changes.Count, "片段与透明度不进差量");

            run.Equal(0, SceneDiffs.Diff(before, before).Changes.Count, "基线自比零差量");
            run.Throws(() => SceneDiffs.Diff(before, new SceneSnapshotSaved
            {
                Map = "m1",
                Actors = [Actor("a", worldEntityId: "w1"), Actor("twin", worldEntityId: "w1")],
            }), "场景差量演员实例重复：world|m1|w1", "现值重复即拒绝");
        });

        run.Case("世界快照：临时伙伴的增益反应、周期效果和挂载动作保留具体参数", () =>
        {
            var conditions = new CombatConditionsState();
            conditions.Buffs["guest"] =
            [
                new StoredBuff
                {
                    Id = "counter", SourceId = "guest", Strength = 1, StackCount = 1,
                    RemainingMs = 500,
                    Effect = new BattleBuffEffect
                    {
                        DurationMs = 1000, TickMs = 100,
                        Reactions = [new ManaOnPhysicalSuccessReaction
                            { Kind = "mana-on-physical-success", Amount = 3, Effect = "spark" }],
                        Periodic = [new FixedDamageTick { Kind = "fixed-damage", Amount = 8 }],
                        OnApply = [new AddManaOnApply { Kind = "add-mana", Value = 9 }],
                    },
                },
            ];
            var node = JsonSerializer.SerializeToNode(new WorldSnapshotState { Conditions = conditions },
                SaveGameStore.JsonOptions);
            var effect = node?.Deserialize<WorldSnapshotState>(SaveGameStore.JsonOptions)
                ?.Conditions?.Buffs["guest"].Single().Effect ?? throw new Exception("丢失增益");
            run.True(effect.Reactions?.Single() is ManaOnPhysicalSuccessReaction { Amount: 3, Effect: "spark" });
            run.True(effect.Periodic.Single() is FixedDamageTick { Amount: 8 });
            run.True(effect.OnApply?.Single() is AddManaOnApply { Value: 9 });
        });

        run.Case("47 版旧档：增益缺失动作参数仍能读回，保留有效反应、持续时间和原档", () =>
        {
            var old = MakeGame();
            old.Format = 47;
            old.World = JsonNode.Parse("""
                {"conditions":{"buffs":{"guest":[{"id":"counter","sourceId":"guest","strength":1,
                "stackCount":1,"remainingMs":500,"effect":{"durationMs":1000,"tickMs":100,
                "reactions":[{"kind":"weapon-block-counter"},{"kind":"physical-success-threat"}],
                "periodic":[{"kind":"fixed-damage"}],"onApply":[{"kind":"add-mana"}]}}]}}}
                """);
            var current = SavedGameUpgrades.Upgrade(old);
            run.Equal(SaveGameStore.SaveFormat, current.Format);
            var buff = current.World?.Deserialize<WorldSnapshotState>(SaveGameStore.JsonOptions)
                ?.Conditions?.Buffs["guest"].Single() ?? throw new Exception("丢失旧档增益");
            run.Equal(500d, buff.RemainingMs);
            run.True(buff.Effect.Reactions?.Single() is PhysicalSuccessThreatReaction);
            run.Equal(0, buff.Effect.Periodic.Count);
            run.Equal(0, buff.Effect.OnApply?.Count ?? -1);
            run.True(old.World?.ToJsonString().Contains("weapon-block-counter") == true);
        });

        run.Case("世界快照：掷骰结果、场景与音轨随存档往返", () =>
        {
            var state = new WorldSnapshotState
            {
                Location = new WorldLocationSaved { Map = "shadow-camp", X = 1, Y = 2, Facing = "east" },
                GeneratedEntities =
                [
                    new MapEntity { Id = "spawn-1", Actor = "chest-wood", X = 3, Y = 4, Flip = true },
                ],
                Scene = new SceneSnapshotSaved
                {
                    Map = "shadow-camp",
                    Actors =
                    [
                        new SceneActorSaved
                        {
                            Id = "entity:spawn-1", Actor = "chest-wood", WorldEntityId = "spawn-1",
                            Authority = "static", X = 3, Y = 4, Facing = "east", Visible = false, Alpha = 0.5,
                        },
                    ],
                },
                Audio = new StoryAudioSaved { Music = "bgm-camp" },
                FocusTargetId = "enemy-7",
                DamageCount = 3,
            };

            var json = JsonSerializer.SerializeToNode(state, SaveGameStore.JsonOptions)!.ToJsonString();
            run.True(json.Contains("\"generatedEntities\""), "掷骰结果进档");
            run.True(json.Contains("\"scene\""), "场景快照进档");
            run.True(json.Contains("\"audio\""), "音轨进档");
            run.True(json.Contains("\"focusTargetId\""), "锁定目标进档");
            run.True(json.Contains("\"damageCount\""), "受击计数进档");

            var read = JsonSerializer.Deserialize<WorldSnapshotState>(json, SaveGameStore.JsonOptions)!;
            run.Equal(1, read.GeneratedEntities?.Count ?? -1);
            run.Equal("spawn-1", read.GeneratedEntities![0].Id);
            run.True(read.GeneratedEntities[0].Flip, "翻转标记跟着摆放走");
            run.Equal("static", read.Scene!.Actors[0].Authority);
            run.Equal(0.5, read.Scene.Actors[0].Alpha ?? -1);
            run.Equal("bgm-camp", read.Audio?.Music);
            run.Equal("enemy-7", read.FocusTargetId, "锁定目标读回来还是它");
            run.Equal(3, read.DamageCount ?? -1, "受击计数读回来还是 3");
            run.True(read.HasWorld, "带场景的世界快照算「有世界内容」");

            var legacy = JsonSerializer.Deserialize<WorldSnapshotState>(
                "{\"location\":{\"map\":\"m\",\"x\":0,\"y\":0,\"facing\":\"south\"}}", SaveGameStore.JsonOptions)!;
            run.True(legacy.FocusTargetId is null && legacy.DamageCount is null, "旧档两项缺失时为空");

            // 只有落点的旧格式占位不算内容，读档时不该触发恢复。
            run.False(new WorldSnapshotState().HasWorld);

            // 自己写出来的场景必须过得了自己的校验（JSON 口径一致）。
            SceneSnapshotRules.Validate(JsonNode.Parse(json)!["scene"]);
        });

        run.Case("读档校验世界载荷：掷骰结果、场景落点与音轨逐项把关", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("      跳过：没找到 public/content");
                return;
            }

            var world = JsonSerializer.Deserialize<WorldIndex>(
                File.ReadAllText(Path.Combine(root, "content", "world.json")))!;
            var classes = JsonSerializer.Deserialize<StoryClassCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "story-classes.json")))!;
            var map = world.Maps[0];
            var actor = world.Actors.Keys.First();

            SaveGame Game(JsonObject payload) => new()
            {
                Format = SaveGameStore.SaveFormat,
                Summary = new SaveSummary { ClassId = classes.Classes[0].Id, MapId = map.Id, Level = 1 },
                Session = new SessionState(),
                World = payload,
            };

            JsonObject Payload(string? mapId = null, string? entityActor = null, int playerX = 100,
                int? sceneX = null, string facing = "south", bool scene = true, bool audio = true)
            {
                mapId ??= map.Id;
                var payload = new JsonObject
                {
                    ["location"] = new JsonObject
                    {
                        ["map"] = mapId, ["x"] = playerX, ["y"] = 200, ["facing"] = facing,
                    },
                    ["generatedEntities"] = new JsonArray(new JsonObject
                    {
                        ["id"] = "spawn-1", ["actor"] = entityActor ?? actor, ["x"] = 40, ["y"] = 60,
                    }),
                };
                if (scene)
                    payload["scene"] = new JsonObject
                    {
                        ["map"] = mapId,
                        ["actors"] = new JsonArray(new JsonObject
                        {
                            ["id"] = "player", ["actor"] = actor, ["x"] = sceneX ?? playerX, ["y"] = 200,
                            ["facing"] = facing, ["visible"] = true,
                        }),
                    };
                if (audio) payload["audio"] = new JsonObject { ["music"] = "bgm-camp" };
                return payload;
            }

            run.Equal(map.Id, SavedGameUpgrades.PrepareSavedGame(Game(Payload()), classes, world).MapId,
                "完整载荷能读回");

            var legacy = Payload(scene: false, audio: false);
            legacy.Remove("generatedEntities");
            run.Equal(map.Id, SavedGameUpgrades.PrepareSavedGame(Game(legacy), classes, world).MapId,
                "旧档缺世界载荷也能读回");

            run.Throws(() => SavedGameUpgrades.PrepareSavedGame(Game(Payload(entityActor: "no-such-actor")), classes, world),
                "存档记录的地图人物无效", "摆放引用了不存在的角色");
            run.Throws(() =>
            {
                var payload = Payload();
                var duplicate = (JsonObject)payload["generatedEntities"]![0]!.DeepClone();
                duplicate["id"] = "spawn-1";
                ((JsonArray)payload["generatedEntities"]!).Add(duplicate);
                SavedGameUpgrades.PrepareSavedGame(Game(payload), classes, world);
            }, "存档记录的地图人物无效", "摆放 id 重复");
            run.Throws(() => SavedGameUpgrades.PrepareSavedGame(Game(Payload(mapId: "no-such-map")), classes, world),
                "存档记录的地图或位置无效", "落点地图不存在");
            run.Throws(() => SavedGameUpgrades.PrepareSavedGame(Game(Payload(sceneX: 140)), classes, world),
                "存档场景与主角位置不一致", "场景里的主角不在落点上");
            run.Throws(() =>
            {
                var payload = Payload();
                payload["scene"]!["actors"] = new JsonArray(new JsonObject
                {
                    ["id"] = "player", ["actor"] = actor, ["x"] = 100, ["y"] = 200,
                    ["facing"] = "up", ["visible"] = true,
                });
                SavedGameUpgrades.PrepareSavedGame(Game(payload), classes, world);
            }, "剧情场景快照格式无效：actors[0].facing 无效", "场景结构坏掉");
            run.Throws(() =>
            {
                var payload = Payload();
                payload["audio"] = new JsonObject { ["music"] = "" };
                SavedGameUpgrades.PrepareSavedGame(Game(payload), classes, world);
            }, "存档记录的音轨无效", "空音轨名");
        });

        run.Case("40 版旧档升到 41：世界载荷原样保留，只推进版本号", () =>
        {
            var game = MakeGame();
            game.Format = 40;
            game.World = new JsonObject { ["location"] = new JsonObject { ["map"] = "shadow-camp" } };

            var upgraded = SavedGameUpgrades.Upgrade(game);
            run.Equal(SaveGameStore.SaveFormat, upgraded.Format);
            run.Equal("shadow-camp", upgraded.World?["location"]?["map"]?.GetValue<string>(),
                "没有新载荷的旧档照样原样搬");
        });

        run.Case("剧情事件进度随存档往返：读档后一次性事件不再重演", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            // ① 名单本身：覆盖而不是累加——读档前那份进程内标记必须清掉。
            var journal = new QuestJournal();
            journal.MarkEventStarted("event-a");
            journal.MarkEventDone("event-b");
            var state = journal.CaptureEvents();
            run.Equal("event-a", string.Join(',', state.Started), "开演名单");
            run.Equal("event-b", string.Join(',', state.Done), "播完名单");

            var restoredJournal = new QuestJournal();
            restoredJournal.MarkEventDone("event-stale");
            restoredJournal.RestoreEvents(state);
            run.True(restoredJournal.EventStarted("event-a"), "开演过的照旧算开演");
            run.True(restoredJournal.EventDone("event-b"), "播完的照旧算播完");
            run.False(restoredJournal.EventDone("event-stale"), "读档前的旧标记被清掉");
            run.Equal("completed", restoredJournal.EventStatus("event-b"));

            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Party = party, Journal = journal };
            var summary = SaveGameStore.SaveSummary(session, "shadow-camp", "黑暗骑士团营地", "黑暗骑士", "p.png");
            var json = JsonSerializer.Serialize(
                SaveGameStore.CaptureSaveGame(session, null, summary), SaveGameStore.JsonOptions);
            run.True(json.Contains("\"storyEvents\""), "存档里带上事件进度");

            var read = JsonSerializer.Deserialize<SaveGame>(json, SaveGameStore.JsonOptions)!;
            var (freshHero, freshParty) = ReadParty(root, "dark-knight");
            var fresh = new Session
            {
                Bag = freshHero.Bag, Hero = freshHero, Party = freshParty, Journal = new QuestJournal(),
            };
            SaveGameStore.RestoreSaveGame(fresh, read);
            run.True(fresh.Journal!.EventDone("event-b"), "读档后事件仍是播完");
            run.True(fresh.Journal!.EventStarted("event-a"), "读档后事件仍是开演过");

            var legacy = JsonNode.Parse(json)!.AsObject();
            legacy["format"] = 38;
            legacy["session"]!.AsObject().Remove("storyEvents");
            var legacyGame = SavedGameUpgrades.Upgrade(
                JsonSerializer.Deserialize<SaveGame>(legacy.ToJsonString(), SaveGameStore.JsonOptions)!);
            run.Equal(SaveGameStore.SaveFormat, legacyGame.Format, "38 版旧档能读");
            run.Null(legacyGame.Session.StoryEvents, "旧档没有事件进度");

            var (legacyHero, legacyParty) = ReadParty(root, "dark-knight");
            var legacySession = new Session
            {
                Bag = legacyHero.Bag, Hero = legacyHero, Party = legacyParty, Journal = new QuestJournal(),
            };
            SaveGameStore.RestoreSaveGame(legacySession, legacyGame);
            run.False(legacySession.Journal!.EventDone("event-b"), "旧档读回后事件表为空");
        });

        run.Case("手动槽按写入时间倒序，空槽与坏档排后面、按槽号稳定排列", () =>
        {
            var storage = new MemorySaveStorage();
            var slots = new SaveSlots(storage);
            var old1 = MakeGame(); old1.Summary.SavedAt = 1000;
            var newest = MakeGame(); newest.Summary.SavedAt = 9000;
            var mid = MakeGame(); mid.Summary.SavedAt = 5000;
            slots.Write(5, old1);
            slots.Write(2, newest);
            slots.Write(9, mid);
            storage.Items[SaveSlots.DefaultPrefix + ".slot0"] = "不是JSON";

            var order = SaveBoard.NewestFirstSlots(slot => slots.Peek(slot));
            run.Equal("2,9,5,0,1,3,4,6,7,8", string.Join(',', order), "最新的排最前，空槽与坏档按槽号垫底");
        });

        run.Case("行标题：自动槽固定，手动槽用自定义名或默认；时间按本地时区补零", () =>
        {
            run.Equal("自动存档", SaveBoard.RowTitle(SaveSlotRef.Auto, new SlotSummaryReading.Empty()));
            var named = new SaveSummary { Name = "骑士团", MapId = "m" };
            run.Equal("骑士团", SaveBoard.RowTitle(3, new SlotSummaryReading.Ok(named)));
            var unnamed = new SaveSummary { MapId = "m" };
            run.Equal("存档槽 4", SaveBoard.RowTitle(3, new SlotSummaryReading.Ok(unnamed)));
            run.Equal("存档槽 4", SaveBoard.RowTitle(3, new SlotSummaryReading.Empty()));

            var at = new DateTimeOffset(2026, 10, 19, 21, 4, 0, DateTimeOffset.Now.Offset).ToUnixTimeMilliseconds();
            run.Equal("2026-10-19 21:04", SaveBoard.FormatSavedAt(at));
            run.Equal("", SaveBoard.FormatSavedAt(null));
        });

        run.Case("存档行：删除叉骑在行框右上角，主命中区让开它", () =>
        {
            // 删除叉取存档槽图集（图组 88）右上角那枚圆钮，实测 57×57：
            // 距行框右缘、上边各 10 像素，所以左缘 = 668 − 57 − 10 = 601。
            run.Equal(57, SaveBoard.DeleteSize);
            run.Equal(10, SaveBoard.DeleteInset);
            run.Equal(601, SaveBoard.DeleteLeft);
            run.True(SaveBoard.DeleteLeft + SaveBoard.DeleteSize <= SaveBoard.PanelWidth, "叉不越出行框右边");

            var mainWidth = SaveBoard.DeleteLeft - SaveBoard.RowInset;
            run.Equal(584, mainWidth);
            run.True(mainWidth > SaveBoard.RowWidth / 2, "主命中区仍盖住大半行");
            run.True(SaveBoard.DeleteLeft <= SaveBoard.RowInset + mainWidth, "主命中区与删除叉之间不留缝");
        });

        run.Case("融合器：顶部五类互不遮挡，配方可见六行，目标和材料不压操作区", () =>
        {
            var frame = CraftingLayouts.LeftFrame;
            var previousEnd = MenuTabs.FirstX + MenuTabs.Width;
            for (var index = 0; index < 5; index++)
            {
                var tab = CraftingLayouts.Category(index);
                run.True(tab.X >= previousEnd && tab.Y + tab.Height <= 172f, "分类与上一枚圆章及下方配方分开");
                previousEnd = tab.X + tab.Width;
            }
            run.True(previousEnd <= 920f, "末项不挡关闭按钮");
            var recipes = CraftingLayouts.Recipes;
            run.True(recipes.Area.Height >= recipes.RowHeight * 6, "一次显示六行配方");
            run.True(recipes.Area.X >= frame.X && recipes.Area.X + recipes.Area.Width <= frame.X + frame.Width &&
                recipes.Area.Y + recipes.Area.Height <= frame.Height, "配方列表不越出左框");
            var slot = CraftingLayouts.Target.Slot;
            var materials = CraftingLayouts.Materials;
            var craft = CraftingLayouts.CraftButton;
            run.True(slot.Y + slot.Height <= materials.Y, "合成格在材料组上方");
            run.True(materials.Y + materials.SlotSize <= CraftingLayouts.Cost.Y, "材料格不压花费行");
            run.True(materials.Y + materials.SlotSize <= craft.Y, "材料组在组合钮上方");
            run.True(CraftingLayouts.Cost.Y + CraftingLayouts.Cost.CoinHeight <= craft.Y,
                "花费行在组合钮上方");
            run.True(craft.Y + craft.Height <= frame.Height, "组合钮贴到左框底边以内");

            run.Equal(380f, 3f * materials.Stride + materials.SlotSize);

            var prev = CraftingLayouts.TargetPrev;
            var next = CraftingLayouts.TargetNext;
            run.True(prev.X + prev.Width <= slot.X, "左三角在格子左侧");
            run.True(next.X >= slot.X + slot.Width, "右三角在格子右侧");
            run.True(prev.Y + prev.Height <= materials.Y, "三角不压材料组");
            run.Equal(prev.Width, next.Width);

            var batch = CraftingLayouts.Batch;
            run.True(materials.Y + materials.SlotSize <= batch.Y, "批量行不压材料组");
            run.True(batch.Y + batch.Height <= craft.Y, "批量行不压组合钮");
            run.Equal(craft.X, batch.X);
            run.Equal(craft.Width, batch.Width);
            run.True(batch.StepperWidth - batch.Step * 2f >= batch.TextSize * 4f, "加减按钮之间放得下材料不足");
            run.True(batch.MaxX > batch.X + batch.StepperWidth, "最大按钮和加号留有间距");
            run.Equal(craft.X + craft.Width, batch.MaxX + batch.MaxWidth);
            run.Equal(frame.X + frame.Width / 2f, craft.X + craft.Width / 2f);
        });

        run.Case("背包翻页：每页四列四行（一页铺满网格），页码与格位区间夹取正确", () =>
        {
            run.Equal(4, InventoryPaging.Columns);
            run.Equal(4, InventoryPaging.Rows);
            run.Equal(16, InventoryPaging.PageSize);

            // 四行放得下：前三行各占一个行距（83），最后一行只占格子本身（74）→ 323，正好是网格高。
            // 不能拿「行距 × 4 = 332」当占用高度，那 9 像素是格间距，不是最后一行的高度。
            run.Equal(323f, InventoryPaging.GridHeight(ItemLayout.SlotStride, ItemLayout.SlotSize));
            run.Equal(BagLayouts.Create().Grid.Height,
                InventoryPaging.GridHeight(ItemLayout.SlotStride, ItemLayout.SlotSize));

            run.Equal(1, InventoryPaging.PageCount(0));
            run.Equal(1, InventoryPaging.PageCount(16));
            run.Equal(2, InventoryPaging.PageCount(17));
            run.Equal(2, InventoryPaging.PageCount(32));
            run.Equal(3, InventoryPaging.PageCount(33));

            run.Equal(0, InventoryPaging.ClampPage(-3, 17));
            run.Equal(1, InventoryPaging.ClampPage(9, 17));
            run.Equal(0, InventoryPaging.ClampPage(0, 0));

            run.Equal((0, 16), InventoryPaging.Range(0, 17));
            run.Equal((16, 17), InventoryPaging.Range(1, 17));
            run.Equal((0, 0), InventoryPaging.Range(0, 0));

            run.Equal(0, InventoryPaging.PageOf(0));
            run.Equal(0, InventoryPaging.PageOf(15));
            run.Equal(1, InventoryPaging.PageOf(16));
            run.Equal(1, InventoryPaging.PageOf(31));
            run.Equal(0, InventoryPaging.PageOf(-5));

            run.Equal("第 1 / 2 页", InventoryPaging.Label(0, 17));
            run.Equal("第 2 / 2 页", InventoryPaging.Label(1, 17));
            run.Equal("第 1 / 1 页", InventoryPaging.Label(7, 0));
        });

        run.Case("读档准备：升级+旧道具迁移，职业与落点校验", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var storyClasses = JsonSerializer.Deserialize<StoryClassCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "story-classes.json")))!;
            var world = JsonSerializer.Deserialize<WorldIndex>(
                File.ReadAllText(Path.Combine(root, "content", "world.json")))!;
            var firstMap = world.Maps[0];

            var alien = MakeGame();
            alien.Summary.ClassId = "no-such-class";
            alien.World = new JsonObject { ["location"] = new JsonObject { ["map"] = firstMap.Id, ["x"] = 100, ["y"] = 100, ["facing"] = "south" } };
            run.Throws(() => SavedGameUpgrades.PrepareSavedGame(alien, storyClasses, world), "存档记录的职业在当前内容里不存在");

            var badMap = MakeGame();
            badMap.Summary.ClassId = storyClasses.Classes[0].Id;
            badMap.Summary.MapId = "no-such-map";
            badMap.World = new JsonObject { ["location"] = new JsonObject { ["map"] = "no-such-map", ["x"] = 1, ["y"] = 1, ["facing"] = "south" } };
            run.Throws(() => SavedGameUpgrades.PrepareSavedGame(badMap, storyClasses, world), "存档记录的地图或位置无效");

            var badFacing = MakeGame();
            badFacing.Summary.ClassId = storyClasses.Classes[0].Id;
            badFacing.Summary.MapId = firstMap.Id;
            badFacing.World = new JsonObject { ["location"] = new JsonObject { ["map"] = firstMap.Id, ["x"] = 1, ["y"] = 1, ["facing"] = "up" } };
            run.Throws(() => SavedGameUpgrades.PrepareSavedGame(badFacing, storyClasses, world), "存档记录的地图或位置无效");

            var good = MakeGame();
            good.Summary.ClassId = storyClasses.Classes[0].Id;
            good.Summary.MapId = firstMap.Id;
            good.World = new JsonObject { ["location"] = new JsonObject { ["map"] = firstMap.Id, ["x"] = 123.5, ["y"] = 66, ["facing"] = "north" } };
            var prepared = SavedGameUpgrades.PrepareSavedGame(good, storyClasses, world);
            run.Equal(SaveGameStore.SaveFormat, prepared.Game.Format, "升级到当前版本");
            run.Equal(firstMap.Id, prepared.MapId);
            run.Equal(123.5, prepared.X);
            run.Equal("north", prepared.Facing);
            run.Equal(firstMap.Id, prepared.Map.Id);
        });
    }
}
