namespace Inotia4.Domain.Ui;

public static class SkillLayouts
{
    public const float LeftFrameX = 85f;

    public const float FrameY = 0f;

    public const float LeftFrameWidth = 409f;

    public const float FrameHeight = 431f;

    public static readonly UiRect LeftFrame = new(85f, 0f, 409f, 431f);

    public static readonly UiRect RightTitle = new(537f, 0f, 409f, 53f);

    public static readonly UiRect RightFrame = new(537f, 53f, 409f, 378f);

    public const float PartyFrameX = PartyColumnLayout.FrameX;

    public const float PartyFrameTop = PartyColumnLayout.FrameTop;

    public const float PartyStride = PartyColumnLayout.Stride;

    public const float PartyFrameWidth = PartyColumnLayout.FrameWidth;

    public const float PartyFrameHeight = PartyColumnLayout.FrameHeight;

    public const float PartyHitHeight = PartyColumnLayout.HitHeight;

    public const float PartyIconX = PartyColumnLayout.IconX;

    public const float PartyIconY = PartyColumnLayout.IconY;

    public const float PartyIconWidth = PartyColumnLayout.IconWidth;

    public const float PartyIconHeight = PartyColumnLayout.IconHeight;

    public const int PartySlots = PartyColumnLayout.Slots;

    public const float TabX = 486f;

    public const float TabTop = 38f;

    public const float TabStride = 118f;

    public const float TabWidth = 46f;

    public const float TabHeight = 118f;

    public const float DisabledAlpha = .4f;

    public const float HeaderX = 561f;

    public const float HeaderY = 14f;

    public const float HeaderWidth = 350f;

    public const int HeaderSize = 19;

    // 技能配置限定为三列六行。避开左边的队员头像与右边的页签，自动页只排两列主动技能。
    public static readonly UiRect Grid = new(115f, 50f, 360f, 360f);
    public const int GridRows = 6;
    public const int DirectoryColumns = 3;
    public const int ActiveColumns = 2;
    public const float IconSize = 52f;

    public static UiRect GridCell(int column, int row, bool automatic)
    {
        var width = Grid.Width / (automatic ? ActiveColumns : DirectoryColumns);
        var height = Grid.Height / GridRows;
        return new UiRect(Grid.X + column * width, Grid.Y + row * height, width, height);
    }

    // 队伍右栏底部保留设置按钮。佣兵另有一列佣兵团技能。
    public static readonly UiRect PartyGrid = new(500f, 46f, 372f, 318f);

    public static UiRect PartyCell(int column, int row, bool mercenary)
    {
        var width = PartyGrid.Width / (mercenary ? DirectoryColumns + 1 : DirectoryColumns);
        var height = PartyGrid.Height / GridRows;
        return new UiRect(PartyGrid.X + column * width, PartyGrid.Y + row * height, width, height);
    }

    // 图标、等级角标和选中光圈沿用同一套素材坐标，绘制时一起缩放。
    public const float CellSize = 75f;

    public const float SlotRingInset = -9f;

    public const float SlotRingSize = 93f;

    public const float RankPlateX = 54f;

    public const float RankPlateY = 48f;

    public const float RankPlateWidth = 30f;

    public const float RankPlateHeight = 31f;

    public const float RankDigitX = 62f;

    public const float RankDigitY = 55f;

    public const float RankDigitWidth = 13f;

    public const float RankDigitHeight = 17f;

    public const float SelectionInset = -14f;

    public const float SelectionWidth = 106f;

    public const float SelectionHeight = 102f;

    public const float DescriptionX = 565f;

    public const float DescriptionY = 71f;

    public const float DescriptionWidth = 353f;

    public const float DescriptionHeight = 288f;

    public const float DescriptionAiHeight = 342f;

    public const int DescriptionSize = 19;

    public const int DescriptionLineSeparation = 2;

    public const float SeparatorAdvance = 16f;

    public const float PreviewRowHeight = 60f;

    public const float PreviewValueOffset = 26f;

    public const float PreviewArrowOffsetX = -10.5f;

    public const float PreviewArrowOffsetY = 1f;

    public const float PreviewArrowWidth = 21f;

    public const float PreviewArrowHeight = 24f;

    public const int PreviewSize = 19;

    public const string ManaColor = "#52c7ff";

    public const string TextColor = "#ffffff";

    public const string EffectValueColor = "#ff9676";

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
}
