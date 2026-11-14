using System.Text.Json.Serialization;
using Inotia4.Domain.Character;

namespace Inotia4.Domain.Content;

/// <summary>
/// <c>battle.json</c> 里的技能表与职业表，对应原版 <c>domain/battle.ts</c> 的
/// <c>BattleCatalog.skills</c> / <c>BattleCatalog.classes</c>。
///
/// 每门技能的 <c>ranks[].details</c> 是作者态的「标签 + 值」，展示文本要在读取时按
/// <see cref="SkillDisplay"/> 编译成「模板 + 每级数值」（原版 <c>compileSkillDisplay</c>
/// 也是建目录时跑一次）。所以解析完必须调一次 <see cref="Prepare"/>，否则技能页
/// 拿不到 <c>display</c> 与 <c>displayValues</c>。
/// </summary>
public sealed class SkillCatalog
{
    /// <summary>
    /// 用已解析的战斗包拼出技能目录。<c>skills</c> 与 <c>classes</c> 本来就在同一个
    /// <c>battle.json</c> 里：战斗包已经解析过就直接借它的那两段，不必为技能把 4.6MB 再读一遍。
    /// </summary>
    public static SkillCatalog FromBattle(BattleContent battle) =>
        new() { Skills = battle.Skills, Classes = battle.Classes };

    [JsonPropertyName("skills")] public Dictionary<string, SkillDefinition> Skills { get; init; } = new();

    [JsonPropertyName("classes")] public BattleClassDefinition[] Classes { get; init; } = [];

    private Dictionary<string, BattleClassDefinition>? _byId;

    public BattleClassDefinition? Class(string? classId) =>
        classId is null ? null : Index().GetValueOrDefault(classId);

    private Dictionary<string, BattleClassDefinition> Index()
    {
        if (_byId is { } cached) return cached;
        _byId = new Dictionary<string, BattleClassDefinition>();
        foreach (var entry in Classes) _byId[entry.Id] = entry;
        return _byId;
    }

    /// <summary>
    /// 编译全部技能的展示行。原版在 <c>parseBattleCatalog</c> 里逐条 <c>compileSkillDisplay</c>，
    /// 内容对不上就抛错；这里照同样的口径，把问题在加载时暴露出来，而不是等界面画到一半。
    /// </summary>
    public void Prepare()
    {
        foreach (var (id, skill) in Skills)
        {
            var (display, values) = SkillDisplay.Compile(id, skill.Ranks);
            skill.Display = display;
            for (var index = 0; index < skill.Ranks.Count && index < values.Count; index += 1)
                skill.Ranks[index].DisplayValues = values[index];

            if (skill.Companion is { } companion)
            {
                var (companionDisplay, companionValues) = SkillDisplay.Compile(id, companion.Ranks);
                companion.Display = companionDisplay;
                for (var index = 0; index < companion.Ranks.Count; index += 1)
                    companion.Ranks[index].DisplayValues = companionValues[index];
            }

            // 动作的派生字段也在建目录时算一次（原版 build 期跑 compileSkillAction）：
            // 是否要站位、特效与音效清单、逐帧事件索引。
            if (skill.Action is { } action) Combat.SkillActionCompiler.Compile(action);
            if (skill.FollowUpAction is { } followUpAction) Combat.SkillActionCompiler.Compile(followUpAction);
            if (skill.Companion?.Action is { } companionAction) Combat.SkillActionCompiler.Compile(companionAction);
            if (skill.Companion?.FollowUpAction is { } companionFollowUpAction) Combat.SkillActionCompiler.Compile(companionFollowUpAction);
        }
    }

    /// <summary>职业的技能表，对应原版 <c>catalog.classes.find(...).skills</c>。</summary>
    public IReadOnlyList<string> SkillsOf(string? classId) => Class(classId)?.SkillIds ?? [];

    /// <summary>
    /// 伙伴技能是有成长配置的（<c>skill.companion</c> 覆盖部分字段）。原版
    /// <c>skillForGrowth</c> 对主角原样返回；伙伴那条按
    /// <c>{...skill, followUpAction:undefined, passiveUnits:undefined, reactionsByRank:undefined, ...companion}</c>
    /// 展开：等级、动作、后续动作、被动单元与逐级反应表都取伙伴档，主角档的对应值不沿用。
    /// 内容校验要求伙伴块必须写 <c>action</c>（可为 <c>null</c>），所以缺成长块时明确拒绝。
    /// </summary>
    public SkillDefinition SkillForGrowth(string id, bool companion)
    {
        if (!Skills.TryGetValue(id, out var skill)) throw new KeyNotFoundException($"技能不存在：{id}");
        if (!companion) return skill;

        if (skill.Companion is null) throw new InvalidOperationException($"技能缺少伙伴成长配置：{id}");
        return skill.WithGrowth(skill.Companion);
    }
}

/// <summary>一门技能。运行时字段（<see cref="Display"/>）由 <see cref="SkillCatalog.Prepare"/> 填。</summary>
public sealed class SkillDefinition
{
    public const string ActiveKind = "active";

    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary><c>active</c> 主动／<c>passive</c> 被动。技能目录的第三列就是被动。</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("icon")] public string Icon { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    /// <summary>普通学习上限。超过它只能靠技能书，而技能书的等级不进「下一级预览」。</summary>
    [JsonPropertyName("normalMaxLevel")] public int NormalMaxLevel { get; init; }

    /// <summary>学这门技能之前，本职业累计要投多少技能点。</summary>
    [JsonPropertyName("requiredInvestedSkillPoints")] public int RequiredInvestedSkillPoints { get; init; }

    /// <summary>说明段（可能带颜色）。缺省时用 <see cref="Description"/> 一整段。</summary>
    [JsonPropertyName("descriptionParts")] public List<DescriptionTextPart>? DescriptionParts { get; init; }

    [JsonPropertyName("ranks")] public List<SkillRank> Ranks { get; init; } = [];

    /// <summary>
    /// 技能动作（时间轴事件、结算单元、过渡）。被动技能为 <c>null</c>
    /// （原版 <c>action: SkillAction | null</c>）。加载后由 <see cref="SkillCatalog.Prepare"/> 编译派生字段。
    /// </summary>
    [JsonPropertyName("action")] public Combat.SkillAction? Action { get; init; }

    /// <summary>
    /// 私有追击用的动作（原版 <c>followUpAction</c>）：地狱之落雷的那一份，
    /// 由神之定义／地狱之落雷的反应触发，不消耗蓝量与冷却。
    /// </summary>
    [JsonPropertyName("followUpAction")] public Combat.SkillAction? FollowUpAction { get; init; }

    /// <summary>
    /// 逐级反应表：每一级一份「命中之后追加什么」的规则（可能为空档）。
    /// 原版 <c>reactionsByRank</c>；伙伴成长档有自己的一份配置。
    /// </summary>
    [JsonPropertyName("reactionsByRank")]
    public List<List<Combat.SkillReaction>?>? ReactionsByRank { get; init; }

    /// <summary>
    /// 被动单元：按等级给一条常驻属性修正。原版 <c>passiveUnits</c>；
    /// 伙伴成长档有自己的一份配置（见 <see cref="WithGrowth"/>）。
    /// </summary>
    [JsonPropertyName("passiveUnits")] public List<PassiveUnit>? PassiveUnits { get; init; }

    /// <summary>
    /// 伙伴成长块（<c>battle.json</c> 的 <c>skill.companion</c>）：伙伴用自己的一档
    /// <c>ranks</c>／<c>action</c>／<c>requiredInvestedSkillPoints</c>。缺省表示这门技能没有伙伴版。
    /// </summary>
    [JsonPropertyName("companion")] public SkillGrowthDefinition? Companion { get; init; }

    [JsonIgnore] public List<SkillDisplayRow> Display { get; set; } = [];

    public bool IsActive => Kind == ActiveKind;

    /// <summary>
    /// 按成长块换一份技能，对应原版 <c>skillForGrowth</c> 的伙伴分支：
    /// <c>{...skill, followUpAction:undefined, passiveUnits:undefined, reactionsByRank:undefined, ...skill.companion}</c>。
    /// 后续动作、被动单元与逐级反应表采用伙伴配置，不沿用主角的数值。
    /// </summary>
    public SkillDefinition WithGrowth(SkillGrowthDefinition growth) => new()
    {
        Id = Id,
        Name = Name,
        Kind = Kind,
        Icon = Icon,
        Description = Description,
        DescriptionParts = DescriptionParts,
        NormalMaxLevel = NormalMaxLevel,
        RequiredInvestedSkillPoints = growth.RequiredInvestedSkillPoints ?? RequiredInvestedSkillPoints,
        Ranks = growth.Ranks,
        Action = growth.Action,
        FollowUpAction = growth.FollowUpAction,
        PassiveUnits = growth.PassiveUnits,
        ReactionsByRank = growth.ReactionsByRank,
        Companion = Companion,
        Display = growth.Display,
    };

    /// <summary>说明段按原版 <c>skill.descriptionParts ?? [{text: description}]</c> 取。</summary>
    public IReadOnlyList<DescriptionTextPart> Parts() =>
        DescriptionParts is { Count: > 0 } parts ? parts : [DescriptionTextPart.Of(Description)];
}

/// <summary>
/// 一档技能成长：主角与伙伴各有等级、动作、后续动作、被动单元和逐级反应配置。
/// </summary>
public sealed class SkillGrowthDefinition
{
    [JsonPropertyName("requiredInvestedSkillPoints")] public int? RequiredInvestedSkillPoints { get; init; }

    [JsonPropertyName("ranks")] public List<SkillRank> Ranks { get; init; } = [];

    /// <summary>技能动作。被动技能为 <c>null</c>（原版用 <c>action: SkillAction | null</c>）。</summary>
    [JsonPropertyName("action")] public Combat.SkillAction? Action { get; init; }

    [JsonPropertyName("followUpAction")] public Combat.SkillAction? FollowUpAction { get; init; }

    [JsonPropertyName("reactionsByRank")] public List<List<Combat.SkillReaction>?>? ReactionsByRank { get; init; }

    [JsonPropertyName("passiveUnits")] public List<PassiveUnit>? PassiveUnits { get; init; }

    [JsonIgnore] public List<SkillDisplayRow> Display { get; set; } = [];
}

/// <summary>
/// 一个被动单元：给哪个属性、在什么条件下、每级做什么运算。
/// 对应 <c>battle.json</c> 的 <c>passiveUnits</c> 条目。
/// </summary>
public sealed class PassiveUnit
{
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    /// <summary>
    /// <c>always</c>／<c>stealthed</c>／<c>weapon-two-handed</c>／
    /// <c>weapon-short-or-long-sword</c>／<c>weapon-mace</c>。
    /// </summary>
    [JsonPropertyName("condition")] public required string Condition { get; init; }

    /// <summary>每级一条运算；等级越界钳到两端。</summary>
    [JsonPropertyName("ranks")] public List<Combat.CombatOperation> Ranks { get; init; } = [];
}

/// <summary>一级技能数据。</summary>
public sealed class SkillRank
{
    [JsonPropertyName("level")] public int Level { get; init; }

    [JsonPropertyName("manaCost")] public int ManaCost { get; init; }

    [JsonPropertyName("details")] public List<SkillDetailRow> Details { get; init; } = [];

    [JsonPropertyName("requiredCharacterLevel")] public int RequiredCharacterLevel { get; init; }

    [JsonPropertyName("pointCost")] public int PointCost { get; init; }

    [JsonPropertyName("investedSkillPoints")] public int? InvestedSkillPoints { get; init; }

    /// <summary>每行详情编译出来的数值，与 <see cref="Details"/> 一一对应。</summary>
    [JsonIgnore] public double[] DisplayValues { get; set; } = [];
}

/// <summary>作者态的一行详情：标签带上值，值里带单位。</summary>
public sealed class SkillDetailRow
{
    [JsonPropertyName("label")] public string Label { get; init; } = string.Empty;

    [JsonPropertyName("value")] public string Value { get; init; } = string.Empty;

    /// <summary><c>mana</c>／<c>cooldown</c>／<c>effect</c>。缺省时由行号与技能类型推断。</summary>
    [JsonPropertyName("kind")] public string? Kind { get; init; }

    [JsonPropertyName("effectIndex")] public int? EffectIndex { get; init; }

    [JsonPropertyName("valueSpacing")] public bool? ValueSpacing { get; init; }

    [JsonPropertyName("zeroValue")] public string? ZeroValue { get; init; }

    [JsonPropertyName("valueParts")] public List<DescriptionTextPart>? ValueParts { get; init; }
}

/// <summary>一个可玩职业：技能表按「主动1、主动2、被动」的次序排，技能页三列直接照它取。</summary>
public sealed class BattleClassDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    [JsonPropertyName("preview")] public string Preview { get; init; } = string.Empty;

    [JsonPropertyName("skills")] public string[] SkillIds { get; init; } = [];

    /// <summary>战斗外观（含四向攻击素材）。技能目录用不到，普攻解析要它。</summary>
    [JsonPropertyName("actor")] public ActorDefinition Actor { get; init; } = new();

    /// <summary>职业的普攻绑定：规则 id 与四向攻击片段。</summary>
    [JsonPropertyName("basicAttack")] public Combat.BasicAttackBinding? BasicAttack { get; init; }
}
