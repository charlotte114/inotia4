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

    /// <summary>快照里有没有可恢复的世界内容（旧格式占位只有 location，直接当没有）。</summary>
    [JsonIgnore] public bool HasWorld => Conditions is not null || Threat is not null ||
                                         Party.Count > 0 || Enemies.Count > 0;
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
