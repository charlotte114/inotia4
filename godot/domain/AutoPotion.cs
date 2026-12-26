using Inotia4.Domain.Character;

namespace Inotia4.Domain;

/// <summary>只选普通的即时生命药水。实际用药、队伍效果和共享冷却统一由 RecoveryItems 处理。</summary>
public sealed class AutoPotion
{
    private Bag? _bag;
    private int _revision;
    private readonly List<(string Id, int Minimum)> _potions = [];

    public string? Choose(Bag bag, int health, int maxHealth, int thresholdPercent)
    {
        if (thresholdPercent is <= 0 or >= 100 || health <= 0 || health >= maxHealth ||
            health * 100L > maxHealth * (long)thresholdPercent) return null;

        // 只有低血量且背包发生变化时才读取物品快照。没药时也缓存空结果。
        if (_bag != bag || _revision != bag.Revision)
        {
            _potions.Clear();
            foreach (var entry in bag.Entries)
            {
                if (entry.Locked || entry.Quantity <= 0) continue;
                if (bag.Catalog.Items.GetValueOrDefault(entry.ItemId)?.Use is
                    {
                        Kind: ItemUseRules.RecoverHealth,
                        Recovery: { Mode: "amount", RestoresMana: false, MinHealth: > 0 } recovery
                    })
                    _potions.Add((entry.Id, recovery.MinHealth));
            }
            _potions.Sort(static (a, b) => a.Minimum.CompareTo(b.Minimum));
            _bag = bag;
            _revision = bag.Revision;
        }

        // 优先用能补足缺口的最小瓶，没有足够的药时选恢复量最高的一瓶。
        var missing = maxHealth - health;
        foreach (var (id, amount) in _potions)
            if (amount >= missing) return id;
        return _potions.Count == 0 ? null : _potions[^1].Id;
    }
}
