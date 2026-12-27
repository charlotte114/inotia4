using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public static class MenuTabBar
{
    private static readonly Color Gold = new("#f3deb0");

    public static void Draw(Control canvas, IReadOnlyDictionary<string, string> assets,
        Func<string, Texture2D?> texture, string currentPage, Action<string>? show)
    {
        for (var index = 0; index < MenuTabs.All.Length; index++)
        {
            var tab = MenuTabs.All[index];
            var x = MenuTabs.FirstX + index * MenuTabs.Stride;
            var page = tab.Page;

            var button = PanelGfx.Hit(x, MenuTabs.Y, MenuTabs.Width, MenuTabs.Height,
                () => show?.Invoke(page), canvas);

            button.Name = $"Tab_{page}";
            // 保留宽页签的点击范围，图标和文字一起压暗，点下再松开时恢复所在页的亮度。
            var center = MenuTabs.Width / 2f;
            const float diameter = 78f;
            var icon = PanelGfx.Image(texture, assets.GetValueOrDefault(MenuTabs.AssetKey(page)),
                center - diameter / 2f, 5f, diameter, diameter, button);
            if (icon is not null) icon.TextureFilter = CanvasItem.TextureFilterEnum.Linear;
            var label = PanelGfx.CenteredAt(tab.Label, center, 102f, 90f, 20, Gold, button);
            label.AddThemeColorOverride("font_outline_color", new Color("#100b07"));
            label.AddThemeConstantOverride("outline_size", 3);
            var resting = page == currentPage ? Colors.White : new Color(1, 1, 1, .65f);
            button.Modulate = resting;
            button.ButtonDown += () => button.Modulate = new Color(1.25f, 1.18f, 1.05f);
            button.ButtonUp += () => button.Modulate = resting;
            button.MouseExited += () => button.Modulate = resting;
        }
    }
}
