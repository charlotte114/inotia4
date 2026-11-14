using Inotia4.Domain.Character;

namespace Inotia4.Domain.Ui;

/// <summary>说明面板的一组子件几何。</summary>
public readonly record struct DescriptionPanelLayout(
    float Y, float Width, float Height,
    float Inset, uint Background, float BackgroundAlpha,
    DescriptionTitle Title, UiRect Scroll, UiRect Close, DescriptionMenu Menu)
{
    /// <summary>面板原点落在哪一栏：点选物品时左栏（85），点选身上装备时右栏（496）。</summary>
    public float LeftX { get; init; }

    public float RightX { get; init; }

    /// <summary>按它盖住的那一栏取宽，子件跟着左右平移。对应原版 <c>descriptionPanel(width)</c>。</summary>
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

/// <summary>物品名：落点、右边留给关闭按钮的宽度、字号。</summary>
public readonly record struct DescriptionTitle(float X, float Y, float Right, float Size);

/// <summary>说明面板底部那一横排按钮：组的位置与按钮宽度／步长，外加「按数量取起点」的偏移表。</summary>
public readonly record struct DescriptionMenu(
    float X, float Y, float Width, float Height,
    float ButtonWidth, float ButtonHeight, float ButtonStride,
    IReadOnlyDictionary<int, float> Offsets);

/// <summary>右栏那六个分类按钮。</summary>
public readonly record struct SideButtonColumn(
    float X, float Y, float Width, float Height, float[] Offsets);

/// <summary>装备槽在界面上的次序与左栏等级行。</summary>
public readonly record struct LevelRow(float X, float Y, float Width);

/// <summary>背包网格：原点、尺寸、步长与列数。</summary>
public readonly record struct BagGrid(
    float X, float Y, float Width, float Height, float Stride, int Columns);

/// <summary>金额的落点、底板与角标。</summary>
public readonly record struct MoneySlot(
    float X, float Y, UiRect Plate, float Stride, float CoinWidth, float CoinHeight,
    UiPoint Digit, string Color);

/// <summary>网格数量角标的落点与颜色。</summary>
public readonly record struct CellBadge(float X, float Y, string Color);

/// <summary>整张背包面板的参考像素布局。</summary>
public readonly record struct BagLayout(
    UiRect LeftFrame, UiRect Preview, LevelRow Level, UiRect BagFrame, BagGrid Grid,
    SideButtonColumn SideButtons, UiRect Organize, MoneySlot Money, CellBadge Badge,
    DescriptionPanelLayout Description);

/// <summary>
/// 背包面板的参考像素布局，原点取内容区左上角（与装备框 x=85、背包框 x=496 同一坐标系）。
/// 逐条照搬 <c>src/ui/bag-layout.ts</c>：数值来自原版反汇编，注释里的地址原样保留。
/// </summary>
public static class BagLayouts
{
    /// <summary>说明面板里正文与标题的颜色：原版说明面板的文字是白色。</summary>
    public const string DescriptionText = "#ffffff";

    /// <summary>
    /// 装备槽在界面上的次序。原版按表 <c>0xbbad6</c> 把界面位置映射到装备编号
    /// <c>[0,7,8,9,3,2,5,6,1,4]</c>，所以界面次序不是装备编号次序——首行是头/项链/戒指/饰品，
    /// 第二行是身体/披风，第三行是主手/副手，末行是手部/脚部。
    /// </summary>
    public static readonly string[] EquipmentSlotOrder =
        ["head", "neck", "ring", "accessory", "body", "back", "main-hand", "off-hand", "hands", "feet"];

    /// <summary>侧边分类列的文字字号：背包页与商店页的分类列都读它，两处始终一样大。</summary>
    public const int SideFilterTextSize = 19;

    /// <summary>说明面板底部按钮行的步长：每个宽 125、步长 126。</summary>
    private const float DescriptionMenuButtonStride = 126f;

    /// <summary>
    /// 说明面板：物品说明与商品说明共用同一份矩形与子件，都是原版 <c>UIDesc_*</c> 那一套。
    /// 子件按宽度 442 排；实际宽度由调用方按它盖住的那一栏定，见 <see cref="DescriptionPanel"/>。
    /// </summary>
    public static readonly DescriptionPanelLayout Description =
        new(Y: 0f, Width: 442f, Height: 431f,
            // 黑色底色的内缩量取原版（内缩 10），不透明度按观感从 60% 提到 85%。
            Inset: 10f, Background: 0x000000u, BackgroundAlpha: .85f,
            Title: new DescriptionTitle(X: 20f, Y: 22f, Right: 82f, Size: 24f),
            Scroll: new UiRect(20f, 60f, 358f, 258f),
            // 右上角那枚圆钮比面板顶边高 6 像素，是原版那种骑在右上角的做法。
            Close: new UiRect(381f, -6f, 67f, 67f),
            Menu: new DescriptionMenu(X: 15f, Y: 362f, Width: 377f, Height: 55f,
                ButtonWidth: 125f, ButtonHeight: 55f, ButtonStride: DescriptionMenuButtonStride,
                Offsets: new Dictionary<int, float> { [1] = DescriptionMenuButtonStride, [2] = 64f, [3] = 0f }))
        {
            LeftX = 85f,
            RightX = 496f,
        };

    /// <summary>
    /// 说明面板按它盖住的那一栏取宽：原版建面板时给的宽度就是栏宽，之后只改 x 与 y。
    /// 面板比 442 宽时同样要跟（分类商店的货架栏 462），所以按差值双向调整。
    /// </summary>
    public static DescriptionPanelLayout DescriptionPanel(float width) => Description.WithWidth(width);

    /// <summary>
    /// 说明面板盖住背包栏时的宽度：384 = 右侧分类列外框的左边缘（按钮矩形 389 再往左 5 像素）。
    /// 面板到 384 就停，右边那一列 6 个分类按钮仍然看得见、点得到。
    /// </summary>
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
        return new BagLayout(
            LeftFrame: new UiRect(85f, 0f, 409f, 431f),
            // 人物预览：内容区绝对坐标（原版局部 129,110 加左框基址 85）。
            Preview: new UiRect(85f + 129f, 110f, 157f, 157f),
            Level: new LevelRow(131f, 368f, 323f),
            BagFrame: bagFrame,
            // 网格组在右框内 (34,27)，格子按格宽步长铺四列四行。
            Grid: new BagGrid(bagFrame.X + 34f, bagFrame.Y + 27f, 323f, 323f,
                ItemLayout.SlotStride, 4),
            SideButtons: new SideButtonColumn(bagFrame.X + 389f, bagFrame.Y + 12f, 57f, 57f,
                ItemLayout.SideButtonOffsets),
            // 整理位于分类列正上方，与「全部」水平居中。
            Organize: new UiRect(bagFrame.X + 389f + (57f - 84f) / 2f, bagFrame.Y + 12f - 68f, 84f, 44f),
            Money: new MoneySlot(bagFrame.X + money.Offset.X, bagFrame.Y + money.Offset.Y,
                new UiRect(bagFrame.X + money.PlateOffset.X, bagFrame.Y + money.PlateOffset.Y,
                    money.PlateOffset.Width, money.PlateOffset.Height),
                money.Stride, money.CoinWidth, money.CoinHeight,
                new UiPoint(money.DigitX, money.DigitY), money.Color),
            Badge: new CellBadge(67f, 47f, "#ffffff"),
            Description: Description);
    }
}
