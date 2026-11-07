using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain.Story;

/// <summary>任务状态。顺序就是原版的生命周期：锁定 → 可接 → 已接 → 可交付 → 已完成。</summary>
public enum QuestStatus
{
    /// <summary>条件没满足（或内部任务），任务板上不该出现。</summary>
    Locked,

    /// <summary>可接取，任务板上可见。</summary>
    Available,

    /// <summary>已接，目标未完成。</summary>
    Active,

    /// <summary>目标已完成，等待交付。</summary>
    Ready,

    Completed,
}

/// <summary>剧本判断世界状态时用到的最小接口。</summary>
public interface IStoryWorld
{
    QuestStatus StatusOf(string questId);

    /// <summary>某段事件是否已经播完。</summary>
    bool EventDone(string eventId);

    /// <summary>玩家在某组选项里选过的值；没选过返回 <c>null</c>。</summary>
    string? ChoiceOf(string choiceId);

    /// <summary>剧情旗标。NPC 摆放规则（196 条）全靠它。</summary>
    bool Flag(string name);
}

/// <summary>
/// 世界状态 + 任务簿的持有者，对应原版 <c>Session</c> 里那一块：
/// 剧情旗标、选项、事件进度留在会话，任务状态机全在 <see cref="Book"/>（原版 <c>quest-book.ts</c>）。
///
/// 任务指令走 <see cref="Apply"/>：先预演成一份 <see cref="QuestPlan"/>，把物品增减与奖励
/// 落到背包／会话，再提交计划——与原版「整批一次提交」的写法一致。
/// </summary>
public sealed class QuestJournal : IStoryWorld, IStoryConditionContext
{
    private readonly Dictionary<string, bool> _flags = new();
    private readonly HashSet<string> _eventsStarted = [];
    private readonly HashSet<string> _eventsDone = [];
    private readonly Dictionary<string, string> _choices = new();

    public QuestJournal(CampaignContent? campaign = null)
    {
        Campaign = campaign;
        Book = new QuestBook(
            campaign?.Quests ?? [],
            BuildContext,
            campaign?.SideQuestIds ?? new HashSet<string>());
    }

    public CampaignContent? Campaign { get; }

    /// <summary>任务簿本体。状态机、目标计数、运行池、事实序号都在里面。</summary>
    public QuestBook Book { get; }

    /// <summary>任务物品与装备判定要读背包；世界场景初始化时接上。</summary>
    public Bag? Bag { get; set; }

    /// <summary>奖励的经验与金币入账到这里。</summary>
    public Session? Session { get; set; }

    /// <summary>职业决定「只有本职业能拿的奖励物品」发不发。</summary>
    public Func<string?>? ClassIdProvider { get; set; }

    /// <summary>最近一次被拒绝的任务指令原因，供日志用。</summary>
    public string? LastRejection { get; private set; }

    /// <summary>遇到不认识的条件时回报一次，剧本侧拿它打日志。</summary>
    public Action<string>? UnknownCondition { get; set; }

    // ── 任务指令 ──────────────────────────────────────────────────────────

    /// <summary>
    /// 执行一批任务指令：预演 → 物品增减与奖励落地 → 提交。
    /// 物品不足时在这里抛出，整批不落地（与原版事务同语义）。
    /// </summary>
    public QuestPlan Apply(params QuestCommand[] commands)
    {
        var plan = Book.Plan(commands);

        // 同一轮结算不能发两次（原版在事务里判 `任务奖励已结算`）：先整批判完，
        // 再动背包与回执账，免得中途抛错留下半批。
        foreach (var settlement in plan.Rewards)
            if (HasReceipt(settlement.Quest, settlement.Cycle))
                throw new InvalidOperationException("任务奖励已结算");

        foreach (var item in plan.ItemRemovals)
        {
            var held = Bag?.Count(item.Item) ?? 0;
            if (held < item.Quantity)
                throw new InvalidOperationException($"剧情物品 {item.Item} 不足");
        }

        if (Bag is not null)
        {
            foreach (var item in plan.ItemRemovals) Bag.Remove(item.Item, item.Quantity);
            foreach (var item in plan.ItemGrants) Bag.Add(item.Item, item.Quantity);
        }

        foreach (var settlement in plan.Rewards)
        {
            Session?.GrantReward(settlement.Reward.Experience, settlement.Reward.Money);
            RecordReceipt(settlement);
        }

        Book.Commit(plan);
        return plan;
    }

    /// <summary>按背包重算物品类目标与可接状态。原版每次提交结束都会跑一次。</summary>
    public void Refresh() => Apply(QuestCommand.Refresh());

    /// <summary>
    /// 接取任务。返回是否接上；内部任务只接受 <c>script</c> 来源。
    /// 接取时的任务道具发放、<c>talk</c> 类当场转「可交付」都在任务簿里一次做完。
    /// </summary>
    public bool Accept(string questId, string? source = null)
    {
        // 原版对「已经就是进行中」的接取是空操作，不报错；这里照做，但把「没发生接取」回报给调用方。
        var before = StatusOf(questId);
        if (before is QuestStatus.Active or QuestStatus.Ready) return false;
        return TryApply([QuestCommand.Accept(questId, source: source)]);
    }

    /// <summary>目标全部达成（剧本直接判定）。</summary>
    public bool Ready(string questId) => TryApply([QuestCommand.ScriptReady(questId)]);

    /// <summary>交付结算。只能从「可交付」结算，否则拒绝。</summary>
    public bool Complete(string questId) => TryApply([QuestCommand.Complete(questId)]);

    /// <summary>
    /// 交付结算：收走交付物、发放奖励，返回这次的结算回执。
    /// 调用方要先确认状态是「可交付」，否则任务簿会拒绝。
    /// </summary>
    public QuestSettlement? Settle(string questId)
    {
        var plan = Apply(QuestCommand.Complete(questId));
        return plan.Rewards.FirstOrDefault();
    }

    /// <summary>把任务退回「锁定」并清空计数（下一轮由条件决定是否重新可接）。</summary>
    public bool Reset(string questId) => TryApply([QuestCommand.Reset(questId)]);

    // ── 奖励回执（原版 session.receipts） ─────────────────────────────────

    /// <summary>结算回执账：按「任务 + 轮次」唯一，保留结算先后。</summary>
    private readonly List<QuestSettlement> _receipts = [];
    private readonly Dictionary<string, int> _receiptIndex = new(StringComparer.Ordinal);

    private static string ReceiptKey(string quest, int cycle) => quest + "\0" + cycle;

    /// <summary>已结算的回执（按结算顺序）。</summary>
    public IReadOnlyList<QuestSettlement> Receipts => _receipts;

    /// <summary>这一轮是不是已经结算过（原版 <c>任务奖励已结算</c> 的判据）。</summary>
    public bool HasReceipt(string questId, int cycle) => _receiptIndex.ContainsKey(ReceiptKey(questId, cycle));

    private void RecordReceipt(QuestSettlement settlement)
    {
        var key = ReceiptKey(settlement.Quest, settlement.Cycle);
        if (_receiptIndex.ContainsKey(key)) throw new InvalidOperationException("任务奖励已结算");
        _receiptIndex[key] = _receipts.Count;
        _receipts.Add(settlement);
    }

    /// <summary>
    /// 取回执（原版 <c>rewardReceiptFor</c>）：给了轮次就取那一轮，没给就取该任务最近的一条。
    /// 「任务完成」弹窗按它列奖励——剧本里的 <c>quest-popup</c> 与结算不在同一条调用链上，
    /// 只能从这份账里取。
    /// </summary>
    public RewardReceipt? RewardReceiptFor(string questId, int? cycle = null)
    {
        if (cycle is { } exact)
            return _receiptIndex.TryGetValue(ReceiptKey(questId, exact), out var at) ? _receipts[at].Reward : null;

        for (var index = _receipts.Count - 1; index >= 0; index--)
            if (_receipts[index].Quest == questId) return _receipts[index].Reward;
        return null;
    }

    /// <summary>存档用：回执账转成可序列化的一串（顺序即结算顺序）。</summary>
    public List<QuestReceiptState> CaptureReceipts() => [.. _receipts.Select(settlement => new QuestReceiptState
    {
        Quest = settlement.Quest,
        Cycle = settlement.Cycle,
        Experience = settlement.Reward.Experience,
        Money = settlement.Reward.Money,
        Items = [.. settlement.Reward.Items.Select(item => new QuestReceiptItemState
        {
            Item = item.Item,
            Quantity = item.Quantity,
        })],
    })];

    /// <summary>
    /// 读档用：先验再填。校验口径照原版 <c>restoreState</c>：任务必须在内容里、
    /// 「任务 + 轮次」不重复、轮次不超过该任务已完成的轮数、奖励数值都是非负整数、
    /// 物品在目录里（目录为空时跳过，与原版 <c>Object.keys(...).length &amp;&amp;</c> 那道守卫一致）。
    /// </summary>
    public void RestoreReceipts(IReadOnlyList<QuestReceiptState>? states)
    {
        _receipts.Clear();
        _receiptIndex.Clear();
        if (states is null) return;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            var key = ReceiptKey(state.Quest, state.Cycle);
            var known = Campaign?.FindQuest(state.Quest) ?? null;
            if (known is null || !seen.Add(key) || state.Cycle < 0)
                throw new InvalidOperationException("检查点奖励记录无效");
            if (state.Cycle > Book.CompletedCycles(state.Quest))
                throw new InvalidOperationException("检查点奖励与任务周期不一致");
            if (state.Experience < 0 || state.Money < 0)
                throw new InvalidOperationException("检查点奖励内容无效");

            var receipt = new RewardReceipt { Experience = state.Experience, Money = state.Money };
            foreach (var item in state.Items)
            {
                if (item.Item.Length == 0 || item.Quantity <= 0 ||
                    (Bag?.Catalog.HasDefinitions == true && !Bag.Catalog.Has(item.Item)))
                    throw new InvalidOperationException("检查点奖励内容无效");
                receipt.Items.Add(new RewardItem(item.Item, item.Quantity));
            }

            _receiptIndex[key] = _receipts.Count;
            _receipts.Add(new QuestSettlement(state.Quest, state.Cycle, receipt));
        }
    }

    /// <summary>记一次事实（说过话／动过手／打倒过／招到过）。</summary>
    public QuestPlan EmitFact(string kind, string target, string source, string? characterId = null,
        int? quantity = null)
    {
        var sequence = Book.FactSequence(source) + 1;
        return Apply(QuestCommand.EmitFact(new QuestFact
        {
            Kind = kind,
            Target = target,
            CharacterId = characterId,
            Quantity = quantity,
            Occurrence = new QuestFactOrigin(source, sequence),
        }));
    }

    private bool TryApply(QuestCommand[] commands)
    {
        try
        {
            Apply(commands);
            LastRejection = null;
            return true;
        }
        catch (InvalidOperationException error)
        {
            LastRejection = error.Message;
            return false;
        }
    }

    // ── 查询 ──────────────────────────────────────────────────────────────

    public QuestStatus StatusOf(string questId) => Book.Status(questId);

    public bool Accepted(string questId) => Book.Accepted(questId);

    public bool Visible(string questId) => Book.Visible(questId);

    public int CompletedCycles(string questId) => Book.CompletedCycles(questId);

    public int GoalCount(string questId, string goalId) =>
        Book.State(questId)?.GoalCount(goalId) ?? 0;

    public IReadOnlyList<string> RunningQuestIds => Book.RunningQuestIds;

    /// <summary>
    /// 进行中任务里指到这个目标的可交互目标（原版 <c>session.waitingGoals</c>）。
    ///
    /// `talk` 与 `interact` 导出后都落在 NPC 的 `actor` 上，对玩家是同一件事：走过去交互。
    /// 同一个 target 可能同时挂着两条，调用方要按 kind 各记一次事实。
    /// </summary>
    public List<(string Kind, string Target)> WaitingGoals(string target, string? characterId = null)
    {
        var goals = new List<(string Kind, string Target)>();
        var campaign = Campaign;
        if (campaign is null) return goals;

        foreach (var quest in campaign.Quests)
        {
            if (StatusOf(quest.Id) != QuestStatus.Active) continue;
            foreach (var goal in quest.Goals)
            {
                if (goal.Kind is not ("talk" or "interact")) continue;
                // 目标与事实都写了人物编号时按它比对，否则按 target——与原版同一口径。
                var matches = characterId is not null && goal.CharacterId is not null
                    ? goal.CharacterId == characterId
                    : goal.Target == target;
                if (matches) goals.Add((goal.Kind, goal.Target));
            }
        }

        return goals;
    }

    /// <summary>已接任务的 id → 状态，日志与 HUD 用。</summary>
    public IReadOnlyDictionary<string, QuestStatus> Entries =>
        Book.ProgressEntries()
            .Where(pair => pair.Value.Status != QuestStatus.Locked)
            .ToDictionary(pair => pair.Key, pair => pair.Value.Status);

    /// <summary>
    /// 剧情世界（原版 <c>session.storyWorld</c>）。接上以后，剧情旗标与玩家选择都记在它里面——
    /// 原版这两个集合本来就住在 <c>StoryWorldState</c>，任务簿只是读它们。
    /// 没有接会话的独立用法（单测、工具）仍用本类自己的字典。
    /// </summary>
    public StoryWorldState? StoryWorld { get; set; }

    // ── 世界状态 ──────────────────────────────────────────────────────────

    /// <summary>剧情旗标。<c>flag</c> 命令写入，后续分支条件会读它。</summary>
    public bool Flag(string name) => StoryWorld?.HasFlag(name) ?? (_flags.TryGetValue(name, out var value) && value);

    public void SetFlag(string name, bool value)
    {
        if (StoryWorld is not null) StoryWorld.Apply(new FlagCommand(name, value));
        else _flags[name] = value;
    }

    public IReadOnlyDictionary<string, bool> Flags => _flags;

    /// <summary>事件已开演（用来防止同一段剧情反复触发）。</summary>
    public void MarkEventStarted(string eventId) => _eventsStarted.Add(eventId);

    public bool EventStarted(string eventId) => _eventsStarted.Contains(eventId);

    /// <summary>事件播完。<c>event</c> 类条件（「某事件完成后」）读这个。</summary>
    public void MarkEventDone(string eventId) => _eventsDone.Add(eventId);

    public bool EventDone(string eventId) => _eventsDone.Contains(eventId);

    /// <summary>
    /// 存档用：把事件进度收成两份可序列化的名单（按 id 排序，写档稳定、便于对拍）。
    /// 原版这份状态跟着剧情运行时一起进快照（<c>story-runtime.ts</c> 的 <c>eventStatus</c>）。
    /// </summary>
    public StoryEventState CaptureEvents() => new()
    {
        Started = [.. _eventsStarted.OrderBy(id => id, StringComparer.Ordinal)],
        Done = [.. _eventsDone.OrderBy(id => id, StringComparer.Ordinal)],
    };

    /// <summary>
    /// 读档用：先清空再填。旧档没有这段就是空名单——不能沿用读档前那份进程内标记，
    /// 否则重开的存档会带着上一次运行的「已演过」记录，一次性事件反而演不出来。
    /// </summary>
    public void RestoreEvents(StoryEventState? state)
    {
        _eventsStarted.Clear();
        _eventsDone.Clear();
        if (state is null) return;
        foreach (var id in state.Started)
            if (!string.IsNullOrEmpty(id)) _eventsStarted.Add(id);
        foreach (var id in state.Done)
            if (!string.IsNullOrEmpty(id)) _eventsDone.Add(id);
    }

    /// <summary>
    /// 把某个事件放回「没演过」。只在读档续播接不上时用：宁可让它按触发条件重演一遍，
    /// 也别留下「已开演」却永远不会继续的死档。
    /// </summary>
    public void RestartEvent(string eventId)
    {
        _eventsStarted.Remove(eventId);
        _eventsDone.Remove(eventId);
    }

    /// <summary>玩家的选择。<c>choice</c> 类条件读这个。</summary>
    public void RecordChoice(string choiceId, string value)
    {
        if (StoryWorld is not null) StoryWorld.Apply(new ChoiceCommand(choiceId, value));
        else _choices[choiceId] = value;
    }

    public string? ChoiceOf(string choiceId) =>
        StoryWorld?.Choice(choiceId) ?? _choices.GetValueOrDefault(choiceId);

    // ── IStoryConditionContext ────────────────────────────────────────────

    /// <summary>任务的当前状态（<see cref="IStoryConditionContext"/> 用的入口）。</summary>
    QuestStatus IStoryConditionContext.QuestStatus(string id) => Book.Status(id);

    public string EventStatus(string id) =>
        _eventsDone.Contains(id) ? "completed" : _eventsStarted.Contains(id) ? "running" : "idle";

    public int QuestCompletedCycles(string id) => Book.CompletedCycles(id);

    public string? Choice(string id) => ChoiceOf(id);

    /// <summary>
    /// 世界键。<c>map</c> 取当前落点所在的地图（原版 <c>worldValue</c>），
    /// 其余键没有内容在用，返回 <c>null</c>。
    /// </summary>
    public object? World(string key) => key == "map" ? StoryWorld?.CurrentLocation?.Map : null;

    private readonly Dictionary<string, QuestDefinition?> _slotCache = new();
    private (int Journal, int Bag) _slotStamp = (-1, -1);

    /// <summary>
    /// 某个 NPC 头顶的任务槽，按「任务簿版本 + 背包版本」缓存。
    /// 原版 <c>npcQuestSlot</c> 也是这么缓存的：HUD 每帧都问一遍，不能每帧重扫 505 个任务。
    /// </summary>
    public QuestDefinition? SlotFor(string actor, string? characterId)
    {
        if (Campaign is null) return null;

        var stamp = (Book.Version, Bag?.Revision ?? -1);
        if (stamp != _slotStamp)
        {
            _slotStamp = stamp;
            _slotCache.Clear();
        }

        var key = actor + "\0" + (characterId ?? string.Empty);
        if (!_slotCache.TryGetValue(key, out var cached))
        {
            cached = NpcInteraction.QuestSlot(Campaign, this, actor, characterId);
            _slotCache[key] = cached;
        }

        return cached;
    }

    /// <summary>任务簿用的条件上下文：世界状态来自本对象，物品与职业来自背包／会话。</summary>
    public QuestContext BuildContext() => new()
    {
        // 任务簿在构造时会先跑一次 refresh，那时 Book 还没赋上；这里用空条件兜住。
        StatusOf = id => Book is null ? QuestStatus.Locked : Book.Status(id),
        CompletedCyclesOf = id => Book is null ? 0 : Book.CompletedCycles(id),
        EventStatusOf = EventStatus,
        ChoiceOf = ChoiceOf,
        FlagOf = Flag,
        WorldOf = World,
        ItemCount = item => Bag?.Count(item) ?? 0,
        EquippedItemCount = item => Bag?.WornInstances.Values
            .Count(entry => entry.ItemId == item) ?? 0,
        ClassId = ClassIdProvider?.Invoke(),
        Unknown = UnknownCondition,
    };

    public static string Name(QuestStatus status) => status switch
    {
        QuestStatus.Locked => "锁定",
        QuestStatus.Available => "未接",
        QuestStatus.Active => "进行中",
        QuestStatus.Ready => "可交付",
        QuestStatus.Completed => "已完成",
        _ => status.ToString(),
    };

    public static QuestStatus? Parse(string text) => text switch
    {
        "locked" => QuestStatus.Locked,
        "available" => QuestStatus.Available,
        "active" => QuestStatus.Active,
        "ready" => QuestStatus.Ready,
        "completed" => QuestStatus.Completed,
        _ => null,
    };
}

/// <summary>
/// 剧情事件进度：哪些事件开演过、哪些播完了（原版 <c>story-runtime.ts</c> 的 <c>eventStatus</c>）。
///
/// 原版这份表跟着运行时快照一起进存档与检查点；Godot 版会话没有运行时对象，单独存一份。
/// 少了它，读档后一次性事件（<c>repeat: false</c>）能重演，「某事件完成后」这类条件也会
/// 退化成「这次运行里还没演过」。
/// </summary>
public sealed class StoryEventState
{
    /// <summary>开演过的事件 id（原版 <c>running</c> 一档）。</summary>
    public List<string> Started { get; set; } = [];

    /// <summary>已经播完的事件 id（原版 <c>completed</c> 一档）。</summary>
    public List<string> Done { get; set; } = [];
}
