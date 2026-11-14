using System.Text.Json;

namespace Inotia4.Domain;

/// <summary>检查点记下的落点：哪张图、哪一点。朝向随世界快照一起走。</summary>
public sealed record CheckpointLocation(string Map, double X, double Y);

/// <summary>一份检查点：会话进度 + 落点 + 场景自带的可序列化世界状态。</summary>
public sealed class CheckpointSnapshot<TWorld>
{
    public required SessionState Session { get; init; }

    public required CheckpointLocation Location { get; init; }

    public required TWorld World { get; init; }
}

/// <summary>
/// 内存里的一份检查点。场景只提供自己那份显式、可序列化的世界状态，
/// 会话进度由 <see cref="Session.CaptureState"/> 自己取。
/// 对应原版 <c>session-checkpoint.ts</c>：全队阵亡时的「返回检查点」就恢复这一份。
///
/// 原版用 <c>structuredClone</c> 隔离快照与现场；这里用同一份存档 JSON 口径做深拷贝
/// （<see cref="SaveGameStore.JsonOptions"/>）——能进存档的结构才能进检查点。
/// </summary>
public sealed class SessionCheckpoint<TWorld>
{
    private CheckpointSnapshot<TWorld>? _snapshot;

    public bool Available => _snapshot is not null;

    /// <summary>看一眼快照（返回深拷贝，调用方改了也不影响检查点本身）。</summary>
    public CheckpointSnapshot<TWorld>? Peek() => _snapshot is null ? null : Clone(_snapshot);

    /// <summary>
    /// 记一份检查点。
    ///
    /// 这里**不再对整份快照做一次 JSON 深拷贝**：<c>Session.CaptureState()</c> 返回的本来就是
    /// 一套新建的状态（各子系统的 <c>CaptureState</c> 都造新对象、集合逐条复制），
    /// 场景交进来的世界状态同样是刚反序列化出来的——调用方此后不会再改它们，
    /// 存档口径要验的东西在进出存档时已经验过。实测一次进图检查点 185ms，
    /// 其中 119ms 花在这一次多余的深拷贝上（`HANDOVER_LOADING.md` 任务 6）。
    ///
    /// <see cref="Restore"/> 仍然克隆：恢复之后这份检查点还要反复用（反复阵亡回退），
    /// 灌回会话的对象会被玩法继续改。隔离留在了真正需要隔离的那一头。
    /// </summary>
    public void Capture(Session session, CheckpointLocation location, TWorld world) =>
        _snapshot = new CheckpointSnapshot<TWorld>
        {
            Session = session.CaptureState(),
            Location = location,
            World = world,
        };

    /// <summary>
    /// 把检查点灌回会话，并把场景要用的落点与世界状态交回去。
    /// 没有检查点时返回 <c>null</c>（原版 <c>restore</c> 同样返回 undefined）。
    /// </summary>
    public (CheckpointLocation Location, TWorld World)? Restore(Session session)
    {
        if (_snapshot is null) return null;
        var restored = Clone(_snapshot);
        session.RestoreState(restored.Session);
        return (restored.Location, restored.World);
    }

    public void Clear() => _snapshot = null;

    private static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, SaveGameStore.JsonOptions),
            SaveGameStore.JsonOptions) ?? throw new InvalidOperationException("检查点深拷贝失败");
}
