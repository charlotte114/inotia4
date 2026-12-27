using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public static class MenuTabBar
{
    private static readonly Color ActiveText = new("#ffefb7");
    private static readonly Color TabText = new("#e5d5b9");

    public static void Draw(Control canvas, IReadOnlyDictionary<string, string> assets,
        Func<string, Texture2D?> texture, string currentPage, Action<string>? show)
    {
        Picture("menu-body", 12f, 156f, 1000f, 460f, canvas);
        for (var index = 0; index < MenuTabs.All.Length; index++)
        {
            var tab = MenuTabs.All[index];
            var x = MenuTabs.FirstX + index * MenuTabs.Stride;
            var page = tab.Page;

            var button = PanelGfx.Hit(x, MenuTabs.Y, MenuTabs.Width, MenuTabs.Height,
                () => show?.Invoke(page), canvas);

            button.Name = $"Tab_{page}";
            var current = page == currentPage;
            Picture(current ? "menu-selected" : "menu-tab", 0f, 0f, MenuTabs.Width, MenuTabs.Height, button);
            Picture(MenuTabs.AssetKey(page), 32f, 5f, 76f, 76f, button);
            var label = PanelGfx.CenteredAt(tab.Label, MenuTabs.Width / 2f, 94f, 86f, 21,
                current ? ActiveText : TabText, button);
            label.AddThemeColorOverride("font_outline_color", new Color("#10151e"));
            label.AddThemeConstantOverride("outline_size", 3);
            button.ButtonDown += () => button.Modulate = new Color(1.25f, 1.18f, 1.05f);
            button.ButtonUp += () => button.Modulate = Colors.White;
            button.MouseExited += () => button.Modulate = Colors.White;
        }

        void Picture(string key, float x, float y, float width, float height, Control parent)
        {
            var image = PanelGfx.Image(texture, assets.GetValueOrDefault(key), x, y, width, height, parent);
            if (image is not null) image.TextureFilter = CanvasItem.TextureFilterEnum.Linear;
        }
    }
}
