using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain.Story;

/// <summary>
/// NPC 交互的任务槽与结算，对应原版 <c>session.npcQuestSlot</c> + <c>director.talk/settle</c>。
///
/// 原版 NPC 交互只执行任务槽 0（<c>NPCSYSTEM_MakeFunctionList</c> 命中即返回）：
/// 待交付独占 → 主线可接 → 第一条可接支线 → 进行中。不提供任务选择列表。
/// </summary>
public static class NpcInteraction
{
    /// <summary>这个 NPC（按 actor + characterId）是不是某任务的发布者/交付人。</summary>
    public static bool MatchesActor(QuestDefinition quest, string actor, string? characterId, bool delivery)
    {
        var expectedActor = delivery ? quest.Delivery ?? quest.Giver : quest.Giver;
        var expectedCharacter = delivery ? quest.DeliveryCharacterId ?? quest.GiverCharacterId : quest.GiverCharacterId;

        // 内容里 characterId 一定存在时以它为准（同一 actor 摆多处，只有一处是真发布人）；
        // 都没有时退回按 actor 匹配。
        return characterId is not null && expectedCharacter is not null
            ? characterId == expectedCharacter
            : actor == expectedActor;
    }

    /// <summary>
    /// 这个 NPC 头顶的任务槽。优先级：可交付（含隐藏任务）→ 可接（主线优先，其次第一条）→ 进行中。
    /// 返回 <c>null</c> 表示这个 NPC 没有任务可谈，交互就是一句闲话。
    /// </summary>
    public static QuestDefinition? QuestSlot(
        CampaignContent campaign, QuestJournal journal, string actor, string? characterId)
    {
        journal.Refresh();

        // 1. 待交付独占：按**运行池**顺序取第一条（接取顺序，不是内容顺序）。
        //    隐藏任务同样在运行池里，这一段不因为日志不可见而跳过。
        foreach (var id in journal.RunningQuestIds)
        {
            if (journal.StatusOf(id) != QuestStatus.Ready) continue;
            var quest = campaign.FindQuest(id);
            if (quest is not null && MatchesActor(quest, actor, characterId, delivery: true)) return quest;
        }

        // 2. 可接：内容顺序扫一遍，主线优先，其次第一条。隐藏任务与内部任务不进槽。
        var available = campaign.Quests
            .Where(quest => journal.StatusOf(quest.Id) == QuestStatus.Available &&
                            journal.Visible(quest.Id) &&
                            MatchesActor(quest, actor, characterId, delivery: false))
            .ToList();

        var main = available.FirstOrDefault(quest => campaign.KindOfQuest(quest.Id) == "main");
        if (main is not null) return main;
        if (available.Count > 0) return available[0];

        // 3. 进行中：给玩家看进度文本，同样按运行池顺序。
        foreach (var id in journal.RunningQuestIds)
        {
            if (journal.StatusOf(id) != QuestStatus.Active) continue;
            var quest = campaign.FindQuest(id);
            if (quest is not null && MatchesActor(quest, actor, characterId, delivery: true)) return quest;
        }

        return null;
    }

    /// <summary>
    /// 交互一次会发生什么。视图层照着执行：有脚本就演脚本，没脚本才用弹窗兜底
    /// （原版注释说得明白：有交付脚本时由脚本里的 quest-popup 负责提示，避免同一个窗弹两次）。
    /// </summary>
    public static InteractionPlan Interact(
        CampaignContent campaign, QuestJournal journal, string actor, string? characterId,
        string? hint, string? description)
    {
        var quest = QuestSlot(campaign, journal, actor, characterId);
        if (quest is null) return InteractionPlan.Idle(hint is { Length: > 0 } ? hint : description ?? "一路小心。");

        return journal.StatusOf(quest.Id) switch
        {
            QuestStatus.Available => quest.OfferScript is { Length: > 0 }
                ? InteractionPlan.PlayScript(quest.OfferScript, quest.Id)
                : InteractionPlan.Accept(quest.Id, quest.Title),
            QuestStatus.Ready => quest.CompleteScript is { Length: > 0 }
                ? InteractionPlan.PlayScript(quest.CompleteScript, quest.Id)
                : InteractionPlan.Complete(quest.Id, quest.Title),
            _ => InteractionPlan.Progress(quest.Id, quest.Title, quest.ProgressText),
        };
    }

    /// <summary>
    /// 交付结算：收走 <c>handoverItems</c>（不足时返回 <c>null</c>，不结算），
    /// 发放经验/金钱/物品并给出回执。与任务簿的 <c>settle</c> 同一笔账——
    /// 物品、经验、金币都由任务簿的计划落地，这里只把回执取出来给界面。
    /// </summary>
    public static RewardReceipt? Settle(CampaignContent campaign, QuestJournal journal, string questId)
    {
        var quest = campaign.FindQuest(questId);
        if (quest is null) return null;

        var held = journal.Bag;
        foreach (var handover in quest.HandoverItems)
        {
            var amount = handover.Removal == "all-matching" ? held?.Count(handover.Item) ?? 0 : handover.Quantity;
            if ((held?.Count(handover.Item) ?? 0) < amount) return null;
        }

        if (journal.StatusOf(questId) != QuestStatus.Ready) return null;

        var settlement = journal.Settle(questId);
        return settlement?.Reward;
    }
}

/// <summary>交互的结果。视图层按 <see cref="Kind"/> 分发。</summary>
public sealed class InteractionPlan
{
    public enum PlanKind
    {
        /// <summary>没有任务，说一句闲话（<see cref="Text"/>）。</summary>
        Idle,

        /// <summary>演接取/交付脚本（<see cref="ScriptId"/>）。</summary>
        PlayScript,

        /// <summary>直接接任务并弹「任务开始」。</summary>
        Accept,

        /// <summary>直接结算并弹「任务完成」。</summary>
        Complete,

        /// <summary>进行中，展示进度文本。</summary>
        Progress,
    }

    private InteractionPlan(PlanKind kind, string questId, string title, string? scriptId, string? text)
    {
        Kind = kind;
        QuestId = questId;
        Title = title;
        ScriptId = scriptId;
        Text = text;
    }

    public PlanKind Kind { get; }

    public string QuestId { get; }

    public string Title { get; }

    public string? ScriptId { get; }

    public string? Text { get; }

    public static InteractionPlan Idle(string text) => new(PlanKind.Idle, string.Empty, string.Empty, null, text);

    public static InteractionPlan PlayScript(string scriptId, string questId) =>
        new(PlanKind.PlayScript, questId, string.Empty, scriptId, null);

    public static InteractionPlan Accept(string questId, string title) =>
        new(PlanKind.Accept, questId, title, null, null);

    public static InteractionPlan Complete(string questId, string title) =>
        new(PlanKind.Complete, questId, title, null, null);

    public static InteractionPlan Progress(string questId, string title, string? text) =>
        new(PlanKind.Progress, questId, title, null, text);
}
