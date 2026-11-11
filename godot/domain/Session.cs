using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Character;
using Inotia4.Domain.World;

namespace Inotia4.Domain;

/// <summary>
/// 一次游戏的会话状态：人在哪张图、站在哪、朝哪、过了多久。
///
/// 参照原型的 <c>Session</c> 是个大账本，装着任务、背包、队伍、战斗时钟。
/// 这里先只收「跨图必须留住」的那部分——切一次图，人物位置和朝向不能丢，
/// 否则每换一张图都像重新开了一局。战斗、背包、任务会按依赖顺序陆续搬进来。
///
/// 这个类不引用引擎，可以脱离画面测试。
/// </summary>
public sealed class Session
{
    public string MapId { get; private set; } = string.Empty;

    public Vec2 Position { get; private set; }

    public string Facing { get; private set; } = "south";

    /// <summary>从开局累计的游戏时间（毫秒），暂停与切图都不重置。</summary>
    public long GameTimeMs { get; private set; }

    /// <summary>
    /// 第几次进入当前地图。进入**别的地图**才加一；同图内重建（切镜头、重载）
    /// 不算新访问，否则地图上的限时刷新会被反复重置。
    /// </summary>
    public int Visit { get; private set; }

    /// <summary>金币。任务奖励与 <c>money-give</c>/<c>money-take</c> 命令都走这里。</summary>
    public int Money { get; private set; }

    /// <summary>
    /// 累计经验。原版经验记在角色卡上（<c>session.hero.player.experience</c>）；
    /// 有角色卡时这里跟着读，没有时才用会话自己的计数。
    /// </summary>
    public int Experience => Hero?.Player.Experience ?? _experience;

    private int _experience;

    /// <summary>
    /// 背包。参照原型的 <c>Session.bag</c> 在构造时就建好（没有英雄时也会造一个空包）；
    /// 这里由场景在开局时挂上，界面与商店都从这里取。
    /// </summary>
    public Bag? Bag { get; set; }

    /// <summary>限定库存：十八家店共用十六个货位，换图才清。对应原版 <c>session.shops</c>。</summary>
    public ShopVisits Shops { get; } = new();

    /// <summary>
    /// 主角等级。原版读 <c>session.player.level</c>（角色卡上的等级）；
    /// 没有挂角色卡的会话（商店单测）才用这里的兜底值。
    /// </summary>
    public int PlayerLevel
    {
        get => Hero?.Level ?? _playerLevel;
        set => _playerLevel = value;
    }

    private int _playerLevel = 1;

    /// <summary>
    /// 主角的角色卡（原版 <c>session.hero</c>）。等级、经验、生命魔法、技能点、五维都从它读。
    /// 由场景在开局时挂上；没有挂的会话按「没有角色」处理。
    /// </summary>
    public Character.BattleCharacter? Hero { get; set; }

    /// <summary>
    /// 队伍名册（原版 <c>session.party</c>）。有它才有伙伴、佣兵团技能与经验倍率。
    /// </summary>
    public Party.PartyRoster? Party { get; set; }

    /// <summary>任务簿宿主（原版 <c>session.questBook</c> 的入口）。存档要整本任务状态。</summary>
    public Story.QuestJournal? Journal
    {
        get => _journal;
        set
        {
            _journal = value;
            // 旗标与选择在原版住在 storyWorld 里；任务簿接上会话时就转由它保管，
            // 免得两旁各记一份、读档只回来一半。
            if (value is not null) value.StoryWorld = StoryWorld;
        }
    }

    private Story.QuestJournal? _journal;

    /// <summary>
    /// 剧情运行表的捕获口（原版运行表直接住在会话里，Godot 版住在导演里）：
    /// 快照时叫它取一份，没接线就写 <c>null</c>。
    /// </summary>
    public Func<Story.StoryRunSnapshot?>? CaptureStoryRuns { get; set; }

    /// <summary>
    /// 剧情运行表的恢复口：恢复时把存档里那一份交回去。导演还没建出来时（读档发生在界面装配前）
    /// 先记在 <see cref="PendingStoryRuns"/> 里，等导演建好再消费一次。
    /// </summary>
    public Action<Story.StoryRunSnapshot?>? ApplyStoryRuns { get; set; }

    /// <summary>还没交给导演的那份运行表快照（见 <see cref="ApplyStoryRuns"/>）。</summary>
    public Story.StoryRunSnapshot? PendingStoryRuns { get; private set; }

    /// <summary>取走待交的运行表快照（只消费一次）。</summary>
    public Story.StoryRunSnapshot? TakePendingStoryRuns()
    {
        var pending = PendingStoryRuns;
        PendingStoryRuns = null;
        return pending;
    }

    /// <summary>技能进度（原版 <c>session.skills</c>）。按职业记的技能等级与快捷组页码。</summary>
    public Character.StorySkillProgression? Skills { get; set; }

    /// <summary>
    /// 地面掉落（原版 <c>groundLootFor(session)</c> 的 WeakMap 槽）：随会话走，
    /// 切图与读档都保留。
    /// </summary>
    public GroundLootStore GroundLoot { get; } = new();

    /// <summary>掉落保底（原版 <c>session.lootPity</c>）：计数按成员与宝箱存。</summary>
    public LootPity LootPity { get; } = new();

    /// <summary>
    /// 宝箱开启记录与宝箱怪（原版 <c>session.chests</c>）：属于一次地图访问，
    /// 同图重建沿用，换图才清。
    /// </summary>
    public World.ChestVisits Chests { get; } = new();

    /// <summary>
    /// 喝空的泉水（原版 <c>session.springs</c>）：同样属于一次地图访问，换图才清。
    /// </summary>
    public World.SpringVisits Springs { get; } = new();

    /// <summary>
    /// 用掉的一次性摆放（地上插着的剑拔走之后不再出现）：跨地图访问保留，进存档。
    /// </summary>
    public World.PropVisits Props { get; } = new();

    /// <summary>
    /// 恢复药的冷却与持续回复（原版 <c>session.recovery</c>）：全队共用一份时钟。
    /// </summary>
    public RecoveryItems Recovery { get; } = new();

    /// <summary>
    /// 战斗逻辑帧时钟（原版 <c>session.combatClock</c>）。所有战斗角色在一帧里读同一个帧号；
    /// 技能冷却、动作帧、状态时长都挂在它上面，所以它归会话所有、随存档往返，
    /// 而不是场景自己的计数。
    /// </summary>
    public Combat.CombatClock CombatClock { get; } = new();

    /// <summary>当前战斗帧（原版 <c>session.combatTick</c>）。</summary>
    public long CombatTick => CombatClock.Frame;

    private Combat.CombatCooldownStore? _cooldowns;

    /// <summary>
    /// 技能冷却账本（原版 <c>session.cooldowns</c>）：按角色记「可用帧」。
    /// 它读会话时钟，所以两者必须是同一份实例——换一份时钟，冷却就对不上了。
    /// </summary>
    public Combat.CombatCooldownStore Cooldowns =>
        _cooldowns ??= new Combat.CombatCooldownStore(() => CombatClock.Frame);

    /// <summary>
    /// 资源恢复时钟（原版 <c>session.resourceRecovery</c>）：每 31 个逻辑帧一次脉冲。
    /// 原版也放在会话里——切图不该让回血相位重来。
    /// </summary>
    public Combat.CombatResourceRecovery ResourceRecovery { get; } = new();

    /// <summary>
    /// 狂气动画记忆（原版 <c>session.frenzyAnimations</c>）：每个角色上次用到的动画帧数。
    /// 换装只更新已记过的角色，所以它必须跨战斗留存。
    /// </summary>
    public Combat.FrenzyAnimationMemory FrenzyAnimations { get; } = new();

    /// <summary>
    /// 按逻辑帧推进战斗时钟（原版 <c>session.advanceCombatFrames</c>）。
    /// 每一帧先让任务物品生成器过一遍（它按帧检查），再交给调用方结算这一帧；
    /// 回调返回 <c>false</c> 表示当场停住（比如操控权被剧情拿走）。
    /// </summary>
    public void AdvanceCombatFrames(long deltaMs, Func<long, bool> step)
    {
        CombatClock.Advance(deltaMs, frame =>
        {
            QuestItems.Advance(frame,
                quest => Journal is not null && Journal.StatusOf(quest) == Story.QuestStatus.Active,
                GroundLoot);
            return step(frame);
        });
    }

    /// <summary>
    /// 任务物品的地面生成（原版 <c>session.questItemGenerators</c>）：
    /// 任务进行中才落地，捡走后按帧数重刷。
    /// </summary>
    public World.QuestItemGenerators QuestItems { get; } = new();

    /// <summary>
    /// 剧情世界（原版 <c>session.storyWorld</c>）：剧情把世界改成了什么样——谁在哪、
    /// 谁被撤下、哪些敌人禁用或换位、出口开关、旗标与选择、遭遇战进度、当前落点。
    /// 进图时由它投影出地图人物名单。
    /// </summary>
    public Story.StoryWorldState StoryWorld { get; } = new();

    /// <summary>
    /// 写档前由场景写入：这一刻正在演的剧情（脚本/节点/事件/挂着的遭遇战）。
    /// 只用于存档，不进检查点——检查点回退不希望把「演到一半」也一起回滚。
    /// </summary>
    public Story.StoryCursorState? StoryCursor { get; set; }

    /// <summary>读档恢复出来的剧情游标；场景用 <see cref="ConsumePendingStoryCursor"/> 取走一次。</summary>
    public Story.StoryCursorState? PendingStoryCursor { get; private set; }

    /// <summary>取走读档游标（取一次就清空）：续播只该发生一次，换图不该重演。</summary>
    public Story.StoryCursorState? ConsumePendingStoryCursor()
    {
        var cursor = PendingStoryCursor;
        PendingStoryCursor = null;
        return cursor;
    }

    /// <summary>
    /// 换图时要按条件摆出来的人物（原版 <c>campaign.mapEntryPlacements</c>）。
    /// 场景在开局时把内容里的那一份挂上来；没挂就等于这张内容没有进图摆放。
    /// </summary>
    public IReadOnlyList<Story.ActorPlacement> MapEntryPlacements { get; set; } = [];

    /// <summary>普通地图怪被击败后的复活间隔（原版 <c>DEFAULT_ENEMY_RESPAWN_MS</c>）。</summary>
    public const long DefaultEnemyRespawnMs = 60_000;

    /// <summary>
    /// 敌人的当前血魔与死亡计时（原版 <c>session.enemyStates</c>）：键是生成点的稳定 id。
    /// 只记战场外要留住的东西——外观与追敌都在场景里。
    /// </summary>
    private readonly Dictionary<string, EnemyState> _enemyStates = [];

    /// <summary>读一个敌人的状态；没有记录时返回空状态（原版 <c>{...state}</c> 的语义）。</summary>
    public EnemyState EnemyVitals(string id) =>
        _enemyStates.TryGetValue(id, out var state) ? state : new EnemyState();

    /// <summary>把当前血魔写回（原版 <c>setEnemyVitals</c>）。</summary>
    public void SetEnemyVitals(string id, int health, int mana) =>
        _enemyStates[id] = EnemyVitals(id) with { Health = health, Mana = mana };

    /// <summary>
    /// 记一次击败（原版 <c>enemyDefeated</c> 的记状态部分）：一次性生成点记永久死亡，
    /// 其余按复活间隔记到期时间。任务事实与奖励由场景的击杀流程走既有通路。
    /// </summary>
    public void MarkEnemyDefeated(string id, bool respawn, long respawnMs = DefaultEnemyRespawnMs)
    {
        var state = EnemyVitals(id);
        _enemyStates[id] = respawn
            ? state with { DeadPermanently = false, DeadUntilMs = GameTimeMs + respawnMs }
            : state with { DeadPermanently = true, DeadUntilMs = null };
    }

    /// <summary>
    /// 这个生成点现在能不能上台（原版 <c>canSpawnEnemy</c>）：永久死亡永远不行，
    /// 计时未到的也不行；计时到了就把记录清掉、重新满血出场。
    /// </summary>
    public bool CanSpawnEnemy(Content.EnemySpawn spawn)
    {
        // 剧情可以让某个生成点先不可见（<c>remove</c> 命令），这类怪不上场，
        // 与「打死了在等复活」是两件事（原版 canSpawnEnemy 先看剧情可见性）。
        if (!StoryWorld.Visible(spawn.Id)) return false;

        var state = EnemyVitals(spawn.Id);
        if (state.DeadUntilMs is null && !state.DeadPermanently) return true;
        if (state.DeadPermanently || GameTimeMs < state.DeadUntilMs) return false;
        _enemyStates.Remove(spawn.Id);
        return true;
    }

    /// <summary>
    /// 剧情按名移除一个敌人（原版 <c>removeStoryEnemy</c>）：世界状态记「撤下」，
    /// 同时把它记成永久死亡——它不是玩家击杀，所以不发经验、不掉落。
    /// </summary>
    public void RemoveStoryEnemy(string id)
    {
        StoryWorld.Apply(new Story.ToggleEntityCommand("remove", id));
        _enemyStates[id] = EnemyVitals(id) with
        {
            Health = 0,
            DeadPermanently = true,
            DeadUntilMs = null,
        };
    }

    /// <summary>
    /// 捕捉来源（原版 <c>weakenQuestTarget</c> 的 <c>source</c>）：生成点 id 与它倒下的位置。
    /// </summary>
    public readonly record struct EnemySource(string Id, string Map, float X, float Y);

    /// <summary>
    /// 类型 3 任务把低血量的怪变成同格可交互角色，交互之后才记目标次数
    /// （原版 <c>session.weakenQuestTarget</c>）。
    ///
    /// 找的是「进行中任务里，转化目标正是这只怪、且该目标还没计满」的第一条。
    /// 换出来的角色用 <c>scope:"visit"</c> 落位：不带这一条的话，离图后 NPC 还留在世界里，
    /// 可捕捉状态却已随进图清掉，交互永远不成立。
    /// </summary>
    public bool WeakenQuestTarget(string enemyId, EnemySource source)
    {
        var journal = Journal;
        var campaign = journal?.Campaign;
        if (journal is null || campaign is null) return false;

        Story.QuestDefinition? matchedQuest = null;
        Story.QuestTargetChange? matchedChange = null;
        foreach (var quest in campaign.Quests)
        {
            if (journal.StatusOf(quest.Id) != Story.QuestStatus.Active) continue;
            foreach (var change in quest.TargetChanges ?? [])
            {
                if (change.EnemyId != enemyId) continue;
                var goal = quest.Goals.FirstOrDefault(candidate => candidate.Id == change.Goal);
                if (journal.GoalCount(quest.Id, change.Goal) >= (goal?.Quantity ?? 0)) continue;
                matchedQuest = quest;
                matchedChange = change;
                break;
            }

            if (matchedQuest is not null) break;
        }

        if (matchedQuest is null || matchedChange is null) return false;

        // 已经被剧情撤下、或正等着复活的生成点不再换人（原版同样先过 canSpawnEnemy）。
        if (!CanSpawnEnemy(new Content.EnemySpawn { Id = source.Id, EnemyId = enemyId })) return false;

        var targetGoal = matchedQuest.Goals.FirstOrDefault(candidate => candidate.Id == matchedChange.Goal);
        StoryWorld.Apply(new Story.PlaceCommand(new Story.StoryEntityState
        {
            Id = "quest-target:" + source.Id,
            Map = source.Map,
            Actor = matchedChange.Actor,
            CharacterId = targetGoal?.CharacterId,
            Authority = Story.PlacementAuthority.Story,
            X = source.X,
            Y = source.Y,
            Visible = true,
            Hint = !string.IsNullOrEmpty(matchedChange.InteractText)
                ? matchedChange.InteractText
                : matchedChange.ChangedText,
        }, VisitScope: true));

        // 转换不走原版死亡重置：本次进图仍占用源槽，离图后重新登记。
        _enemyStates[source.Id] = new EnemyState
        {
            Health = 1,
            DeadPermanently = true,
            Capture = new EnemyCapture(source.Map, StoryWorld.Visit),
        };
        return true;
    }

    /// <summary>
    /// 玩家跟一个目标交互一次（原版 <c>session.interact</c>）。「去跟某人说话」「去对某个东西
    /// 用一次」本身就是任务目标：进行中任务里指到这个目标的按类型各记一次事实。
    ///
    /// <c>quest-target:</c> 是捕捉换出来的角色，必须先过三道门（本次进图的 capture、
    /// 剧情世界里的实体还在、仍然可见）；任一不成立就不算交互，也不会误记目标。
    /// </summary>
    public bool Interact(string target, string instance, string? characterId = null)
    {
        var journal = Journal;
        if (journal is null) return false;

        var captured = instance.StartsWith("quest-target:", StringComparison.Ordinal);
        if (captured)
        {
            var enemyId = instance["quest-target:".Length..];
            var capture = EnemyVitals(enemyId).Capture;
            var entity = StoryWorld.Entity(instance);
            if (capture is null || capture.Visit != StoryWorld.Visit || entity is null ||
                !StoryWorld.Visible(instance)) return false;
        }

        var goals = journal.WaitingGoals(target, characterId);
        if (goals.Count == 0) return false;

        var remove = captured && (journal.Campaign?.Quests.Any(quest =>
            journal.StatusOf(quest.Id) == Story.QuestStatus.Active &&
            (quest.TargetChanges ?? []).Any(change =>
                change.Actor == target && change.RemoveAfterInteraction)) ?? false);

        foreach (var kind in goals.Select(goal => goal.Kind).Distinct())
            journal.EmitFact(kind, target, kind == "interact" ? "interaction" : "talk", characterId);

        if (remove) StoryWorld.Apply(new Story.ToggleEntityCommand("remove", instance));
        return true;
    }

    /// <summary>
    /// 只把玩家挪到同一张图上的新位置（原版 <c>movePlayer</c>）：不换图、不开新访问，
    /// 只把落点写进剧情世界。
    /// </summary>
    public bool MovePlayer(Story.StoryLocation destination)
    {
        var current = StoryWorld.CurrentLocation;
        if (current is not null && destination.Map != current.Map)
            throw new InvalidOperationException("换图要走剧情转场命令");
        if (current is not null && current.X == destination.X && current.Y == destination.Y &&
            current.Facing == destination.Facing)
            return false;

        StoryWorld.Apply(new Story.TravelCommand(destination));
        return true;
    }

    /// <summary>
    /// 任务掉落判定要用的目标清单（原版 <c>questDropRequirements</c>）：
    /// 运行中、按「目标全达成」结算的任务里，所有物品类目标——要什么、要几个、已持有几个。
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Drops.QuestDropRequirement>> QuestDropRequirements()
    {
        if (Journal is not { } journal || journal.Bag is not { } bag) return [];
        var result = new List<IReadOnlyList<Drops.QuestDropRequirement>>();
        foreach (var id in journal.Book.RunningQuestIds)
        {
            var quest = journal.Campaign?.Quests.FirstOrDefault(quest => quest.Id == id);
            if (quest is null || journal.Book.Status(id) != Story.QuestStatus.Active ||
                quest.Completion != "all")
                continue;
            var goals = quest.Goals.Where(goal => goal.Kind == "item")
                .Select(goal => new Drops.QuestDropRequirement(goal.Target, goal.Quantity, bag.Count(goal.Target)))
                .ToList();
            if (goals.Count > 0) result.Add(goals);
        }

        return result;
    }

    /// <summary>开局地图。对应原版 <c>session.campaign.start.map</c>，商店在建柜台时用它兜底。</summary>
    public string StartMap { get; set; } = string.Empty;

    private static readonly IReadOnlyDictionary<string, int> NoModifiers =
        new Dictionary<string, int>(0);

    /// <summary>
    /// 队伍加成来源。原版读 <c>session.party?.groupModifiers()</c>；这里优先读挂上的名册，
    /// 没有名册时退回可挂的口子，都没有就是「没有任何加成」。
    /// </summary>
    public Func<IReadOnlyDictionary<string, int>>? PartyModifiers { get; set; }

    /// <summary>队伍加成表：买价折扣 <c>buy-discount</c>、售价加成 <c>sell-price</c>（千分比）。</summary>
    public IReadOnlyDictionary<string, int> GroupModifiers() =>
        Party?.GroupModifiers() ?? PartyModifiers?.Invoke() ?? NoModifiers;

    /// <summary>
    /// 发放奖励。回执里的数字是展示用的，真正入账在这里。
    /// 有角色卡时经验进角色卡（原版 <c>hero.addExperience</c>），否则记在会话上。
    /// </summary>
    public void GrantReward(int experience, int money)
    {
        if (experience > 0)
        {
            if (Hero is not null) Hero.AddExperience(experience);
            else _experience += experience;
        }

        Money = int.Max(0, Money + money);   // money 允许是负数（花钱），但不许透支到负
    }

    /// <summary>收钱。对应原版 <c>gainMoney</c>：金额非法就拒绝。</summary>
    public void GainMoney(int amount)
    {
        if (amount < 0 || Money + (long)amount > int.MaxValue)
            throw new InvalidOperationException("金币数量无效");
        Money += amount;
    }

    /// <summary>花钱。对应原版 <c>spendMoney</c>：不足或金额非法就拒绝。</summary>
    public void SpendMoney(int amount)
    {
        if (amount < 0 || amount > Money) throw new InvalidOperationException("金币不足");
        Money -= amount;
    }

    /// <summary>
    /// 一次原子操作（原版 <c>transaction</c>）：中途抛错就整份回滚到动手之前。
    /// 治疗师复活、商店批量买卖这类「扣钱 + 改状态」都靠它保证要么全成、要么全不成。
    /// 快照走 <see cref="CaptureState"/>，与原版 <c>captureState</c> 是同一份粒度。
    /// </summary>
    public void Transaction(Action operation)
    {
        var before = CaptureState();
        try
        {
            operation();
        }
        catch
        {
            RestoreState(before);
            throw;
        }
    }

    /// <inheritdoc cref="Transaction(Action)"/>
    public T Transaction<T>(Func<T> operation)
    {
        var before = CaptureState();
        try
        {
            return operation();
        }
        catch
        {
            RestoreState(before);
            throw;
        }
    }

    public void EnterMap(string mapId, Vec2 spawn, string facing,
        IReadOnlyList<Content.EnemySpawn>? mapEnemySpawns = null,
        IReadOnlyList<Content.QuestItemSpawn>? questItemSpawns = null)
    {
        var entering = mapId != MapId;

        // 原版 session.enterMap：进入另一张地图视为一次新访问，普通地图怪恢复满血；
        // 永久死亡、任务捕捉与宝箱／遭遇怪不在这份名单里，仍按各自规则保留。
        if (entering && mapEnemySpawns is not null) ResetMapEnemies(mapEnemySpawns);

        // 捕捉换出来的角色只在产生它的那次进图有效（原版 enterMap 紧接着的那一遍清理）：
        // 目标图或进图号对不上，源怪就该重新按生成点登记。
        foreach (var id in _enemyStates.Keys.ToArray())
        {
            var capture = _enemyStates[id].Capture;
            if (capture is not null && (capture.Map != mapId || capture.Visit != StoryWorld.Visit))
                _enemyStates.Remove(id);
        }

        // 换图时清掉只属于上一次访问的敌人状态：宝箱怪的随宝箱记录清，
        // 其余非永久死亡的一并清掉（回图即满血重来）。
        if (entering)
        {
            foreach (var chestSpawn in Chests.Spawns) _enemyStates.Remove(chestSpawn.Id);
            if (MapId.Length > 0)
                foreach (var id in _enemyStates.Keys.ToArray())
                    if (!_enemyStates[id].DeadPermanently) _enemyStates.Remove(id);
        }

        if (entering) Visit++;
        MapId = mapId;
        Position = spawn;
        Facing = facing;

        // 换图时按条件摆出「进图人物」（原版 session.enterMap 紧接着的那一段）：
        // 条件成立就以只活一次访问的方式登记，离开这张图自动作废。
        if (entering && MapEntryPlacements.Count > 0)
            foreach (var entry in MapEntryPlacements)
            {
                if (entry.Map != mapId) continue;
                if (Journal is not null && !Story.StoryCondition.Evaluate(entry.Condition, Journal)) continue;

                StoryWorld.Apply(new Story.PlaceCommand(new Story.StoryEntityState
                {
                    Id = entry.Id,
                    Map = entry.Map,
                    Actor = entry.Actor,
                    CharacterId = entry.CharacterId,
                    Authority = Story.PlacementAuthority.Of(entry.Id, null),
                    X = entry.X,
                    Y = entry.Y,
                    Facing = entry.Facing,
                    Visible = true,
                }, VisitScope: true));
            }

        // 原版 session.enterMap 在这里开新的一次地图访问：宝箱开启记录与宝箱怪随之重建。
        Chests.EnterMap(mapId);
        Springs.EnterMap(mapId);
        // 任务物品生成器按「地图 + 访问序号」判定；换图时会把上一次留下的任务物品从地面清掉。
        if (questItemSpawns is not null)
            QuestItems.Enter(mapId, StoryWorld.Visit, questItemSpawns, GroundLoot);
        Shops.EnterMap(mapId);
    }

    /// <summary>新访问重置普通地图怪；永久死亡与一次性生成点保持不变。</summary>
    private void ResetMapEnemies(IReadOnlyList<Content.EnemySpawn> spawns)
    {
        foreach (var spawn in spawns)
        {
            if (spawn.Respawn == false) continue;
            if (_enemyStates.TryGetValue(spawn.Id, out var state) && state.DeadPermanently) continue;
            _enemyStates.Remove(spawn.Id);
        }
    }

    public void Moved(Vec2 position, string facing)
    {
        Position = position;
        Facing = facing;
    }

    public void Advance(long deltaMs)
    {
        if (deltaMs <= 0) return;
        GameTimeMs += deltaMs;
        Recovery.Advance(deltaMs);
    }

    /// <summary>
    /// 会话当前的职业：有角色卡取角色卡的，否则没有（原版还有剧情会话的职业设定一档，
    /// Godot 版会话没有 <c>character</c> 成员）。
    /// </summary>
    public string? ClassId => Hero?.ClassId;

    /// <summary>
    /// 完整快照。对应原版 <c>captureState()</c>——各子系统自己的 <c>CaptureState()</c>
    /// 已经返回新对象，这里只做汇集。任务簿与背包是存档的硬前提，缺了就抛错。
    /// </summary>
    public SessionState CaptureState()
    {
        var journal = Journal ?? throw new InvalidOperationException("会话没有任务簿，不能快照");
        var bag = Bag ?? throw new InvalidOperationException("会话没有背包，不能快照");
        return new SessionState
        {
            ClassId = ClassId,
            QuestBook = journal.Book.CaptureState(),
            Money = Money,
            GameTimeMs = GameTimeMs,
            Bag = bag.CaptureState(),
            Hero = Hero?.CaptureState(),
            Skills = Skills?.CaptureState(),
            Party = Party?.CaptureState(),
            Shops = Shops.CaptureState(),
            GroundLoot = GroundLoot.CaptureState(),
            LootPity = LootPity.CaptureState(),
            Chests = Chests.CaptureState(),
            Springs = Springs.CaptureState(),
            Props = Props.CaptureState(),
            Recovery = Recovery.CaptureState(),
            CombatClock = this.CombatClock.CaptureState(),
            Cooldowns = Cooldowns.CaptureState(),
            FrenzyAnimations = new Combat.FrenzyAnimationState
            {
                Actors = [.. FrenzyAnimations.CaptureState()
                    .Select(pair => new Combat.FrenzyAnimationEntry { Id = pair.Key, Frames = pair.Value })],
            },
            ResourceRecovery = ResourceRecovery.CaptureState(),
            QuestItemGeneration = QuestItems.CaptureState(),
            StoryWorld = StoryWorld.CaptureState(),
            StoryEvents = journal.CaptureEvents(),
            StoryCursor = StoryCursor,
            Enemies = _enemyStates.ToDictionary(pair => pair.Key, pair => pair.Value),
            Receipts = journal.CaptureReceipts(),
            Runtime = CaptureStoryRuns?.Invoke(),
        };
    }

    /// <summary>存档用：GM 调试钉住只是现场状态，写档前剥离（原版 <c>capturePersistentState</c>）。</summary>
    public SessionState CapturePersistentState()
    {
        var state = CaptureState();
        var questBook = state.QuestBook;
        if (questBook.DebugPins.Count > 0)
        {
            state.QuestBook = new Story.QuestBookState
            {
                Version = questBook.Version,
                Quests = questBook.Quests,
                RunningQuestIds = questBook.RunningQuestIds,
                FactSequences = questBook.FactSequences,
                // DebugPins 不进玩家存档（原版 `delete state.questBook.debugPins`）。
            };
        }

        return state;
    }

    /// <summary>
    /// 把存档灌回当前会话。校验全部交给各子系统自己的 <c>RestoreState</c>：
    /// 它们对背包、任务、队伍逐项验；这里只补会话判不了的一条——存档必须出自同一个角色。
    /// 对应原版 <c>restoreState</c>。原版还恢复 storyWorld / runtime / receipts /
    /// 敌人状态 / 战斗时钟等，Godot 版会话没有这些子系统（见 <see cref="SessionState"/>）。
    /// </summary>
    public void RestoreState(SessionState state)
    {
        if (state.ClassId != ClassId || (state.Hero is not null) != (Hero is not null) ||
            (state.Party is not null) != (Party is not null))
            throw new InvalidOperationException("检查点与当前游戏角色不一致");
        var bag = Bag ?? throw new InvalidOperationException("会话没有背包，不能恢复");
        var journal = Journal ?? throw new InvalidOperationException("会话没有任务簿，不能恢复");

        bag.RestoreState(state.Bag);
        if (state.Hero is not null) Hero!.RestoreState(state.Hero);
        if (state.Skills is not null) Skills?.RestoreState(state.Skills);
        if (state.Party is not null) Party!.RestoreState(state.Party);
        journal.Book.RestoreState(state.QuestBook);
        Shops.RestoreState(state.Shops);
        if (state.GroundLoot is not null) GroundLoot.RestoreState(state.GroundLoot);
        if (state.LootPity is not null) LootPity.RestoreState(state.LootPity);
        if (state.Chests is not null) Chests.RestoreState(state.Chests);
        if (state.Springs is not null) Springs.RestoreState(state.Springs);
        if (state.Props is not null) Props.RestoreState(state.Props);
        if (state.Recovery is not null) Recovery.RestoreState(state.Recovery);

        // 战斗时钟先落地，冷却与恢复都按它的帧号解释（原版 restoreState 的次序）。
        // 旧档没有 combatClock：用恢复时钟的已过毫秒折算出帧号与余数。
        var elapsed = state.ResourceRecovery?.ElapsedMs ?? 0;
        CombatClock.RestoreState(state.CombatClock ?? new Combat.CombatClockState
        {
            Frame = elapsed / Combat.CombatClock.LogicFrameMs,
            RemainderMs = elapsed % Combat.CombatClock.LogicFrameMs,
        });
        Cooldowns.RestoreState(state.Cooldowns ?? new Combat.CombatCooldownState());
        FrenzyAnimations.RestoreState(state.FrenzyAnimations is { } frenzy
            ? [.. frenzy.Actors.Select(entry => new KeyValuePair<string, int>(entry.Id, entry.Frames))]
            : []);
        // 恢复时钟总要落到「整帧」上（原版把 elapsedMs 改写成 clock.frame × 60：
        // 毫秒进度只能来自整帧，余数留在战斗时钟里，两个时钟不会各走各的）。
        // 没有 resourceRecovery 的旧档：从头开一轮相位，免得 clock 被拨回去以后
        // 恢复时钟还停在旧帧号上，`advanceToFrame` 会一直拒收。
        ResourceRecovery.RestoreState(new Combat.CombatResourceRecoveryState
        {
            ElapsedMs = CombatClock.Frame * Combat.CombatClock.LogicFrameMs,
            DeadlineTick = state.ResourceRecovery?.DeadlineTick
                           ?? CombatClock.Frame + Combat.CombatResources.RecoveryIntervalFrames - 1,
        });

        if (state.QuestItemGeneration is not null)
            QuestItems.RestoreState(state.QuestItemGeneration, GroundLoot);
        PendingStoryCursor = state.StoryCursor;
        if (state.StoryWorld is not null) StoryWorld.RestoreState(state.StoryWorld);
        // 事件进度必须显式覆盖：读档前这份进程内标记可能是别的存档留下的。
        journal.RestoreEvents(state.StoryEvents);
        // 奖励回执：任务簿已经落到存档那一版，这里按它验「轮次不超前」再填。
        journal.RestoreReceipts(state.Receipts);
        // 剧情运行表：导演还没接上时先存着，等它建好再交（读档可能早于界面装配）。
        if (ApplyStoryRuns is { } applyRuns)
        {
            applyRuns(state.Runtime);
            PendingStoryRuns = null;
        }
        else
        {
            PendingStoryRuns = state.Runtime;
        }

        _enemyStates.Clear();
        foreach (var (id, enemy) in state.Enemies) _enemyStates[id] = enemy;

        Money = state.Money;
        GameTimeMs = state.GameTimeMs;
    }
}

/// <summary>
/// 一个敌人的状态（原版 <c>session.ts</c> 的 <c>EnemyState</c>）：当前血魔与死亡计时。
/// 原版把死亡写成 <c>deadUntil: number|'permanent'</c>，这里拆成「到期毫秒」与「永久」两个字段。
/// </summary>
/// <summary>
/// 一次捕捉：把残血的任务怪换成了可交互角色（原版 <c>enemyStates[id].capture</c>）。
/// <see cref="Visit"/> 是换出来的那次进图号——离图后这份捕捉就作废，
/// 源怪重新按生成点登记。
/// </summary>
public sealed record EnemyCapture(string Map, int Visit);

public sealed record EnemyState
{
    public int? Health { get; init; }

    public int? Mana { get; init; }

    /// <summary>复活到期时间（游戏毫秒）；<c>null</c> 表示没有死亡计时。</summary>
    public long? DeadUntilMs { get; init; }

    /// <summary>永久死亡（一次性生成点）：跨图也不复活。</summary>
    public bool DeadPermanently { get; init; }

    /// <summary>这次进图把它换成了 <c>quest-target:</c> 角色；离图即失效。</summary>
    public EnemyCapture? Capture { get; init; }
}
