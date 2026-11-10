using System.Collections.Generic;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain;

/// <summary>
/// 物品用途的结算归属，对应参照原型 <c>domain/items.ts</c> 的 <c>USE_HANDLING</c>。
/// </summary>
public enum UseHandling
{
    /// <summary>由背包自己结算。</summary>
    Bag,

    /// <summary>入口在队伍或商店界面：回血、招募、复活、持续回复。</summary>
    Ui,

    /// <summary>用途还没逆出来，一律拒绝。</summary>
    Pending,
}

/// <summary>
/// 物品用途的静态规则：分类标签、由谁结算、哪些消耗品真的能用。
///
/// 这张表是「漏接一种 kind」的守门人：<see cref="Bag.Use"/> 的 <c>switch</c>
/// 末尾有兜底抛错，十六种用途必须在这里全数列出，否则对不上。
/// </summary>
public static class ItemUseRules
{
    public const string RecoverHealth = "recover-health";
    public const string Consume = "consume";
    public const string Enchant = "enchant";
    public const string Socket = "socket";
    public const string Purify = "purify";
    public const string Pack = "pack";
    public const string Box = "box";
    public const string Unseal = "unseal";
    public const string Learn = "learn";
    public const string Regenerate = "regenerate";
    public const string ResetSkills = "reset-skills";
    public const string Recruit = "recruit";
    public const string Merchant = "merchant";
    public const string Revive = "revive";
    public const string Recipe = "recipe";
    public const string Dungeon = "dungeon";

    /// <summary>十六种用途，次序与原版 <c>ITEM_USES</c> 一致。</summary>
    public static readonly string[] Kinds =
    [
        RecoverHealth, Consume, Enchant, Socket, Purify, Pack, Box, Unseal, Learn, Regenerate,
        ResetSkills, Recruit, Merchant, Revive, Recipe, Dungeon,
    ];

    /// <summary>界面上给每种用途的动词。</summary>
    private static readonly Dictionary<string, string> Labels = new()
    {
        [RecoverHealth] = "使用",
        [Consume] = "使用",
        [Enchant] = "强化",
        [Socket] = "镶嵌",
        [Purify] = "净化",
        [Pack] = "打开礼盒",
        [Box] = "打开宝箱",
        [Unseal] = "解除封印",
        [Learn] = "使用技能书",
        [Regenerate] = "使用",
        [ResetSkills] = "初始化技能",
        [Recruit] = "使用徽章",
        [Merchant] = "召唤神灯商人",
        [Revive] = "复活",
        [Recipe] = "打开合成套装",
        [Dungeon] = "使用符文",
    };

    private static readonly Dictionary<string, UseHandling> Handling = new()
    {
        [RecoverHealth] = UseHandling.Ui,
        // 与回血药水同一条队伍结算路径：都是对全队生效的消耗品。
        [Regenerate] = UseHandling.Ui,
        [Recruit] = UseHandling.Ui,
        [Revive] = UseHandling.Ui,
        // 消耗由背包完成，界面在它返回后接着开商店，所以不算界面层独有。
        [Merchant] = UseHandling.Bag,
        // 兜底 kind，另有一层物品级把关：只有 IMPLEMENTED_CONSUMABLES 里的能过。
        [Consume] = UseHandling.Bag,
        [Dungeon] = UseHandling.Pending,
        [Enchant] = UseHandling.Bag,
        [Socket] = UseHandling.Bag,
        [Purify] = UseHandling.Bag,
        [Pack] = UseHandling.Bag,
        [Box] = UseHandling.Bag,
        [Unseal] = UseHandling.Bag,
        [Recipe] = UseHandling.Bag,
        [Learn] = UseHandling.Bag,
        [ResetSkills] = UseHandling.Bag,
    };

    /// <summary>卓越灵药。唯一按物品 id 认领的可用消耗品：效果是「获得 1 个技能点」。</summary>
    public const string SkillPointItem = "supreme-elixir";

    /// <summary>真的实现了用途的 <c>consume</c> 物品；其余判为未实现。</summary>
    public static readonly string[] ImplementedConsumables = [SkillPointItem];

    /// <summary>用途还没逆出来的物品被拒时给玩家看的话。</summary>
    public const string UseNotImplemented = "此物品的用途尚未实现，暂不能使用";

    /// <summary>回血、招募、复活由队伍界面的专门入口结算，背包的直接使用不该受理。</summary>
    public const string UseInterfaceOnly = "此物品要在队伍或商店界面中使用";

    public static string LabelOf(string kind) => Labels.TryGetValue(kind, out var label) ? label : kind;

    public static UseHandling HandlingOf(string kind) =>
        Handling.TryGetValue(kind, out var handling) ? handling : UseHandling.Pending;

    /// <summary>
    /// 这件物品的用途还没实现？是就给出原因，不是返回 <c>null</c>。
    /// 「由界面层结算」不算在这一类里——回血、招募、复活是**能用**的，只是入口在队伍界面。
    /// </summary>
    public static string? UnimplementedItemUse(string itemId, ItemDefinition definition)
    {
        var use = definition.Use;
        if (use is null) return null;
        if (HandlingOf(use.Kind) == UseHandling.Pending) return UseNotImplemented;
        if (use.Kind == Consume && System.Array.IndexOf(ImplementedConsumables, itemId) < 0)
            return UseNotImplemented;
        return null;
    }
}
