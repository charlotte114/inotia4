using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 一张地图的静态定义，字段与 <c>public/content/maps/*.json</c> 一一对应。
/// 地图宽高按世界像素计，格子数另由 <see cref="Columns"/> / <see cref="Rows"/> 给出。
/// </summary>
public sealed class MapDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 本图的掉落结算等级：敌人与宝箱的章节带按它找（原版 <c>map.lootLevel</c>）；
    /// 0 表示没有有效等级，结算回退到敌人/玩家自己的等级。
    /// </summary>
    [JsonPropertyName("lootLevel")] public int LootLevel { get; set; }

    /// <summary>
    /// 宝箱专用等级（原版 <c>map.chestLevel</c>）：没写时按 <see cref="LootLevel"/> 取值，
    /// 再没有就按 1 级结算。
    /// </summary>
    [JsonPropertyName("chestLevel")] public int? ChestLevel { get; set; }

    [JsonPropertyName("width")] public int Width { get; set; }

    [JsonPropertyName("height")] public int Height { get; set; }

    [JsonPropertyName("tileSize")] public int TileSize { get; set; } = 16;

    [JsonPropertyName("columns")] public int Columns { get; set; }

    [JsonPropertyName("rows")] public int Rows { get; set; }

    /// <summary>按行优先排列的通行格：<c>true</c> 表示挡住。</summary>
    [JsonPropertyName("blocked")] public bool[] Blocked { get; set; } = Array.Empty<bool>();

    /// <summary>
    /// 水格的行优先索引（原版 <c>WorldMap.water</c>，这里是稀疏表）。
    /// 站在水格上移速减半，涉水豁免的飞行单位不受影响（见 <see cref="World.CollisionGrid.IsWater"/>）。
    /// </summary>
    [JsonPropertyName("water")] public int[]? Water { get; set; }

    /// <summary>整张地面图，相对内容根目录的路径。</summary>
    [JsonPropertyName("ground")] public string Ground { get; set; } = string.Empty;

    /// <summary>整张顶盖图（树冠、屋檐），画在人物之上。</summary>
    [JsonPropertyName("canopy")] public string Canopy { get; set; } = string.Empty;

    [JsonPropertyName("features")] public MapFeature[] Features { get; set; } = Array.Empty<MapFeature>();

    [JsonPropertyName("entities")] public MapEntity[] Entities { get; set; } = Array.Empty<MapEntity>();

    [JsonPropertyName("exits")] public MapExit[] Exits { get; set; } = Array.Empty<MapExit>();

    /// <summary>
    /// 地图自带的敌人刷怪点（原版 <c>map.enemySpawns</c>）。全库 248 张图共 2553 个点，
    /// 其中 271 个写了 <see cref="EnemySpawn.TierLevel"/>（同一张图按主角等级分档）。
    /// </summary>
    [JsonPropertyName("enemySpawns")] public EnemySpawn[] EnemySpawns { get; set; } = Array.Empty<EnemySpawn>();

    /// <summary>
    /// 本图可破坏物替换出来的怪物类别（原版 <c>map.breakableSpawn</c>）：
    /// <c>bush</c>（树丛换出的怪）／<c>jar</c>（罐子换出的怪），没写就是 <c>box</c>。
    /// </summary>
    [JsonPropertyName("breakableSpawn")] public string? BreakableSpawn { get; set; }

    /// <summary>任务物品的地面生成点（原版 <c>map.questItemSpawns</c>）：任务进行中才落地，捡走后按帧数重刷。</summary>
    [JsonPropertyName("questItemSpawns")] public QuestItemSpawn[] QuestItemSpawns { get; set; } = Array.Empty<QuestItemSpawn>();
}

/// <summary>
/// 一个任务物品生成点（原版 <c>content.ts</c> 的 <c>QuestItemSpawn</c>）。
/// <see cref="RespawnFrames"/> 为 0 表示一次性：捡走就不再出现。
/// </summary>
public sealed class QuestItemSpawn
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    /// <summary>哪个任务进行中才会落地。</summary>
    [JsonPropertyName("quest")] public string Quest { get; set; } = string.Empty;

    [JsonPropertyName("item")] public string Item { get; set; } = string.Empty;

    [JsonPropertyName("x")] public float X { get; set; }

    [JsonPropertyName("y")] public float Y { get; set; }

    /// <summary>捡走后隔多少逻辑帧重刷；0 表示一次性。</summary>
    [JsonPropertyName("respawnFrames")] public long RespawnFrames { get; set; }
}

/// <summary>
/// 一个刷怪点（原版 <c>content.ts</c> 的 <c>EnemySpawn</c>）。<see cref="Id"/> 是稳定身份，
/// 名册、存档里的血魔与死亡计时都按它记。
/// </summary>
public sealed class EnemySpawn
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("enemyId")] public string EnemyId { get; set; } = string.Empty;

    [JsonPropertyName("x")] public float X { get; set; }

    [JsonPropertyName("y")] public float Y { get; set; }

    /// <summary>地图被多个等级阶段复用时，本批敌人的代表等级；没写表示不分档。</summary>
    [JsonPropertyName("tierLevel")] public int? TierLevel { get; set; }

    /// <summary>原怪类别为 0 的槽允许在激活时被罐子／箱子替换。</summary>
    [JsonPropertyName("breakableEligible")] public bool BreakableEligible { get; set; }

    /// <summary>
    /// 只可能是 <c>false</c>：击败后不再刷新（原版把它写进 <c>deadUntil:'permanent'</c>）。
    /// 省略表示按常规间隔刷新。
    /// </summary>
    [JsonPropertyName("respawn")] public bool? Respawn { get; set; }
}

/// <summary>
/// 地图上的静态景物。坐标是世界像素，<see cref="X"/>/<see cref="Y"/> 指的是景物底边中点，
/// 实际绘制左上角要减去 <see cref="OffsetX"/>/<see cref="OffsetY"/>。
/// </summary>
public sealed class MapFeature
{
    /// <summary>景物素材的键，去 <c>world.json</c> 的 props 里查文件路径。</summary>
    [JsonPropertyName("texture")] public string Texture { get; set; } = string.Empty;

    [JsonPropertyName("x")] public float X { get; set; }

    [JsonPropertyName("y")] public float Y { get; set; }

    [JsonPropertyName("offsetX")] public float OffsetX { get; set; }

    [JsonPropertyName("offsetY")] public float OffsetY { get; set; }

    /// <summary>参与颜色减淡合成时的取样宽度。</summary>
    [JsonPropertyName("width")] public float Width { get; set; }

    [JsonPropertyName("flip")] public bool Flip { get; set; }

    [JsonPropertyName("blend")] public string Blend { get; set; } = "normal";
}

/// <summary>地图自带的角色实例，例如商人、出口标记。</summary>
public sealed class MapEntity
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    /// <summary>对应 <c>world.json</c> actors 里的键。</summary>
    [JsonPropertyName("actor")] public string Actor { get; set; } = string.Empty;

    [JsonPropertyName("x")] public float X { get; set; }

    [JsonPropertyName("y")] public float Y { get; set; }

    [JsonPropertyName("flip")] public bool Flip { get; set; }

    [JsonPropertyName("characterId")] public string? CharacterId { get; set; }

    /// <summary>
    /// 出现判定：每次进图掷原生 1..99，不超过 <see cref="EntityAppearRule.AtMost"/> 才生成。
    /// 见 <see cref="World.ChestPlacement.RollPlacement"/>（原版 <c>MAP_AddNPCItemLocation</c>）。
    /// </summary>
    [JsonPropertyName("appear")] public EntityAppearRule? Appear { get; set; }

    /// <summary>出现之后再掷一次原生 1..99，没到 <see cref="EntityDowngradeRule.AtLeast"/> 就换成 <see cref="EntityDowngradeRule.Actor"/>。</summary>
    [JsonPropertyName("downgrade")] public EntityDowngradeRule? Downgrade { get; set; }

    /// <summary>
    /// 这个对象是谁放下的（原版 <c>authority</c>）：<c>registered</c>／<c>npc</c>／<c>story</c>／<c>static</c>。
    /// 内容里几乎不写，读取时按 id 前缀解码（见 <see cref="Story.PlacementAuthority"/>）。
    /// </summary>
    [JsonPropertyName("authority")] public string? Authority { get; set; }

    /// <summary>剧情给这个物件的提示文字（原版 <c>hint</c>）；没写就是没有。</summary>
    [JsonPropertyName("hint")] public string? Hint { get; set; }

    /// <summary>
    /// 交互可以推进的目标 id（对应任务目标里的 <c>target</c>）。
    /// 原版开店的判定是「actor id 是商店 id + **没有 objective** + 没有任务槽」，
    /// 所以这一条决定商人到底开不开店。
    /// </summary>
    [JsonPropertyName("objective")] public string? Objective { get; set; }

    /// <summary>交互成功后提示「获得了物品」而不是「目标达成」。</summary>
    [JsonPropertyName("collectible")] public bool Collectible { get; set; }

    /// <summary>交互成功后播放的剧情脚本 id。</summary>
    [JsonPropertyName("afterInteractScript")] public string? AfterInteractScript { get; set; }

    /// <summary>
    /// 泉水：进图时按主角等级把 <see cref="Actor"/> 换成掷出来的那一档
    /// （原版 <c>generateMapEntities</c> 的 <c>entity.spring</c> 分支）。
    /// </summary>
    [JsonPropertyName("spring")] public bool Spring { get; set; }

    /// <summary>同一份摆放的浅拷贝，只换角色（降级用）。</summary>
    public MapEntity WithActor(string actor) => new()
    {
        Id = Id,
        Actor = actor,
        X = X,
        Y = Y,
        Flip = Flip,
        CharacterId = CharacterId,
        Appear = Appear,
        Downgrade = Downgrade,
        Authority = Authority,
        Hint = Hint,
        Objective = Objective,
        Collectible = Collectible,
        AfterInteractScript = AfterInteractScript,
        Spring = Spring,
    };
}

/// <summary>掷出 1..99，超过 <see cref="AtMost"/> 就不生成这个摆放。</summary>
public sealed class EntityAppearRule
{
    [JsonPropertyName("atMost")] public int AtMost { get; set; }
}

/// <summary>再掷一次 1..99，低于 <see cref="AtLeast"/> 就换成 <see cref="Actor"/> 指向的对象。</summary>
public sealed class EntityDowngradeRule
{
    [JsonPropertyName("atLeast")] public int AtLeast { get; set; }

    [JsonPropertyName("actor")] public string Actor { get; set; } = string.Empty;
}

/// <summary>出口格：踩上去切到 <see cref="Destination"/> 这张图的 <see cref="Spawn"/> 坐标。</summary>
public sealed class MapExit
{
    /// <summary>
    /// 出口的稳定身份（原版 <c>exit.id</c>，可以没有）。剧情用 <c>exit</c> 命令按它开关出口；
    /// 没写时按目标与格子位置合成（见 <see cref="Story.StoryWorldState.StoryExitId"/>）。
    /// </summary>
    [JsonPropertyName("id")] public string? Id { get; set; }

    [JsonPropertyName("x")] public float X { get; set; }

    [JsonPropertyName("y")] public float Y { get; set; }

    [JsonPropertyName("width")] public float Width { get; set; }

    [JsonPropertyName("height")] public float Height { get; set; }

    [JsonPropertyName("destination")] public string Destination { get; set; } = string.Empty;

    [JsonPropertyName("spawn")] public MapPoint Spawn { get; set; } = new();

    [JsonPropertyName("facing")] public string Facing { get; set; } = "south";
}

public sealed class MapPoint
{
    [JsonPropertyName("x")] public float X { get; set; }

    [JsonPropertyName("y")] public float Y { get; set; }
}
