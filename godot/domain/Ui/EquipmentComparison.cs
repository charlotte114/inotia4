using System.Globalization;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.Ui;

public sealed record EquipmentDifference(string Label, int Before, int After, bool Percent)
{
    public int Change => After - Before;

    public string Format(int value) => Percent
        ? (value / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + "%"
        : value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// 只比较即将替换的装备自身属性。用实际换装方案找出会卸下的所有物品，
/// 例如双手武器会同时替换主手和盾牌。比较不会修改物品、装备栏或背包顺序。
/// </summary>
public sealed record EquipmentComparison(IReadOnlyList<ItemInstance> Removed, IReadOnlyList<EquipmentDifference> Rows)
{
    public static EquipmentComparison For(Bag bag, CharacterStatsCatalog stats, ItemInstance candidate,
        string slot, string owner, string classId, int level)
    {
        var next = bag.PlanEquip(candidate.Id, slot, owner, classId, level);
        var removed = new List<ItemInstance>();
        foreach (var (position, id) in bag.EquipmentFor(owner))
            if (next.GetValueOrDefault(position) != id && bag.Get(id) is { } old) removed.Add(old);

        var before = Totals(stats, removed);
        var after = Totals(stats, [candidate]);
        var rows = new List<EquipmentDifference>();
        foreach (var key in before.Keys.Union(after.Keys))
        {
            var (label, percent) = key switch
            {
                "attack" => ("物理攻击", false),
                "magicAttack" => ("魔法攻击", false),
                "defense" => ("防御力", false),
                "sockets" => ("宝石孔", false),
                "magicAttackRate" => ("魔法攻击加成", true),
                _ => stats.Modifiers.TryGetValue(key, out var modifier)
                    ? (modifier.Label, modifier.Percent) : (key, false),
            };
            rows.Add(new EquipmentDifference(label, before.GetValueOrDefault(key), after.GetValueOrDefault(key), percent));
        }
        return new EquipmentComparison(removed, rows);
    }

    private static Dictionary<string, int> Totals(CharacterStatsCatalog stats, IEnumerable<ItemInstance> equipment)
    {
        var totals = new Dictionary<string, int>();
        void Add(string key, int value)
        {
            if (value != 0) totals[key] = totals.GetValueOrDefault(key) + value;
        }

        foreach (var entry in equipment)
        {
            if (stats.Equipment.TryGetValue(entry.ItemId, out var numbers))
            {
                var power = EquipmentPowerCalculator.Power(numbers, entry);
                Add("attack", power.Attack);
                Add("magicAttack", power.MagicAttack);
                Add("defense", power.Defense);
                Add("criticalRate", numbers.CriticalRate);
                Add("hitBonus", numbers.HitBonus);
                Add("shieldBlock", numbers.ShieldBlock);
                Add("magicAttackRate", numbers.MagicAttackRate);
            }
            if (entry.Numbers is not { } rolled) continue;
            Add("sockets", rolled.Sockets);
            foreach (var bonus in rolled.Modifiers) Add(bonus.Stat, bonus.Value);
            foreach (var bonus in rolled.GemModifiers) Add(bonus.Stat, bonus.Value);
        }
        return totals;
    }
}
