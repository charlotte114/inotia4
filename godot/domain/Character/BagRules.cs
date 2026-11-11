using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.Character;

/// <summary>地面掉落要预先掷定的东西：开不开孔、中了哪一档。</summary>
public sealed record DropRoll(bool Sockets = true, EquipmentGradeSeed? Grade = null);

/// <summary>强化结算结果：新的等级、给玩家看的话，以及成功时的提示类别。</summary>
public sealed record EnchantOutcome(int Level, string Message, ItemNotice? Notice = null);

/// <summary>
/// 背包要向外借的规则。对应参照原型 <c>BagRules</c>：背包本身不懂面板、等级与强化卷轴，
/// 这些都由会话注入，背包只负责把物品挪来挪去。
///
/// 默认实现全部返回「没有意见」：<see cref="Initialize"/> 不掷数值、
/// <see cref="EquipProblem"/> 不拦等级、<see cref="Enchant"/> 为 <c>null</c>（按必定 +1 处理）。
/// </summary>
public abstract class BagRules
{
    /// <summary>新建实例时掷定数值。<paramref name="drop"/> 为空表示这是背包里新造的一件。</summary>
    public virtual void Initialize(ItemInstance entry, DropRoll? drop = null)
    {
    }

    /// <summary>人物等级不够时给出原因；<c>null</c> 表示可以穿。</summary>
    public virtual string? EquipProblem(ItemInstance entry) => null;

    /// <summary>装备加工的物品级限制（耐久、孔数、强化上限）。</summary>
    public virtual ItemNotice? TargetProblem(ItemInstance source, ItemInstance target) => null;

    /// <summary>应用的副作用（记强化规则、写宝石词条、技能书效果），返回替换后的提示语。</summary>
    public virtual string? ApplyUse(ItemInstance source, ItemInstance? target, string? skill) => null;

    /// <summary>
    /// 技能书进背包时随机附着一条可训练的技能。原版 <c>ITEMSYSTEM_CreateItem</c> 对技能书
    /// 一律走 <c>ITEMSYSTEM_MakeSkillBook</c>：在全部可训练技能里等概率挑一条，**不分职业**，
    /// 所以开出的书可能是别的职业的（用不了，只能卖掉）。返回 <c>null</c> 表示没有池。
    /// </summary>
    public virtual string? RollLearnSkill() => null;

    /// <summary>技能书的随机池：全部职业的可训练技能，等概率抽一条。</summary>
    public static string? RollLearnSkill(ItemCatalog items, Func<double> random)
    {
        var pool = items.ClassSkills.Values.SelectMany(skills => skills).Distinct().ToList();
        if (pool.Count == 0) return null;

        var value = random();
        if (!double.IsFinite(value) || value < 0 || value >= 1)
            throw new InvalidOperationException("随机结果无效");
        return pool[(int)Math.Floor(value * pool.Count)];
    }

    /// <summary>强化结算。返回 <c>null</c> 表示按必定 +1 处理。</summary>
    public virtual EnchantOutcome? Enchant(ItemInstance source, ItemInstance target, Func<double> random) => null;

    /// <summary>
    /// 物品用途的展示标签，按内容里的用途种类取。界面与背包共用一份，不各写一张表。
    /// </summary>
    public static string LabelOf(string kind) => ItemUseRules.LabelOf(kind);
}

/// <summary>
/// 真正接上内容的规则：装备数值按「职业 + 物品 + 实例编号」掷定，
/// 穿脱按人物等级判定。对应参照原型 <c>BattleCharacter</c> 里注入给背包的那一段。
///
/// 面板数值、技能书效果与强化卷轴规则还没搬，因此 <see cref="TargetProblem"/>、
/// <see cref="ApplyUse"/>、<see cref="Enchant"/> 保持默认——见 PORTING.md 的欠账清单。
/// </summary>
public sealed class EquipmentBagRules : BagRules
{
    private readonly CharacterStatsCatalog _stats;
    private readonly ItemCatalog _items;
    private readonly string _classId;
    private readonly Func<int> _level;
    private readonly Func<double> _bookRoll;

    public EquipmentBagRules(CharacterStatsCatalog stats, ItemCatalog items, string classId,
        Func<int>? level = null, Func<double>? bookRoll = null)
    {
        _stats = stats;
        _items = items;
        _classId = classId;
        _level = level ?? (() => 1);
        _bookRoll = bookRoll ?? Random.Shared.NextDouble;
    }

    /// <summary>
    /// 技能书开出来的技能：全部职业的可训练技能一起等概率抽。池的次序跟内容里
    /// <c>classSkills</c> 的键序走。
    /// </summary>
    public override string? RollLearnSkill() => RollLearnSkill(_items, _bookRoll);

    /// <summary>
    /// 掷数值。身份串与原版 <c>initializeItem</c> 一致：<c>battle:职业:物品:实例编号</c>，
    /// 所以同一件装备（同职业、同物品、同编号）永远同一组词条。
    /// </summary>
    public override void Initialize(ItemInstance entry, DropRoll? drop = null)
    {
        if (!_stats.Equipment.ContainsKey(entry.ItemId)) return;

        entry.Numbers = EquipmentRoller.Roll(
            _stats.GetEquipment(entry.ItemId),
            new SeededRandom($"battle:{_classId}:{entry.ItemId}:{entry.Id}"),
            drop?.Sockets ?? true,
            drop?.Grade);
    }

    public override string? EquipProblem(ItemInstance entry)
    {
        if (!_items.Items.TryGetValue(entry.ItemId, out var definition)) return null;

        var itemLevel = ChaosEquipment.EquipmentLevel(definition.Level, entry);
        var level = _level();
        return itemLevel > level ? $"需要等级 {itemLevel}，当前等级 {level}" : null;
    }
}
