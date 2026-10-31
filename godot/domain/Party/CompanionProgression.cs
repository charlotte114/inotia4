using System.Text.Json.Serialization;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Party;

/// <summary>
/// 佣兵团技能的作用。原版 <c>CompanionGroupEffect</c> 的二十四项，名字与内容里的键一致。
/// </summary>
public static class CompanionGroupEffects
{
    public static readonly string[] All =
    [
        "low-health-resistance", "sword-damage", "plate-defense", "ancient-legendary-chance",
        "sell-price", "critical-stun-chance", "leather-physical-damage", "chest-quality",
        "magic-damage", "cloth-magic-damage", "magic-resistance", "scroll-drop",
        "buy-discount", "blunt-stun-chance", "experience", "rare-recruit-chance",
        "potion-recovery", "bow-damage", "critical-damage", "material-drop",
        "status-resistance", "two-hand-damage", "potion-cooldown-ms", "equipment-drop",
    ];
}

/// <summary>一条佣兵团技能：名字、说明、图标与数值。对应原版 <c>CompanionGroupSkill</c>。</summary>
public sealed class CompanionGroupSkill
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("effect")] public string Effect { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    [JsonPropertyName("icon")] public string Icon { get; init; } = string.Empty;

    [JsonPropertyName("value")] public int Value { get; init; }

    /// <summary><c>drop-ten-thousandth</c>／<c>milliseconds</c>／<c>percent</c>／<c>flag</c>／<c>per-thousand</c>。</summary>
    [JsonPropertyName("unit")] public string Unit { get; init; } = string.Empty;
}

/// <summary>一门伙伴技能的训练配置：属于哪个职业、第几列、最高几级、每级要多少角色等级。</summary>
public sealed class CompanionTraining
{
    [JsonPropertyName("classId")] public string ClassId { get; init; } = string.Empty;

    [JsonPropertyName("position")] public int Position { get; init; }

    [JsonPropertyName("maxLevel")] public int MaxLevel { get; init; }

    /// <summary>每一级的角色等级门槛，按级次排。</summary>
    [JsonPropertyName("requiredLevels")] public int[] RequiredLevels { get; init; } = [];
}

/// <summary>一枚招募徽章的规则：限定职业、品质权重、是否保底稀有。</summary>
public sealed class CompanionEmblemRule
{
    [JsonPropertyName("classId")] public string? ClassId { get; init; }

    [JsonPropertyName("qualityWeights")] public int[] QualityWeights { get; init; } = [];

    [JsonPropertyName("guaranteedRare")] public bool GuaranteedRare { get; init; }
}

/// <summary>一项属性骰：掷几次、每颗几面。</summary>
public sealed class CompanionStatDie
{
    [JsonPropertyName("sides")] public int Sides { get; init; }

    [JsonPropertyName("count")] public int Count { get; init; }
}

/// <summary>伙伴属性骰：普通与稀有两档，各五项。</summary>
public sealed class CompanionStatDice
{
    [JsonPropertyName("ordinary")] public CompanionStatDie[] Ordinary { get; init; } = [];

    [JsonPropertyName("rare")] public CompanionStatDie[] Rare { get; init; } = [];
}

/// <summary>
/// 伙伴的生成规则。对应 <c>src/domain/companion-progression.ts</c> 的
/// <c>CompanionGenerationRules</c>，字段名与 <c>public/content/companions.json</c> 一致。
/// </summary>
public sealed class CompanionGenerationRules
{
    [JsonPropertyName("emblems")] public Dictionary<string, CompanionEmblemRule> Emblems { get; init; } = new();

    [JsonPropertyName("training")] public Dictionary<string, CompanionTraining> Training { get; init; } = new();

    /// <summary>六个技能位分组：每组给的是「训练表里的 position」。</summary>
    [JsonPropertyName("skillChoices")] public int[][] SkillChoices { get; init; } = [];

    /// <summary>每档品质、每个技能位分组各给一份「抽几个」的权重。</summary>
    [JsonPropertyName("skillCountWeights")] public int[][][] SkillCountWeights { get; init; } = [];

    [JsonPropertyName("statDice")] public Dictionary<string, CompanionStatDice> StatDice { get; init; } = new();

    /// <summary>职业 → 该职业可抽的佣兵团技能。</summary>
    [JsonPropertyName("groupPools")] public Dictionary<string, string[]> GroupPools { get; init; } = new();
}

/// <summary>招募掷定出来的伙伴数值。对应原版 <c>GeneratedCompanion</c>。</summary>
public sealed class GeneratedCompanion
{
    public int Level { get; set; } = 1;

    public PrimaryAttributes BaseAttributes { get; set; } = new();

    /// <summary>技能 id → 这一只的最高可成长等级。</summary>
    public Dictionary<string, int> SkillCaps { get; set; } = new();

    public List<string> GroupSkills { get; set; } = [];

    public GeneratedCompanion Clone() => new()
    {
        Level = Level,
        BaseAttributes = new PrimaryAttributes
        {
            Strength = BaseAttributes.Strength,
            Dexterity = BaseAttributes.Dexterity,
            Vitality = BaseAttributes.Vitality,
            Intelligence = BaseAttributes.Intelligence,
            Mentality = BaseAttributes.Mentality,
        },
        SkillCaps = new Dictionary<string, int>(SkillCaps),
        GroupSkills = [.. GroupSkills],
    };
}

/// <summary>
/// 招募掷骰与伙伴技能成长。逐条照搬 <c>src/domain/companion-progression.ts</c>。
///
/// 掷骰全部走调用方给的 <c>random</c>（原版 <c>random:() =&gt; number</c>），
/// 所以同一串随机值在任何机器上都得到同一只伙伴——测试靠这一点钉住数值。
/// </summary>
public static class CompanionProgression
{
    /// <summary>佣兵职业的抽取次序。徽章没限定职业时按它掷。</summary>
    public static readonly string[] MercenaryClassOrder =
        ["dark-knight", "assassin", "warlock", "priest", "ranger", "warrior"];

    /// <summary>原版 <c>randomInteger</c>：随机值必须落在 [0,1)，越界直接拒绝。</summary>
    public static int RandomInteger(Func<double> random, int minimum, int maximum)
    {
        var value = random();
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value >= 1)
            throw new InvalidOperationException("招募随机值无效");
        return minimum + (int)Math.Floor(value * (maximum - minimum + 1));
    }

    /// <summary>原版 <c>weightedIndex</c>：先掷 0..99，再按权重依次扣减。</summary>
    public static int WeightedIndex(Func<double> random, IReadOnlyList<int> weights)
    {
        var roll = RandomInteger(random, 0, 99);
        for (var index = 0; index < weights.Count; index++)
        {
            roll -= weights[index];
            if (roll < 0) return index;
        }

        return weights.Count;
    }

    /// <summary>不放回地抽一个：抽中的位置用末项补上再弹出。</summary>
    private static T DrawWithoutReplacement<T>(List<T> pool, Func<double> random)
    {
        var index = RandomInteger(random, 0, pool.Count - 1);
        var result = pool[index];
        pool[index] = pool[^1];
        pool.RemoveAt(pool.Count - 1);
        return result;
    }

    /// <summary>
    /// 掷定一只伙伴。原版 <c>generateCompanion</c>：等级在「主角等级 −3 … 主角等级」里取，
    /// 普通与训练两档按技能位分组抽技能、再按品质抽佣兵团技能，最后掷五维。
    /// </summary>
    public static GeneratedCompanion Generate(CompanionGenerationRules rules,
        string classId, int? quality, IReadOnlyList<string> fixedSkills, int heroLevel, Func<double> random)
    {
        var tier = quality ?? 0;
        var level = Math.Max(1, RandomInteger(random, heroLevel - 3, heroLevel));

        var training = rules.Training
            .Where(pair => pair.Value.ClassId == classId)
            .ToList();

        var selected = new List<string>();
        if (tier < 2)
        {
            for (var index = 0; index < rules.SkillChoices.Length; index++)
            {
                var positions = rules.SkillChoices[index];
                var count = WeightedIndex(random, rules.SkillCountWeights[tier][index]) + 1;
                if (count > 3) continue;

                var pool = training
                    .Where(pair => positions.Contains(pair.Value.Position))
                    .Select(pair => pair.Key)
                    .ToList();
                for (var drawn = 0; drawn < count && pool.Count > 0; drawn++)
                    selected.Add(DrawWithoutReplacement(pool, random));
            }
        }
        else
        {
            selected.AddRange(fixedSkills);
        }

        var caps = new Dictionary<string, int>();
        foreach (var id in selected) caps[id] = rules.Training[id].MaxLevel;

        // 随机扣级：前 fullCount 个不扣，接着 reducedCount 个扣 1，其余扣 2，最低 1 级。
        var fullCount = RandomInteger(random, 4, 7);
        var reducedCount = RandomInteger(random, 2, 6);
        var remaining = new List<string>(selected);
        for (var index = 0; remaining.Count > 0; index++)
        {
            var id = DrawWithoutReplacement(remaining, random);
            var cut = index < fullCount ? 0 : index < fullCount + reducedCount ? 1 : 2;
            caps[id] = Math.Max(1, caps[id] - cut);
        }

        var groupPool = new List<string>(rules.GroupPools.GetValueOrDefault(classId) ?? []);
        var groupSkills = new List<string>();
        for (var index = 0; index < (tier < 2 ? 1 : 2) && groupPool.Count > 0; index++)
            groupSkills.Add(DrawWithoutReplacement(groupPool, random));

        var dice = rules.StatDice[classId];
        var rows = tier < 2 ? dice.Ordinary : dice.Rare;
        var values = new int[PrimaryStats.All.Length];
        for (var index = 0; index < PrimaryStats.All.Length; index++)
        {
            var die = rows[index];
            var value = 0;
            for (var roll = 0; roll < die.Count; roll++) value += RandomInteger(random, 1, die.Sides);
            values[index] = value;
        }

        return new GeneratedCompanion
        {
            Level = level,
            BaseAttributes = new PrimaryAttributes
            {
                Strength = values[0],
                Dexterity = values[1],
                Vitality = values[2],
                Intelligence = values[3],
                Mentality = values[4],
            },
            SkillCaps = caps,
            GroupSkills = groupSkills,
        };
    }
}

/// <summary>
/// 佣兵的技能等级：靠角色等级自然成长，不花主角的技能点。
/// 对应原版 <c>CompanionSkillProgression</c>——它继承 <see cref="SkillConfiguration"/>，
/// 只重写「当前等级该有几级」与「写入时只接受成长算出来的值」两条。
/// </summary>
public sealed class CompanionSkillProgression : SkillConfiguration
{
    private readonly Dictionary<string, int> _levels = [];

    private readonly Dictionary<string, CompanionTraining> _training;

    public CompanionSkillProgression(Dictionary<string, int> caps, Dictionary<string, CompanionTraining> training)
    {
        Caps = new Dictionary<string, int>(caps);
        _training = training;
    }

    /// <summary>这一只伙伴每门技能的最高可成长等级。</summary>
    public Dictionary<string, int> Caps { get; }

    /// <summary>按角色等级重算每门技能的当前等级：达到几个门槛就是几级。</summary>
    public void UpdateLevel(int level)
    {
        _levels.Clear();
        foreach (var (id, cap) in Caps)
        {
            var required = _training.TryGetValue(id, out var training) ? training.RequiredLevels : [];
            _levels[id] = required.Take(Math.Min(cap, required.Length)).Count(value => level >= value);
        }

        MarkChanged();
    }

    public Dictionary<string, int> SkillLevels() => new(_levels);

    /// <summary>伙伴的技能等级表按「职业技能表」铺开，数值取当前成长结果。</summary>
    public override SkillLoadout Draft(SkillCatalog catalog, string classId)
    {
        var character = catalog.Class(classId) ?? throw new ArgumentException("职业不存在");
        var levels = new Dictionary<string, int>();
        foreach (var id in character.SkillIds) levels[id] = _levels.GetValueOrDefault(id);
        return new SkillLoadout { Levels = levels };
    }

    /// <summary>
    /// 写入时只接受「成长算出来的那一份」：多给或改了任何一项都拒绝。
    /// 原版对伙伴的这句拒绝语就是「佣兵技能随角色等级成长」。
    /// </summary>
    public override void Save(SkillCatalog catalog, string classId, SkillLoadout draft)
    {
        var character = catalog.Class(classId);
        if (character is null) throw new ArgumentException("技能配置无效");

        var expected = Draft(catalog, classId).Levels;
        foreach (var id in draft.Levels.Keys)
            if (!character.SkillIds.Contains(id)) throw new ArgumentException("佣兵技能随角色等级成长");
        foreach (var id in character.SkillIds)
            if (draft.Levels.GetValueOrDefault(id) != expected.GetValueOrDefault(id))
                throw new ArgumentException("佣兵技能随角色等级成长");

        Loadouts[classId] = draft.Clone();
        MarkChanged();
    }
}
