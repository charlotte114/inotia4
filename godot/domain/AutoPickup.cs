using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Domain;

/// <summary>走近拾取之外的辅助范围，只有装备受掉落品质限制。</summary>
public sealed class AutoPickup(int minimumRarity, ItemCatalog items, CharacterStatsCatalog stats, Func<Vec2, bool> canStand)
{
    public const int Radius = 72;
    public int MinimumRarity { get; } = minimumRarity;

    public bool Allows(GroundLootStore.GroundDrop drop, float x, float y)
    {
        var dx = drop.X - x;
        var dy = drop.Y - y;
        if (dx * dx + dy * dy > Radius * Radius) return false;
        if (MinimumRarity > 0 && drop.Reward is Drops.DropReward.ItemDrop item &&
            items.Items.GetValueOrDefault(item.Item)?.IsEquipment == true && Rarity(item) < MinimumRarity)
            return false;

        return Pathfinding.CanTraverse(new Vec2(x, y), new Vec2(drop.X, drop.Y), canStand);
    }

    private int Rarity(Drops.DropReward.ItemDrop item)
    {
        if (item.Roll is { } roll) return roll.Rarity;
        var grade = item.Instance?.Numbers?.Grade ?? stats.Equipment.GetValueOrDefault(item.Item)?.DefaultGrade
                    ?? EquipmentRoller.DefaultGrade;
        return grade >= 0 && grade < stats.Grades.Length ? stats.Grades[grade].Rarity : 0;
    }
}
