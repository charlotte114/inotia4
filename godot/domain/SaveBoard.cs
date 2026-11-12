using System;
using System.Collections.Generic;

namespace Inotia4.Domain;

/// <summary>
/// 存档槽版面与行数据的纯逻辑，逐条照搬 <c>src/ui/phaser/save-board.ts</c>。
/// 原版 <c>Scene_Init_POPUP_SC_SAVESLOT @0x1eae4c</c> 的实测几何：
/// 面板 668×530 居中、三个槽按钮 634×150、行距 166、面板内缩 17；行框是 668×184 的图
/// （图组 88 项 0），画在槽按钮左上角 −17，所以 184 高的图里可见的框正好落在 150 高的
/// 按钮上，相邻两行不重叠。面板本身没有底图——界面的样子全来自三张行框图。
/// 这个类放域层是因为它不碰引擎：排序、标题与时间格式化都要能脱离 Godot 测试。
/// </summary>
public static class SaveBoard
{
    public const int PanelWidth = 668;

    public const int RowWidth = 634;

    public const int RowHeight = 150;

    public const int RowStep = 166;

    public const int RowInset = 17;

    public const int FrameWidth = 668;

    public const int FrameHeight = 184;

    /// <summary>
    /// 十一行（自动 1 + 手动 10）放不进一屏：自动存档固定画在标题下第一格，
    /// 手动槽从下一格开始放进滚动区。行高与行距保持原版，不缩放。
    /// </summary>
    public const int AutoTop = 56;

    public const int ListTop = AutoTop + RowStep;

    public const int ListHeight = 386;

    /// <summary>空槽上画的是原版「EMPTY」图（图组 88 项 3，173×68），不是文字。</summary>
    public const int EmptyWidth = 173;

    public const int EmptyHeight = 68;

    /// <summary>槽位里立绘的高度：原版槽位立绘约 196×138（<c>UI_TITLESLOT_01</c> 图组 88 的 5/6/7 项）。</summary>
    public const int PortraitHeight = 126;

    /// <summary>槽位文字颜色：原版 <c>UIMainMenu_DrawSaveSlotButtons</c> 先算 RGB(0xe6,0xd9,0xa0) 再画全部文字。</summary>
    public const string SlotTextHex = "#e6d9a0";

    public const string SlotTimeTextHex = "#b9ad86";

    /// <summary>
    /// 行右上角那枚「删除」叉：原版存档槽图集（图组 88）右上角那枚圆钮，实测 55×55，
    /// 连同投影裁成 57×57（`assets/ui/title-menu/cancel.png`，见
    /// `inotia4/tools/export_ui_sprites.py`）。它骑在行框右上角，距行框上边、右边各 10 像素。
    /// </summary>
    public const int DeleteSize = 57;

    public const int DeleteInset = 10;

    /// <summary>删除叉左缘相对行框左缘的位置。</summary>
    public const int DeleteLeft = PanelWidth - DeleteSize - DeleteInset;

    /// <summary>
    /// 手动槽的展示顺序：有存档的按写入时间倒序，最新的排在最前；空槽和损坏档
    /// 没有可比较的时间，排在已有存档之后并按槽号稳定排列。槽号本身不变，操作仍落在原槽。
    /// 照搬 <c>newestFirstSlots</c>：排序比较器会反复问同一个槽；每个槽只读一次，
    /// 避免一次排序做近 20 次 JSON.parse。
    /// </summary>
    public static int[] NewestFirstSlots(Func<int, SlotSummaryReading> read)
    {
        var readings = new Dictionary<int, SlotSummaryReading>();
        long SavedAt(int slot)
        {
            if (!readings.TryGetValue(slot, out var reading))
            {
                reading = read(slot);
                readings[slot] = reading;
            }
            return reading is SlotSummaryReading.Ok ok && ok.Summary.SavedAt is { } at ? at : -1;
        }

        var slots = new int[SaveGameStore.ManualSaveSlotCount];
        for (var slot = 0; slot < slots.Length; slot++) slots[slot] = slot;
        Array.Sort(slots, (left, right) =>
        {
            var byTime = SavedAt(right).CompareTo(SavedAt(left));
            return byTime != 0 ? byTime : left - right;
        });
        return slots;
    }

    /// <summary>行标题：自动槽固定「自动存档」，手动槽用自定义名字，没有就是「存档槽 N」。</summary>
    public static string RowTitle(SaveSlotRef reference, SlotSummaryReading reading)
    {
        var name = reading is SlotSummaryReading.Ok ok ? ok.Summary.Name : null;
        if (reference.IsAuto) return SaveGameStore.SaveSlotLabel(reference);
        return name ?? SaveGameStore.SaveSlotLabel(reference);
    }

    /// <summary>存档时间：<c>2026-10-19 21:04</c>。手工补零，不依赖区域设置。</summary>
    public static string FormatSavedAt(long? savedAt)
    {
        if (savedAt is not { } at) return string.Empty;
        // 原版存的是 epoch 毫秒，new Date(...) 走本地时区；这里同样转本地时间。
        var date = DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime;
        return $"{date.Year:0000}-{date.Month:00}-{date.Day:00} {date.Hour:00}:{date.Minute:00}";
    }

    /// <summary>面板左上角在当前画布里的位置。菜单画布 1024 宽 → 178（= 内容区 32 + 960 空间里的 146）。</summary>
    public static (float X, float Y) Origin(float width) => ((float)MathF.Round((width - PanelWidth) / 2f), AutoTop);
}
