namespace Inotia4.Domain.Ui;

/// <summary>
/// 精英怪的额外警示（用户要求）：精英怪与 Boss 要比普通怪更显眼，认出它有两个入口——
/// 头上那圈金色标记，以及屏幕顶部名条上「精英」两个字。
///
/// 判定只看掉落表里的 <c>threat</c>：内容里 550 只怪分成 normal 503 / elite 33 / boss 14，
/// 这一列就是原版给「这只怪值不值得小心」分档的地方（精英的稀有度 profile 与血量倍率都挂在它上面，
/// 见 <see cref="Domain.Drops.ThreatOf"/>）。所以警示口径与掉落口径同一个来源，不另立一套。
/// </summary>
public static class EliteWarning
{
    /// <summary>标记的贴图：原版没有专门的「精英」图标，这里用队伍领袖那枚金色菱形
    /// （<c>assets/ui/status/overhead-leader.png</c>，8×7）放大、染成金色当警示符。</summary>
    public const string MarkerAsset = "assets/ui/status/overhead-leader.png";

    /// <summary>标记画在头顶血条上方多少像素（血条 7 像素高，再留 5 像素空隙）。</summary>
    public const float MarkerGap = 12f;

    /// <summary>标记的显示尺寸（原图 8×7 放大到 18×16，世界像素）。</summary>
    public const float MarkerWidth = 18f;

    public const float MarkerHeight = 16f;

    /// <summary>标记颜色：金色，与精英掉落的高档色一致。</summary>
    public const string MarkerHex = "#ffcc55";

    /// <summary>名条上那两个字。</summary>
    public const string BadgeText = "精英";

    /// <summary>这只怪要不要警示：精英与 Boss 都要，普通怪不要。</summary>
    public static bool Warns(string? threat) =>
        threat is not (null or "" or Inotia4.Domain.Drops.ThreatNormal);

    /// <summary>名条上显示的名字：普通怪只报名字，精英／Boss 前面加「精英」。</summary>
    public static string BannerText(string name, string? threat) =>
        Warns(threat) ? $"{BadgeText}·{name}" : name;

    /// <summary>
    /// 标记相对脚点的落点（标记的中心点）。内容里的怪普遍没有 <c>headAnchor</c>
    /// （只有主角与伙伴有），所以按待机片段的帧高与脚点比例算头顶：帧顶 = −originY × frameHeight，
    /// 再把标记放到帧顶上方 <paramref name="gap"/> 处。片段缺失时退到固定高度。
    /// </summary>
    public static (float X, float Y) MarkerAnchor(Content.ActorDefinition actor, string facing = "south",
        float gap = 6f)
    {
        if (!actor.Clips.TryGetValue("idle-" + facing, out var clip) || clip.FrameHeight <= 0)
            return (0f, -MarkerHeight - gap);

        var top = -clip.OriginY * clip.FrameHeight;
        return (0f, top - gap - MarkerHeight / 2f);
    }
}
