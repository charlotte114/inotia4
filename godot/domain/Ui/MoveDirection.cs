using System;
using Inotia4.Domain.World;

namespace Inotia4.Domain.Ui;

/// <summary>
/// 方向输入的整形：把任意方向压到上下左右四个正方向。
///
/// 摇杆（<see cref="MoveControlStyle.Stick"/>）给的是自由 360°，四向移动要的是「只会走
/// 正方向」。压法就是十字键原来那套角度分区——`[−45°, 45°)` 向右、`[45°, 135°)` 向下、
/// `[−135°, −45°)` 向上、其余向左，45° 的边界归竖轴（和十字键保持一致，免得两档手感不同）。
/// 抽到领域层是为了能直接测：引擎层的摇杆只负责取原始方向。
/// </summary>
public static class MoveDirection
{
    /// <summary>压到最近的四个正方向之一；零向量原样返回。</summary>
    public static Vec2 Snap(Vec2 axis)
    {
        if (axis.X == 0f && axis.Y == 0f) return Vec2.Zero;

        var degrees = MathF.Atan2(axis.Y, axis.X) * 180f / MathF.PI;
        if (degrees >= -45f && degrees < 45f) return new Vec2(1f, 0f);
        if (degrees >= 45f && degrees < 135f) return new Vec2(0f, 1f);
        if (degrees >= -135f && degrees < -45f) return new Vec2(0f, -1f);
        return new Vec2(-1f, 0f);
    }

    /// <summary>这一档移动方式要不要压成四向（十字按键与四向移动都要，摇杆不要）。</summary>
    public static bool IsCardinal(MoveControlStyle style) =>
        style is MoveControlStyle.Dpad or MoveControlStyle.FourWay;
}
