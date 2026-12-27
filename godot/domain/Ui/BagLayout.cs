using Inotia4.Domain.Character;

namespace Inotia4.Domain.Ui;

public readonly record struct DescriptionPanelLayout(
    float Y, float Width, float Height,
    float Inset, uint Background, float BackgroundAlpha,
    DescriptionTitle Title, UiRect Scroll, UiRect Close, UiRect Menu)
{
    public float LeftX { get; init; }

    public float RightX { get; init; }

    // 两个以内的操作与技能页一样居中。多按钮时先给每个字留等宽空间，
    // 再平分余量，避免「取消快捷键」比旁边两个字的按钮小一截。
    public UiRect[] ActionRow(params string[] captions)
    {
        if (captions.Length == 0) return [];
        var count = captions.Length;
        var gap = count <= 2 ? 8f : 2f;
        var width = Math.Min(Menu.Width - gap * (count - 1), count == 1 ? 192f : count * 168f);
        var characters = captions.Sum(label => label.Length);
        var letterWidth = count <= 2 || characters == 0 ? 0f
            : Math.Clamp((width - count * ButtonPadding) / characters, 0f, ActionFontSize(count));
        var padding = (width - characters * letterWidth) / count;
        var x = Menu.X + (Menu.Width - width - gap * (count - 1)) / 2f;
        var buttons = new UiRect[count];
        for (var index = 0; index < count; index++)
        {
            var buttonWidth = padding + captions[index].Length * letterWidth;
            buttons[index] = new UiRect(x, Menu.Y, buttonWidth, Menu.Height);
            x += buttonWidth + gap;
        }
        return buttons;
    }

    public const float ButtonPadding = 32f;

    public static int ActionFontSize(int count) => count >= 4 ? 18 : 21;

    public DescriptionPanelLayout WithWidth(float width)
    {
        var shrink = Width - width;
        return this with
        {
            Width = width,
            Scroll = Scroll with { Width = Scroll.Width - shrink },
            Close = Close with { X = Close.X - shrink },
            Menu = Menu with { Width = Menu.Width - shrink },
        };
    }
}

public readonly record struct DescriptionTitle(float X, float Y, float Right, float Size);

public readonly record struct SideButtonColumn(
    float X, float Y, float Width, float Height, float[] Offsets);

public readonly record struct LevelRow(float X, float Y, float Width);

public readonly record struct BagGrid(
    float X, float Y, float Width, float Height, float Stride, int Columns);

public readonly record struct MoneySlot(
    float X, float Y, UiRect Plate, float Stride, float CoinWidth, float CoinHeight,
    UiPoint Digit, string Color);

public readonly record struct CellBadge(float X, float Y, string Color);

public readonly record struct BagLayout(
    UiRect LeftFrame, UiRect Preview, LevelRow Level, UiRect BagFrame, BagGrid Grid,
    SideButtonColumn SideButtons, UiRect Filter, UiRect Organize, MoneySlot Money, CellBadge Badge,
    DescriptionPanelLayout Description);

public static class BagLayouts
{
    public const string DescriptionText = "#ffffff";

    public static readonly string[] EquipmentSlotOrder =
        ["head", "neck", "ring", "accessory", "body", "back", "main-hand", "off-hand", "hands", "feet"];

    public const int SideFilterTextSize = 19;

    // 翻页居中，左右两侧是等宽的筛选与整理键。
    public const float PagerArrowWidth = 42f;
    public const float PagerGap = 2f;
    public const float PagerLabelWidth = 64f;
    public const float PagerWidth = PagerArrowWidth * 2f + PagerGap * 2f + PagerLabelWidth;

    public static readonly DescriptionPanelLayout Description =
        new(Y: 0f, Width: 442f, Height: 431f,
            Inset: 10f, Background: 0x000000u, BackgroundAlpha: .85f,
            Title: new DescriptionTitle(X: 20f, Y: 22f, Right: 82f, Size: 24f),
            Scroll: new UiRect(20f, 66f, 402f, 281f),
            Close: new UiRect(381f, -6f, 67f, 67f),
            Menu: new UiRect(15f, 362f, 412f, 55f))
        {
            LeftX = 85f,
            RightX = 496f,
        };

    /// <summary>
    /// 说明面板按它盖住的那一栏取宽：建面板时给的宽度就是栏宽，之后只改 x 与 y。
    /// 面板比 442 宽时同样要跟（分类商店的货架栏 462），所以按差值双向调整。
    /// </summary>
    public static DescriptionPanelLayout DescriptionPanel(float width) => Description.WithWidth(width);

    public const float BagDescriptionWidth = 384f;

    public static BagLayout Create() => Create(496f);

    /// <summary>
    /// 指定右框左边缘。融合器那一页的右框在 484（`UIMix_CreateMainControl` 的实数），
    /// 比背包页左移 12——「网格 34、分类列 389」都是相对右框的，所以整列跟着走。
    /// </summary>
    public static BagLayout Create(float left)
    {
        var bagFrame = new UiRect(left, 0f, 395f, 431f);
        var money = ItemLayout.Money;
        var grid = new BagGrid(bagFrame.X + 34f, bagFrame.Y + 27f, 323f, 323f,
            ItemLayout.SlotStride, 4);
        var side = new SideButtonColumn(bagFrame.X + 389f, bagFrame.Y + 12f, 57f, 57f,
            ItemLayout.SideButtonOffsets);

        const float actionWidth = 94f, actionHeight = 52f;
        var centerX = grid.X + grid.Width / 2f;
        var top = bagFrame.Y + money.Offset.Y + (money.CoinHeight - actionHeight) / 2f;
        var halfPager = PagerWidth / 2f + 2f;

        return new BagLayout(
            LeftFrame: new UiRect(85f, 0f, 409f, 431f),
            Preview: new UiRect(85f + 129f, 110f, 157f, 157f),
            Level: new LevelRow(131f, 368f, 323f),
            BagFrame: bagFrame,
            Grid: grid,
            SideButtons: side,
            Filter: new UiRect(centerX - halfPager - actionWidth, top, actionWidth, actionHeight),
            Organize: new UiRect(centerX + halfPager, top, actionWidth, actionHeight),
            Money: new MoneySlot(bagFrame.X + money.Offset.X, bagFrame.Y + money.Offset.Y,
                new UiRect(bagFrame.X + money.PlateOffset.X, bagFrame.Y + money.PlateOffset.Y,
                    money.PlateOffset.Width, money.PlateOffset.Height),
                money.Stride, money.CoinWidth, money.CoinHeight,
                new UiPoint(money.DigitX, money.DigitY), money.Color),
            Badge: new CellBadge(67f, 47f, "#ffffff"),
            Description: Description);
    }
}
