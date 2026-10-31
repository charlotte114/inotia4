using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 参与动作的一方：身份、阵营、位置、碰撞盒与朝向。
/// 对应原版 <c>Combatant</c>；<c>states</c> 那一组状态键由状态系统写入，未接时为空。
/// </summary>
public sealed record Combatant(
    string Id,
    string Team,
    Vec2 Position,
    CollisionBox Bounds,
    string? Facing = null,
    IReadOnlyList<string>? States = null);

/// <summary>
/// 一次状态快照。原版 <c>CombatSnapshot</c>；<c>cooldowns</c> 要等冷却存储（技能系统）一起迁。
/// </summary>
public sealed record CombatSnapshot
{
    public required string State { get; init; }

    public string? TargetId { get; init; }

    public IReadOnlyDictionary<string, long> Cooldowns { get; init; } =
        new Dictionary<string, long>();
}

/// <summary>
/// 一次已经接受的动作。普攻只用得上这几个字段；技能相关的 <c>skill</c>／<c>charge</c>／
/// <c>repeatState</c> 等在技能系统搬进来时再补。
/// </summary>
public sealed class CombatAction
{
    public required Combatant Caster { get; set; }

    public Combatant? Target { get; set; }

    /// <summary>本次动作的朝向：出手前按目标转过去，或者保持当前朝向。</summary>
    public required string Facing { get; set; }

    public ResolvedBasicAttack? BasicAttack { get; init; }
}

/// <summary>
/// 游戏规则只依赖实体查询、移动和动作表现；场景提供具体实现。
/// 这是原版 <c>CombatPort</c> 的普攻子集——技能、法力、范围接触等钩子在技能系统落地时再加。
/// </summary>
public interface ICombatPort
{
    Combatant? Actor(string id);

    IReadOnlyList<Combatant> Candidates();

    /// <summary>世界被冻结时（演出、菜单暂停等）不推进动作。</summary>
    bool IsPaused() => false;

    string Facing();

    void MoveToward(Vec2 position);

    void Stop();

    bool CanStand(Vec2 position);

    /// <summary>
    /// 开始播放一个动作。表现层拿到 <paramref name="frame"/> 后按逻辑帧逐帧回调
    /// （原版同样是逻辑帧驱动：每 60 毫秒一帧，命中按帧号触发）。
    /// 返回取消回调，控制器中断动作时调用。
    /// </summary>
    Action Play(CombatAction action, Action<int> frame, Action complete);

    /// <summary>一次命中：谁打谁、用哪只手。</summary>
    void Contact(string casterId, string targetId, string hand);

    /// <summary>接近结束时目标是否还算有效（原版 <c>canFinishApproach</c>）。</summary>
    bool CanFinishApproach(string targetId) => true;

    /// <summary>清掉这一角色身上的表现层特效（原版 <c>clearEffects</c>）；没有特效层时是空操作。</summary>
    void ClearEffects()
    {
    }
}

/// <summary>动作阶段。原版 <c>CombatSnapshot['state']</c>。</summary>
public enum CombatState
{
    Idle,
    Approaching,
    Attacking,
}

/// <summary>
/// 战斗动作控制器（原版 <c>CombatController</c> 的普攻部分）。
///
/// 职责边界与原版一致：只决定「打谁、走到多近、每帧派发什么」，不推进时钟
/// （<see cref="CombatClock"/> 在场景侧）、不算伤害（<see cref="HitResolver"/>）、不画图（port）。
/// 技能（<c>request</c> 带 skill、units 派发、连射、冲锋、背后瞬移）尚未迁移，
/// 对应分支在技能系统那一轮补进同一个类。
/// </summary>
public sealed class CombatController
{
    private readonly ICombatPort _port;
    private readonly string _casterId;

    private ResolvedBasicAttack? _basic;
    private CombatState _state = CombatState.Idle;
    private Active? _active;
    private string? _selectedId;
    private Action? _cancelPlayback;
    private int _generation;

    private sealed class Active
    {
        public string? TargetId;
        public bool TurnToTarget;
        public bool Approached;
    }

    public CombatController(string casterId, ResolvedBasicAttack? basic, ICombatPort port)
    {
        _casterId = casterId;
        _basic = basic;
        _port = port;
    }

    /// <summary>普攻规则换了（换武器、攻速变了）就重设；正在进行的动作会被取消。</summary>
    public void SetBasicAttack(ResolvedBasicAttack basic)
    {
        Cancel();
        _basic = basic;
    }

    public CombatState State => _state;

    /// <summary>原版 <c>snapshot()</c>：当前阶段、选中目标与冷却表。冷却存储未迁，表恒空。</summary>
    public CombatSnapshot Snapshot() => new()
    {
        State = _state switch
        {
            CombatState.Approaching => "approaching",
            CombatState.Attacking => "attacking",
            _ => "idle",
        },
        TargetId = _selectedId,
        Cooldowns = new Dictionary<string, long>(),
    };

    /// <summary>只读当前选中的目标（界面上高亮的那一个）。</summary>
    public string? SelectedTargetId => _selectedId;

    /// <summary>当前动作的目标；没在动作中时为 <c>null</c>。</summary>
    public string? ActiveTargetId => _state == CombatState.Idle ? null : _active?.TargetId;

    /// <summary>只选择目标；不会走近或出手。</summary>
    public bool SelectTarget(string targetId)
    {
        var caster = _port.Actor(_casterId);
        var target = _port.Actor(targetId);
        if (caster is null || target is null || caster.Team == target.Team || !CanTargetCombatant(caster, target))
            return false;

        Cancel();
        _selectedId = targetId;
        return true;
    }

    /// <summary>
    /// 方向键移动会清掉当前目标（原版 <c>CHAR_SetTarget(ch,0)</c>）：
    /// 下一次普攻在攻击范围内重新选敌，而不是追回原目标。
    /// </summary>
    public void ClearSelection() => _selectedId = null;

    /// <summary>
    /// 请求一次普攻。返回原版那几种结果，调用方据此决定要不要提示。
    /// </summary>
    public string RequestTarget(string? targetId = null, bool turnToTarget = true)
    {
        if (_state != CombatState.Idle) return "busy";

        var caster = _port.Actor(_casterId);
        if (caster is null) return "busy";

        var profile = _basic;
        if (profile is null) return "no-target";

        var previousId = targetId ?? _selectedId;
        var previous = previousId is null ? null : _port.Actor(previousId);

        // 已选目标仍然可用就沿用它；否则在选敌半径内按评分挑一个（距离优先，正前方加分）。
        var target = previous is not null && previous.Team != caster.Team && CanTargetCombatant(caster, previous)
            ? previous
            : previousId is null
                ? _port.Candidates()
                    .Where(actor => actor.Team != caster.Team && CanTargetCombatant(caster, actor))
                    .Select(actor => (Actor: actor,
                        Score: BasicAttackRules.TargetScore(caster.Position, actor.Position, _port.Facing(),
                            profile.SearchRadiusPx)))
                    .Where(candidate => candidate.Score > 0f)
                    .OrderByDescending(candidate => candidate.Score)
                    .Select(candidate => candidate.Actor)
                    .FirstOrDefault()
                : null;

        if (target is null) return "no-target";

        _active = new Active { TargetId = target.Id, TurnToTarget = turnToTarget };
        _selectedId = target.Id;
        _state = CombatState.Approaching;
        return Approach() ?? "started";
    }

    /// <summary>目标离场：清引用；动作中的目标没了就整段取消。</summary>
    public void TargetRemoved(string targetId)
    {
        var selected = _selectedId == targetId;
        var active = _active?.TargetId == targetId;
        if (!selected && !active) return;

        if (active)
        {
            Cancel();
            return;
        }

        _selectedId = null;
    }

    /// <summary>每个逻辑帧调一次：清掉失效的目标，再推进「接近」。</summary>
    public void Update()
    {
        var caster = _port.Actor(_casterId);
        if (_selectedId is not null)
        {
            var selected = _port.Actor(_selectedId);
            if (selected is null || caster is null || !CanTargetCombatant(caster, selected))
                _selectedId = null;
        }

        Approach();
    }

    /// <summary>
    /// 距离还差得远就继续走近；进入射程就停下出手。
    /// 返回 <c>null</c> 表示已经正常进入出手流程。
    /// </summary>
    private string? Approach()
    {
        if (_state != CombatState.Approaching || _active is null) return null;

        var caster = _port.Actor(_casterId);
        var target = _active.TargetId is null ? null : _port.Actor(_active.TargetId);
        if (caster is null || (_active.TargetId is not null && (target is null || !CanTargetCombatant(caster, target))))
        {
            Cancel();
            return "no-target";
        }

        var profile = _basic;
        if (profile is null)
        {
            Cancel();
            return "no-target";
        }

        if (target is not null &&
            BasicAttackRules.AttackDistance(caster.Position, caster.Bounds, target.Position, target.Bounds) >
            profile.ApproachDistanceUnits)
        {
            _active.Approached = true;
            _port.MoveToward(target.Position);
            return null;
        }

        if (target is not null && _active.Approached && !_port.CanFinishApproach(target.Id))
        {
            Cancel();
            return "no-target";
        }

        _port.Stop();
        _state = CombatState.Attacking;
        BeginPlayback(target);
        return null;
    }

    /// <summary>进入出手：定好朝向，把动作交给表现层，并按逻辑帧结算命中。</summary>
    private void BeginPlayback(Combatant? target)
    {
        var attack = _basic;
        var caster = _port.Actor(_casterId);
        if (attack is null || caster is null)
        {
            Cancel();
            return;
        }

        var action = new CombatAction
        {
            Caster = caster,
            Target = target,
            Facing = target is not null && (_active?.TurnToTarget ?? true)
                ? BasicAttackRules.FaceTarget(caster.Position, target.Position)
                : _port.Facing(),
            BasicAttack = attack,
        };

        var generation = ++_generation;
        var lastFrame = -1;
        var contacted = new HashSet<(string, string)>();

        void Frame(int index)
        {
            if (generation != _generation || _state != CombatState.Attacking) return;

            // 补上被跳过的动画通知，每个逻辑帧只结算一次。
            for (var next = lastFrame + 1; next <= index; next += 1)
            {
                if (generation != _generation) return;

                var live = _port.Actor(_casterId);
                if (live is null)
                {
                    Cancel();
                    return;
                }

                action.Caster = live;
                action.Target = _active?.TargetId is null ? null : _port.Actor(_active.TargetId);
                if (action.Target is not null && !CanTargetCombatant(live, action.Target))
                {
                    TargetRemoved(action.Target.Id);
                    action.Target = null;
                    if (generation != _generation) return;
                }

                foreach (var hand in BasicAttackRules.StrikesAtFrame(attack, next))
                {
                    if (action.Target is null) continue;

                    var source = _port.Actor(_casterId);
                    var recipient = _port.Actor(action.Target.Id);
                    if (source is null || recipient is null) continue;
                    if (!CanTargetCombatant(source, recipient)) continue;
                    if (source.Id == recipient.Id || source.Team == recipient.Team) continue;
                    if (!contacted.Add((recipient.Id, hand))) continue;

                    _port.Contact(source.Id, recipient.Id, hand);
                }
            }

            lastFrame = Math.Max(lastFrame, index);
        }

        _cancelPlayback = _port.Play(action, Frame, () =>
        {
            if (generation != _generation) return;
            _cancelPlayback?.Invoke();
            _cancelPlayback = null;
            _state = CombatState.Idle;
            _active = null;
            _port.Stop();
        });

        Frame(0);
    }

    /// <summary>
    /// 成功的一次反应会改写当前目标，但不打断正在播放的动作（原版 <c>setReactionTarget</c>）。
    /// </summary>
    public void SetReactionTarget(string targetId) => _selectedId = targetId;

    /// <summary>动作恢复只还原目标；冷却截止帧由会话里的冷却存储恢复。</summary>
    public void RestoreState(CombatSnapshot snapshot)
    {
        Cancel();
        _selectedId = snapshot.TargetId;
    }

    /// <summary>原版 <c>reset</c>：清动作、清目标并清冷却。冷却存储未迁，只做前两件。</summary>
    public void Reset() => Cancel(true);

    public void Cancel(bool clearEffects = false, bool clearTarget = true)
    {
        if (_state == CombatState.Idle && (!clearTarget || _selectedId is null) && !clearEffects) return;

        _generation += 1;
        _cancelPlayback?.Invoke();
        _cancelPlayback = null;
        _state = CombatState.Idle;
        _active = null;
        if (clearTarget) _selectedId = null;
        _port.Stop();
        if (clearEffects) _port.ClearEffects();
    }

    /// <summary>原版 <c>dispose</c>：取消一切并释放订阅。这里没有订阅，只做取消。</summary>
    public void Dispose() => Cancel(true);

    /// <summary>
    /// 隐身只影响敌对选取；盟友和自身仍可获得治疗及增益。
    /// 状态系统未迁时 <see cref="Combatant.States"/> 恒空，因此始终可选。
    /// </summary>
    public static bool CanTargetCombatant(Combatant source, Combatant target) =>
        CombatStateRules.Capabilities(target.States, source.Team != target.Team).CanTarget;
}
