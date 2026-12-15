using System;
using System.Collections.Generic;

namespace Inotia4.Domain.Ui;

public readonly record struct StatusHudPanelBox(
    float Width, float Height,
    float InsetLeft, float InsetTop, float InsetRight, float InsetBottom);

public readonly record struct StatusHudMemberPlacement(float X, float Y, float Scale)
{
    public UiRect Bounds(float width, float height) =>
        new(X, Y, width * Scale, height * Scale);
}

/// <summary>
/// 右上角其余成员头像的排布：第一位贴在当前操控者头像左边，第二位放在下面，
/// 之后每多一位都接着往下排并保持贴右。整块自动缩到不与右下角操作键重叠；
/// 有空位时最多缩到 80%。
/// </summary>
public static class StatusHudLayout
{
    public const float MaxMemberScale = 0.8f;

    public const float MinMemberScale = 0.2f;

    public const float PlayerGap = 10f;

    public const float MemberGap = 8f;

    public const float ObstacleMargin = 4f;

    /// <summary>
    /// 返回每个成员面板的屏幕坐标与缩放。成员头像按游戏布局从左到右、从上到下对应；
    /// 第一位在当前操控者左边，第二位在下面，第三位起继续往下贴右。
    /// </summary>
    public static IReadOnlyList<StatusHudMemberPlacement> ArrangeMembers(
        float viewportWidth, float viewportHeight, float hudScale,
        StatusHudPanelBox player, StatusHudPanelBox member,
        int count, IReadOnlyList<UiRect> obstacles)
    {
        if (count <= 0 || member.Width <= 0f || member.Height <= 0f || hudScale <= 0f) return [];

        var margin = ObstacleMargin * hudScale;
        var playerX = viewportWidth - (player.Width - player.InsetRight) * hudScale;
        var playerVisible = Visible(player, playerX, 0f, hudScale);

        (float X, float Y) Position(int index, float scale)
        {
            if (index == 0)
            {
                var visibleRight = playerVisible.X - MemberGap * hudScale;
                var x = visibleRight - (member.Width - member.InsetRight) * scale;
                var y = playerVisible.Y - member.InsetTop * scale;
                return (x, y);
            }

            var rightX = viewportWidth - (member.Width - member.InsetRight) * scale;
            var visibleTop = playerVisible.Y + playerVisible.Height + PlayerGap * hudScale
                + (index - 1) * (member.Height + MemberGap) * scale;
            return (rightX, visibleTop - member.InsetTop * scale);
        }

        bool Fits(float scale)
        {
            if (!float.IsFinite(scale) || scale <= 0f) return false;

            for (var index = 0; index < count; index++)
            {
                var (x, y) = Position(index, scale);
                var bounds = new UiRect(x, y, member.Width * scale, member.Height * scale);
                if (bounds.X < margin) return false;
                if (bounds.Y + bounds.Height > viewportHeight - margin) return false;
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
        for (var index = 0; index < count; index++)
        {
            var (x, y) = Position(index, chosen);
            result.Add(new StatusHudMemberPlacement(x, y, chosen));
        }

        return result;
    }

    private static UiRect Visible(StatusHudPanelBox box, float x, float y, float scale) =>
        new(x + box.InsetLeft * scale, y + box.InsetTop * scale,
            (box.Width - box.InsetLeft - box.InsetRight) * scale,
            (box.Height - box.InsetTop - box.InsetBottom) * scale);

    private static bool Overlaps(UiRect first, UiRect second, float margin) =>
        first.X < second.X + second.Width + margin &&
        first.X + first.Width > second.X - margin &&
        first.Y < second.Y + second.Height + margin &&
        first.Y + first.Height > second.Y - margin;
}
