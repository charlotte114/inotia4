namespace InotiaStory.Domain.World;

/// <summary>
/// 一步移动的求解：先试横轴、再试纵轴，被挡住的那一轴单独放弃。
/// 这样贴着墙斜走时会顺着墙滑，而不是整个停死。
///
/// 注意这里是「先横后纵」的固定顺序，不按输入方向加权。换顺序会让贴墙斜走
/// 在某些角落表现为卡顿，所以顺序是规则的一部分，不要随手改。
/// </summary>
public static class MovementSolver
{
    public const float DefaultFootRadius = 4f;

    /// <summary>
    /// 返回真正能走的那部分位移。调用方把结果加到自己身上即可。
    ///
    /// 分轴判定：一轴被挡时另一轴照常走，斜着贴墙会滑过去，而不是整体停住。
    /// <paramref name="body"/> 给了就按角色碰撞盒判定（原版 <c>canMove</c> + <c>collisionAt</c>）；
    /// 没给才退回 <paramref name="footRadius"/> 的地形判定。
    /// </summary>
    public static Vec2 Step(CollisionGrid grid, Vec2 position, Vec2 delta,
        float footRadius = DefaultFootRadius, Rect? body = null)
    {
        var movedX = 0f;
        var movedY = 0f;

        bool Free(float x, float y) => body is { } box
            ? grid.CanStandInRect(new Rect(x + box.X, y + box.Y, box.Width, box.Height))
            : grid.CanStandOnTerrain(x, y, footRadius);

        if (delta.X != 0f && Free(position.X + delta.X, position.Y))
            movedX = delta.X;

        if (delta.Y != 0f && Free(position.X + movedX, position.Y + delta.Y))
            movedY = delta.Y;

        return new Vec2(movedX, movedY);
    }

    /// <summary>
    /// 八方向输入归一化：只按方向键时速度不该比斜着按更快。
    /// </summary>
    public static Vec2 NormalizeAxis(Vec2 axis)
    {
        var lengthSquared = axis.X * axis.X + axis.Y * axis.Y;
        if (lengthSquared <= 1f) return axis;
        var length = MathF.Sqrt(lengthSquared);
        return new Vec2(axis.X / length, axis.Y / length);
    }
}
