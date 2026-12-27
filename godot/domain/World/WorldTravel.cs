using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.World;

public enum LandmarkKind { Fort, Village, Wild, Sanctum }

/// <summary>
/// 世界地图上的一个主要地点：只登记指定入口，商店、旅店及同一地下城的普通楼层不单独成点。
/// 世界坐标是 0..1 的归一化位置，左上角为 (0, 0)。
/// </summary>
public sealed record WorldTravelPlace(
    string Id,
    string Name,
    string EntryMapId,
    Vec2 EntrySpawn,
    string EntryFacing,
    float WorldX,
    float WorldY,
    string MapLabel,
    LandmarkKind Kind);

/// <summary>
/// 用 299×384 底图上的像素标注。区内按实际出口和任务指路校正，
/// 仅由剧情转场连接的区域之间为示意位置。落点仍使用各入口地图自身的坐标。
/// </summary>
public static class WorldTravelCatalog
{
    public static readonly IReadOnlyList<WorldTravelPlace> Places =
    [
        new("shadow-camp", "黑暗骑士团营地", "shadow-camp", new Vec2(120, 312), "south", 151f / 299f, 261f / 384f, "营地", LandmarkKind.Village),
        new("shadow-hall", "黑暗教团礼堂", "shadow-hall", new Vec2(216, 72), "south", 112f / 299f, 245f / 384f, "礼堂", LandmarkKind.Sanctum),
        new("imperial-capital", "帝国首都", "berkel-capital", new Vec2(600, 344), "west", 151f / 299f, 206f / 384f, "帝都", LandmarkKind.Fort),
        new("sanctus-church", "贝勒塞教团教会", "sanctus-church", new Vec2(136, 328), "east", 188f / 299f, 160f / 384f, "教会", LandmarkKind.Sanctum),
        new("old-sanctuary", "神殿旧址", "old-sanctuary-54cffd62", new Vec2(88, 136), "south", 65f / 299f, 117f / 384f, "神殿旧址", LandmarkKind.Sanctum),
        new("arnen-city", "艾伦尼城", "northwest-side-of-arnen-castle-1b3a4e22", new Vec2(136, 136), "east", 25f / 299f, 95f / 384f, "艾伦尼", LandmarkKind.Fort),
        new("hakan-desert", "哈肯沙漠", "hakan-desert-1-f08340a0", new Vec2(536, 136), "west", 21f / 299f, 172f / 384f, "哈肯", LandmarkKind.Wild),
        new("kamuran-wilds", "卡姆兰荒野", "kamuran-wilderness-d37060c8", new Vec2(40, 472), "east", 66f / 299f, 160f / 384f, "荒野", LandmarkKind.Wild),
        new("kamuran-village", "卡姆兰村", "kamuran-village-ea786378", new Vec2(312, 328), "west", 62f / 299f, 198f / 384f, "卡姆兰", LandmarkKind.Village),
        new("dwarf-tribe", "矮人部落", "dwarf-village-f9a49628", new Vec2(360, 280), "west", 43f / 299f, 241f / 384f, "矮人", LandmarkKind.Village),
        new("steel-orc-tribe", "钢之兽人部落", "steel-orc-village-57c67f8c", new Vec2(88, 504), "south", 155f / 299f, 302f / 384f, "钢之兽人", LandmarkKind.Village),
        new("hwagan-canyon", "霍尔干峡谷", "hwagan-canyon-1-a557cd60", new Vec2(520, 472), "north", 161f / 299f, 345f / 384f, "霍尔干", LandmarkKind.Wild),
        new("fort-of-screams", "悲鸣要塞", "fort-of-screams-floor-1-c9fd5293", new Vec2(120, 536), "north", 100f / 299f, 331f / 384f, "悲鸣要塞", LandmarkKind.Sanctum),
        new("noxious-sanctum", "被污染的神殿", "noxious-sanctum-entrance-75c3e355", new Vec2(24, 376), "north", 45f / 299f, 307f / 384f, "污染神殿", LandmarkKind.Sanctum),
        new("border-gateway", "国境关口", "border-gateway-67e044a2", new Vec2(328, 296), "north", 103f / 299f, 161f / 384f, "国境", LandmarkKind.Fort),
        new("pendrik-village", "潘德利村", "pendrik-village-14276a64", new Vec2(536, 456), "west", 108f / 299f, 201f / 384f, "潘德利", LandmarkKind.Village),
        new("land-of-exile", "流放之地", "land-of-exile-1-8e5e8e5e", new Vec2(488, 24), "south", 81f / 299f, 275f / 384f, "流放地", LandmarkKind.Wild),
        new("divine-knights", "神圣骑士团", "divine-berkelen-knights-5824a33e", new Vec2(184, 440), "north", 146f / 299f, 159f / 384f, "骑士团", LandmarkKind.Fort),
        new("hanun-forest", "哈怒恩丛林", "hanun-forest-3-3a1017a4", new Vec2(40, 520), "east", 199f / 299f, 218f / 384f, "哈怒恩", LandmarkKind.Wild),
        new("berkel-monastery", "贝勒塞教团修道院", "berkel-church-monastery-1-16c1f7e2", new Vec2(424, 72), "west", 231f / 299f, 186f / 384f, "修道院", LandmarkKind.Sanctum),
        new("piolren-meadows", "比奥利安草原", "piolren-meadows-1-b925efce", new Vec2(24, 504), "east", 124f / 299f, 124f / 384f, "比奥利安", LandmarkKind.Wild),
        new("ronarck-cliffs", "卢安克悬崖", "ronarck-cliffs-4f1b6c32", new Vec2(536, 424), "south", 161f / 299f, 98f / 384f, "卢安克", LandmarkKind.Wild),
        new("eldorn-gateway", "艾多伦关口", "eldorn-gateway-ccbaaf87", new Vec2(104, 632), "north", 197f / 299f, 119f / 384f, "艾多伦", LandmarkKind.Fort),
        new("rinoen-village", "罗尼恩村", "rinoen-village-07e6707c", new Vec2(344, 296), "south", 231f / 299f, 92f / 384f, "罗尼恩", LandmarkKind.Village),
        new("deponin-village", "德普尼恩村", "deponin-village-7e425d51", new Vec2(440, 504), "north", 272f / 299f, 118f / 384f, "德普尼恩", LandmarkKind.Village),
        new("oogle-habitat", "眼球怪栖息地", "oogle-habitat-1-f4a8baa3", new Vec2(56, 392), "east", 273f / 299f, 163f / 384f, "栖息地", LandmarkKind.Wild),
        new("drow-soul", "暗精灵灵魂区域", "drow-s-soul-district-1-0a15bce1", new Vec2(56, 360), "east", 270f / 299f, 66f / 384f, "暗精灵", LandmarkKind.Wild),
        new("snow-crossroad", "雪原岔路", "snowfield-crossroad-fde2eab2", new Vec2(168, 168), "south", 234f / 299f, 30f / 384f, "雪原岔路", LandmarkKind.Wild),
        new("snow-fey-village", "雪之精灵部落", "snow-fey-village-b6acd59c", new Vec2(456, 488), "north", 133f / 299f, 58f / 384f, "雪精灵", LandmarkKind.Village),
        new("white-valley", "白色山谷", "white-valley-2-4d816430", new Vec2(24, 248), "east", 185f / 299f, 60f / 384f, "白色山谷", LandmarkKind.Wild),
        new("northern-winds", "北风之林", "northern-winds-forest-9e4c10fe", new Vec2(520, 664), "north", 181f / 299f, 19f / 384f, "北风林", LandmarkKind.Wild),
        new("eternal-snow", "万年雪丛林", "eternal-snowy-forest-2-b7e43e5f", new Vec2(568, 664), "north", 90f / 299f, 77f / 384f, "万年雪", LandmarkKind.Wild),
        new("mist-village", "浓雾村庄", "mist-village-1b503cf0", new Vec2(456, 616), "north", 40f / 299f, 37f / 384f, "浓雾村", LandmarkKind.Village),
        new("elven-sanctuary", "古代精灵神殿", "elven-sanctuary-entrance-36976f1d", new Vec2(200, 200), "south", 263f / 299f, 244f / 384f, "古代神殿", LandmarkKind.Sanctum),
        new("abyss-gate", "深渊之关", "hall-of-abyss-f7a501f5", new Vec2(280, 40), "south", 262f / 299f, 291f / 384f, "深渊关", LandmarkKind.Sanctum),
        new("afterlife-gate", "黄泉之关", "hall-of-afterlife-0780bd4c", new Vec2(312, 40), "south", 256f / 299f, 334f / 384f, "黄泉关", LandmarkKind.Sanctum),
        new("rebirth-gate", "转生之关", "hall-of-resurrection-0784afc3", new Vec2(296, 56), "south", 208f / 299f, 355f / 384f, "转生关", LandmarkKind.Sanctum),
        new("lonely-plains", "宁静平原", "lonely-plains-2171f652", new Vec2(152, 456), "south", 207f / 299f, 273f / 384f, "宁静平原", LandmarkKind.Wild),
    ];

    private static readonly Dictionary<string, WorldTravelPlace> ById =
        Places.ToDictionary(place => place.Id, StringComparer.Ordinal);

    private static readonly Dictionary<string, WorldTravelPlace> ByEntryMap =
        Places.ToDictionary(place => place.EntryMapId, StringComparer.Ordinal);

    public static WorldTravelPlace? Find(string placeId) =>
        ById.GetValueOrDefault(placeId);

    public static WorldTravelPlace? FindByEntryMap(string mapId) =>
        ByEntryMap.GetValueOrDefault(mapId);

    public static bool IsValidFacing(string? facing) =>
        facing is "north" or "south" or "east" or "west";
}

/// <summary>一次快速传送的落点：目标入口地图、站位与朝向。</summary>
public readonly record struct WorldTravelLanding(string PlaceId, string MapId, Vec2 Position, string Facing)
{
    /// <summary>离开前的最后一步可能已踩到门。沿可走路径就近退到所有出口之外，避开隔墙的空格。</summary>
    public Vec2 ResolvePosition(MapDefinition map)
    {
        var grid = new CollisionGrid(map);
        var start = grid.ResolveArrival(Position);
        bool ClearOfExits(Vec2 point)
        {
            foreach (var exit in map.Exits)
                if (exit.OverlapsFoot(point)) return false;
            return true;
        }

        if (ClearOfExits(start)) return start;
        return NavigationWorld.NearestReachable(start, grid.Bounds, grid.CanStand, ClearOfExits)
            ?? WorldTravelCatalog.Find(PlaceId)?.EntrySpawn
            ?? throw new InvalidOperationException($"找不到快速传送入口：{PlaceId}");
    }
}

/// <summary>存档里的世界旅行记录：去过哪些主要地点，以及每处上次离开时的站位。</summary>
public sealed class WorldTravelState
{
    public List<string> Visited { get; set; } = [];

    public List<WorldTravelPositionState> Positions { get; set; } = [];
}

public sealed class WorldTravelPositionState
{
    public string Place { get; set; } = string.Empty;

    public string Map { get; set; } = string.Empty;

    public float X { get; set; }

    public float Y { get; set; }

    public string Facing { get; set; } = string.Empty;
}

/// <summary>
/// 世界旅行的运行态。进入主要地点的入口地图才算「去过」；
/// 站位只在玩家真正站定后更新，所以刚进图、还没动过时传送会回入口默认点。
/// </summary>
public sealed class WorldTravel
{
    private readonly HashSet<string> _visited = new(StringComparer.Ordinal);

    private readonly Dictionary<string, WorldTravelPositionState> _positions = new(StringComparer.Ordinal);

    public IReadOnlySet<string> Visited => _visited;

    public bool IsVisited(string placeId) => _visited.Contains(placeId);

    public WorldTravelPlace? PlaceAt(string mapId) => WorldTravelCatalog.FindByEntryMap(mapId);

    public void EnterMap(string mapId, Vec2 spawn, string facing)
    {
        var place = WorldTravelCatalog.FindByEntryMap(mapId);
        if (place is not null) _visited.Add(place.Id);
    }

    public void Remember(string mapId, Vec2 position, string facing)
    {
        var place = WorldTravelCatalog.FindByEntryMap(mapId);
        if (place is null) return;
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) return;
        if (!WorldTravelCatalog.IsValidFacing(facing)) return;

        _positions[place.Id] = new WorldTravelPositionState
        {
            Place = place.Id,
            Map = mapId,
            X = position.X,
            Y = position.Y,
            Facing = facing,
        };
    }

    public bool TryResolve(string placeId, out WorldTravelLanding landing)
    {
        var place = WorldTravelCatalog.Find(placeId);
        if (place is null || !_visited.Contains(place.Id))
        {
            landing = default;
            return false;
        }

        if (_positions.TryGetValue(place.Id, out var position) &&
            position.Map == place.EntryMapId &&
            float.IsFinite(position.X) &&
            float.IsFinite(position.Y) &&
            WorldTravelCatalog.IsValidFacing(position.Facing))
        {
            landing = new WorldTravelLanding(place.Id, place.EntryMapId,
                new Vec2(position.X, position.Y), position.Facing);
            return true;
        }

        landing = new WorldTravelLanding(place.Id, place.EntryMapId, place.EntrySpawn, place.EntryFacing);
        return true;
    }

    public WorldTravelState CaptureState()
    {
        var visited = new List<string>();
        var positions = new List<WorldTravelPositionState>();
        foreach (var place in WorldTravelCatalog.Places)
        {
            if (!_visited.Contains(place.Id)) continue;
            visited.Add(place.Id);
            if (_positions.TryGetValue(place.Id, out var position))
            {
                positions.Add(new WorldTravelPositionState
                {
                    Place = position.Place,
                    Map = position.Map,
                    X = position.X,
                    Y = position.Y,
                    Facing = position.Facing,
                });
            }
        }

        return new WorldTravelState { Visited = visited, Positions = positions };
    }

    public void RestoreState(WorldTravelState? state)
    {
        _visited.Clear();
        _positions.Clear();
        if (state is null) return;

        if (state.Visited is not null)
            foreach (var id in state.Visited)
                if (WorldTravelCatalog.Find(id) is { } place)
                    _visited.Add(place.Id);

        if (state.Positions is not null)
            foreach (var position in state.Positions)
            {
                if (position is null) continue;
                var place = WorldTravelCatalog.Find(position.Place);
                if (place is null || !_visited.Contains(place.Id)) continue;
                if (position.Map != place.EntryMapId) continue;
                if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) continue;
                if (!WorldTravelCatalog.IsValidFacing(position.Facing)) continue;

                _positions[place.Id] = new WorldTravelPositionState
                {
                    Place = place.Id,
                    Map = position.Map,
                    X = position.X,
                    Y = position.Y,
                    Facing = position.Facing,
                };
            }
    }
}
