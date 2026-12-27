namespace Inotia4.Domain.Ui;

/// <summary>
/// 任务页的版面常量：两栏各画一个只有描边、没有填充的框（用 <c>UI_DrawBorderRect</c>），
/// 列表与详情各是一个滚动区。
/// 坐标都相对 960×431 的内容块（(32,172) 起）。
/// </summary>
public static class QuestLayouts
{
    public const float ListFrameX = 14f;

    public const float ListFrameY = 0f;

    public const float ListFrameWidth = 422f;
    public const float ListFrameHeight = 431f;
    public const float DetailFrameX = ListFrameX + ListFrameWidth + 4f;
    public const float DetailFrameY = ListFrameY;
    public const float DetailFrameWidth = 960f - DetailFrameX - ListFrameX;
    public const float DetailFrameHeight = ListFrameHeight;

    public const float HeaderCenterY = 31f;
    public const float HeaderRuleY = 52f;
    public const float ScrollGutter = 8f;
    public const float ListX = ListFrameX + 20f;
    public const float ListY = 63f;
    public const float ListWidth = ListFrameWidth - 40f;
    public const float ListHeight = ListFrameHeight - ListY - 20f;
    public const float DetailX = DetailFrameX + 24f;
    public const float DetailY = ListY;
    public const float DetailWidth = DetailFrameWidth - 48f;
    public const float DetailHeight = DetailFrameHeight - DetailY - 20f;

    public const float RowStride = 59f;
    public const float RowHeight = 53f;
    public const float ReadyIconWidth = 44f;
    public const float ReadyIconHeight = 38f;
    public const float ReadyIconX = ListWidth - ReadyIconWidth - 4f;
    public const float ReadyIconY = (RowHeight - ReadyIconHeight) / 2f;
    public const float TitleX = 68f;
    public const int TitleSize = 20;
    public const int DetailTextSize = 19;
    public const float ActionHeight = 52f;
}
