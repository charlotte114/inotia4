namespace InotiaStory.Domain.Ui;

/// <summary>
/// 任务页的版面常量，对应原版 <c>ui/phaser/quest-panel.ts</c> 的 <c>render</c>：
/// 两栏都只调 <c>UI_DrawBorderRect</c>（无填充），列表与详情各是一个滚动区。
/// 坐标都相对 960×431 的内容块（(32,172) 起）。
/// </summary>
public static class QuestLayouts
{
    /// <summary>左栏（任务组列表）的图框。</summary>
    public const float ListFrameX = 14f;

    public const float ListFrameY = 0f;

    public const float ListFrameWidth = 556f;

    public const float ListFrameHeight = 431f;

    /// <summary>右栏（详情正文）的图框。</summary>
    public const float DetailFrameX = 572f;

    public const float DetailFrameY = 0f;

    public const float DetailFrameWidth = 374f;

    public const float DetailFrameHeight = 431f;

    /// <summary>任务组列表的滚动区。</summary>
    public const float ListX = 35f;

    public const float ListY = 27f;

    public const float ListWidth = 514f;

    public const float ListHeight = 376f;

    /// <summary>详情正文的滚动区。</summary>
    public const float DetailX = 594f;

    public const float DetailY = 20f;

    public const float DetailWidth = 330f;

    public const float DetailHeight = 390f;

    /// <summary>每一行任务组：按钮 514×56，行距 64（行间留 8 像素缝）。</summary>
    public const float RowStride = 64f;

    public const float RowHeight = 56f;

    /// <summary>主线任务的角标（63×45，落在行内 (5,5)）。</summary>
    public const float MainIconX = 5f;

    public const float MainIconY = 5f;

    public const float MainIconWidth = 63f;

    public const float MainIconHeight = 45f;

    /// <summary>可交付的角标（54×47，落在行内 (459,4)）。</summary>
    public const float ReadyIconX = 459f;

    public const float ReadyIconY = 4f;

    public const float ReadyIconWidth = 54f;

    public const float ReadyIconHeight = 47f;

    /// <summary>组标题的字号与字色。</summary>
    public const int TitleSize = 24;

    public const float TitleTop = 13f;

    /// <summary>详情正文的字号。</summary>
    public const int DetailTextSize = 20;
}
