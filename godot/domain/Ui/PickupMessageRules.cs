namespace InotiaStory.Domain.Ui;

/// <summary>
/// 拾取飘字的节奏与几何规则。对应 <c>src/rendering/pickup-messages.ts</c>：
/// 每次拾取在收集者头顶飘一行（物品名按稀有度着色，金币拆三档带图标），
/// 行与行错开 120ms、最多同时 32 条；原地停 1440ms 后用 960ms 上飘 16px，随后整条移除。
/// </summary>
public static class PickupMessageRules
{
    /// <summary>等待 + 在演的总条数上限（原版 <c>MESSAGE_LIMIT</c>）。</summary>
    public const int Limit = 32;

    /// <summary>相邻两条飘字错开的间隔（原版 <c>MESSAGE_SPACING_MS</c>）。</summary>
    public const int SpacingMs = 120;

    /// <summary>原地停留时长（原版 tween 的 <c>delay</c>）。</summary>
    public const int HoldMs = 1440;

    /// <summary>上飘时长（原版 tween 的 <c>duration</c>）。</summary>
    public const int LiftMs = 960;

    /// <summary>上飘总距离（原版 <c>lift:16</c>）。</summary>
    public const float Lift = 16f;

    /// <summary>行距：同一人同时飘几条时往下叠的间隔。</summary>
    public const float RowSpacing = 12f;

    /// <summary>相对「头顶锚点」的纵向基线（原版 <c>-37</c>）。</summary>
    public const float BaseOffsetY = -37f;

    /// <summary>文字起笔在锚点右侧的偏移（原版 <c>+20</c>）。</summary>
    public const float RightOffsetX = 20f;

    /// <summary>靠视野右缘时整条翻到锚点左侧的偏移（原版 <c>-99</c>）。</summary>
    public const float LeftOffsetX = -99f;

    /// <summary>距视野右缘不足这个像素就翻面（原版 <c>view.width-100</c>）。</summary>
    public const float EdgeMargin = 100f;

    /// <summary>飘字总寿命：停留 + 上飘。</summary>
    public static int TotalMs => HoldMs + LiftMs;

    /// <summary>
    /// 当前时刻的上飘量：停留期内是 0，上飘期内按已过时间线性走满 16px。
    /// 原版是 tween（<c>ease:'Linear'</c>），同一个意思。
    /// </summary>
    public static float LiftAt(int elapsedMs) =>
        elapsedMs <= HoldMs ? 0f : Math.Min(Lift, (elapsedMs - HoldMs) / (float)LiftMs * Lift);

    /// <summary>领取最低的空行：同一人的几条飘字从上往下排，谁走了谁补位。</summary>
    public static int RowFor(IEnumerable<int> occupiedRows)
    {
        var occupied = new HashSet<int>(occupiedRows);
        int row = 0;
        while (occupied.Contains(row)) row++;
        return row;
    }

    /// <summary>
    /// 横坐标：靠近视野右缘就把整条翻到锚点左侧，避免飘出画面外。
    /// </summary>
    public static float AnchorX(float x, float viewLeft, float viewWidth, float headX) =>
        x - viewLeft > viewWidth - EdgeMargin ? x - headX + LeftOffsetX : x + headX + RightOffsetX;

    /// <summary>纵坐标：头顶锚点 + 行距 − 基线 − 已上飘的量。</summary>
    public static float AnchorY(float y, float headY, int row, float lift) =>
        y + headY + row * RowSpacing + BaseOffsetY - lift;

    /// <summary>
    /// 稀有度 → 名字颜色（原版 <c>itemNameColor</c>）：0 号用控件基础色（返回 null），
    /// 1~4 号是绿／蓝／黄／紫，原版按低字节 RGB 存。
    /// </summary>
    public static string? ItemNameColor(int? rarity) => rarity switch
    {
        null or 0 => null,
        1 => "#4eff00",
        2 => "#00b4ff",
        3 => "#ffe600",
        4 => "#9c00ff",
        _ => null,
    };
}
