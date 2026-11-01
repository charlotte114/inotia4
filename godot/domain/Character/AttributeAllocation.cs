using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Combat;

namespace InotiaStory.Domain.Character;

/// <summary>
/// 五维的键名与次序，对应 <c>src/domain/character-stats.ts</c> 的 <c>PRIMARY_STATS</c>。
/// 属性行、加点、能力点余额都按这个次序走。
/// </summary>
public static class PrimaryStats
{
    public const string Strength = "strength";

    public const string Dexterity = "dexterity";

    public const string Vitality = "vitality";

    public const string Intelligence = "intelligence";

    public const string Mentality = "mentality";

    public static readonly string[] All = [Strength, Dexterity, Vitality, Intelligence, Mentality];

    public static bool IsPrimary(string stat) => Array.IndexOf(All, stat) >= 0;
}

/// <summary>五维的加减与按名字读写。原版这几个操作直接写对象字段，这里因为五维是只读记录，
/// 统一走这几个小工具。</summary>
public static class PrimaryAttributeMath
{
    public static PrimaryAttributes Zero() => new();

    public static int Get(PrimaryAttributes values, string stat) => values.Get(stat);

    /// <summary>在 <paramref name="values"/> 上把某一项改成 <paramref name="value"/>。</summary>
    public static PrimaryAttributes With(PrimaryAttributes values, string stat, int value) => stat switch
    {
        PrimaryStats.Strength => Copy(values, Strength: value),
        PrimaryStats.Dexterity => Copy(values, Dexterity: value),
        PrimaryStats.Vitality => Copy(values, Vitality: value),
        PrimaryStats.Intelligence => Copy(values, Intelligence: value),
        PrimaryStats.Mentality => Copy(values, Mentality: value),
        _ => throw new ArgumentException("属性操作无效"),
    };

    public static PrimaryAttributes Add(PrimaryAttributes left, PrimaryAttributes right) => new()
    {
        Strength = left.Strength + right.Strength,
        Dexterity = left.Dexterity + right.Dexterity,
        Vitality = left.Vitality + right.Vitality,
        Intelligence = left.Intelligence + right.Intelligence,
        Mentality = left.Mentality + right.Mentality,
    };

    public static int Total(PrimaryAttributes values) =>
        values.Strength + values.Dexterity + values.Vitality + values.Intelligence + values.Mentality;

    private static PrimaryAttributes Copy(PrimaryAttributes values, int? Strength = null, int? Dexterity = null,
        int? Vitality = null, int? Intelligence = null, int? Mentality = null) => new()
    {
        Strength = Strength ?? values.Strength,
        Dexterity = Dexterity ?? values.Dexterity,
        Vitality = Vitality ?? values.Vitality,
        Intelligence = Intelligence ?? values.Intelligence,
        Mentality = Mentality ?? values.Mentality,
    };
}

/// <summary>
/// 能力点的持有者：角色的当前五维、可用点数，以及「确认加点」「初始化」两个动作。
/// 原版这些成员在 <c>BattleCharacter</c> 上；Godot 侧角色卡还没整块搬，
/// 由 <see cref="PlayerAttributes"/> 先顶上这一半，界面只认这个接口。
/// </summary>
public interface IAllocationOwner
{
    /// <summary>还能分配的点数：(等级−1)×每级能力点 − 已分配的。</summary>
    int StatPoints { get; }

    /// <summary>当前五维；角色卡提供包含装备加成的面板值。</summary>
    PrimaryAttributes Attributes { get; }

    /// <summary>已经确认分配出去的五维（不含职业基础）。界面按它显示橙色的 +N。</summary>
    PrimaryAttributes Allocated { get; }

    /// <summary>把 <paramref name="delta"/> 加到已分配上；点数不够就抛错（原版同）。</summary>
    void CommitAllocation(PrimaryAttributes delta);

    /// <summary>初始化：清空全部已分配点数（原版免费返还）。</summary>
    void ResetAttributes();
}

/// <summary>
/// 一次加点会话。对应 <c>src/domain/attribute-allocation.ts</c>：
/// 只有这一轮新加的点能撤回，已确认的属于角色本身。
/// </summary>
public sealed class AttributeAllocation
{
    private readonly IAllocationOwner _hero;

    private Dictionary<string, int> _additions = Zero();

    public AttributeAllocation(IAllocationOwner hero) => _hero = hero;

    /// <summary>这一轮还没确认的增量。</summary>
    public PrimaryAttributes Pending => Build(_additions);

    public bool HasChanges => PrimaryStats.All.Any(stat => _additions[stat] > 0);

    /// <summary>可用点数 = 角色的剩余点数 − 这一轮已经点掉的。</summary>
    public int RemainingPoints => _hero.StatPoints - PrimaryStats.All.Sum(stat => _additions[stat]);

    /// <summary>预览用的五维：面板是派生数据，只能改副本，不能把本轮加点写回角色。</summary>
    public PrimaryAttributes Attributes => PrimaryAttributeMath.Add(_hero.Attributes, Pending);

    public int PendingOf(string stat) => _additions.GetValueOrDefault(stat);

    /// <summary>加减一点。<paramref name="delta"/> 只能是 +1／−1，上下限与原版同口径。</summary>
    public void Change(string stat, int delta)
    {
        if (!PrimaryStats.IsPrimary(stat) || delta is not (1 or -1))
            throw new ArgumentException("属性操作无效");
        if (delta == 1 && RemainingPoints < 1) throw new InvalidOperationException("没有可分配的能力点");
        if (delta == -1 && _additions[stat] < 1) throw new InvalidOperationException("该属性没有待确认的点数");

        _additions[stat] += delta;
    }

    /// <summary>确认：把增量写进角色。角色拒绝时把增量还原，界面好把错误原样显示。</summary>
    public void Commit()
    {
        var delta = _additions;
        _additions = Zero();
        try
        {
            _hero.CommitAllocation(Build(delta));
        }
        catch
        {
            _additions = delta;
            throw;
        }
    }

    public void Cancel() => _additions = Zero();

    private static Dictionary<string, int> Zero() =>
        PrimaryStats.All.ToDictionary(stat => stat, _ => 0);

    private static PrimaryAttributes Build(IReadOnlyDictionary<string, int> values) => new()
    {
        Strength = values.GetValueOrDefault(PrimaryStats.Strength),
        Dexterity = values.GetValueOrDefault(PrimaryStats.Dexterity),
        Vitality = values.GetValueOrDefault(PrimaryStats.Vitality),
        Intelligence = values.GetValueOrDefault(PrimaryStats.Intelligence),
        Mentality = values.GetValueOrDefault(PrimaryStats.Mentality),
    };
}
