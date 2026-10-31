using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 菜单顶部的六个页签（人物／背包／技能／队伍／任务／系统）。
/// 照 <c>src/ui/story-ui.ts</c> 的 <c>renderNow</c>：图在 <c>story-interface.json</c> 的 <c>assets</c>
/// （键 <c>tab-&lt;page&gt;</c>），当前页不透明、其余 0.65；点哪一格就切到那一页。
///
/// 这一条画在整块 1024×640 画布上（原版是 <c>this.surface</c>），
/// 而页内容是 960×431 的内容块（(32,172) 起），两者不重叠。
/// </summary>
public static class MenuTabBar
{
    private static readonly Color Gold = new("#f3deb0");

    /// <summary>
    /// 画这一排。<paramref name="assets"/> 是 <c>story-interface.json</c> 的 assets 表，
    /// <paramref name="show"/> 收到要切到的页名——原版 <c>show(page)</c>。
    /// </summary>
    public static void Draw(Control canvas, IReadOnlyDictionary<string, string> assets,
        Func<string, Texture2D?> texture, string currentPage, Action<string>? show)
    {
        for (var index = 0; index < MenuTabs.All.Length; index += 1)
        {
            var tab = MenuTabs.All[index];
            var x = MenuTabs.FirstX + index * MenuTabs.Stride;
            var page = tab.Page;

            var button = PanelGfx.Hit(x, MenuTabs.Y, MenuTabs.Width, MenuTabs.Height,
                () => show?.Invoke(page), canvas);

            PanelGfx.Image(texture, assets.GetValueOrDefault(MenuTabs.AssetKey(page)),
                MenuTabs.ImageX, MenuTabs.ImageY, MenuTabs.ImageSize, MenuTabs.ImageSize, button);

            PanelGfx.Centered(tab.Label, MenuTabs.LabelX - MenuTabs.LabelWidth / 2f, MenuTabs.LabelY,
                MenuTabs.LabelWidth, MenuTabs.LabelSize, Gold, button);

            // 原版按整枚按钮设透明度，图标与文案一起压暗。
            if (page != currentPage)
                button.Modulate = new Color(1f, 1f, 1f, MenuTabs.InactiveAlpha);
        }
    }
}
