using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using InotiaStory.Domain.Effects;
using static InotiaStory.Domain.Content.ContentShape;

namespace InotiaStory.Domain.Content;

/// <summary>
/// <c>world.json</c> 与地图文件的形状校验，逐条对照 <c>src/application/content-validation.ts</c>
/// 的 <c>world</c>／<c>map</c>／<c>actor</c>／<c>clip</c>／<c>effectClip</c> 这几张表，
/// 外加 <c>parseWorld</c>／<c>parseMap</c> 里那几项数值与尺幅检查。
///
/// 只校验「文件本身长什么样」；引用关系（出口指向哪张图、摆放引用哪个角色）由
/// <see cref="ContentValidation"/> 负责，两者合起来才是原版 <c>validate-content.mjs</c> 的全套。
///
/// 路径前缀比原版多带一级地图标识（原版是 <c>map.entities[0]</c>，这里是 <c>map.shadow-camp.entities[0]</c>）：
/// 全量校验一次读 416 张图，报错里没有地图名就只能一张张翻。
/// </summary>
public static class WorldShape
{
    internal static readonly string[] Facings = ["north", "south", "east", "west"];

    private static readonly string[] ExitFacings = ["north", "south", "east", "west", "any"];

    private static readonly string[] DirectBlends =
        [EffectBlends.Normal, EffectBlends.Multiply, EffectBlends.Screen, EffectBlends.Add];

    private static readonly string[] CharacterBlends = ["normal", "screen", "add", "multiply", "color-dodge"];

    private static readonly string[] Authorities = ["registered", "npc", "story", "static"];

    private static readonly ShapeCheck Facing = OneOf(Facings);

    private static readonly ShapeCheck ExitFacing = OneOf(ExitFacings);

    /// <summary>矩形：位置可以是任意有限数，尺寸必须为正。</summary>
    internal static readonly Dictionary<string, ShapeCheck> BoxFields = Fields(
        ("x", Number), ("y", Number), ("width", Positive), ("height", Positive));

    private static readonly ShapeCheck Box = Object(BoxFields);

    /// <summary>人物的一格动作：帧尺寸、帧数、原点、帧率、镜像与逐层贴图。</summary>
    private static readonly ShapeCheck Clip = Object(Fields(
        ("frameWidth", Positive), ("frameHeight", Positive), ("frames", Positive),
        ("originX", Number), ("originY", Number), ("frameRate", Positive), ("mirrorX", Flag),
        ("layers", ArrayOf(Object(Fields(("key", Text), ("file", AssetPath), ("blend", OneOf(CharacterBlends))))))));

    /// <summary>特效的一层：图集、原版滤镜运算链与绘制方式。</summary>
    private static readonly ShapeCheck EffectLayer = Object(Fields(
        ("key", Text), ("file", AssetPath),
        ("operations", ArrayOf(OneOf(EffectColors.Operations))),
        ("blend", OneOf([.. DirectBlends, EffectBlends.Backdrop]))));

    /// <summary>特效的一段动作；与人物动作的差别是多了契约版本、且图层带运算链。</summary>
    internal static readonly ShapeCheck EffectClipShape = Object(Fields(
        ("version", Integer), ("frameWidth", Positive), ("frameHeight", Positive), ("frames", Positive),
        ("originX", Number), ("originY", Number), ("frameRate", Positive), ("mirrorX", Flag),
        ("layers", ArrayOf(EffectLayer))));

    /// <summary>
    /// 人物定义：一个角色资源（商人、宝箱、灯柱、主角都在这张表里）。
    /// 世界与职业表（`story-classes.json` 的 previewActor／playerActor）共用同一份形状。
    /// </summary>
    internal static readonly ShapeCheck ActorShape = Object(Fields(
        ("chest", Optional(OneOf("ordinary", "improved"))),
        ("service", Optional(OneOf("soul-healer", "fusion-machine"))),
        ("id", Text), ("name", Text), ("description", Text),
        ("clips", Record(Clip)),
        ("portrait", Nullable(Text)),
        ("collision", Optional(Box)),
        ("effectAnchor", Optional(Object(Fields(("x", Number), ("y", Number))))),
        ("headAnchor", Optional(Object(Fields(("x", Number), ("y", Number)))))));

    /// <summary>剧情条件；<c>all</c>／<c>any</c>／<c>not</c> 递归回自己。</summary>
    internal static readonly ShapeCheck Condition = BuildCondition();

    /// <summary>
    /// 一处摆放的字段表：身份（id＋条件）加身体（外观、站位、出现判定）。地图文件与
    /// 剧情目录共用同一份——剧情摆放只是在它前面再拼 <c>map</c>／<c>facing</c>。
    /// </summary>
    internal static readonly Dictionary<string, ShapeCheck> EntityFields = Merge(
        Fields(("id", Text), ("condition", Optional(Condition))),
        Fields(
            ("actor", Text),
            ("characterId", Optional(Text)),
            ("authority", Optional(OneOf(Authorities))),
            ("x", Number), ("y", Number),
            ("flip", Optional(Flag)),
            ("name", Optional(Text)),
            ("hint", Optional(Text)),
            ("objective", Optional(Text)),
            ("collectible", Optional(Flag)),
            ("afterInteractScript", Optional(Text)),
            ("appear", Optional(Object(Fields(("atMost", DiceFace))))),
            ("downgrade", Optional(Object(Fields(("atLeast", DiceFace), ("actor", Text))))),
            ("spring", Optional(Flag))));

    /// <summary>地图上的一处摆放。出现判定与降级都在这里，掷骰在运行时。</summary>
    private static readonly ShapeCheck MapEntity = Object(EntityFields);

    /// <summary>敌人刷怪点的字段表；剧情遭遇与任务敌人也在它前面拼字段。</summary>
    internal static readonly Dictionary<string, ShapeCheck> EnemySpawnFields = Fields(
        ("respawn", Optional(NeverRespawn)),
        ("id", Text), ("enemyId", Text), ("x", Number), ("y", Number),
        ("tierLevel", Optional(Count)),
        ("breakableEligible", Optional(Flag)));

    /// <summary>敌人的一处刷怪点；这张表在剧情遭遇里也被复用（那边多 <c>map</c> 等字段）。</summary>
    private static readonly ShapeCheck EnemySpawn = Object(EnemySpawnFields);

    /// <summary>出口：矩形、目标图、落点与两侧朝向。</summary>
    private static readonly ShapeCheck Exit = Object(Merge(Fields(
        ("id", Optional(Text)),
        ("destination", Text),
        ("spawn", Object(Fields(("x", Number), ("y", Number)))),
        ("exitFacing", ExitFacing),
        ("facing", ExitFacing)), BoxFields));

    private static readonly ShapeCheck Feature = Object(Fields(
        ("texture", Text), ("x", Number), ("y", Number), ("offsetX", Number), ("offsetY", Number),
        ("width", Positive), ("flip", Flag), ("blend", OneOf(CharacterBlends))));

    private static readonly ShapeCheck QuestItemSpawn = Object(Fields(
        ("id", Text), ("quest", Text), ("item", Text), ("x", Number), ("y", Number),
        ("respawnFrames", Count)));

    private static readonly ShapeCheck Map = Object(Fields(
        ("lootLevel", Optional(Integer)),
        ("chestLevel", Optional(Integer)),
        ("chestLevelSource", Optional(OneOf("native", "neighbor", "floor", "override"))),
        ("id", Text), ("name", Text),
        ("width", Positive), ("height", Positive), ("tileSize", Positive),
        ("columns", Positive), ("rows", Positive),
        ("blocked", ArrayOf(Flag)),
        ("water", Optional(ArrayOf(Integer))),
        ("ground", AssetPath), ("canopy", AssetPath),
        ("features", ArrayOf(Feature)),
        ("entities", ArrayOf(MapEntity)),
        ("enemySpawns", Optional(ArrayOf(EnemySpawn))),
        ("breakableSpawn", Optional(OneOf("bush", "jar"))),
        ("questItemSpawns", Optional(ArrayOf(QuestItemSpawn))),
        ("exits", ArrayOf(Exit))));

    private static readonly ShapeCheck World = Object(Fields(
        ("storyEffects", Optional(Record(Object(Fields(
            ("clips", Record(EffectClipShape)),
            ("placement", Optional(OneOf("ground", "above-characters")))))))),
        ("version", Integer),
        ("maps", ArrayOf(Object(Fields(("id", Text), ("name", Text), ("file", AssetPath))))),
        ("actors", Record(ActorShape)),
        ("portraits", Record(Object(Fields(("file", AssetPath), ("width", Positive), ("height", Positive))))),
        ("props", ArrayOf(Object(Fields(("key", Text), ("file", AssetPath)))))));

    /// <summary>
    /// 校验 <c>world.json</c>：形状加「地图标识不重复」（原版 <c>parseWorld</c> 的唯一检查）。
    /// </summary>
    public static void ValidateWorld(JsonNode? root)
    {
        World(new ShapeValue(root), "world");
        if (root is not JsonObject world || world["maps"] is not JsonArray maps) return;
        Unique(maps.Select(node => Str(node?["id"]) ?? string.Empty), "world.maps");
    }

    /// <summary>
    /// 校验一张地图：先过形状，再做 <c>parseMap</c> 里那几项数值检查——格数与行列对得上、
    /// 水格索引严格递增、尺寸等于「列数×格宽」、标识不重复、刷怪点落在图内。
    /// 这些错在运行时只会表现成「地形怪怪的」「刷出来的怪在墙里」，很难反查。
    /// </summary>
    public static void ValidateMap(JsonNode? root, string mapId)
    {
        var path = $"map.{mapId}";
        Map(new ShapeValue(root), path);
        if (root is not JsonObject map) return;

        if (map["lootLevel"] is not null)
        {
            TryDouble(map["lootLevel"], out var lootLevel);
            Require(lootLevel is >= 0 and <= 255, $"{path}.lootLevel", "掉落等级需要在 0–255 之间");
        }

        if (map["chestLevel"] is not null)
        {
            TryDouble(map["chestLevel"], out var chestLevel);
            Require(chestLevel is >= 1 and <= 255, $"{path}.chestLevel", "宝箱等级需要在 1–255 之间");
        }

        var columns = NumberOf(map["columns"]);
        var rows = NumberOf(map["rows"]);
        var tileSize = NumberOf(map["tileSize"]);
        var width = NumberOf(map["width"]);
        var height = NumberOf(map["height"]);

        if (map["entities"] is JsonArray entities)
            Unique(entities.Select(entity => Str(entity?["id"]) ?? string.Empty), $"{path}.entities");

        if (map["blocked"] is JsonArray blocked)
            Require(blocked.Count == columns * rows, $"{path}.blocked", "格数不匹配");

        if (map["water"] is JsonArray water)
        {
            var cells = columns * rows;
            for (var index = 0; index < water.Count; index++)
            {
                TryDouble(water[index], out var cell);
                Require(cell >= 0 && cell < cells && (index == 0 || cell > WaterAt(water[index - 1])),
                    $"{path}.water", "水格索引需要严格递增且不超出地图");
            }
        }

        Require(width == columns * tileSize && height == rows * tileSize, path, "尺寸不匹配");

        if (map["enemySpawns"] is JsonArray spawns)
        {
            Unique(spawns.Select(spawn => Str(spawn?["id"]) ?? string.Empty), $"{path}.enemySpawns");
            foreach (var spawn in spawns)
            {
                TryDouble(spawn?["x"], out var x);
                TryDouble(spawn?["y"], out var y);
                Require(x >= 0 && x < width && y >= 0 && y < height, Str(spawn?["id"]) ?? path, "敌人站位超出地图");
            }
        }

        if (map["questItemSpawns"] is JsonArray questSpawns)
        {
            Unique(questSpawns.Select(spawn => Str(spawn?["id"]) ?? string.Empty), $"{path}.questItemSpawns");
            foreach (var spawn in questSpawns)
            {
                TryDouble(spawn?["x"], out var x);
                TryDouble(spawn?["y"], out var y);
                Require(x >= 0 && x < width && y >= 0 && y < height, Str(spawn?["id"]) ?? path,
                    "任务物品生成点超出地图");
            }
        }
    }

    private static double WaterAt(JsonNode? node)
    {
        TryDouble(node, out var value);
        return value;
    }

    private static double NumberOf(JsonNode? node)
    {
        TryDouble(node, out var value);
        return value;
    }

    /// <summary>
    /// 剧情条件的判别表。原版用一张 <c>Record&lt;string,Check&gt;</c> 按 <c>type</c> 派发，
    /// 这里同样先建表再回填递归项——<c>all</c>／<c>any</c>／<c>not</c> 里还要再查一遍自己。
    /// </summary>
    private static ShapeCheck BuildCondition()
    {
        ShapeCheck condition = null!;
        var checks = new Dictionary<string, ShapeCheck>(StringComparer.Ordinal)
        {
            ["always"] = Object(Fields(("type", OneOf("always")), ("value", Flag))),
            ["all"] = Object(Fields(("type", OneOf("all")), ("conditions", ArrayOf((value, path) => condition(value, path))))),
            ["any"] = Object(Fields(("type", OneOf("any")), ("conditions", ArrayOf((value, path) => condition(value, path))))),
            ["not"] = Object(Fields(("type", OneOf("not")), ("condition", (value, path) => condition(value, path)))),
            ["quest"] = Object(Fields(("type", OneOf("quest")), ("quest", Text),
                ("status", OneOf("locked", "available", "active", "ready", "completed", "accepted", "settled")))),
            ["event"] = Object(Fields(("type", OneOf("event")), ("event", Text),
                ("status", OneOf("idle", "running", "waiting", "completed")))),
            ["choice"] = Object(Fields(("type", OneOf("choice")), ("choice", Text), ("value", Text))),
            ["flag"] = Object(Fields(("type", OneOf("flag")), ("flag", Text), ("value", Optional(Flag)))),
            ["world"] = Object(Fields(("type", OneOf("world")), ("key", Text), ("value", WorldValue))),
        };
        condition = Variant("type", checks);
        return condition;
    }

    /// <summary>世界条件值：字符串、布尔或有限数字。</summary>
    private static readonly ShapeCheck WorldValue = (value, path) =>
        Require(value.Present && value.Node is JsonValue json &&
                (json.GetValueKind() is JsonValueKind.String or JsonValueKind.True or JsonValueKind.False ||
                 json.GetValueKind() == JsonValueKind.Number && TryDouble(value.Node, out _)),
            path, "世界条件值无效");

    /// <summary>
    /// 刷怪点与任务敌人都不能刷新：原版要求写成 <c>false</c> 或不写。
    ///
    /// 写成方法而不是静态字段：它在上面的 <see cref="EnemySpawnFields"/> 里当值用，
    /// 静态字段按书写顺序初始化，声明在后面时那一刻还是 null——方法没有这个先后问题。
    /// </summary>
    private static void NeverRespawn(ShapeValue value, string path) =>
        Require(value.Present && value.Node is JsonValue json && json.GetValueKind() == JsonValueKind.False,
            path, "一次性敌人不可刷新");
}
