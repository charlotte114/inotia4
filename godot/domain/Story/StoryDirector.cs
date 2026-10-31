using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace InotiaStory.Domain.Story;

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
    private readonly Dictionary<string, Dictionary<string, StoryNode>> _index = new();
    private readonly HashSet<string> _unknownConditions = new();

    private StoryScript? _script;
    private StoryNode? _node;
    private int _indexInNode;

    /// <summary>玩家在最近一个选项里选了什么；选项演出项播完才轮到出口结算。</summary>
    private string? _chosen;

    /// <summary>正在等待结果的战斗；<see cref="ResolveEncounter"/> 之后清空。</summary>
    private StoryExit? _pendingEncounter;

    public StoryDirector(
        CampaignContent campaign, QuestJournal? journal = null,
        Character.Bag? inventory = null, Session? session = null,
        IWorldCommandSink? worldSink = null)
    {
        _campaign = campaign;
        Journal = journal ?? new QuestJournal();
        _executor = new StoryCommandExecutor(Journal, inventory, session, campaign, worldSink);
    }

    /// <summary>脚本推进出来的任务与旗标状态。</summary>
    public QuestJournal Journal { get; }

    public bool Active { get; private set; }

    public string? ScriptId { get; private set; }

    public string? NodeId => _node?.Id;

    /// <summary>本次剧本里真正写进世界的命令。</summary>
    public IReadOnlyList<string> CommandLog => _executor.Applied;

    /// <summary>因为系统未接而跳过的命令类型。</summary>
    public IReadOnlyCollection<string> SkippedCommands => _executor.Skipped;

    /// <summary>遇到但还没实现的条件类型。</summary>
    public IReadOnlyCollection<string> UnknownConditions => _unknownConditions;

    public void Start(string scriptId)
    {
        _chosen = null;
        _pendingEncounter = null;
        Enter(scriptId, null);
    }

    /// <summary>
    /// 记录玩家的选择。演出项里的 <c>choice</c> 展示选项，出口里的 <c>choice</c> 用它查 <c>cases</c>；
    /// 两者之间隔着「节点演完」，所以只能先存着。
    /// </summary>
    public void Choose(string optionValue) => _chosen = optionValue;

    /// <summary>
    /// 剧本战斗有了结果。胜走 <c>outcomes.won</c>，败走 <c>outcomes.lost</c>；
    /// 原版大多只配了胜利分支——败了却没有去处时按「剧本结束」处理，不静默重开。
    /// </summary>
    public void ResolveEncounter(bool won)
    {
        if (_pendingEncounter is null) return;

        var exit = _pendingEncounter;
        _pendingEncounter = null;

        var target = won ? exit.Outcomes?.Won : exit.Outcomes?.Lost;
        if (target?.Script is null || target.Node is null)
        {
            Active = false;
            return;
        }

        Enter(target.Script, target.Node);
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
            foreach (var command in _node.Commands)
                if (StoryType.Of(command) != "world")
                    _executor.Apply(command);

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
                    // 剧本战斗由视图层执行；打完必须调 ResolveEncounter 续走，否则剧本停在这里。
                    _pendingEncounter = exit;
                    return StoryStep.EncounterStep(ParseEncounter(exit.Encounter));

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
        foreach (var command in node.Commands)
            if (StoryType.Of(command) == "world")
                _executor.Apply(command);

        _node = node;
        _indexInNode = 0;
        Active = true;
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
