using System;
using System.Collections.Generic;
using Inotia4.Domain.Character;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Domain;

/// <summary>
/// 会话状态的存档快照，对应原版 <c>SessionState</c>（<c>session.ts</c>）。
///
/// 原版的这份状态装着整局游戏：任务簿、剧情世界、剧本运行时、奖励收据、敌人状态、
/// 恢复道具、战斗时钟……这里只收 Godot 版已经迁移的子系统——没有的子系统
/// （runtime / receipts / factSequences / frenzyAnimations / partyItemChance / trackedQuest）缺席，
/// 等那些系统搬进来再补字段。字段名与原版一致，方便将来逐字对齐存档 JSON。
/// </summary>
public sealed class SessionState
{
    /// <summary>会话的职业。原版取 <c>session.character?.classId ?? session.hero?.classId</c>。</summary>
    public string? ClassId { get; set; }

    /// <summary>任务簿。原版 <c>session.questBook.captureState()</c>。</summary>
    public QuestBookState QuestBook { get; set; } = new();

    /// <summary>金币。原版 <c>session.money</c>。</summary>
    public int Money { get; set; }

    /// <summary>从开局累计的游戏时间（毫秒）。</summary>
    public long GameTimeMs { get; set; }

    /// <summary>背包账本。原版 <c>session.bag.captureState()</c>。</summary>
    public BagState Bag { get; set; } = new();

    /// <summary>主角角色卡。原版 <c>session.hero?.captureState()</c>。</summary>
    public BattleCharacterState? Hero { get; set; }

    /// <summary>技能配置。原版 <c>session.skills.captureState()</c>。</summary>
    public SkillConfigurationState? Skills { get; set; }

    /// <summary>队伍名册。原版 <c>session.party?.captureState()</c>。</summary>
    public PartyState? Party { get; set; }

    /// <summary>限定库存。原版 <c>session.shops.captureState()</c>。</summary>
    public ShopVisitsState Shops { get; set; } = new();

    /// <summary>地面掉落。原版 <c>session.groundLoot.captureState()</c>。</summary>
    public GroundLootStore.GroundLootState? GroundLoot { get; set; }

    /// <summary>掉落保底计数。原版 <c>session.lootPity.captureState()</c>。</summary>
    public LootPity.LootPityState? LootPity { get; set; }

    /// <summary>宝箱开启记录与宝箱怪。原版 <c>session.chests.captureState()</c>；旧档没有这个字段就按空记录处理。</summary>
    public ChestVisitsState? Chests { get; set; }

    /// <summary>本次地图访问里喝空的泉水。原版 <c>session.springs.captureState()</c>；旧档按空记录处理。</summary>
    public SpringVisitsState? Springs { get; set; }

    /// <summary>
    /// 用掉的一次性摆放（拔走的剑之类），键是「地图:实体」，跨访问保留。
    /// 原版没有这一项（它把这类道具记在自己的对象状态里）；旧档按空记录处理。
    /// </summary>
    public PropVisitsState? Props { get; set; }

    /// <summary>恢复药冷却与持续回复。原版 <c>session.recovery.captureState()</c>；旧档按初始时钟处理。</summary>
    public RecoveryItemsState? Recovery { get; set; }

    /// <summary>任务物品生成器。原版 <c>session.questItemGenerators.captureState()</c>；旧档按未生成处理。</summary>
    public QuestItemGenerationState? QuestItemGeneration { get; set; }

    /// <summary>
    /// 战斗时钟（原版 <c>session.captureState()</c> 的 <c>combatClock</c>）：帧号加余数。
    /// 旧档没有这个字段时，用 <see cref="ResourceRecovery"/> 的 <c>elapsedMs</c> 折算出帧号。
    /// </summary>
    public Combat.CombatClockState? CombatClock { get; set; }

    /// <summary>技能冷却（原版 <c>cooldowns</c>）：按角色记每条技能的可用帧。</summary>
    public Combat.CombatCooldownState? Cooldowns { get; set; }

    /// <summary>
    /// 狂气动画记忆（原版 <c>frenzyAnimations</c>）：每个角色上次用到的动画帧数。
    /// 旧档没有这一项就按「没触发过狂气」处理。
    /// </summary>
    public Combat.FrenzyAnimationState? FrenzyAnimations { get; set; }

    /// <summary>
    /// 资源恢复时钟（原版 <c>resourceRecovery</c>）：已过毫秒与下一脉冲的截止帧。
    /// 读档时它的 <c>elapsedMs</c> 会被时钟帧号覆盖，与原版恢复顺序一致。
    /// </summary>
    public Combat.CombatResourceRecoveryState? ResourceRecovery { get; set; }

    /// <summary>
    /// 剧情世界（原版 <c>session.storyWorld.captureState()</c>）：剧情摆放、撤下、敌人禁用与换位、
    /// 出口开关、旗标、选择、遭遇战进度、当前落点。旧档没有这个字段就按「没有剧情改动」处理。
    /// </summary>
    public StoryWorldSnapshot? StoryWorld { get; set; }

    /// <summary>
    /// 剧情事件进度（开演过 / 播完过的 id）。原版在运行时快照里（<c>story-runtime.ts</c> 的
    /// <c>eventStatus</c>），Godot 版没有运行时对象，单独存一档；旧档没有这个字段就按空表处理。
    /// </summary>
    public StoryEventState? StoryEvents { get; set; }

    /// <summary>
    /// 存档那一刻正在演的剧情（脚本、节点、事件、挂着的遭遇战）。旧档没有这一项就按「没有演到一半」处理。
    /// 原版把它放在运行时快照里随档往返；读档据此从那个节点接着演，而不是从事件入口重来。
    /// </summary>
    public StoryCursorState? StoryCursor { get; set; }

    /// <summary>
    /// 敌人的血魔与死亡计时。原版 <c>session.captureState()</c> 的 <c>enemies</c> 项
    /// （<c>[...enemyStates]</c>，键是生成点的稳定 id）；旧档没有这个字段就按空表处理。
    /// </summary>
    public Dictionary<string, EnemyState> Enemies { get; set; } = new();

    /// <summary>
    /// 任务奖励回执（原版 <c>session.captureState()</c> 的 <c>receipts</c>）：哪一轮结算发了什么。
    /// 「任务完成」弹窗按它列奖励，读档后再弹同一轮也得是同一份数；旧档没有这一项按空表处理。
    /// </summary>
    public List<QuestReceiptState> Receipts { get; set; } = [];

    /// <summary>
    /// 剧情运行表（原版 <c>runtime</c> 里与 run 有关的那几项）：实例身份、序号、游标与状态。
    /// 会话本身不持有导演，捕获与恢复都经 <see cref="Session.CaptureStoryRuns"/>／
    /// <see cref="Session.ApplyStoryRuns"/> 这两根线走；旧档没有这一项按空表处理。
    /// </summary>
    public Story.StoryRunSnapshot? Runtime { get; set; }
}

/// <summary>
/// 一条奖励回执的可序列化形态（原版 <c>QuestSettlement</c>）。
/// 键是「任务 + 轮次」：同一任务重做多轮各有各的回执。
/// </summary>
public sealed class QuestReceiptState
{
    public string Quest { get; set; } = string.Empty;

    public int Cycle { get; set; }

    public int Experience { get; set; }

    public int Money { get; set; }

    public List<QuestReceiptItemState> Items { get; set; } = [];
}

/// <summary>回执里的一行奖励物品。</summary>
public sealed class QuestReceiptItemState
{
    public string Item { get; set; } = string.Empty;

    public int Quantity { get; set; }
}
