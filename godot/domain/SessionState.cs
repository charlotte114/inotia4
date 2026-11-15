using System;
using System.Collections.Generic;
using Inotia4.Domain.Character;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Domain;

/// <summary>
/// 会话状态的存档快照：一局游戏里所有会变化、且重开要继续的部分。
///
/// 任务簿、剧情世界、剧本进度、奖励回执、敌人状态、恢复道具、战斗时钟都在这里。
/// 还没接上的子系统（运行时对象、回执序号、狂气动画、伙伴物品概率、追踪任务）暂不收，
/// 等对应系统做进来再补字段。字段名沿用一套固定的叫法，方便读档时逐字比对存档 JSON。
/// </summary>
public sealed class SessionState
{
    /// <summary>会话的职业：谁在操控就记谁——有过角色卡就取角色卡的，否则取主角的。</summary>
    public string? ClassId { get; set; }

    /// <summary>任务簿：接过哪些任务、做到哪一步、记过哪些事实。</summary>
    public QuestBookState QuestBook { get; set; } = new();

    /// <summary>金币。</summary>
    public int Money { get; set; }

    /// <summary>从开局累计的游戏时间（毫秒）。</summary>
    public long GameTimeMs { get; set; }

    /// <summary>背包账本：格子、堆叠、装备与快捷栏。</summary>
    public BagState Bag { get; set; } = new();

    /// <summary>主角角色卡：等级、经验、属性点、当前血魔。</summary>
    public BattleCharacterState? Hero { get; set; }

    /// <summary>技能配置：学过哪些、编进哪几格快捷位。</summary>
    public SkillConfigurationState? Skills { get; set; }

    /// <summary>队伍名册：上阵伙伴与佣兵、各自的等级与装备。</summary>
    public PartyState? Party { get; set; }

    /// <summary>限定库存：每个商店买走几件、还剩几件。</summary>
    public ShopVisitsState Shops { get; set; } = new();

    /// <summary>地面掉落：每张图上还没人捡的东西。</summary>
    public GroundLootStore.GroundLootState? GroundLoot { get; set; }

    /// <summary>掉落保底计数：连着几次没出好东西，攒到哪儿了。</summary>
    public LootPity.LootPityState? LootPity { get; set; }

    /// <summary>宝箱开启记录与宝箱怪：哪些箱子开过、哪只是宝箱怪；旧档没有这个字段就按空记录处理。</summary>
    public ChestVisitsState? Chests { get; set; }

    /// <summary>本次地图访问里喝空的泉水；旧档按空记录处理。</summary>
    public SpringVisitsState? Springs { get; set; }

    /// <summary>
    /// 用掉的一次性摆放（拔走的剑之类），键是「地图:实体」，跨访问保留。
    /// 这类道具在原版记在各自的对象状态里，这里单独收一档；旧档按空记录处理。
    /// </summary>
    public PropVisitsState? Props { get; set; }

    /// <summary>恢复药冷却与持续回复；旧档按初始时钟处理。</summary>
    public RecoveryItemsState? Recovery { get; set; }

    /// <summary>任务物品的生成进度：哪个生成点还在等、哪个已经出过货；旧档按未生成处理。</summary>
    public QuestItemGenerationState? QuestItemGeneration { get; set; }

    /// <summary>
    /// 战斗时钟：帧号加余数。所有冷却与恢复都按这个时钟推进，
    /// 存档再读回来时若没有它，就用资源恢复的已过毫秒折算成帧号。
    /// </summary>
    public Combat.CombatClockState? CombatClock { get; set; }

    /// <summary>技能冷却：按角色记每条技能到哪一帧才能再用。</summary>
    public Combat.CombatCooldownState? Cooldowns { get; set; }

    /// <summary>
    /// 狂气动画记忆：每个角色上次用到的动画帧数，决定下次触发时从哪里接。
    /// 旧档没有这一项就按「没触发过狂气」处理。
    /// </summary>
    public Combat.FrenzyAnimationState? FrenzyAnimations { get; set; }

    /// <summary>
    /// 资源恢复时钟：已过毫秒与下一脉冲的截止帧。
    /// 读档时已过毫秒会被战斗时钟的帧号覆盖，恢复顺序与游戏内一致。
    /// </summary>
    public Combat.CombatResourceRecoveryState? ResourceRecovery { get; set; }

    /// <summary>
    /// 剧情世界：摆上的角色、撤下的角色、禁用的敌人与换位、出口开关、
    /// 旗标、选择、遭遇战进度、当前落点。旧档没有这个字段就按「没有剧情改动」处理。
    /// </summary>
    public StoryWorldSnapshot? StoryWorld { get; set; }

    /// <summary>
    /// 剧情事件进度（开演过 / 播完过的 id）。原版把它放在剧情运行时的快照里，
    /// 这里的实现没有那个对象，单独存一档；旧档没有这个字段就按空表处理。
    /// </summary>
    public StoryEventState? StoryEvents { get; set; }

    /// <summary>
    /// 存档那一刻正在演的剧情（脚本、节点、事件、挂着的遭遇战）。旧档没有这一项就按「没有演到一半」处理。
    /// 读档据此从那个节点接着演，而不是从事件入口重来。
    /// </summary>
    public StoryCursorState? StoryCursor { get; set; }

    /// <summary>
    /// 敌人的血魔与死亡计时，键是生成点的稳定 id。
    /// 同一只怪死没死、剩多少血，离开这张图再回来要接得上；旧档没有这个字段就按空表处理。
    /// </summary>
    public Dictionary<string, EnemyState> Enemies { get; set; } = new();

    /// <summary>
    /// 任务奖励回执：哪一轮结算发了什么。「任务完成」弹窗按它列奖励，
    /// 读档后再弹同一轮也得是同一份数；旧档没有这一项按空表处理。
    /// </summary>
    public List<QuestReceiptState> Receipts { get; set; } = [];

    /// <summary>
    /// 剧情运行表：实例身份、序号、游标与状态。
    /// 会话本身不持有导演，捕获与恢复都经 <see cref="Session.CaptureStoryRuns"/>／
    /// <see cref="Session.ApplyStoryRuns"/> 这两根线走；旧档没有这一项按空表处理。
    /// </summary>
    public Story.StoryRunSnapshot? Runtime { get; set; }
}

/// <summary>
/// 一条奖励回执的可序列化形态。键是「任务 + 轮次」：同一任务重做多轮各有各的回执。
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
