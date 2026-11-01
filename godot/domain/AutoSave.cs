using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using InotiaStory.Domain.Story;

namespace InotiaStory.Domain;

/// <summary>自动存档的写入原因；只用于诊断与测试，玩家看不到。</summary>
public enum AutoSaveReason
{
    MapEntry,
    StoryEvent,
    Quest,
    Timer,
}

/// <summary>自动存档要用的端口。原版是 <c>AutoSavePorts</c>，领域层不引用引擎，端口由场景实现。</summary>
public interface IAutoSavePorts
{
    /// <summary>世界还没就绪（换图、未进图）时返回 null，这一次就不写。</summary>
    SaveGame? Capture();

    /// <summary>写自动槽。失败只记日志——自动存档不该打断游戏。</summary>
    void Write(SaveGame game);

    /// <summary>只在游戏进行中启用；标题页和职业选择页没有可存的世界。</summary>
    bool Enabled();

    /// <summary>演出或菜单锁着时不抢写，等解锁后再写。</summary>
    bool Locked() => false;
}

/// <summary>
/// 自动存档：把「进图、剧情事件完成、任务变化、定时」四种触发合并成低频写入。
///
/// 触发可能在同一秒里连着来（进图后立刻播剧情、剧情里接任务），所以 <see cref="Request"/>
/// 只记一次待写，去抖窗口结束后写一份；两次写入之间至少隔 <see cref="DefaultMinGapMs"/>，
/// 避免写风暴。
///
/// 原版（<c>auto-save.ts</c>）用 setTimeout/setInterval 计时；这里把时间改成调用方喂进来的
/// 毫秒数（<see cref="Update"/> 每帧调用一次），行为等价，还能脱离引擎测试。
/// </summary>
public sealed class AutoSaver
{
    public const int DefaultDebounceMs = 1200;
    public const int DefaultMinGapMs = 2000;
    public const int DefaultRetryMs = 2000;
    public const int DefaultIntervalMs = 300_000;

    private readonly IAutoSavePorts _ports;
    private readonly int _debounceMs;
    private readonly int _minGapMs;
    private readonly int _retryMs;

    private long _lastWrite = long.MinValue;

    /// <summary>唯一挂起的定时器：request 挂去抖、retry 挂重试，二者互斥（与原版同一字段口径）。</summary>
    private long? _pendingAt;
    private bool _waiting;
    private bool _suspended;
    private int _intervalMs;
    private long _nextTimerAt = long.MinValue;

    /// <summary>任务状态基线：<see cref="WatchQuests"/> 拍快照，之后按版本号增量比较。</summary>
    private readonly QuestBook? _watchedQuests;
    private int _questVersion = int.MinValue;
    private Dictionary<string, QuestStatus> _questStatuses = new();

    public AutoSaver(IAutoSavePorts ports, QuestBook? watchedQuests = null,
        int debounceMs = DefaultDebounceMs, int minGapMs = DefaultMinGapMs, int retryMs = DefaultRetryMs)
    {
        _ports = ports;
        _watchedQuests = watchedQuests;
        _debounceMs = debounceMs;
        _minGapMs = minGapMs;
        _retryMs = retryMs;
    }

    /// <summary>调试现场期间暂停写入：清掉待写与重试，之后的触发也不再排队。</summary>
    public void Suspend()
    {
        _suspended = true;
        _pendingAt = null;
        _waiting = false;
    }

    /// <summary>结束调试后恢复；不主动写，调用方按正常时机再触发一次。</summary>
    public void Resume() => _suspended = false;

    public bool IsSuspended => _suspended;

    /// <summary>记一次待写；窗口内的重复触发合并。</summary>
    public void Request(AutoSaveReason reason, long nowMs)
    {
        if (_suspended || !_ports.Enabled() || _pendingAt is not null) return;
        _pendingAt = nowMs + _debounceMs;
    }

    /// <summary>
    /// 立即尝试写入；条件不满足时安排重试。<see cref="Stop"/> 之后不再重试。
    /// </summary>
    public void Flush(long nowMs)
    {
        if (_suspended || !_ports.Enabled()) return;
        // long.MinValue 是「从没写过」的哨兵；直接相减会溢出，先单独判。
        if (_ports.Locked() || (_lastWrite != long.MinValue && nowMs - _lastWrite < _minGapMs))
        {
            Retry(nowMs);
            return;
        }

        var game = _ports.Capture();
        if (game is null)
        {
            Retry(nowMs);
            return;
        }

        _waiting = false;
        _lastWrite = nowMs;
        try { _ports.Write(game); }
        catch (Exception error) { Console.Error.WriteLine($"自动存档写入失败 {error.Message}"); }
    }

    /// <summary>
    /// 页面即将隐藏、进程可能被系统回收时同步写一次。
    /// 跳过去抖与最小间隔，也不安排重试；调用方负责在进入挂起状态之前调用。
    /// </summary>
    public void FlushForBackground(long nowMs)
    {
        if (_suspended || !_ports.Enabled()) return;
        _pendingAt = null;
        _waiting = false;
        if (_ports.Locked()) return;
        var game = _ports.Capture();
        if (game is null) return;
        _lastWrite = nowMs;
        try { _ports.Write(game); }
        catch (Exception error) { Console.Error.WriteLine($"自动存档写入失败 {error.Message}"); }
    }

    /// <summary>
    /// 任务接取/完成时触发自动存档。任务状态也可能由导演的交互路径直接改，
    /// 不只走剧情提交，所以盯整本任务簿；纯目标进度推进（版本没动）不触发。
    /// 原版 <c>watchQuests</c> 订阅会话；Godot 版会话没有订阅，改为每帧由
    /// <see cref="Update"/> 调用这里，按任务簿版本号增量比较。
    /// </summary>
    public void PollQuests(long nowMs)
    {
        if (_watchedQuests is null) return;
        var book = _watchedQuests;
        if (book.Version == _questVersion) return;
        if (_questVersion == int.MinValue)
        {
            // 第一次调用只建基线（原版在订阅之前拍快照，订阅后的第一次变化才比较）。
            _questVersion = book.Version;
            _questStatuses = Snapshot(book);
            return;
        }

        var previous = _questStatuses;
        _questVersion = book.Version;
        _questStatuses = Snapshot(book);
        foreach (var (id, status) in _questStatuses)
        {
            var before = previous.GetValueOrDefault(id);
            if (before != status && status is QuestStatus.Active or QuestStatus.Completed)
            {
                Request(AutoSaveReason.Quest, nowMs);
                return;
            }
        }
    }

    private static Dictionary<string, QuestStatus> Snapshot(QuestBook book)
    {
        var snapshot = new Dictionary<string, QuestStatus>();
        foreach (var (id, progress) in book.ProgressEntries()) snapshot[id] = progress.Status;
        return snapshot;
    }

    /// <summary>每帧驱动：到期的去抖与重试落盘，任务簿轮询，定时间隔到点触发。</summary>
    public void Update(long nowMs)
    {
        PollQuests(nowMs);
        if (_intervalMs > 0)
        {
            if (_nextTimerAt == long.MinValue) _nextTimerAt = nowMs + _intervalMs;
            else if (nowMs >= _nextTimerAt)
            {
                _nextTimerAt = nowMs + _intervalMs;
                Request(AutoSaveReason.Timer, nowMs);
            }
        }

        if (_pendingAt is { } deadline && nowMs >= deadline)
        {
            _pendingAt = null;
            _waiting = false;
            Flush(nowMs);
        }
    }

    /// <summary>定时存档；重复调用会先停掉旧计时器。</summary>
    public void Start(int intervalMs = DefaultIntervalMs)
    {
        _intervalMs = intervalMs;
        _nextTimerAt = long.MinValue;
    }

    public void Stop()
    {
        _intervalMs = 0;
        _nextTimerAt = long.MinValue;
        _pendingAt = null;
        _waiting = false;
    }

    private void Retry(long nowMs)
    {
        if (_suspended || _waiting || _pendingAt is not null) return;
        _waiting = true;
        _pendingAt = nowMs + _retryMs;
    }
}

/// <summary>
/// 世界还没接上世界快照系统时的占位：存档的 <c>World</c> 字段先记一份最小落点
/// （原版这里存整个场景快照，见 PORTING.md「本轮：存档域层」的差异说明）。
/// </summary>
public static class SaveWorldPlaceholder
{
    public static JsonNode? Location(string mapId, double x, double y, string facing) => new JsonObject
    {
        ["location"] = new JsonObject
        {
            ["map"] = mapId,
            ["x"] = x,
            ["y"] = y,
            ["facing"] = facing,
        },
    };
}
