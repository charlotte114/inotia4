using System;
using System.Collections.Generic;
using System.Linq;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 任务目标的记账入口。原版的进度不是「谁想到就改一下数字」，而是统一的一类**事实**：
/// 说过话（<c>talk</c>）、动过手（<c>interact</c>）、打倒了一个（<c>defeat</c>）、
/// 招到了一个人（<c>recruit</c>）。事实带着来源与单调递增的序号交给任务簿，
/// 由它去对每个进行中任务的同类型目标加数——重复上报的旧事实会被序号挡掉。
///
/// 这里只负责「把世界里发生的事翻译成事实」，状态机仍在 <see cref="QuestBook"/>。
/// </summary>
public sealed class QuestTracker
{
    private readonly CampaignContent _campaign;
    private readonly QuestJournal _journal;

    public QuestTracker(CampaignContent campaign, QuestJournal journal)
    {
        _campaign = campaign;
        _journal = journal;
    }

    /// <summary>进度查询，HUD 与测试共用。</summary>
    public int CountOf(string questId, string goalId) => _journal.GoalCount(questId, goalId);

    /// <summary>
    /// 击倒一个敌人。返回因此变为「可交付」的任务 id——
    /// 剧本与界面要用这个时机提示玩家「可以回去交任务了」。
    /// </summary>
    public List<string> ReportDefeat(string enemyId) =>
        Emit("defeat", enemyId, "combat");

    /// <summary>与世界物件交互（拉杆、机关、任务目标物）。</summary>
    public List<string> ReportInteract(string target, string? characterId = null) =>
        Emit("interact", target, "interaction", characterId);

    /// <summary>与 NPC 说话。交付时的对话汇报也走这条。</summary>
    public List<string> ReportTalk(string target, string? characterId = null) =>
        Emit("talk", target, "talk", characterId);

    /// <summary>招募到伙伴（目标写的是物品 id，原版同样按物品收人）。</summary>
    public List<string> ReportRecruit(string item) =>
        Emit("recruit", item, "recruit");

    /// <summary>
    /// 按背包重新数一遍 <c>item</c> 目标（151 个任务用它）。任务物品在接取时发放、
    /// 交付时收走，数量会随剧情变化，所以要在背包变动后调用。
    /// </summary>
    public List<string> RefreshItemGoals(Character.Bag inventory)
    {
        var before = SnapshotRunning();
        _journal.Refresh();
        return CollectReady(before);
    }

    /// <summary>
    /// HUD 上的任务指引：运行池里第一个「进行中」或「可交付」的任务。
    /// 没有进行中的任务返回 <c>null</c>。
    /// </summary>
    public QuestDefinition? Guidance()
    {
        foreach (var id in _journal.RunningQuestIds)
            if (_journal.StatusOf(id) is QuestStatus.Active or QuestStatus.Ready)
                return _campaign.FindQuest(id);

        return _campaign.Quests.FirstOrDefault(quest =>
            _journal.StatusOf(quest.Id) is QuestStatus.Active or QuestStatus.Ready);
    }

    /// <summary>一个目标当前的展示文本，例如 <c>格里普顿伯爵 0/1</c>。</summary>
    public string GoalText(QuestDefinition quest)
    {
        if (quest.Goals.Length == 0) return string.Empty;

        var parts = quest.Goals
            .Select(goal => $"{(goal.Label.Length > 0 ? goal.Label : goal.Target)} " +
                            $"{CountOf(quest.Id, goal.Id)}/{goal.Quantity}")
            .ToList();

        var text = string.Join("，", parts);
        return _journal.StatusOf(quest.Id) == QuestStatus.Ready ? $"{text}（可交付）" : text;
    }

    private List<string> Emit(string kind, string target, string source, string? characterId = null)
    {
        var before = SnapshotRunning();
        _journal.EmitFact(kind, target, source, characterId);
        return CollectReady(before);
    }

    private Dictionary<string, QuestStatus> SnapshotRunning() =>
        _journal.RunningQuestIds.Distinct().ToDictionary(id => id, _journal.StatusOf);

    private List<string> CollectReady(Dictionary<string, QuestStatus> before) =>
        _journal.RunningQuestIds
            .Where(id => _journal.StatusOf(id) == QuestStatus.Ready &&
                         before.GetValueOrDefault(id) != QuestStatus.Ready)
            .Distinct()
            .ToList();
}
