using System;
using System.Collections.Generic;
using System.Linq;

namespace InotiaStory.Domain.Story;

/// <summary>一次剧情运行的状态（原版 <c>story-runtime.ts</c> 的 <c>StoryRun.status</c>）。</summary>
public enum StoryRunStatus
{
    /// <summary>正在演，播放器拿着它推进。</summary>
    Running,

    /// <summary>停在遭遇战上等结果（原版 <c>waiting</c>）。</summary>
    Waiting,

    /// <summary>排队等着演（原版 <c>deferred</c>）：当前这段还没收尾。</summary>
    Deferred,

    /// <summary>已经演完。</summary>
    Completed,
}

/// <summary>
/// 一次剧情运行：哪段剧本、哪个事件、演到哪个节点、什么状态。
///
/// 原版把这个对象放在运行时里，靠它做「同一事件多实例」「中断后从节点续播」「失败整批回滚」。
/// Godot 版此前只有一个游标（<c>_script/_node/_indexInNode</c>），既没有身份也没有序号，
/// 所以这三件事都做不了。
/// </summary>
public sealed class StoryRun
{
    /// <summary>运行标识（原版 <c>run.id</c>）：<c>run-&lt;序号&gt;</c>，同一进程内唯一。</summary>
    public string Id { get; }

    /// <summary>入口脚本（原版 <c>run.script</c>）；跨脚本跳转后仍记着从哪儿来的。</summary>
    public string Script { get; }

    /// <summary>这条运行对应的事件 id；不是由事件触发的（例如开场）为 <c>null</c>。</summary>
    public string? EventId { get; init; }

    /// <summary>
    /// 发生实例（原版 <c>occurrence.id</c>）：事件 id 与进图号拼起来的键。
    /// 同一段剧本在两张图上各演一次，靠它区分，也用来做「这个实例已经处理过」。
    /// </summary>
    public string Occurrence { get; }

    /// <summary>实例序号（原版 <c>occurrence.sequence</c>）：递增，写进存档便于对拍。</summary>
    public int Sequence { get; init; }

    /// <summary>游标：演到哪个脚本的哪个节点。</summary>
    public string CursorScript { get; private set; }

    public string Node { get; private set; }

    public StoryRunStatus Status { get; internal set; } = StoryRunStatus.Running;

    internal StoryRun(string id, string script, string? eventId, string occurrence, int sequence, string node)
    {
        Id = id;
        Script = script;
        EventId = eventId;
        Occurrence = occurrence;
        Sequence = sequence;
        CursorScript = script;
        Node = node;
    }

    internal void MoveTo(string script, string node)
    {
        CursorScript = script;
        Node = node;
    }
}

/// <summary>运行表的存档形态（原版 <c>StoryRuntimeSnapshot</c> 里与运行有关的那几项）。</summary>
public sealed class StoryRunSnapshot
{
    public List<StoryRunEntry> Runs { get; set; } = [];

    public List<string> CompletedEvents { get; set; } = [];

    public int Sequence { get; set; }
}

/// <summary>运行表里的一行，只存可重建的字段。</summary>
public sealed class StoryRunEntry
{
    public string Id { get; set; } = string.Empty;

    public string Script { get; set; } = string.Empty;

    public string? EventId { get; set; }

    public string Occurrence { get; set; } = string.Empty;

    public int Sequence { get; set; }

    public string CursorScript { get; set; } = string.Empty;

    public string Node { get; set; } = string.Empty;

    public string Status { get; set; } = "running";
}

/// <summary>
/// 剧情运行表：登记每一次运行的身份、序号、游标与状态，并据此回答「这个事件现在什么状态」。
///
/// 只做登记与查询，不调度——什么时候开始、什么时候收尾仍由 <see cref="StoryDirector"/> 决定。
/// 这样迁移可以一步一步来：先有身份与状态，再往上加检查点、回滚与续播。
/// </summary>
public sealed class StoryRunTable
{
    private readonly List<StoryRun> _runs = [];
    private readonly List<string> _completed = [];

    /// <summary>已经发出去多少序号；下一条运行从它加一开始。</summary>
    public int Sequence { get; private set; }

    /// <summary>最近一次开始的运行；没有运行过就是 <c>null</c>。</summary>
    public StoryRun? Current => _runs.Count > 0 ? _runs[^1] : null;

    public IReadOnlyList<StoryRun> Runs => _runs;

    public IReadOnlyList<string> CompletedEvents => _completed;

    /// <summary>
    /// 开始一次运行。<paramref name="occurrenceKey"/> 是事件 id（没有事件时用脚本 id），
    /// 与序号拼成实例键；同一实例重复开始是允许的（原版允许多实例并存）。
    /// </summary>
    public StoryRun Begin(string script, string node, string? eventId, string occurrenceKey)
    {
        Sequence += 1;
        var occurrence = $"{occurrenceKey}@{Sequence}";
        var run = new StoryRun($"run-{Sequence}", script, eventId, occurrence, Sequence, node);
        _runs.Add(run);
        return run;
    }

    /// <summary>游标推进到某个节点。</summary>
    public void MoveTo(string script, string node)
    {
        Current?.MoveTo(script, node);
    }

    /// <summary>停在遭遇战上。</summary>
    public void Waiting(bool waiting)
    {
        if (Current is not { Status: StoryRunStatus.Running or StoryRunStatus.Waiting } run) return;
        run.Status = waiting ? StoryRunStatus.Waiting : StoryRunStatus.Running;
    }

    /// <summary>
    /// 收尾：当前这条运行记完成，带事件 id 的一并记进「已完成事件」。
    /// 重复调用无副作用（原版 completedEvents 是数组，这里按集合语义去重）。
    /// </summary>
    public void Complete()
    {
        // 只结「正在演」的那条：等遭遇战中途被打断不算演完，事件也不能进已完成名单。
        if (Current is not { Status: StoryRunStatus.Running } run) return;
        run.Status = StoryRunStatus.Completed;
        if (run.EventId is { Length: > 0 } id && !_completed.Contains(id)) _completed.Add(id);
    }

    /// <summary>
    /// 事件状态（原版 <c>eventStatus</c>）：有活着的运行时按它的状态回答，否则看已完成名单。
    /// 与 <see cref="IStoryWorld.EventDone"/> 的区别在于「正在演」与「等战斗」不再混成一个值。
    /// </summary>
    public string StatusOf(string eventId)
    {
        for (var index = _runs.Count - 1; index >= 0; index--)
        {
            var run = _runs[index];
            if (run.EventId != eventId) continue;
            if (run.Status == StoryRunStatus.Running) return "running";
            if (run.Status == StoryRunStatus.Waiting) return "waiting";
        }

        return _completed.Contains(eventId) ? "completed" : "idle";
    }

    public StoryRunSnapshot Capture() => new()
    {
        Sequence = Sequence,
        CompletedEvents = [.. _completed],
        Runs =
        [
            .. _runs.Select(run => new StoryRunEntry
            {
                Id = run.Id,
                Script = run.Script,
                EventId = run.EventId,
                Occurrence = run.Occurrence,
                Sequence = run.Sequence,
                CursorScript = run.CursorScript,
                Node = run.Node,
                Status = StatusName(run.Status),
            }),
        ],
    };

    /// <summary>按快照重建。序号必须是非负整数，每行的标识不能重复——照原版 <c>prepareRestore</c> 的口径。</summary>
    public void Restore(StoryRunSnapshot? snapshot)
    {
        _runs.Clear();
        _completed.Clear();
        Sequence = 0;
        if (snapshot is null) return;
        if (snapshot.Sequence < 0) throw new InvalidOperationException("剧情运行序号无效");

        var ids = new HashSet<string>();
        foreach (var entry in snapshot.Runs)
        {
            if (entry.Id.Length == 0 || !ids.Add(entry.Id))
                throw new InvalidOperationException("剧情运行标识无效");
            var status = ParseStatus(entry.Status);
            _runs.Add(new StoryRun(entry.Id, entry.Script, entry.EventId, entry.Occurrence,
                entry.Sequence, entry.Node)
            {
                Status = status,
            });
        }

        foreach (var id in snapshot.CompletedEvents)
            if (id.Length > 0 && !_completed.Contains(id)) _completed.Add(id);

        Sequence = snapshot.Sequence;
    }

    public static string StatusName(StoryRunStatus status) => status switch
    {
        StoryRunStatus.Running => "running",
        StoryRunStatus.Waiting => "waiting",
        StoryRunStatus.Deferred => "deferred",
        StoryRunStatus.Completed => "completed",
        _ => "idle",
    };

    private static StoryRunStatus ParseStatus(string text) => text switch
    {
        "running" => StoryRunStatus.Running,
        "waiting" => StoryRunStatus.Waiting,
        "deferred" => StoryRunStatus.Deferred,
        "completed" => StoryRunStatus.Completed,
        _ => throw new InvalidOperationException($"剧情运行状态无效：{text}"),
    };
}

/// <summary>
/// 存档里的剧情游标：读档时从哪个脚本的哪个节点接着演，以及是否还挂着一场遭遇战。
/// 原版对应运行时快照里的 <c>runs[].cursor</c> 与 <c>runs[].waiting</c>。
/// </summary>
public sealed class StoryCursorState
{
    /// <summary>游标所在脚本。</summary>
    public string Script { get; set; } = string.Empty;

    /// <summary>游标所在节点（这一节点会从头重演）。</summary>
    public string Node { get; set; } = string.Empty;

    /// <summary>这条运行对应的事件；开场之类没有事件时为 <c>null</c>。</summary>
    public string? EventId { get; set; }

    /// <summary>挂着的遭遇战实例 id；没有在打就是 <c>null</c>。</summary>
    public string? EncounterId { get; set; }
}
