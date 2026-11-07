using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Domain.Character;

/// <summary>一位成员的技能等级表。对应原版 <c>SkillLoadout</c>。</summary>
public sealed class SkillLoadout
{
    public Dictionary<string, int> Levels { get; init; } = new();

    public SkillLoadout Clone() => new() { Levels = new Dictionary<string, int>(Levels) };

    public int LevelOf(string id) => Levels.GetValueOrDefault(id);
}

/// <summary>技能配置的存档快照，对应原版 <c>SkillConfigurationState</c>。</summary>
public sealed class SkillConfigurationState
{
    /// <summary>职业 → 技能等级表。</summary>
    public List<KeyValuePair<string, SkillLoadout>> Loadouts { get; init; } = [];

    /// <summary>职业 → 快捷组页码。</summary>
    public List<KeyValuePair<string, int>> Pages { get; init; } = [];

    public SkillConfigurationState Clone()
    {
        var loadouts = new List<KeyValuePair<string, SkillLoadout>>(Loadouts.Count);
        foreach (var (classId, loadout) in Loadouts)
            loadouts.Add(new KeyValuePair<string, SkillLoadout>(classId, loadout.Clone()));

        return new SkillConfigurationState { Loadouts = loadouts, Pages = [.. Pages] };
    }
}

/// <summary>
/// 队员的技能配置：等级、按职业记的快捷组页码，以及「已学会的主动技能」。
/// 逐条照搬 <c>src/domain/skill-configuration.ts</c>；快捷栏本身不在这里
/// （它每组六格、技能与物品共用，存在 <see cref="ShortcutBar"/>）。
/// </summary>
public class SkillConfiguration
{
    protected readonly Dictionary<string, SkillLoadout> Loadouts = new();

    private readonly Dictionary<string, int> _pages = new();

    /// <summary>等级或页码写入后推进，供地图快捷栏判断要不要重画。</summary>
    public int Version { get; private set; }

    protected void MarkChanged() => Version += 1;

    public SkillConfigurationState CaptureState()
    {
        var loadouts = new List<KeyValuePair<string, SkillLoadout>>(Loadouts.Count);
        foreach (var (classId, loadout) in Loadouts)
            loadouts.Add(new KeyValuePair<string, SkillLoadout>(classId, loadout.Clone()));
        return new SkillConfigurationState { Loadouts = loadouts, Pages = [.. _pages] };
    }

    public void RestoreState(SkillConfigurationState state)
    {
        var restored = state.Clone();
        Loadouts.Clear();
        foreach (var (classId, loadout) in restored.Loadouts) Loadouts[classId] = loadout.Clone();
        _pages.Clear();
        foreach (var (classId, page) in restored.Pages) _pages[classId] = page;
        MarkChanged();
    }

    /// <summary>该职业的当前配置；还没配过时按「全部 1 级」铺开一份。</summary>
    public virtual SkillLoadout Draft(SkillCatalog catalog, string classId)
    {
        if (Loadouts.TryGetValue(classId, out var existing)) return existing.Clone();

        var character = catalog.Class(classId) ?? throw new ArgumentException("职业不存在");
        var levels = new Dictionary<string, int>();
        foreach (var id in character.SkillIds) levels[id] = 1;
        return new SkillLoadout { Levels = levels };
    }

    /// <summary>该职业已学会的主动技能，按职业技能表次序。默认快捷栏用它排每组前五格。</summary>
    public List<string> ActiveSkills(SkillCatalog catalog, string classId)
    {
        var character = catalog.Class(classId);
        if (character is null) return [];

        var levels = Draft(catalog, classId).Levels;
        return character.SkillIds
            .Where(id => catalog.Skills.GetValueOrDefault(id)?.IsActive == true && levels.GetValueOrDefault(id) > 0)
            .ToList();
    }

    /// <summary>等级只能通过学习改变：写进来的等级与本职业当前值不一致就拒绝。</summary>
    public virtual void Save(SkillCatalog catalog, string classId, SkillLoadout draft)
    {
        var character = catalog.Class(classId) ?? throw new ArgumentException("技能配置无效");
        var current = Draft(catalog, classId).Levels;
        foreach (var (id, level) in draft.Levels)
        {
            if (!character.SkillIds.Contains(id)) throw new ArgumentException("技能配置无效");
            if (current.GetValueOrDefault(id) != level) throw new ArgumentException("技能等级只能通过学习改变");
        }

        // 原版以职业技能表为准逐项比对：缺键是 undefined，连 0 级也不相等，因此同样拒绝。
        foreach (var id in character.SkillIds)
        {
            if (!draft.Levels.TryGetValue(id, out var level) ||
                level != current.GetValueOrDefault(id))
                throw new ArgumentException("技能等级只能通过学习改变");
        }

        Loadouts[classId] = draft.Clone();
        MarkChanged();
    }

    public int ShortcutPage(string classId) => _pages.GetValueOrDefault(classId);

    /// <summary>
    /// 自检专用：把某职业的技能等级整表换成给定值（不校验点数、前置与上限）。
    /// 正式流程只能经 <see cref="Learn"/>／<see cref="Book"/> 改等级。
    /// </summary>
    public void DebugInstallLevels(string classId, IReadOnlyDictionary<string, int> levels)
    {
        Loadouts[classId] = new SkillLoadout { Levels = new Dictionary<string, int>(levels) };
        MarkChanged();
    }

    public void SetShortcutPage(string classId, int page)
    {
        if (page < 0 || page >= ShortcutLayout.PageCount) throw new ArgumentException("技能组无效");
        _pages[classId] = page;
        MarkChanged();
    }

    public int NextShortcutPage(string classId)
    {
        var page = (ShortcutPage(classId) + 1) % ShortcutLayout.PageCount;
        SetShortcutPage(classId, page);
        return page;
    }
}

/// <summary>
/// 正式游戏的已学技能与快捷栏，菜单与战斗读同一份状态。对应 <c>src/domain/story-skills.ts</c>。
///
/// 原版的 <c>hero</c> 是一个 <c>BattleCharacter</c>，技能点数由
/// 「(等级−1)×每级技能点 ＋ 药水加的 − 已花掉的」算出来；等级、背包都在角色卡上，
/// 所以这里直接持有角色卡，不再自己记点数与等级——两处各记一份就会分叉。
/// </summary>
public sealed class StorySkillProgression : SkillConfiguration
{
    private readonly BattleCharacter? _hero;

    private readonly SkillCatalog? _catalog;

    public StorySkillProgression(BattleCharacter? hero = null, SkillCatalog? catalog = null)
    {
        _hero = hero;
        _catalog = catalog;
    }

    /// <summary>初始化技能点的次数（原版 <c>resetRevision</c>）。</summary>
    public int ResetVersion { get; private set; }

    /// <summary>主角的职业 id；没有角色卡时为空串（原版 <c>this.hero?.classId</c>）。</summary>
    public string ClassId => _hero?.ClassId ?? string.Empty;

    /// <summary>主角的背包——快捷栏就存在这里（每组六格、两组，技能与物品共用）。</summary>
    public Bag Bag => RequireHero().Bag;

    /// <summary>可用技能点。原版直接读 <c>this.hero?.skillPoints ?? 0</c>。</summary>
    public int Points => _hero?.SkillPoints ?? 0;

    private BattleCharacter RequireHero() =>
        _hero ?? throw new InvalidOperationException("技能进度不可用");

    private SkillCatalog RequireCatalog() =>
        _catalog ?? throw new InvalidOperationException("技能进度不可用");

    /// <summary>
    /// 主角的初始配置：第一个技能是职业的初始主动技能（1 级），其余从 0 级开始——
    /// 原版在这里会校验「首个技能必须是主动技能」，对不上直接报错。
    /// </summary>
    public override SkillLoadout Draft(SkillCatalog catalog, string classId)
    {
        if (Loadouts.TryGetValue(classId, out var existing)) return existing.Clone();

        var character = catalog.Class(classId) ?? throw new ArgumentException("职业不存在");
        var starter = character.SkillIds.Length > 0 ? character.SkillIds[0] : null;
        if (starter is null || catalog.Skills.GetValueOrDefault(starter)?.IsActive != true)
            throw new ArgumentException("职业缺少初始主动技能");

        var levels = new Dictionary<string, int>();
        foreach (var id in character.SkillIds) levels[id] = id == starter ? 1 : 0;
        return new SkillLoadout { Levels = levels };
    }

    /// <summary>等级只能通过学习改变；职业必须与角色卡一致（原版 <c>classId !== this.hero?.classId</c>）。</summary>
    public override void Save(SkillCatalog catalog, string classId, SkillLoadout draft)
    {
        var character = catalog.Class(classId);
        if (character is null || classId != _hero?.ClassId) throw new ArgumentException("技能配置无效");

        var current = Draft(catalog, classId).Levels;
        foreach (var id in character.SkillIds)
            if (draft.Levels.GetValueOrDefault(id) != current.GetValueOrDefault(id))
                throw new ArgumentException("技能等级只能通过学习改变");
        foreach (var id in draft.Levels.Keys)
            if (!character.SkillIds.Contains(id)) throw new ArgumentException("技能等级只能通过学习改变");

        Loadouts[classId] = draft.Clone();
        MarkChanged();
    }

    /// <summary>主角自己的快捷栏：默认内容按当前已学会的主动技能与开局消耗品算。</summary>
    public ShortcutBar Bar()
    {
        var hero = RequireHero();
        return ShortcutBar.For(hero.Bag, "player", ActiveSkills(RequireCatalog(), hero.ClassId),
            hero.Bag.Catalog.StartingShortcut);
    }

    private SkillDefinition RequireSkill(string id)
    {
        var catalog = RequireCatalog();
        var skill = catalog.Skills.GetValueOrDefault(id);
        if (skill is null || !catalog.SkillsOf(_hero?.ClassId).Contains(id))
            throw new ArgumentException("请选择本职业的技能");
        return skill;
    }

    public int SkillLevel(string id)
    {
        RequireSkill(id);
        return Draft(RequireCatalog(), RequireHero().ClassId).LevelOf(id);
    }

    /// <summary>按每门技能当前等级的累计行统计，免费初始技能与技能书等级也参与。</summary>
    public int InvestedPoints()
    {
        var catalog = RequireCatalog();
        var character = catalog.Class(_hero?.ClassId);
        if (character is null) return 0;

        var total = 0;
        foreach (var id in character.SkillIds)
        {
            var rank = SkillLevel(id);
            if (rank <= 0) continue;
            var ranks = catalog.Skills[id].Ranks;
            total += ranks[rank - 1].InvestedSkillPoints ?? ranks.Take(rank).Sum(value => value.PointCost);
        }

        return total;
    }

    public SkillLearningRequirements LearningRequirements(string id)
    {
        var skill = RequireSkill(id);
        var level = SkillLevel(id);
        var cost = level < skill.Ranks.Count ? skill.Ranks[level].PointCost : 0;
        var invested = InvestedPoints();
        var required = skill.RequiredInvestedSkillPoints;
        return new SkillLearningRequirements(
            level,
            cost,
            invested,
            required,
            AtLimit: level >= skill.NormalMaxLevel,
            ConditionMet: invested >= required,
            PointsAvailable: Points >= cost);
    }

    public string? LearningProblem(string id)
    {
        var state = LearningRequirements(id);
        if (state.AtLimit) return "已达到普通学习上限";
        if (!state.ConditionMet) return $"条件：投入{state.RequiredInvested}技能点";
        if (!state.PointsAvailable) return $"需要 {state.Cost} 个技能点";
        return null;
    }

    /// <summary>学一级：扣点、写等级。失败时抛错，界面把消息原样显示。</summary>
    public int Learn(string id)
    {
        var problem = LearningProblem(id);
        if (problem is not null) throw new InvalidOperationException(problem);

        var skill = RequireSkill(id);
        var next = SkillLevel(id) + 1;
        var draft = Draft(RequireCatalog(), RequireHero().ClassId);
        draft.Levels[id] = next;
        Loadouts[RequireHero().ClassId] = draft;
        MarkChanged();
        RequireHero().SpendSkillPoints(skill.Ranks[next - 1].PointCost);
        return next;
    }

    /// <summary>技能书只能用在已到普通学习上限的技能上。</summary>
    public string? BookProblem(string id)
    {
        var skill = RequireSkill(id);
        var rank = SkillLevel(id);
        if (rank < skill.NormalMaxLevel) return $"技能达到 {skill.NormalMaxLevel} 级后才能使用技能书";
        if (rank >= skill.Ranks.Count) return "技能已达到最高等级";
        return null;
    }

    public int Book(string id)
    {
        var problem = BookProblem(id);
        if (problem is not null) throw new InvalidOperationException(problem);

        var draft = Draft(RequireCatalog(), RequireHero().ClassId);
        var next = draft.Levels[id] + 1;
        draft.Levels[id] = next;
        Loadouts[RequireHero().ClassId] = draft;
        MarkChanged();
        return next;
    }

    /// <summary>
    /// 初始化技能点：清等级与技能点，快捷栏退回默认（初始技能在第一格、其它格清空）。
    /// 原版顺序：重置次数 +1 → 删等级表 → 页码归零 → 快捷栏退回默认 → 角色卡清零点数。
    /// </summary>
    public void Reset()
    {
        var hero = RequireHero();
        var catalog = RequireCatalog();

        ResetVersion += 1;
        Loadouts.Remove(hero.ClassId);
        MarkChanged();
        SetShortcutPage(hero.ClassId, 0);
        hero.Bag.SetShortcuts("player",
            ShortcutLayout.DefaultRow(ActiveSkills(catalog, hero.ClassId), hero.Bag.Catalog.StartingShortcut));
        hero.ResetSkillPoints();
    }

    /// <summary>该技能是否登记在主角的快捷栏上；手动技能只允许快捷栏里的技能起手。</summary>
    public bool IsEquipped(string id) => SkillLevel(id) > 0 && Bar().Assigned(ShortcutEntry.SkillKind, id);

    /// <summary>
    /// 物品用途里属于技能进度的三种：技能书学一级、洗点、卓越灵药给一点技能点。
    /// 对应原版 <c>applyItem</c>；其余用途返回 <c>null</c>，由背包自己结算。
    /// </summary>
    public string? ApplyItem(string itemId, string? skillId = null)
    {
        var hero = RequireHero();
        if (!hero.Bag.Catalog.Items.TryGetValue(itemId, out var item)) return null;

        if (item.Use?.Kind == ItemUseRules.Learn)
        {
            if (skillId is null) throw new InvalidOperationException("请选择本职业的技能");
            var rank = Book(skillId);
            return $"{RequireSkill(skillId).Name}提升至 {rank} 级";
        }

        if (item.Use?.Kind == ItemUseRules.ResetSkills)
        {
            Reset();
            return "已初始化技能与技能点";
        }

        if (itemId == ItemUseRules.SkillPointItem)
        {
            hero.GrantSkillPoint();
            return "获得 1 个技能点";
        }

        return null;
    }
}
