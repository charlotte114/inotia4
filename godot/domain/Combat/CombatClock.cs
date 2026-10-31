namespace InotiaStory.Domain.Combat;

/// <summary>
/// 战斗时钟。原版逻辑帧固定 60 毫秒，技能起手、攻击判定、状态时长全部按帧记，
/// 所以这里只推进整数帧，余数留到下一次——不能按「这一帧过了多少毫秒」直接算，
/// 否则帧率一变判定就会漂。
/// </summary>
public sealed class CombatClock
{
    public const int LogicFrameMs = 60;

    private long _remainder;

    public long Frame { get; private set; }

    public void Advance(long deltaMs)
    {
        if (deltaMs <= 0) return;

        var total = _remainder + deltaMs;
        Frame += total / LogicFrameMs;
        _remainder = total % LogicFrameMs;
    }

    /// <summary>把时钟直接设到某一帧；读档恢复时用。</summary>
    public void Restore(long frame) => Frame = Math.Max(0, frame);
}

/// <summary>
/// 技能冷却。以「可用帧」记，不用倒计时秒数——和原版一致：
/// 有效帧数 = trunc(基础帧数 × 加速千分比 / 1000)，到帧就能用。
/// </summary>
public sealed class CooldownStore
{
    private readonly Dictionary<string, long> _readyFrames = new();

    public void Start(string key, int baseFrames, int ratePerThousand, long frame)
    {
        var effective = (int)Math.Truncate(baseFrames * ratePerThousand / 1000.0);
        _readyFrames[key] = frame + effective;
    }

    public bool IsReady(string key, long frame) =>
        frame >= (_readyFrames.TryGetValue(key, out var ready) ? ready : 0);

    public int RemainingFrames(string key, long frame) =>
        Math.Max(0, (int)((_readyFrames.GetValueOrDefault(key, 0)) - frame));

    /// <summary>复活、初始化、成员移除时各自清冷却的入口。</summary>
    public void Reset(string key) => _readyFrames.Remove(key);

    public void ResetAll() => _readyFrames.Clear();
}
