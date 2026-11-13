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
/// 融合器的菜单列表：左栏一列**竖排整行**按钮，不是顶部横排页签。
/// 版面来自 <c>UIMix_CreateMainControl</c>（0x856A0）：先建一个 442×343 的滚动组
/// <c>UI_CreateGroupBaseControl(parent,10,0x37=55,0x1ba=442,0x157=343)</c>，再在里面
/// 逐个建 5 个 442 宽的行，行高是 <c>GRPX_GetFontHeight()+0x29</c>（字高 + 41）。
/// </summary>
public readonly record struct CraftingMenuList(
    UiRect Area, float RowWidth, float RowHeight, int TextSize);

/// <summary>
/// 菜单行的整行底：原版不是通用按钮皮，而是图集 19（<c>UI_007.png</c>）里那枚深色胶囊。
/// <c>UIMix_ButtonMenuListDraw</c>（0x84FDC）先 <c>IMGSYS_GetGroup(0x13)</c> 取图集、
/// 再 <c>IMGSYS_GetLoc(0x13, 3)</c> 取第 3 号块、<c>GRPX_DrawPart</c> 铺满整行，最后在
/// 行中央写字。图块矩形表的 case 分发还没解开，所以这里裁的是该图集里唯一的整行胶囊，
/// 实测包围盒 (87,192)-(373,262)，见 <c>inotia4/tools/export_ui_sprites.py</c>。
/// </summary>
public static class CraftingMenuRow
{
    public const string Image = "assets/ui/crafting/menu-row.png";

    /// <summary>两端保留的像素宽度：装饰括号 + 圆角，不参与横向拉伸。</summary>
    public const float Cap = 34f;
}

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
    /// 菜单页签与顶上的名字。
    ///
    /// **与原版对齐的部分**（`UIMix_CreateMainControl` @0x856A0、`ControlScroll_SetOption`
    /// @0x78E5C 与 `UIMix_ButtonMenuListDraw` @0x84FDC 的反汇编）：
    ///
    /// - 融合器菜单是**左栏一列竖排整行**，不是顶部横排页签。它建在 442×343 的滚动组里
    ///   （组位于内容块 (10, 55)），每行 442 宽、行高 = 字高 + 41，第一行从组的 0 起。
    ///   循环体里 `cmp r6,#0x14` 配 `adds r6,#4` —— **正好建 5 行**，对应文本池
    ///   35290–35294 那五条菜单（顺序即文本顺序：药水合成、宝石强化、宝石孔生成、
    ///   混沌合成、传说装备）。
    ///   `UIMix_ButtonMenuListDraw` 里每一行都是「整行底 + 居中文字」，文字色 0xE2CB9E，
    ///   选中行另铺一层半透明色（state 字节 +0x44 == 1 时 RGB(255,130,59)、alpha 30，
    ///   普通行 RGB(89,85,79)、alpha 20）。
    /// - `UIMix_StartMix` 按 `UIMix_GetType()` 分派到五类合成（0..4）。
    ///
    /// **仍是推的部分**：字高依赖引擎的字体度量（`GRPX_GetFontHeight(1)` 读的是运行时
    /// 填的数组，静态解不出来）。两条间接约束把行高夹在 61–69 之间：按本页 20 号字算是 61，
    /// 按「343 的组正好装下 5 行」算是 68.6。取 68——组高 343 除以 5 几乎是整数，
    /// 而 61 会让五行只占 305、底下空一截；68 下的胶囊比例也更接近原图集那一枚（70 高）。
    /// </summary>
    public static readonly CraftingMenuList Menus =
        new(Area: new UiRect(10f, 55f, 442f, 343f), RowWidth: 442f, RowHeight: 68f, TextSize: 20);

    /// <summary>
    /// 顶上那行 NPC 名。它画在正文层、内容区正中（原版 `(512, 25)` 居中、28 号字），
    /// 与左栏的菜单列表分开：名字在内容块上方，菜单列表在左栏里。
    /// </summary>
    public static readonly CraftingTierRow Tiers =
        new(X: 10f, Y: 8f, Width: 442f, Height: 40f, Stride: 0f,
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
