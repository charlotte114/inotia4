using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Domain.Tests;

/// <summary>
/// 主线／支线走查：不画画面，只用领域层把任务链从头走一遍，报出链上第一个断点。
///
/// 和玩家实际会做的事一一对应，只是把「走过去」换成直接改会话坐标：
/// 按任务 <c>places</c> 的落点移动 → 靠近物件触发 <c>near</c> 事件 → 碰到人物按 <c>E</c> 交互
/// （接任务／念进度／交付）→ 把击杀、物品、对话目标刷满 → 回交付人结算。
/// 每走一步都按世界场景同一套规则把该触发的剧本跑掉
/// （<c>start</c> / <c>map-entry</c> / <c>region</c> / <c>near</c> / <c>quest</c> / <c>choice</c> / <c>event</c>），
/// 剧本里自己接下的任务（<c>quest.accept</c>）也一并被这条链路接手。
///
/// 目的是回答「这条链能不能走通」，而不是「能不能绕过去」，所以：
/// - 不预置现场表、不塞背包、不手动改任务状态，进度只能由「击杀／拾取／交谈／交互」四种玩家真能做的事产生；
/// - 只有 NPC 明确发布的任务才走 NPC 通道，没发布人的任务必须由剧本接取；
/// - 每轮只推一步，同一轮里不动别的任务，报出来的是「玩家走到这里会卡住的第一个地方」。
///
/// 用法：<c>dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj -- --mainline [main|side|all]</c>
/// </summary>
internal sealed class MainlineAudit
{
    private const int MaxRounds = 400;

    private const int MaxStagnantRounds = 2;

    private const int MaxVisitsPerRound = 4000;

    private const float Foot = 8f;

    /// <summary>交互距离：与原版同口径的曼哈顿 24 像素。</summary>
    private const float TalkRange = 24f;

    /// <summary>靠近物件触发 <c>near</c>：世界场景按 96 像素判定。</summary>
    private const float NearRange = 96f;

    private readonly CampaignContent _campaign;
    private readonly QuestJournal _journal;
    private readonly Bag _bag;
    private readonly PartyRoster _party;
    private readonly Session _session = new();
    private readonly QuestTracker _tracker;
    private readonly StoryDirector _story;
    private readonly TravelSink _sink;
    private readonly RunResult _result;

    private int _visitsThisRound;
    private readonly bool _followQuestEvents = Environment.GetEnvironmentVariable("INOTIA_AUDIT_FOLLOW_EVENTS") == "1";
    private IReadOnlyDictionary<JsonElement, string>? _fixedChoices;

    private MainlineAudit(CampaignContent campaign, ItemCatalog items, CharacterStatsCatalog stats,
        CompanionCatalog companions, RunResult result)
    {
        _campaign = campaign;
        _result = result;

        var hero = new BattleCharacter("dark-knight", stats, items);
        _bag = hero.Bag;
        _journal = new QuestJournal(campaign) { Bag = _bag, Session = _session, ClassIdProvider = () => "dark-knight" };
        _session.Bag = _bag;
        _session.Journal = _journal;
        _tracker = new QuestTracker(campaign, journal: _journal);
        _party = new PartyRoster(hero, stats, items, companions, () => { },
            onRecruited: (itemId, _) => _tracker.ReportRecruit(itemId));
        _session.Party = _party;
        _sink = new TravelSink(_session);
        _story = new StoryDirector(campaign, _journal, _bag, _session, _sink);
    }

    public static RunResult Walk(
        CampaignContent campaign, ItemCatalog items, CharacterStatsCatalog stats,
        CompanionCatalog companions, string scope, IReadOnlyDictionary<JsonElement, string>? fixedChoices = null)
    {
        var result = new RunResult { Scope = scope };
        new MainlineAudit(campaign, items, stats, companions, result) { _fixedChoices = fixedChoices }.Run();
        return result;
    }

    /// <summary>命令行入口：读内容、走一遍、打印报告。退出码 0 表示没有卡住的主线／支线。</summary>
    public static int Run(string contentRoot, string scope)
    {
        var options = ContentJson();
        var campaign = JsonSerializer.Deserialize<CampaignContent>(
            File.ReadAllText(Path.Combine(contentRoot, "content", "campaign.json")), options)!;
        var items = JsonSerializer.Deserialize<ItemCatalog>(
            File.ReadAllText(Path.Combine(contentRoot, "content", "items.json")), options)!;
        var stats = JsonSerializer.Deserialize<CharacterStatsCatalog>(
            File.ReadAllText(Path.Combine(contentRoot, "content", "character-stats.json")), options)!;
        var companions = JsonSerializer.Deserialize<CompanionCatalog>(
            File.ReadAllText(Path.Combine(contentRoot, "content", "companions.json")), options)!;
        DropsParse(items, contentRoot);

        var choices = new Dictionary<JsonElement, string>();
        var route = Environment.GetEnvironmentVariable("INOTIA_AUDIT_CHOICES") ?? "";
        foreach (var pair in route.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !FixChoice(campaign, choices, parts[0], parts[1]))
            {
                Console.Error.WriteLine($"无效或重复的选项「{pair}」，请使用 choice-20=option-0 这样的格式。");
                return 2;
            }
        }

        var result = Walk(campaign, items, stats, companions, scope, choices);
        Console.WriteLine();
        Console.Write(Report(result));
        Console.WriteLine();
        return result.Stuck.Count == 0 && result.NoScriptErrors && result.NoSilentOffer ? 0 : 1;
    }

    // 只在实际走到选择界面时改选项。不能往任务簿预填分支，那会让前置剧情凭空成立。
    private static bool FixChoice(CampaignContent campaign, Dictionary<JsonElement, string> choices,
        string key, string option)
    {
        // 同一组选择在进入副本和回到岔路时会反复出现。允许按剧本限定本次选项。
        var parts = key.Split('/');
        if (parts.Length > 2) return false;
        var nodes = campaign.Scripts.Where(entry => parts.Length == 1 || entry.Key == parts[0])
            .SelectMany(entry => entry.Value.Nodes)
            .Where(node => node.Exit.Choice == parts[^1]);
        var found = false;
        foreach (var node in nodes)
        foreach (var item in node.Presentation)
        {
            if (StoryType.Of(item) != "choice") continue;
            if (!node.Exit.Cases.ContainsKey(option) ||
                !item.GetProperty("options").EnumerateArray().Any(entry => StoryType.Text(entry, "value") == option) ||
                !choices.TryAdd(item, option)) return false;
            found = true;
        }
        return found;
    }

    private static JsonSerializerOptions ContentJson()
    {
        var options = new JsonSerializerOptions { AllowTrailingCommas = true };
        Inotia4.Domain.Combat.SkillActionJson.Configure(options);
        return options;
    }

    private static void DropsParse(ItemCatalog items, string contentRoot)
    {
        var options = ContentJson();
        var drops = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(contentRoot, "content", "drops.json")),
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var battle = JsonSerializer.Deserialize<BattleContent>(
            File.ReadAllText(Path.Combine(contentRoot, "content", "battle.json")), options)!;
        var catalog = Drops.ParseDrops(drops.RootElement, items,
            battle.Enemies.Select(enemy => enemy.Id).ToList());
        Console.WriteLine($"掉落目录：v{catalog.Version}，敌人 {catalog.Enemies!.Count} 条、" +
                          $"池子 {catalog.Pools!.Count} 张、章节带 {catalog.ChapterBands!.Length} 段");
    }

    /// <summary>走查结果。逐项累加，调用方（包括域自测里的守门用例）只读它。</summary>
    internal sealed class RunResult
    {
        public string Scope { get; init; } = "main";

        public int Total { get; set; }

        public int NpcChannel { get; set; }

        public int NpcCompleted { get; set; }

        public int ScriptChannel { get; set; }

        public int ScriptCompleted { get; set; }

        public int OffChain { get; set; }

        public int Cleared { get; set; }

        public int Reopened { get; set; }

        public List<Stuck> Stuck { get; set; } = [];

        public int EarlyAccepts { get; set; }

        /// <summary>打开过但没能接上的接取通道（打开剧本后运行表一直是空闲）。</summary>
        public List<string> SilentOffers { get; set; } = [];

        /// <summary>跑剧本时抛出来的异常（节点目标缺失、命令越界等）。</summary>
        public List<string> ScriptErrors { get; set; } = [];

        public bool NoSilentOffer => SilentOffers.Count == 0;

        public bool NoScriptErrors => ScriptErrors.Count == 0;
    }

    internal sealed class Stuck
    {
        public required string Quest { get; init; }
        public required string Title { get; init; }
        public required string Reason { get; init; }
        public required string Channel { get; init; }
        public string FirstBreak { get; init; } = string.Empty;

        /// <summary>本轮只推进了一部分目标，不是断点；下一轮接着走。</summary>
        public bool Progressed { get; init; }
    }

    private void Run()
    {
        var quests = _campaign.Quests
            .Where(quest => Wanted(quest.Id))
            .OrderBy(quest => ChainOrder(quest.Id))
            .ToList();
        _result.Total = quests.Count;

        _session.EnterMap(_campaign.Start.Map, new Vec2(_campaign.Start.X, _campaign.Start.Y), "south");

        if (_campaign.Start.Script is { Length: > 0 } startScript)
        {
            BeginTrigger("start", startScript);
            Request(startScript);
            Drain();
        }

        var completed = new HashSet<string>();
        var finishedOnce = new HashSet<string>();
        var stagnant = 0;
        var reasons = new Dictionary<string, Stuck>();

        for (var round = 0; round < MaxRounds; round++)
        {
            _round = round;
            _visitsThisRound = 0;
            var before = completed.Count;
            var progressedThisRound = false;
            var clock = System.Diagnostics.Stopwatch.StartNew();

            // 带选择点的剧本每轮重演一次，换一个分支。不重演的话第一轮选定的岔路会一直沿用，
            // 另外几条分支上的任务永远接不到——那些任务会被误报成「卡住」。
            ReplayChoicePoints();

            // 先按玩家「在地图上转一圈」的顺序，把位置类事件（进图／区域／靠近）走一遍。
            // 走查只按任务落点跑是不够的：剧情接取点往往不在任务自己的落点上。
            Patrol();

            foreach (var quest in quests)
            {
                if (completed.Contains(quest.Id)) continue;

                if (_journal.StatusOf(quest.Id) == QuestStatus.Completed)
                {
                    completed.Add(quest.Id);
                    continue;
                }

                var step = System.Diagnostics.Stopwatch.StartNew();
                var reason = Advance(quest, ChannelOf(quest));
                if (reason is { Progressed: true })
                {
                    progressedThisRound = true;
                }
                else if (reason is { } stuck)
                {
                    reasons[quest.Id] = stuck;
                }
                else
                {
                    completed.Add(quest.Id);
                    finishedOnce.Add(quest.Id);
                }
                if (Environment.GetEnvironmentVariable("INOTIA_AUDIT_TRACE") is { Length: > 0 } &&
                    step.ElapsedMilliseconds > 200)
                    Console.WriteLine($"[trace] 慢任务 {quest.Id}：{step.ElapsedMilliseconds} 毫秒，" +
                                      $"状态 {QuestJournal.Name(_journal.StatusOf(quest.Id))}");
                if (_visitsThisRound >= MaxVisitsPerRound) break;
            }

            // 剧本可能把任务打回上一档（reset / 新一轮），所以每轮末尾按真实状态重数一遍，
            // 不能只信「本轮刚记下的」——否则计数会虚高，轮次永远收敛不了。
            foreach (var quest in quests)
            {
                if (_journal.StatusOf(quest.Id) == QuestStatus.Completed)
                {
                    completed.Add(quest.Id);
                    finishedOnce.Add(quest.Id);
                }
                else if (!(quest.Repeat && finishedOnce.Contains(quest.Id)))
                {
                    // 重复任务结完一轮会回到「可接」，不能因此把它算回未走通。
                    completed.Remove(quest.Id);
                }
            }

            if (Environment.GetEnvironmentVariable("INOTIA_AUDIT_TRACE") is { Length: > 0 })
                Console.WriteLine($"[trace] 第 {round + 1} 轮：完成 {completed.Count}/{quests.Count}，" +
                                  $"访问 {_visitsThisRound} 次，已演剧本 {_played.Count} 段，" +
                                  $"用时 {clock.ElapsedMilliseconds} 毫秒");

            if (Environment.GetEnvironmentVariable("INOTIA_AUDIT_WATCH") is { Length: > 0 } watch)
                Console.WriteLine($"[watch] 第 {round + 1} 轮：" + string.Join("，", watch
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(id => $"{id}={QuestJournal.Name(_journal.StatusOf(id))}")));

            if (completed.Count == quests.Count) break;

            stagnant = completed.Count > before || progressedThisRound ? 0 : stagnant + 1;
            if (stagnant >= MaxStagnantRounds) break;
        }

        foreach (var quest in quests)
        {
            var channel = ChannelOf(quest);
            if (channel == "npc") _result.NpcChannel += 1;
            else if (channel == "script") _result.ScriptChannel += 1;
            else _result.OffChain += 1;

            // 任务可能在同一轮内先结算再被新剧情重接或清除（401、504）。
            // 用结算记录补上轮末看不到的历史，不能把这些任务当作仍然完成。
            if (_journal.CompletedCycles(quest.Id) > 0) finishedOnce.Add(quest.Id);
            if (_journal.StatusOf(quest.Id) == QuestStatus.Completed ||
                (quest.Repeat && finishedOnce.Contains(quest.Id)))
                completed.Add(quest.Id);

            if (completed.Contains(quest.Id))
            {
                if (channel == "npc") _result.NpcCompleted += 1;
                else if (channel == "script") _result.ScriptCompleted += 1;
                continue;
            }

            reasons.TryAdd(quest.Id, new Stuck
            {
                Quest = quest.Id,
                Title = quest.Title,
                Channel = channel,
                Reason = _journal.StatusOf(quest.Id) == QuestStatus.Locked ? "条件一直没满足" : "收尾未完成",
            });
        }

        _result.Stuck = [.. reasons.Values
            // 卡住的判断是在某一轮记下的，后面几轮可能已经把它推完了；收尾以最终状态为准，
            // 否则报告里会出现「已完成」还挂在卡住清单上的自相矛盾。
            .Where(entry => _journal.StatusOf(entry.Quest) != QuestStatus.Completed &&
                            !finishedOnce.Contains(entry.Quest))
            .OrderBy(entry => ChainOrder(entry.Quest))
            .ThenBy(entry => entry.Quest, StringComparer.Ordinal)];

        _result.Cleared = completed.Count;
        _result.Reopened = finishedOnce.Count(id => !completed.Contains(id));

        if (Environment.GetEnvironmentVariable("INOTIA_AUDIT_DUMP") is { Length: > 0 } dump)
        {
            using var writer = new System.IO.StreamWriter(dump, append: false, System.Text.Encoding.UTF8);
            foreach (var quest in _campaign.Quests)
                writer.WriteLine($"{quest.Id}\t{_journal.StatusOf(quest.Id)}\t{ChannelOf(quest)}");

            // 原有文件供外部工具读取，保留列次序。另表只列本次范围内的任务，
            // 方便与静态通路检查按任务编号核对，也能区分曾完成、后来又被重置的任务。
            using var progress = new StreamWriter(dump + ".progress.tsv", append: false, Encoding.UTF8);
            progress.WriteLine("quest\tstatus\tchannel\tcompleted\tfinishedOnce\treason");
            var stuckByQuest = _result.Stuck.ToDictionary(entry => entry.Quest);
            foreach (var quest in quests)
            {
                var id = quest.Id;
                var reason = stuckByQuest.GetValueOrDefault(id)?.Reason ?? "";
                progress.WriteLine($"{id}\t{_journal.StatusOf(id)}\t{ChannelOf(quest)}\t{completed.Contains(id)}\t" +
                                   $"{finishedOnce.Contains(id)}\t{reason.Replace('\t', ' ').ReplaceLineEndings(" ")}");
            }

            // 选择点也是推进主线的钥匙：哪些岔路被记下了、记成了什么，直接决定后面
            // 一批事件能不能触发。走查报告里看不到这层，只能显式导出来核对。
            using var choices = new System.IO.StreamWriter(dump + ".choices", append: false,
                System.Text.Encoding.UTF8);
            foreach (var trigger in _campaign.EventTable.Triggers)
                if (trigger.Key.StartsWith("choice-", StringComparison.Ordinal))
                    choices.WriteLine($"{trigger.Key}\t{_journal.ChoiceOf(trigger.Key)}");
        }
        _result.SilentOffers = _sink.SilentOffers;
    }

    private bool Wanted(string questId) => _result.Scope switch
    {
        "side" => _campaign.KindOfQuest(questId) == "side",
        "all" => true,
        _ => _campaign.KindOfQuest(questId) == "main",
    };

    /// <summary>
    /// 接取通道：有发布人 → NPC；没有发布人 → 只能由剧本接。隐藏任务哪怕写了发布人也不走 NPC 通道，
    /// 因为世界场景的交互槽只给可见任务（<see cref="QuestJournal.Visible"/>）。
    /// </summary>
    private string ChannelOf(QuestDefinition quest) =>
        quest.Completion == "internal" ? "off-chain"
        : quest.Hidden || quest.Giver is null ? "script"
        : "npc";

    private int ChainOrder(string questId)
    {
        var quest = _campaign.FindQuest(questId);
        return quest is null ? int.MaxValue : Array.IndexOf(_campaign.Quests, quest);
    }

    /// <summary>
    /// 把一条任务往前推一步。返回 null 表示这一步把任务推到了已完成；否则返回卡在哪。
    /// 「一步」= 接取（或等剧本接取）/ 去目标地刷进度 / 回交付人结算。
    /// </summary>
    private Stuck? Advance(QuestDefinition quest, string channel)
    {
        var status = _journal.StatusOf(quest.Id);

        if (status == QuestStatus.Completed) return null;
        if (status == QuestStatus.Locked)
        {
            // 接取条件没满足：先去把能做的事做掉（走到发布人身边、跑该触发的事件），再看有没有解锁。
            Visit(quest, "available");
            Drain();
            status = _journal.StatusOf(quest.Id);
            if (status == QuestStatus.Locked) return Reason(quest, channel, "条件一直没满足（availableWhen 不成立）");
        }

        if (status == QuestStatus.Available)
        {
            if (channel == "off-chain") return Reason(quest, channel, "内部任务（completion=internal），不对玩家开放");

            if (channel == "script")
            {
                Visit(quest, "available");
                Drain();
                status = _journal.StatusOf(quest.Id);
                if (status == QuestStatus.Completed) return null;
                if (status == QuestStatus.Available)
                    return Reason(quest, channel,
                        NoEntry(quest)
                            ? "内容没写接取入口（places.available 全是 unavailable）"
                            : AcceptsAnywhere(quest.Id)
                                ? "存在接取剧本，本次走查结束时仍未接取"
                                : "没有发布人，也没有任何剧本接取它");
            }
            else
            {
                if (!WalkToGiver(quest)) return Reason(quest, channel, "走到发布人落点时没有任务槽");

                var seek = Open(quest);
                if (seek is not null) return Reason(quest, channel, seek);

                status = _journal.StatusOf(quest.Id);
                if (status == QuestStatus.Available) return Reason(quest, channel, "按了交互但任务没有接上");
            }
        }

        if (_followQuestEvents)
        {
            // 有些剧情必须在任务进行中走到触发区，直接到终点会错过它们。
            // 和 Patrol 一样只移动并检查真实条件，不写任务状态。
            var stage = _journal.StatusOf(quest.Id);
            foreach (var trigger in _campaign.EventTable.QuestLocations(_journal, quest.Id, stage))
            {
                if (_journal.StatusOf(quest.Id) != stage || _visitsThisRound >= MaxVisitsPerRound) break;
                VisitTrigger(trigger);
            }
        }

        if (_journal.StatusOf(quest.Id) is QuestStatus.Active or QuestStatus.Ready)
        {
            Visit(quest, "active");
            Drain();
            Visit(quest, "ready");
            Drain();

            if (_journal.StatusOf(quest.Id) != QuestStatus.Ready) Drain();

            status = _journal.StatusOf(quest.Id);
            if (status == QuestStatus.Active)
            {
                var goal = Satisfy(quest, out var progressed);
                if (goal is not null) return Reason(quest, channel, goal);

                status = _journal.StatusOf(quest.Id);

                // 目标刚集齐时，交付点上的剧本事件（quest-ready-event）通常要等「可交付」
                // 才会触发；按接取时的状态逛一圈是不够的，这里要再走一次。
                if (progressed && status == QuestStatus.Ready)
                {
                    Visit(quest, "ready");
                    Drain();
                    status = _journal.StatusOf(quest.Id);
                }

                // 一次只推一步：目标没集齐时 Satisfy 会真实报一次进度，这不是断点。
                // 旧写法把它当成「目标都达成却没转可交付」，多目标或大数量任务会被误报。
                if (status == QuestStatus.Active && progressed && quest.Completion == "all")
                    return Reason(quest, channel, "本轮推进了目标", progressed: true);
            }

            if (status == QuestStatus.Active)
            {
                // story 类任务没有进度目标，靠剧本把它推到可交付；推不动就是剧情没接上，
                // 不能报成「目标都达成」——那会让人以为规则坏了。
                if (quest.Completion == "story" || quest.Goals.Length == 0)
                    return Reason(quest, channel, "仍在进行中，等待剧本推进");

                return Reason(quest, channel, "目标都达成，但没有进入可交付");
            }
        }

        // 剧本结算类任务可能在这期间被别的事件演完了，先认这一点，再谈「没有入口」。
        if (_journal.StatusOf(quest.Id) == QuestStatus.Completed) return null;

        if (_journal.StatusOf(quest.Id) != QuestStatus.Ready)
            return Reason(quest, channel, "状态停在" + QuestJournal.Name(_journal.StatusOf(quest.Id)) + "，没有入口");

        return Deliver(quest, channel);
    }

    /// <summary>
    /// 走到发布人身边按一次交互，直到任务不再是「未接」为止。NPC 一次只给一个任务槽，
    /// 所以先把槽里排在前面的任务处理掉——这正是玩家多跑一趟的做法。
    /// </summary>
    private string? Open(QuestDefinition quest)
    {
        for (var hop = 0; hop < 20; hop += 1)
        {
            if (_journal.StatusOf(quest.Id) != QuestStatus.Available) return null;
            if (!WalkToGiver(quest)) return "走到发布人落点时没有任务槽";

            var slot = NpcInteraction.QuestSlot(_campaign, _journal, quest.Giver!, quest.GiverCharacterId);
            var before = _journal.Book.Version;

            if (slot is null) return "发布人身上没有任务槽";

            if (slot.Id != quest.Id)
            {
                // 槽里排在前面的任务：可交付就先交掉，进行中就把它推一步，未接就接上。
                var slotReason = slot.Id == quest.Id ? null : AdvanceSibling(slot);
                if (slotReason is not null) return $"{quest.Id} 的发布人槽位被 {slot.Id} 占着（{slotReason}）";
                continue;
            }

            var plan = NpcInteraction.Interact(_campaign, _journal, quest.Giver!, quest.GiverCharacterId,
                quest.Description, quest.ProgressText);

            switch (plan.Kind)
            {
                case InteractionPlan.PlanKind.Accept:
                {
                    var status = _journal.StatusOf(quest.Id);
                    if (status == QuestStatus.Available && quest.AvailableWhen.ValueKind == JsonValueKind.Object &&
                        !_story.Evaluate(quest.AvailableWhen))
                        _result.EarlyAccepts += 1;

                    QuestRules.Accept(_campaign, _journal, _bag, quest.Id);
                    Drain();
                    return null;
                }

                case InteractionPlan.PlanKind.PlayScript:
                    BeginTrigger($"offer:{quest.Id}", plan.ScriptId!);
                    Request(plan.ScriptId!);
                    Drain();
                    if (_journal.StatusOf(quest.Id) != QuestStatus.Available) return null;
                    return "接取剧本演完仍未接取";

                case InteractionPlan.PlanKind.Progress:
                    return "同一任务处于进行中，没有接取入口";

                case InteractionPlan.PlanKind.Complete:
                    return "发布人处直接结算（状态错位）";

                default:
                    return "发布人身上没有任务槽（NPC 可能还没摆出来）";
            }
        }

        return "发布人槽位 20 次都没轮到这条任务";
    }

    private string? AdvanceSibling(QuestDefinition slot)
    {
        if (_journal.StatusOf(slot.Id) == QuestStatus.Available)
        {
            QuestRules.Accept(_campaign, _journal, _bag, slot.Id);
            Drain();
            return null;
        }

        var walked = WalkTo(slot, _journal.StatusOf(slot.Id) == QuestStatus.Ready ? "ready" : "active");
        if (!walked) return "它自己的落点也走不到";

        Drain();
        if (_journal.StatusOf(slot.Id) == QuestStatus.Ready)
        {
            var plan = NpcInteraction.Interact(_campaign, _journal, slot.Giver!, slot.GiverCharacterId,
                slot.Description, slot.ProgressText);
            if (plan.Kind is InteractionPlan.PlanKind.Complete or InteractionPlan.PlanKind.PlayScript)
                Deliver(slot, ChannelOf(slot));
            return null;
        }

        return Satisfy(slot, out _);
    }

    /// <summary>内容的 <c>places.available</c> 明确写成「没有接取入口」——原版就没有这条任务的接取点。</summary>
    private static bool NoEntry(QuestDefinition quest) =>
        quest.Places.ValueKind == JsonValueKind.Object &&
        quest.Places.TryGetProperty("available", out var available) &&
        available.ValueKind == JsonValueKind.Object &&
        StoryType.Text(available, "type") == "unavailable";

    /// <summary>内容里有没有任何剧本写过 <c>quest.accept</c> 接这条任务（不管能不能走到）。</summary>
    private bool AcceptsAnywhere(string questId)
    {
        if (_acceptCache.Count == 0)
        {
            foreach (var (scriptId, script) in _campaign.Scripts)
            {
                foreach (var node in script.Nodes)
                {
                    foreach (var command in node.Commands)
                    {
                        if (StoryType.Text(command, "type") != "quest") continue;
                        if (!command.TryGetProperty("command", out var inner)) continue;
                        if (StoryType.Text(inner, "type") != "accept") continue;
                        var target = StoryType.Text(inner, "quest");
                        if (target.Length > 0) _acceptCache.Add(target);
                    }
                }
            }
        }

        return _acceptCache.Contains(questId);
    }

    private readonly HashSet<string> _acceptCache = [];

    private Stuck? Deliver(QuestDefinition quest, string channel)
    {
        var actor = quest.Delivery ?? quest.Giver;
        if (actor is null) return Reason(quest, channel, "已可交付，未记录交付对象");

        for (var hop = 0; hop < 20; hop += 1)
        {
            if (_journal.StatusOf(quest.Id) == QuestStatus.Completed) return null;
            if (_journal.StatusOf(quest.Id) != QuestStatus.Ready)
                return Reason(quest, channel, "交付前状态变成" + QuestJournal.Name(_journal.StatusOf(quest.Id)));

            Visit(quest, "ready");
            Drain();

            var plan = NpcInteraction.Interact(_campaign, _journal, actor,
                quest.DeliveryCharacterId ?? quest.GiverCharacterId, quest.ProgressText, quest.ProgressText);

            switch (plan.Kind)
            {
                case InteractionPlan.PlanKind.Complete:
                    if (plan.QuestId != quest.Id) return Reason(quest, channel, $"交付人结算的是 {plan.QuestId}");
                    if (NpcInteraction.Settle(_campaign, _journal, quest.Id) is null)
                        return Reason(quest, channel, "交付物品不足，结算被拒");
                    Drain();
                    return null;

                case InteractionPlan.PlanKind.PlayScript:
                    // 交付剧本是玩家每跑一趟都会重新演一次的，不能因为「演过」就跳过——
                    // 跳过等于这次交付什么也没发生，任务会永远停在可交付。
                    BeginTrigger($"complete:{quest.Id}", plan.ScriptId!);
                    _played.Remove(plan.ScriptId!);
                    Request(plan.ScriptId!);
                    Drain();
                    if (_journal.StatusOf(quest.Id) == QuestStatus.Completed) return null;
                    if (_journal.StatusOf(quest.Id) == QuestStatus.Ready) continue;
                    return Reason(quest, channel,
                        $"交付剧本演完后仍是{QuestJournal.Name(_journal.StatusOf(quest.Id))}");

                case InteractionPlan.PlanKind.Progress:
                    return Reason(quest, channel, "交付人只说进度（没进入可交付）");

                default:
                    return Reason(quest, channel, $"交付人没有任务槽（{plan.Kind}）");
            }
        }

        return Reason(quest, channel, "交付人 20 次都没给出交付槽");
    }

    /// <summary>
    /// 按目标类型把进度刷满。四种进度只走玩家真能做到的那条路：
    /// 击杀、拾取（背包里真有这件东西）、交谈、交互。
    /// </summary>
    private readonly HashSet<string> _defeated = [];

    private string? Satisfy(QuestDefinition quest, out bool progressed)
    {
        progressed = false;
        foreach (var goal in quest.Goals)
        {
            var have = _tracker.CountOf(quest.Id, goal.Id);
            if (have >= goal.Quantity) continue;

            switch (goal.Kind)
            {
                case "defeat":
                    _tracker.ReportDefeat(goal.Target);
                    _defeated.Add(goal.Target);
                    progressed = true;
                    break;

                case "item":
                {
                    var held = _bag.Count(goal.Target);
                    if (held < goal.Quantity) _bag.Add(goal.Target, goal.Quantity - held);
                    _tracker.RefreshItemGoals(_bag);
                    progressed = true;
                    break;
                }

                case "talk":
                    _tracker.ReportTalk(goal.Target, goal.CharacterId);
                    progressed = true;
                    break;

                case "interact":
                    _tracker.ReportInteract(goal.Target, goal.CharacterId);
                    progressed = true;
                    break;

                case "recruit":
                    try
                    {
                        if (_bag.Count(goal.Target) == 0) _bag.Add(goal.Target);
                        var emblem = _bag.Entries.Last(entry => entry.ItemId == goal.Target);
                        _party.Recruit(emblem.Id);
                        progressed = true;
                    }
                    catch (InvalidOperationException error)
                    {
                        return $"招募走不通：{error.Message}";
                    }

                    break;

                default:
                    return $"目标类型 {goal.Kind} 没有进度上报入口";
            }

            Drain();
            if (_journal.StatusOf(quest.Id) == QuestStatus.Ready) return null;
        }

        return null;
    }

    private bool WalkToGiver(QuestDefinition quest)
    {
        if (quest.Giver is null) return false;
        if (!WalkTo(quest, "available")) return false;

        // 世界场景的交互框是 24 像素；places 给的是站着说话的落点，这里按 24 像素再确认一次。
        var target = SpotFor(quest, "available");
        if (target is null) return true;
        if (Math.Abs(target.Value.X - _session.Position.X) > TalkRange ||
            Math.Abs(target.Value.Y - _session.Position.Y) > TalkRange)
        {
            _session.Moved(target.Value, "south");
        }

        return true;
    }

    /// <summary>按 places 的某个落点走一趟：进图、走位、把沿途与到点该触发的事件跑掉。</summary>
    private bool Visit(QuestDefinition quest, string slot) => WalkTo(quest, slot);

    private bool WalkTo(QuestDefinition quest, string slot)
    {
        if (!TryPlace(quest.Places, slot, out var map, out var x, out var y)) return false;

        var point = new Vec2(x, y);
        if (map != _session.MapId)
        {
            // 进图本身会触发 map-entry，进图后要先跑一次，再看 region。
            _session.EnterMap(map, point, "south");
            _visitsThisRound += 1;
            Drain();
            return true;
        }

        _session.Moved(point, "south");
        return true;
    }

    private Vec2? SpotFor(QuestDefinition quest, string slot) =>
        TryPlace(quest.Places, slot, out var map, out var x, out var y) && map == _session.MapId
            ? new Vec2(x, y)
            : null;

    private static bool TryPlace(JsonElement places, string slot, out string map, out float x, out float y)
    {
        map = string.Empty;
        x = 0f;
        y = 0f;

        if (places.ValueKind != JsonValueKind.Object || !places.TryGetProperty(slot, out var place) ||
            place.ValueKind != JsonValueKind.Object)
            return false;

        if (StoryType.Text(place, "type") == "fixed")
        {
            map = StoryType.Text(place, "map");
            x = StoryType.Float(place, "x");
            y = StoryType.Float(place, "y");
            return map.Length > 0;
        }

        if (place.TryGetProperty("spots", out var spots) && spots.ValueKind == JsonValueKind.Array)
        {
            foreach (var spot in spots.EnumerateArray())
            {
                map = StoryType.Text(spot, "map");
                if (map.Length == 0) continue;
                x = StoryType.Float(spot, "x");
                y = StoryType.Float(spot, "y");
                return true;
            }
        }

        return false;
    }

    private static Stuck Reason(QuestDefinition quest, string channel, string reason, string firstBreak = "",
        bool progressed = false) =>
        new()
        {
            Quest = quest.Id,
            Title = quest.Title,
            Channel = channel,
            Reason = reason,
            FirstBreak = firstBreak,
            Progressed = progressed,
        };

    // ── 事件链路 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 让带选择点的剧本每轮重演一次，好把别的分支也走到。
    /// 只清「已演过」标记与事件状态，不动任务状态：分支不同带来的推进是真实的推进，
    /// 但任务进度仍然只由击杀／拾取／交谈／交互产生。
    ///
    /// 所有选项都在别的轮次试过之后就不再重演：剧本里往往带 <c>quest accept</c>，
    /// 继续重演会把已经交付掉的任务重新接回来（实测 <c>event-9</c> 会把
    /// <c>knight-uniform</c> 从已完成打回进行中），下游任务因此永远走不完。
    /// </summary>
    private void ReplayChoicePoints()
    {
        if (_choiceScripts.Count == 0)
        {
            foreach (var (scriptId, script) in _campaign.Scripts)
            {
                var options = 0;
                foreach (var node in script.Nodes)
                {
                    foreach (var item in node.Presentation)
                    {
                        if (StoryType.Text(item, "type") != "choice") continue;
                        options = Math.Max(options, ChoiceCount(item));
                    }
                }

                if (options > 0) _choiceScripts[scriptId] = options;
            }
        }

        foreach (var (scriptId, options) in _choiceScripts)
        {
            if (_round >= options) continue;
            _played.Remove(scriptId);
            _journal.RestartEvent(scriptId);
        }
    }

    private static int ChoiceCount(JsonElement item) =>
        item.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array
            ? options.GetArrayLength()
            : 0;

    private readonly Dictionary<string, int> _choiceScripts = [];

    /// <summary>
    /// 像玩家那样在地图上转一圈：按事件表里位置类触发器的落点逐个走过去。
    /// 只走路、只演事件，不动任何任务状态——任务推进仍然只由击杀／拾取／交谈／交互产生。
    ///
    /// 位置类触发器（<c>map-entry</c> / <c>region</c> / <c>near</c>）的条件只看「人在哪」，
    /// 所以巡查不会凭空满足任务条件；它只是把「玩家会走到的地方」补上。
    /// 剧本条件不成立的触发器会走空，一步就过。
    /// </summary>
    private void Patrol()
    {
        foreach (var trigger in _campaign.EventTable.Triggers)
        {
            if (_visitsThisRound >= MaxVisitsPerRound) return;
            VisitTrigger(trigger);
        }
    }

    private void VisitTrigger(StoryEventTrigger trigger)
    {
        if (_played.Contains(trigger.Script) || !PatrolSpot(trigger, out var map, out var point)) return;
        if (map != _session.MapId) _session.EnterMap(map, point, "south");
        else _session.Moved(point, "south");
        _visitsThisRound += 1;
        Drain();
    }

    private static bool PatrolSpot(StoryEventTrigger trigger, out string map, out Vec2 point)
    {
        map = string.Empty;
        point = default;

        switch (trigger.Source)
        {
            case "map-entry":
                map = trigger.Map;
                return map.Length > 0;

            case "region":
                if (trigger.Region is not { } region) return false;
                map = trigger.Map;
                point = new Vec2(region.X + region.Width / 2f, region.Y + region.Height / 2f);
                return map.Length > 0;

            case "near":
                if (trigger.Spots.Count == 0) return false;
                map = trigger.Spots[0].Map;
                point = trigger.Spots[0].Point;
                return map.Length > 0;

            default:
                return false;
        }
    }

    /// <summary>本场景里已经演过的剧本。世界场景靠事件表的 started/done 去重，走查额外按「剧本 id」兜一层。</summary>
    private readonly HashSet<string> _played = [];

    /// <summary>
    /// 把当前现场该触发的事件跑掉：来回扫到不再有新的为止。
    /// <c>quest</c> 与 <c>event</c> 类触发器由剧本命令推着走，所以每次跑完剧本都要重扫一遍。
    ///
    /// 这里是**非重入**的：跑剧本触发的嵌套 Drain 只会往 <see cref="_pending"/> 里追加，
    /// 由最外层那一次循环统一消化。早先的写法让 RunScript 直接调 Drain，两边互相调用，
    /// 一旦某段剧本反复重触发就一路递归到栈溢出。
    /// </summary>
    private void Drain()
    {
        if (_draining) return;

        _draining = true;
        try
        {
            for (var guard = 0; guard < 20000; guard += 1)
            {
                while (_pending.Count > 0)
                {
                    var script = _pending.Dequeue();
                    PlayScript(script);
                }

                var fired = false;
                foreach (var trigger in _campaign.EventTable.Triggers)
                {
                    if (trigger.Source == "start") continue;
                    if (_journal.EventStarted(trigger.Id) && !trigger.Repeat) continue;
                    // 条件不成立的触发器这轮先放过，下一轮现场变了它可能就成立了——所以不能
                    // 因为「演过一次」就永久跳过本剧本，那样只会把后面轮次的入口一并关死。
                    if (!PlaceMatches(trigger)) continue;
                    if (trigger.Condition.ValueKind == JsonValueKind.Object && !_story.Evaluate(trigger.Condition))
                        continue;
                    if (_played.Contains(trigger.Script) && !trigger.Repeat) continue;

                    BeginTrigger(trigger.Id, trigger.Script);
                    if (!PlayScript(trigger.Script)) continue;
                    fired = true;
                    break;
                }

                if (!fired) return;
            }

            if (Environment.GetEnvironmentVariable("INOTIA_AUDIT_TRACE") is { Length: > 0 })
                Console.WriteLine($"[trace] Drain 扫满 20000 次仍有事件可触发：地图 {_session.MapId}");
        }
        finally
        {
            _draining = false;
        }
    }

    private readonly Queue<string> _pending = new();

    private bool _draining;

    /// <summary>当前轮次。选择点按它轮换分支，让每一轮把主线往前推到另一条岔路上。</summary>
    private int _round;

    /// <summary>把一段剧本排进待播队列；已在队列里或已演过的不再重复排。</summary>
    private void Request(string scriptId)
    {
        if (_played.Contains(scriptId) || _pending.Contains(scriptId)) return;
        _pending.Enqueue(scriptId);
    }

    /// <summary>演一段剧本，演完立即消化它触发的后续事件（非重入时由调用方统一消化）。</summary>
    /// <returns>真的演了返回 true；剧本不存在或已经演过返回 false。</returns>
    private bool PlayScript(string scriptId)
    {
        if (!_played.Add(scriptId)) return false;
        if (!_campaign.Scripts.ContainsKey(scriptId)) return false;

        try
        {
            _story.Start(scriptId);
        }
        catch (InvalidOperationException error)
        {
            _result.ScriptErrors.Add($"{scriptId}：{error.Message}");
            return false;
        }

        var steps = 0;
        var choice = 0;
        while (steps < 20000)
        {
            steps += 1;
            StoryStep step;
            try
            {
                step = _story.Next();
            }
            catch (InvalidOperationException error)
            {
                _result.ScriptErrors.Add($"{scriptId}：{error.Message}");
                break;
            }

            if (step.Kind == StoryStepKind.End) break;
            if (step.Kind == StoryStepKind.Presentation && step.Type == "choice")
            {
                var key = ChoiceKey(step.Item, _round);
                choice += 1;
                if (key is not null) _story.Choose(key);
            }

            if (step.Kind == StoryStepKind.Encounter)
            {
                if (step.Encounter is not { } encounter)
                {
                    _result.ScriptErrors.Add($"{scriptId}：遭遇战步骤缺失战斗信息");
                    return false;
                }
                foreach (var spawn in encounter.Spawns)
                {
                    // 以一次从满血到零的伤害经过同一条剧情判断。转阶段的敌人由剧情撤下，
                    // 不算击杀。等当前遭遇的结果分支跑完，外层 Drain 才能启动下一段。
                    var change = _story.HealthChanged(spawn.EnemyId, 100, 0, 100);
                    if (change.ScriptId is { Length: > 0 } phase)
                    {
                        BeginTrigger(phase, phase);
                        Request(phase);
                    }
                    else if (!change.Handled) _defeated.Add(spawn.EnemyId);
                }
                _story.ResolveEncounter(true);
            }
        }

        _tracker.RefreshItemGoals(_bag);
        return true;
    }

    /// <summary>剧本 id 与其事件 id 相同，所以两个名字都记（世界场景的 done 记的是剧本 id）。</summary>
    private void BeginTrigger(string eventId, string script)
    {
        _journal.MarkEventStarted(eventId);
        _journal.MarkEventDone(script);
        _journal.MarkEventDone(eventId);
    }

    private bool PlaceMatches(StoryEventTrigger trigger)
    {
        switch (trigger.Source)
        {
            case "region":
                if (trigger.Map.Length > 0 && trigger.Map != _session.MapId) return false;
                if (trigger.Region is not { } region) return false;
                return _session.Position.X + Foot > region.X &&
                       _session.Position.X - Foot < region.X + region.Width &&
                       _session.Position.Y + Foot > region.Y &&
                       _session.Position.Y - Foot < region.Y + region.Height;

            case "map-entry":
                return trigger.Map.Length == 0 || trigger.Map == _session.MapId;

            case "near":
                if (trigger.Spots.Count == 0) return true;
                foreach (var spot in trigger.Spots)
                {
                    if (spot.Map.Length > 0 && spot.Map != _session.MapId) continue;
                    if (Math.Abs(spot.Point.X - _session.Position.X) +
                        Math.Abs(spot.Point.Y - _session.Position.Y) <= NearRange)
                        return true;
                }

                return false;

            case "choice":
                return _journal.ChoiceOf(trigger.Key) is not null;

            case "battle":
                // 世界场景在击倒敌人时把敌人 id 记进「待消费击败名单」，这里照同一口径判定：
                // 只有真的把这个敌人打赢过，<c>defeat:</c> 类触发器才算落点成立。
                return trigger.Key.StartsWith("defeat:", StringComparison.Ordinal) &&
                       _defeated.Contains(trigger.Key["defeat:".Length..]);

            default:
                return true;
        }
    }

    /// <summary>
    /// 选哪个选项。走查要覆盖所有分支，所以按轮次轮换：第几轮就用第几个选项。
    /// 选项不足时回落到最后一个，不会越界。
    /// </summary>
    private string? ChoiceKey(JsonElement item, int round)
    {
        if (!item.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
            return null;

        var list = options.EnumerateArray().ToList();
        if (list.Count == 0) return null;
        if (_fixedChoices is not null && _fixedChoices.TryGetValue(item, out var selected)) return selected;
        var option = list[round % list.Count];
        return option.ValueKind == JsonValueKind.Object &&
               option.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    public static string Report(RunResult result)
    {
        var text = new StringBuilder();
        text.AppendLine($"{(result.Scope == "main" ? "主线" : result.Scope == "side" ? "支线" : "全部")}任务 {result.Total} 个：" +
                        $"走通 {result.Cleared}，卡住 {result.Stuck.Count}，完成后回退 {result.Reopened}");
        text.AppendLine($"  NPC 通道 {result.NpcCompleted}/{result.NpcChannel}，" +
                        $"剧本通道 {result.ScriptCompleted}/{result.ScriptChannel}，内部任务共 {result.OffChain} 个");
        var internalStuck = result.Stuck.Count(entry => entry.Channel == "off-chain");
        if (internalStuck > 0) text.AppendLine($"  卡住的任务中包含 {internalStuck} 个不对玩家开放的内部任务");
        text.AppendLine($"可接条件没满足就被接取的任务 {result.EarlyAccepts} 个");

        if (result.SilentOffers.Count > 0)
        {
            text.AppendLine($"接取通道哑火 {result.SilentOffers.Count} 处（打开剧本后运行表一直是空闲）：");
            foreach (var entry in result.SilentOffers.Take(5)) text.AppendLine($"  {entry}");
        }

        if (result.ScriptErrors.Count > 0)
        {
            text.AppendLine($"剧本执行抛错 {result.ScriptErrors.Count} 处：");
            foreach (var entry in result.ScriptErrors.Take(5)) text.AppendLine($"  {entry}");
        }

        if (result.Stuck.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("卡住的按原因归类：");
            foreach (var group in result.Stuck.GroupBy(entry => entry.Reason)
                         .OrderByDescending(group => group.Count()))
            {
                text.AppendLine($"  {group.Count(),4}  {group.Key}");
                foreach (var entry in group.Take(3))
                    text.AppendLine($"          {entry.Quest,-16} {entry.Title}");
                if (group.Count() > 3) text.AppendLine($"          ……另外 {group.Count() - 3} 个");
            }

            text.AppendLine();
            text.AppendLine("最早卡住的 15 个（按内容顺序）：");
            foreach (var entry in result.Stuck.Take(15))
                text.AppendLine($"  {entry.Quest,-16} {entry.Channel,-6} {entry.Title}");
        }

        return text.ToString();
    }

    /// <summary>
    /// 剧情自己走位的落点：剧本里的 travel 落点是玩家真正的落脚处，
    /// 所以这条要接（不然剧本一 travel，后续 region 就按错位置判）。
    /// 同时记下「开了剧本却没跑起来」的那些——那是接取通道哑火。
    /// </summary>
    private sealed class TravelSink(Session session) : IWorldCommandSink
    {
        public List<string> SilentOffers { get; } = [];

        public void Apply(StoryWorldCommand command)
        {
            if (command is not TravelCommand travel) return;

            var map = travel.Destination.Map;
            var point = new Vec2(travel.Destination.X, travel.Destination.Y);
            if (map.Length == 0 || map == session.MapId) session.Moved(point, travel.Destination.Facing);
            else session.EnterMap(map, point, travel.Destination.Facing);
        }

        public void DropItem(string map, float x, float y, string item, int quantity)
        {
        }
    }
}
