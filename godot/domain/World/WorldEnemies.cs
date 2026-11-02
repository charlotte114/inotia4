using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Story;

namespace InotiaStory.Domain.World;

/// <summary>
/// 一个世界刷怪点（原版 <c>world-enemies.ts</c> 的 <c>WorldSpawn</c>＝
/// <c>EnemySpawn | CampaignEnemyPlacement</c>）。地图自带的、剧情摆的、宝箱怪都归成这一种。
/// </summary>
public sealed record WorldSpawn(
    string Id,
    string EnemyId,
    float X,
    float Y,
    int? TierLevel = null,
    bool BreakableEligible = false,
    bool Respawn = true,
    string? ActiveQuest = null,
    string? RewardItem = null)
{
    public static WorldSpawn From(EnemySpawn spawn) => new(
        spawn.Id, spawn.EnemyId, spawn.X, spawn.Y, spawn.TierLevel, spawn.BreakableEligible,
        spawn.Respawn != false);

    public static WorldSpawn From(ChestEnemySpawn spawn) => new(
        spawn.Id, spawn.EnemyId, spawn.X, spawn.Y, Respawn: spawn.Respawn);
}

/// <summary>任务关键敌人的只读快照（原版 <c>QuestEnemySnapshot</c>）。</summary>
public sealed record QuestEnemySnapshot(int Revision, IReadOnlySet<string> Ids);

/// <summary>任务关键敌人的来源（原版 <c>QuestEnemyProvider</c>）。</summary>
public interface IQuestEnemyProvider
{
    QuestEnemySnapshot Snapshot();
}

/// <summary>
/// 名册要用到的剧情世界投影（原版直接读 <c>session.storyWorld</c> 的同几个方法）。
///
/// 默认读取当前会话的剧情世界；测试也可以显式提供一份独立投影。
/// </summary>
public interface IStoryEnemyWorld
{
    /// <summary>每次剧情世界变化递增；名册按它判缓存是否过期。</summary>
    int Revision { get; }

    /// <summary>这张图上的这个敌人是否可用（剧情可以按图禁用它）。</summary>
    bool EnemyAvailable(string mapId, string enemyId);

    /// <summary>这个物件是不是被剧情隐藏／移除了。</summary>
    bool Visible(string id);

    /// <summary>剧情指定的敌人落点（<c>enemy-location</c> 命令）。</summary>
    IReadOnlyList<WorldSpawn> EnemySpawns(string mapId);

    /// <summary>
    /// 剧情正在进行的遭遇战（原版 <c>storyWorld.activeEncounters</c>）。
    /// 名册把它们的刷怪点铺到对应地图上——遭遇战就是地图上多出这几只怪。
    /// </summary>
    IReadOnlyList<StoryEncounter> ActiveEncounters { get; }
}

/// <summary>空剧情世界：没有任何禁用标记、没有剧情落点（新档开局时的实际状态）。</summary>
public sealed class EmptyStoryEnemyWorld : IStoryEnemyWorld
{
    public static readonly EmptyStoryEnemyWorld Instance = new();

    public int Revision => 0;

    public bool EnemyAvailable(string mapId, string enemyId) => true;

    public bool Visible(string id) => true;

    public IReadOnlyList<WorldSpawn> EnemySpawns(string mapId) => [];

    public IReadOnlyList<StoryEncounter> ActiveEncounters => [];
}

/// <summary>
/// 真正的剧情世界投影（原版 <c>WorldEnemyRoster</c> 直接读 <c>session.storyWorld</c> 的同几个方法）。
/// 名册只读这几项：版本号、按图禁用、物件可见性、剧情指定的敌人落点。
/// </summary>
public sealed class StoryWorldEnemyWorld(StoryWorldState world) : IStoryEnemyWorld
{
    public int Revision => world.Revision;

    public bool EnemyAvailable(string mapId, string enemyId) => world.EnemyAvailable(mapId, enemyId);

    public bool Visible(string id) => world.Visible(id);

    public IReadOnlyList<WorldSpawn> EnemySpawns(string mapId) => world.EnemySpawns(mapId)
        .Select(location => new WorldSpawn(
            location.Id, location.EnemyId, location.X, location.Y, Respawn: location.Respawn != false))
        .ToArray();

    public IReadOnlyList<StoryEncounter> ActiveEncounters => world.ActiveEncounters;
}

/// <summary>一次档位选择可用的外部判断（原版 <c>MapSpawnSelectionOptions</c>）。</summary>
public sealed record MapSpawnSelectionOptions(
    IReadOnlySet<string>? QuestEnemies = null,
    Func<WorldSpawn, bool>? Spawnable = null);

/// <summary>档位选择与名册（原版 <c>src/domain/world-enemies.ts</c>）。</summary>
public static class WorldEnemyRules
{
    /// <summary>本图出现过的档位等级，升序。</summary>
    public static int[] TierLevels(IEnumerable<WorldSpawn> spawns) =>
        spawns.Where(spawn => spawn.TierLevel is not null).Select(spawn => spawn.TierLevel!.Value)
            .Distinct().OrderBy(value => value).ToArray();

    /// <summary>
    /// 按主角等级选择地图的敌人档位：取不超过主角等级的最高档，低于全部档位时用最低档；
    /// 进行中任务的关键敌人无视档位保留。整个静态选择在当前剧情下都不可生成时，
    /// 只向更低的一档回退一次，避免提前放出未来章节的敌人。
    /// </summary>
    public static IReadOnlyList<WorldSpawn> SelectMapSpawns(
        IReadOnlyList<WorldSpawn> raw,
        IReadOnlyList<WorldSpawn> questSpawns,
        int heroLevel,
        MapSpawnSelectionOptions? options = null)
    {
        options ??= new MapSpawnSelectionOptions();
        var tiers = TierLevels(raw);
        if (tiers.Length == 0) return [.. raw, .. questSpawns];

        var selected = tiers[0];
        foreach (var tier in tiers)
            if (tier <= heroLevel) selected = tier;

        var questEnemies = options.QuestEnemies;
        var spawnable = options.Spawnable ?? (_ => true);
        var chosen = new HashSet<int>();
        for (var index = 0; index < raw.Count; index += 1)
        {
            var spawn = raw[index];
            if (spawn.TierLevel is null || spawn.TierLevel == selected ||
                (questEnemies?.Contains(spawn.EnemyId) ?? false))
                chosen.Add(index);
        }

        var baseSpawns = chosen.OrderBy(index => index).Select(index => raw[index]).ToArray();
        if (!baseSpawns.Concat(questSpawns).Any(spawnable))
        {
            // 只补更低的一档，并用它替换不可用的选中档；没有低档可用就保持空图。
            foreach (var tier in tiers.Where(value => value < selected).Reverse())
            {
                var indices = raw.Select((spawn, index) => (spawn, index))
                    .Where(pair => pair.spawn.TierLevel == tier).Select(pair => pair.index).ToArray();
                if (!indices.Any(index => spawnable(raw[index]))) continue;

                foreach (var (spawn, index) in raw.Select((spawn, index) => (spawn, index)))
                {
                    if (spawn.TierLevel == selected && !(questEnemies?.Contains(spawn.EnemyId) ?? false))
                        chosen.Remove(index);
                }

                foreach (var index in indices) chosen.Add(index);
                break;
            }
        }

        return [.. raw.Where((_, index) => chosen.Contains(index)), .. questSpawns];
    }
}

/// <summary>
/// 一张图上的敌人名册（原版 <c>WorldEnemyRoster</c>）：稳定生成点 id、可破坏物替换、
/// 任务关键敌人、剧本遭遇战，以及与场景实例的对齐（<see cref="Refresh"/> 给出该加谁、该撤谁）。
///
/// 与原版的差异：<c>session.enterMap</c> 由场景在造名册之前调用（原版在构造函数里调）。
/// </summary>
public sealed class WorldEnemyRoster : EnemyRoster
{
    private readonly Session _session;
    private readonly string _mapId;
    private readonly IReadOnlyList<WorldSpawn> _rawMapSpawns;
    private readonly IReadOnlyList<WorldSpawn> _bandSpawns;
    private readonly HashSet<string> _mapSpawnIds;
    private readonly int _heroLevel;
    private readonly IQuestEnemyProvider? _questEnemies;
    private readonly string? _breakableSpawn;
    private readonly Func<double> _random;
    private readonly IStoryEnemyWorld _story;

    /// <summary>本次进图每个静态生成槽的替换结果；槽位真正离场时清掉，重新掷。</summary>
    private readonly Dictionary<string, string> _breakableRolls = [];

    /// <summary>可能被可破坏物替换的静态槽，按生成点 id 索引；恢复名册时据此对齐替换结果。</summary>
    private readonly IReadOnlyDictionary<string, WorldSpawn> _breakableSlots;

    /// <summary>本次进图累计的任务关键敌人；只增不减，避免任务完成时撤掉正在交战的怪。</summary>
    private readonly HashSet<string> _questSpawnIds = [];

    private readonly Dictionary<string, WorldSpawn> _sources = [];

    /// <summary>可破坏物替换结果的版本：缓存重建后必须重新掷骰。</summary>
    private int _breakableRevision;

    private (string Key, IReadOnlyList<WorldSpawn> Value)? _spawnsCache;

    public WorldEnemyRoster(Session session, string mapId, IReadOnlyList<EnemySpawn> mapSpawns,
        IReadOnlyList<WorldSpawn> questSpawns, int heroLevel, string? breakableSpawn,
        IQuestEnemyProvider? questEnemies = null, Func<double>? random = null,
        IStoryEnemyWorld? story = null)
    {
        _session = session;
        _mapId = mapId;
        _heroLevel = heroLevel;
        _questEnemies = questEnemies;
        _breakableSpawn = breakableSpawn;
        _random = random ?? (() => 1.0);
        _story = story ?? new StoryWorldEnemyWorld(session.StoryWorld);
        _rawMapSpawns = mapSpawns.Select(WorldSpawn.From).ToArray();

        _breakableSlots = _rawMapSpawns.Concat(questSpawns)
            .Where(spawn => spawn.BreakableEligible)
            .GroupBy(spawn => spawn.Id)
            .ToDictionary(group => group.Key, group => group.First());

        SetPartySize(_session.Party?.ActiveSize ?? 1, []);
        CollectQuestSpawns();
        _bandSpawns = WorldEnemyRules.SelectMapSpawns(_rawMapSpawns, questSpawns, heroLevel,
            new MapSpawnSelectionOptions(_questSpawnIds, StorySpawnable));
        _mapSpawnIds = _bandSpawns.Select(spawn => spawn.Id).ToHashSet();

        foreach (var spawn in Spawns) _sources[spawn.Id] = spawn;
        Refresh();
    }

    /// <summary>本图当前该在场的刷怪点（按剧情资格与可破坏物替换算好，带缓存）。</summary>
    public IReadOnlyList<WorldSpawn> Spawns
    {
        get
        {
            var questRevision = CollectQuestSpawns();
            var key = $"{_story.Revision}|{_session.Chests.Revision}|{questRevision}|{_questSpawnIds.Count}|{_breakableRevision}";
            if (_spawnsCache is { } cached && cached.Key == key) return cached.Value;

            var extras = _questSpawnIds.Count > 0
                ? _rawMapSpawns.Where(spawn => _questSpawnIds.Contains(spawn.EnemyId) &&
                                               !_mapSpawnIds.Contains(spawn.Id))
                : [];

            var value = new List<WorldSpawn>();
            value.AddRange(_bandSpawns.Where(spawn => _story.EnemyAvailable(_mapId, spawn.EnemyId))
                .Select(BreakableSpawnFor));
            value.AddRange(extras.Where(spawn => _story.EnemyAvailable(_mapId, spawn.EnemyId))
                .Select(BreakableSpawnFor));
            value.AddRange(_story.EnemySpawns(_mapId));
            value.AddRange(_session.Chests.Spawns.Select(WorldSpawn.From));

            // 剧本遭遇战：每场遭遇有自己的实例 id，同图两场同名敌人也各记各的血。
            value.AddRange(_story.ActiveEncounters
                .Where(encounter => encounter.Map == _mapId)
                .SelectMany(encounter => encounter.Spawns.Select(spawn => new WorldSpawn(
                    EncounterSpawnId(encounter.Id, spawn.Id), spawn.EnemyId, spawn.X, spawn.Y,
                    Respawn: false))));

            _spawnsCache = (key, value);
            return value;
        }
    }

    /// <summary>
    /// 已经打完的遭遇战（原版 <c>completedEncounters()</c>）：本图、状态 active、
    /// 有刷怪点，且每个生成点都死了（被剧情接走的捕捉不算击杀）。
    /// </summary>
    public IReadOnlyList<StoryEncounter> CompletedEncounters =>
        _story.ActiveEncounters
            .Where(encounter => encounter.Map == _mapId && encounter.Spawns.Count > 0)
            .Where(encounter => encounter.Spawns.All(spawn =>
            {
                var state = _session.EnemyVitals(EncounterSpawnId(encounter.Id, spawn.Id));
                // 原版：死了且不是被剧情接走（capture）。换成可交互目标的生成点不算清场。
                return (state.DeadPermanently || state.DeadUntilMs is not null) && state.Capture is null;
            }))
            .ToArray();

    /// <summary>一场遭遇里某个刷怪点的稳定 id（原版 <c>encounterSpawnId</c>）。</summary>
    public static string EncounterSpawnId(string encounter, string spawn) => $"{encounter}:{spawn}";

    /// <summary>某个生成点当前对应的刷怪点；死亡结算要靠它拿到真实敌人身份。</summary>
    public WorldSpawn? Source(string id) => _sources.GetValueOrDefault(id);

    public override void RestoreState(EnemyRosterState state)
    {
        base.RestoreState(state);

        // 可破坏物槽的替换结果必须跟着名册里的身份走，否则下一次 refresh 会把同 key
        // 当成「换了只怪」，先删再按新随机身份加回，与场上实例错开。
        foreach (var placed in Enemies)
        {
            if (!_breakableSlots.TryGetValue(placed.Key, out var slot)) continue;
            if (_questSpawnIds.Contains(slot.EnemyId)) _breakableRolls.Remove(placed.Key);
            else _breakableRolls[placed.Key] = placed.EnemyId;
        }

        _breakableRevision++;
        _sources.Clear();
        foreach (var spawn in Spawns) _sources[spawn.Id] = spawn;
    }

    /// <summary>
    /// 让名册与当前该在场的刷怪点对齐：撤掉离场的、补上新来的。返回增删明细。
    /// </summary>
    public (IReadOnlyList<PlacedEnemy> Added, IReadOnlyList<string> Removed) Refresh()
    {
        var added = new List<PlacedEnemy>();
        var removed = new List<string>();

        var spawns = Spawns;
        var active = new HashSet<string>();
        var current = new Dictionary<string, WorldSpawn>();
        foreach (var spawn in spawns)
        {
            active.Add(spawn.Id);
            current[spawn.Id] = spawn;
        }

        var present = Enemies.Select(enemy => enemy.Key).ToHashSet();
        foreach (var placed in Enemies.ToArray())
        {
            var spawn = current.GetValueOrDefault(placed.Key) ?? Source(placed.Key);
            if (spawn is null) continue;

            // 槽位离场（死亡、隐藏、从本次生成集合消失）才丢弃替换结果，下次出现重掷。
            var leaving = !active.Contains(spawn.Id) || !CanSpawn(spawn);
            // 同 key 换身份只是这一槽改了外观，缓存仍是本次访问的结果，下一帧不能再掷一次。
            if (!leaving && placed.EnemyId == spawn.EnemyId) continue;

            base.RemoveEnemy(placed.Key);
            present.Remove(placed.Key);
            removed.Add(placed.Key);
            if (!leaving) continue;
            _breakableRolls.Remove(placed.Key);
            _breakableRevision++;
        }

        foreach (var spawn in spawns)
        {
            _sources[spawn.Id] = spawn;
            if (!CanSpawn(spawn) || present.Contains(spawn.Id)) continue;

            var vitals = _session.EnemyVitals(spawn.Id);
            var placed = new PlacedEnemy
            {
                Key = spawn.Id, EnemyId = spawn.EnemyId, X = spawn.X, Y = spawn.Y,
                Health = vitals.Health, Mana = vitals.Mana,
            };
            RestoreEnemy(placed);
            present.Add(spawn.Id);
            added.Add(placed);
        }

        return (added, removed);
    }

    /// <summary>血魔改动同步写回会话（原版覆写 setEnemyHealth／setEnemyMana 的用意）。</summary>
    public void SetEnemyVitals(string key, int health, int mana) => _session.SetEnemyVitals(key, health, mana);

    public override void SetEnemyHealth(string key, int value, EnemyDefinition definition)
    {
        base.SetEnemyHealth(key, value, definition);
        PersistVitals(key, definition);
    }

    public override void SetEnemyMana(string key, int value, EnemyDefinition definition)
    {
        base.SetEnemyMana(key, value, definition);
        PersistVitals(key, definition);
    }

    public override void SetPartySize(int size, IReadOnlyList<EnemyDefinition> definitions)
    {
        if (size == PartySize) return;
        base.SetPartySize(size, definitions);
        foreach (var placed in Enemies)
        {
            var definition = definitions.FirstOrDefault(enemy => enemy.Id == placed.EnemyId);
            if (definition is not null) PersistVitals(placed.Key, definition);
        }
    }

    private void PersistVitals(string key, EnemyDefinition definition)
    {
        var snapshot = EnemySnapshot(key, definition, _session.Hero?.Level ?? 1);
        if (snapshot is not null) _session.SetEnemyVitals(key, snapshot.Health, snapshot.Mana);
    }

    /// <summary>把刷怪点转成会话要的 <see cref="EnemySpawn"/>（判定可生成、记死亡都用它）。</summary>
    public static EnemySpawn ToEnemySpawn(WorldSpawn spawn) => new()
    {
        Id = spawn.Id, EnemyId = spawn.EnemyId, X = spawn.X, Y = spawn.Y,
        TierLevel = spawn.TierLevel, BreakableEligible = spawn.BreakableEligible,
        Respawn = spawn.Respawn ? null : false,
    };

    private WorldSpawn BreakableSpawnFor(WorldSpawn spawn)
    {
        if (!spawn.BreakableEligible) return spawn;

        // 任务关键敌人优先：任务目标出现时恢复原怪，并让 refresh 替换掉已生成的景物。
        if (_questSpawnIds.Contains(spawn.EnemyId))
        {
            _breakableRolls.Remove(spawn.Id);
            _breakableRevision++;
            return spawn;
        }

        if (!_breakableRolls.TryGetValue(spawn.Id, out var enemyId))
        {
            enemyId = RollBreakableEnemy(spawn.EnemyId);
            _breakableRolls[spawn.Id] = enemyId;
            _breakableRevision++;
        }

        return enemyId == spawn.EnemyId ? spawn : spawn with { EnemyId = enemyId };
    }

    /// <summary>可破坏物替换：5% 换成本图的罐子／树丛怪，再 2% 换成箱子怪。</summary>
    private string RollBreakableEnemy(string original)
    {
        var roll = (int)Math.Floor(_random() * 100);
        var ids = Drops.BreakableEnemyIds;
        switch (_breakableSpawn)
        {
            case "bush":
                if (roll < 5) return ids["bush"];
                if (roll < 7) return ids["box"];
                break;
            case "jar":
                if (roll < 5) return ids["jar"];
                if (roll < 7) return ids["box"];
                break;
            default:
                if (roll < 5) return ids["box"];
                break;
        }

        return original;
    }

    /// <summary>把任务簿里进行中任务的关键敌人并进来，返回任务簿版本（缓存键要它）。</summary>
    private int CollectQuestSpawns()
    {
        var snapshot = _questEnemies?.Snapshot();
        if (snapshot is null) return 0;
        foreach (var id in snapshot.Ids) _questSpawnIds.Add(id);
        return snapshot.Revision;
    }

    /// <summary>剧情资格：进行中的任务槽、剧情可见性、敌人可用性；不看死亡与刷新计时。</summary>
    private bool StorySpawnable(WorldSpawn spawn)
    {
        if (spawn.ActiveQuest is { Length: > 0 } quest &&
            _session.Journal?.Book.Status(quest) != QuestStatus.Active)
            return false;
        return _story.Visible(spawn.Id) && _story.EnemyAvailable(_mapId, spawn.EnemyId);
    }

    private bool CanSpawn(WorldSpawn spawn) =>
        StorySpawnable(spawn) && _session.CanSpawnEnemy(ToEnemySpawn(spawn));
}
