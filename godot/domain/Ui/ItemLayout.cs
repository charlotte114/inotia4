namespace InotiaStory.Domain.Ui;

/// <summary>一个界面矩形，原点取内容区左上角。对应参照原型各处 <c>{x,y,width,height}</c> 字面量。</summary>
public readonly record struct UiRect(float X, float Y, float Width, float Height);

/// <summary>格子里图标的内缩量与选中框的外扩量。</summary>
public readonly record struct SlotInset(float X, float Y, float Size);

/// <summary>一处「点」的落点。</summary>
public readonly record struct UiPoint(float X, float Y);

/// <summary>货币排版的三个部件。</summary>
public readonly record struct MoneyLayout(
    float Stride, float CoinWidth, float CoinHeight, float DigitX, float DigitY,
    string Color, UiPoint Offset, UiRect PlateOffset);

/// <summary>
/// 背包与商店共用的物品格、货币排版与右栏按钮几何。
/// 逐条照搬 <c>src/ui/item-layout.ts</c>。
/// </summary>
public static class ItemLayout
{
    /// <summary>物品格：74 见方，图标内缩 5，选中框外扩 5。</summary>
    public const float SlotSize = 74f;

    public static readonly SlotInset SlotIcon = new(5f, 5f, 64f);

    public static readonly SlotInset SlotSelection = new(-5f, -5f, 84f);

    /// <summary>
    /// 格子在网格里的步长。四列 332 与 323 宽的网格差出 9 像素的格间距。
    /// 它属于「网格怎么排」，不属于格子本身——背包的布局里两者是分开的字段。
    /// </summary>
    public const float SlotStride = 83f;

    /// <summary>
    /// 货币排版：单位间距 103，币图 44×40，数字在币图右侧 +44/+6。
    /// <see cref="MoneyLayout.Offset"/> 是金额在所属框内的落点，
    /// <see cref="MoneyLayout.PlateOffset"/> 是它下面那块 323 宽的底板（比金额低 3 像素）。
    /// </summary>
    public static readonly MoneyLayout Money = new(
        Stride: 103f, CoinWidth: 44f, CoinHeight: 40f, DigitX: 44f, DigitY: 6f,
        Color: "#ffffff",
        Offset: new UiPoint(34f, 365f),
        PlateOffset: new UiRect(34f, 368f, 323f, 34f));

    /// <summary>
    /// 右栏六个筛选按钮的纵向偏移。
    ///
    /// **保留字面值，不要改成按步长累加**：相邻差是 70/69/69/69/70，不是按钮高度 57
    /// 的整数倍；按平均步长取整会得到 0/69/139/208/278/347，与实际差一位，会挪动界面。
    /// </summary>
    public static readonly float[] SideButtonOffsets = [0f, 70f, 139f, 208f, 277f, 347f];
}
