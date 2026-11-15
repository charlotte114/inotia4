using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Domain.Combat;

/// <summary>
/// 带碰撞盒的实体：脚点加上相对角色的矩形。位置与矩形一起才能算出两个实体之间的格距。
/// </summary>
public interface IPlacedRect
{
    Vec2 Position { get; }

    CollisionBox Bounds { get; }
}

/// <summary>
/// 矩形之间的格距。
/// 两轴间隙各自整除 8 后相加，重叠时为 0；返回值是格距，不是像素。
/// </summary>
public static class RectDistance
{
    /// <summary>一个格距对应的像素数。</summary>
    public const int PixelsPerDistanceUnit = 8;

    public static int Between(IPlacedRect a, IPlacedRect b)
    {
        var aLeft = a.Position.X + a.Bounds.X;
        var aTop = a.Position.Y + a.Bounds.Y;
        var bLeft = b.Position.X + b.Bounds.X;
        var bTop = b.Position.Y + b.Bounds.Y;

        var gapX = AxisGap(aLeft, aLeft + a.Bounds.Width, bLeft, bLeft + b.Bounds.Width);
        var gapY = AxisGap(aTop, aTop + a.Bounds.Height, bTop, bTop + b.Bounds.Height);

        return Floor(gapY / PixelsPerDistanceUnit) + Floor(gapX / PixelsPerDistanceUnit);
    }

    private static float AxisGap(float aMin, float aMax, float bMin, float bMax) =>
        MathF.Max(0f, MathF.Max(aMin - bMax, bMin - aMax));

    /// <summary>向负无穷取整：负数也往下舍，不会向零截断。</summary>
    private static int Floor(float value) => (int)MathF.Floor(value);
}
