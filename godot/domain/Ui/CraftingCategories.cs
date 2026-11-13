using System.Linq;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.Ui;

/// <summary>
/// 融合器顶部那排「合成种类」：药水 / 宝石 / 装备。每个种类下面挂几项**具体合成**，
/// 也就是 <c>fusion.json</c> 的菜单 id——药水合成、宝石强化、宝石孔生成、混沌合成、传说装备。
///
/// **这一层分组是界面结构，不是逆向结论**：原版只有那五个菜单项（文本 35290–35294），
/// 没有更上一层的分类；分组按「合成出来的东西是什么」分，药水归药水、宝石强化与宝石孔
/// 归宝石、混沌与传说装备归装备（它们都要拿一件装备当目标）。
/// </summary>
public static class CraftingCategories
{
    // 键不能和 fusion.json 的菜单 id 撞（菜单那边已经有 potion／gem），否则 --crafttab
    // 这种按名字分派的入口分不清是「种类」还是「菜单项」。
    public const string Potion = "potions";

    public const string Gem = "gems";

    public const string Equipment = "equipment";

    /// <summary>三个种类，顺序即顶部页签的排列。</summary>
    public static readonly (string Key, string Label, string[] Menus)[] All =
    [
        (Potion, "药水", [FusionCatalog.PotionMenu]),
        (Gem, "宝石", [FusionCatalog.GemMenu, FusionCatalog.SocketMenu]),
        (Equipment, "装备", [FusionCatalog.ChaosMenu, FusionCatalog.LegendaryMenu]),
    ];

    /// <summary>这个菜单项属于哪个种类；不认识的返回药水（内容形状由校验器管，这里只兜底）。</summary>
    public static string OfMenu(string menu) =>
        All.FirstOrDefault(category => category.Menus.Contains(menu)).Key ?? Potion;

    /// <summary>这个种类下挂的菜单 id。</summary>
    public static string[] MenusOf(string category) =>
        All.FirstOrDefault(entry => entry.Key == category).Menus ?? [FusionCatalog.PotionMenu];
}
