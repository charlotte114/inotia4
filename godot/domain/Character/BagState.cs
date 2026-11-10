using System.Collections.Generic;

namespace InotiaStory.Domain.Character;

/// <summary>
/// 一份背包状态的完整快照，对应参照原型 <c>BagState</c>。
/// 存档、检查点与一致性自检都读它；字段名与原版一致，方便将来逐字写进存档。
/// </summary>
public sealed class BagState
{
    public List<ItemInstance> Instances { get; set; } = [];

    /// <summary>五个袋各自的格位：下标是该袋自己的格位号，空格是 <c>null</c>。</summary>
    public Dictionary<string, List<string?>> Pouches { get; set; } = [];

    /// <summary>全部页面独立保存格位，与分类页面共享物品实例。</summary>
    public List<string?> AllCells { get; set; } = [];

    /// <summary>主角穿在身上的实例 id，按槽位索引。</summary>
    public Dictionary<string, string> Worn { get; set; } = [];

    /// <summary>伙伴的装备：角色 id → 槽位 → 实例 id。</summary>
    public List<BagOwnerEquipment> CompanionEquipment { get; set; } = [];

    public int Serial { get; set; }

    /// <summary>每个角色一份十二格快捷栏。</summary>
    public List<BagOwnerShortcuts> Shortcuts { get; set; } = [];

    public List<string> Recipes { get; set; } = [];
}

public sealed record BagOwnerEquipment(string Owner, Dictionary<string, string> Equipment);

public sealed record BagOwnerShortcuts(string Owner, List<ShortcutEntry?> Row);
