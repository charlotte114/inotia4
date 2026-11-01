using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Combat;

/// <summary>一名角色身上正在生效的增益或状态，供界面与存档用。</summary>
public sealed class ActiveCondition
{
    /// <summary><c>buff</c> 或 <c>state</c>。</summary>
    public required string Kind { get; init; }

    public required string Id { get; init; }

    public required double RemainingMs { get; init; }

    public required int Strength { get; init; }

    public required string SourceId { get; init; }

    public required int StackCount { get; init; }

    /// <summary>状态所属的母增益；自然到时移除时为空。</summary>
    public string? OwnerBuff { get; init; }
}

/// <summary>持续特效的一帧：哪个增益、放哪个特效、年龄多少。</summary>
public readonly record struct BuffLoopFrame(string Buff, string Effect, int FrameAge);

/// <summary>一次周期脉冲：谁对谁、哪个增益的第几次、做什么。</summary>
public sealed class PeriodicTick
{
    public required string SourceId { get; init; }

    public required string TargetId { get; init; }

    public required string BuffId { get; init; }

    public required int StackCount { get; init; }

    public required BuffPeriodicEffect Effect { get; init; }
}

/// <summary>生命上限与魔力上限这一对，原版 <c>ResourceCapacities</c>。</summary>
public readonly record struct ResourceCapacities(int MaxHealth, int MaxMana);

/// <summary>
/// 无敌开关的宿主。调试开关存在会话上，<see cref="CombatConditions"/> 只读取它；
/// 没有宿主时退化为类内集合。开关刻意不进快照，因此不写存档。
/// </summary>
public interface IInvincibilityPort
{
    bool Has(string actorId);

    void Add(string actorId);

    void Delete(string actorId);
}

/// <summary>
/// 增益挂载／移除时给资源系统的一次回调：先取一份上限快照，再按增益的
/// <c>onApply</c> 调整生命（原版 <c>BuffResourcePort</c>）。
/// </summary>
public interface IBuffResourcePort
{
    ResourceCapacities CaptureResourceCapacities(string actorId);

    void OnApply(string actorId, BattleBuffEffect effect, ResourceCapacities entry);
}

/// <summary>结算角色当前装备对属性的影响；缺省表示不检查副手，敌人与召唤物沿自身数据。</summary>
public sealed class FighterEquipment
{
    /// <summary><c>null</c> 表示不检查；<c>false</c> 表示副手不是盾，盾挡直接清零。</summary>
    public bool? OffhandShield { get; init; }
}

/// <summary>临时属性的两种形态：定值（已经算完）或待执行的一次运算。</summary>
public sealed class TemporaryAttribute
{
    public int? Value { get; init; }

    public CombatOperation? Operation { get; init; }
}

/// <summary>
/// 角色身上挂着的一份增益。字段与原版 <c>StoredBuff</c> 一一对应；
/// 时长与年龄是运行时状态，随快照往返。
/// </summary>
public sealed class StoredBuff
{
    public required string Id { get; init; }

    public required string SourceId { get; init; }

    public double RemainingMs { get; set; }

    public double ElapsedMs { get; set; }

    public double NextTickMs { get; set; }

    /// <summary>帧计时的年龄；不走帧计时的增益为 <c>null</c>。</summary>
    public int? NextFrameAge { get; set; }

    public required int Strength { get; init; }

    public required int StackCount { get; init; }

    public required BattleBuffEffect Effect { get; init; }
}

/// <summary>角色身上挂着的一个状态。</summary>
public sealed class StoredState
{
    public required string Id { get; init; }

    public required string SourceId { get; init; }

    public string? OwnerBuff { get; set; }

    public double RemainingMs { get; set; }

    /// <summary>帧计时的最后有效步；毫秒计时的状态为 <c>null</c>。</summary>
    public BuffSimulationFrames? SimulationFrames { get; init; }

    public int? NextFrameAge { get; set; }
}

/// <summary>
/// 状态与增益的快照。原版是四组「id → 记录数组」的元组；这里用字典表达（C# 的 Map 对应物）。
/// </summary>
public sealed class CombatConditionsState
{
    public Dictionary<string, List<StoredBuff>> Buffs { get; init; } = [];

    public Dictionary<string, List<StoredState>> States { get; init; } = [];

    public Dictionary<string, Dictionary<string, TemporaryAttribute>> Temporary { get; init; } = [];

    public Dictionary<string, Dictionary<string, int>> ResourceCapacities { get; init; } = [];

    public Dictionary<string, Dictionary<string, string>> ResourceCapacityInputs { get; init; } = [];

    public double SimulationFrameRemainderMs { get; init; }
}

/// <summary>
/// 状态与增益容器。逐条对应 <c>src/domain/combat-conditions.ts</c> 的 <c>CombatConditions</c>。
///
/// 这里只负责「挂着什么、还剩多久、属性怎么算」；周期脉冲的伤害／治疗由调用方通过回调收到
/// （原版 <c>update(deltaMs, onTick)</c> 也是这样），换算成命令是 <see cref="CombatPeriodic"/> 的事。
/// </summary>
public sealed class CombatConditions
{
    /// <summary>一个角色最多同时挂多少个状态节点（全场合计）。</summary>
    public const int MaxStateNodes = 128;

    private const string MaxHealth = "maxHealth";

    private const string MaxMana = "maxMana";

    private readonly IBuffResourcePort? _resources;
    private readonly IInvincibilityPort? _invincibility;
    private readonly HashSet<string> _invincible = [];

    private Dictionary<string, Dictionary<string, StoredBuff>> _buffs = [];
    private Dictionary<string, Dictionary<string, StoredState>> _states = [];
    private Dictionary<string, Dictionary<string, TemporaryAttribute>> _temporary = [];
    private Dictionary<string, Dictionary<string, int>> _resourceCapacities = [];
    private Dictionary<string, Dictionary<string, string>> _resourceCapacityInputs = [];
    private double _simulationFrameRemainderMs;

    public CombatConditions(IBuffResourcePort? resources = null, IInvincibilityPort? invincibility = null)
    {
        _resources = resources;
        _invincibility = invincibility;
    }

    public void SetInvincible(string actorId, bool enabled)
    {
        if (_invincibility is not null)
        {
            if (enabled) _invincibility.Add(actorId);
            else _invincibility.Delete(actorId);
            return;
        }

        if (enabled) _invincible.Add(actorId);
        else _invincible.Remove(actorId);
    }

    public bool IsInvincible(string actorId) =>
        _invincibility is not null ? _invincibility.Has(actorId) : _invincible.Contains(actorId);

    public CombatConditionsState CaptureState() => CopySnapshot(new CombatConditionsState
    {
        Buffs = _buffs.ToDictionary(entry => entry.Key, entry => entry.Value.Values.ToList()),
        States = _states.ToDictionary(entry => entry.Key, entry => entry.Value.Values.ToList()),
        Temporary = _temporary.ToDictionary(entry => entry.Key,
            entry => new Dictionary<string, TemporaryAttribute>(entry.Value)),
        ResourceCapacities = _resourceCapacities.ToDictionary(entry => entry.Key,
            entry => new Dictionary<string, int>(entry.Value)),
        ResourceCapacityInputs = _resourceCapacityInputs.ToDictionary(entry => entry.Key,
            entry => new Dictionary<string, string>(entry.Value)),
        SimulationFrameRemainderMs = _simulationFrameRemainderMs,
    });

    public void RestoreState(CombatConditionsState state)
    {
        state = CopySnapshot(state);
        _buffs = state.Buffs.ToDictionary(entry => entry.Key,
            entry => entry.Value.ToDictionary(buff => buff.Id));
        _states = state.States.ToDictionary(entry => entry.Key,
            entry => entry.Value.ToDictionary(value => value.Id));
        _temporary = state.Temporary.ToDictionary(entry => entry.Key,
            entry => new Dictionary<string, TemporaryAttribute>(entry.Value));
        _resourceCapacities = state.ResourceCapacities.ToDictionary(entry => entry.Key,
            entry => new Dictionary<string, int>(entry.Value));
        _resourceCapacityInputs = state.ResourceCapacityInputs.ToDictionary(entry => entry.Key,
            entry => new Dictionary<string, string>(entry.Value));
        _simulationFrameRemainderMs = state.SimulationFrameRemainderMs;
    }

    public int? CachedAttribute(string actorId, string id) =>
        _temporary.TryGetValue(actorId, out var own) &&
        own.TryGetValue(id, out var value) && value.Value is { } number
            ? number
            : null;

    public int ReadResourceCapacity(string actorId, string key, Func<int> compute)
    {
        if (CachedAttribute(actorId, key) is { } temporary) return temporary;
        if (_resourceCapacities.TryGetValue(actorId, out var cached) && cached.TryGetValue(key, out var value))
            return value;

        var computed = compute();
        if (!_resourceCapacities.TryGetValue(actorId, out var own))
        {
            own = [];
            _resourceCapacities[actorId] = own;
        }

        own[key] = computed;
        return computed;
    }

    public void InvalidateResourceCapacities(string actorId, string? key = null)
    {
        if (key is not null)
        {
            _resourceCapacities.GetValueOrDefault(actorId)?.Remove(key);
            _temporary.GetValueOrDefault(actorId)?.Remove(key);
            return;
        }

        _resourceCapacities.Remove(actorId);
        var temporary = _temporary.GetValueOrDefault(actorId);
        temporary?.Remove(MaxHealth);
        temporary?.Remove(MaxMana);
    }

    public void SetResourceCapacityInputs(string actorId, string key, string signature)
    {
        if (!_resourceCapacityInputs.TryGetValue(actorId, out var own))
        {
            own = [];
            _resourceCapacityInputs[actorId] = own;
        }

        if (own.TryGetValue(key, out var previous) && previous != signature)
            InvalidateResourceCapacities(actorId, key);
        own[key] = signature;
    }

    public void SetTemporaryAttribute(string actorId, string id, int value)
    {
        if (!_temporary.TryGetValue(actorId, out var own))
        {
            own = [];
            _temporary[actorId] = own;
        }

        own[id] = new TemporaryAttribute { Value = value };
    }

    public void ClearTemporaryAttribute(string actorId, string id)
    {
        _temporary.GetValueOrDefault(actorId)?.Remove(id);
        if (id is MaxHealth or MaxMana) InvalidateResourceCapacities(actorId, id);
    }

    public void ClearTemporary(string actorId)
    {
        var own = _temporary.GetValueOrDefault(actorId);
        foreach (var key in new[] { MaxHealth, MaxMana })
            if (own?.ContainsKey(key) == true) InvalidateResourceCapacities(actorId, key);
        _temporary.Remove(actorId);
    }

    private void InvalidateBuffAttributes(string actorId, BattleBuffEffect effect)
    {
        var attributes = new HashSet<string>(effect.Modifiers.Select(modifier => modifier.Attribute));
        foreach (var attribute in effect.InvalidatesAttributes ?? []) attributes.Add(attribute);

        foreach (var attribute in attributes)
        {
            ClearTemporaryAttribute(actorId, attribute);
            if (attribute is "physicalAttack" or "physicalDamageRate" or "magicAttack" or "magicDamageRate")
                ClearTemporaryAttribute(actorId, "bestNormalDamage");
        }
    }

    private void InvalidateStateAttributes(string actorId, string state)
    {
        if (state != "stealthed") return;
        foreach (var attribute in new[]
                 {
                     "physicalDamageRate", "criticalRate", "stunImmunity", "manaRecoveryPerPulse",
                     "bestNormalDamage",
                 })
            ClearTemporaryAttribute(actorId, attribute);
    }

    /// <summary>
    /// 挂一份增益。同一种增益只保留最强的一份：新强度不高于旧的直接拒绝，
    /// 否则层数 +1（上限取效果自己的 <c>maxStacks</c>）并重算时长。
    /// </summary>
    public bool ApplyBuff(string actorId, string id, int strength, BattleBuffEffect effect,
        string? sourceId = null, Func<string, StateDurationBound?>? initializeState = null)
    {
        if (!_buffs.TryGetValue(actorId, out var own))
        {
            own = [];
            _buffs[actorId] = own;
        }

        var previous = own.GetValueOrDefault(id);
        if (previous is not null && previous.Strength > strength) return false;

        var stackCount = Math.Min((previous?.StackCount ?? 0) + 1, effect.MaxStacks ?? 1);
        RemoveBuff(actorId, id);

        var buff = new StoredBuff
        {
            Id = id,
            SourceId = sourceId ?? actorId,
            Strength = strength,
            StackCount = stackCount,
            Effect = effect,
            RemainingMs = effect.DurationMs,
            ElapsedMs = 0,
            NextTickMs = 0,
            NextFrameAge = effect.SimulationFrames is null ? null : 0,
        };
        buff.RemainingMs = BuffRemainingMs(buff);

        own[id] = buff;
        _buffs[actorId] = own;

        var resourceEntry = _resources?.CaptureResourceCapacities(actorId);
        InvalidateBuffAttributes(actorId, effect);

        foreach (var state in effect.States)
        {
            if (initializeState is not null)
            {
                var timing = initializeState(state);
                if (timing is not null) ApplyStateFrames(actorId, state, timing.LastActiveFrame, sourceId);
            }
            else if (effect.StateDurationProfiles?.GetValueOrDefault(state) is { } profiles)
            {
                ApplyStateFrames(actorId, state, profiles.Normal.LastActiveFrame, sourceId);
            }
            else if (effect.SimulationFrames is { } frames)
            {
                ApplyStateFrames(actorId, state, frames.LastActiveFrame, sourceId);
            }
            else
            {
                ApplyState(actorId, state, effect.DurationMs, sourceId);
            }

            // 初始化拒绝仍会将已有同名节点关联给当前 Buff，保留它的来源和年龄。
            var current = _states.GetValueOrDefault(actorId)?.GetValueOrDefault(state);
            if (current is not null) current.OwnerBuff = id;
        }

        if (resourceEntry is { } entry) _resources!.OnApply(actorId, effect, entry);
        return true;
    }

    public bool ApplyState(string actorId, string id, double durationMs, string? sourceId = null) =>
        StoreState(actorId, new StoredState
        {
            Id = id,
            SourceId = sourceId ?? actorId,
            RemainingMs = durationMs,
        });

    public bool ApplyStateFrames(string actorId, string id, int lastActiveFrame, string? sourceId = null)
    {
        if (lastActiveFrame < 0) throw new ArgumentOutOfRangeException(nameof(lastActiveFrame), "状态最后保留帧必须为非负整数");

        var state = new StoredState
        {
            Id = id,
            SourceId = sourceId ?? actorId,
            RemainingMs = 0,
            SimulationFrames = new BuffSimulationFrames { LastActiveFrame = lastActiveFrame },
            NextFrameAge = 0,
        };
        state.RemainingMs = StateRemainingMs(state);
        return StoreState(actorId, state);
    }

    private bool StoreState(string actorId, StoredState state)
    {
        if (!_states.TryGetValue(actorId, out var own))
        {
            own = [];
            _states[actorId] = own;
        }

        own.Remove(state.Id);
        if (_states.Values.Sum(states => states.Count) >= MaxStateNodes) return false;

        InvalidateStateAttributes(actorId, state.Id);
        own[state.Id] = state;
        _states[actorId] = own;
        return true;
    }

    /// <summary>显式解除当前节点时一并移除它的母增益；自然到期只删节点。</summary>
    public void RemoveState(string actorId, string id, string? sourceId = null)
    {
        var state = _states.GetValueOrDefault(actorId)?.GetValueOrDefault(id);
        if (state is null || (sourceId is not null && state.SourceId != sourceId)) return;

        if (state.OwnerBuff is { } ownerBuff)
        {
            RemoveBuff(actorId, ownerBuff);
            return;
        }

        _states.GetValueOrDefault(actorId)?.Remove(id);
        InvalidateStateAttributes(actorId, id);
    }

    /// <summary>推进一次时钟：帧计时按逻辑帧边界走，毫秒计时按本次调用的时长走。</summary>
    public void Update(double deltaMs, Action<PeriodicTick>? onTick = null)
    {
        if (double.IsNaN(deltaMs) || double.IsInfinity(deltaMs) || deltaMs <= 0) return;

        var statesAtStart = StateEntries().Where(entry => entry.State.SimulationFrames is null).ToList();
        var buffsAtStart = BuffEntries().Where(entry => entry.Buff.Effect.SimulationFrames is null).ToList();

        // 帧计时先按每个边界推进；毫秒计时仍只推进本次调用开始时存在的节点。
        AdvanceSimulationFrames(deltaMs, onTick);

        foreach (var (actorId, own, buff) in buffsAtStart)
        {
            var id = buff.Id;
            bool IsCurrent() => _buffs.GetValueOrDefault(actorId) == own && own.GetValueOrDefault(id) == buff;
            if (!IsCurrent()) continue;

            var ending = Math.Min(buff.Effect.DurationMs, buff.ElapsedMs + deltaMs);
            if (buff.Effect.TickMs > 0 && buff.Effect.Periodic.Count > 0)
            {
                while (buff.NextTickMs <= ending && IsCurrent())
                {
                    foreach (var effect in buff.Effect.Periodic)
                    {
                        if (!IsCurrent()) break;
                        onTick?.Invoke(new PeriodicTick
                        {
                            SourceId = buff.SourceId,
                            TargetId = actorId,
                            BuffId = id,
                            StackCount = buff.StackCount,
                            Effect = effect,
                        });
                    }

                    buff.NextTickMs += buff.Effect.TickMs;
                }
            }

            buff.ElapsedMs += deltaMs;
            buff.RemainingMs = Math.Max(0, buff.Effect.DurationMs - buff.ElapsedMs);
            if (buff.RemainingMs <= 0 && IsCurrent()) RemoveBuff(actorId, id);
        }

        foreach (var (actorId, own, state) in statesAtStart)
        {
            if (_states.GetValueOrDefault(actorId) != own || own.GetValueOrDefault(state.Id) != state) continue;
            state.RemainingMs = Math.Max(0, state.RemainingMs - deltaMs);
            if (state.RemainingMs > 0) continue;
            own.Remove(state.Id);
            InvalidateStateAttributes(actorId, state.Id);
        }

        RefreshFrameRemainingTimes();
    }

    private List<(string ActorId, Dictionary<string, StoredBuff> Own, StoredBuff Buff)> BuffEntries() =>
        _buffs.SelectMany(entry => entry.Value.Values.Reverse()
            .Select(buff => (entry.Key, entry.Value, buff))).ToList();

    private List<(string ActorId, Dictionary<string, StoredState> Own, StoredState State)> StateEntries() =>
        _states.SelectMany(entry => entry.Value.Values
            .Select(state => (entry.Key, entry.Value, state))).ToList();

    private void AdvanceSimulationFrames(double deltaMs, Action<PeriodicTick>? onTick)
    {
        var remaining = deltaMs;
        while (remaining >= CombatClock.LogicFrameMs - _simulationFrameRemainderMs)
        {
            var entries = BuffEntries()
                .Where(entry => entry.Buff.Effect.SimulationFrames is not null).ToList();
            var stateEntries = StateEntries()
                .Where(entry => entry.State.SimulationFrames is not null).ToList();
            if (entries.Count == 0 && stateEntries.Count == 0) break;

            remaining -= CombatClock.LogicFrameMs - _simulationFrameRemainderMs;
            _simulationFrameRemainderMs = 0;

            foreach (var (actorId, own, state) in stateEntries)
            {
                if (_states.GetValueOrDefault(actorId) != own || own.GetValueOrDefault(state.Id) != state) continue;
                var age = state.NextFrameAge ?? 0;
                if (age > state.SimulationFrames!.LastActiveFrame)
                {
                    own.Remove(state.Id);
                    InvalidateStateAttributes(actorId, state.Id);
                }
                else
                {
                    SetFrameAge(state, age + 1);
                }
            }

            foreach (var (actorId, own, buff) in entries)
            {
                bool IsCurrent() => _buffs.GetValueOrDefault(actorId) == own && own.GetValueOrDefault(buff.Id) == buff;
                if (!IsCurrent()) continue;

                var timing = buff.Effect.SimulationFrames!;
                var age = buff.NextFrameAge ?? 0;
                var afterAgeIncrement = timing.PulseAfterAgeIncrement == true;
                if (afterAgeIncrement)
                {
                    if (age > timing.LastActiveFrame)
                    {
                        RemoveBuff(actorId, buff.Id);
                        continue;
                    }

                    SetFrameAge(buff, age + 1);
                }

                var pulseAge = afterAgeIncrement ? age + 1 : age;
                if (timing.PulseIntervalFrames is > 0 and var interval && pulseAge % interval == 0)
                {
                    foreach (var effect in buff.Effect.Periodic)
                    {
                        if (!IsCurrent()) break;
                        onTick?.Invoke(new PeriodicTick
                        {
                            SourceId = buff.SourceId,
                            TargetId = actorId,
                            BuffId = buff.Id,
                            StackCount = buff.StackCount,
                            Effect = effect,
                        });
                    }
                }

                if (!IsCurrent() || afterAgeIncrement) continue;
                if (age > timing.LastActiveFrame) RemoveBuff(actorId, buff.Id);
                else SetFrameAge(buff, age + 1);
            }
        }

        _simulationFrameRemainderMs =
            (_simulationFrameRemainderMs + remaining) % CombatClock.LogicFrameMs;
    }

    private static void SetFrameAge(StoredBuff buff, int age) => buff.NextFrameAge = age;

    private static void SetFrameAge(StoredState state, int age) => state.NextFrameAge = age;

    private double BuffRemainingMs(StoredBuff buff)
    {
        var timing = buff.Effect.SimulationFrames;
        return timing is null
            ? buff.RemainingMs
            : (timing.LastActiveFrame + 1 - (buff.NextFrameAge ?? 0)) * CombatClock.LogicFrameMs +
              CombatClock.LogicFrameMs - _simulationFrameRemainderMs;
    }

    private double StateRemainingMs(StoredState state)
    {
        var timing = state.SimulationFrames;
        return timing is null
            ? state.RemainingMs
            : (timing.LastActiveFrame + 1 - (state.NextFrameAge ?? 0)) * CombatClock.LogicFrameMs +
              CombatClock.LogicFrameMs - _simulationFrameRemainderMs;
    }

    private void RefreshFrameRemainingTimes()
    {
        foreach (var (_, _, buff) in BuffEntries())
            if (buff.Effect.SimulationFrames is not null) buff.RemainingMs = BuffRemainingMs(buff);
        foreach (var (_, _, state) in StateEntries())
            if (state.SimulationFrames is not null) state.RemainingMs = StateRemainingMs(state);
    }

    public void Remove(string actorId)
    {
        _buffs.Remove(actorId);
        _states.Remove(actorId);
        _temporary.Remove(actorId);
        _resourceCapacities.Remove(actorId);
        _resourceCapacityInputs.Remove(actorId);
    }

    public void RemoveBuff(string actorId, string id)
    {
        var buff = _buffs.GetValueOrDefault(actorId)?.GetValueOrDefault(id);
        if (buff is null) return;

        _resources?.CaptureResourceCapacities(actorId);
        InvalidateBuffAttributes(actorId, buff.Effect);
        _buffs.GetValueOrDefault(actorId)?.Remove(id);

        var own = _states.GetValueOrDefault(actorId);
        foreach (var state in buff.Effect.States)
        {
            own?.Remove(state);
            InvalidateStateAttributes(actorId, state);
        }
    }

    public void Clear()
    {
        _buffs.Clear();
        _states.Clear();
        _temporary.Clear();
        _resourceCapacities.Clear();
        _resourceCapacityInputs.Clear();
    }

    public bool HasState(string actorId, string id) =>
        _states.GetValueOrDefault(actorId)?.ContainsKey(id) == true;

    public IReadOnlyList<string> ActiveStates(string actorId) =>
        _states.TryGetValue(actorId, out var own) ? own.Keys.ToList() : [];

    public bool HasBuff(string actorId, string id) =>
        _buffs.GetValueOrDefault(actorId)?.ContainsKey(id) == true;

    /// <summary>只读取当前生效的来源，副本与内部 Buff 的属性及寿命互不影响。</summary>
    public IReadOnlyList<BuffReaction> BuffReactions(string actorId) =>
        _buffs.TryGetValue(actorId, out var own)
            ? CopySnapshot(own.Values.Reverse().SelectMany(buff => buff.Effect.Reactions ?? []).ToList())
            : [];

    // 快照必须连同增益的嵌套定义独立保存，更新计龄或修改快照不能影响另一份状态。
    private static readonly JsonSerializerOptions SnapshotOptions = CreateSnapshotOptions();

    private static JsonSerializerOptions CreateSnapshotOptions()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new SnapshotDefinitionConverter<BuffReaction>());
        options.Converters.Add(new SnapshotDefinitionConverter<BuffPeriodicEffect>());
        options.Converters.Add(new SnapshotDefinitionConverter<BuffOnApply>());
        return options;
    }

    private static T CopySnapshot<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, SnapshotOptions), SkillActionJson.Options)!;

    private sealed class SnapshotDefinitionConverter<T> : JsonConverter<T> where T : class
    {
        public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<T>(ref reader, SkillActionJson.Options);

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, value.GetType(), options);
    }

    /// <summary>当前应当播放的持续特效（按增益的 <c>loopEffects</c> 与帧龄挑）。</summary>
    public IReadOnlyList<BuffLoopFrame> BuffLoopFrames(string actorId)
    {
        // 绝大多数角色没有持续特效；别为每帧的每个角色分配临时数组。
        if (_buffs.GetValueOrDefault(actorId) is not { Count: > 0 } own) return [];

        var frames = new List<BuffLoopFrame>();
        foreach (var buff in own.Values.Reverse())
        {
            var frameAge = buff.NextFrameAge ?? (int)Math.Floor(buff.ElapsedMs / CombatClock.LogicFrameMs);
            foreach (var loop in buff.Effect.LoopEffects ?? [])
                if (frameAge >= loop.FirstFrameAge)
                    frames.Add(new BuffLoopFrame(buff.Id, loop.Effect, frameAge));
        }

        return frames;
    }

    private CombatStateCapabilities Capabilities(string actorId, bool hostile = true) =>
        CombatStateRules.Capabilities(ActiveStates(actorId), hostile);

    public bool CanMove(string actorId) => Capabilities(actorId).CanMove;

    public bool CanAct(string actorId) => Capabilities(actorId).CanAct;

    public bool CanTarget(string actorId, bool hostile = true) => Capabilities(actorId, hostile).CanTarget;

    /// <summary>原版状态 14（damage-immune）的整单元门槛：敌对单元在 <c>ProcessActUnit</c> 入口直接失败。</summary>
    public bool CanReceiveDamage(string actorId) => Capabilities(actorId).CanReceiveDamage;

    /// <summary>HP 伤害门：GM 调试无敌与状态 14 都挡伤害；状态、增益等非伤害效果不受 GM 无敌影响。</summary>
    public bool CanLoseHealth(string actorId) => !IsInvincible(actorId) && CanReceiveDamage(actorId);

    /// <summary>MP 扣除门：GM 调试无敌期间技能费用与吸蓝都不扣 MP。</summary>
    public bool LosesMana(string actorId) => !IsInvincible(actorId);

    public bool CanAutoApproach(string actorId) => Capabilities(actorId).CanAutoApproach;

    /// <summary>睡眠和眩晕都阻止主动动作。</summary>
    public bool CannotAct(string actorId) => !CanAct(actorId);

    public IReadOnlyList<ActiveCondition> Snapshot(string actorId)
    {
        var result = new List<ActiveCondition>();
        if (_buffs.TryGetValue(actorId, out var buffs))
            foreach (var buff in buffs.Values)
                result.Add(new ActiveCondition
                {
                    Kind = "buff",
                    Id = buff.Id,
                    Strength = buff.Strength,
                    RemainingMs = buff.RemainingMs,
                    SourceId = buff.SourceId,
                    StackCount = buff.StackCount,
                });

        if (_states.TryGetValue(actorId, out var states))
            foreach (var state in states.Values)
                result.Add(new ActiveCondition
                {
                    Kind = "state",
                    Id = state.Id,
                    Strength = 0,
                    RemainingMs = state.RemainingMs,
                    SourceId = state.SourceId,
                    StackCount = 1,
                    OwnerBuff = state.OwnerBuff,
                });

        return result;
    }

    /// <summary>该角色身上某条增益的总寿命上限（帧）。没挂这条增益、或它不走帧计时时返回 <c>null</c>。</summary>
    public int? BuffLifetimeFrames(string actorId, string id) =>
        _buffs.GetValueOrDefault(actorId)?.GetValueOrDefault(id)?.Effect.SimulationFrames?.LastActiveFrame;

    public IReadOnlyList<BuffColor>? AppearanceColors(string actorId)
    {
        if (_buffs.GetValueOrDefault(actorId) is not { Count: > 0 } buffs) return null;

        // 等价于 reverse().find：后加上的 buff 优先。
        IReadOnlyList<BuffColor>? found = null;
        foreach (var buff in buffs.Values)
            if (buff.Effect.AppearanceColors is { Count: > 0 } colors) found = colors;
        return found;
    }

    /// <summary>
    /// 一条属性的当前值：临时属性优先，然后被动、增益修正（按叠层放大操作数），
    /// 最后才是那条「待执行一次」的临时运算（原版 <c>attribute</c>）。
    /// </summary>
    public int Attribute(string actorId, string id, int baseValue,
        IReadOnlyList<AttributeModifier>? passives = null)
    {
        var temporary = _temporary.GetValueOrDefault(actorId)?.GetValueOrDefault(id);
        if (temporary?.Value is { } fixedValue) return fixedValue;

        var value = AttributeModifier.Apply(id, baseValue, passives ?? []);

        if (_buffs.TryGetValue(actorId, out var buffs) && buffs.Count > 0)
        {
            foreach (var buff in buffs.Values.Reverse())
            {
                foreach (var modifier in buff.Effect.Modifiers)
                    if (modifier.Attribute == id)
                        value = CombatOperations.Apply(value, StackOperation(modifier.Operation, buff.StackCount));

                foreach (var ramp in buff.Effect.AttributeRamps ?? [])
                    if (ramp.Attribute == id)
                        value = CombatOperations.Apply(value,
                            StackOperation(ramp.Operation, AttributeRampSteps(buff, ramp.IntervalFrames)));
            }
        }

        if (id is "stealthAttackEnabled" or "stealthDamageRate") value = Math.Max(0, value);

        if (temporary?.Operation is { } operation)
        {
            if (id == "magicResistance") value = Fighter.MagicResistanceLimit(value);
            value = CombatOperations.Apply(value, operation);
            SetTemporaryAttribute(actorId, id, value);
        }

        return value;
    }

    /// <summary>叠层先把操作数放大，再执行一次运算；百分比不会逐层连乘。</summary>
    private static CombatOperation StackOperation(CombatOperation operation, int stackCount) => operation.Kind switch
    {
        "keep" => operation,
        "set" or "add" or "subtract" => new CombatOperation
        {
            Kind = operation.Kind, Amount = operation.Amount * stackCount,
        },
        "multiply" => new CombatOperation { Kind = operation.Kind, Factor = operation.Factor * stackCount },
        "divide" => new CombatOperation { Kind = operation.Kind, Divisor = operation.Divisor * stackCount },
        "multiply-thousandth" or "increase-thousandth" or "decrease-thousandth" => new CombatOperation
        {
            Kind = operation.Kind, RatePerThousand = operation.RatePerThousand * stackCount,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(operation), $"未知的运算类型：{operation.Kind}"),
    };

    /// <summary>逐段斜坡已经叠过的段数：年龄 0 就叠第一段，之后每过一个间隔再叠一段。</summary>
    private int AttributeRampSteps(StoredBuff buff, int intervalFrames)
    {
        var frameAge = buff.NextFrameAge ?? (int)Math.Floor(buff.ElapsedMs / CombatClock.LogicFrameMs);
        return frameAge / intervalFrames + 1;
    }

    /// <summary>
    /// 把基础战斗视图按当前状态与增益重算一遍（原版 <c>fighter</c>，即 GetAttr20 的产物）。
    /// 之后命中结算只读结果。
    /// </summary>
    public Fighter FighterView(string actorId, Fighter baseValue,
        IReadOnlyList<AttributeModifier>? passives = null, FighterEquipment? equipment = null)
    {
        int Value(string id, int original) => Attribute(actorId, id, original, passives);

        var physicalAttack = Value("physicalAttack", baseValue.PhysicalAttack);
        var physicalBonus = Value("physicalDamageRate", 0);
        var stealthAttackEnabled =
            Value("stealthAttackEnabled", baseValue.StealthAttackEnabled ? 1 : 0) > 0;
        var stealthDamageRate = Value("stealthDamageRate", baseValue.StealthDamageRate);
        var defense = Math.Max(0, Value("defense", baseValue.Defense ?? 0));
        var defenseRate = Math.Max(0, Value("defenseRate", baseValue.DefenseRate));
        var effectiveDefense = Fighter.EffectiveDefense(defense, defenseRate);
        var physicalResistance = baseValue.Defense is null
            ? Value("physicalResistanceBonus", baseValue.PhysicalResistance)
            : (int)Math.Truncate(1000.0 * effectiveDefense / (effectiveDefense + 20 * (baseValue.Level + 3))) +
              Value("physicalResistanceBonus", baseValue.PhysicalResistanceBonus);
        var magicResistance = Value("magicResistance", baseValue.MagicResistance);

        return new Fighter
        {
            Level = baseValue.Level,
            PhysicalAttack = (int)Math.Truncate(
                physicalAttack * (1000.0 + physicalBonus + (stealthAttackEnabled ? stealthDamageRate : 0)) / 1000),
            PhysicalDamageRate = physicalBonus,
            StealthAttackEnabled = stealthAttackEnabled,
            StealthDamageRate = stealthDamageRate,
            MagicDamageRate = Value("magicDamageRate", 0),
            ConditionalMagicDamageRate = Value("conditionalMagicDamageRate", baseValue.ConditionalMagicDamageRate),
            MagicAttack = Value("magicAttack", baseValue.MagicAttack),
            CriticalRate = Value("criticalRate", baseValue.CriticalRate),
            CriticalResistance = Value("criticalResistance", baseValue.CriticalResistance),
            CriticalDamageResistance = Value("criticalDamageResistance", baseValue.CriticalDamageResistance),
            CriticalDamage = Value("criticalDamage", baseValue.CriticalDamage),
            PhysicalResistance = physicalResistance,
            MagicResistance = CachedAttribute(actorId, "magicResistance") is null
                ? Fighter.MagicResistanceLimit(magicResistance)
                : magicResistance,
            Defense = baseValue.Defense is null ? null : defense,
            DefenseRate = defenseRate,
            PhysicalResistanceBonus = baseValue.PhysicalResistanceBonus,
            EvasionBonus = Value("evasionBonus", baseValue.EvasionBonus),
            HitBonus = Value("hitBonus", baseValue.HitBonus),
            HitBase = Value("hitBase", baseValue.HitBase),
            EvasionBase = Value("evasionBase", baseValue.EvasionBase),
            WeaponBlock = Value("weaponBlock", baseValue.WeaponBlock),
            MaxHealth = Value("maxHealth", baseValue.MaxHealth),
            // 原版 GetAttr20 在实际副手不是盾时把盾挡直接清零：技能与增益都加不出虚拟盾。
            ShieldBlock = equipment?.OffhandShield == false ? 0 : Value("shieldBlock", baseValue.ShieldBlock),
        };
    }
}
