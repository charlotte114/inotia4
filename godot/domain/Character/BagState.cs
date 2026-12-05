using System.Collections.Generic;

namespace Inotia4.Domain.Character;

public sealed class BagState
{
    public List<ItemInstance> Instances { get; set; } = [];

    public Dictionary<string, List<string?>> Pouches { get; set; } = [];

    public List<string?> AllCells { get; set; } = [];

    public Dictionary<string, string> Worn { get; set; } = [];

    public List<BagOwnerEquipment> CompanionEquipment { get; set; } = [];

    public int Serial { get; set; }

    public List<BagOwnerShortcuts> Shortcuts { get; set; } = [];

    public List<string> Recipes { get; set; } = [];

    /// <summary>锁定的物品实例 id 清单。锁定标记挂在实例上，格位与装备位不受影响。</summary>
    public List<string> Locked { get; set; } = [];
}

public sealed record BagOwnerEquipment(string Owner, Dictionary<string, string> Equipment);

public sealed record BagOwnerShortcuts(string Owner, List<ShortcutEntry?> Row);
