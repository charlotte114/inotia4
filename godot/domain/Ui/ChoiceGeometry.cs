using System;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 选项面板的竖向约束（原版 <c>src/ui/choice-layout.ts</c> 的 <c>layoutChoicePanel</c>）。
///
/// 原版的面板总是从底边往上长：底边固定在 y=620（960×640 画布），顶边最多长到 y=20，
/// 也就是最高 600。选项再多也不能顶出画面——放不下时从选项列表的视口里扣，
/// 最少留一行的高度，其余靠滚动看。
/// </summary>
public static class ChoiceGeometry
{
    /// <summary>面板底边（原版 <c>bottom=620</c>）。</summary>
    public const float Bottom = 620f;

    /// <summary>面板顶边的上限（原版 <c>topLimit=20</c>）。</summary>
    public const float TopLimit = 20f;

    /// <summary>面板最大高度：两条边界之间。</summary>
    public const float MaxPanelHeight = Bottom - TopLimit;

    /// <summary>装得下就按内容，装不下就顶到上限。</summary>
    public static float PanelHeight(float contentHeight) => MathF.Min(MaxPanelHeight, contentHeight);

    /// <summary>底边固定、向上长出来的顶边。</summary>
    public static float Top(float contentHeight) => Bottom - PanelHeight(contentHeight);

    /// <summary>
    /// 选项列表的视口高度：内容放得下就全放，放不下就吃掉剩余空间，最少留一行的高度
    /// （原版 <c>listViewport = max(optionHeight, min(available, contentHeight))</c>）。
    /// </summary>
    public static float ListViewport(float available, float contentHeight, float optionHeight) =>
        MathF.Max(optionHeight, MathF.Min(available, contentHeight));

    /// <summary>
    /// 居中摆放时的顶边：居中看起来更稳（不压着对白框），但仍夹在 [topLimit, bottom-高] 之间，
    /// 面板永远不会跑出画面。
    /// </summary>
    public static float CenteredTop(float panelHeight, float screenHeight)
    {
        var height = PanelHeight(panelHeight);
        var centered = (screenHeight - height) / 2f;
        var ceiling = MathF.Max(TopLimit, Bottom - height);
        return Math.Clamp(centered, TopLimit, ceiling);
    }
}
