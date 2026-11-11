namespace Inotia4.Domain.Ui;

/// <summary>合成材料格：原点、步长、格子与图标、数量文字的落点。</summary>
public readonly record struct CraftingMaterialRow(
    float X, float Y, float Stride, float SlotSize, SlotInset Icon, UiPoint Count, int TextSize);

/// <summary>左栏的花费一行：币原点、单位间距、币尺寸与数字偏移。</summary>
public readonly record struct CraftingCostRow(
    float X, float Y, float Stride, float CoinWidth, float CoinHeight, UiPoint Digit, int TextSize);

/// <summary>合成档位页签：五个按钮并排，标题在内容区正中。</summary>
public readonly record struct CraftingTierRow(
    float X, float Y, float Width, float Height, float Stride, UiPoint Name, int NameSize);

/// <summary>配方列表：左栏上部的一块滚动区，行高固定。</summary>
public readonly record struct CraftingRecipeList(UiRect Area, float RowHeight, int TextSize);

/// <summary>合成装备那一格：落点、尺寸、右侧的名称行与数值行。</summary>
public readonly record struct CraftingTarget(
    UiRect Slot, UiPoint Name, UiPoint Power, float TextWidth, int NameSize, int PowerSize);

/// <summary>
/// 原生提示横带的版面，对应 <c>src/ui/phaser/native-message.ts</c> 的 <c>drawNativeMessage</c>。
/// 横带横向铺满整屏，纵向是文字高度加 150；上下各贴一排 240 宽的花纹，
/// 按钮 94×50 贴在横带底边上方 82 像素处。
/// </summary>
public readonly record struct NativeMessageLayout(
    float Width, float Height, float Center, float TextWidth, int TextSize,
    float BandExtra, float EdgeOffset, float EdgeWidth, float EdgeHeight,
    float ButtonWidth, float ButtonHeight, float ButtonFromBottom,
    float OkLeft, float YesLeft, float NoLeft, float ButtonTextGap);

/// <summary>
/// 合成台（融合器）的参考像素布局，原点取内容区左上角，逐条照搬
/// <c>src/ui/phaser/crafting-panel.ts</c>：
///
/// - 两栏外框 <c>v.border(assets,10,0,462,431)</c> 与 <c>(484,0,395,431)</c>；
/// - 档位页签在正文层：名字在 <c>(512,25)</c> 居中、28 号字，两个 184×54 的按钮从 <c>x=320</c> 起、
///   间距 200、<c>y=82</c>；
/// - 左栏自上而下：合成目标格 <c>(204,48,74,74)</c>、名称行 <c>(241,133)</c> 22 号、
///   数值行 <c>(241,162)</c> 18 号、四个材料格从 <c>x=49</c> 起、间距 104、<c>y=187</c>，
///   数量文字在格心 <c>y=270</c>；花费三个币从 <c>x=82</c> 起、间距 103、<c>y=306</c>；
///   底部「组合」按钮 <c>(139,360,205,62)</c>。
/// - 右栏直接用背包页的 <c>bagLayout()</c>（网格 530/27、分类列 885、金额 530/365），
///   原版就是这样跨页借版面，所以外框比它那套子件窄 12 像素——照搬，不私自对齐。
/// </summary>
public static class CraftingLayouts
{
    /// <summary>左栏外框与右栏外框。右栏比背包页的背包框左移 12 像素，是原版的面板宽。</summary>
    public static readonly UiRect LeftFrame = new(10f, 0f, 462f, 431f);

    public static readonly UiRect BagFrame = new(484f, 0f, 395f, 431f);

    /// <summary>
    /// 菜单页签与顶上的名字。原来是两档（混沌／深渊混沌）并排，现在要放下
    /// 药水／宝石／宝石孔／混沌／深渊混沌五档，所以按钮收窄到 176、间距 190、从 x=32 起。
    /// 原版这五项的栏位没有反出来（见 SO_REVERSE.md §17.7），这一组是按现有版面推的。
    /// </summary>
    public static readonly CraftingTierRow Tiers =
        new(X: 32f, Y: 82f, Width: 176f, Height: 54f, Stride: 190f,
            Name: new UiPoint(512f, 25f), NameSize: 28);

    /// <summary>
    /// 配方列表：药水与宝石这两类一页有多条配方，列表占掉原本「合成目标格＋名称行」那块，
    /// 三行可见、余下的滚。材料格与「组合」按钮的位置不变。
    /// </summary>
    public static readonly CraftingRecipeList Recipes =
        new(Area: new UiRect(20f, 48f, 430f, 132f), RowHeight: 44f, TextSize: 20);

    /// <summary>合成目标格与它下面的名称行、数值行。</summary>
    public static readonly CraftingTarget Target = new(
        Slot: new UiRect(204f, 48f, 74f, 74f),
        Name: new UiPoint(241f, 133f),
        Power: new UiPoint(241f, 162f),
        TextWidth: 410f, NameSize: 22, PowerSize: 18);

    /// <summary>材料格：四个格子从 x=49 起，间距 104；图标内缩 5；数量文字在格心、y=270。</summary>
    public static readonly CraftingMaterialRow Materials =
        new(X: 49f, Y: 187f, Stride: 104f, SlotSize: 74f, Icon: new SlotInset(5f, 5f, 64f),
            Count: new UiPoint(37f, 270f), TextSize: 22);

    /// <summary>花费一行：币原点 (82,306)、间距 103、币 44×40、数字在币右侧 44、下移 6。</summary>
    public static readonly CraftingCostRow Cost =
        new(X: 82f, Y: 306f, Stride: 103f, CoinWidth: 44f, CoinHeight: 40f,
            Digit: new UiPoint(44f, 6f), TextSize: 20);

    /// <summary>「组合」按钮：205×62，原是原版那张带花纹的专用按钮图。</summary>
    public static readonly UiRect CraftButton = new(139f, 360f, 205f, 62f);

    /// <summary>原生提示横带。</summary>
    public static readonly NativeMessageLayout Message = new(
        Width: 1024f, Height: 640f, Center: 512f, TextWidth: 410f, TextSize: 24,
        BandExtra: 150f, EdgeOffset: 29f, EdgeWidth: 240f, EdgeHeight: 38f,
        ButtonWidth: 94f, ButtonHeight: 50f, ButtonFromBottom: 82f,
        // 原版 `center-47`（确认）、`center-194`（是）、`center+100`（否）。
        OkLeft: 47f, YesLeft: 194f, NoLeft: -100f, ButtonTextGap: 0f);
}
