using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain;

namespace Inotia4.Ui;

internal static class SaveRowView
{
    /// <summary>
    /// 一行存档的读数、动作与「能不能删除」。
    /// 行内原本还有「改名」「删除」两枚文字按钮并排在右下角；改名按用户要求去掉了，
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

    public const string DeleteArt = "assets/ui/title-menu/cancel.png";

    /// <summary>贴图缺失时返回 null 而不是抛异常（缺图不该让整页失败）。</summary>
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

    public static ScrollContainer CreateList(float originX, Control parent, out Control rows)
    {
        var scroll = new ScrollContainer
        {
            Name = "Slots",
            Position = new Vector2(originX, SaveBoard.ListTop),
            Size = new Vector2(SaveBoard.PanelWidth, SaveBoard.ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        parent.AddChild(scroll);
        rows = new Control
        {
            CustomMinimumSize = new Vector2(SaveBoard.PanelWidth,
                (SaveGameStore.ManualSaveSlotCount - 1) * SaveBoard.RowStep + SaveBoard.FrameHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);
        return scroll;
    }

    public static void Draw(Func<string, Texture2D?> texture, string? framePath,
        float originX, float top, Row row, Control parent)
    {
        PanelGfx.Image(texture, framePath, originX, top,
            SaveBoard.FrameWidth, SaveBoard.FrameHeight, parent);
        var left = originX + SaveBoard.RowInset;
        var rowTop = top + SaveBoard.RowInset;

        if (row.Reading is SlotSummaryReading.Ok ok)
        {
            var summary = ok.Summary;
            // 立绘只给高度，宽度按原图比例：人物页立绘是竖幅的胸像。
            // 旧档引用的图没了也只是少一张画，不该让整页失败。
            var portraitPath = summary.Portrait;
            if (portraitPath is { Length: > 0 } && Safe(texture, portraitPath) is { } portrait)
            {
                var portraitWidth = portrait.GetHeight() > 0
                    ? SaveBoard.PortraitHeight * portrait.GetWidth() / portrait.GetHeight()
                    : 0f;
                PanelGfx.Image(texture, portraitPath, left + 20f, rowTop + 12f, portraitWidth,
                    SaveBoard.PortraitHeight, parent);
            }

            var x = left + 170f;
            var width = originX + SaveBoard.DeleteLeft - x - 8f;
            var savedAt = SaveBoard.FormatSavedAt(summary.SavedAt);
            var title = PanelGfx.Text(row.Title, x, rowTop + 16f, 22, SlotTextColor, parent);
            title.ClipText = true;
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            title.Size = new Vector2(width - (savedAt.Length > 0 ? 170f : 0f), 31f);
            if (savedAt.Length > 0)
            {
                var date = PanelGfx.Text(savedAt, x + width - 165f, rowTop + 20f, 17, SlotTimeTextColor, parent);
                date.HorizontalAlignment = HorizontalAlignment.Right;
                date.Size = new Vector2(165f, 26f);
            }
            PanelGfx.Fill(x, rowTop + 55f, width, 1f, new Color("#886c44"), parent);
            var map = PanelGfx.Text(summary.MapName, x, rowTop + 67f, 21, Colors.White, parent);
            map.ClipText = true;
            map.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            map.Size = new Vector2(width, 31f);
            PanelGfx.Text($"Lv. {summary.Level} · {summary.ClassName}", x, rowTop + 104f, 18,
                SlotTimeTextColor, parent);
        }
        else
        {
            var unreadable = row.Reading is SlotSummaryReading.Unreadable;
            var center = originX + SaveBoard.FrameWidth / 2f;
            var y = top + SaveBoard.FrameHeight / 2f;
            PanelGfx.CenteredAt(row.Title, center - 90f, y, 160f, 22, SlotTextColor, parent);
            PanelGfx.Fill(center - 4f, y - 13f, 1f, 26f, new Color("#886c44"), parent);
            PanelGfx.CenteredAt(unreadable ? "无法读取" : "尚未保存", center + 80f, y, 152f, 19,
                unreadable ? new Color("#ffa17d") : new Color("#ab9d86"), parent);
        }

        if (row.Action is not null)
        {
            var width = row.Delete is not null
                ? SaveBoard.DeleteLeft - SaveBoard.RowInset
                : SaveBoard.RowWidth;
            PanelGfx.Hit(left, rowTop, width, SaveBoard.RowHeight, row.Action, parent);
        }

        if (row.Delete is not { } delete) return;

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
