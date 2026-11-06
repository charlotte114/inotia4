namespace InotiaStory.Domain.World;

/// <summary>
/// 移动速度折算（原版 <c>world-combat.movementSpeed</c>）。
///
/// 原版一行写完：<c>Math.max(0, Math.trunc(baseSpeed * mult * attribute(id,'moveSpeed',1000) / 1000 * (water ? 0.5 : 1)))</c>。
/// 三个要点都不能省：乘数按「基准 × GM × 属性/1000」的顺序、水格减半乘在最后、
/// 只在末尾向零截断一次（中途取整会让 133.33 × 0.5 变成 66 而不是 66，但 ×0.5 后
/// 再乘 500/1000 的顺序不同会差 1）。
/// </summary>
public static class MovementSpeedRule
{
    /// <summary><c>moveSpeed</c> 属性缺省值：1000 表示不缩放。</summary>
    public const int NeutralMoveSpeed = 1000;

    public static float Apply(double baseSpeed, double gmMultiplier, int moveSpeedAttribute, bool inWater)
    {
        var speed = baseSpeed * gmMultiplier * moveSpeedAttribute / 1000.0;
        if (inWater) speed *= 0.5;
        return (float)Math.Max(0.0, Math.Truncate(speed));
    }
}
