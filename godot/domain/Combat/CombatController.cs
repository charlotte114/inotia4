using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 参与动作的一方：身份、阵营、位置、碰撞盒与朝向。
/// 对应原版 <c>Combatant</c>；<c>states</c> 那一组状态键由状态系统写入。
/// </summary>
public sealed record Combatant(
    string Id,
    string Team,
    Vec2 Position,
    CollisionBox Bounds,
    string? Facing = null,
    IReadOnlyList<string>? States = null) : IPlacedRect;

/// <summary>
/// 一次状态快照。原版 <c>CombatSnapshot</c>：选中目标、动作阶段与尚未到点的冷却。
/// </summary>
public sealed record CombatSnapshot
{
    public required string State { get; init; }

    public string? TargetId { get; init; }

    public IReadOnlyDictionary<string, Cooldown> Cooldowns { get; init; } =
        new Dictionary<string, Cooldown>();
}

/// <summary>已接受的当前动作；目标来自动作本身，而不是界面上保留的选中对象。</summary>
public sealed record ActiveCombatAction(string State, string? TargetId, SkillPlayback? Skill);

/// <summary>
/// 一次动作要用的技能：目录里的动作、等级、法力消耗与四向动画名。
/// 对应原版 <c>ActionPlayback['skill']</c>。
/// </summary>
public sealed record SkillPlayback(
    string Id,
    SkillAction Action,
    int? Level = null,
    int? ManaCost = null,
    IReadOnlyDictionary<string, string>? Clips = null);

/// <summary>被「捕获目标」事件记下的一批目标与它们当时的位置。</summary>
public sealed record CapturedTarget(string Id, Vec2 Position);

/// <summary>
/// 一次已经接受的动作。普攻用 <see cref="BasicAttack"/>，技能用 <see cref="Skill"/>，
/// 两者可以同时带着（技能动作里也保留施法者的普攻，供表现层取挥击槽）。
/// </summary>
public sealed class CombatAction
{
    /// <summary>连射的整击边界状态；只有带 <c>repeat</c> 的技能才有。</summary>
    public SkillActionRules.SkillRepeatState? RepeatState { get; set; }

    public List<CapturedTarget>? CapturedTargets { get; set; }

    public ChargePlan? Charge { get; set; }

    public required Combatant Caster { get; set; }

    public Combatant? Target { get; set; }

    /// <summary>本次动作的朝向：出手前按目标转过去，或者保持当前朝向。</summary>
    public required string Facing { get; set; }

    public SkillPlayback? Skill { get; set; }

    public ResolvedBasicAttack? BasicAttack { get; init; }

    /// <summary>
    /// 动画缺失时的等待帧数（原版 <c>action.basicAttackWait.durationFrames</c>）。
    /// 非 <c>null</c> 时这一动作只占时间，不派发帧内容也不结算命中。
    /// </summary>
    public int? BasicAttackWait { get; init; }

    /// <summary>普通普攻每个逻辑帧读取当前攻速；1000 为基础值，固定动画及主动技能不消费。
    /// 原版由表现层的 <c>play</c> 在动作开始时塞进去（<c>action.getAttackSpeedRate = () =&gt; …</c>）。</summary>
    public Func<int>? GetAttackSpeedRate { get; set; }

    /// <summary>
    /// 普攻挥击用哪条模板（<see cref="CombatController.AttackCycleClips"/> 里的片段键）。
    /// 原版连击槽在动作 5→6→7 间轮换（(slot+1)%3，上次动作不是普攻就归零），三条模板
    /// 各配一条挥击动画、与朝向无关；<c>null</c> 时按朝向取（技能等非普攻路径）。
    /// </summary>
    public string? SwingVariant { get; set; }
}

/// <summary>
/// 出手前选定的普攻：要么是一份可播的普攻，要么是「动画缺失」——后者只占一段时间，
/// 不出手也不结算（原版 <c>BasicAttackSelection = ResolvedBasicAttack | BasicAttackWait</c>）。
/// </summary>
public sealed class BasicAttackSelection
{
    private BasicAttackSelection(ResolvedBasicAttack? attack, int? waitFrames)
    {
        Attack = attack;
        WaitFrames = waitFrames;
    }

    public ResolvedBasicAttack? Attack { get; }

    /// <summary>动画缺失时的等待帧数；非 <c>null</c> 就是这个分支。</summary>
    public int? WaitFrames { get; }

    public static BasicAttackSelection Of(ResolvedBasicAttack attack) => new(attack, null);

    public static BasicAttackSelection Wait(int durationFrames) => new(null, durationFrames);
}

/// <summary>一次命中：谁打谁、用哪只手、是不是技能。</summary>
public sealed record AttackContact(
    string CasterId,
    string TargetId,
    string? SkillId = null,
    string? Hand = null,
    ResolvedBasicAttack? BasicAttack = null);

/// <summary>范围普攻的接触：没有单一目标，由场景自己收集。</summary>
public sealed record BasicAreaContact(string CasterId, ResolvedBasicAttack BasicAttack);

/// <summary>
/// 一个「执行单元」事件在表现层的落地对象。同一个对象被问两次时必须给同一份结果，
/// 所以结果直接挂在对象上（原版用 WeakMap 做同样的事）。
/// </summary>
public sealed class SkillUnitsArrival
{
    public required UnitsEvent Event { get; init; }

    public string? SelectedTargetId { get; init; }

    public Vec2? ImpactCenter { get; set; }

    internal List<ResolvedSkillUnit>? Results { get; set; }
}

public delegate IReadOnlyList<ResolvedSkillUnit> SkillUnitsReady(SkillUnitsArrival arrival);

/// <summary>「多近能出手、选敌半径多大」的共同形状：普攻规则与技能动作都有。</summary>
public interface IApproachProfile
{
    int ApproachDistanceUnits { get; }

    float SearchRadiusPx { get; }
}

/// <summary>
/// 游戏规则只依赖实体查询、移动和动作表现；场景提供具体实现。
/// 这是原版 <c>CombatPort</c> 的完整接口：普攻、技能、法力、状态与单元结算。
/// </summary>
public interface ICombatPort
{
    /// <summary>这名角色自己的冷却视图（原版 <c>port.cooldowns</c>）。</summary>
    IActorCooldownPort Cooldowns => AlwaysReadyCooldownPort.Instance;

    /// <summary>
    /// 一次技能动作第一次真的有单元落地（原版在 <c>frame()</c> 里调 <c>audio.playerSkill</c>）。
    /// 已经按「动作自带音效就不出声」筛过一遍，实现方只管播。
    /// </summary>
    void SkillSounded(SkillPlayback skill) { }

    /// <summary>世界被冻结时（演出、菜单暂停等）不推进动作。</summary>
    bool IsPaused() => false;

    /// <summary>手动技能能否接管当前动作；缺省按「是否需要副手盾」判断。</summary>
    bool CanSelectSkill(SkillPlayback skill) => string.IsNullOrEmpty(skill.Action.RequiredOffhand);

    Combatant? Actor(string id);

    IReadOnlyList<Combatant> Candidates();

    /// <summary>即时生命值仍为正；伤害链尚未清理的零生命角色也返回 false。</summary>
    bool IsAlive(string id) => true;

    /// <summary>三队伍槽（主角与两名佣兵）；缺省表示这个世界里没有队伍。</summary>
    IReadOnlyList<PartyBuffSlot?>? PartySlots() => null;

    /// <summary>该角色当前的原版距离单位射程加成（狙击）；0 表示没有加成。</summary>
    int RangeBonusUnits(string id) => 0;

    /// <summary>治疗选人的原版评分，越低越优先；<c>null</c> 表示不参与治疗候选。</summary>
    int? HealScore(string id) => null;

    /// <summary>原版角色池候选（三队伍槽与同阵营召唤物）；缺省时只用三队伍槽。</summary>
    IReadOnlyList<HealSlot>? HealCandidates() => null;

    string Facing();

    void MoveToward(Vec2 position);

    /// <summary>
    /// 自定义接近方式（敌人 AI 会走寻路）。返回 <c>false</c> 表示这一帧走不到，
    /// 返回 <c>null</c> 表示「已受理、不用再调 <see cref="MoveToward"/>」。
    /// </summary>
    bool? ApproachTarget(Combatant target, int range) => null;

    /// <summary>接近结束时目标是否还算有效（原版 <c>canFinishApproach</c>）。</summary>
    bool CanFinishApproach(string targetId) => true;

    /// <summary>出手前替换普攻（双持、战栗的狂气）；缺省用原来的那份。</summary>
    BasicAttackSelection SelectBasicAttack(ResolvedBasicAttack normal) => BasicAttackSelection.Of(normal);

    void Stop();

    /// <summary>足底能否站住；<paramref name="clearanceActorId"/> 指定的角色不参与占位。</summary>
    bool CanStand(Vec2 position, string? clearanceActorId = null);

    /// <summary>强制位移的整盒判定；<c>null</c> 表示没有这个能力（此时拒绝强制位移）。</summary>
    bool? CanPlaceBody(Vec2 position, string? clearanceActorId = null) => null;

    /// <summary>可达性（世界地图是否连通）；<c>null</c> 表示不检查。</summary>
    bool? CanReach(Vec2 position) => null;

    /// <summary>地图边界；背后瞬移的横向搜索要用。</summary>
    Rect? NavigationBounds() => null;

    /// <summary>强制位移落位；<paramref name="clearanceActorId"/> 指定的角色不参与占位。</summary>
    void Relocate(Vec2 position, string? clearanceActorId = null)
    {
    }

    void Face(string direction)
    {
    }

    /// <summary>
    /// 开始播放一个动作。表现层拿到 <paramref name="frame"/> 后按逻辑帧逐帧回调
    /// （原版同样是逻辑帧驱动：每 60 毫秒一帧，命中按帧号触发）。
    /// 返回取消回调，控制器中断动作时调用。
    /// </summary>
    Action Play(CombatAction action, Action<int> frame, Action complete);

    /// <summary>
    /// 派发某一逻辑帧的表现与结算：普攻的挥击／命中、技能的事件与单元。
    /// 原版 <c>port.frame</c>；与 <see cref="Play"/> 分开，是因为前者管时间、后者管内容。
    /// </summary>
    void Frame(
        CombatAction action,
        int index,
        Action<string, string?> contact,
        SkillUnitsReady unitsReady,
        Action? areaContact = null);

    /// <summary>一次命中：谁打谁、用哪只手、是不是技能。</summary>
    void Contact(AttackContact contact);

    /// <summary>范围普攻的接触（以自身为中心收集敌人）。</summary>
    void AreaContact(BasicAreaContact contact)
    {
    }

    /// <summary>结算一个单元（由效果解释器接管）。</summary>
    SkillUnitOutcome Unit(SkillUnitHit hit) => SkillUnitOutcome.Skipped;

    /// <summary>单元对应的数值公式准备（每批目标准备一次）。</summary>
    PreparedDamage? PrepareUnit(SkillUnitStart start) => null;

    /// <summary>把一次单元序列包进作用域（原版用于合并通知）。</summary>
    void RunUnitSequence(Action work) => work();

    /// <summary>每个单元的结果回来一次，表现层据此播反馈。</summary>
    void UnitFeedback(SkillUnitHit hit, SkillUnitOutcome outcome, SkillEffectCue cue)
    {
    }

    /// <summary>这门技能的法力消耗；<c>null</c> 表示用技能自带的 <c>manaCost</c>。</summary>
    int? ManaCost(SkillPlayback skill) => skill.ManaCost;

    bool CanSpendMana(int cost) => true;

    bool SpendMana(int cost) => true;

    /// <summary>清掉这一角色身上的表现层特效（原版 <c>clearEffects</c>）。</summary>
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
/// 战斗动作控制器（原版 <c>src/domain/combat.ts</c> 的 <c>CombatController</c>，整文件）。
///
/// 职责边界与原版一致：只决定「打谁、走到多近、每帧派发什么」，不推进时钟
/// （<see cref="CombatClock"/> 在场景侧）、不算伤害（<see cref="HitResolver"/>）、不画图（port）。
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
    private readonly List<Action<CombatSnapshot>> _listeners = [];

    /// <summary>连击槽：连续普攻在三条挥击模板间轮换（原版动作 5→6→7，(slot+1)%3）。</summary>
    private int _attackSlot;

    /// <summary>上一个动作是不是普攻；中间插了技能等其他动作就重新从第 0 条起。</summary>
    private bool _lastActionWasAttack;

    /// <summary>
    /// 连击槽 → 挥击片段键。导出的挥击特效把三条模板错标成了四个朝向——每套挥击素材里
    /// east 与 west 是逐字节相同的同一份文件，加上 south、north 正好三条不同的挥击动画，
    /// 对应原版三份普攻模板（<c>CHAR_SetAction</c> 的动作 5→6→7 循环）：按连续平A次数
    /// 轮换、与朝向无关。这里按 横斩／下斩／上斩 的顺序取用。
    /// </summary>
    public static readonly string[] AttackCycleClips = ["east", "south", "north"];

    private sealed class Active
    {
        public SkillPlayback? Skill;
        public string? TargetId;
        public bool TurnToTarget;
        public bool Approached;
        public ResolvedBasicAttack? BasicAttack;

        /// <summary>动画缺失时的等待帧数（原版 <c>active.basicAttackWait</c>）。</summary>
        public int? BasicAttackWait;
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

    /// <summary>原版 <c>snapshot()</c>：当前阶段、选中目标与冷却表。</summary>
    public CombatSnapshot Snapshot() => new()
    {
        State = _state switch
        {
            CombatState.Approaching => "approaching",
            CombatState.Attacking => "attacking",
            _ => "idle",
        },
        TargetId = _selectedId,
        Cooldowns = _port.Cooldowns.Snapshot(),
    };

    /// <summary>只读动作阶段；不构造冷却快照，供每帧只判断状态的调用方使用。</summary>
    public CombatState ActionState() => _state;

    /// <summary>只读当前选中的目标；语义与 <c>Snapshot().TargetId</c> 相同。</summary>
    public string? SelectedTargetId => _selectedId;

    /// <summary>
    /// 正在放主动技能（含技能的自动接近）：原版 <c>castingSkill</c>／<c>activeAction()?.skill</c>。
    /// 摇杆打不断技能，移动输入在这段时间整段跳过。
    /// </summary>
    public bool IsCastingSkill => _active?.Skill is not null && _state != CombatState.Idle;

    /// <summary>当前动作的目标；没在动作中时为 <c>null</c>。</summary>
    public string? ActiveTargetId => _state == CombatState.Idle ? null : _active?.TargetId;

    public ActiveCombatAction? ActiveAction() => _active is null || _state == CombatState.Idle
        ? null
        : new ActiveCombatAction(_state == CombatState.Approaching ? "approaching" : "attacking",
            _active.TargetId, _active.Skill);

    /// <summary>动作恢复只还原目标；冷却截止帧由会话里的冷却存储恢复。</summary>
    public void RestoreState(CombatSnapshot snapshot)
    {
        Cancel(true);
        _selectedId = snapshot.TargetId;
        Publish();
    }

    public Action Subscribe(Action<CombatSnapshot> listener)
    {
        _listeners.Add(listener);
        listener(Snapshot());
        return () => _listeners.Remove(listener);
    }

    private void Publish()
    {
        if (_listeners.Count == 0) return;
        var value = Snapshot();
        foreach (var listener in _listeners.ToList()) listener(value);
    }

    /// <summary>只选择目标；不会走近或出手。</summary>
    public bool SelectTarget(string targetId)
    {
        var caster = _port.Actor(_casterId);
        var target = _port.Actor(targetId);
        if (caster is null || target is null || caster.Team == target.Team || !CanTargetCombatant(caster, target))
            return false;

        Cancel();
        _selectedId = targetId;
        Publish();
        return true;
    }

    /// <summary>
    /// 成功的一次反应会改写当前目标，但不打断正在播放的动作（原版 <c>setReactionTarget</c>）。
    /// </summary>
    public void SetReactionTarget(string targetId)
    {
        _selectedId = targetId;
        Publish();
    }

    /// <summary>
    /// 方向键移动会清掉当前目标（原版 <c>CHAR_SetTarget(ch,0)</c>）：
    /// 下一次普攻在攻击范围内重新选敌，而不是追回原目标。自动接近不清目标。
    /// </summary>
    public void ClearSelection()
    {
        if (_selectedId is null) return;
        _selectedId = null;
        Publish();
    }

    /// <summary>请求一次普攻。</summary>
    public string RequestTarget(string? targetId = null, bool turnToTarget = true) =>
        RequestAction(null, targetId, turnToTarget);

    /// <summary>请求一次动作（技能为空就是普攻）。</summary>
    public string Request(SkillPlayback? skill = null, string? targetId = null, bool turnToTarget = true) =>
        RequestAction(skill, targetId, turnToTarget);

    /// <summary>手动技能可以接管普攻；主动技能之间仍按当前动作完成后再接受输入。</summary>
    public bool CanSelectSkill(SkillPlayback skill) => _port.CanSelectSkill(skill);

    public string RequestManualSkill(SkillPlayback skill, string? targetId = null, bool turnToTarget = true) =>
        RequestAction(skill, targetId, turnToTarget, true);

    /// <summary>已经由规则触发的受命动作，沿用其起手资格。</summary>
    public string RequestTriggeredAction(SkillPlayback skill, string? targetId = null, bool turnToTarget = true) =>
        RequestAction(skill, targetId, turnToTarget, false, true);

    private string RequestAction(
        SkillPlayback? skill, string? targetId, bool turnToTarget, bool interruptBasic = false,
        bool triggered = false)
    {
        if (_port.IsPaused()) return "busy";
        if (skill is not null && !triggered && !CanSelectSkill(skill)) return "unavailable";

        var replaceBasic = interruptBasic && _active is not null && _active.Skill is null;
        if (_state != CombatState.Idle && !replaceBasic) return "busy";

        var manaCost = skill is null ? null : _port.ManaCost(skill) ?? skill.ManaCost;
        if (manaCost is not null and not 0 && !_port.CanSpendMana(manaCost.Value)) return "no-mana";
        if (skill is not null && !_port.Cooldowns.IsReady(skill.Id)) return "cooldown";

        var caster = _port.Actor(_casterId);
        if (caster is null || !CombatStateRules.Capabilities(caster.States).CanAct) return "busy";

        IApproachProfile? profile = skill is not null ? skill.Action : _basic;
        if (profile is null) return "no-target";

        var wanted = skill is null || SkillActionRules.NeedsTarget(skill.Action);
        var previousId = targetId ?? _selectedId;
        var previous = previousId is null ? null : _port.Actor(previousId);
        var enemies = _port.Candidates()
            .Where(actor => actor.Team != caster.Team && CanTargetCombatant(caster, actor))
            .ToList();

        // 狙击这类被动的射程加成同时放宽起手搜索与追近距离；单元范围另由 cue 自己的加成处理。
        var rangeBonus = _port.RangeBonusUnits(_casterId);
        Combatant? target = null;
        if (wanted)
        {
            if (previous is not null && previous.Team != caster.Team && CanTargetCombatant(caster, previous))
                target = previous;
            else if (targetId is null)
                target = enemies
                    .Select(actor => (Actor: actor,
                        Score: BasicAttackRules.TargetScore(caster.Position, actor.Position, _port.Facing(),
                            profile.SearchRadiusPx + rangeBonus * 8)))
                    .Where(item => item.Score > 0f)
                    .OrderByDescending(item => item.Score)
                    .Select(item => item.Actor)
                    .FirstOrDefault();
        }

        if (target is not null &&
            BasicAttackRules.AttackDistance(caster.Position, caster.Bounds, target.Position, target.Bounds) >
            profile.ApproachDistanceUnits + rangeBonus &&
            !CombatStateRules.Capabilities(caster.States).CanAutoApproach)
            return "busy";

        if (replaceBasic) Cancel(false, false);
        if (wanted && target is null) return "no-target";

        _active = new Active { Skill = skill, TargetId = target?.Id, TurnToTarget = turnToTarget };
        if (target is not null) _selectedId = target.Id;
        _state = CombatState.Approaching;
        Publish();
        return Approach() ?? "started";
    }

    /// <summary>目标离场先清引用；连射在下次发箭时结束，其他技能按自身动作继续。</summary>
    public void TargetRemoved(string targetId)
    {
        var selected = _selectedId == targetId;
        var active = _active?.TargetId == targetId;
        if (!selected && !active) return;

        if (active && _state == CombatState.Attacking &&
            (_active?.Skill is not null || _active?.BasicAttack?.Definition.Targeting is not null ||
             _active?.BasicAttackWait is not null))
        {
            _active!.TargetId = null;
            if (selected) _selectedId = null;
            Publish();
            return;
        }

        if (active)
        {
            Cancel(true);
            return;
        }

        _selectedId = null;
        Publish();
    }

    /// <summary>每个逻辑帧调一次：清掉失效的目标，再推进「接近」。</summary>
    public void Update()
    {
        if (_port.IsPaused()) return;

        var caster = _port.Actor(_casterId);
        var selected = _selectedId is null ? null : _port.Actor(_selectedId);
        if (_selectedId is not null &&
            (selected is null || caster is null || !CanTargetCombatant(caster, selected)))
            TargetRemoved(_selectedId);

        if (caster is not null && !CombatStateRules.Capabilities(caster.States).CanAct)
        {
            Cancel(false, false);
            return;
        }

        if (_state == CombatState.Attacking && _active?.Skill is not null && _active.TargetId is not null &&
            _port.Actor(_active.TargetId) is null)
            TargetRemoved(_active.TargetId);

        Approach();
    }

    /// <summary>
    /// 技能强制位移按身体整盒落位。没有整盒查询时**拒绝位移**，不退回窄足底——
    /// 脚点可站但身体压墙的落点会把角色放进墙里。
    /// </summary>
    private bool CanRelocateTo(Vec2 position, string? clearanceActorId = null) =>
        _port.CanPlaceBody(position, clearanceActorId) ?? false;

    /// <summary>
    /// 距离还差得远就继续走近；进入射程就停下出手。
    /// 返回 <c>null</c> 表示已经正常进入出手流程。
    /// </summary>
    private string? Approach()
    {
        if (_state != CombatState.Approaching || _active is null) return null;

        var caster = _port.Actor(_casterId);
        var target = _active.TargetId is null ? null : _port.Actor(_active.TargetId);
        if (caster is null || !CombatStateRules.Capabilities(caster.States).CanAct ||
            (_active.TargetId is not null && (target is null || !CanTargetCombatant(caster, target))))
        {
            Cancel();
            return null;
        }

        var skill = _active.Skill;
        IApproachProfile? profile = skill is not null ? skill.Action : _basic;
        if (profile is null)
        {
            Cancel();
            return null;
        }

        if (target is not null &&
            BasicAttackRules.AttackDistance(caster.Position, caster.Bounds, target.Position, target.Bounds) >
            profile.ApproachDistanceUnits + _port.RangeBonusUnits(_casterId))
        {
            if (!CombatStateRules.Capabilities(caster.States).CanAutoApproach)
            {
                Cancel(false, false);
                return null;
            }

            _active.Approached = true;
            var handled = _port.ApproachTarget(target, profile.ApproachDistanceUnits);
            if (handled == false) Cancel();
            else if (handled is null) _port.MoveToward(target.Position);
            return null;
        }

        if (target is not null && _active.Approached && !_port.CanFinishApproach(target.Id))
        {
            Cancel();
            return null;
        }

        var charge = skill?.Action.Charge is { } chargeDefinition && target is not null
            ? TargetCharge.Plan(caster, target, chargeDefinition, point => CanRelocateTo(point))
            : (ChargePlan?)null;
        if (skill?.Action.Charge is not null && charge is null)
        {
            Cancel();
            return "no-target";
        }

        var manaCost = skill is null ? null : _port.ManaCost(skill) ?? skill.ManaCost;
        if (manaCost is not null and not 0 && !_port.SpendMana(manaCost.Value))
        {
            Cancel();
            return "no-mana";
        }

        _port.Stop();
        _state = CombatState.Attacking;
        if (skill is not null) _port.Cooldowns.Start(skill.Id, skill.Action.CooldownFrames);
        Publish();

        // 出手前允许场景替换普攻（双持、战栗的狂气）；技能动作里也带上施法者的普攻。
        // 选成「动画缺失」时这一定不算命中：普攻留空、只记等待帧数。
        var selection = skill is null && _basic is not null
            ? _port.SelectBasicAttack(_basic)
            : _basic is null ? null : BasicAttackSelection.Of(_basic);
        var basicAttack = selection?.Attack;
        _active.BasicAttack = basicAttack;
        _active.BasicAttackWait = selection?.WaitFrames;

        // 连击槽：连续普攻时三条挥击模板轮着播（原版 CHAR_SetAction 的动作 5→6→7），
        // 中间插了非普攻动作就归零；与朝向无关，挥击不随朝向转向。
        string? swingVariant = null;
        if (skill is null && basicAttack is not null)
        {
            _attackSlot = _lastActionWasAttack ? (_attackSlot + 1) % AttackCycleClips.Length : 0;
            swingVariant = AttackCycleClips[_attackSlot];
            _lastActionWasAttack = true;
        }
        else if (skill is not null)
        {
            _lastActionWasAttack = false;
        }

        var action = new CombatAction
        {
            Caster = caster,
            Target = target,
            Skill = skill,
            Charge = charge,
            BasicAttack = basicAttack,
            BasicAttackWait = selection?.WaitFrames,
            SwingVariant = swingVariant,
            Facing = target is not null && _active.TurnToTarget
                ? BasicAttackRules.FaceTarget(charge?.Destination ?? caster.Position, target.Position)
                : _port.Facing(),
        };
        if (skill?.Action.Repeat?.RequiresLivingTarget == true)
            action.RepeatState = new SkillActionRules.SkillRepeatState();

        BeginPlayback(action, skill);
        return null;
    }

    /// <summary>进入出手：按逻辑帧派发动作内容，直到表现层回调 complete。</summary>
    private void BeginPlayback(CombatAction action, SkillPlayback? skill)
    {
        var generation = ++_generation;
        var lastFrame = -1;
        var areaContacted = false;

        void Frame(int index)
        {
            if (generation != _generation || _state != CombatState.Attacking || _port.IsPaused()) return;

            // 补上被跳过的动画通知，每个逻辑帧只结算一次。
            for (var next = lastFrame + 1; next <= index; next += 1)
            {
                if (generation != _generation) return;

                var live = _port.Actor(_casterId);
                if (live is null || !CombatStateRules.Capabilities(live.States).CanAct)
                {
                    Cancel(false, false);
                    return;
                }

                if (action.Charge is { } plan && skill?.Action.Charge is { } chargeDefinition)
                {
                    if (next == 0 && plan.Close)
                    {
                        // 贴身冲锋沿着面向冲刺；终点被墙或其他人挡住时，退到这一段里
                        // 最远的可站点，而不是整段跳过——冲刺应停在障碍/地图边界前。
                        var distance = Math.Max(0, (int)Math.Round(chargeDefinition.LungeDistancePx));
                        var dx = action.Facing == "east" ? 1 : action.Facing == "west" ? -1 : 0;
                        var dy = action.Facing == "south" ? 1 : action.Facing == "north" ? -1 : 0;
                        for (var step = distance; step >= 1; step -= 1)
                        {
                            var lunge = new Vec2(plan.Destination.X + dx * step, plan.Destination.Y + dy * step);
                            if (!CanRelocateTo(lunge)) continue;
                            _port.Relocate(lunge);
                            break;
                        }
                    }
                    else if (next == chargeDefinition.ArrivalFrame)
                    {
                        _port.Relocate(plan.Destination);
                    }

                    live = _port.Actor(_casterId) ?? live;
                }

                action.Caster = live;
                action.Target = _active?.TargetId is null ? null : _port.Actor(_active.TargetId);
                if (action.Target is not null && !CanTargetCombatant(live, action.Target))
                {
                    TargetRemoved(action.Target.Id);
                    action.Target = null;
                    if (generation != _generation) return;
                }

                if (skill is not null && _active?.TargetId is not null && action.Target is null)
                    TargetRemoved(_active.TargetId);

                if (skill?.Action.Repeat is { } repeat &&
                    SkillActionRules.SkillPlaybackEvents(skill.Action, next, skill.Level ?? 1, action.RepeatState)
                        .Any(item => item is UnitsEvent))
                {
                    if (repeat.EndsWithoutTarget == true && action.Target is null)
                    {
                        Cancel(false, false);
                        return;
                    }

                    if (repeat.FacesTargetOnRelease == true && action.Target is not null)
                    {
                        action.Facing = BasicAttackRules.FaceTarget(action.Caster.Position, action.Target.Position);
                        _port.Face(action.Facing);
                    }
                }

                if (skill?.Action.RearTeleport?.Frame == next)
                {
                    var teleportTarget = action.Target;
                    var destination = teleportTarget is null
                        ? null
                        : RearTeleportRules.Plan(action.Caster, teleportTarget,
                            point => CanRelocateTo(point, teleportTarget.Id),
                            point => _port.CanReach(point) ?? true,
                            _port.NavigationBounds());
                    if (destination is { } spot)
                    {
                        _port.Relocate(spot, teleportTarget!.Id);
                        action.Caster = _port.Actor(_casterId)!;
                        action.Facing = BasicAttackRules.FaceTarget(spot, teleportTarget.Position);
                        _port.Face(action.Facing);
                    }
                    else
                    {
                        // 找位失败跳过本次动作分发，动画挥击与余帧继续播放。
                        action.Skill = new SkillPlayback(skill.Id, WithoutUnitsEvents(skill.Action),
                            skill.Level, skill.ManaCost, skill.Clips);
                    }
                }

                if (skill is not null)
                    foreach (var captured in SkillActionRules.SkillPlaybackEvents(
                                 skill.Action, next, skill.Level ?? 1, action.RepeatState))
                        if (captured is CaptureTargetsEvent capture)
                            action.CapturedTargets = CueTargets.Resolve(capture.Target, capture.TargetRangePx, null,
                                    action.Caster, action.Target, _port.Candidates(),
                                    capture.Target is "party" or "party-ally" ? _port.PartySlots() : null,
                                    _port.RangeBonusUnits(_casterId), _port.HealScore)
                                .Take(capture.Limit)
                                .Select(target2 => new CapturedTarget(target2.Id, target2.Position))
                                .ToList();

                var contacted = new HashSet<string>();

                // 这次动作有没有为技能音效出过声（原版 `soundedSkills` 这个 WeakSet 的一次性效果）。
                // 标记挂在动作帧回调上，所以每一次施放都是干净的一次；同一次动作里的多段单元只出一次声。
                var skillSounded = false;

                void Contact(string targetId, string? hand)
                {
                    var contactKey = $"{targetId}|{hand ?? "main-hand"}";
                    // 原版这一串条件的优先级是「多击 && 换代」先成立才短路，其余各自独立成立。
                    if ((action.BasicAttack?.Strikes is { Count: > 0 } && generation != _generation) ||
                        skill is not null || action.BasicAttackWait is not null ||
                        action.BasicAttack?.Definition.Targeting is not null ||
                        contacted.Contains(contactKey))
                        return;

                    var source = _port.Actor(_casterId);
                    var recipient = _port.Actor(targetId);
                    if (source is null || recipient is null || !CanTargetCombatant(source, recipient)) return;
                    if (!contacted.Add(contactKey)) return;
                    if (source.Id == recipient.Id || source.Team == recipient.Team) return;

                    _port.Contact(action.BasicAttack?.Strikes is { Count: > 0 }
                        ? new AttackContact(source.Id, recipient.Id, Hand: hand ?? "main-hand",
                            BasicAttack: action.BasicAttack)
                        : new AttackContact(source.Id, recipient.Id));
                }

                void AreaContact()
                {
                    if (generation != _generation || skill is not null || areaContacted) return;
                    if (action.BasicAttack?.Definition.Targeting is null || _port.Actor(_casterId) is null) return;
                    areaContacted = true;
                    _port.AreaContact(new BasicAreaContact(_casterId, action.BasicAttack));
                }

                void SettleRepeat()
                {
                    if (skill is null || action.RepeatState is null || generation != _generation) return;
                    var current = _active?.TargetId is null ? null : _port.Actor(_active.TargetId);
                    SkillActionRules.SettleSkillRepeat(skill.Action, next, skill.Level ?? 1,
                        current is not null && _port.IsAlive(current.Id), action.RepeatState);
                }

                IReadOnlyList<ResolvedSkillUnit> UnitsReady(SkillUnitsArrival arrival)
                {
                    if (skill is null) return [];
                    if (arrival.Results is not null) return arrival.Results;

                    // 技能音效在「第一次真的有单元落地」这一刻出（原版同样挂在 units 事件上，
                    // 前摇不出声）。动作自带音效的事件会自己出声，这时不再叠一次。
                    if (!skillSounded && !SkillSoundRules.PlaysOwnSound(skill.Action))
                    {
                        skillSounded = true;
                        _port.SkillSounded(skill);
                    }

                    // 先登记空结果再执行：执行过程中被重入问到同一个对象时拿到的还是这一份。
                    arrival.Results = [];
                    arrival.Results = CombatUnitExecution.ExecuteSkillUnits(new SkillExecution
                    {
                        CasterId = _casterId,
                        Skill = skill,
                        Cues = arrival.Event.Cues,
                        Origin = arrival.ImpactCenter,
                        SelectedTargetId = arrival.SelectedTargetId,
                    }, new SkillExecutionPort
                    {
                        Port = _port,
                        CurrentTargetId = () => _selectedId,
                        SelectTarget = id =>
                        {
                            if (id != _selectedId) SetReactionTarget(id);
                        },
                        Resolved = hit =>
                        {
                            var source = _port.Actor(_casterId);
                            var recipient = _port.Actor(hit.TargetId);
                            if (source is not null && recipient is not null && source.Team != recipient.Team)
                                _port.Contact(new AttackContact(source.Id, recipient.Id, skill.Id));
                        },
                    });
                    SettleRepeat();
                    return arrival.Results;
                }

                _port.Frame(action, next, Contact, UnitsReady, AreaContact);
                SettleRepeat();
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
            Publish();
        });

        Frame(0);
    }

    /// <summary>背后瞬移找不到落点时，把动作里的 units 事件摘掉（动画与余帧照常播）。</summary>
    private static SkillAction WithoutUnitsEvents(SkillAction action) => new()
    {
        RequiredOffhand = action.RequiredOffhand,
        HitEffectStyle = action.HitEffectStyle,
        ManaGemDrop = action.ManaGemDrop,
        CombatUnits = action.CombatUnits,
        UsesSkillDamageBuff = action.UsesSkillDamageBuff,
        Repeat = action.Repeat,
        Charge = action.Charge,
        RequiresActiveSummon = action.RequiresActiveSummon,
        RearTeleport = action.RearTeleport,
        Afterimages = action.Afterimages,
        RequiresTarget = action.RequiresTarget,
        MinHealthRatePerThousand = action.MinHealthRatePerThousand,
        Events = action.Events.Where(item => item is not UnitsEvent).ToList(),
        CooldownFrames = action.CooldownFrames,
        ApproachDistanceUnits = action.ApproachDistanceUnits,
        SearchRadiusPx = action.SearchRadiusPx,
        Transition = action.Transition,
        EffectNames = action.EffectNames,
        SoundNames = action.SoundNames,
        SummonNames = action.SummonNames,
        EventFrames = action.EventFrames,
    };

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
        Publish();
    }

    /// <summary>原版 <c>reset</c>：清动作、清目标并清冷却。</summary>
    public void Reset()
    {
        Cancel(true);
        _port.Cooldowns.Reset();
        Publish();
    }

    /// <summary>清空技能冷却，当前动作和目标继续保持。</summary>
    public void ResetSkillCooldowns()
    {
        _port.Cooldowns.Reset();
        Publish();
    }

    /// <summary>原版 <c>dispose</c>：取消一切并释放订阅。</summary>
    public void Dispose()
    {
        Cancel(true);
        _listeners.Clear();
    }

    /// <summary>
    /// 隐身只影响敌对选取；盟友和自身仍可获得治疗及增益。
    /// </summary>
    public static bool CanTargetCombatant(Combatant source, Combatant target) =>
        CombatStateRules.Capabilities(target.States, source.Team != target.Team).CanTarget;
}
