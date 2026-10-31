namespace InotiaStory.Domain.Ui;

/// <summary>
/// 人物页的版面，逐条照 <c>src/ui/story-ui.ts</c> 的 <c>renderStatus</c>。
///
/// 左框只有图框，四角 41×41 画在框外 2 像素处，立绘 252×271 在 (95,10)；
/// 右上是属性栏（总览宽 224、加点时 409），右下是战斗数值栏（722 起、224 宽）。
/// 等级／职业／姓名三行都右对齐于 x=458。
/// </summary>
public static class StatusLayouts
{
    /// <summary>左框（`UI_DrawBorderRect`）。</summary>
    public static readonly UiRect LeftFrame = new(85f, 0f, 409f, 431f);

    public static readonly UiRect Portrait = new(95f, 10f, 252f, 271f);

    public const float PortraitSize = 41f;

    /// <summary>四角相对内容块的落点：`Scene_Draw_POPUP_SC_CHARACTER_INFO` 的 (83,−2)、(455,−2)、(83,392)、(455,392)。</summary>
    public static readonly (string Key, float X, float Y)[] Corners =
    [
        ("character-nw", 83f, -2f),
        ("character-ne", 455f, -2f),
        ("character-sw", 83f, 392f),
        ("character-se", 455f, 392f),
    ];

    /// <summary>等级／职业／姓名三行：x=458 右对齐（原版 <c>+0x1ca</c>），上沿分别 95／120／152。</summary>
    public const float TextRight = 458f;

    public const float LevelY = 95f;

    public const float ClassY = 120f;

    public const float NameY = 152f;

    public const int TextSize = 20;

    public const int NameSize = 26;

    /// <summary>三条槽：生命／魔法／经验，行距 44，第一条从 258 起。</summary>
    public const float GaugeTop = 258f;

    public const float GaugeStride = 44f;

    public static readonly UiRect GaugePlate = new(168f, 15f, 243f, 37f);

    public const float GaugeLabelX = 118f;

    public const float GaugeLabelY = 21f;

    public const int GaugeLabelSize = 19;

    public const float GaugeValueCenterX = 290f;

    public const float GaugeValueWidth = 223f;

    public const int GaugeValueSize = 17;

    public const float GaugePercentRight = 455f;

    public static readonly UiRect GaugeFill = new(178f, 27f, 223f, 13f);

    /// <summary>两端的圆头各 7×13，画在填充的左右两端。</summary>
    public const float GaugeCapWidth = 7f;

    /// <summary>右上属性栏：总览 224 宽，加点时 409 宽（画到 x=905）。</summary>
    public const float AttributeX = 496f;

    public const float AttributeWideWidth = 409f;

    public const float AttributeNarrowWidth = 224f;

    public const float AttributeHeaderHeight = 53f;

    public const float AttributeBodyY = 49f;

    public const float AttributeBodyHeight = 382f;

    /// <summary>四行数值的行距：总览 69、加点 64。</summary>
    public const float AttributeStride = 69f;

    public const float AttributeAdjustStride = 64f;

    /// <summary>行底那条压暗圆角带，强度 50。</summary>
    public static readonly UiRect AttributeBand = new(513f, 75f, 190f, 48f);

    public static readonly UiRect AttributeAdjustBand = new(519f, 75f, 364f, 48f);

    public const int AttributeBandStrength = 50;

    public const float AttributeNameX = 525f;

    public const float AttributeAdjustNameX = 531f;

    /// <summary>数值右对齐：总览 684、加点 751；行顶 +84。</summary>
    public const float AttributeValueRight = 684f;

    public const float AttributeAdjustValueRight = 751f;

    public const float AttributeRowTextOffset = 85f;

    public const float AttributeRowValueOffset = 84f;

    public const int AttributeTextSize = 23;

    /// <summary>加点视图右侧那串橙色「+N」，在 781 起、行顶 +84。</summary>
    public const float AttributeAddedX = 781f;

    /// <summary>加减按钮：两个 51×58 的列，减在 630、加在 822，行顶 +70。</summary>
    public const float StepMinusX = 630f;

    public const float StepPlusX = 822f;

    public const float StepOffsetY = 70f;

    public const float StepWidth = 51f;

    public const float StepHeight = 58f;

    /// <summary>「属性加点／确认」那枚 67×67 的圆钮：加点视图在 846，总览在 661。</summary>
    public const float AdjustButtonWideX = 846f;

    public const float AdjustButtonNarrowX = 661f;

    public const float AdjustButtonSize = 67f;

    /// <summary>「能力初始化」257×48，在 (571,376)。</summary>
    public static readonly UiRect ResetButton = new(571f, 376f, 257f, 48f);

    /// <summary>战斗数值栏：图框 (722,0,224,431)，标签 738、数值右对齐 928，行距 35、首行 24。</summary>
    public static readonly UiRect CombatFrame = new(722f, 0f, 224f, 431f);

    public const float CombatLabelX = 738f;

    public const float CombatValueRight = 928f;

    public const float CombatTop = 24f;

    public const float CombatStride = 35f;

    public const int CombatSize = 19;

    /// <summary>「能力点: n」：总览在 (522,14)，加点时挪到 534。</summary>
    public const float PointsX = 522f;

    public const float PointsAdjustX = 534f;

    public const float PointsY = 14f;

    public const int PointsSize = 20;

    /// <summary>确认加点的弹层：718×415（<c>beginModal(718,415)</c>），标题 26 号、五行 +N、底部两枚按钮。</summary>
    public static readonly UiRect ConfirmModal = new(0f, 0f, 718f, 415f);

    public const string ConfirmTitle = "确定按当前分配增加能力？";

    /// <summary>按钮：取消 170×48 在 (270,350)，确定 190×48 在 (480,350)。</summary>
    public static readonly UiRect ConfirmCancel = new(270f, 350f, 170f, 48f);

    public static readonly UiRect ConfirmOk = new(480f, 350f, 190f, 48f);

    /// <summary>长按加点：按住 400 毫秒开始，之后每 90 毫秒一点（原版 <c>startAllocationHold</c>）。</summary>
    public const double HoldDelaySeconds = .4;

    public const double HoldRepeatSeconds = .09;
}
