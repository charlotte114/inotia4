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

/// <summary>
/// 左栏那列菜单：原版是 442 宽、竖排五行，行高 = 字高 + 41，五行共 305，装在
/// 442×343 的组里（<c>UIMix_CreateMainControl</c> @0x856A0，见 SO_REVERSE §17.11）。
/// 行与行之间不留缝——原版是紧挨着排的。
/// </summary>
public readonly record struct CraftingMenuList(
    UiRect Area, float RowWidth, float RowHeight, float RowGap, int TextSize);

/// <summary>
/// 菜单行的整行底：原版不是通用按钮皮，而是图集 19（<c>UI_007.png</c>）里那枚深色胶囊。
/// <c>UIMix_ButtonMenuListDraw</c>（0x84FDC）先 <c>IMGSYS_GetGroup(0x13)</c> 取图集、
/// 再 <c>IMGSYS_GetLoc(0x13, 3)</c> 取第 3 号块、<c>GRPX_DrawPart</c> 铺满整行，最后在
/// 行中央写字。图集 19 的块表基址是 0x178B30，块 3 = (86,188,288,82)（SO_REVERSE §17.12），
/// 裁出来的就是 <see cref="Image"/>。
/// </summary>
public static class CraftingMenuRow
{
    public const string Image = "assets/ui/crafting/menu-row.png";

    /// <summary>两端保留的像素宽度：装饰括号 + 圆角，不参与横向拉伸。</summary>
    public const float Cap = 34f;
}

/// <summary>配方列表：左栏上部的一块滚动区，行高固定。</summary>
public readonly record struct CraftingRecipeList(UiRect Area, float RowHeight, int TextSize);

/// <summary>合成装备那一格：落点、尺寸、下面的名称行与数值行。</summary>
public readonly record struct CraftingTarget(
    UiRect Slot, UiPoint Name, UiPoint Power, float TextWidth, int NameSize, int PowerSize);

/// <summary>
/// 批量合成的「−／×N／＋」一行。这一行**不是原版的控件**：原版加工区里给「组合」钮上方
/// 留了 47 像素的空带（材料组到 313、组合钮从 360 起），那两枚 51×58 的小按钮在
/// 目标格两侧、用途未解。批量合成是本项目加的，就放在这条空带里，宽度与组合钮对齐。
/// </summary>
public readonly record struct CraftingBatchRow(
    float X, float Y, float Width, float Height, float Step, int TextSize);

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
/// 合成台（融合器）的版面，**照 <c>UIMix_CreateMainControl</c>(0x856A0) 的控件树**，
/// 坐标已换算成内容块坐标（原版左面板的原点在内容块 x=10，见 SO_REVERSE §17.11）：
///
/// - 左面板 462×423（原版是这么高，不是 431；「组合」钮 360+62 正好贴到底边）；
/// - 菜单列表 (10,55) 442×343，五行、行高 = 字高 + 41；
/// - 配方列表 (39,90) 321 宽、行高 56（<c>UIMix_CreateRecipeGroupControl</c>）；
/// - 合成格 (213,62) 74×74，下面名称行与「等级／攻防」行；
/// - 材料组 (60,239) 380×74，四格步长 102；
/// - 「组合」钮 (139,360) 205×62（205×62 配 229×82 的图，绘制时左上角再让 12/9）；
/// - 右面板 (484,0) 395×431，网格 (34,27)、分类列 (389,12)。
/// </summary>
public static class CraftingLayouts
{
    /// <summary>
    /// 左栏外框与右栏外框。原版内部那个组的尺寸是 462×423，两个框本身都画 462/395 × 431
    /// ——423 与 431 差的 8 像素正好是框线厚度，「组合」钮 360+62=422 也就停在框线内侧。
    /// </summary>
    public static readonly UiRect LeftFrame = new(10f, 0f, 462f, 431f);

    public static readonly UiRect BagFrame = new(484f, 0f, 395f, 431f);

    /// <summary>
    /// 菜单列表：原版 442 宽、五行、行高 = 字高 + 41（`add.w r7,r0,#0x29`）。
    /// 这里按 20 号字取字高 20 → 行高 61，五行共 305，装在 343 高的组里，行间不留缝。
    /// </summary>
    public static readonly CraftingMenuList Menus =
        new(Area: new UiRect(20f, 55f, 442f, 343f), RowWidth: 442f, RowHeight: 61f, RowGap: 0f,
            TextSize: 20);

    /// <summary>
    /// 顶上那行 NPC 名。画在正文层、内容区正中（原版 `(512, 25)` 居中、28 号字）。
    /// </summary>
    public static readonly CraftingTierRow Tiers =
        new(X: 10f, Y: 8f, Width: 442f, Height: 40f, Stride: 0f,
            Name: new UiPoint(512f, 25f), NameSize: 28);

    /// <summary>
    /// 配方列表：`UIMix_CreateRecipeGroupControl` 把滚动区设在 (39,90)、321 宽，
    /// 高度 = 配方条数 × 56；这里给 4 行可见（224），余下的滚。
    /// </summary>
    public static readonly CraftingRecipeList Recipes =
        new(Area: new UiRect(49f, 90f, 321f, 224f), RowHeight: 56f, TextSize: 20);

    /// <summary>
    /// 目标格两侧的切换三角。原版 <c>UIMix_ButtonUpExe</c>（0x84F9C）与
    /// <c>UIMix_ButtonDownExe</c>（0x84FBC）只做「序号 +1 回绕 / −1 回绕」，也就是在
    /// 可当目标的道具之间切换，不用回背包点；按钮建在加工区左组 (102,62) 的 x=0 与 x=244，
    /// 各 51×58。图标是图集 15（<c>UI_003.png</c>）块 36 那枚金色 chevron，右按钮水平镜像。
    /// </summary>
    public static readonly UiRect TargetPrev = new(102f, 62f, 51f, 58f);

    public static readonly UiRect TargetNext = new(346f, 62f, 51f, 58f);

    /// <summary>切换三角的图标（导出表里登记在 `crafting/arrow-prev.png`）。</summary>
    public const string TargetArrowImage = "assets/ui/crafting/arrow-prev.png";

    /// <summary>合成格 (213,62) 74×74；名称行与数值行在它下面居中。</summary>
    public static readonly CraftingTarget Target = new(
        Slot: new UiRect(223f, 62f, 74f, 74f),
        Name: new UiPoint(260f, 147f),
        Power: new UiPoint(260f, 176f),
        TextWidth: 300f, NameSize: 22, PowerSize: 18);

    /// <summary>
    /// 材料组 (60,239) 380×74：四格 74，步长 102（3×102+74 = 380 正好铺满）；
    /// 数量写在格内下沿（组高就是格子高，没有多余的竖排空间）。
    /// </summary>
    public static readonly CraftingMaterialRow Materials =
        new(X: 70f, Y: 239f, Stride: 102f, SlotSize: 74f, Icon: new SlotInset(5f, 5f, 64f),
            Count: new UiPoint(37f, 52f), TextSize: 16);

    /// <summary>花费一行：合成免费，`costPerLevel` 全 0，这一行不会画。位置沿用原型。</summary>
    public static readonly CraftingCostRow Cost =
        new(X: 82f, Y: 306f, Stride: 103f, CoinWidth: 44f, CoinHeight: 40f,
            Digit: new UiPoint(44f, 6f), TextSize: 20);

    /// <summary>「组合」按钮：205×62，原版那张带花纹的专用按钮图是 229×82。</summary>
    public static readonly UiRect CraftButton = new(149f, 360f, 205f, 62f);

    /// <summary>
    /// 批量合成的「− ×N ＋」一行：卡在材料组（到 313）与组合钮（从 360）之间那条空带里，
    /// 左右两端与组合钮对齐。只对固定产出类（药水、宝石、传说装备）出现。
    /// </summary>
    public static readonly CraftingBatchRow Batch =
        new(X: 149f, Y: 318f, Width: 205f, Height: 34f, Step: 34f, TextSize: 18);

    /// <summary>原生提示横带。</summary>
    public static readonly NativeMessageLayout Message = new(
        Width: 1024f, Height: 640f, Center: 512f, TextWidth: 410f, TextSize: 24,
        BandExtra: 150f, EdgeOffset: 29f, EdgeWidth: 240f, EdgeHeight: 38f,
        ButtonWidth: 94f, ButtonHeight: 50f, ButtonFromBottom: 82f,
        // 原版 `center-47`（确认）、`center-194`（是）、`center+100`（否）。
        OkLeft: 47f, YesLeft: 194f, NoLeft: -100f, ButtonTextGap: 0f);
}
