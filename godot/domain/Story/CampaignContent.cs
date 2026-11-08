using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 剧情内容，对应 <c>public/content/campaign.json</c>（9.5MB）。
/// 现在只解析驱动剧本所需的部分：起点、脚本、任务；事件与摆点先留着。
/// </summary>
public sealed class CampaignContent
{
    [JsonPropertyName("version")] public int Version { get; init; }

    [JsonPropertyName("start")] public CampaignStart Start { get; init; } = new();

    [JsonPropertyName("scripts")] public Dictionary<string, StoryScript> Scripts { get; init; } = new();

    [JsonPropertyName("quests")] public QuestDefinition[] Quests { get; init; } = [];

    private Dictionary<string, QuestDefinition>? _questIndex;

    public QuestDefinition? FindQuest(string id)
    {
        _questIndex ??= BuildQuestIndex();
        return _questIndex.GetValueOrDefault(id);
    }

    private Dictionary<string, QuestDefinition> BuildQuestIndex()
    {
        var index = new Dictionary<string, QuestDefinition>(Quests.Length);
        foreach (var quest in Quests) index[quest.Id] = quest;
        return index;
    }

    [JsonPropertyName("questGroups")] public JsonElement QuestGroups { get; init; }

    private List<QuestGroupDefinition>? _groupTable;

    /// <summary>
    /// 任务组（id／标题／主支线／成员）。原版 <c>campaign.questGroups</c>；
    /// 任务日志按它分组与排序，NPC 任务槽与支线清空也在用。
    /// </summary>
    public IReadOnlyList<QuestGroupDefinition> GroupTable
    {
        get
        {
            if (_groupTable is not null) return _groupTable;

            _groupTable = [];
            if (QuestGroups.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in QuestGroups.EnumerateArray())
                {
                    var id = StoryType.Text(group, "id");
                    if (id.Length == 0) continue;
                    if (!group.TryGetProperty("questIds", out var ids) || ids.ValueKind != JsonValueKind.Array)
                        continue;

                    var members = new List<string>();
                    foreach (var member in ids.EnumerateArray())
                        if (member.ValueKind == JsonValueKind.String)
                            members.Add(member.GetString()!);

                    _groupTable.Add(new QuestGroupDefinition(
                        id, StoryType.Text(group, "title"), StoryType.Text(group, "kind"), [.. members]));
                }
            }

            return _groupTable;
        }
    }

    private HashSet<string>? _sideQuestIds;

    /// <summary>
    /// 支线任务集合。原版的章节切换会「清空全部支线」（事件命令 <c>0x4a</c），
    /// 任务簿的 <c>reset-side-quests</c> 就按这份集合清。
    /// </summary>
    public IReadOnlySet<string> SideQuestIds
    {
        get
        {
            if (_sideQuestIds is not null) return _sideQuestIds;

            _sideQuestIds = [];
            if (QuestGroups.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in QuestGroups.EnumerateArray())
                {
                    if (StoryType.Text(group, "kind") != "side") continue;
                    if (!group.TryGetProperty("questIds", out var ids) ||
                        ids.ValueKind != JsonValueKind.Array) continue;

                    foreach (var id in ids.EnumerateArray())
                        if (id.ValueKind == JsonValueKind.String)
                            _sideQuestIds.Add(id.GetString()!);
                }
            }

            return _sideQuestIds;
        }
    }

    private Dictionary<string, string>? _questKinds;

    /// <summary>任务 id → 组别（main / side）。NPC 任务槽的「主线优先」靠它。</summary>
    public string KindOfQuest(string questId)
    {
        if (_questKinds is null)
        {
            _questKinds = new Dictionary<string, string>();
            if (QuestGroups.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in QuestGroups.EnumerateArray())
                {
                    var kind = StoryType.Text(group, "kind");
                    if (!group.TryGetProperty("questIds", out var ids) || ids.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var id in ids.EnumerateArray())
                        if (id.ValueKind == JsonValueKind.String)
                            _questKinds.TryAdd(id.GetString()!, kind);
                }
            }
        }

        return _questKinds.GetValueOrDefault(questId, "side");
    }

    [JsonPropertyName("events")] public JsonElement[] Events { get; init; } = [];

    /// <summary>GM 调试现场表（原版 campaign.debugStory，运行时 GM 模式从独立文件加载）。</summary>
    [JsonPropertyName("debugStory")] public StoryDebugCatalog? DebugStory { get; init; }

    private StoryEventTable? _eventTable;

    /// <summary>剧情触发器表。593 条事件决定「什么时候开演哪段剧本」。</summary>
    public StoryEventTable EventTable => _eventTable ??= new StoryEventTable(Events);

    [JsonPropertyName("placements")] public JsonElement[] Placements { get; init; } = [];

    /// <summary>进图时按条件摆放的人物（原版 <c>campaign.mapEntryPlacements</c>，9 条）。</summary>
    [JsonPropertyName("mapEntryPlacements")] public JsonElement MapEntryPlacements { get; init; }

    private ActorPlacement[]? _entryTable;

    /// <summary>
    /// 换图时要按条件摆出来的人物。原版在 <c>session.enterMap</c> 里读它：
    /// 条件成立就以「只活一次访问」的方式登记（酒馆里的露娜、路边的信使这类）。
    /// </summary>
    public IReadOnlyList<ActorPlacement> EntryPlacements
    {
        get
        {
            if (_entryTable is not null) return _entryTable;
            _entryTable = ParsePlacements(MapEntryPlacements);
            return _entryTable;
        }
    }

    private ActorPlacement[]? _placementTable;

    /// <summary>
    /// NPC 摆放规则（196 条）：剧情旗标到了，谁该出现在哪张图的哪个位置。
    /// 「卓拉德说去野营地等你」就是靠它落地——地图实体只有静态摆放，剧情里的人
    /// 演完就撤，续摆放规则把人重新放上地图。
    /// </summary>
    public IReadOnlyList<ActorPlacement> PlacementTable
    {
        get
        {
            if (_placementTable is not null) return _placementTable;

            _placementTable = ParsePlacements(Placements.AsEnumerable());
            return _placementTable;
        }
    }

    /// <summary>把一份摆放数组解析成记录；缺 actor 或 map 的条目丢掉（与原版解析同口径）。</summary>
    private static ActorPlacement[] ParsePlacements(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Array ? ParsePlacements(raw.EnumerateArray()) : [];

    private static ActorPlacement[] ParsePlacements(IEnumerable<JsonElement> elements)
    {
        var list = new List<ActorPlacement>();
        foreach (var element in elements)
        {
            if (element.ValueKind != JsonValueKind.Object) continue;

            var placement = new ActorPlacement
            {
                Id = StoryType.Text(element, "id"),
                Actor = StoryType.Text(element, "actor"),
                CharacterId = element.TryGetProperty("characterId", out var characterId) &&
                              characterId.ValueKind == JsonValueKind.String
                    ? characterId.GetString()
                    : null,
                Map = StoryType.Text(element, "map"),
                X = StoryType.Float(element, "x"),
                Y = StoryType.Float(element, "y"),
                Facing = element.TryGetProperty("facing", out var facing) &&
                         facing.ValueKind == JsonValueKind.String
                    ? facing.GetString()
                    : null,
                AfterInteractScript = element.TryGetProperty("afterInteractScript", out var afterInteract) &&
                                      afterInteract.ValueKind == JsonValueKind.String
                    ? afterInteract.GetString()
                    : null,
                Condition = element.TryGetProperty("condition", out var condition) ? condition : default,
            };

            if (placement.Actor.Length > 0 && placement.Map.Length > 0) list.Add(placement);
        }

        return list.ToArray();
    }

    public StoryScript GetScript(string id) =>
        Scripts.TryGetValue(id, out var script)
            ? script
            : throw new KeyNotFoundException($"剧本不存在：{id}");
}

/// <summary>新游戏的起点：地图、坐标、主角与开场脚本。</summary>
public sealed class CampaignStart
{
    [JsonPropertyName("map")] public string Map { get; init; } = string.Empty;

    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }

    [JsonPropertyName("actor")] public string Actor { get; init; } = string.Empty;

    [JsonPropertyName("facing")] public string Facing { get; init; } = "south";

    [JsonPropertyName("script")] public string? Script { get; init; }
}

/// <summary>
/// 一段剧本。节点之间用 id 互相跳转，不保证按数组顺序执行——
/// <c>exit.target</c> 指到哪儿就去哪儿，同一个节点可以被多处复用。
/// </summary>
public sealed class StoryScript
{
    [JsonPropertyName("entry")] public string Entry { get; init; } = string.Empty;

    [JsonPropertyName("nodes")] public StoryNode[] Nodes { get; init; } = [];
}

public sealed class StoryNode
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>
    /// 演出项。23 种类型字段各不相同（对话有 text、淡入有 opacity、舞台有坐标），
    /// 用 <see cref="JsonElement"/> 原样保留，由视图按 <c>type</c> 取名取值。
    /// 硬套一个巨型 DTO 只会让每种类型都被迫带上别人的空字段。
    /// </summary>
    [JsonPropertyName("presentation")] public JsonElement[] Presentation { get; init; } = [];

    /// <summary>节点演完后的命令：接任务、置标记、给物品。字段同样是异构的。</summary>
    [JsonPropertyName("commands")] public JsonElement[] Commands { get; init; } = [];

    [JsonPropertyName("exit")] public StoryExit Exit { get; init; } = new();
}

/// <summary>节点的出口：顺序下一段、按条件分支、给玩家选项、或结束。</summary>
public sealed class StoryExit
{
    [JsonPropertyName("type")] public string Type { get; init; } = "end";

    [JsonPropertyName("target")] public StoryTarget? Target { get; init; }

    /// <summary><c>branch</c> 的条件。全项目 708 个分支条件都只有 <c>quest</c> 一种。</summary>
    [JsonPropertyName("condition")] public JsonElement Condition { get; init; }

    /// <summary>条件成立时跳到这里。</summary>
    [JsonPropertyName("then")] public StoryTarget? Then { get; init; }

    /// <summary>条件不成立时的去处；为空表示就此结束。</summary>
    [JsonPropertyName("otherwise")] public StoryTarget? Otherwise { get; init; }

    /// <summary><c>choice</c> 的选项集合 id，例如 <c>choice-10</c>。</summary>
    [JsonPropertyName("choice")] public string? Choice { get; init; }

    /// <summary><c>choice</c> 的落点：选项值（<c>option-0</c>…）到目标节点。</summary>
    [JsonPropertyName("cases")] public Dictionary<string, StoryTarget> Cases { get; init; } = new();

    /// <summary><c>waitEncounter</c> 的战斗计划：地图与刷怪点。</summary>
    [JsonPropertyName("encounter")] public JsonElement Encounter { get; init; }

    /// <summary>战斗胜负各自的去处。</summary>
    [JsonPropertyName("outcomes")] public EncounterOutcomes? Outcomes { get; init; }

    /// <summary><c>choice</c> 的候选分支（旧格式），需要选项界面。</summary>
    [JsonPropertyName("branches")] public JsonElement[] Branches { get; init; } = [];
}

public sealed class StoryTarget
{
    [JsonPropertyName("script")] public string? Script { get; init; }

    [JsonPropertyName("node")] public string? Node { get; init; }
}

/// <summary>任务组：日志里的一行（一行组可含多段任务）。</summary>
public sealed record QuestGroupDefinition(string Id, string Title, string Kind, string[] QuestIds);

/// <summary>任务在各阶段的指引文案（HUD 与日志正文用）。</summary>
public sealed class QuestGuidance
{
    [JsonPropertyName("available")] public string Available { get; init; } = string.Empty;

    [JsonPropertyName("active")] public string Active { get; init; } = string.Empty;

    [JsonPropertyName("counterLabel")] public string? CounterLabel { get; init; }
}

/// <summary>详情里说明的对话对象，不参与完成计数。</summary>
public sealed class QuestDescriptionTarget
{
    [JsonPropertyName("target")] public string Target { get; init; } = string.Empty;

    [JsonPropertyName("characterId")] public string? CharacterId { get; init; }

    [JsonPropertyName("label")] public string? Label { get; init; }
}

/// <summary>
/// 削弱／转化目标（原版 <c>campaign.ts</c> 的 <c>QuestTargetChange</c>）：
/// 低血量的这只怪会被换成同格可交互的角色，交互后才记目标次数。
/// </summary>
public sealed class QuestTargetChange
{
    /// <summary>这份转化记到哪个目标上（<see cref="QuestGoal.Id"/>）。</summary>
    [JsonPropertyName("goal")] public string Goal { get; init; } = string.Empty;

    [JsonPropertyName("enemyId")] public string EnemyId { get; init; } = string.Empty;

    /// <summary>替换出来的可交互角色（actor id）。</summary>
    [JsonPropertyName("actor")] public string Actor { get; init; } = string.Empty;

    /// <summary>交互之后是否把这只角色从世界里移除。</summary>
    [JsonPropertyName("removeAfterInteraction")] public bool RemoveAfterInteraction { get; init; }

    [JsonPropertyName("changedText")] public string ChangedText { get; init; } = string.Empty;

    [JsonPropertyName("interactText")] public string InteractText { get; init; } = string.Empty;
}

/// <summary>任务定义。条件表达式（<c>availableWhen</c>）与目标计数后面再接。</summary>
public sealed class QuestDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")] public string Title { get; init; } = string.Empty;

    /// <summary>
    /// 任务正文。带原版的控制符：<c>$S</c> 换说话人、<c>$B</c> 换行、<c>$R</c> 高亮、
    /// <c>&amp;N</c> 空行。视图层负责把它们换成换行与颜色。
    /// </summary>
    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    [JsonPropertyName("delivery")] public string? Delivery { get; init; }

    [JsonPropertyName("deliveryCharacterId")] public string? DeliveryCharacterId { get; init; }

    /// <summary>发布者（actor id）。与 delivery 一样可能只写其一。</summary>
    [JsonPropertyName("giver")] public string? Giver { get; init; }

    [JsonPropertyName("giverCharacterId")] public string? GiverCharacterId { get; init; }

    /// <summary>接取脚本；只有一个任务写了它，其余交互直接接。</summary>
    [JsonPropertyName("offerScript")] public string? OfferScript { get; init; }

    /// <summary>交付脚本。有它时由脚本里的 quest-popup 负责提示，避免弹两次窗。</summary>
    [JsonPropertyName("completeScript")] public string? CompleteScript { get; init; }

    /// <summary>进行中再次交互时说的进度话。</summary>
    [JsonPropertyName("progressText")] public string? ProgressText { get; init; }

    /// <summary>各阶段指引文案；任务日志的「与某某进行对话」兜底取 <c>Active</c>。</summary>
    [JsonPropertyName("guidance")] public QuestGuidance? Guidance { get; init; }

    /// <summary>详情里说明的对话对象（59 条任务有）；只展示，不计数。</summary>
    [JsonPropertyName("descriptionTargets")] public QuestDescriptionTarget[]? DescriptionTargets { get; init; }

    [JsonPropertyName("hidden")] public bool Hidden { get; init; }

    /// <summary>
    /// 可接取条件。原版在「锁定 ⇄ 可接」之间按它切换（<c>quest-book.refresh</c>），
    /// 条件没满足的任务不该出现在 NPC 的任务槽里。这里的字段先原样保留，判定见后续。
    /// </summary>
    [JsonPropertyName("availableWhen")] public JsonElement AvailableWhen { get; init; }

    [JsonPropertyName("goals")] public QuestGoal[] Goals { get; init; } = [];

    /// <summary>
    /// 削弱／转化目标：任务进行中把这只怪打到 30% 以下（或致死一击）时换成可交互角色。
    /// 内容里 13 个任务共 20 条；计入任务敌人汇总，避免任务怪被档位筛掉。
    /// </summary>
    [JsonPropertyName("targetChanges")] public QuestTargetChange[]? TargetChanges { get; init; }

    [JsonPropertyName("rewards")] public QuestRewards? Rewards { get; init; }

    /// <summary>接取时发放的物品（任务道具）。</summary>
    [JsonPropertyName("onAcceptItems")] public QuestHandover[] OnAcceptItems { get; init; } = [];

    /// <summary>交付时收走的物品（505 个任务都带）。</summary>
    [JsonPropertyName("handoverItems")] public QuestHandover[] HandoverItems { get; init; } = [];

    /// <summary><c>all</c>（目标全达成才算完）或 <c>internal</c>（由剧本内部结算，没有可交互目标）。</summary>
    [JsonPropertyName("completion")] public string Completion { get; init; } = "all";

    [JsonPropertyName("repeat")] public bool Repeat { get; init; }

    [JsonPropertyName("places")] public JsonElement Places { get; init; }

    /// <summary>
    /// 物品类目标的判定方式：<c>all</c>（背包里数够）或 <c>equipped-item-shortcut</c>
    /// （穿着就算，原版给「装备上某件东西」这类任务用的捷径）。
    /// </summary>
    [JsonPropertyName("itemCompletion")] public string ItemCompletion { get; init; } = "all";
}

public sealed class QuestGoal
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary><c>defeat</c> / <c>collect</c> / <c>talk</c> 等。</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("target")] public string Target { get; init; } = string.Empty;

    /// <summary>
    /// 目标与事实都写了它时按它比对（同一个 actor 摆多处，只有一处算数）；
    /// 否则按 <see cref="Target"/> 比对。原版 <c>quest-book</c> 的 fact 分支就是这条规矩。
    /// </summary>
    [JsonPropertyName("characterId")] public string? CharacterId { get; init; }

    [JsonPropertyName("quantity")] public int Quantity { get; init; } = 1;

    /// <summary>自定义计数标签；缺省（null）时回退到任务级 counterLabel 或目标本身。</summary>
    [JsonPropertyName("label")] public string? Label { get; init; }
}

/// <summary>任务物品的给/收条目。交付时按数量收走，<c>all-matching</c> 是「身上有多少收多少」。</summary>
public sealed class QuestHandover
{
    [JsonPropertyName("item")] public string Item { get; init; } = string.Empty;

    [JsonPropertyName("quantity")] public int Quantity { get; init; } = 1;

    [JsonPropertyName("removal")] public string Removal { get; init; } = "exact";
}

public sealed class QuestRewards
{
    [JsonPropertyName("experience")] public int Experience { get; init; }

    [JsonPropertyName("money")] public int Money { get; init; }

    [JsonPropertyName("items")] public QuestItem[] Items { get; init; } = [];
}

public sealed class QuestItem
{
    [JsonPropertyName("item")] public string Item { get; init; } = string.Empty;

    [JsonPropertyName("quantity")] public int Quantity { get; init; } = 1;

    /// <summary>限定只有这些职业能拿到这件奖励；空数组表示人人都有。</summary>
    [JsonPropertyName("classIds")] public string[] ClassIds { get; init; } = [];
}
