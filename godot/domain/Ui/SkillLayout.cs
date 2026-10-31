namespace InotiaStory.Domain.Ui;

/// <summary>
/// 技能页的版面。数值全部来自 <c>src/ui/story-ui.ts</c> 的 <c>renderSkills</c> 与
/// <c>renderSkillDirectory</c>／<c>renderSkillAi</c>／<c>renderSkillSettings</c>；
/// 都是相对内容块 (32,172) 的坐标，与背包页、商店页同一套口径。
///
/// 左栏是队伍列与技能网格，右栏是标题带（技能点数）与说明区；三个页签在左右栏之间的
/// 窄条上竖排（x=486、各自 46×118，间距 118）。
/// </summary>
public static class SkillLayouts
{
    public const float LeftFrameX = 85f;

    public const float FrameY = 0f;

    public const float LeftFrameWidth = 409f;

    public const float FrameHeight = 431f;

    public static readonly UiRect LeftFrame = new(85f, 0f, 409f, 431f);

    public static readonly UiRect RightTitle = new(537f, 0f, 409f, 53f);

    public static readonly UiRect RightFrame = new(537f, 53f, 409f, 378f);

    // ── 队伍列（左栏最左，三格）────────────────────────────────────────────
    // 人物页与技能页共用同一列，数值统一放在 PartyColumnLayout。

    public const float PartyFrameX = PartyColumnLayout.FrameX;

    public const float PartyFrameTop = PartyColumnLayout.FrameTop;

    public const float PartyStride = PartyColumnLayout.Stride;

    public const float PartyFrameWidth = PartyColumnLayout.FrameWidth;

    public const float PartyFrameHeight = PartyColumnLayout.FrameHeight;

    /// <summary>可点的是一整格 104×113（比图框矮 1 像素，原版就这样）。</summary>
    public const float PartyHitHeight = PartyColumnLayout.HitHeight;

    public const float PartyIconX = PartyColumnLayout.IconX;

    public const float PartyIconY = PartyColumnLayout.IconY;

    public const float PartyIconWidth = PartyColumnLayout.IconWidth;

    public const float PartyIconHeight = PartyColumnLayout.IconHeight;

    public const int PartySlots = PartyColumnLayout.Slots;

    // ── 三个分区页签 ──────────────────────────────────────────────────────

    public const float TabX = 486f;

    public const float TabTop = 38f;

    public const float TabStride = 118f;

    public const float TabWidth = 46f;

    public const float TabHeight = 118f;

    /// <summary>禁用态整块压到 40%（原版 <c>disabled</c> 就是 <c>setAlpha(.4)</c>）。</summary>
    public const float DisabledAlpha = .4f;

    // ── 右栏标题：技能点数 ────────────────────────────────────────────────

    public const float HeaderX = 561f;

    public const float HeaderY = 14f;

    public const float HeaderWidth = 350f;

    public const int HeaderSize = 19;

    // ── 技能目录的滚动区 ──────────────────────────────────────────────────

    public const float ScrollX = 116f;

    public const float ScrollY = 24f;

    public const float ScrollWidth = 364f;

    public const float ScrollHeight = 367f;

    /// <summary>选中框画在格内 (−14,−14)，滚动区要留出这一圈，否则首行首列会被切边。</summary>
    public const float ScrollBleed = 16f;

    public const float ColumnImageY = 0f;

    public const float ColumnImageWidth = 72f;

    public const float ColumnImageHeight = 17f;

    /// <summary>目录页三列等距 91；AI 页只有前两列，间距 182。</summary>
    public const float CellColumnStride = 91f;

    public const float CellTop = 20f;

    public const float CellRowStride = 89f;

    public const float CellSize = 75f;

    public const float SlotRingInset = -9f;

    public const float SlotRingSize = 93f;

    public const float RankPlateX = 57f;

    public const float RankPlateY = 51f;

    public const float RankPlateWidth = 24f;

    public const float RankPlateHeight = 25f;

    public const float RankDigitX = 63f;

    public const float RankDigitY = 57f;

    public const float RankDigitWidth = 10f;

    public const float RankDigitHeight = 13f;

    public const float SelectionInset = -14f;

    public const float SelectionWidth = 106f;

    public const float SelectionHeight = 102f;

    // ── 说明区 ────────────────────────────────────────────────────────────

    public const float DescriptionX = 565f;

    public const float DescriptionY = 71f;

    public const float DescriptionWidth = 353f;

    public const float DescriptionHeight = 279f;

    public const float DescriptionAiHeight = 342f;

    public const float DescriptionLineHeight = 22f;

    public const int DescriptionSize = 22;

    public const int DescriptionLineSeparation = 5;

    /// <summary>浅蓝点线：每 8 像素一段 5 像素宽、1 像素高的 <c>#8caace</c>。</summary>
    public const float SeparatorStride = 8f;

    public const float SeparatorDash = 5f;

    public const float SeparatorGap = 5f;

    /// <summary>分隔线之后到「下一级」那一段的间距。</summary>
    public const float SeparatorAdvance = 20f;

    public const float PreviewRowHeight = 52f;

    public const float PreviewValueOffset = 26f;

    public const float PreviewArrowOffsetX = -10.5f;

    public const float PreviewArrowOffsetY = -1f;

    public const float PreviewArrowWidth = 21f;

    public const float PreviewArrowHeight = 24f;

    public const int PreviewSize = 19;

    public const string ManaColor = "#0f7cf9";

    public const string TextColor = "#ffffff";

    public const string EffectValueColor = "#ff0000";

    // ── AI 页 / 设置页 ────────────────────────────────────────────────────

    /// <summary>AI 页两列之间与右列外侧的压暗竖条：37 宽、颜色 111,111,111、30/255。</summary>
    public static readonly UiRect AiBandLeft = new(19f, 39f, 37f, 487f);

    public static readonly UiRect AiBandRight = new(201f, 39f, 37f, 397f);

    public const float AiCellColumnStride = 182f;

    public const float AiFrequencyOffsetX = 85f;

    public const float AiFrequencyOffsetY = 16f;

    public const float AiFrequencyWidth = 82f;

    public const float AiFrequencyHeight = 42f;

    public const float SettingsTitleX = 289f;

    public const float SettingsTitleY = 40f;

    public const int SettingsTitleSize = 24;

    public const float SettingsButtonX = 147f;

    public const float SettingsButtonTop = 110f;

    public const float SettingsButtonStride = 102f;

    public const float SettingsButtonWidth = 82f;

    public const float SettingsButtonHeight = 42f;

    public const float ResetButtonX = 161f;

    public const float ResetButtonY = 290f;

    public const float ResetButtonWidth = 257f;

    public const float ResetButtonHeight = 63f;

    // ── 说明面板底部的菜单行（学习／快捷键）──────────────────────────────

    /// <summary>菜单行相对右栏左缘与页面顶端的落点，与背包页共用同一份 <c>DESCRIPTION_PANEL.menu</c>。</summary>
    public static readonly DescriptionMenu Menu = BagLayouts.Description.Menu;

    /// <summary>按钮命中区 125×55，原图 149×75 落在 (−12,−9)。</summary>
    public const float MenuImageOffsetX = -12f;

    public const float MenuImageOffsetY = -9f;

    public const float MenuImageWidth = 149f;

    public const float MenuImageHeight = 75f;

    /// <summary>网格内容总高：最后一格的底边（原版 <c>Math.max(...positions.map(...))</c>）。</summary>
    public static float ContentHeight(IEnumerable<SkillPosition> positions)
    {
        var height = CellTop + CellSize;
        foreach (var position in positions)
            height = Math.Max(height, CellTop + position.Row * CellRowStride + CellSize);
        return height;
    }
}

/// <summary>技能格在网格里的行列，来自 <c>menu-panels.json</c> 的 <c>skillPositions</c>。</summary>
public sealed record SkillPosition(int Column, int Row)
{
    public static SkillPosition Parse(int column, int row) => new(column, row);
}
