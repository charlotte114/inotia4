using System;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 逐字显示的进度（原版 <c>game-ui.ts</c> 的 <c>tick</c>）：每 24 毫秒出 2 个字，
/// 不足一档的毫秒留到下一次——余数不能攒进这个字里，否则帧率一变打字节奏就飘。
///
/// 计量单位是**可见字数**，控制码零宽不计（调用方把 RichTextLabel 数出来的总数传进来）。
/// </summary>
public sealed class TypeProgress
{
    /// <summary>一档的毫秒数（原版 <c>TYPE_INTERVAL_MS</c>）。</summary>
    public const double IntervalMs = 24.0;

    /// <summary>一档出几个字（原版 <c>TYPE_CHARS_PER_INTERVAL</c>）。</summary>
    public const int CharsPerInterval = 2;

    private double _elapsed;

    /// <summary>已经打出来的可见字数。</summary>
    public int Revealed { get; private set; }

    /// <summary>从头开始打。</summary>
    public void Reset()
    {
        _elapsed = 0;
        Revealed = 0;
    }

    /// <summary>
    /// 推进一段时间，返回这次多露出来的字数（0 表示这一帧还没到一档）。
    /// <paramref name="total"/> 是这一句的可见字总数：到顶就停，不越界。
    /// </summary>
    public int Advance(double deltaMs, int total)
    {
        if (deltaMs <= 0 || Revealed >= total) return 0;

        _elapsed += deltaMs;
        var count = (int)(_elapsed / IntervalMs) * CharsPerInterval;
        _elapsed %= IntervalMs;
        if (count <= 0) return 0;

        var next = Math.Min(total, Revealed + count);
        var added = next - Revealed;
        Revealed = next;
        return added;
    }

    /// <summary>一次性补全：跳到结尾，余数清掉。</summary>
    public void Complete(int total)
    {
        Revealed = total;
        _elapsed = 0;
    }
}
