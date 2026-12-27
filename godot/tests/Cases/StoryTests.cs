namespace Inotia4.Domain.Tests;

using static TestData;

internal static class StoryTests
{
    public static void Register(Harness run)
    {
        run.Case("剧本先执行命令再走分支", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "a",
                  "nodes": [
                    {
                      "id": "a",
                      "presentation": [],
                      "commands": [{ "type": "quest", "command": { "type": "accept", "quest": "q1" } }],
                      "exit": {
                        "type": "branch",
                        "condition": { "type": "quest", "quest": "q1", "status": "active" },
                        "then": { "script": "s", "node": "accepted" },
                        "otherwise": { "script": "s", "node": "missed" }
                      }
                    },
                    {
                      "id": "accepted",
                      "presentation": [{ "type": "dialogue", "text": "接下了" }],
                      "commands": [],
                      "exit": { "type": "end" }
                    },
                    {
                      "id": "missed",
                      "presentation": [{ "type": "dialogue", "text": "没接上" }],
                      "commands": [],
                      "exit": { "type": "end" }
                    }
                  ]
                }
              },
              "quests": [ { "id": "q1", "title": "测试任务", "completion": "story" } ]
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var journal = new QuestJournal(campaign);
            var director = new StoryDirector(campaign, journal);
            director.Start("s");

            var step = director.Next();
            run.Equal("dialogue", step.Type);
            run.Equal("接下了", StoryType.Text(step.Item, "text"), "命令先把任务置为进行中，分支才走 then");
            run.Equal(QuestStatus.Active, journal.StatusOf("q1"));
            run.Equal(StoryStepKind.End, director.Next().Kind, "节点演完就该结束");
        });

        run.Case("剧情触发条件只解析一次，仍然跟随任务、选择和读档变化，并按顺序短路", () =>
        {
            var campaign = JsonSerializer.Deserialize<CampaignContent>("""
            {"quests":[{"id":"q1","title":"测试任务","completion":"story"}],
             "events":[{"id":"ev","script":"s","condition":{"type":"all","conditions":[
                {"type":"quest","quest":"q1","status":"accepted"},
                {"type":"event","event":"prior","status":"completed"},
                {"type":"any","conditions":[{"type":"choice","choice":"route","value":"east"},{"type":"unknown-test"}]},
                {"type":"flag","flag":"gate"}
             ]}}]}
            """) ?? throw new InvalidOperationException();
            var trigger = campaign.EventTable.Triggers.Single();
            var journal = new QuestJournal(campaign);
            var director = new StoryDirector(campaign, journal);
            bool Matches() => director.MeetsTriggerCondition(trigger);
            run.False(Matches());
            journal.Apply(QuestCommand.Accept("q1", source: "debug"));
            journal.MarkEventDone("prior");
            journal.RecordChoice("route", "east");
            run.False(Matches());
            journal.SetFlag("gate", true);
            run.True(Matches());
            run.Equal(0, director.UnknownConditions.Count);
            journal.RestoreEvents(null);
            run.False(Matches());
            journal.MarkEventDone("prior");
            journal.RecordChoice("route", "west");
            run.False(Matches());
            run.True(director.UnknownConditions.Contains("unknown-test"));
        });

        run.Case("记忆祭坛：读档不重复接取已交付的碎片任务，同一选项再次作答仍能触发", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            var (hero, party) = ReadParty(root, "dark-knight");
            var journal = new QuestJournal(campaign) { Bag = hero.Bag };
            var session = new Session { Journal = journal, Bag = hero.Bag, Hero = hero, Party = party };
            var director = new StoryDirector(campaign, journal, session: session);
            var first = campaign.EventTable.Triggers.Single(t => t.Id == "event-446");
            var second = campaign.EventTable.Triggers.Single(t => t.Id == "event-447");
            journal.RecordChoice("choice-17", "option-0");
            journal.MarkEventStarted(first.Id);
            journal.MarkEventDone(first.Id);
            hero.Bag.Add("memory-pieces", 30);
            journal.Apply(QuestCommand.Accept("quest-373", source: "script"),
                QuestCommand.ScriptComplete("quest-373"));
            var settled = session.CaptureState();
            journal.RecordChoice("choice-17", "option-1");
            run.True(director.MeetsTriggerCondition(second));
            session.RestoreState(settled);
            run.Equal("option-0", journal.ChoiceOf("choice-17"));
            run.Equal(QuestStatus.Completed, journal.StatusOf("quest-373"));
            run.False(director.MeetsTriggerCondition(first), "读回旧选择不能重新执行接取命令");
            run.False(director.MeetsTriggerCondition(second));

            journal.RecordChoice("choice-17", "option-0");
            var pending = session.CaptureState();
            run.True(director.MeetsTriggerCondition(first), "主动再选同一项也要派发");
            journal.MarkEventDone(first.Id);
            session.RestoreState(pending);
            run.True(director.MeetsTriggerCondition(first), "选择已保存但对应剧本还没播，读档应继续");
        });

        run.Case("重复选择：新回答只重新开放选中的分支，不影响其他选择、一次性事件和地点触发", () =>
        {
            var campaign = JsonSerializer.Deserialize<CampaignContent>("""
            {"events":[
                {"id":"east","script":"east","source":"choice","key":"path","repeat":true,
                 "condition":{"type":"choice","choice":"path","value":"east"}},
                {"id":"west","script":"west","source":"choice","key":"path","repeat":true,
                 "condition":{"type":"choice","choice":"path","value":"west"}},
                {"id":"other","script":"other","source":"choice","key":"other","repeat":true,
                 "condition":{"type":"choice","choice":"other","value":"east"}},
                {"id":"once","script":"once","source":"choice","key":"path",
                 "condition":{"type":"choice","choice":"path","value":"east"}},
                {"id":"near","script":"near","source":"near","repeat":true,
                 "condition":{"type":"choice","choice":"path","value":"east"}}
            ]}
            """) ?? throw new InvalidDataException();
            var journal = new QuestJournal(campaign);
            var director = new StoryDirector(campaign, journal);
            var triggers = campaign.EventTable.Triggers;
            foreach (var trigger in triggers) journal.MarkEventDone(trigger.Id);
            journal.RecordChoice("path", "east");
            run.True(director.MeetsTriggerCondition(triggers[0]));
            run.True(director.MeetsTriggerCondition(triggers[4]));
            foreach (var trigger in triggers.Skip(1)) run.True(journal.EventDone(trigger.Id), trigger.Id);
        });

        run.Case("条件不成立时走 otherwise", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "a",
                  "nodes": [
                    {
                      "id": "a",
                      "presentation": [],
                      "commands": [],
                      "exit": {
                        "type": "branch",
                        "condition": { "type": "quest", "quest": "q1", "status": "completed" },
                        "then": { "script": "s", "node": "yes" },
                        "otherwise": { "script": "s", "node": "no" }
                      }
                    },
                    { "id": "yes", "presentation": [{ "type": "dialogue", "text": "是" }], "commands": [], "exit": { "type": "end" } },
                    { "id": "no", "presentation": [{ "type": "dialogue", "text": "否" }], "commands": [], "exit": { "type": "end" } }
                  ]
                }
              },
              "quests": [ { "id": "q1", "title": "测试任务", "completion": "story" } ]
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var journal = new QuestJournal(campaign);

            journal.Accept("q1", "script");
            journal.Ready("q1");
            journal.Complete("q1");
            run.Equal(QuestStatus.Completed, journal.StatusOf("q1"));

            var director = new StoryDirector(campaign, journal);
            director.Start("s");
            run.Equal("是", StoryType.Text(director.Next().Item, "text"), "已完成就该走 then");
        });

        run.Case("任务奖励回执：结算入账、同轮不可重复、取最近一条、往返与校验", () =>
        {
            const string json = """
            {
              "scripts": { "s": { "entry": "a", "nodes": [ { "id": "a", "presentation": [], "commands": [], "exit": { "type": "end" } } ] } },
              "quests": [
                { "id": "q1", "title": "测试任务", "completion": "story",
                  "rewards": { "experience": 30, "money": 50, "items": [ { "item": "potion", "quantity": 2 } ] } }
              ]
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var journal = new QuestJournal(campaign);

            journal.Accept("q1", "script");
            journal.Ready("q1");
            var settlement = journal.Settle("q1");
            run.Equal(1, journal.Receipts.Count, "结算一次只有一条回执");
            run.Equal("q1", settlement!.Quest, "回执记的是这个任务");
            run.Equal(0, settlement.Cycle, "第一轮结算");
            var receipt = journal.RewardReceiptFor("q1");
            run.Equal(30, receipt!.Experience, "经验入回执");
            run.Equal(50 * Economy.MoneyGainMultiplier, receipt.Money, "金币入回执（作者态 ×10 换算）");
            run.Equal("potion:2", string.Join(":", receipt.Items.Select(item => $"{item.Item}:{item.Quantity}")), "物品入回执");

            run.True(!journal.HasReceipt("q1", 1), "第二轮还没结算过");
            var threw = false;
            try
            {
                journal.Apply(QuestCommand.Complete("q1"));
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }

            run.True(threw, "同一轮重复结算要抛错");
            run.Equal(1, journal.Receipts.Count, "被拒的那次不能留下回执");

            var captured = journal.CaptureReceipts();
            var revived = new QuestJournal(campaign);
            revived.Book.RestoreState(journal.Book.CaptureState());
            revived.RestoreReceipts(captured);
            var again = revived.RewardReceiptFor("q1", 0);
            run.Equal(30, again!.Experience, "往返后经验还在");
            run.Equal("potion:2", string.Join(":", again.Items.Select(item => $"{item.Item}:{item.Quantity}")), "往返后物品还在");
            run.True(revived.HasReceipt("q1", 0), "往返后认得这一轮已结算");

            var ahead = new List<QuestReceiptState> { new() { Quest = "q1", Cycle = 3, Experience = 1 } };
            var rejected = 0;
            foreach (var bad in new List<QuestReceiptState>[]
                     {
                         ahead,
                         [new QuestReceiptState { Quest = "q1", Cycle = 0 },
                             new QuestReceiptState { Quest = "q1", Cycle = 0 }],
                         [new QuestReceiptState { Quest = "nope", Cycle = 0 }],
                         [new QuestReceiptState { Quest = "q1", Cycle = 0, Experience = -1 }],
                     })
            {
                try { revived.RestoreReceipts(bad); }
                catch (InvalidOperationException) { rejected++; }
            }

            run.Equal(4, rejected, "四条坏回执照都不能灌进去");
            revived.RestoreReceipts(captured);
            run.Equal(1, revived.Receipts.Count, "校验失败后重灌好数据仍可用");
        });

        run.Case("剧情节点提交点：每节点触发一次，触发时该节点的命令已经落地", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "a",
                  "nodes": [
                    { "id": "a", "presentation": [{ "type": "dialogue", "text": "一" }],
                      "commands": [{ "type": "flag", "flag": "fa" }],
                      "exit": { "type": "next", "target": { "script": "s", "node": "b" } } },
                    { "id": "b", "presentation": [{ "type": "dialogue", "text": "二" }],
                      "commands": [{ "type": "flag", "flag": "fb" }],
                      "exit": { "type": "next", "target": { "script": "s", "node": "c" } } },
                    { "id": "c", "presentation": [{ "type": "dialogue", "text": "三" }],
                      "commands": [{ "type": "flag", "flag": "fc" }],
                      "exit": { "type": "end" } }
                  ]
                }
              },
              "quests": []
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var director = new StoryDirector(campaign, new QuestJournal(campaign));

            var seen = new List<string>();
            director.NodeCommitted = () => seen.Add(
                string.Join("", new[] { "fa", "fb", "fc" }
                    .Select(flag => director.Journal.Flag(flag) ? "1" : "0")));

            director.Start("s");
            while (director.Next().Kind != StoryStepKind.End) { }

            run.Equal(3, seen.Count, "三个节点各触发一次提交点");
            run.Equal("100", seen[0], "第一个节点触发时它的命令已经落地（fa 在、fb／fc 还不在）");
            run.Equal("110", seen[1], "第二个节点同理");
            run.Equal("111", seen[2], "第三个节点同理");

            // 没有接这个回调时（域里其它用法）照常跑，不该报错。
            var plain = new StoryDirector(campaign, new QuestJournal(campaign));
            plain.Start("s");
            var steps = 0;
            while (plain.Next().Kind != StoryStepKind.End) steps++;
            run.Equal(3, steps, "没人接提交点也照常演完");
        });

        run.Case("剧情运行表随档：捕获带上、恢复交回、没接线时先存着", () =>
        {
            var campaign = JsonSerializer.Deserialize<CampaignContent>("""{"scripts":{},"quests":[]}""")!;
            Session Make() => new() { Journal = new QuestJournal(campaign), Bag = new Bag() };

            var runs = new StoryRunSnapshot
            {
                Sequence = 7,
                CompletedEvents = ["event-1"],
                Runs = [new StoryRunEntry { Id = "run-7", Script = "event-1", Node = "a", Status = "completed" }],
            };

            var session = Make();
            session.CaptureStoryRuns = () => runs;
            var state = session.CaptureState();
            run.Equal(7, state.Runtime!.Sequence, "捕获时带上运行序号");
            run.Equal(1, state.Runtime.CompletedEvents.Count, "已完成名单也带上");

            var json = JsonSerializer.Serialize(state, SaveGameStore.JsonOptions);
            var back = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
            run.Equal(7, back.Runtime!.Sequence, "运行序号能原样往返");
            run.Equal("run-7", back.Runtime.Runs[0].Id, "运行行也在");
            var legacy = JsonSerializer.Deserialize<SessionState>("""{"Money":0}""", SaveGameStore.JsonOptions)!;
            run.Null(legacy.Runtime, "旧档没有 runtime 字段");

            StoryRunSnapshot? handed = null;
            var wired = Make();
            wired.ApplyStoryRuns = snapshot => handed = snapshot;
            wired.RestoreState(back);
            run.Equal(7, handed?.Sequence, "接线在：恢复时交回去");
            run.Null(wired.TakePendingStoryRuns(), "交出去了就不该再留着");

            var unwired = Make();
            unwired.RestoreState(back);
            run.Equal(7, unwired.TakePendingStoryRuns()?.Sequence, "没接线时先存着等导演");
            run.Null(unwired.TakePendingStoryRuns(), "只消费一次");
        });

        run.Case("剧情跳过：置位后后续对白整句略过，选项处解除", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "a",
                  "nodes": [
                    { "id": "a", "presentation": [{ "type": "dialogue", "text": "第一句" }], "commands": [], "exit": { "type": "next", "target": { "script": "s", "node": "b" } } },
                    { "id": "b", "presentation": [{ "type": "dialogue", "text": "第二句" }], "commands": [], "exit": { "type": "end" } }
                  ]
                }
              },
              "quests": []
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var director = new StoryDirector(campaign, new QuestJournal(campaign));
            var notifications = 0;
            director.Skipped += () => notifications++;

            director.Start("s");
            run.Equal("第一句", StoryType.Text(director.Next().Item, "text"));
            run.True(director.CanSkip, "演出中应当允许跳过");

            director.Skip();
            run.True(director.Skipping, "按过之后进入跳过状态");
            run.Equal(1, notifications, "跳过只通知一次");
            director.Skip();
            run.Equal(1, notifications, "重复按不重复通知");

            run.Equal("第二句", StoryType.Text(director.Next().Item, "text"));

            director.BeginChoice();
            run.True(!director.Skipping, "选项处解除跳过");
            run.True(!director.CanSkip, "选项面板开着时不允许跳过");
            director.EndChoice();
            run.True(director.CanSkip, "选完恢复可跳过");
        });

        run.Case("剧情跳过：不带到下一段剧本，确认弹窗期间不允许跳过", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "a",
                  "nodes": [{ "id": "a", "presentation": [{ "type": "dialogue", "text": "一句" }], "commands": [], "exit": { "type": "end" } }]
                }
              },
              "quests": []
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var director = new StoryDirector(campaign, new QuestJournal(campaign));

            director.Start("s");
            director.Next();
            director.Skip();
            run.True(director.Skipping, "先跳过这一句");

            // 开新剧本时跳过状态清零：否则整段演出会被吞掉。
            director.Start("s");
            director.Next();
            run.True(!director.Skipping, "新的一段不带上一段的跳过");

            director.BeginConfirm();
            run.True(!director.CanSkip, "任务弹窗等确认时不允许跳过");
            director.EndConfirm();
            run.True(director.CanSkip, "确认完恢复可跳过");
        });

        run.Case("没有背包系统时命令记进跳过清单", () =>
        {
            var executor = new StoryCommandExecutor(new QuestJournal());
            using var document = JsonDocument.Parse("""{ "type": "item-give", "item": "healing-potion-s", "quantity": 1 }""");
            executor.Apply(document.RootElement);

            run.Equal(0, executor.Applied.Count);
            run.True(executor.Skipped.Contains("item-give"), "跳过的类型必须留痕，不能静默成功");
        });

        run.Case("文本控制码转成 BBCode 且不丢字", () =>
        {
            var formatted = StoryText.Bbcode("$R刺杀$B伯爵&N第二行");
            run.True(formatted.Contains("[color=#ff0000]刺杀"), "红色片段要转成 BBCode");
            run.True(formatted.Contains("[/color]伯爵"), "颜色段要显式闭合");
            run.True(formatted.Contains("伯爵\n第二行"), "&N 是换行");

            run.Equal("刺杀伯爵\n第二行", StoryText.Plain("$R刺杀$B伯爵&N第二行"));
            run.Equal("[点]", StoryText.Plain("[点]"), "方括号是正文，不该被吃掉");
        });

        run.Case("选项按玩家的值查 cases，没选就落第一项", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "ask",
                  "nodes": [
                    {
                      "id": "ask",
                      "presentation": [
                        { "type": "choice", "prompt": "想知道什么？", "options": [
                          { "label": "关于升级", "value": "option-0" },
                          { "label": "没事了", "value": "option-1" } ] }
                      ],
                      "commands": [],
                      "exit": {
                        "type": "choice",
                        "choice": "choice-1",
                        "cases": {
                          "option-0": { "script": "s", "node": "explain" },
                          "option-1": { "script": "s", "node": "bye" }
                        }
                      }
                    },
                    { "id": "explain", "presentation": [{ "type": "dialogue", "text": "升级要靠经验" }], "commands": [], "exit": { "type": "end" } },
                    { "id": "bye", "presentation": [{ "type": "dialogue", "text": "再见" }], "commands": [], "exit": { "type": "end" } }
                  ]
                }
              },
              "quests": []
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;

            var picked = new StoryDirector(campaign, new QuestJournal());
            picked.Start("s");
            var prompt = picked.Next();
            run.Equal("choice", prompt.Type);
            run.Equal("想知道什么？", StoryType.Text(prompt.Item, "prompt"));
            picked.Choose("option-1");
            run.Equal("再见", StoryType.Text(picked.Next().Item, "text"), "选第二项就该走 bye");

            // 没有选过（或值不认识）时不能把玩家卡住，落第一项。
            var fallback = new StoryDirector(campaign, new QuestJournal());
            fallback.Start("s");
            fallback.Next();
            run.Equal("升级要靠经验", StoryType.Text(fallback.Next().Item, "text"));
        });

        run.Case("遭遇战把胜负分开续走", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "fight",
                  "nodes": [
                    {
                      "id": "fight",
                      "presentation": [],
                      "commands": [],
                      "exit": {
                        "type": "waitEncounter",
                        "encounter": {
                          "id": "b1", "map": "m1", "status": "prepared",
                          "spawns": [ { "id": "e0", "enemyId": "enemy-bat-1", "x": 100, "y": 100 } ]
                        },
                        "outcomes": {
                          "won": { "script": "s", "node": "won" },
                          "lost": { "script": "s", "node": "lost" }
                        }
                      }
                    },
                    { "id": "won", "presentation": [{ "type": "dialogue", "text": "赢了" }], "commands": [], "exit": { "type": "end" } },
                    { "id": "lost", "presentation": [{ "type": "dialogue", "text": "输了" }], "commands": [], "exit": { "type": "end" } }
                  ]
                }
              },
              "quests": []
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;

            var winner = new StoryDirector(campaign, new QuestJournal());
            winner.Start("s");
            var step = winner.Next();
            run.Equal(StoryStepKind.Encounter, step.Kind);
            run.Equal("s:fight:b1", step.Encounter!.Id);
            run.Equal("b1", step.Encounter.DefinitionId);
            run.Equal(1, step.Encounter.Spawns.Count);
            run.Equal("enemy-bat-1", step.Encounter.Spawns[0].EnemyId);
            winner.ResolveEncounter(true);
            run.Equal("赢了", StoryType.Text(winner.Next().Item, "text"), "胜利走 outcomes.won");

            var loser = new StoryDirector(campaign, new QuestJournal());
            loser.Start("s");
            loser.Next();
            loser.ResolveEncounter(false);
            run.Equal("输了", StoryType.Text(loser.Next().Item, "text"), "败北走 outcomes.lost");
        });

        run.Case("开场封路只提示第1章，隐藏任务不抢占正常任务指引", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            var journal = new QuestJournal(campaign);
            var tracker = new QuestTracker(campaign, journal);
            run.Null(tracker.ChapterNumber);
            journal.Apply(QuestCommand.Accept("quest-180", source: "script"));
            run.Equal("第1章路障", campaign.FindQuest("quest-180")?.Title);
            run.Equal(1, tracker.ChapterNumber);
            run.Null(tracker.Guidance(), "不能把守卫封路的内部名称当成任务指引");
            journal.Apply(QuestCommand.Accept("grafton-mission", source: "script"));
            run.Equal("刺杀格里普顿伯爵", tracker.Guidance()?.Title);
            run.Equal(1, tracker.ChapterNumber);
            journal.Apply(QuestCommand.ScriptComplete("quest-180"));
            run.Null(tracker.ChapterNumber, "封路结束后不再推定为第1章");
            run.Equal("grafton-mission", tracker.Guidance()?.Id);
        });

        run.Case("击杀计数集齐后任务变为可交付", () =>
        {
            const string json = """
            {
              "quests": [
                {
                  "id": "hunt", "title": "猎杀行动",
                  "goals": [ { "id": "g", "kind": "defeat", "target": "enemy-wolf-1", "quantity": 2, "label": "头狼" } ]
                }
              ],
              "scripts": {}
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var journal = new QuestJournal(campaign);
            var tracker = new QuestTracker(campaign, journal);

            run.Equal(null, tracker.Guidance(), "没接任务时没有指引");

            journal.Accept("hunt");
            run.Equal(0, tracker.ReportDefeat("enemy-other").Count, "打错目标不计数");

            run.Equal(0, tracker.ReportDefeat("enemy-wolf-1").Count, "第一只还不够");
            run.Equal(1, tracker.CountOf("hunt", "g"));

            var ready = tracker.ReportDefeat("enemy-wolf-1");
            run.Equal(1, ready.Count);
            run.Equal("hunt", ready[0]);
            run.Equal(QuestStatus.Ready, journal.StatusOf("hunt"), "数量集齐就该可交付");
            run.Equal("头狼 2/2（可交付）", tracker.GoalText(campaign.FindQuest("hunt")!));
            run.Equal("hunt", tracker.Guidance()!.Id);
        });

        run.Case("NPC 任务槽：可交付独占，其次主线，再次支线，最后进行中", () =>
        {
            const string json = """
            {
              "quests": [
                {
                  "id": "side-1", "title": "支线", "giver": "npc-a", "giverCharacterId": "npc-1",
                  "delivery": "npc-a", "deliveryCharacterId": "npc-1",
                  "goals": [ { "id": "g", "kind": "defeat", "target": "wolf", "quantity": 1 } ]
                },
                {
                  "id": "main-1", "title": "主线", "giver": "npc-a", "giverCharacterId": "npc-1",
                  "completion": "story", "goals": []
                },
                {
                  "id": "active-1", "title": "进行中", "giver": "npc-a", "giverCharacterId": "npc-1",
                  "delivery": "npc-a", "deliveryCharacterId": "npc-1", "progressText": "快去打狼",
                  "goals": [ { "id": "g", "kind": "defeat", "target": "boar", "quantity": 1 } ]
                },
                {
                  "id": "other", "title": "别人的任务", "giver": "npc-b", "giverCharacterId": "npc-2",
                  "completion": "story", "goals": []
                }
              ],
              "questGroups": [ { "id": "g1", "kind": "main", "questIds": ["main-1"] } ],
              "scripts": {}
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var journal = new QuestJournal(campaign);
            var tracker = new QuestTracker(campaign, journal);

            run.Equal("main-1", NpcInteraction.QuestSlot(campaign, journal, "npc-a", "npc-1")!.Id);
            run.Equal("other", NpcInteraction.QuestSlot(campaign, journal, "npc-b", "npc-2")!.Id,
                "other 的发布人是 npc-b，槽要归它");
            run.Null(NpcInteraction.QuestSlot(campaign, journal, "npc-x", null), "没人发布的 NPC 没有任务槽");

            journal.Accept("main-1");
            run.Equal("side-1", NpcInteraction.QuestSlot(campaign, journal, "npc-a", "npc-1")!.Id);

            journal.Accept("side-1");
            journal.Accept("active-1");
            tracker.ReportDefeat("wolf");
            run.Equal("side-1", NpcInteraction.QuestSlot(campaign, journal, "npc-a", "npc-1")!.Id);

            journal.Complete("side-1");
            run.Equal("main-1", NpcInteraction.QuestSlot(campaign, journal, "npc-a", "npc-1")!.Id);
            run.Equal(InteractionPlan.PlanKind.Progress,
                NpcInteraction.Interact(campaign, journal, "npc-a", "npc-1", null, null).Kind);
        });

        run.Case("交互计划：接取走脚本或直发，可交付结算，进行中给进度", () =>
        {
            const string json = """
            {
              "quests": [
                {
                  "id": "with-script", "title": "有脚本", "giver": "npc-a",
                  "offerScript": "offer:quest", "completeScript": "complete:quest",
                  "completion": "story", "goals": []
                },
                {
                  "id": "direct", "title": "直发", "giver": "npc-b",
                  "progressText": "还没好", "completion": "story", "goals": []
                }
              ],
              "scripts": {}
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var journal = new QuestJournal(campaign);

            var offer = NpcInteraction.Interact(campaign, journal, "npc-a", null, null, null);
            run.Equal(InteractionPlan.PlanKind.PlayScript, offer.Kind);
            run.Equal("offer:quest", offer.ScriptId);

            var direct = NpcInteraction.Interact(campaign, journal, "npc-b", null, null, null);
            run.Equal(InteractionPlan.PlanKind.Accept, direct.Kind);
            run.Equal("direct", direct.QuestId);

            journal.Accept("direct");
            var progress = NpcInteraction.Interact(campaign, journal, "npc-b", null, null, null);
            run.Equal(InteractionPlan.PlanKind.Progress, progress.Kind);
            run.Equal("还没好", progress.Text);

            journal.Ready("direct");
            var complete = NpcInteraction.Interact(campaign, journal, "npc-b", null, null, null);
            run.Equal(InteractionPlan.PlanKind.Complete, complete.Kind);

            // 没任务的 NPC：说闲话，有 hint 用 hint，否则描述，再否则一路小心。
            run.Equal("商店打烊了。", NpcInteraction.Interact(campaign, journal, "npc-c", null, "商店打烊了。", null).Text);
            run.Equal("一路小心。", NpcInteraction.Interact(campaign, journal, "npc-c", null, null, null).Text);
        });

        run.Case("交付结算：收走交付物、发放奖励，物品不足不结算", () =>
        {
            const string json = """
            {
              "quests": [
                {
                  "id": "deliver", "title": "送信", "completion": "story",
                  "handoverItems": [ { "item": "letter", "quantity": 1 } ],
                  "rewards": { "experience": 100, "money": 50, "items": [ { "item": "sword", "quantity": 1 } ] },
                  "goals": []
                }
              ],
              "scripts": {}
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var inventory = new Bag();
            var journal = new QuestJournal(campaign) { Bag = inventory };

            run.Null(NpcInteraction.Settle(campaign, journal, "deliver"), "没接的任务不能结算");

            journal.Accept("deliver", "script");
            journal.Ready("deliver");
            run.Null(NpcInteraction.Settle(campaign, journal, "deliver"), "信没带够不能结算");

            inventory.Add("letter", 1);
            var receipt = NpcInteraction.Settle(campaign, journal, "deliver")!;
            run.Equal(100, receipt.Experience);
            run.Equal(500, receipt.Money, "体验版金币奖励放大 10 倍");
            run.Equal(1, receipt.Items.Count);
            run.Equal(("sword", 1), (receipt.Items[0].Item, receipt.Items[0].Quantity));

            run.Equal(0, inventory.Count("letter"), "信交出去了");
            run.Equal(1, inventory.Count("sword"), "奖励到包");
            run.Equal(QuestStatus.Completed, journal.StatusOf("deliver"), "结算后任务完成");
        });

        run.Case("剧本命令：队伍、操控与穿脱都由角色卡结算", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var companions = JsonSerializer.Deserialize<CompanionCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "companions.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var party = new PartyRoster(hero, stats, items, companions, () => { });
            var session = new Session { Bag = hero.Bag, Hero = hero, Party = party };
            var executor = new StoryCommandExecutor(new QuestJournal(), hero.Bag, session);

            static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

            // 剧情入队：定义必须来自 companions.json 的 source: story。
            var story = companions.Definitions.Values.First(definition => definition.SourceOrDefault == "story");
            executor.Apply(Parse($$"""{"type":"party-join","companion":"{{story.Id}}"}"""));
            run.True(party.Get($"story-{story.Id}") is not null, "剧情伙伴进了名册");
            run.True(executor.Applied.Any(entry => entry.StartsWith("party-join")), "记进已执行清单");

            executor.Apply(Parse($$"""{"type":"party-control","member":"story-{{story.Id}}"}"""));
            run.Equal($"story-{story.Id}", party.ControlledId, "操控权交给剧情伙伴");

            executor.Apply(Parse("""{"type":"health","member":"player","value":"full"}"""));
            run.Equal(hero.Player.MaxHealth, hero.Player.Health, "value: full 回满");
            executor.Apply(Parse("""{"type":"health","member":"player","value":5}"""));
            run.Equal(5, hero.Player.Health, "指定数值");
            executor.Apply(Parse("""{"type":"mana","member":"player","value":3}"""));
            run.Equal(3, hero.Player.Mana);

            var gear = items.StartingEquipmentOf("dark-knight");
            var mainHand = gear["main-hand"];
            executor.Apply(Parse($$"""{"type":"equip","member":"player","item":"{{mainHand}}","slot":"main-hand","create":true}"""));
            run.Equal(mainHand, hero.Bag.WornInstances["main-hand"].ItemId, "新建并穿上主手");

            executor.Apply(Parse($$"""{"type":"unequip-destroy","member":"player","item":"{{mainHand}}"}"""));
            run.True(!hero.Bag.EquipmentFor("player").ContainsKey("main-hand"), "卸下并销毁");

            executor.Apply(Parse($$"""{"type":"party-leave","companion":"{{story.Id}}"}"""));
            run.True(party.Get($"story-{story.Id}") is null, "剧情伙伴离队");
        });

        run.Case("剧本命令：物品与金钱给收都真入账", () =>
        {
            var journal = new QuestJournal();
            var inventory = new Bag();
            var session = new Session();
            var executor = new StoryCommandExecutor(journal, inventory, session);

            static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

            executor.Apply(Parse("""{"type":"item-give","item":"potion","quantity":2}"""));
            run.Equal(2, inventory.Count("potion"));

            executor.Apply(Parse("""{"type":"item-take","item":"potion","quantity":1}"""));
            run.Equal(1, inventory.Count("potion"));

            Exception? takeError = null;
            try { executor.Apply(Parse("""{"type":"item-take","item":"potion","quantity":5}""")); }
            catch (InvalidOperationException error) { takeError = error; }
            run.True(takeError is not null, $"非 allowPartial 的不足要抛错（整批失败口径）：{takeError?.Message}");
            run.Equal(1, inventory.Count("potion"), "不够就一个都不拿");

            executor.Apply(Parse("""{"type":"item-take","item":"potion","quantity":5,"allowPartial":true}"""));
            run.Equal(0, inventory.Count("potion"), "allowPartial 有多少拿多少");

            session.GrantReward(0, 100);
            executor.Apply(Parse("""{"type":"money-take","amount":30}"""));
            run.Equal(70, session.Money);

            Exception? moneyError = null;
            try { executor.Apply(Parse("""{"type":"money-take","amount":500}""")); }
            catch (InvalidOperationException error) { moneyError = error; }
            run.True(moneyError is not null, $"非 allowPartial 的金币不足要抛错：{moneyError?.Message}");
            run.Equal(70, session.Money, "钱不够不扣");
            executor.Apply(Parse("""{"type":"money-take","amount":500,"allowPartial":true}"""));
            run.Equal(0, session.Money, "allowPartial 清空");
        });

        run.Case("任务物品集齐后自动变可交付", () =>
        {
            const string json = """
            {
              "quests": [
                {
                  "id": "gather", "title": "采药",
                  "onAcceptItems": [ { "item": "empty-bag", "quantity": 1 } ],
                  "goals": [ { "id": "g", "kind": "item", "target": "herb", "quantity": 3, "label": "草药" } ]
                }
              ],
              "scripts": {}
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var inventory = new Bag();
            var journal = new QuestJournal(campaign) { Bag = inventory };
            var tracker = new QuestTracker(campaign, journal);

            journal.Accept("gather");
            inventory.Add("herb", 2);
            run.Equal(0, tracker.RefreshItemGoals(inventory).Count, "两棵不够");

            inventory.Add("herb", 1);
            var ready = tracker.RefreshItemGoals(inventory);
            run.Equal(1, ready.Count);
            run.Equal("gather", ready[0]);
            run.Equal(QuestStatus.Ready, journal.StatusOf("gather"));

            run.Equal(0, tracker.RefreshItemGoals(inventory).Count);
        });

        run.Case("任务道具随剧本接取命令发放", () =>
        {
            const string json = """
            {
              "quests": [
                {
                  "id": "q", "title": "带东西跑腿", "completion": "story",
                  "onAcceptItems": [ { "item": "parcel", "quantity": 1 } ],
                  "goals": []
                }
              ],
              "scripts": {
                "s": {
                  "entry": "n1",
                  "nodes": [
                    {
                      "id": "n1", "presentation": [],
                      "commands": [ { "type": "quest", "command": { "type": "accept", "quest": "q" } } ],
                      "exit": { "type": "end" }
                    }
                  ]
                }
              }
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var inventory = new Bag();
            var journal = new QuestJournal(campaign) { Bag = inventory };
            var director = new StoryDirector(campaign, journal, inventory);

            director.Start("s");
            director.Next();

            run.Equal(1, inventory.Count("parcel"), "接任务就应该拿到包裹");
        });

        run.Case("world 命令解析：place/remove/visibility/travel 全部落到 sink", () =>
        {
            var placed = new List<WorldPlace>();
            var removed = new List<(string Map, string? CharacterId, bool All)>();
            var visibilities = new List<(string Map, string Actor, string? CharacterId, bool Visible)>();
            var travels = new List<(string Map, float X, float Y)>();

            var sink = new WorldCommandSpy(placed, removed, visibilities, travels);
            var executor = new StoryCommandExecutor(new QuestJournal(), worldSink: sink);

            static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

            executor.Apply(Parse("""
            {"type":"world","command":{"kind":"place","scope":"visit","entity":{
                "id":"story-character-npc-40","actor":"darius","characterId":"npc-40",
                "map":"shadow-forest-west","x":8,"y":136,"facing":"south","visible":true}}}
            """));
            executor.Apply(Parse("""
            {"type":"world","command":{"kind":"remove-character","characterId":"npc-109","map":"shadow-forest-west","all":false}}
            """));
            executor.Apply(Parse("""
            {"type":"world","command":{"kind":"actor-visibility","map":"silent-cave-depths","actor":"earl-grafton","characterId":"npc-109","visible":false}}
            """));
            executor.Apply(Parse("""
            {"type":"world","command":{"kind":"travel","destination":{"map":"shadow-camp","x":264,"y":344,"facing":"south"}}}
            """));
            executor.Apply(Parse("""{"type":"world","command":{"kind":"audio-bgm","track":"x"}}"""));

            run.Equal(1, placed.Count);
            run.Equal(("story-character-npc-40", "shadow-forest-west", "darius", "npc-40", 8f, 136f, "south", true, "visit"),
                (placed[0].EntityId, placed[0].Map, placed[0].Actor, placed[0].CharacterId,
                 placed[0].X, placed[0].Y, placed[0].Facing, placed[0].Visible, placed[0].Scope));

            run.Equal(1, removed.Count);
            run.Equal(("shadow-forest-west", "npc-109", false), removed[0]);

            run.Equal(1, visibilities.Count);
            run.Equal(("silent-cave-depths", "earl-grafton", "npc-109", false), visibilities[0]);

            run.Equal(1, travels.Count);
            run.Equal(("shadow-camp", 264f, 344f), travels[0]);

            run.True(executor.Skipped.Contains("world:audio-bgm"), "不认识的 kind 记跳过，不静默");
        });
    }
}
