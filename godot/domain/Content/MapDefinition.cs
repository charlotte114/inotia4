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

    /// <summary>整张地面图，相对内容根目录的路径。</summary>
    [JsonPropertyName("ground")] public string Ground { get; set; } = string.Empty;

    /// <summary>整张顶盖图（树冠、屋檐），画在人物之上。</summary>
    [JsonPropertyName("canopy")] public string Canopy { get; set; } = string.Empty;

    [JsonPropertyName("features")] public MapFeature[] Features { get; set; } = Array.Empty<MapFeature>();

    [JsonPropertyName("entities")] public MapEntity[] Entities { get; set; } = Array.Empty<MapEntity>();

    [JsonPropertyName("exits")] public MapExit[] Exits { get; set; } = Array.Empty<MapExit>();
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
