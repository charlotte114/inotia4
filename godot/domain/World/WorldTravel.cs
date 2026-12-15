using System;
using System.Collections.Generic;
using System.Linq;

namespace Inotia4.Domain.World;

/// <summary>
/// 世界地图上的一个主要地点：只能经由入口地图进入，内部商店、旅店与地下城分层不单独成点。
/// 世界坐标是 0..1 的归一化位置，左上角为 (0, 0)。
/// </summary>
public sealed record WorldTravelPlace(
    string Id,
    string Name,
    string EntryMapId,
    Vec2 EntrySpawn,
    string EntryFacing,
    float WorldX,
    float WorldY);

/// <summary>
/// 快速传送地点目录。这是本项目为横屏世界地图整理的策划数据；
/// 原版只带世界地图底图与界面入口，没有这组地点坐标与传送行为。
/// </summary>
public static class WorldTravelCatalog
{
    public static readonly IReadOnlyList<WorldTravelPlace> Places =
    [
        new("shadow-camp", "黑暗骑士团营地", "shadow-camp", new Vec2(120, 312), "south", 0.16f, 0.10f),
        new("sanctus-church", "贝勒塞教团教会", "sanctus-church", new Vec2(136, 328), "east", 0.58f, 0.10f),
        new("old-sanctuary", "神殿旧址", "old-sanctuary-54cffd62", new Vec2(88, 88), "south", 0.09f, 0.27f),
        new("arnen-city", "艾伦尼城", "northwest-side-of-arnen-castle-1b3a4e22", new Vec2(136, 136), "east", 0.26f, 0.21f),
        new("imperial-capital", "帝国首都", "berkel-capital", new Vec2(600, 344), "west", 0.46f, 0.17f),
        new("hakan-desert", "哈肯沙漠", "hakan-desert-1-f08340a0", new Vec2(536, 136), "west", 0.12f, 0.40f),
        new("kamuran-village", "卡姆兰村", "kamuran-village-ea786378", new Vec2(312, 328), "west", 0.43f, 0.43f),
        new("dwarf-tribe", "矮人部落", "dwarf-village-f9a49628", new Vec2(360, 280), "west", 0.23f, 0.50f),
        new("border-gateway", "国境关口", "border-gateway-67e044a2", new Vec2(328, 296), "north", 0.34f, 0.33f),
        new("pendrik-village", "潘德利村", "pendrik-village-14276a64", new Vec2(536, 456), "west", 0.19f, 0.63f),
        new("land-of-exile", "流放之地", "land-of-exile-1-8e5e8e5e", new Vec2(488, 24), "south", 0.34f, 0.72f),
        new("divine-knights", "神圣骑士团", "divine-berkelen-knights-5824a33e", new Vec2(184, 504), "north", 0.63f, 0.26f),
        new("steel-orc-tribe", "钢之兽人部落", "steel-orc-village-57c67f8c", new Vec2(88, 472), "south", 0.53f, 0.72f),
        new("hwagan-canyon", "霍尔干峡谷", "hwagan-canyon-1-a557cd60", new Vec2(472, 504), "north", 0.49f, 0.86f),
        new("noxious-sanctum", "被污染的神殿", "noxious-sanctum-entrance-75c3e355", new Vec2(56, 456), "north", 0.73f, 0.84f),
        new("berkel-monastery", "贝勒塞教团修道院", "berkel-church-monastery-1-16c1f7e2", new Vec2(424, 72), "west", 0.78f, 0.17f),
        new("deponin-village", "德普尼恩村", "deponin-village-7e425d51", new Vec2(440, 504), "north", 0.76f, 0.58f),
        new("rinoen-village", "罗尼恩村", "rinoen-village-07e6707c", new Vec2(344, 296), "south", 0.56f, 0.53f),
        new("eldorn-gateway", "艾多伦关口", "eldorn-gateway-ccbaaf87", new Vec2(104, 632), "north", 0.84f, 0.40f),
        new("piolren-meadows", "比奥利安草原", "piolren-meadows-1-b925efce", new Vec2(24, 504), "east", 0.68f, 0.39f),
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
public readonly record struct WorldTravelLanding(string PlaceId, string MapId, Vec2 Position, string Facing);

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
