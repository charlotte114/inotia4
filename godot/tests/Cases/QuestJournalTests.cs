namespace Inotia4.Domain.Tests;

using static TestData;

internal static class QuestJournalTests
{
    public static void Register(Harness run)
    {
        run.Case("接取容量：10 个可见任务限制支线，45 个在册任务限制所有接取", () =>
        {
            var campaign = new CampaignContent
            {
                QuestGroups = JsonSerializer.SerializeToElement(new[]
                {
                    new { id = "side", title = "支线", kind = "side", questIds = new[] { "q9", "q10", "q11" } },
                }),
                Quests = Enumerable.Range(0, 46).Select(index => new QuestDefinition
                {
                    Id = $"q{index}", Title = $"任务{index}", Hidden = index >= 13,
                    Completion = index == 0 ? "talk" : "story",
                    OnAcceptItems = index == 10 ? [new QuestHandover { Item = "note", Quantity = 1 }] : [],
                }).ToArray(),
            };
            var bag = new Bag(() => { }, CatalogOf(("note", Def("纸条", "material"))));
            var journal = new QuestJournal(campaign) { Bag = bag };
            for (var index = 0; index < 9; index++) run.True(journal.Accept($"q{index}"));
            run.True(journal.Accept("q13", "script"), "隐藏任务不占用可见名额");
            run.True(journal.Accept("q9"), "9 个可见任务时仍能接支线");
            run.False(journal.Accept("q10"), "可见主线和待交付任务一并计数");
            run.Equal(0, bag.Count("note"), "拒绝接取不能发任务物品");
            run.True(journal.Accept("q12"), "主线不受 10 个可见任务限制");
            run.True(journal.Accept("q10", "script"), "演出可越过可见上限");
            for (var index = 14; index < 45; index++) run.True(journal.Accept($"q{index}", "script"));
            run.Equal(44, journal.RunningQuestIds.Count);
            run.True(journal.Accept("q45", "script"));
            run.Equal(45, journal.RunningQuestIds.Count);
            run.False(journal.Accept("q11", "script"), "演出也不得超过在册上限");
            journal.Apply(QuestCommand.Accept("q0", source: "script"));
            run.Equal(QuestStatus.Ready, journal.StatusOf("q0"));
            run.True(journal.Complete("q0"));
            run.True(journal.Accept("q11", "script"), "完成后释放名额");
        });

        run.Case("接取任务：talk 类当场可交付，其它类留在进行中并发放任务道具", () =>
        {
            var campaign = new CampaignContent
            {
                Quests =
                [
                    new QuestDefinition
                    {
                        Id = "talk-quest", Title = "只说话", Completion = "talk",
                        OnAcceptItems = [new QuestHandover { Item = "note", Quantity = 1 }],
                    },
                    new QuestDefinition
                    {
                        Id = "kill-quest", Title = "要打怪", Completion = "all",
                        Goals = [new QuestGoal { Id = "g", Kind = "defeat", Target = "wolf", Quantity = 1 }],
                    },
                ],
            };
            var catalog = CatalogOf(("note", Def("纸条", "material")));
            var bag = new Bag(() => { }, catalog);
            var journal = new QuestJournal(campaign) { Bag = bag };

            run.True(QuestRules.Accept(campaign, journal, bag, "talk-quest"));
            run.Equal(QuestStatus.Ready, journal.StatusOf("talk-quest"), "talk 类接取即达成，只差一次对话");
            run.Equal(1, bag.Count("note"), "接取时发的任务道具要进背包");

            QuestRules.Accept(campaign, journal, bag, "kill-quest");
            run.Equal(QuestStatus.Active, journal.StatusOf("kill-quest"), "有目标的任务仍从进行中开始");
            run.False(QuestRules.Accept(campaign, journal, bag, "kill-quest"), "已接的任务不会重复接取");
        });

        run.Case("任务簿：条件未满足锁定，前置完成后自动可接", () =>
        {
            var campaign = new CampaignContent
            {
                Quests =
                [
                    new QuestDefinition { Id = "first", Title = "第一步", Completion = "story" },
                    new QuestDefinition
                    {
                        Id = "second", Title = "第二步", Completion = "story",
                        AvailableWhen = JsonDocument.Parse(
                            """{"type":"quest","quest":"first","status":"completed"}""").RootElement,
                    },
                ],
            };
            var journal = new QuestJournal(campaign);

            run.Equal(QuestStatus.Locked, journal.StatusOf("second"), "前置没完成时是锁定");
            run.False(journal.Accept("second", "script"), "锁定的任务接不了");

            journal.Accept("first", "script");
            journal.Ready("first");
            journal.Complete("first");
            run.Equal(QuestStatus.Available, journal.StatusOf("second"), "前置完成后自动解锁");
            run.True(journal.Accept("second", "script"));
        });

        run.Case("任务簿：内部任务只能由剧情授予", () =>
        {
            var campaign = new CampaignContent
            {
                Quests = [new QuestDefinition { Id = "hidden", Title = "内部", Completion = "internal" }],
            };
            var journal = new QuestJournal(campaign);

            run.Equal(QuestStatus.Locked, journal.StatusOf("hidden"), "内部任务永远不进可接");
            run.False(journal.Visible("hidden"), "内部任务不可见");
            run.False(journal.Accept("hidden", "interaction"), "NPC 给不了内部任务");
            run.True(journal.Accept("hidden", "script"), "剧情可以授予");
            run.Equal(QuestStatus.Active, journal.StatusOf("hidden"));
        });

        run.Case("任务簿：事实按来源序号去重，characterId 优先比对", () =>
        {
            var campaign = new CampaignContent
            {
                Quests =
                [
                    new QuestDefinition
                    {
                        Id = "talker", Title = "找人说话", Completion = "all",
                        Goals = [new QuestGoal { Id = "g", Kind = "talk", Target = "guard", CharacterId = "npc-guard", Quantity = 2 }],
                    },
                ],
            };
            var journal = new QuestJournal(campaign);
            journal.Accept("talker", "script");

            run.Equal(1, journal.EmitFact("talk", "guard", "talk").ItemGrants.Count + journal.GoalCount("talker", "g"),
                "第一次说话记一格");
            run.Equal(1, journal.GoalCount("talker", "g"));

            journal.Apply(QuestCommand.EmitFact(new QuestFact
            {
                Kind = "talk", Target = "guard",
                Occurrence = new QuestFactOrigin("talk", 1),
            }));
            run.Equal(1, journal.GoalCount("talker", "g"), "旧序号不再计数");

            journal.Apply(QuestCommand.EmitFact(new QuestFact
            {
                Kind = "talk", Target = "guard", CharacterId = "npc-other",
                Occurrence = new QuestFactOrigin("talk", 2),
            }));
            run.Equal(1, journal.GoalCount("talker", "g"), "characterId 不符不计数");

            journal.Apply(QuestCommand.EmitFact(new QuestFact
            {
                Kind = "talk", Target = "guard", CharacterId = "npc-guard",
                Occurrence = new QuestFactOrigin("talk", 3),
            }));
            run.Equal(QuestStatus.Ready, journal.StatusOf("talker"), "集齐就转可交付");
        });

        run.Case("任务簿：重复任务结一轮后回到锁定并清空计数", () =>
        {
            var campaign = new CampaignContent
            {
                Quests =
                [
                    new QuestDefinition
                    {
                        Id = "daily", Title = "每日狩猎", Completion = "all", Repeat = true,
                        Goals = [new QuestGoal { Id = "g", Kind = "defeat", Target = "wolf", Quantity = 1 }],
                    },
                ],
            };
            var journal = new QuestJournal(campaign);
            var tracker = new QuestTracker(campaign, journal);

            journal.Accept("daily", "script");
            tracker.ReportDefeat("wolf");
            run.Equal(QuestStatus.Ready, journal.StatusOf("daily"));

            journal.Complete("daily");
            // 结算把它写回锁定，随后 refresh 因为条件允许又放回「可接」。
            run.Equal(QuestStatus.Available, journal.StatusOf("daily"), "结完一轮又能接");
            run.False(journal.RunningQuestIds.Contains("daily"), "已移出运行池");
            run.Equal(0, journal.GoalCount("daily", "g"), "计数清零");
            run.Equal(1, journal.CompletedCycles("daily"), "完成过一轮");

            run.True(journal.Accept("daily", "script"));
            run.Equal(QuestStatus.Active, journal.StatusOf("daily"));
            run.Equal(1, journal.Book.State("daily")!.Cycle, "周期加一");
        });

        run.Case("开放之符文：13 组只转可交付，读档不退回收集状态，正常交付一次", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Party = party };
            var journal = new QuestJournal(campaign) { Session = session, Bag = hero.Bag };
            session.Journal = journal;
            int[] starts = [373, 376, 379, 391, 394, 397, 417, 420, 423, 434, 437, 440, 482];
            run.False(DungeonRune.Use(journal, "native-group-183"));
            hero.Bag.Add(ItemUseRules.AbsoluteRune, starts.Length);
            run.False(DungeonRune.CanClear(journal, "native-group-183"));
            var rune = hero.Bag.Entries.Single(entry => entry.ItemId == ItemUseRules.AbsoluteRune);
            var count = starts.Length;
            foreach (var start in starts)
            {
                var first = $"quest-{start}";
                var group = campaign.GroupTable.Single(g => g.QuestIds.Contains(first));
                run.True(journal.Accept(first, "script"));
                if (start == 373)
                {
                    hero.Bag.SetLocked(rune.Id, true);
                    run.False(DungeonRune.Use(journal, group.Id));
                    hero.Bag.SetLocked(rune.Id, false);
                    run.False(DungeonRune.Use(journal, "native-group-184"), "不能使用别组的入口");
                }
                if (start == 376) run.True(journal.Accept("quest-377", "script"));
                run.True(DungeonRune.CanClear(journal, group.Id));
                run.Null(journal.Book.AbandonTarget(group), "额外地下城是主线，不能在任务页放弃");
                run.True(DungeonRune.Use(journal, group.Id), $"未能使用 {first}");
                run.Equal(QuestStatus.Ready, journal.StatusOf(first));
                if (start != 482) run.Equal(QuestStatus.Ready, journal.StatusOf($"quest-{start + 1}"));
                run.False(DungeonRune.Use(journal, group.Id), "可交付后不能再扣一枚");
                run.Equal(--count, hero.Bag.Count(ItemUseRules.AbsoluteRune));
            }

            run.Equal(0, journal.Receipts.Count);
            run.Equal(0, session.Money);
            run.Equal(0, hero.Bag.Count("memory-pieces"));
            run.False(journal.Accepted("quest-459"));
            run.False(journal.Accepted("quest-472"));
            var saved = session.CaptureState();
            run.False(journal.Abandon(campaign.GroupTable.Single(g => g.Id == "native-group-183"), "quest-373"));
            journal.Reset("quest-373");
            run.True(journal.Accept("quest-373", "script"));
            run.Equal(QuestStatus.Active, journal.StatusOf("quest-373"), "新一轮不能沿用上次达成");
            run.False(DungeonRune.Use(journal, "native-group-183"), "符文不足");
            hero.Bag.Add(ItemUseRules.AbsoluteRune, 2);
            run.True(DungeonRune.Use(journal, "native-group-183"));
            run.False(DungeonRune.Use(journal, "native-group-183"));
            run.Equal(1, hero.Bag.Count(ItemUseRules.AbsoluteRune), "脚本重置后重新达成也只扣一次");
            session.RestoreState(saved);
            journal.Refresh();
            run.Equal(QuestStatus.Ready, journal.StatusOf("quest-373"));
            run.True(NpcInteraction.Settle(campaign, journal, "quest-373") is not null);
            run.Null(NpcInteraction.Settle(campaign, journal, "quest-373"));
            run.Equal(1, journal.Receipts.Count);
            run.True(session.Money > 0);
        });

        run.Case("放弃任务：按接取顺序只放弃一段，收回指定物品，重接时重新生成", () =>
        {
            var campaign = new CampaignContent
            {
                QuestGroups = JsonSerializer.SerializeToElement(new[]
                {
                    new { id = "side", title = "支线", kind = "side", questIds = new[] { "later", "first", "hidden" } },
                    new { id = "main", title = "主线", kind = "main", questIds = new[] { "main" } },
                }),
                Quests =
                [
                    new() { Id = "main", Giver = "king", Completion = "story" },
                    new() { Id = "hidden", Giver = "fox", Completion = "talk", Hidden = true },
                    new() { Id = "later", Giver = "fox", Completion = "talk" },
                    new()
                    {
                        Id = "first", Giver = "fox", Completion = "all",
                        Goals = [new QuestGoal { Id = "g", Kind = "item", Target = "gem", Quantity = 3 }],
                        OnAcceptItems = [new QuestHandover { Item = "note", Quantity = 2 }],
                        HandoverItems = [new QuestHandover { Item = "note", Quantity = 1 },
                            new QuestHandover { Item = "gem", Quantity = 3 }],
                    },
                ],
            };
            var bag = new Bag(() => { }, CatalogOf(("note", Def("纸条", "material")), ("gem", Def("宝石", "material"))));
            var session = new Session { Bag = bag };
            var journal = new QuestJournal(campaign) { Bag = bag, Session = session };
            session.Journal = journal;
            var group = campaign.GroupTable[0];
            foreach (var id in new[] { "main", "hidden", "first", "later" }) run.True(journal.Accept(id, "script"));
            bag.Add("gem", 2);
            bag.Add("note");
            session.QuestItems.Enter("field", 1, [new QuestItemSpawn { Id = "spawn", Quest = "first", Item = "gem" }],
                session.GroundLoot);
            session.QuestItems.Advance(1, _ => true, session.GroundLoot);
            run.Equal(1, session.GroundLoot.CaptureState().Drops.Count);
            run.Null(journal.Book.AbandonTarget(campaign.GroupTable[1]));
            run.Equal("first", journal.Book.AbandonTarget(group)?.Id);
            run.False(journal.Abandon(group, "later"), "不能误删同组另一段");
            run.Equal(3, bag.Count("note"));
            run.True(journal.Abandon(group, "first"));
            run.Equal(1, bag.Count("note"), "已有的额外一份要保留");
            run.Equal(0, bag.Count("gem"));
            run.Equal(0, session.GroundLoot.CaptureState().Drops.Count);
            run.Equal(QuestStatus.Available, journal.StatusOf("first"));
            run.Equal("later", journal.Book.AbandonTarget(group)?.Id);
            run.True(journal.Accept("first"));
            run.Equal(3, bag.Count("note"));
            session.QuestItems.Advance(200, _ => true, session.GroundLoot);
            run.Equal(1, session.GroundLoot.CaptureState().Drops.Count);
        });

        run.Case("任务簿：清空支线收回交付物，主线不动", () =>
        {
            var json = """
            {
              "quests": [
                {
                  "id": "side", "title": "支线", "completion": "story",
                  "handoverItems": [ { "item": "letter", "quantity": 1 } ]
                },
                { "id": "main", "title": "主线", "completion": "story" }
              ],
              "questGroups": [ { "id": "g1", "kind": "side", "questIds": ["side"] } ]
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var inventory = new Bag();
            inventory.Add("letter", 2);
            var journal = new QuestJournal(campaign) { Bag = inventory };

            journal.Accept("side", "script");
            journal.Accept("main", "script");
            run.Equal(2, inventory.Count("letter"));

            journal.Apply(QuestCommand.ResetSideQuests());

            run.Equal(QuestStatus.Available, journal.StatusOf("side"), "支线被清回可接状态");
            run.False(journal.RunningQuestIds.Contains("side"), "移出运行池");
            run.Equal(1, journal.Book.State("side")!.Cycle, "周期加一");
            run.Equal(1, inventory.Count("letter"), "交付物被收回");
            run.Equal(QuestStatus.Active, journal.StatusOf("main"), "主线不受影响");
        });

        run.Case("主线走查：同一轮先结算再重接或清除，保留结算记录并和最终完成分开", () =>
        {
            var campaign = JsonSerializer.Deserialize<CampaignContent>("""
            {
              "start": { "map": "shadow-camp", "script": "start" },
              "scripts": {
                "start": { "entry": "a", "nodes": [{
                  "id": "a", "commands": [
                    { "type": "quest", "command": { "type": "script-complete", "quest": "quest-401" } },
                    { "type": "quest", "command": { "type": "accept", "quest": "quest-401" } },
                    { "type": "quest", "command": { "type": "script-complete", "quest": "quest-504" } },
                    { "type": "quest", "command": { "type": "reset", "quest": "quest-504" } },
                    { "type": "quest", "command": { "type": "script-complete", "quest": "done" } },
                    { "type": "quest", "command": { "type": "reset", "quest": "never" } }
                  ], "exit": { "type": "end" }
                }] }
              },
              "quests": [
                { "id": "quest-401", "completion": "story", "hidden": true },
                { "id": "quest-504", "completion": "story", "hidden": true },
                { "id": "done", "completion": "story" },
                { "id": "never", "completion": "story" }
              ]
            }
            """) ?? throw new InvalidDataException("走查样例内容错误");
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var (_, items, stats) = ReadShops(root);
            var companions = JsonSerializer.Deserialize<CompanionCatalog>(File.ReadAllText(
                Path.Combine(root, "content", "companions.json"))) ?? throw new InvalidDataException();
            var result = MainlineAudit.Walk(campaign, items, stats, companions, "all");
            run.True(result.NoScriptErrors, string.Join("，", result.ScriptErrors));
            run.Equal(4, result.Total);
            run.Equal(1, result.Cleared);
            run.Equal(2, result.Reopened);
            run.Equal("never", result.Stuck.Single().Quest, "仅重置且从未结算的任务仍是未推进");
        });

        run.Case("46 版存档：坤特的狼狗放弃两次再完成，检查点与读档保留奖励且不重发", () =>
        {
            const string quest = "quest-18";
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Party = party };
            var journal = new QuestJournal(campaign) { Session = session, Bag = hero.Bag };
            session.Journal = journal;
            var group = campaign.GroupTable.Single(g => g.QuestIds.Contains(quest));
            for (var attempt = 0; attempt < 2; attempt++)
            {
                run.True(journal.Accept(quest));
                run.True(journal.Abandon(group, quest));
            }
            run.True(journal.Accept(quest));
            journal.EmitFact("interact", "story-wolfdog-grayfang-5fe4f208", "npc", "npc-140");
            run.True(NpcInteraction.Settle(campaign, journal, quest) is not null);
            run.Equal(2, journal.Receipts.Single().Cycle);
            run.Equal(1, journal.CompletedCycles(quest));
            var money = session.Money;
            var experience = hero.Player.Experience;
            var checkpoint = session.CaptureState();
            session.RestoreState(checkpoint);
            var game = SaveGameStore.CaptureSaveGame(session, null, new SaveSummary { ClassId = hero.ClassId });
            game.Format = 46;
            var saved = JsonSerializer.Serialize(game, SaveGameStore.JsonOptions);
            var legacy = JsonSerializer.Deserialize<SaveGame>(saved, SaveGameStore.JsonOptions)
                ?? throw new InvalidDataException("旧存档缺失");
            var current = SavedGameUpgrades.Upgrade(legacy);
            run.Equal(46, legacy.Format);
            run.Equal(SaveGameStore.SaveFormat, current.Format);
            session.GainMoney(5);
            SaveGameStore.RestoreSaveGame(session, current);
            run.Equal(QuestStatus.Completed, journal.StatusOf(quest));
            run.True(journal.HasReceipt(quest, 2));
            run.False(journal.HasReceipt(quest, 0));
            run.False(journal.Complete(quest));
            run.Equal(money, session.Money);
            run.Equal(experience, hero.Player.Experience);
            var invalid = session.CaptureState();
            invalid.Receipts.Add(new QuestReceiptState { Quest = quest, Cycle = 1 });
            run.Throws(() => session.RestoreState(invalid), "任务周期");
            run.Equal(2, journal.Receipts.Single().Cycle, "损坏回执不能冲掉当前轮的有效回执");
        });

        run.Case("重复任务回执：跨过放弃轮保留多次结算，拒绝未完成的当前轮和未来轮", () =>
        {
            var campaign = new CampaignContent
            {
                Quests = [new QuestDefinition { Id = "daily", Completion = "talk", Repeat = true }],
            };
            var journal = new QuestJournal(campaign);
            run.True(journal.Accept("daily"));
            run.True(journal.Complete("daily"));
            for (var attempt = 0; attempt < 2; attempt++)
            {
                run.True(journal.Accept("daily"));
                run.True(journal.Reset("daily"));
            }
            run.True(journal.Accept("daily"));
            run.True(journal.Complete("daily"));
            run.True(journal.Accept("daily"));
            var receipts = journal.CaptureReceipts();
            run.Equal("0,3", string.Join(",", receipts.Select(r => r.Cycle)));
            journal.RestoreReceipts(receipts);
            run.Equal(2, journal.CompletedCycles("daily"));
            foreach (var cycle in new[] { 4, 5 })
                run.Throws(() => journal.RestoreReceipts([new QuestReceiptState { Quest = "daily", Cycle = cycle }]),
                    "任务周期");
            run.True(journal.HasReceipt("daily", 3));
            run.True(journal.Complete("daily"));
            run.True(journal.HasReceipt("daily", 4));
        });

        run.Case("任务簿：坏快照被拒，原状态保留", () =>
        {
            var campaign = new CampaignContent
            {
                Quests = [new QuestDefinition { Id = "q", Title = "任务", Completion = "story" }],
            };
            var journal = new QuestJournal(campaign);
            journal.Accept("q", "script");

            var captured = journal.Book.CaptureState();
            var state = new QuestBookState
            {
                Version = 4, Quests = captured.Quests, RunningQuestIds = captured.RunningQuestIds,
                FactSequences = captured.FactSequences, DebugPins = captured.DebugPins,
            };
            var refused = false;
            try { journal.Book.RestoreState(state); }
            catch (InvalidOperationException) { refused = true; }

            run.True(refused, "版本不对就不签");
            run.Equal(QuestStatus.Active, journal.StatusOf("q"), "拒绝后原状态保留");
        });
    }
}
