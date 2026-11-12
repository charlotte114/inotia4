using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain;

namespace Inotia4.Ui;

/// <summary>
/// 一行存档的画法，逐条照搬 <c>src/ui/phaser/save-board.ts</c> 的 <c>drawSaveBoardRow</c>。
/// 原版标题页（menu-scene）与游戏内系统页（story-ui）共用这一个函数，这里同样只留一份：
/// 行框图由调用方给（标题页是 title-menu 的 slot.png，游戏内是 story-interface 的 save-slot），
/// 版面几何来自 <see cref="SaveBoard"/>。
/// </summary>
internal static class SaveRowView
{
    /// <summary>
    /// 一行存档的读数、动作与「能不能删除」。
    /// 原版行内原本还有「改名」「删除」两枚文字按钮并排在右下角；改名按用户要求去掉了，
    /// 删除改成右上角那枚叉（<see cref="DeleteArt"/>），所以这里只剩一个布尔。
    /// </summary>
    public sealed record Row(
        SlotSummaryReading Reading,
        Action? Action,
        string Title,
        bool Auto,
        Action? Delete = null);

    public static readonly Color SlotTextColor = new(SaveBoard.SlotTextHex);

    public static readonly Color SlotTimeTextColor = new(SaveBoard.SlotTimeTextHex);

    /// <summary>右上角那枚删除叉的图（原版存档槽图集 88 的右上角圆钮）。</summary>
    public const string DeleteArt = "assets/ui/title-menu/cancel.png";

    /// <summary>贴图缺失时返回 null 而不是抛异常（Phaser 的 textures.get 对缺图不炸，这里同口径）。</summary>
    private static Texture2D? Safe(Func<string, Texture2D?> texture, string path)
    {
        try
        {
            return texture(path);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>画一行存档。<paramref name="originX"/> 是行框左缘、<paramref name="top"/> 是行框顶；
    /// 画进滚动区时坐标相对容器。</summary>
    public static void Draw(Func<string, Texture2D?> texture, string? framePath, string? emptyPath,
        float originX, float top, Row row, Control parent)
    {
        PanelGfx.Image(texture, framePath, originX, top,
            SaveBoard.FrameWidth, SaveBoard.FrameHeight, parent);
        var left = originX + SaveBoard.RowInset;
        var bottom = top + SaveBoard.RowInset;

        if (row.Reading is SlotSummaryReading.Ok ok)
        {
            var summary = ok.Summary;
            // 立绘只给高度，宽度按原图比例：人物页立绘是竖幅的胸像。
            // 旧档引用的图没了也只是少一张画，不该让整页失败（原版 openSlots 的口径）。
            var portraitPath = summary.Portrait;
            if (portraitPath is { Length: > 0 } && Safe(texture, portraitPath) is { } portrait)
            {
                var width = portrait.GetHeight() > 0
                    ? SaveBoard.PortraitHeight * portrait.GetWidth() / portrait.GetHeight()
                    : 0f;
                PanelGfx.Image(texture, portraitPath, left + 20f, bottom + 12f, width,
                    SaveBoard.PortraitHeight, parent);
            }

            PanelGfx.Text(row.Title, left + 170f, bottom + 14f, 22, SlotTextColor, parent);
            PanelGfx.Text(summary.MapName, left + 170f, bottom + 48f, 20, SlotTextColor, parent);
            PanelGfx.Text($"LV.{summary.Level} · {summary.ClassName}", left + 170f, bottom + 78f, 18,
                SlotTextColor, parent);
            var savedAt = SaveBoard.FormatSavedAt(summary.SavedAt);
            if (savedAt.Length > 0)
                PanelGfx.Text(savedAt, left + 170f, bottom + 106f, 18, SlotTimeTextColor, parent);
        }
        else
        {
            PanelGfx.Image(texture, emptyPath,
                originX + (SaveBoard.PanelWidth - SaveBoard.EmptyWidth) / 2f,
                top + (SaveBoard.FrameHeight - SaveBoard.EmptyHeight) / 2f,
                SaveBoard.EmptyWidth, SaveBoard.EmptyHeight, parent);
            // 空槽由 EMPTY 图本身表示；只有自动槽还需要名字，手动槽不再重复写「存档槽 N」。
            if (row.Auto)
                PanelGfx.Text(row.Title, left + 170f, bottom + 58f, 22, SlotTextColor, parent);
        }

        if (row.Action is not null)
        {
            // 主命中区让开右上角那枚删除叉，两者不重叠。
            var width = row.Delete is not null
                ? SaveBoard.DeleteLeft - left
                : SaveBoard.RowWidth;
            PanelGfx.Hit(left, bottom, width, SaveBoard.RowHeight, row.Action, parent);
        }

        if (row.Delete is not { } delete) return;

        // 删除：原版存档槽图集右上角那枚 57×57 的叉，骑在行框右上角。
        var art = Safe(texture, DeleteArt);
        var deleteX = originX + SaveBoard.DeleteLeft;
        var deleteTop = top + SaveBoard.DeleteInset;
        if (art is not null)
            PanelGfx.Image(texture, DeleteArt, deleteX, deleteTop, SaveBoard.DeleteSize,
                SaveBoard.DeleteSize, parent);
        var hit = PanelGfx.Hit(deleteX, deleteTop, SaveBoard.DeleteSize, SaveBoard.DeleteSize, delete,
            parent);
        hit.TooltipText = $"删除{row.Title}";
    }
}
