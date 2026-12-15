using System;
using System.Collections.Generic;

namespace Inotia4.Domain.Ui;

public readonly record struct StatusHudMemberPlacement(float X, float Y, float Scale)
{
    public UiRect Bounds(float width, float height) =>
        new(X, Y, width * Scale, height * Scale);
}

/// <summary>
/// 右上角其余成员头像的排布。竖排三人会一路压到右下角的技能键与换组键，
/// 所以改成两列小卡，整块贴右并自动缩到按键区上方；有空位时最多只缩到 80%。
/// </summary>
public static class StatusHudLayout
{
    public const int Columns = 2;

    public const float MaxMemberScale = 0.8f;

    public const float MinMemberScale = 0.2f;

    public const float PlayerGap = 10f;

    public const float MemberGap = 8f;

    public const float ObstacleMargin = 4f;

    /// <summary>
    /// 返回每个成员面板的屏幕坐标与缩放。成员从上往下、每行从右往左贴齐，
    /// 不足一行的最后一行也靠右，和上面的大面板保持同一条右边线。
    /// </summary>
    public static IReadOnlyList<StatusHudMemberPlacement> ArrangeMembers(
        float viewportWidth, float viewportHeight, float hudScale,
        float playerHeight, float memberWidth, float memberHeight, float memberInsetRight,
        int count, IReadOnlyList<UiRect> obstacles)
    {
        if (count <= 0 || memberWidth <= 0f || memberHeight <= 0f || hudScale <= 0f) return [];

        var columns = Math.Min(Columns, count);
        var rows = (count + columns - 1) / columns;
        var top = (playerHeight + PlayerGap) * hudScale;
        var margin = ObstacleMargin * hudScale;
        var anchorEdge = Math.Max(0f, memberWidth - memberInsetRight);

        bool Fits(float scale)
        {
            if (!float.IsFinite(scale) || scale <= 0f) return false;

            var rightEdge = viewportWidth - anchorEdge * scale;
            var rowHeight = memberHeight * scale;
            var gap = MemberGap * scale;
            var bottom = top + rows * rowHeight + (rows - 1) * gap;
            if (bottom > viewportHeight - margin) return false;

            for (var row = 0; row < rows; row++)
            {
                var rowCount = Math.Min(columns, count - row * columns);
                var left = rightEdge - (rowCount - 1) * (memberWidth * scale + gap);
                var y = top + row * (rowHeight + gap);
                var bounds = new UiRect(left, y, rowCount * memberWidth * scale + (rowCount - 1) * gap, rowHeight);
                if (bounds.X < margin) return false;
                foreach (var obstacle in obstacles)
                    if (Overlaps(bounds, obstacle, margin)) return false;
            }

            return true;
        }

        var maximum = hudScale * MaxMemberScale;
        var minimum = hudScale * MinMemberScale;
        var chosen = minimum;
        if (Fits(maximum))
        {
            chosen = maximum;
        }
        else if (Fits(minimum))
        {
            var low = minimum;
            var high = maximum;
            for (var step = 0; step < 24; step++)
            {
                var mid = (low + high) / 2f;
                if (Fits(mid)) low = mid;
                else high = mid;
            }
            chosen = low;
        }

        var result = new List<StatusHudMemberPlacement>(count);
        var right = viewportWidth - anchorEdge * chosen;
        for (var row = 0; row < rows; row++)
        {
            var rowCount = Math.Min(columns, count - row * columns);
            var firstColumn = columns - rowCount;
            for (var offset = 0; offset < rowCount; offset++)
            {
                var column = firstColumn + offset;
                var x = right - (columns - 1 - column) * (memberWidth + MemberGap) * chosen;
                var y = top + row * (memberHeight + MemberGap) * chosen;
                result.Add(new StatusHudMemberPlacement(x, y, chosen));
            }
        }

        return result;
    }

    private static bool Overlaps(UiRect first, UiRect second, float margin) =>
        first.X < second.X + second.Width + margin &&
        first.X + first.Width > second.X - margin &&
        first.Y < second.Y + second.Height + margin &&
        first.Y + first.Height > second.Y - margin;
}