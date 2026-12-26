using Inotia4.Domain.Character;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.Ui;

/// <summary>
/// 筛选只改变可见的装备，不挪背包内的格位。拖放目标沿用全部页的实际格号。
/// 装备收藏使用实例已有的锁定标记，与丢弃、商店和存档共用同一份状态。
/// </summary>
public sealed record EquipmentFilter(string? Slot = null, int MinimumRating = 0,
    bool WearableOnly = false, bool FavoritesOnly = false)
{
    public List<InventorySlot<ItemInstance>> Select(Bag bag, CharacterStatsCatalog stats,
        string owner, string classId, int level)
    {
        var result = new List<InventorySlot<ItemInstance>>();
        var cells = bag.AllCells;
        for (var cell = 0; cell < cells.Count; cell++)
        {
            if (cells[cell] is not { } entry || FavoritesOnly && !entry.Locked) continue;
            var item = bag.Catalog.Get(entry.ItemId);
            if (item.Equipment is not { } equipment) continue;
            if (MinimumRating > 0 && ItemRating.Of(item, entry.ItemId, entry, stats) < MinimumRating) continue;
            if (Slot is not null && Slot != equipment.Slot && !bag.SlotsFor(entry.Id, classId).Contains(Slot))
                continue;
            if (WearableOnly)
            {
                var slots = bag.EquippableSlots(entry.Id, owner, classId, level);
                if (Slot is null ? slots.Count == 0 : !slots.Contains(Slot)) continue;
            }

            result.Add(InventorySlot<ItemInstance>.Item(entry, InventoryViewKind.All, cell));
        }
        return result;
    }
}
