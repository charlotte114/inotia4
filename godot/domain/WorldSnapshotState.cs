using System.Text.Json.Serialization;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain;

/// <summary>存档落点（原版 <c>world.location</c>）：地图与主角脚点、朝向。</summary>
public sealed class WorldLocationSaved
{
    [JsonPropertyName("map")] public string Map { get; set; } = string.Empty;

    [JsonPropertyName("x")] public double X { get; set; }

    [JsonPropertyName("y")] public double Y { get; set; }

    [JsonPropertyName("facing")] public string Facing { get; set; } = "south";
}

/// <summary>
/// 世界战斗快照的存档形态（原版 <c>world-combat.captureState()</c> 的 <c>WorldCombatState</c>）：
/// 条件、仇恨账本、队伍成员的位置与 AI 状态、场上敌人（含召唤物）的朝向与 AI 状态。
/// 成员的生命/蓝/装备在会话持久态里（<c>session.CapturePersistentState</c> 的 party），这里不重复。
/// </summary>
public sealed class WorldSnapshotState
{
    [JsonPropertyName("location")] public WorldLocationSaved Location { get; set; } = new();

    [JsonPropertyName("conditions")] public Combat.CombatConditionsState? Conditions { get; set; }

    [JsonPropertyName("threat")] public Combat.ThreatLedgerState? Threat { get; set; }

    [JsonPropertyName("party")] public List<WorldMemberSaved> Party { get; set; } = [];

    [JsonPropertyName("enemies")] public List<WorldEnemySaved> Enemies { get; set; } = [];

    /// <summary>
    /// 当前锁定的攻击目标（原版 <c>WorldCombatState.focusTargetId</c>）：点选敌人或按下攻击时锁定，
    /// 目标消失／不可瞄准／团灭时清空；不在场上时读档静默丢弃，不拒整份快照。
    /// </summary>
    [JsonPropertyName("focusTargetId")] public string? FocusTargetId { get; set; }

    /// <summary>
    /// 连续受击计数（原版 <c>damageCount</c>，即 <c>PLAYER_nDamageCount</c>）：队伍成员被非队伍单位
    /// 命中时累加，在场上阵成员全部打出过伤害后清零；延迟档自动反击据此转入战斗。
    /// </summary>
    [JsonPropertyName("damageCount")] public int? DamageCount { get; set; }

    /// <summary>
    /// 本次进图掷出来的地图摆放（原版 <c>world.generatedEntities</c>）：出现判定的结果、
    /// 降级后的外观、泉水档位都在里面。带着它读档，宝箱不会换一批、泉水不会换一档。
    /// 旧档没有这一项，读档时按当前内容重掷（原版 33 版之前也是这个行为）。
    /// </summary>
    [JsonPropertyName("generatedEntities")] public List<Content.MapEntity>? GeneratedEntities { get; set; }

    /// <summary>场景快照（原版 <c>world.scene</c>）：剧情摆过的人物位置、朝向与显隐。</summary>
    [JsonPropertyName("scene")] public SceneSnapshotSaved? Scene { get; set; }

    /// <summary>剧情音轨（原版 <c>world.audio</c>）：读档后接着放存档那一刻的音乐与环境音。</summary>
    [JsonPropertyName("audio")] public StoryAudioSaved? Audio { get; set; }

    /// <summary>快照里有没有可恢复的世界内容（旧格式占位只有 location，直接当没有）。</summary>
    [JsonIgnore] public bool HasWorld => Conditions is not null || Threat is not null ||
                                         Party.Count > 0 || Enemies.Count > 0 ||
                                         Scene is not null || GeneratedEntities is { Count: > 0 } ||
                                         Audio is not null;
}

/// <summary>一名上阵成员的世界侧状态（原版 <c>state.party[]</c> 的成员项）。</summary>
public sealed class WorldMemberSaved
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("x")] public double X { get; set; }

    [JsonPropertyName("y")] public double Y { get; set; }

    [JsonPropertyName("facing")] public string Facing { get; set; } = "south";

    /// <summary>倒下成员在存档里是收起的（原版 <c>fallen</c>；生命本身在会话态）。</summary>
    [JsonPropertyName("fallen")] public bool Fallen { get; set; }

    /// <summary>伙伴 AI（跟随/反击/目标记忆）；主角托管 AI 尚未迁，主角恒为 null。</summary>
    [JsonPropertyName("ai")] public Combat.PartyControllerState? Ai { get; set; }
}

/// <summary>
/// 一只场上敌人的世界侧状态（原版 <c>state.enemies[]</c> 加 <c>roster.enemies</c> 的站位）。
/// </summary>
public sealed class WorldEnemySaved
{
    /// <summary>场上键（原版 <c>enemy.key</c>），与名册身份对齐。</summary>
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    /// <summary>敌人定义 id（原版 <c>enemy.enemyId</c>）：召唤物读档时按它重新立起来。</summary>
    [JsonPropertyName("enemyId")] public string? EnemyId { get; set; }

    /// <summary>实时站位（原版名册快照里那份坐标，取的是物理体位置）。</summary>
    [JsonPropertyName("x")] public double? X { get; set; }

    [JsonPropertyName("y")] public double? Y { get; set; }

    /// <summary>当前生命（原版 <c>enemy.health</c>）；召唤物的主人加成也在里面。</summary>
    [JsonPropertyName("health")] public int? Health { get; set; }

    /// <summary>召唤主人（原版 <c>enemy.summonedBy</c>）；野生怪为 null。</summary>
    [JsonPropertyName("summonedBy")] public string? SummonedBy { get; set; }

    /// <summary>召唤物按主人等级派生出来的那组属性，重建时原样盖回去。</summary>
    [JsonPropertyName("summonAttributes")] public Combat.SummonStats? SummonAttributes { get; set; }

    [JsonPropertyName("facing")] public string Facing { get; set; } = "south";

    /// <summary>召唤物剩余寿命；普通怪为 null。</summary>
    [JsonPropertyName("summonRemainingMs")] public int? SummonRemainingMs { get; set; }

    [JsonPropertyName("enemyAi")] public Combat.EnemyControllerState? EnemyAi { get; set; }

    [JsonPropertyName("summonAi")] public Combat.FriendlySummonState? SummonAi { get; set; }
}
