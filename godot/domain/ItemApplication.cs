using System;
using System.Collections.Generic;

namespace InotiaStory.Domain;

/// <summary>
/// 装备加工被拒时的提示类别，对应参照原型 <c>domain/item-application.ts</c> 的 <c>ItemNotice</c>。
/// 界面按类别取本地化文本，不自己拼字符串。
/// </summary>
public enum ItemNotice
{
    EnchantDouble,
    EnchantRule,
    EnchantDurability,
    EnchantLevel,
    EnchantFirst,
    EnchantChaosDurability,
    EnchantMax,
    SocketIncompatible,
    SocketFull,
}

/// <summary>提示类别到玩家看的那句话。与原版 <c>ITEM_NOTICE_TEXT</c> 逐条对应。</summary>
public static class ItemNoticeText
{
    private static readonly Dictionary<ItemNotice, string> Texts = new()
    {
        [ItemNotice.EnchantDouble] = "强化+2成功！",
        [ItemNotice.EnchantRule] = "与一般的强化卷轴不同。",
        [ItemNotice.EnchantDurability] = "耐久度不足。",
        [ItemNotice.EnchantLevel] = "等级不符。",
        [ItemNotice.EnchantFirst] = "至少需要强化+1以上。",
        [ItemNotice.EnchantChaosDurability] = "混沌强化卷轴只有在耐久度为0的状态下才可以使用。",
        [ItemNotice.EnchantMax] = "强化已达到上限。",
        [ItemNotice.SocketIncompatible] = "该道具不适合。",
        [ItemNotice.SocketFull] = "宝石孔不足。",
    };

    public static string Of(ItemNotice notice) => Texts[notice];
}

/// <summary>
/// 装备加工失败。带上提示类别，界面据此显示原版那句提示，
/// 而不是拿异常消息当玩家文案。
/// </summary>
public sealed class ItemApplicationException : Exception
{
    public ItemApplicationException(ItemNotice notice) : base(ItemNoticeText.Of(notice))
    {
        Notice = notice;
    }

    public ItemNotice Notice { get; }
}
