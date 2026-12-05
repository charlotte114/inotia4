using System;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.Ui;

/// <summary>
/// 装备的粗评分：说明面板的标题配色已经把稀有度映射成四种颜色，
/// 一键出售沿用同一套口径——玩家里「颜色」就是品质，评分只做四档排序，
/// 不试图更细地区分同色装备的好坏。
/// </summary>
public static class ItemRating
{
    /// <summary>普通、优良（蓝）、高级（黄）、珍稀（紫）。商店品质表的稀有度口径。</summary>
    public const int MaxRating = 3;

    private static readonly string[] Names = ["普通", "优良", "高级", "珍稀"];

    /// <summary>
    /// 一件装备的评分：没有掷过数值的按定义默认档算，
    /// 珍稀以上的混沌装备按稀有度封顶（混沌本身另算钱，评分只看颜色）。
    /// 非装备返回 null——一键出售不限消耗品与材料。
    /// </summary>
    public static int? Of(ItemDefinition item, string itemId, ItemInstance entry, CharacterStatsCatalog stats)
    {
        if (item.Equipment is null) return null;

        var grade = entry.Numbers?.Grade ?? stats.Equipment.GetValueOrDefault(itemId)?.DefaultGrade
                    ?? EquipmentRoller.DefaultGrade;
        var rarity = grade >= 0 && grade < stats.Grades.Length ? stats.Grades[grade].Rarity : 0;
        return Math.Min(rarity, MaxRating);
    }

    /// <summary>稀有度到评分的折算，兜住 0–4 之外的意外值。</summary>
    public static int OfRarity(int rarity) => Math.Clamp(rarity, 0, MaxRating);

    public static string LabelOf(int rating) =>
        rating >= 0 && rating < Names.Length ? Names[rating] : Names[0];

    /// <summary>评分上限对应的最小稀有度：普通 0、优良 1、高级 2、珍稀 3（4 也按珍稀算）。</summary>
    public static int MinRarity(int rating) => Math.Clamp(rating, 0, MaxRating);
}
