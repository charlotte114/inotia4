using System;
using Godot;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 操作区计算用的视口（原版 <c>controlViewport</c>）：窗口尺寸加四周的安全区内缩。
///
/// 原版从 CSS 的 <c>env(safe-area-inset-*)</c> 取内缩（浏览器刘海屏）；Godot 侧用
/// <see cref="DisplayServer.GetDisplaySafeArea"/> 减去屏幕范围得到同一组数字。
/// 只有窗口铺满整块屏幕（全屏／移动端）时内缩才有意义——桌面窗口居中时，
/// 「屏幕到窗口的距离」不是安全区，按 0 处理（浏览器里同样是 0）。
/// </summary>
public static class ControlViewports
{
    public static ControlViewport Current(Control node)
    {
        var size = node.GetViewportRect().Size;
        var (left, right, top, bottom) = Insets();
        return new ControlViewport(size.X, size.Y, left, right, top, bottom);
    }

    /// <summary>安全区相对窗口的四边内缩；取不到或窗口没铺满屏幕时全 0。</summary>
    private static (float Left, float Right, float Top, float Bottom) Insets()
    {
        if (DisplayServer.GetName() == "headless") return (0f, 0f, 0f, 0f);

        var safe = DisplayServer.GetDisplaySafeArea();
        if (safe.Size.X <= 0 || safe.Size.Y <= 0) return (0f, 0f, 0f, 0f);

        var window = DisplayServer.WindowGetPosition();
        var size = DisplayServer.WindowGetSize();
        var screenIndex = DisplayServer.WindowGetCurrentScreen();
        var screen = DisplayServer.ScreenGetSize(screenIndex);

        // 窗口没铺满屏幕：刘海/圆角这类内缩无从谈起，与浏览器窗口模式一致按 0 算。
        if (size.X < screen.X - 2 || size.Y < screen.Y - 2) return (0f, 0f, 0f, 0f);

        var left = Math.Max(0, safe.Position.X - window.X);
        var top = Math.Max(0, safe.Position.Y - window.Y);
        var right = Math.Max(0, window.X + size.X - (safe.Position.X + safe.Size.X));
        var bottom = Math.Max(0, window.Y + size.Y - (safe.Position.Y + safe.Size.Y));
        return (left, right, top, bottom);
    }
}
