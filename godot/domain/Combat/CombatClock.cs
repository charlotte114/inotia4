using System;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 时钟快照（原版 <c>CombatClockState</c>）：帧号加不足一帧的余数。
/// 少了余数，读档后的下一次推进就会把这一段白送掉——所以它必须进存档。
/// </summary>
public sealed class CombatClockState
{
    [JsonPropertyName("frame")] public required long Frame { get; init; }

    [JsonPropertyName("remainderMs")] public required long RemainderMs { get; init; }
}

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

    /// <summary>不足一帧的毫秒数（原版 <c>fractionalMs</c>）。</summary>
    public long FractionalMs => _remainder;

    public void Advance(long deltaMs) => Advance(deltaMs, null);

    /// <summary>
    /// 逐逻辑帧推进（原版 <c>CombatClock.advance</c>）。每跨过一帧就回调一次当前帧号，
    /// 回调返回 <c>false</c> 表示这一帧之后要停下——此时**剩下的毫秒不再计入余数**
    /// （原版直接 `return`，没有把 `pendingMs` 加回去），照搬这个口径。
    /// </summary>
    public void Advance(long deltaMs, Func<long, bool>? step)
    {
        if (deltaMs <= 0) return;

        var pending = deltaMs;
        while (pending >= LogicFrameMs - _remainder)
        {
            pending -= LogicFrameMs - _remainder;
            _remainder = 0;
            Frame += 1;
            if (step is not null && !step(Frame)) return;
        }

        _remainder += pending;
    }

    /// <summary>把时钟直接设到某一帧；读档恢复时用。</summary>
    public void Restore(long frame) => Frame = Math.Max(0, frame);

    public CombatClockState CaptureState() => new() { Frame = Frame, RemainderMs = _remainder };

    /// <summary>
    /// 恢复快照。校验口径照原版：帧号必须是非负整数，余数必须落在 [0, 60)。
    /// </summary>
    public void RestoreState(CombatClockState state)
    {
        if (state.Frame < 0 || state.RemainderMs < 0 || state.RemainderMs >= LogicFrameMs)
            throw new ArgumentOutOfRangeException(nameof(state), "战斗时钟状态无效");

        Frame = state.Frame;
        _remainder = state.RemainderMs;
    }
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
