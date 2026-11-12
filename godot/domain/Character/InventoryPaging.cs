using System;
using System.Collections.Generic;

namespace Inotia4.Domain.Character;

/// <summary>
/// 背包翻页（用户要求，原版没有这一套）。
///
/// 原版背包是一块可滚动的四列网格：格位一多就要靠拖动／滚轮去找，找特定一格代价高，
/// 也看不出「包里一共有几页」。这里把它切成固定页——每页 <see cref="PageSize"/> 格
/// （四列 × 三行，正好铺满 323 高的网格里能完整看见的那三行），
/// 网格下方那 74 像素正好放一排上一页／页码／下一页。
///
/// 为什么是三行不是四行：网格区域只有 323 高、格子步长 83，四行要 332 像素，
/// 第四行会被裁掉 9 像素；三行是 249，剩下的 74 刚好一格高，翻页条塞进去不压金额。
///
/// 分页只影响「显示哪一段格位」，不改袋位与格号：拖动落格、整理、堆叠都还落在原来的格上，
/// 所以翻页不会让界面与背包状态出现第二套坐标。
/// </summary>
public static class InventoryPaging
{
    /// <summary>每页列数（与原版网格一致）。</summary>
    public const int Columns = 4;

    /// <summary>每页行数：网格 323 高 ÷ 步长 83 只放得下三整行。</summary>
    public const int Rows = 3;

    public const int PageSize = Columns * Rows;

    /// <summary>总页数：至少一页（空背包也显示「1 / 1」）。</summary>
    public static int PageCount(int slotCount) =>
        Math.Max(1, (slotCount + PageSize - 1) / PageSize);

    /// <summary>把当前页号夹进合法范围（换分类、整理之后格数会变）。</summary>
    public static int ClampPage(int page, int slotCount) =>
        Math.Clamp(page, 0, PageCount(slotCount) - 1);

    /// <summary>当前页要画的格位区间 <c>[Start, End)</c>。</summary>
    public static (int Start, int End) Range(int page, int slotCount)
    {
        var start = ClampPage(page, slotCount) * PageSize;
        return (start, Math.Min(slotCount, start + PageSize));
    }

    /// <summary>当前页的格位（格号仍是全局格号，页内次序从 0 起排）。</summary>
    public static List<T> OnPage<T>(IReadOnlyList<T> slots, int page)
    {
        var (start, end) = Range(page, slots.Count);
        var page_ = new List<T>(end - start);
        for (var index = start; index < end; index += 1) page_.Add(slots[index]);
        return page_;
    }

    /// <summary>某一格落在第几页（拖动落格、选中之后把视角带过去用）。</summary>
    public static int PageOf(int cell) => Math.Max(0, cell) / PageSize;

    /// <summary>翻页文案：「第 2 / 5 页」。</summary>
    public static string Label(int page, int slotCount) =>
        $"第 {ClampPage(page, slotCount) + 1} / {PageCount(slotCount)} 页";

    /// <summary>网格里看得见的高度：每页行数 × 步长（落翻页条时用）。</summary>
    public static float GridHeight(float stride) => Rows * stride;
}
