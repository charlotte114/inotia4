using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 血量门的结论：<see cref="Handled"/> 为真表示剧情接管了这次伤害（保留存活判断由调用方做）；
/// <see cref="ScriptId"/> 有值时由场景排演这段事件；
/// <see cref="CapturedEnemy"/> 是被换掉的生成点 id，场景据此把源怪撤下并摆出可交互角色。
/// </summary>
public readonly record struct HealthChange(bool Handled, string? ScriptId, string? CapturedEnemy = null);

public enum StoryStepKind
{
    /// <summary>一条待播放的演出项，由视图层按 <c>type</c> 处理。</summary>
    Presentation,

    /// <summary>剧情战斗：视图层打完之后必须调 <see cref="StoryDirector.ResolveEncounter"/> 续走。</summary>
    Encounter,

    /// <summary>剧本结束（正常结束或遇到还没实现的出口）。</summary>
    End,
}

/// <summary>剧本推进的一步。<see cref="Item"/> 只在 <see cref="StoryStepKind.Presentation"/> 时有效。</summary>
public sealed class StoryStep
{
    private StoryStep(StoryStepKind kind, JsonElement item, string? note, EncounterPlan? encounter)
    {
        Kind = kind;
        Item = item;
        Note = note;
        Encounter = encounter;
    }

    public StoryStepKind Kind { get; }

    public JsonElement Item { get; }

    public EncounterPlan? Encounter { get; }

    /// <summary>结束原因，便于调试时一眼看出停在哪种出口上。</summary>
    public string? Note { get; }

    /// <summary>演出项类型：dialogue / wait / fade / stage / appear / face / walk / camera …</summary>
    public string Type => Kind == StoryStepKind.Presentation ? StoryType.Of(Item) : "end";

    public static StoryStep Presentation(JsonElement item) =>
        new(StoryStepKind.Presentation, item, null, null);

    public static StoryStep EncounterStep(EncounterPlan plan) =>
        new(StoryStepKind.Encounter, default, null, plan);

    public static StoryStep End(string? note = null) => new(StoryStepKind.End, default, note, null);
}

/// <summary>
/// 剧本解释器。只负责「下一步播什么」，不碰画面、不碰时钟——视图层拿到演出项后
/// 自己去播、自己等玩家按键。这样整台叙事机可以在无头模式里跑完整条主线。
///
/// 出口目前支持 <c>next</c> 与 <c>end</c>；<c>branch</c> / <c>choice</c> / <c>waitEncounter</c>
/// 依赖条件表达式与战斗系统，遇到就带着原因停下，而不是静默走错分支。
/// </summary>
public sealed class StoryDirector
{
    /// <summary>单次推进里允许的节点跳转上限，防止剧本写出自环把游戏卡死。</summary>
    private const int MaxNodeHops = 512;

    private readonly CampaignContent _campaign;
    private readonly StoryCommandExecutor _executor;
    private readonly Session? _session;
    private readonly Dictionary<string, Dictionary<string, StoryNode>> _index = new();
    private readonly HashSet<string> _unknownConditions = new();

    /// <summary>
    /// 这个遭遇实例 id 是否已经被登记过。原版靠运行实例 id 保证唯一；Godot 版没有运行表，
    /// 同一段剧本被两个触发器各跑一次时得自己避让（否则剧情世界会报「遭遇实例已经存在」）。
    /// 没接这条查询时（域测试里）退回原版形状的 id。
    /// </summary>
    private readonly Func<string, bool>? _encounterExists;

    private StoryScript? _script;
    private StoryNode? _node;
    private int _indexInNode;

    /// <summary>
    /// 运行表（原版 <c>story-runtime.ts</c> 的 <c>runs</c>）：每次播放登记身份、序号与游标。
    /// 只登记不调度——本步先把「这次运行是谁、演到哪、什么状态」立住，
    /// 检查点、回滚与续播都建在它上面。
    /// </summary>
    private readonly StoryRunTable _runs = new();

    private bool _active;

    /// <summary>玩家在最近一个选项里选了什么；选项演出项播完才轮到出口结算。</summary>
    private string? _chosen;

    /// <summary>正在等待结果的战斗；<see cref="ResolveEncounter"/> 之后清空。</summary>
    private StoryExit? _pendingEncounter;

    /// <summary>挂起中的遭遇实例 id；世界提交结果时按它回填。</summary>
    private string? _pendingEncounterId;

    /// <summary>
    /// 玩家按过跳过：后续对白整句略过、表现等待只结束当前这一次
    /// （原版 <c>StoryDirector.skipping</c> 与 <c>skipRequest</c>）。
    /// </summary>
    private bool _skipping;

    /// <summary>
    /// 选项或确认面板正开着。原版 <c>choosing</c>／<c>confirming</c> 期间
    /// <c>canSkip</c> 为假，跳过按钮不出现。
    /// </summary>
    private bool _modal;

    public StoryDirector(
        CampaignContent campaign, QuestJournal? journal = null,
        Character.Bag? inventory = null, Session? session = null,
        IWorldCommandSink? worldSink = null, Func<string, bool>? encounterExists = null)
    {
        _campaign = campaign;
        _session = session;
        Journal = journal ?? new QuestJournal();
        _executor = new StoryCommandExecutor(Journal, inventory, session, campaign, worldSink);
        _encounterExists = encounterExists;
    }

    /// <summary>脚本推进出来的任务与旗标状态。</summary>
    public QuestJournal Journal { get; }

    /// <summary>
    /// 节点提交点：每到「这一节点的演出播完、命令也跑完」时触发一次。
    /// 世界场景挂它来刷新死亡回退的检查点（原版 <c>story-director.commit()</c> 之后那次
    /// <c>world.checkpoint()</c>）。域测试里没人接，等于空操作。
    /// </summary>
    public Action? NodeCommitted { get; set; }

    /// <summary>运行表现状（原版 <c>runtime.runs</c> 那几项），交给会话写进存档与检查点。</summary>
    public StoryRunSnapshot CaptureRuns() => _runs.Capture();

    /// <summary>
    /// 读档用：按快照重建运行表（序号、已完成名单、每行的身份与游标）。
    /// 校验在 <see cref="StoryRunTable.Restore"/> 里：序号非负、每行标识不重复。
    /// </summary>
    public void RestoreRuns(StoryRunSnapshot? snapshot) => _runs.Restore(snapshot);

    public bool Active
    {
        get => _active;
        private set
        {
            // 收尾时把运行表一起结掉：演完的那条记 completed（带事件 id 的进已完成名单）。
            // 等遭遇战期间（waiting）不算演完，留给 ResolveEncounter 后面的收尾。
            if (_active && !value) _runs.Complete();
            _active = value;
        }
    }

    /// <summary>运行表：身份、序号、游标与状态（原版 <c>runtime.snapshot().runs</c> 的等价物）。</summary>
    public StoryRunTable Runs => _runs;

    /// <summary>事件状态（原版 <c>eventStatus</c>）：running / waiting / completed / idle。</summary>
    public string EventStatusOf(string eventId) => _runs.StatusOf(eventId);

    /// <summary>
    /// 读档前把导演清空：上一份存档里演到一半的运行不能带进新现场，
    /// 否则续播会被 <see cref="Active"/> 挡住，玩家会卡在一段永远不会推进的演出里。
    /// </summary>
    public void Reset()
    {
        _active = false;
        _script = null;
        _node = null;
        _indexInNode = 0;
        _pendingEncounter = null;
        _pendingEncounterId = null;
        _chosen = null;
        _skipping = false;
        _modal = false;
        ScriptId = null;
        StageMap = null;
        _runs.Restore(null);
    }

    /// <summary>
    /// 写档用：这一刻演到哪个脚本的哪个节点、挂着哪场遭遇战。没在演就是 <c>null</c>。
    /// 原版把它放在运行时快照里，读档据此从那个节点接着演。
    /// </summary>
    public StoryCursorState? CaptureCursor()
    {
        if (!Active) return null;
        var script = ScriptId ?? string.Empty;
        var node = NodeId ?? string.Empty;
        if (script.Length == 0 || node.Length == 0) return null;

        return new StoryCursorState
        {
            Script = script,
            Node = node,
            EventId = _runs.Current?.EventId,
            EncounterId = _pendingEncounterId,
        };
    }

    /// <summary>
    /// 读档续播：从存档里的节点接着演。挂着遭遇战时把那条出口重新接上，
    /// 让打完之后的 <see cref="ResolveEncounter"/> 还能找到结果分支。
    /// 返回 <c>false</c> 表示续不上（节点或出口已经从内容里消失）。
    /// </summary>
    public bool Resume(StoryCursorState cursor, out string? encounterId)
    {
        encounterId = null;
        _chosen = null;
        _pendingEncounter = null;
        _pendingEncounterId = null;
        // 读档是新的一次播放：跳过、选项锁定都不带过来（原版 restore 后 skipping=false）。
        _skipping = false;
        _modal = false;

        Enter(cursor.Script, cursor.Node);
        _runs.Begin(cursor.Script, NodeId ?? string.Empty, cursor.EventId,
            cursor.EventId ?? cursor.Script);

        if (cursor.EncounterId is not { Length: > 0 } saved) return true;
        if (_node?.Exit is not { Type: "waitEncounter" } exit) return false;

        var plan = BuildEncounter(exit.Encounter, saved);
        _pendingEncounter = exit;
        _pendingEncounterId = plan.Id;
        _runs.Waiting(true);
        encounterId = plan.Id;
        return true;
    }

    public string? ScriptId { get; private set; }

    public string? NodeId => _node?.Id;

    /// <summary>
    /// 当前所在地图（原版 <c>StoryRuntimePort.currentMap()</c>）。没有舞台的遭遇战
    /// 用 <c>mapFromStage</c> 时靠它落到玩家脚下的这张图。由场景在换图后写入。
    /// </summary>
    public string? CurrentMap { get; set; }

    /// <summary>
    /// 舞台当前那张图（原版 <c>run.stage?.map</c>）。带 <c>mapFromStage</c> 的遭遇战
    /// 先问舞台、再问世界：序幕的遭遇战发生在舞台上，正式世界还停在上一张图。
    /// 由场景在舞台切换时写入，剧本收尾清空。
    /// </summary>
    public string? StageMap { get; set; }

    /// <summary>挂起中的遭遇实例 id；没在等战斗时为 <c>null</c>。</summary>
    public string? PendingEncounterId => _pendingEncounterId;

    /// <summary>本次剧本里真正写进世界的命令。</summary>
    public IReadOnlyList<string> CommandLog => _executor.Applied;

    /// <summary>
    /// 下发过的剧情世界命令（带类型，整局累计）。收尾提交要按它做落位投影，
    /// 对应原版 <c>StoryNodeCommit.commands</c>。
    /// </summary>
    public IReadOnlyList<StoryWorldCommand> WorldLog => _executor.WorldLog;

    /// <summary>因为系统未接而跳过的命令类型。</summary>
    public IReadOnlyCollection<string> SkippedCommands => _executor.Skipped;

    /// <summary>遇到但还没实现的条件类型。</summary>
    public IReadOnlyCollection<string> UnknownConditions => _unknownConditions;

    public void Start(string scriptId, string? eventId = null)
    {
        _chosen = null;
        _pendingEncounter = null;
        _pendingEncounterId = null;
        _runs.Waiting(false);
        // 每段剧本都是新的一次播放：上一段按过的跳过不能带过来
        // （原版 resetPlayback 在每次 run/trigger 开头复位）。
        _skipping = false;
        _modal = false;
        Enter(scriptId, null);
        // 运行身份在进入入口节点之后登记：游标从入口节点起步。
        _runs.Begin(scriptId, NodeId ?? string.Empty, eventId, eventId ?? scriptId);
    }

    /// <summary>正在跳过：对白的调用方据此不再逐句显示（原版 <c>skipping</c>）。</summary>
    public bool Skipping => _skipping;

    /// <summary>
    /// 现在允许不允许跳过。原版 <c>canSkip</c> 还要求 <c>busy</c>——那一条由场景的
    /// 「剧本演出中」把关（遭遇等待时 <c>_storyPlaying</c> 已为假）。
    /// </summary>
    public bool CanSkip => Active && !_modal;

    /// <summary>真的按下跳过时触发一次；场景据此放开当前对白与正在进行的等待。</summary>
    public event Action? Skipped;

    /// <summary>
    /// 跳过。置位后调用方的后续对白直接略过，正在等的那一句与走位由 <see cref="Skipped"/>
    /// 立刻松开（原版 <c>skip()</c> 同时 abort 表现层的 skipSignal）。
    /// 重复按不重复触发。
    /// </summary>
    public void Skip()
    {
        if (!CanSkip || _skipping) return;
        _skipping = true;
        Skipped?.Invoke();
    }

    /// <summary>
    /// 选项面板登场。原版 <c>choice()</c> 在这里把 <c>skipping</c> 复位、竖起 <c>choosing</c>：
    /// 跳过停在选项处，选完之后的台词照常逐句显示。
    /// </summary>
    public void BeginChoice()
    {
        _skipping = false;
        _modal = true;
    }

    public void EndChoice() => _modal = false;

    /// <summary>任务／确认弹窗登场（原版 <c>confirming</c>）。这期间不给跳过。</summary>
    public void BeginConfirm() => _modal = true;

    public void EndConfirm() => _modal = false;

    /// <summary>
    /// 记录玩家的选择。演出项里的 <c>choice</c> 展示选项，出口里的 <c>choice</c> 用它查 <c>cases</c>；
    /// 两者之间隔着「节点演完」，所以只能先存着。
    /// </summary>
    public void Choose(string optionValue) => _chosen = optionValue;

    /// <summary>
    /// 剧本战斗有了结果。胜走 <c>outcomes.won</c>，败走 <c>outcomes.lost</c>。
    ///
    /// 先把结果写回剧情世界（原版 <c>encounter-result</c> 命令：遭遇状态从 <c>active</c>
    /// 变 <c>won</c>／<c>lost</c>，名册据此撤下还没死的敌人），再进结果节点。
    /// 返回是否真的接上了下一段——内容没配这一支时按「剧本结束」处理，不静默重开。
    /// </summary>
    public bool ResolveEncounter(bool won)
    {
        if (_pendingEncounter is null) return false;

        var exit = _pendingEncounter;
        var id = _pendingEncounterId;
        _pendingEncounter = null;
        _pendingEncounterId = null;

        if (id is not null)
            _executor.ApplyWorld(new EncounterResultCommand(id, won ? "won" : "lost"));

        var target = won ? exit.Outcomes?.Won : exit.Outcomes?.Lost;
        if (target?.Script is null || target.Node is null)
        {
            Active = false;
            return false;
        }

        Enter(target.Script, target.Node);
        return true;
    }

    /// <summary>
    /// 取下一步。会一路跳过「节点已演完」的收尾工作（记命令、走出口），
    /// 直到拿到一条真正的演出项或剧本结束。
    /// </summary>
    public StoryStep Next()
    {
        var hops = 0;

        while (Active)
        {
            if (_node is null) break;

            if (_indexInNode < _node.Presentation.Length)
                return StoryStep.Presentation(_node.Presentation[_indexInNode++]);

            // world 命令已在进节点时执行过（演出前语义），这里只跑其余命令。
            // 整批事务（原版 Session.applyStoryCommands 的口径）：任何一条真失败
            // 都回滚本批并原样抛出——失败时保留原状态与原游标，不会改一半。
            _executor.ApplyBatch(_node.Commands.Where(command => StoryType.Of(command) != "world"));

            // 节点提交点（原版 <c>story-director.commit()</c> 末尾那次 <c>world.checkpoint()</c>）：
            // 这一节点的演出已经播完、命令也都落地了，世界场景据此刷新「死亡回退」的检查点——
            // 不然玩家在剧情里挂掉只能退回进图那一刻，整段进度白走。
            NodeCommitted?.Invoke();

            if (++hops > MaxNodeHops)
            {
                Active = false;
                return StoryStep.End($"节点跳转超过 {MaxNodeHops} 次，疑似自环");
            }

            var exit = _node.Exit;
            switch (exit.Type)
            {
                case "next":
                    if (exit.Target?.Script is null || exit.Target.Node is null)
                    {
                        Active = false;
                        return StoryStep.End($"{_node.Id} 的 next 出口缺 target");
                    }

                    Enter(exit.Target.Script, exit.Target.Node);
                    continue;

                case "end":
                    Active = false;
                    return StoryStep.End();

                case "branch":
                {
                    var taken = Evaluate(exit.Condition) ? exit.Then : exit.Otherwise;
                    if (taken?.Script is null || taken.Node is null)
                    {
                        Active = false;
                        return StoryStep.End($"{_node.Id} 的 branch 没有可走的去处");
                    }

                    Enter(taken.Script, taken.Node);
                    continue;
                }

                case "choice":
                {
                    if (exit.Cases.Count == 0)
                    {
                        Active = false;
                        return StoryStep.End($"{_node.Id} 的 choice 没有落点");
                    }

                    // 没选过（或选了不存在的值）就取第一项，别把玩家卡死在这里。
                    var key = _chosen is not null && exit.Cases.ContainsKey(_chosen)
                        ? _chosen
                        : exit.Cases.Keys.First();

                    _chosen = null;
                    if (exit.Choice is not null) Journal.RecordChoice(exit.Choice, key);
                    var picked = exit.Cases[key];
                    if (picked.Script is null || picked.Node is null)
                    {
                        Active = false;
                        return StoryStep.End($"{_node.Id} 的 choice 落点 {key} 不完整");
                    }

                    Enter(picked.Script, picked.Node);
                    continue;
                }

                case "waitEncounter":
                {
                    // 原版 story-runtime 的 waitEncounter 分支：登记一个 active 遭遇到剧情世界，
                    // 自己转成「等待」；敌人由世界名册按 activeEncounters 布到场上。
                    // 打完由视图层回填结果（ResolveEncounter），剧本才继续。
                    var plan = BuildEncounter(exit.Encounter);
                    _executor.ApplyWorld(new EncounterCommand(new StoryEncounter
                    {
                        Id = plan.Id,
                        DefinitionId = plan.DefinitionId,
                        Map = plan.Map,
                        Status = "active",
                        Spawns = plan.Spawns
                            .Select(spawn => new StoryEncounterSpawn
                            {
                                Id = spawn.Id, EnemyId = spawn.EnemyId, X = spawn.X, Y = spawn.Y,
                            })
                            .ToList(),
                    }));

                    _pendingEncounter = exit;
                    _pendingEncounterId = plan.Id;
                    _runs.Waiting(true);
                    return StoryStep.EncounterStep(plan);
                }

                default:
                    Active = false;
                    return StoryStep.End($"出口 {exit.Type} 还未实现（{_node.Id}）");
            }
        }

        Active = false;
        return StoryStep.End();
    }

    /// <summary>
    /// 判定分支条件。原版的条件求值只有一份，剧本出口、任务可见性、NPC 摆放共用它
    /// （见 <see cref="StoryCondition"/>）。遇到不认识的就当不成立并记下来——
    /// 宁可走「否则」分支也不要假装条件成立把剧情带错。
    /// </summary>
    public bool Evaluate(JsonElement condition) =>
        StoryCondition.Evaluate(condition, Journal, name => _unknownConditions.Add(name));

    /// <summary>
    /// 伤害跨过 30% 生命值（或致死一击）时的剧情门（原版 <c>story-director.healthChanged</c>）。
    ///
    /// 先尝试把任务怪换成捕捉目标；换不成再看有没有 <c>health-below-30:&lt;敌人&gt;</c> 的战斗事件。
    /// 被接管时调用方不该再把它当普通击杀处理。
    /// </summary>
    public HealthChange HealthChanged(
        string enemy, float before, float after, float maximum, Session.EnemySource? source = null)
    {
        if (_session is null || after >= before || maximum <= 0) return new HealthChange(false, null);

        var threshold = (int)Math.Truncate(maximum * 3 / 10);

        // 致死一击也要走捕捉：目标可能已经在 30% 以下（先前的攻击把它打残），
        // 只认「跨过 30%」会让这一击直接打死它，任务目标从此没有可交互对象。
        var capture = after <= 0 || (before > threshold && after <= threshold);
        if (source is { } origin && capture && _session.WeakenQuestTarget(enemy, origin))
            return new HealthChange(true, null, origin.Id);

        var key = "health-below-30:" + enemy;
        var currentMap = _session.StoryWorld.CurrentLocation?.Map;
        var trigger = _campaign.EventTable.Triggers.FirstOrDefault(candidate =>
            candidate.Source == "battle" && candidate.Key == key &&
            (candidate.Map.Length == 0 || string.IsNullOrEmpty(currentMap) || candidate.Map == currentMap) &&
            (candidate.Condition.ValueKind != JsonValueKind.Object || Evaluate(candidate.Condition)));
        if (trigger is null) return new HealthChange(false, null);

        if (Journal.EventDone(trigger.Id) && !trigger.Repeat) return new HealthChange(false, null);
        // 已经开演、还没播完：算接管，避免同一段演出被排第二次。
        if (Journal.EventStarted(trigger.Id) && !Journal.EventDone(trigger.Id))
            return new HealthChange(true, null);
        if (before <= threshold || after > threshold) return new HealthChange(false, null);

        return new HealthChange(true, trigger.Script);
    }

    private static EncounterPlan ParseEncounter(JsonElement encounter)
    {
        var spawns = new List<EncounterSpawn>();

        if (encounter.ValueKind == JsonValueKind.Object &&
            encounter.TryGetProperty("spawns", out var list) &&
            list.ValueKind == JsonValueKind.Array)
        {
            foreach (var spawn in list.EnumerateArray())
                spawns.Add(new EncounterSpawn(
                    StoryType.Text(spawn, "id"),
                    StoryType.Text(spawn, "enemyId"),
                    StoryType.Float(spawn, "x"),
                    StoryType.Float(spawn, "y")));
        }

        return new EncounterPlan
        {
            Id = StoryType.Text(encounter, "id"),
            Map = StoryType.Text(encounter, "map"),
            Spawns = spawns,
        };
    }

    /// <summary>
    /// 把内容里的 <c>encounter</c> 变成这次的实例：补上实例 id、解析 <c>mapFromStage</c>。
    ///
    /// 原版写成 <c>`${run.id}:${node.id}:${encounter.id}`</c>；Godot 版没有运行实例表，
    /// 用剧本 id 代替 run id——同一段剧本重播时实例 id 依旧唯一，且同一个 id 不会跨剧本撞车。
    /// </summary>
    private EncounterPlan BuildEncounter(JsonElement raw, string? reuseId = null)
    {
        var plan = ParseEncounter(raw);
        var definitionId = plan.Id;
        var map = plan.Map;
        var fromStage = StoryType.Bool(raw, "mapFromStage");
        // 原版 story-runtime：`encounter.map = nextRun.stage?.map ?? currentMap ?? 原值`——
        // 舞台优先于世界，序幕的遭遇战都发生在舞台上。
        if (fromStage) map = StageMap ?? CurrentMap ?? map;

        return new EncounterPlan
        {
            // 原版先 `definitionId ??= id` 再改名：内容没写 id 时两者相同。
            // 续播时复用存档里的实例 id：世界那边记着的就是它，重新发号会对不上。
            Id = reuseId ?? UniqueEncounterId($"{ScriptId}:{_node?.Id}:{definitionId}"),
            DefinitionId = definitionId,
            Map = map,
            Spawns = plan.Spawns,
        };
    }

    /// <summary>
    /// 同一段剧本被重跑时（两个触发器共用一个脚本，或读了旧档再触发）给实例 id 加序号，
    /// 与 <c>StoryWorldState</c> 的「实例已经存在」校验共存。第一场仍用不带序号的那个 id。
    /// </summary>
    private string UniqueEncounterId(string baseId)
    {
        if (_encounterExists is null) return baseId;

        var id = baseId;
        for (var serial = 2; _encounterExists(id); serial += 1)
            id = $"{baseId}#{serial}";

        return id;
    }

    private void Enter(string scriptId, string? nodeId)
    {
        var script = _campaign.GetScript(scriptId);
        _script = script;
        ScriptId = scriptId;

        var wanted = nodeId ?? script.Entry;
        var node = FindNode(script, wanted)
                   ?? throw new KeyNotFoundException($"剧本 {scriptId} 里没有节点 {wanted}");

        // world 命令（place/移除/可见性/travel）在演出**之前**生效——
        // 原版是 prepare → begin 的顺序：先把人摆到位，appear/walk 才有对象和坐标。
        // 这类命令也不参与「演完再执行」的批次，否则演员永远站在默认位置上。
        // 摆位同样走整批事务：一条失败整批不落地，不会摆出一半人马。
        _executor.ApplyBatch(node.Commands.Where(command => StoryType.Of(command) == "world"));

        _node = node;
        _indexInNode = 0;
        Active = true;
        _runs.MoveTo(scriptId, node.Id);
    }

    private StoryNode? FindNode(StoryScript script, string nodeId)
    {
        if (!_index.TryGetValue(ScriptId!, out var nodes))
        {
            nodes = new Dictionary<string, StoryNode>(script.Nodes.Length);
            foreach (var node in script.Nodes) nodes[node.Id] = node;
            _index[ScriptId!] = nodes;
        }

        return nodes.GetValueOrDefault(nodeId);
    }
}

/// <summary>演出项与命令共用的类型取值：统一读 <c>type</c> 字段。</summary>
public static class StoryType
{
    public static string Of(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty("type", out var type) &&
        type.ValueKind == JsonValueKind.String
            ? type.GetString() ?? string.Empty
            : string.Empty;

    public static string Text(JsonElement element, string key, string fallback = "") =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    public static int Int(JsonElement element, string key, int fallback = 0) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number)
            ? number
            : fallback;

    public static float Float(JsonElement element, string key, float fallback = 0f) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetSingle(out var number)
            ? number
            : fallback;

    public static bool Bool(JsonElement element, string key, bool fallback = false) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(key, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}
