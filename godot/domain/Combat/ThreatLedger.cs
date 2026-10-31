using System;
using System.Collections.Generic;
using System.Linq;

namespace InotiaStory.Domain.Combat;

/// <summary>一条仇恨账目：谁记谁、多少分、最后一次接受新增是哪个逻辑帧。</summary>
public sealed class ThreatEntry
{
    public required string OwnerId { get; set; }

    public required string SourceId { get; set; }

    /// <summary>仇恨分数保留有符号整数，零值与负值等到共用脉冲时清理。</summary>
    public int Score { get; set; }

    /// <summary>最后一次接受新增仇恨的共用战斗逻辑帧。</summary>
    public long UpdatedTick { get; set; }

    public ThreatEntry Clone() => new() { OwnerId = OwnerId, SourceId = SourceId, Score = Score, UpdatedTick = UpdatedTick };
}

public sealed class ThreatLedgerState
{
    public List<ThreatEntry> Entries { get; init; } = [];
}

/// <summary>新增仇恨时的两道门：来源减率与嘲讽来源限制。</summary>
public sealed record ThreatAdditionRules(int? SourceReductionRate = null, string? AllowedSourceId = null);

/// <summary>
/// 仇恨账本（对应 <c>src/domain/combat-threat.ts</c>，整文件）。
///
/// 全部敌方角色共用的有序账本；世界负责关系、目标有效性和共用脉冲。
/// 分数与增量都按 32 位有符号整数运算（原版的 <c>Math.imul</c> 与 <c>| 0</c>），
/// 溢出回绕的处理也照搬，避免两边的分叉点不同。
/// </summary>
public sealed class ThreatLedger
{
    /// <summary>全局账本容量：3 人上阵加各自召唤物时，单敌最多约 6 条存在仇恨；256 留出伤害来源的余量。</summary>
    public const int Capacity = 256;

    /// <summary>超过这个矩形距离，伤害和治疗仇恨按远程权重折算。</summary>
    private const int RemoteThreatRangeUnits = 30;

    /// <summary>远程伤害仇恨按 80% 计，近身保持 100%。</summary>
    private const int RemoteDamageThreatPercent = 80;

    private const int NearbyDamageThreatPercent = 100;

    /// <summary>治疗仇恨权重：逐单位治疗量先乘权重，再除以一百万。</summary>
    private const int RemoteHealingThreatWeight = 15;

    private const int NearbyHealingThreatWeight = 20;

    private const int HealingThreatDivisor = 1_000_000;

    /// <summary>状态仇恨：施法者等级 × 200，再除以十万。</summary>
    private const int StateThreatPerLevel = 200;

    private const int StateThreatDivisor = 100_000;

    /// <summary>新目标要超过当前目标 110% 才切换，避免分数接近时反复改目标。</summary>
    private const int ThreatSwitchPercent = 110;

    /// <summary>嘲讽把同阵营竞争者压到施法者分数的 80%。</summary>
    private const int TauntRivalCeilingPercent = 80;

    /// <summary>超出视距后，每次资源脉冲先减半，再扣固定值。</summary>
    private const int DecayFlatPenalty = 10;

    private readonly List<ThreatEntry> _records = [];

    /// <summary>统一新增入口的减率；负增量同样修正，不把结果夹到零。</summary>
    public static int ReduceThreat(int amount, int reductionRate = 0)
    {
        Integer(amount, "仇恨增量");
        Integer(reductionRate, "仇恨减率");

        return reductionRate > 0 ? unchecked(amount - Divide(Imul(amount, reductionRate), 1000)) : amount;
    }

    /// <summary>传入实际 AddDamage 的伤害，包含过量伤害；矩形距离不含近身的两个单位。</summary>
    public static int CalculateDamageThreat(int damage, int rectangleDistanceUnits, int generationRate = 1000)
    {
        Integer(damage, "伤害");
        Distance(rectangleDistanceUnits);
        var rate = GenerationRate(generationRate);

        if (damage < 1) return 0;

        var percent = rectangleDistanceUnits > RemoteThreatRangeUnits
            ? RemoteDamageThreatPercent
            : NearbyDamageThreatPercent;
        var adjusted = Divide(Imul(damage, percent), 100);
        return Divide(Imul(adjusted, rate), 1000);
    }

    /// <summary>只用于动作治疗的实际 HP 变化；宿主先筛当前锁定被治疗者的敌人。</summary>
    public static int CalculateHealingThreat(int actualHealing, int rectangleDistanceUnits, int generationRate = 1000)
    {
        Integer(actualHealing, "实际治疗量");
        Distance(rectangleDistanceUnits);

        var weight = rectangleDistanceUnits > RemoteThreatRangeUnits
            ? RemoteHealingThreatWeight
            : NearbyHealingThreatWeight;

        return Divide(Imul(Imul(actualHealing, weight), GenerationRate(generationRate)), HealingThreatDivisor);
    }

    /// <summary>宿主仅在直接动作状态成功且双方敌对时调用；Buff 状态与嘲讽不走此入口。</summary>
    public static int CalculateStateThreat(int casterLevel, int generationRate = 1000)
    {
        var level = Integer(casterLevel, "施法者等级");
        if (level < 0) throw new InvalidOperationException("施法者等级必须非负");

        return Divide(Imul(Imul(level, StateThreatPerLevel), GenerationRate(generationRate)), StateThreatDivisor);
    }

    public bool Add(string ownerId, string sourceId, int amount, long tick, ThreatAdditionRules? rules = null)
    {
        ActorId(ownerId);
        ActorId(sourceId);
        Integer(amount, "仇恨增量");
        LogicTick(tick);

        rules ??= new ThreatAdditionRules();
        if (rules.AllowedSourceId is not null && rules.AllowedSourceId != sourceId) return false;

        var increment = ReduceThreat(amount, rules.SourceReductionRate ?? 0);
        var entry = EnsureEntry(ownerId, sourceId, tick);
        entry.Score = unchecked(entry.Score + increment);
        entry.UpdatedTick = tick;
        return true;
    }

    /// <summary>该 owner 下满足条件的最高分；没有条目时返回 <c>null</c>。</summary>
    public int? Highest(string ownerId, Func<string, bool> isEligible)
    {
        int? maximum = null;
        foreach (var entry in _records)
            if (entry.OwnerId == ownerId && isEligible(entry.SourceId) && (maximum is null || entry.Score > maximum))
                maximum = entry.Score;

        return maximum;
    }

    /// <summary>
    /// 只升不降地把 (owner, source) 抬到 <paramref name="floor"/>，用于召唤物登场确定性地抢仇恨。
    /// 不经过生成减率；来源门由调用方先判定。分数已不低于 floor 时不刷新 <see cref="ThreatEntry.UpdatedTick"/>。
    /// </summary>
    public bool RaiseTo(string ownerId, string sourceId, int floor, long tick)
    {
        ActorId(ownerId);
        ActorId(sourceId);
        Integer(floor, "仇恨下限");
        LogicTick(tick);
        if (floor < 0) throw new InvalidOperationException("仇恨下限必须非负");

        var entry = _records.FirstOrDefault(record => record.OwnerId == ownerId && record.SourceId == sourceId);
        if (entry is not null && entry.Score >= floor) return false;

        entry ??= EnsureEntry(ownerId, sourceId, tick);
        entry.Score = floor;
        entry.UpdatedTick = tick;
        return true;
    }

    public int? Score(string ownerId, string sourceId) =>
        _records.FirstOrDefault(entry => entry.OwnerId == ownerId && entry.SourceId == sourceId)?.Score;

    public IReadOnlyList<ThreatEntry> Entries(string? ownerId = null) =>
        _records.Where(entry => ownerId is null || entry.OwnerId == ownerId).Select(entry => entry.Clone()).ToList();

    public void ClearOwner(string ownerId) => RemoveWhere(entry => entry.OwnerId == ownerId);

    public void RemoveActor(string id) => RemoveWhere(entry => entry.OwnerId == id || entry.SourceId == id);

    public void Clear() => _records.Clear();

    /// <summary>在每次资源恢复后调用一次；越距判断使用角色矩形距离与自身视距。</summary>
    public void Decay(Func<string, string, bool> isBeyondSight)
    {
        for (var index = 0; index < _records.Count;)
        {
            var entry = _records[index];
            if (isBeyondSight(entry.OwnerId, entry.SourceId)) entry.Score = (entry.Score >> 1) - DecayFlatPenalty;

            if (entry.Score < 1) RemoveAt(index);
            else index += 1;
        }
    }

    /// <summary>最大值候选由宿主筛 active、敌对及隐身；当前目标失效由宿主先清理。</summary>
    public string? Select(string ownerId, string? currentSourceId, Func<string, bool> isEligible)
    {
        ThreatEntry? maximum = null;
        foreach (var entry in _records)
        {
            if (entry.OwnerId != ownerId || !isEligible(entry.SourceId)) continue;
            if (maximum is null || entry.Score > maximum.Score) maximum = entry;
        }

        if (maximum is null) return currentSourceId;

        var current = currentSourceId is null ? null : Score(ownerId, currentSourceId);
        if (current is not null && maximum.Score < Divide(Imul(current.Value, ThreatSwitchPercent), 100))
            return currentSourceId;

        return maximum.SourceId;
    }

    /// <summary>嘲讽先压低竞争者，再由宿主尝试状态；这一步不走新增减率或更新时间。</summary>
    public bool ClampCompetitors(string ownerId, string casterId, Func<string, bool> isSameCasterFaction)
    {
        var casterScore = Score(ownerId, casterId);
        if (casterScore is null) return false;

        var ceiling = Divide(Imul(casterScore.Value, TauntRivalCeilingPercent), 100);
        foreach (var entry in _records)
        {
            if (entry.OwnerId != ownerId || entry.SourceId == casterId) continue;
            if (entry.Score > ceiling && isSameCasterFaction(entry.SourceId)) entry.Score = ceiling;
        }

        return true;
    }

    public ThreatLedgerState CaptureState() =>
        new() { Entries = _records.Select(entry => entry.Clone()).ToList() };

    public void RestoreState(ThreatLedgerState state)
    {
        if (state.Entries.Count > Capacity) throw new InvalidOperationException("仇恨快照超过全局容量");

        var restored = new List<ThreatEntry>();
        foreach (var entry in state.Entries)
        {
            ActorId(entry.OwnerId);
            ActorId(entry.SourceId);
            Integer(entry.Score, "仇恨分数");
            LogicTick(entry.UpdatedTick);

            if (restored.Any(previous => previous.OwnerId == entry.OwnerId && previous.SourceId == entry.SourceId))
                throw new InvalidOperationException("仇恨快照包含重复来源");

            restored.Add(new ThreatEntry
            {
                OwnerId = entry.OwnerId,
                SourceId = entry.SourceId,
                Score = entry.Score,
                UpdatedTick = entry.UpdatedTick,
            });
        }

        _records.Clear();
        _records.AddRange(restored);
    }

    private ThreatEntry EnsureEntry(string ownerId, string sourceId, long tick)
    {
        var existing = _records.FirstOrDefault(record => record.OwnerId == ownerId && record.SourceId == sourceId);
        if (existing is not null) return existing;

        if (_records.Count == Capacity)
        {
            var oldest = 0;
            for (var index = 1; index < _records.Count; index += 1)
                if (_records[index].UpdatedTick < _records[oldest].UpdatedTick) oldest = index;

            RemoveAt(oldest);
        }

        var entry = new ThreatEntry { OwnerId = ownerId, SourceId = sourceId, Score = 0, UpdatedTick = tick };
        _records.Add(entry);
        return entry;
    }

    private void RemoveWhere(Func<ThreatEntry, bool> predicate)
    {
        for (var index = 0; index < _records.Count;)
        {
            if (predicate(_records[index])) RemoveAt(index);
            else index += 1;
        }
    }

    /// <summary>与末位交换后弹出，保持原版 O(1) 删除的次序语义（次序本身不参与任何判定）。</summary>
    private void RemoveAt(int index)
    {
        var last = _records[^1];
        _records.RemoveAt(_records.Count - 1);
        if (index < _records.Count) _records[index] = last;
    }

    /// <summary>
    /// 原版对每笔金额都要求 32 位有符号整数（JS 只有 double，必须自己拦）。
    /// C# 的 <see cref="int"/> 本身就是这个范围，所以这里只保留调用点，让算式读起来与原版一致。
    /// </summary>
    private static int Integer(int value, string name)
    {
        _ = name;
        return value;
    }

    private static int Distance(int value)
    {
        if (Integer(value, "矩形距离") < 0) throw new InvalidOperationException("矩形距离必须非负");
        return value;
    }

    private static void ActorId(string value)
    {
        if (string.IsNullOrEmpty(value)) throw new InvalidOperationException("仇恨角色标识不能为空");
    }

    private static void LogicTick(long value)
    {
        if (value < 0) throw new InvalidOperationException("仇恨更新时间必须是非负安全整数");
    }

    private static int GenerationRate(int value = 1000) => Math.Max(0, Integer(value, "仇恨生成倍率"));

    /// <summary>原版的 <c>Math.trunc(a/b) || 0</c>：向零截断，结果为零时给 0（消掉 -0）。</summary>
    private static int Divide(int value, int divisor)
    {
        var quotient = Math.Truncate((double)value / divisor);
        return quotient == 0 ? 0 : (int)quotient;
    }

    /// <summary>原版的 <c>Math.imul</c>：32 位有符号整数乘法，溢出回绕。</summary>
    private static int Imul(int left, int right) => unchecked(left * right);
}
