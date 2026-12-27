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
    float WorldY,
    string MapLabel);

/// <summary>
/// 用 299×384 底图上的像素标注。区内按实际出口和任务指路校正，
/// 仅由剧情转场连接的区域之间为示意位置。落点仍使用各入口地图自身的坐标。
/// </summary>
public static class WorldTravelCatalog
{
    public static readonly IReadOnlyList<WorldTravelPlace> Places =
    [
        new("shadow-camp", "黑暗骑士团营地", "shadow-camp", new Vec2(120, 312), "south", 136f / 299f, 253f / 384f, "营地"),
        new("sanctus-church", "贝勒塞教团教会", "sanctus-church", new Vec2(136, 328), "east", 186f / 299f, 164f / 384f, "教会"),
        new("old-sanctuary", "神殿旧址", "old-sanctuary-54cffd62", new Vec2(88, 136), "south", 63f / 299f, 142f / 384f, "神殿旧址"),
        new("arnen-city", "艾伦尼城", "northwest-side-of-arnen-castle-1b3a4e22", new Vec2(136, 136), "east", 28f / 299f, 121f / 384f, "艾伦尼"),
        new("imperial-capital", "帝国首都", "berkel-capital", new Vec2(600, 344), "west", 151f / 299f, 208f / 384f, "帝都"),
        new("hakan-desert", "哈肯沙漠", "hakan-desert-1-f08340a0", new Vec2(536, 136), "west", 19f / 299f, 174f / 384f, "哈肯"),
        new("kamuran-village", "卡姆兰村", "kamuran-village-ea786378", new Vec2(312, 328), "west", 69f / 299f, 193f / 384f, "卡姆兰"),
        new("dwarf-tribe", "矮人部落", "dwarf-village-f9a49628", new Vec2(360, 280), "west", 46f / 299f, 230f / 384f, "矮人"),
        new("border-gateway", "国境关口", "border-gateway-67e044a2", new Vec2(328, 296), "north", 106f / 299f, 159f / 384f, "国境"),
        new("pendrik-village", "潘德利村", "pendrik-village-14276a64", new Vec2(536, 456), "west", 103f / 299f, 222f / 384f, "潘德利"),
        new("land-of-exile", "流放之地", "land-of-exile-1-8e5e8e5e", new Vec2(488, 24), "south", 82f / 299f, 263f / 384f, "流放地"),
        new("divine-knights", "神圣骑士团", "divine-berkelen-knights-5824a33e", new Vec2(184, 440), "north", 145f / 299f, 161f / 384f, "骑士团"),
        new("steel-orc-tribe", "钢之兽人部落", "steel-orc-village-57c67f8c", new Vec2(88, 504), "south", 160f / 299f, 302f / 384f, "钢之兽人"),
        new("hwagan-canyon", "霍尔干峡谷", "hwagan-canyon-1-a557cd60", new Vec2(520, 472), "north", 160f / 299f, 343f / 384f, "霍尔干"),
        new("noxious-sanctum", "被污染的神殿", "noxious-sanctum-entrance-75c3e355", new Vec2(24, 376), "north", 60f / 299f, 298f / 384f, "污染神殿"),
        new("berkel-monastery", "贝勒塞教团修道院", "berkel-church-monastery-1-16c1f7e2", new Vec2(424, 72), "west", 227f / 299f, 140f / 384f, "修道院"),
        new("deponin-village", "德普尼恩村", "deponin-village-7e425d51", new Vec2(440, 504), "north", 271f / 299f, 111f / 384f, "德普尼恩"),
        new("rinoen-village", "罗尼恩村", "rinoen-village-07e6707c", new Vec2(344, 296), "south", 234f / 299f, 83f / 384f, "罗尼恩"),
        new("eldorn-gateway", "艾多伦关口", "eldorn-gateway-ccbaaf87", new Vec2(104, 632), "north", 197f / 299f, 104f / 384f, "艾多伦"),
        new("piolren-meadows", "比奥利安草原", "piolren-meadows-1-b925efce", new Vec2(24, 504), "east", 139f / 299f, 116f / 384f, "比奥利安"),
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
