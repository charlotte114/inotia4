using System;
using System.Collections.Generic;
using System.Linq;

namespace Inotia4.Domain.Story;

/// <summary>
/// CAT_129_AUDIT E6：原包服务 997 的 13 组快捷达成，不含隐藏连接任务。
/// 本地把服务购买替换为在任务页确认消耗一枚开放之符文。仅达成目标，奖励仍由交付结算。
/// </summary>
public static class DungeonRune
{
    private static readonly Dictionary<string, string[]> Targets = new()
    {
        ["native-group-183"] = ["quest-373", "quest-374"],
        ["native-group-184"] = ["quest-376", "quest-377"],
        ["native-group-232"] = ["quest-379", "quest-380"],
        ["native-group-191"] = ["quest-391", "quest-392"],
        ["native-group-192"] = ["quest-394", "quest-395"],
        ["native-group-193"] = ["quest-397", "quest-398"],
        ["native-group-198"] = ["quest-417", "quest-418"],
        ["native-group-199"] = ["quest-420", "quest-421"],
        ["native-group-200"] = ["quest-423", "quest-424"],
        ["native-group-202"] = ["quest-434", "quest-435"],
        ["native-group-203"] = ["quest-437", "quest-438"],
        ["native-group-204"] = ["quest-440", "quest-441"],
        ["native-group-206"] = ["quest-482"],
    };

    private static readonly HashSet<string> Eligible = Targets.Values.SelectMany(ids => ids).ToHashSet();

    private static string Flag(string quest, int cycle) => $"dungeon-rune:{quest}:{cycle}";

    // 以任务和轮次记录，避免背包刷新或读档时又要求交碎片，也不会影响下一轮。
    internal static bool Cleared(string quest, int cycle, Func<string, bool> flag) =>
        Eligible.Contains(quest) && flag(Flag(quest, cycle));

    internal static IEnumerable<QuestHandover> Handover(QuestDefinition quest, int cycle, Func<string, bool> flag) =>
        Cleared(quest.Id, cycle, flag) ? [] : quest.HandoverItems;

    public static bool CanClear(QuestJournal journal, string groupId)
    {
        if (!Targets.TryGetValue(groupId, out var ids) || journal.StatusOf(ids[0]) != QuestStatus.Active)
            return false;
        var group = journal.Campaign?.GroupTable.FirstOrDefault(entry => entry.Id == groupId);
        return group is not null && ids.All(id => group.QuestIds.Contains(id) && journal.Visible(id) &&
            journal.StatusOf(id) != QuestStatus.Locked);
    }

    public static string? Unavailable(QuestJournal journal)
    {
        var rune = journal.Bag?.Entries.FirstOrDefault(entry => entry.ItemId == ItemUseRules.AbsoluteRune);
        if (rune is null) return "缺少开放之符文";
        if (rune.Locked) return "开放之符文已锁定";
        return null;
    }

    public static bool Use(QuestJournal journal, string groupId)
    {
        if (journal.Session is not { } session || session.Journal != journal ||
            journal.Bag is not { } bag || bag != session.Bag || Unavailable(journal) is not null)
            return false;
        journal.Refresh();
        if (!CanClear(journal, groupId)) return false;
        var targets = Targets[groupId];
        if (journal.RunningQuestIds.Count + targets.Count(id => journal.StatusOf(id) == QuestStatus.Available)
            > QuestBook.RunningLimit) return false;

        return session.Transaction(() =>
        {
            if (!bag.Remove(ItemUseRules.AbsoluteRune, 1)) return false;
            foreach (var id in targets)
            {
                if (journal.StatusOf(id) == QuestStatus.Available)
                    journal.Apply(QuestCommand.Accept(id, source: "script"));
                if (journal.Book.State(id) is not { Status: QuestStatus.Active } state) continue;
                journal.SetFlag(Flag(id, state.Cycle), true);
                session.QuestItems.Cancel(id, session.GroundLoot);
            }
            journal.Refresh();
            if (targets.Any(id => journal.StatusOf(id) is not (QuestStatus.Ready or QuestStatus.Completed)))
                throw new InvalidOperationException("地下城目标未能达成，已退回符文。");
            return true;
        });
    }
}
