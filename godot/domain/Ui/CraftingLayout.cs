namespace Inotia4.Domain.Ui;

public readonly record struct CraftingMaterialRow(
    float X, float Y, float Stride, float SlotSize, SlotInset Icon, UiPoint Count, int TextSize);

public readonly record struct CraftingCostRow(
    float X, float Y, float Stride, float CoinWidth, float CoinHeight, UiPoint Digit, int TextSize);

public readonly record struct CraftingRecipeList(UiRect Area, float RowHeight, int TextSize);

public readonly record struct CraftingTarget(
    UiRect Slot, UiPoint Name, UiPoint Power, float TextWidth, int NameSize, int PowerSize);

public readonly record struct CraftingBatchRow(
    float X, float Y, float Width, float Height, float Step, int TextSize, float MaxWidth, float Gap)
{
    public float StepperWidth => Width - Gap - MaxWidth;
    public float MaxX => X + StepperWidth + Gap;
}

public readonly record struct NativeMessageLayout(
    float Width, float Height, float Center, float TextWidth, int TextSize,
    float BandExtra, float EdgeOffset, float EdgeWidth, float EdgeHeight,
    float ButtonWidth, float ButtonHeight, float ButtonFromBottom,
    float OkLeft, float YesLeft, float NoLeft, float ButtonTextGap);

/// <summary>
/// 顶部第一格放融合器，其余五格放分类。下方左侧共用配方列表与加工区，右侧沿用背包格。
/// </summary>
public static class CraftingLayouts
{
    public static readonly UiRect LeftFrame = new(10f, 0f, 462f, 431f);

    public static readonly UiRect BagFrame = new(484f, 0f, 395f, 431f);

    public static UiRect Category(int index) =>
        new(MenuTabs.FirstX + (index + 1) * MenuTabs.Stride, MenuTabs.Y, MenuTabs.Width, MenuTabs.Height);

    public static readonly CraftingRecipeList Recipes =
        new(Area: new UiRect(31f, 62f, 420f, 348f), RowHeight: 58f, TextSize: 20);

    public static readonly UiRect TargetPrev = new(23f, 64f, 42f, 74f);

    public static readonly UiRect TargetNext = new(143f, 64f, 42f, 74f);

    public const string TargetArrowImage = "assets/ui/crafting/arrow-prev.png";

    public static readonly CraftingTarget Target = new(
        Slot: new UiRect(67f, 64f, 74f, 74f),
        Name: new UiPoint(315f, 85f),
        Power: new UiPoint(315f, 120f),
        TextWidth: 266f, NameSize: 21, PowerSize: 17);

    public static readonly CraftingMaterialRow Materials =
        new(X: 51f, Y: 190f, Stride: 102f, SlotSize: 74f, Icon: new SlotInset(5f, 5f, 64f),
            Count: new UiPoint(37f, 48f), TextSize: 17);

    public static readonly CraftingCostRow Cost =
        new(X: 102f, Y: 305f, Stride: 100f, CoinWidth: 44f, CoinHeight: 40f,
            Digit: new UiPoint(44f, 6f), TextSize: 20);

    public static readonly UiRect CraftButton = new(91f, 356f, 300f, 54f);

    public static readonly CraftingBatchRow Batch =
        new(X: CraftButton.X, Y: 300f, Width: CraftButton.Width, Height: 46f, Step: 46f,
            TextSize: 19, MaxWidth: 86f, Gap: 12f);

    public static readonly NativeMessageLayout Message = new(
        Width: 1024f, Height: 640f, Center: 512f, TextWidth: 410f, TextSize: 24,
        BandExtra: 150f, EdgeOffset: 29f, EdgeWidth: 240f, EdgeHeight: 38f,
        ButtonWidth: 94f, ButtonHeight: 50f, ButtonFromBottom: 82f,
        OkLeft: 47f, YesLeft: 194f, NoLeft: -100f, ButtonTextGap: 0f);
}
