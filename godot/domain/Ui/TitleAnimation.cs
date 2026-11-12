using System;
using System.Collections.Generic;

namespace Inotia4.Domain.Ui;

/// <summary>
/// 标题页背景的一层振荡（原版 <c>STATE_ProcessTitle</c> 里那六组结构之一，
/// 见 <c>inotia4/docs/SO_REVERSE.md</c> §19）。
///
/// 每组是一个小状态机：<c>int 透明度</c>（0..100 的整数刻度，不是浮点）、
/// <c>int 计步器</c>（0..359）、<c>u8 方向</c>（0 或 1）。
///
/// 每帧先按「方向」决定增量，加到透明度上，再按两条边界回写方向：
/// 透明度 &gt; 100 就清零并把方向置 0；透明度 ≤ 阈值则把方向置 1。
/// 所以「方向」不是升降开关，而是**决定这一步用哪个增量**——
/// A/C 两组两种增量都是正的（只涨不落，是锯齿），B/D/E/F 两组是 ±1。
/// </summary>
public sealed class TitleLayer
{
    /// <summary>透明度的满值。原版到处拿 0x64 做比较与取补。</summary>
    public const int Full = 100;

    /// <summary>计步器到顶就归零的周期（原版 0x168）。</summary>
    public const int StepPeriod = 360;

    /// <summary>当前透明度，0..100。</summary>
    public int Opacity { get; private set; }

    /// <summary>计步器，0..359。</summary>
    public int Step { get; private set; }

    /// <summary>方向字节（原版 <c>+0x50</c>..<c>+0x55</c>）：0 或 1，决定用哪个增量。</summary>
    public int Direction { get; private set; }

    /// <summary>低于这个值就把方向置 1（原版各组的 0x3B / 0x31 / 0x1D / 0x27）。</summary>
    public int Threshold { get; }

    /// <summary>方向为 0 时这一步加多少；<see cref="AlwaysRise"/> 为假时可以取负。</summary>
    public int StepWhenZero { get; }

    /// <summary>方向为 1 时这一步加多少。</summary>
    public int StepWhenOne { get; }

    /// <summary>
    /// 这一层是不是「只涨不落」（A/C 两块）。为真时两个增量都是正的，
    /// 到顶清零后重新爬——视觉上是锯齿；为假时方向 0 是 −1，来回走。
    /// </summary>
    public bool AlwaysRise { get; }

    public TitleLayer(int opacity, int step, int direction, int threshold,
        int stepWhenZero, int stepWhenOne, bool alwaysRise)
    {
        if (threshold is < 0 or > Full) throw new ArgumentOutOfRangeException(nameof(threshold));
        Opacity = Math.Clamp(opacity, 0, Full);
        Step = step % StepPeriod;
        Direction = direction == 0 ? 0 : 1;
        Threshold = threshold;
        StepWhenZero = stepWhenZero;
        StepWhenOne = stepWhenOne;
        AlwaysRise = alwaysRise;
    }

    /// <summary>推进一帧。原版每个绘制循环调一次。</summary>
    public void Advance()
    {
        Step = (Step + 1) % StepPeriod;

        Opacity += Direction == 0 ? StepWhenZero : StepWhenOne;

        if (Opacity > Full)
        {
            // 撞顶不是回弹，是直接清零（绘制那句取补数当 alpha：100 时补数是 0，
            // 也就是最暗——所以「透明度」这个名字在原版里其实反着用）。
            Opacity = 0;
            Direction = 0;
        }
        else if (Opacity <= Threshold)
        {
            if (Opacity < 0) Opacity = 0;   // 防御：只在给了越界初相位时才会出现
            Direction = 1;
        }
    }

    /// <summary>
    /// 交给绘制的 alpha：<c>(100 - 透明度) / 100</c>。原版是
    /// <c>rsb r3, r3, #0x64</c> 之后塞进 <c>GRPX_DrawPart</c> 的 alpha 参数。
    /// </summary>
    public float Alpha => (Full - Opacity) / (float)Full;
}

/// <summary>
/// 标题页那六层振荡（<c>inotia4/docs/SO_REVERSE.md</c> §19.2）。
///
/// 六块的常量全部来自反汇编的置数段与各块的 <c>ldrb</c>/<c>strb</c> 偏移。
/// 注意 A、C 两块与其余四块的语义不同：A/C 的两种增量都是正的（只涨不落），
/// B/D/E/F 才是 ±1——这个区别是从各自的 <c>mvneq/movne</c> 立即数读出来的，
/// 直接当成「涨 2 落 1」会把锯齿做成来回摆。
/// </summary>
public sealed class TitleAnimation
{
    /// <summary>
    /// 每层的定义：<c>(初始透明度, 初始计步, 初始方向, 阈值, 方向0增量, 方向1增量, 只涨不落)</c>。
    ///
    /// 初值取 `0xD7A28`–`0xD7A60` 的置数段（2026-11-12 重核）：
    /// 透明度写 `[+0x38]/[+0x3C]/[+0x40]/[+0x44]/[+0x48]/[+0x4C]`，值是
    /// 60／50／60／30／50／40；计步器写 `[+0x24]/[+0x2C]/[+0x28]/[+0x34]/[+0x20]/[+0x30]`，
    /// 值是 0／90／90／180／0／180；六个方向字节 `[+0x55]..[+0x50]` 都置 1。
    ///
    /// **初值不是全 0**：六层的初始透明度本来就各不相同，靠这一点错开相位。
    /// 早先这里全写 0，六层就会同步明灭（`计步器`只写不读，错不开相位）。
    /// </summary>
    public static readonly (int Opacity, int Step, int Direction, int Threshold,
        int StepWhenZero, int StepWhenOne, bool AlwaysRise)[] LayerSpecs =
    [
        //  A 0xD7A80  +0x38/+0x24  阈值 0x3B  初值 60/0     mvneq #1 / movne #2 → 只涨
        (60, 0, 1, 59, +1, +2, true),
        //  B 0xD7AE6  +0x3C/+0x2C  阈值 0x31  初值 50/90    moveq #-1 / movne #1 → 来回
        (50, 90, 1, 49, -1, +1, false),
        //  C 0xD7B4E  +0x40/+0x28  阈值 0x3B  初值 60/90    mvneq #1 / movne #2 → 只涨
        (60, 90, 1, 59, +1, +2, true),
        //  D 0xD7BB2  +0x44/+0x34  阈值 0x1D  初值 30/180   moveq #-1 / movne #1 → 来回
        (30, 180, 1, 29, -1, +1, false),
        //  E 0xD7C32  +0x48/+0x20  阈值 0x31  初值 50/0     moveq #-1 / movne #1 → 来回
        (50, 0, 1, 49, -1, +1, false),
        //  F 0xD7CB8  +0x4C/+0x30  阈值 0x27  初值 40/180   moveq #-1 / movne #1 → 来回
        (40, 180, 1, 39, -1, +1, false),
    ];

    private readonly TitleLayer[] _layers;

    public TitleAnimation()
    {
        _layers = new TitleLayer[LayerSpecs.Length];
        for (var i = 0; i < LayerSpecs.Length; i++)
        {
            var spec = LayerSpecs[i];
            _layers[i] = new TitleLayer(spec.Opacity, spec.Step, spec.Direction,
                spec.Threshold, spec.StepWhenZero, spec.StepWhenOne, spec.AlwaysRise);
        }
    }

    /// <summary>六层，按反汇编里的更新次序排。</summary>
    public IReadOnlyList<TitleLayer> Layers => _layers;

    /// <summary>推进一帧，六层各自前进一格。</summary>
    public void Advance()
    {
        foreach (var layer in _layers) layer.Advance();
    }

    /// <summary>第 <paramref name="index"/> 层当前该用的 alpha（0..1）。</summary>
    public float AlphaOf(int index) => _layers[index].Alpha;
}
