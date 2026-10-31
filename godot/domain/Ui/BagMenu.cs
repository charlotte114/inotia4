using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Ui;

/// <summary>背包说明面板底部那一横排按钮要做的动作。</summary>
public enum BagActionKind
{
    /// <summary>从身上脱下。</summary>
    Unequip,

    /// <summary>穿到指定槽位。</summary>
    Equip,

    /// <summary>使用（消耗品／技能书／礼盒……）。</summary>
    Use,

    /// <summary>登记到快捷栏。</summary>
    Shortcut,

    /// <summary>取消已经登记的快捷键。</summary>
    ClearShortcut,

    /// <summary>丢弃。</summary>
    Discard,
}

/// <summary>一个动作：文案、种类、目标槽位、是否置灰。</summary>
public sealed record BagMenuAction(string Label, BagActionKind Kind, string? Slot = null, bool Disabled = false);

/// <summary>
/// 说明面板底部的动作菜单，逐条照搬 <c>src/ui/story-ui.ts</c> 的 <c>bagMenu</c>：
/// 穿着的只给「卸下」；背包里的先想空槽，再想唯一可穿槽，多个可穿槽就每个给一个「替换X」；
/// 然后是使用、快捷键、丢弃。这些「菜单里出现什么」的规矩不该由画面层各写一份。
/// </summary>
public static class BagMenu
{
    /// <summary>这些使用方式走独立操作面板，不出现在背包的「使用」菜单里。</summary>
    private static readonly HashSet<string> NonMenuUseKinds = ["enchant", "socket", "purify"];

    /// <summary>
    /// 生成动作表。<paramref name="wornSlot"/> 非空表示这是穿在身上的那件。
    /// <paramref name="slotName"/> 把槽位 id 换成中文名（「替换主手」）。
    /// </summary>
    public static List<BagMenuAction> Build(
        Bag bag,
        ItemInstance entry,
        string owner,
        string classId,
        int level,
        Func<string, string> slotName,
        bool shortcutAssigned = false,
        bool isPlayer = true)
    {
        var definition = bag.Catalog.Get(entry.ItemId);
        var actions = new List<BagMenuAction>();

        if (wornSlotOf(bag, entry, owner) is { } worn)
        {
            actions.Add(new BagMenuAction("卸下", BagActionKind.Unequip, worn));
            return actions;
        }

        var slots = bag.EquippableSlots(entry.Id, owner, classId, level);
        var empty = bag.EmptyEquipSlot(entry.Id, owner, classId, level);
        if (empty is not null)
            actions.Add(new BagMenuAction("装备", BagActionKind.Equip, empty));
        else if (slots.Count == 1)
            actions.Add(new BagMenuAction("装备", BagActionKind.Equip, slots[0]));
        else if (slots.Count > 1)
            foreach (var slot in slots)
                actions.Add(new BagMenuAction($"替换{slotName(slot)}", BagActionKind.Equip, slot));
        else
        {
            var fallback = bag.SlotsFor(entry.Id, classId).FirstOrDefault();
            if (fallback is not null)
                actions.Add(new BagMenuAction("装备", BagActionKind.Equip, fallback, Disabled: true));
        }

        if (definition.Use is { } use && !NonMenuUseKinds.Contains(use.Kind))
            actions.Add(new BagMenuAction(ItemUseRules.LabelOf(use.Kind), BagActionKind.Use,
                Disabled: UseProblem(bag, entry, isPlayer) is not null));

        // 快捷键：已配到任一组的这枚按钮改成「取消快捷键」。
        if (definition.Shortcut)
            actions.Add(shortcutAssigned
                ? new BagMenuAction("取消快捷键", BagActionKind.ClearShortcut)
                : new BagMenuAction("快捷键", BagActionKind.Shortcut));

        if (definition.Discardable)
            actions.Add(new BagMenuAction("丢弃", BagActionKind.Discard));

        return actions;
    }

    /// <summary>这件物品正穿在哪个槽位上；没穿就是 <c>null</c>。</summary>
    public static string? WornSlot(Bag bag, ItemInstance entry, string owner) => wornSlotOf(bag, entry, owner);

    private static string? wornSlotOf(Bag bag, ItemInstance entry, string owner)
    {
        foreach (var pair in bag.EquipmentFor(owner))
            if (pair.Value == entry.Id) return pair.Key;
        return null;
    }

    /// <summary>
    /// 使用限制。用途还没逆出来的物品不开使用菜单，免得点下去只是白丢一件；
    /// 主角专属的道具在别的成员身上置灰。
    /// </summary>
    public static string? UseProblem(Bag bag, ItemInstance entry, bool isPlayer = true)
    {
        var definition = bag.Catalog.Get(entry.ItemId);
        var unimplemented = ItemUseRules.UnimplementedItemUse(entry.ItemId, definition);
        if (unimplemented is not null) return unimplemented;

        var kind = definition.Use?.Kind;
        if (!isPlayer && (kind == "reset-skills" || kind == "learn" || entry.ItemId == ItemUseRules.SkillPointItem))
            return "该道具仅能用于主角";

        return null;
    }
}
