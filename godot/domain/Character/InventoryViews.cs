using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Character;

/// <summary>
/// 背包袋位：原版右侧那几个背包袋里的五个分类袋，对应参照原型 <c>INVENTORY_POUCHES</c>。
/// 每个袋各记自己的一套格位，物品之间可以留空位；武器与防具从装备里按左右手位置拆出来。
/// 次序即袋位次序。
/// </summary>
public enum InventoryPouch
{
    Weapon,
    Armor,
    Consumable,
    Material,
    Quest,
}

/// <summary>侧边六个页面各自保存排列，共享物品实例。</summary>
public enum InventoryViewKind
{
    All,
    Weapon,
    Armor,
    Consumable,
    Material,
    Quest,
}

/// <summary>
/// 背包分类的判定与摆放次序，逐条照搬参照原型 <c>domain/inventory.ts</c>。
/// 界面与背包事务都读这里，不各写一份分类规则。
/// </summary>
public static class InventoryViews
{
    /// <summary>袋位次序。拼接与整理都按它。</summary>
    public static readonly InventoryPouch[] Pouches =
        [InventoryPouch.Weapon, InventoryPouch.Armor, InventoryPouch.Consumable, InventoryPouch.Material, InventoryPouch.Quest];

    /// <summary>侧边六个页面，<c>all</c> 在前。</summary>
    public static readonly InventoryViewKind[] SideFilters =
    [
        InventoryViewKind.All, InventoryViewKind.Weapon, InventoryViewKind.Armor,
        InventoryViewKind.Consumable, InventoryViewKind.Material, InventoryViewKind.Quest,
    ];

    public const int Columns = 4;

    /// <summary>物品大类次序，对应原版 <c>ITEM_CATEGORIES</c>。整理时先按它排。</summary>
    public static readonly string[] Categories = ["equipment", "consumable", "material", "quest"];

    private static readonly Dictionary<InventoryViewKind, string> Labels = new()
    {
        [InventoryViewKind.All] = "全部",
        [InventoryViewKind.Weapon] = "武器",
        [InventoryViewKind.Armor] = "防具",
        [InventoryViewKind.Consumable] = "消耗",
        [InventoryViewKind.Material] = "材料",
        [InventoryViewKind.Quest] = "任务",
    };

    private static readonly CompareInfo NameComparer =
        CultureInfo.GetCultureInfo("zh-CN").CompareInfo;

    /// <summary>
    /// 数字感知的中文比较，对应原版 <c>Intl.Collator(&apos;zh-CN&apos;, {'{'}numeric:true{'}'})</c>：
    /// 文字段按 zh-CN 大小写不敏感比，数字段按数值比（「封印石2」在「封印石10」前面）。
    /// .NET 的 <c>CompareOptions</c> 没有数值排序开关，这里手工把名字拆成文字段与数字段交替比较。
    /// </summary>
    private static int CompareNames(string left, string right)
    {
        var leftIndex = 0;
        var rightIndex = 0;
        while (leftIndex < left.Length && rightIndex < right.Length)
        {
            var leftDigit = char.IsDigit(left[leftIndex]);
            var rightDigit = char.IsDigit(right[rightIndex]);
            if (leftDigit != rightDigit)
            {
                var byChar = NameComparer.Compare(left[leftIndex].ToString(), right[rightIndex].ToString(),
                    CompareOptions.IgnoreCase);
                return byChar != 0 ? byChar : leftDigit ? -1 : 1;
            }

            if (!leftDigit)
            {
                var leftEnd = leftIndex;
                while (leftEnd < left.Length && !char.IsDigit(left[leftEnd])) leftEnd++;
                var rightEnd = rightIndex;
                while (rightEnd < right.Length && !char.IsDigit(right[rightEnd])) rightEnd++;
                var byText = NameComparer.Compare(left[leftIndex..leftEnd], right[rightIndex..rightEnd],
                    CompareOptions.IgnoreCase);
                if (byText != 0) return byText;
                leftIndex = leftEnd;
                rightIndex = rightEnd;
            }
            else
            {
                long leftNumber = 0;
                while (leftIndex < left.Length && char.IsDigit(left[leftIndex]))
                    leftNumber = leftNumber * 10 + (left[leftIndex++] - '0');
                long rightNumber = 0;
                while (rightIndex < right.Length && char.IsDigit(right[rightIndex]))
                    rightNumber = rightNumber * 10 + (right[rightIndex++] - '0');
                if (leftNumber != rightNumber) return leftNumber < rightNumber ? -1 : 1;
            }
        }

        return leftIndex < left.Length ? 1 : rightIndex < right.Length ? -1 : 0;
    }

    public static string LabelOf(InventoryViewKind view) => Labels[view];

    /// <summary>主手与副手是武器，其余装备槽是防具。</summary>
    private static bool IsHandSlot(ItemDefinition item) =>
        item.Equipment?.Slot is "main-hand" or "off-hand";

    /// <summary>
    /// 原版 <c>matchesFilter</c>：按分类页筛物品。商店卖东西时用它把背包筛成一类
    /// （和背包页读袋位不同，这里按物品定义直接判，不看格位）。
    /// </summary>
    public static bool Matches(ItemDefinition? item, InventoryViewKind view)
    {
        if (view == InventoryViewKind.All) return true;
        if (item is null) return false;

        if (view is InventoryViewKind.Weapon or InventoryViewKind.Armor)
        {
            if (item.Category != "equipment") return false;
            return view == InventoryViewKind.Weapon ? IsHandSlot(item) : !IsHandSlot(item);
        }

        return item.Category == view switch
        {
            InventoryViewKind.Consumable => "consumable",
            InventoryViewKind.Material => "material",
            _ => "quest",
        };
    }

    /// <summary>
    /// 物品属于哪个袋。物品定义直接决定归属，实例不会换袋。
    /// 目录里查不到这件物品时归入任务袋——内容校验保证正式内容不会缺定义。
    /// </summary>
    public static InventoryPouch PouchFor(ItemDefinition? item)
    {
        if (item is null) return InventoryPouch.Quest;
        return item.Category switch
        {
            "equipment" => IsHandSlot(item) ? InventoryPouch.Weapon : InventoryPouch.Armor,
            "consumable" => InventoryPouch.Consumable,
            "material" => InventoryPouch.Material,
            _ => InventoryPouch.Quest,
        };
    }

    public static InventoryPouch PouchFor(ItemCatalog catalog, string itemId) =>
        PouchFor(catalog.Items.GetValueOrDefault(itemId));

    public static InventoryViewKind ViewOf(InventoryPouch pouch) => pouch switch
    {
        InventoryPouch.Weapon => InventoryViewKind.Weapon,
        InventoryPouch.Armor => InventoryViewKind.Armor,
        InventoryPouch.Consumable => InventoryViewKind.Consumable,
        InventoryPouch.Material => InventoryViewKind.Material,
        _ => InventoryViewKind.Quest,
    };

    /// <summary>这个袋用到第几格：袋尾的空格不算，否则一次远距离落格会把滚动区永久撑长。</summary>
    public static int UsedCells<T>(IReadOnlyList<T?> cells)
    {
        for (var index = cells.Count - 1; index >= 0; index -= 1)
            if (cells[index] is not null) return index + 1;
        return 0;
    }

    /// <summary>
    /// 每个页面直接读取自己的格位，保留内部空位，至少显示 16 格并在末尾留一行空格。
    /// 全部页面的格位独立于分类页面，分类交界处与其他位置使用相同的连续网格。
    /// </summary>
    public static (int SlotCount, List<InventorySlot<T>> Slots) Layout<T>(
        IReadOnlyList<T?> cells, InventoryViewKind view) where T : class
    {
        var slotCount = Math.Max(16, ((UsedCells(cells) + Columns - 1) / Columns + 1) * Columns);
        var slots = new List<InventorySlot<T>>(slotCount);
        for (var cell = 0; cell < slotCount; cell += 1)
        {
            var entry = cell < cells.Count ? cells[cell] : null;
            slots.Add(entry is null
                ? InventorySlot<T>.Empty(view, cell)
                : InventorySlot<T>.Item(entry, view, cell));
        }

        return (slotCount, slots);
    }

    /// <summary>
    /// 整理次序：先按大类，再按中文自然名称，最后按物品 id。
    /// 返回物品 id 列表即显示次序。
    /// </summary>
    public static List<string> Organized(
        IReadOnlyDictionary<string, int> counts, IReadOnlyDictionary<string, ItemDefinition> items)
    {
        var result = counts.Keys.ToList();
        result.Sort((left, right) =>
        {
            var a = items[left];
            var b = items[right];
            var category = Array.IndexOf(Categories, a.Category) - Array.IndexOf(Categories, b.Category);
            if (category != 0) return category;
            var byName = CompareNames(a.Name, b.Name);
            if (byName != 0) return byName;
            return string.CompareOrdinal(left, right);
        });
        return result;
    }
}

/// <summary>
/// 界面要画的一格：物品格或可接收拖动的空格，格号属于当前页面。
/// 与原版 <c>InventorySlot</c> 的两个变体一致。
/// </summary>
public sealed class InventorySlot<T> where T : class
{
    private InventorySlot(T? entry, InventoryViewKind view, int cell)
    {
        Entry = entry;
        View = view;
        Cell = cell;
    }

    public T? Entry { get; }

    public InventoryViewKind View { get; }

    public int Cell { get; }

    public bool IsItem => Entry is not null;

    public static InventorySlot<T> Item(T entry, InventoryViewKind view, int cell) => new(entry, view, cell);

    public static InventorySlot<T> Empty(InventoryViewKind view, int cell) => new(null, view, cell);
}
