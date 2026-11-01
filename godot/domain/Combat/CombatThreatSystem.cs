using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

public enum CombatThreatRole
{
    Player,
    Member,
    Summon,
    Enemy,
}

/// <summary>仇恨视角下的一名角色：阵营、位置之外还要活动标记、等级与视距。</summary>
public sealed class CombatThreatActor
{
    public required string Id { get; init; }

    public required string Team { get; init; }

    public required Vec2 Position { get; init; }

    public required CollisionBox Bounds { get; init; }

    public IReadOnlyList<string>? States { get; init; }

    /// <summary>仍处于活动角色阶段，包含同一动作链内等待死亡结算的零 HP 角色。</summary>
    public required bool Active { get; init; }

    public required int Level { get; init; }

    /// <summary>视距，单位是「单位」（1 单位 = 8 像素）。</summary>
    public required int SightRangeUnits { get; init; }

    /// <summary>当前玩家友方使用独立统计，本账本只记录设为 true 的角色。</summary>
    public required bool TracksThreat { get; init; }

    /// <summary>来源分类；世界适配层负责填充，缺省按玩家权重处理。</summary>
    public CombatThreatRole? Role { get; init; }
}

/// <summary>仇恨系统需要的世界查询。关系、目标有效性与时钟都由宿主提供。</summary>
public interface ICombatThreatPort
{
    /// <summary>返回地图中仍存在的角色；倒地角色可保留位置和阵营，但 active 为 false。</summary>
    CombatThreatActor? Actor(string id);

    IReadOnlyList<CombatThreatActor> Actors();

    string? CurrentTarget(string ownerId);

    long LogicTick();

    int GenerationRate(string sourceId);

    int ReductionRate(string sourceId);

    (int Physical, int Magic) NormalDamage(string sourceId);

    string? TauntSource(string ownerId);

    void ApplyTaunt(string sourceId, string targetId);

    /// <summary>某个敌人第一次记下仇恨时通知宿主。</summary>
    void CombatStarted(string ownerId);
}

/// <summary>
/// 仇恨系统（对应 <c>src/domain/combat-threat-system.ts</c>，整文件）。
///
/// 协调已结算效果与敌方账本；动作选择时机、HP 写入、状态节点和时钟由宿主负责。
/// </summary>
public sealed class CombatThreatSystem
{
    /// <summary>存在仇恨权重：主角 10 为基准，召唤物天然更高，佣兵更低。</summary>
    private static readonly Dictionary<CombatThreatRole, int> PresenceWeight = new()
    {
        [CombatThreatRole.Player] = 10,
        [CombatThreatRole.Member] = 6,
        [CombatThreatRole.Summon] = 15,
        [CombatThreatRole.Enemy] = 10,
    };

    /// <summary>召唤物在敌人已接战后登场，抬到当前最高分的 120%，确定性抢走目标。</summary>
    private const int SummonArrivalRate = 120;

    private const int MaxThreatScore = int.MaxValue;

    private readonly ThreatLedger _ledger = new();
    private readonly ICombatThreatPort _port;

    public CombatThreatSystem(ICombatThreatPort port) => _port = port;

    /// <summary>每次正数 AddDamage 在 HP 写入后调用，保留过量伤害和真正的伤害来源。</summary>
    public void Damage(string sourceId, string targetId, int damage)
    {
        if (damage < 1) return;

        var source = _port.Actor(sourceId);
        var target = _port.Actor(targetId);
        if (source is null || target is null || !CombatStateRules.Capabilities(target.States).CanReceiveDamage) return;

        Add(target, source, ThreatLedger.CalculateDamageThreat(
            damage,
            BasicAttackRules.AttackDistance(source.Position, source.Bounds, target.Position, target.Bounds) - 2,
            _port.GenerationRate(sourceId)));
    }

    /// <summary>仅动作治疗调用；实际 HP 变化由宿主在 SetHealth 之后读取，满血的零变化也要传入。</summary>
    public void Heal(string sourceId, string targetId, int actualHealing)
    {
        var source = _port.Actor(sourceId);
        var target = _port.Actor(targetId);
        if (source is null || target is null) return;

        var generationRate = _port.GenerationRate(sourceId);
        foreach (var owner in _port.Actors())
        {
            if (!owner.Active || owner.Team == target.Team || _port.CurrentTarget(owner.Id) != targetId) continue;

            Add(owner, source, ThreatLedger.CalculateHealingThreat(
                actualHealing,
                BasicAttackRules.AttackDistance(source.Position, source.Bounds, owner.Position, owner.Bounds) - 2,
                generationRate));
        }
    }

    /// <summary>调用方已确认直接动作状态成功；Buff 附带状态与嘲讽不调用此方法。</summary>
    public void State(string sourceId, string targetId)
    {
        var source = _port.Actor(sourceId);
        var target = _port.Actor(targetId);
        if (source is null || target is null || source.Team == target.Team) return;

        Add(target, source, ThreatLedger.CalculateStateThreat(source.Level, _port.GenerationRate(sourceId)));
    }

    /// <summary>狮子吼减益的攻击者命中后，按被击者已有账目重新分配同阵营来源的仇恨。</summary>
    public void RedistributeAfterPhysicalHit(string attackerId, string targetId, int damage)
    {
        var attacker = _port.Actor(attackerId);
        var owner = _port.Actor(targetId);
        if (attacker is null || owner is null) return;

        foreach (var entry in _ledger.Entries(targetId))
        {
            var source = _port.Actor(entry.SourceId);
            if (source is null || source.Team != attacker.Team) continue;

            // 本人的旧分数属于新增量的一部分；所有新增量仍经过来源减率与嘲讽来源门。
            var amount = source.Id == attackerId
                ? unchecked(entry.Score + (damage * 3))
                : (int)Math.Truncate(entry.Score * -50 / 100.0);

            Add(owner, source, amount);
        }
    }

    public void Taunt(string sourceId, string targetId)
    {
        var source = _port.Actor(sourceId);
        var target = _port.Actor(targetId);
        if (source is null || target is null || source.Id == target.Id) return;

        if (!Has(targetId, sourceId))
        {
            var normal = _port.NormalDamage(sourceId);
            Add(target, source, unchecked(normal.Physical + normal.Magic));
        }

        if (!Has(targetId, sourceId)) return;

        _ledger.ClampCompetitors(targetId, sourceId, id => _port.Actor(id)?.Team == source.Team);
        _port.ApplyTaunt(sourceId, targetId);
    }

    /// <summary>
    /// 敌人发现一个来源时记录存在仇恨；同一来源只加一次，避免全图 Boss 每帧重复叠加。
    /// 召唤物被发现的瞬间就抬到当前最高分的 120%：开战前在场的召唤物也优先，
    /// 不依赖它先造成伤害。
    /// </summary>
    public void Notice(string ownerId, string sourceId)
    {
        var owner = _port.Actor(ownerId);
        var source = _port.Actor(sourceId);
        if (owner is null || source is null || !owner.TracksThreat) return;
        if (Has(ownerId, sourceId)) return;

        var role = source.Role ?? (source.Team == "hostile" ? CombatThreatRole.Enemy : CombatThreatRole.Player);
        var presence = Presence(owner, role);
        Add(owner, source, presence);

        // 嘲讽门拒绝时不会建条目；门解除后下一次候选扫描会重新 notice 并抬分。
        if (role == CombatThreatRole.Summon && Has(ownerId, sourceId))
        {
            var highest = _ledger.Highest(ownerId, id => id != sourceId && Eligible(owner, id));
            var hold = highest is null
                ? 0
                : (int)Math.Min(MaxThreatScore, Math.Ceiling(highest.Value * (double)SummonArrivalRate / 100));

            _ledger.RaiseTo(ownerId, sourceId, Math.Max(presence, hold), _port.LogicTick());
        }
    }

    /// <summary>新动作决策点调用；不更改已在攻击或接近中的动作目标。</summary>
    public string? Select(string ownerId, string? currentSourceId)
    {
        var owner = _port.Actor(ownerId);
        if (owner is null) return null;
        if (!owner.TracksThreat) return currentSourceId;

        return _ledger.Select(ownerId, currentSourceId, id => Eligible(owner, id));
    }

    public bool Has(string ownerId, string sourceId) => _ledger.Score(ownerId, sourceId) is not null;

    public void ClearOwner(string ownerId) => _ledger.ClearOwner(ownerId);

    public void RemoveActor(string actorId) => _ledger.RemoveActor(actorId);

    public void Clear() => _ledger.Clear();

    /// <summary>由共用资源脉冲在恢复之后调用；倒地、隐身不另加删除门。</summary>
    public void Decay()
    {
        _ledger.Decay((ownerId, sourceId) =>
        {
            // 当前目标不衰减：接战后要一直追，不能因为追出视距就把账目减没。
            if (_port.CurrentTarget(ownerId) == sourceId) return false;

            var owner = _port.Actor(ownerId);
            var source = _port.Actor(sourceId);
            return owner is not null && source is not null &&
                   BasicAttackRules.AttackDistance(owner.Position, owner.Bounds, source.Position, source.Bounds) >
                   owner.SightRangeUnits;
        });
    }

    /// <summary>原版的 <c>CombatThreatSystemState</c> 就是账本快照本身，没有再包一层。</summary>
    public ThreatLedgerState CaptureState() => _ledger.CaptureState();

    public void RestoreState(ThreatLedgerState state) => _ledger.RestoreState(state);

    private int Presence(CombatThreatActor owner, CombatThreatRole role) =>
        (int)Math.Truncate(unchecked((owner.Level + 10) * PresenceWeight[role]) / 10.0);

    private bool Eligible(CombatThreatActor owner, string sourceId)
    {
        var source = _port.Actor(sourceId);
        return source is { Active: true } &&
               source.Team != owner.Team &&
               CombatStateRules.Capabilities(source.States).CanTarget;
    }

    private void Add(CombatThreatActor owner, CombatThreatActor source, int amount)
    {
        if (!owner.TracksThreat) return;

        var allowedSourceId = _port.TauntSource(owner.Id);
        if (allowedSourceId is not null && allowedSourceId != source.Id) return;

        var sourceReductionRate = _port.ReductionRate(source.Id);
        if (_ledger.Add(owner.Id, source.Id, amount, _port.LogicTick(),
                new ThreatAdditionRules(sourceReductionRate, allowedSourceId)))
            _port.CombatStarted(owner.Id);
    }
}
