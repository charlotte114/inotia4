using System.Collections.Generic;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain.Story;

/// <summary>
/// NPC 侧接取的入口，对应原版 <c>QuestCommand.accept</c> 里 <c>source: 'interaction'</c> 那一支。
///
/// 接取不只是把状态改成「进行中」：任务道具要当场发放、<c>completion: talk</c> 的任务要立刻转
/// 「可交付」。这两件事现在都在任务簿的 <c>accept</c> 分支里，这里只把来源标清楚——
/// 内部任务（<c>completion: internal</c>）只接受剧情授予，走 NPC 一律被拒。
/// </summary>
public static class QuestRules
{
    /// <summary>接取任务。返回是否接上。</summary>
    public static bool Accept(CampaignContent campaign, QuestJournal journal, Bag? inventory, string questId) =>
        journal.Accept(questId, "interaction");

    /// <summary>接取时随任务发放的道具清单，供界面打日志用。</summary>
    public static IReadOnlyList<QuestHandover> OnAcceptItems(CampaignContent campaign, string questId) =>
        campaign.FindQuest(questId)?.OnAcceptItems ?? [];
}
