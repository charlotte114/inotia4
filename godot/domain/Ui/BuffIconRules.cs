using System;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 状态图标（原版 <c>status-hud.ts</c> 的 <c>buffIconPosition</c> 与 <c>buffIconBlinking</c>）。
///
/// 图标排在面板左下角、依次向左：第一枚的下边缘齐面板底边，左边缘在面板左缘左侧半个图标宽处
/// （所以右边缘落在面板左缘右移半个图标宽，图标骑在左缘上），之后每枚再往左挪一个间距。
/// 坐标是面板的局部坐标（原点在面板左上角），面板缩放时图标跟着缩放。
/// </summary>
public static class BuffIconRules
{
    /// <summary>剩余时长进入这个帧数开始闪。</summary>
    public const int BlinkWindowFrames = 30;

    /// <summary>闪烁一个明暗周期占几逻辑帧。</summary>
    public const int BlinkPeriodFrames = 4;

    /// <summary>第 <paramref name="index"/> 枚图标的局部坐标（原点为面板左上角）。</summary>
    public static (float X, float Y) Position(float size, float step, float panelBottom, int index) =>
        (-size / 2f - index * step, panelBottom - size);

    /// <summary>剩余时长还剩几逻辑帧（与条件计时同源，向上取整、不为负）。</summary>
    public static double RemainingFrames(double remainingMs, int logicFrameMs) =>
        Math.Max(0, Math.Ceiling(remainingMs / Math.Max(1, logicFrameMs)));

    /// <summary>
    /// 这一帧该不该藏起来闪烁：只剩最后 30 帧时，每 4 帧一个明暗周期（奇数周期隐藏）。
    /// 隐藏只是不画，槽位保留——后面的图标不会往前挤。
    /// </summary>
    public static bool Blinking(double remainingFrames, long tick) =>
        remainingFrames <= BlinkWindowFrames && tick / BlinkPeriodFrames % 2 == 1;
}
