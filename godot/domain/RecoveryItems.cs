using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Combat;

namespace InotiaStory.Domain;

/// <summary>
/// 能被恢复药影响的一名队员（原版 <c>RecoveryMember</c>：读四个数值、写两个）。
/// 场景用它包住 <see cref="BattleCharacter"/>，规则层不认角色卡类型。
/// </summary>
public interface IRecoveryMember
{
    string Id { get; }

    int Health { get; }

    int MaxHealth { get; }

    int Mana { get; }

    int MaxMana { get; }

    void SetHealth(int value);

    void SetMana(int value);
}

/// <summary>
/// 用药时能压住或加成这次回复的现场条件（原版 <c>RecoveryModifiers</c>）。
/// </summary>
public readonly record struct RecoveryModifiers(
    bool Sleeping = false,
    bool PotionSickness = false,
    bool Weakened = false,
    bool RecoveryBonus = false,
    int CooldownReductionMs = 0);

/// <summary>
/// 一次用药的结论。原版是「<c>{used:false,reason}</c> 或 <c>{used:true,amount,healed,effects}</c>」的联合，
/// 这里合成一个记录：<see cref="Used"/> 为假时只有 <see cref="Reason"/> 有意义。
/// </summary>
public sealed record RecoveryResult(
    bool Used, string? Reason, int Amount, IReadOnlyList<string> Healed, IReadOnlyList<string> Effects)
{
    public static RecoveryResult Reject(string reason) => new(false, reason, 0, [], []);
}

/// <summary>
/// 持续回复的剩余时间与每脉冲加成（原版 <c>RegenerationState</c>）。
/// 数值来自物品自身的用时数据，加在既有的资源回复脉冲上。
/// </summary>
public sealed record RegenerationState(long RemainingMs, int HealthRecoveryPerPulse, int ManaRecoveryPerPulse);

/// <summary>存档快照，对应原版 <c>RecoveryItemsState</c>。</summary>
public sealed record RecoveryItemsState(
    long ElapsedMs, long NextTick, long DurationMs, RegenerationState? Regeneration);

/// <summary>
/// 恢复药与全队共用的一个时钟。对应原版 <c>src/domain/recovery-items.ts</c>：
/// 冷却按逻辑帧计（原版 <c>LOGIC_FRAME_MS</c> 60 毫秒），持续回复按毫秒倒计时。
/// </summary>
public sealed class RecoveryItems
{
    private const long LogicFrameMs = CombatClock.LogicFrameMs;

    /// <summary>原版用 <c>1 - Number.EPSILON</c> 夹随机数；C# 的 <c>double.Epsilon</c> 是次正规数，含义不同。</summary>
    private const double OneMinusEpsilon = 1 - 2.220446049250313080847e-16;

    private long _elapsedMs;
    private long _nextTick = -1;
    private long _durationMs = 9900;
    private RegenerationState? _regeneration;

    /// <summary>当前生效的持续回复；没有或已到时返回 null。资源回复读取它加每脉冲点数。</summary>
    public RegenerationState? ActiveRegeneration =>
        _regeneration is { RemainingMs: > 0 } regeneration ? regeneration : null;

    public RecoveryItemsState CaptureState() => new(_elapsedMs, _nextTick, _durationMs, _regeneration);

    public void RestoreState(RecoveryItemsState state)
    {
        _elapsedMs = state.ElapsedMs;
        _nextTick = state.NextTick;
        _durationMs = state.DurationMs;
        _regeneration = state.Regeneration;
    }

    /// <summary>只有真正在玩的时间会推进它（原版由 <c>session.advanceGameTime</c> 调）。</summary>
    public void Advance(long deltaMs)
    {
        if (deltaMs <= 0) return;
        _elapsedMs += deltaMs;
        if (_regeneration is { } regeneration)
            _regeneration = regeneration with { RemainingMs = Math.Max(0, regeneration.RemainingMs - deltaMs) };
    }

    private long Tick => _elapsedMs / LogicFrameMs;

    /// <summary>快捷栏要显示的冷却（原版 <c>recovery.cooldown</c>）。</summary>
    public (long RemainingMs, long DurationMs, bool Cooling) Cooldown() =>
        (Math.Max(0, (_nextTick - Tick) * LogicFrameMs), _durationMs, Tick <= _nextTick);

    /// <summary>
    /// 用一件恢复类物品（原版 <c>RecoveryItems.use</c>）。
    /// <paramref name="random"/> 只在区间式回复里抽一次，全队共用同一个数值。
    /// </summary>
    public RecoveryResult Use(
        Bag bag, string entryId, IReadOnlyList<IRecoveryMember> members, string userId,
        RecoveryModifiers modifiers = default, Func<double>? random = null)
    {
        random ??= Random.Shared.NextDouble;
        var entry = bag.Get(entryId);
        var use = entry is null ? null : bag.Catalog.Get(entry.ItemId).Use;
        var user = members.FirstOrDefault(member => member.Id == userId);
        var kind = use?.Kind ?? string.Empty;

        var usable = (kind == ItemUseRules.RecoverHealth && use?.Recovery is not null) ||
                     (kind == ItemUseRules.Regenerate && use?.Regenerate is not null);
        if (entry is null || !bag.Entries.Any(item => item.Id == entryId) || !usable ||
            user is null || user.Health <= 0)
            return RecoveryResult.Reject("unavailable");

        if (modifiers.Sleeping || modifiers.PotionSickness) return RecoveryResult.Reject("blocked");

        // 持续回复与一次性回复各有各的门槛：它没有共用冷却，靠自身时限与物品消耗约束。
        if (kind == ItemUseRules.Regenerate)
        {
            var regeneration = use!.Regenerate!;
            _regeneration = new RegenerationState(regeneration.DurationMs,
                regeneration.HealthRecoveryPerPulse, regeneration.ManaRecoveryPerPulse);
            bag.Take(entryId, 1);
            return new RecoveryResult(true, null, 0, [],
                members.Where(member => member.Health > 0).Select(member => member.Id).ToList());
        }

        if (Tick <= _nextTick) return RecoveryResult.Reject("cooldown");

        var recovery = use!.Recovery!;
        // amount：在区间内随机**一次**，全队同一数值。rate：各按自己的上限算，所以逐人计算。
        var rolled = recovery.Mode == "amount"
            ? recovery.MinHealth + (int)Math.Floor(
                Math.Max(0, Math.Min(OneMinusEpsilon, random())) *
                (recovery.MaxHealth - recovery.MinHealth + 1))
            : 0;

        int Scaled(int amount)
        {
            var value = amount;
            if (modifiers.Weakened) value = (int)Math.Floor(value / 2.0);
            if (modifiers.RecoveryBonus) value += (int)Math.Floor(value / 10.0);
            return value;
        }

        var healed = new List<string>();
        var effects = new List<string>();
        var changes = new List<(IRecoveryMember Member, int Health, int Mana, int ManaBefore)>();

        foreach (var member in members)
        {
            var health = member.Health;
            var maxHealth = member.MaxHealth;
            var mana = member.Mana;
            var maxMana = member.MaxMana;
            if (health <= 0) continue;

            var healthAmount = Scaled(recovery.Mode == "amount"
                ? rolled
                : (int)Math.Truncate(maxHealth * (double)recovery.RatePercent / 100));
            var manaAmount = recovery.RestoresMana
                ? Scaled(recovery.Mode == "amount"
                    ? rolled
                    : (int)Math.Truncate(maxMana * (double)recovery.RatePercent / 100))
                : 0;

            var nextHealth = Math.Min(maxHealth, health + healthAmount);
            var nextMana = manaAmount > 0 ? Math.Min(maxMana, mana + manaAmount) : mana;

            if ((healthAmount > 0 && nextHealth > health) || nextMana > mana)
            {
                healed.Add(member.Id);
                changes.Add((member, nextHealth, nextMana, mana));
            }

            // 队伍按槽位顺序处理；出现实际回复后，后续存活队员也播放恢复效果。
            if (healed.Count > 0) effects.Add(member.Id);
        }

        if (healed.Count == 0) return RecoveryResult.Reject("full-health");

        _durationMs = recovery.CooldownMs;
        _nextTick = Tick + Math.Max(0, recovery.CooldownMs - modifiers.CooldownReductionMs) / LogicFrameMs;
        bag.Take(entryId, 1);
        foreach (var change in changes)
        {
            change.Member.SetHealth(change.Health);
            if (change.Mana != change.ManaBefore) change.Member.SetMana(change.Mana);
        }

        // 报告的是实际生效的数值：弱点减半与佣兵团加成之后的那一个
        // （比例式回复逐人计算，没有单值可报）。
        return new RecoveryResult(true, null, recovery.Mode == "amount" ? Scaled(rolled) : 0, healed, effects);
    }
}
