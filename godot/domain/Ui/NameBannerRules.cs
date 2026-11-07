using System;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 顶部地名条那块半透明底衬的尺寸（原版 <c>name-banner.ts</c> 把它恒设为 480×34）。
///
/// 原版底衬铺满 min(480, 视口宽 × 0.6)，短名字也占掉半屏宽，左上角的 HUD 文字
/// （地图名／任务／操作提示那一列）会被压在底下。这里改成**贴着文字收窄**：
/// 左右各留 <see cref="Padding"/>，下限 <see cref="MinWidth"/>（只有一两个字时也像个名条），
/// 上限仍是 480（长名字先按条宽等比缩小，底衬不再变宽）。
///
/// 底衬在名条里仍然水平居中：名条本身的位置与宽度不动，只缩底衬，
/// 文字居中落在同一根竖轴上，视觉位置不变。
/// </summary>
public static class NameBannerRules
{
    /// <summary>底衬最宽（原版条宽）。</summary>
    public const float MaxWidth = 480f;

    /// <summary>底衬最窄：名字只有一两个字时也得遮得住。</summary>
    public const float MinWidth = 120f;

    /// <summary>文字与底衬边缘的留白（单侧）。</summary>
    public const float Padding = 16f;

    /// <summary>底衬高度：比原版 34 略收，贴着 18 号字上下各留一点。</summary>
    public const float Height = 28f;

    /// <summary><paramref name="textWidth"/> 宽的文字对应的底衬宽度。</summary>
    public static float BackdropWidth(float textWidth) =>
        Math.Clamp(textWidth + Padding * 2f, MinWidth, MaxWidth);

    /// <summary>底衬左边缘相对名条左边缘的偏移（居中）。</summary>
    public static float BackdropLeft(float textWidth, float bannerWidth = MaxWidth) =>
        (bannerWidth - BackdropWidth(textWidth)) / 2f;

    /// <summary>底衬顶边相对名条顶边的偏移（在名条高度里居中）。</summary>
    public static float BackdropTop(float bannerHeight = 34f) =>
        (bannerHeight - Height) / 2f;
}
