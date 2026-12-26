using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>
    /// 剧本状态机走查。逐段换一套干净的任务簿、背包与会话——同一套状态连着跑 693 段，
    /// 前一段接的任务、交的物品会漏给后一段，停因就不可复现了。每段开跑前按剧本 id
    /// 预置它天然需要的起点：
    /// - <c>complete:quest-N</c>：N 已可交付（目标集齐、交付物在手）；
    /// - <c>next:quest-A:quest-B</c>：A 已完成、B 可接；
    /// - <c>event-*</c>：内容现场表里挂在这段事件上的任务起点（任务状态、旗标、选项、背包）。
    /// 预置数据取自 <c>public/content/debug/start.json</c>；表里没有的照旧空场跑。
    /// </summary>
    private void RunStoryAudit(int count)
    {
        var stoppedAt = new Dictionary<string, int>();
        var stoppedIds = new Dictionary<string, List<string>>();
        var ids = _loader.Campaign.Scripts.Keys.Take(count).ToList();
        var debugTasks = _loader.StoryDebug.Tasks;

        void Note(string reason, string id)
        {
            stoppedAt[reason] = stoppedAt.GetValueOrDefault(reason) + 1;
            if (!stoppedIds.TryGetValue(reason, out var list)) stoppedIds[reason] = list = [];
            list.Add(id);
        }

        foreach (var id in ids)
        {
            var rig = new StoryAuditRig(_loader.Campaign, _loader.Items, _classId);
            SeedStoryAuditState(rig, id, debugTasks);

            var guard = 0;
            try
            {
                rig.Director.Start(id);
                while (guard++ < 20000)
                {
                    var step = rig.Director.Next();
                    if (step.Kind == StoryStepKind.End)
                    {
                        Note(step.Note ?? "正常结束", id);
                        break;
                    }
                    if (step.Kind == StoryStepKind.Encounter) rig.Director.ResolveEncounter(true);
                }
            }
            catch (Exception error)
            {
                Note($"命令失败：{error.Message}", id);
                continue;
            }

            if (guard >= 20000) Note("超过步数上限", id);
        }

        GD.Print($"[storyaudit] 跑了 {ids.Count} 段剧本（逐段干净会话 + 起点预置）：");
        foreach (var (reason, total) in stoppedAt.OrderByDescending(pair => pair.Value))
            GD.Print($"[storyaudit]   {total,4}  {reason}");

        foreach (var (reason, list) in stoppedIds.OrderByDescending(pair => pair.Value.Count))
            GD.Print($"[storyaudit] {reason}：{string.Join(" ", list.Take(200))}");

        var failed = stoppedAt.Keys.Any(reason => reason != "正常结束");
        GD.Print(failed ? "[storyaudit] 有剧本没走通" : "[storyaudit] 通过");
        QuitGame(failed ? 1 : 0);
    }

    /// <summary>审计用的一套独立剧情运行环境：不碰正在运行的世界场景。</summary>
    private sealed class StoryAuditRig
    {
        public StoryAuditRig(CampaignContent campaign, ItemCatalog items, string classId)
        {
            Campaign = campaign;
            Journal = new QuestJournal(campaign);
            Bag = new Bag(catalog: items, classId: classId);
            Session = new Session { Bag = Bag };
            Session.Journal = Journal;
            Journal.Bag = Bag;
            Journal.Session = Session;
            Journal.ClassIdProvider = () => classId;
            Director = new StoryDirector(campaign, Journal, Bag, Session, null,
                encounter => Session.StoryWorld.Encounter(encounter) is not null);
        }

        public CampaignContent Campaign { get; }

        public QuestJournal Journal { get; }

        public Bag Bag { get; }

        public Session Session { get; }

        public StoryDirector Director { get; }
    }

    private static void SeedStoryAuditState(StoryAuditRig rig, string scriptId, StoryDebugTask[] debugTasks)
    {
        // 对照用：INOTIA_AUDIT_COLD=1 时不预置，复现改造前「冷场跑」的停因。
        if (System.Environment.GetEnvironmentVariable("INOTIA_AUDIT_COLD") == "1") return;

        if (scriptId.StartsWith("complete:", StringComparison.Ordinal))
        {
            var questId = scriptId["complete:".Length..];
            ApplyStoryAuditStart(rig, FindStoryAuditTask(debugTasks, questId)?.Start);
            MakeQuestReady(rig, questId);
            return;
        }

        if (scriptId.StartsWith("next:", StringComparison.Ordinal))
        {
            var parts = scriptId.Split(':');
            if (parts.Length < 3) return;
            var completed = parts[1];
            var next = parts[2];
            ApplyStoryAuditStart(rig, FindStoryAuditTask(debugTasks, next)?.Start);
            SetQuestProgress(rig.Journal, completed, QuestStatus.Completed);
            // 内部任务只能由剧情授予：保持锁定，交给接取命令走 script 来源。
            if (rig.Campaign.FindQuest(next)?.Completion != "internal")
                SetQuestProgress(rig.Journal, next, QuestStatus.Available);
            return;
        }

        if (scriptId.StartsWith("event-", StringComparison.Ordinal))
        {
            var task = debugTasks.FirstOrDefault(candidate =>
                candidate.Play?.Event == scriptId || candidate.Accept?.Event == scriptId);
            if (task is not null) ApplyStoryAuditStart(rig, task.Start);
        }
    }

    private static StoryDebugTask? FindStoryAuditTask(StoryDebugTask[] debugTasks, string questId) =>
        debugTasks.FirstOrDefault(task => task.Quest == questId);

    private static void ApplyStoryAuditStart(StoryAuditRig rig, StoryDebugStartTable? start)
    {
        if (start is null) return;

        foreach (var item in start.Items ?? [])
            if (!string.IsNullOrEmpty(item.Item) && item.Quantity > 0)
                rig.Bag.Add(item.Item, item.Quantity);

        if (start.World is { } world)
        {
            if (world.Location is { } location && !string.IsNullOrEmpty(location.Map))
                rig.Session.StoryWorld.Apply(new TravelCommand(new StoryLocation
                {
                    Map = location.Map,
                    X = (float)location.X,
                    Y = (float)location.Y,
                    Facing = location.Facing,
                }));

            foreach (var flag in world.Flags ?? [])
                if (!string.IsNullOrEmpty(flag)) rig.Journal.SetFlag(flag, true);

            foreach (var choice in world.Choices ?? [])
            {
                if (choice.ValueKind != JsonValueKind.Array || choice.GetArrayLength() < 2) continue;
                var choiceId = choice[0].GetString();
                var value = choice[1].GetString();
                if (!string.IsNullOrEmpty(choiceId) && value is not null)
                    rig.Journal.RecordChoice(choiceId, value);
            }
        }

        foreach (var quest in start.Quests ?? [])
        {
            if (string.IsNullOrEmpty(quest.Id)) continue;
            if (QuestJournal.Parse(quest.Status) is not { } status) continue;
            SetQuestProgress(rig.Journal, quest.Id, status,
                quest.Goals is null ? null : new Dictionary<string, int>(quest.Goals),
                quest.CompletedCycles, quest.Cycle);
        }

        foreach (var done in start.CompletedEvents ?? [])
            if (!string.IsNullOrEmpty(done.Id)) rig.Journal.MarkEventDone(done.Id);
    }

    /// <summary>把 quest-N 摆到可交付：目标计数全满，交付物放进背包。</summary>
    private static void MakeQuestReady(StoryAuditRig rig, string questId)
    {
        var definition = rig.Campaign.FindQuest(questId);
        if (definition is null) return;

        foreach (var item in definition.HandoverItems)
            rig.Bag.Add(item.Item, item.Removal == "all-matching" ? 99 : item.Quantity);

        SetQuestProgress(rig.Journal, questId, QuestStatus.Ready,
            definition.Goals.ToDictionary(goal => goal.Id, goal => goal.Quantity));
    }

    /// <summary>
    /// 直接摆任务进度。审计是离线走查，不经过接取/打怪的正常推进，
    /// 只要求装出来的状态和 <see cref="QuestBook"/> 自己 CaptureState 的形状一致。
    /// </summary>
    private static void SetQuestProgress(QuestJournal journal, string questId, QuestStatus status,
        IReadOnlyDictionary<string, int>? goals = null, int? completedCycles = null, int? cycle = null)
    {
        var definition = journal.Campaign?.FindQuest(questId);
        if (definition is null) return;

        var before = journal.Book.CaptureState();
        var states = before.Quests.ToDictionary(pair => pair.Key, pair => pair.Value);
        if (!states.TryGetValue(questId, out var current)) return;

        var nextGoals = goals ?? status switch
        {
            QuestStatus.Available or QuestStatus.Locked =>
                definition.Goals.ToDictionary(goal => goal.Id, _ => 0),
            _ => current.Goals,
        };
        var nextCompleted = completedCycles ??
            (status == QuestStatus.Completed && current.Status != QuestStatus.Completed
                ? current.CompletedCycles + 1
                : current.CompletedCycles);

        states[questId] = new QuestProgress
        {
            Status = status,
            Cycle = cycle ?? current.Cycle,
            CompletedCycles = nextCompleted,
            Goals = nextGoals,
        };

        var running = before.RunningQuestIds.ToList();
        if (status is QuestStatus.Active or QuestStatus.Ready)
        {
            if (!running.Contains(questId)) running.Add(questId);
        }
        else running.RemoveAll(id => id == questId);

        journal.Book.InstallTrustedState(new QuestBookState
        {
            Version = before.Version,
            Quests = [.. states],
            RunningQuestIds = running,
            FactSequences = [.. before.FactSequences],
            DebugPins = [.. before.DebugPins],
        });
    }
}
