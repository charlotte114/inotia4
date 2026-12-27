using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Inotia4.Domain.Content;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Story;

namespace Inotia4.Domain.World;

/// <summary>地图出口的单向索引，只在打开地图时查找，不需要逐图加载。</summary>
public sealed class MapConnections(IReadOnlyDictionary<string, string[]> links)
{
    // 从所有已解锁入口同时出发，按出口方向逐层扩展。换图次数相同时优先保留步行路线。
    public TravelSuggestion? Shortcut(string target, IEnumerable<WorldTravelPlace> entries, int walkingChanges)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(string Map, TravelSuggestion Origin)>();
        foreach (var place in entries)
            if (seen.Add(place.EntryMapId)) queue.Enqueue((place.EntryMapId, new(place, 0)));
        while (queue.TryDequeue(out var node) && node.Origin.Changes < walkingChanges)
        {
            if (node.Map == target) return node.Origin;
            foreach (var next in links.GetValueOrDefault(node.Map) ?? [])
                if (seen.Add(next)) queue.Enqueue((next, node.Origin with { Changes = node.Origin.Changes + 1 }));
        }
        return null;
    }

    public void Validate(MapDefinition map)
    {
        if (!links.TryGetValue(map.Id, out var outgoing) ||
            !map.Exits.Select(exit => exit.Destination).Where(id => id != map.Id)
                .Distinct().Order(StringComparer.Ordinal).SequenceEqual(outgoing))
            throw new InvalidDataException($"{map.Id} 的出口有变化，请运行 godot/tools/build_map_links.py");
    }

    // 第一跳按本图实际开放的出口，后续按静态通路估算。剧情传送不作为步行捷径。
    public Dictionary<string, MapStep> Routes(string start, IEnumerable<string> openExits)
    {
        var routes = new Dictionary<string, MapStep>(StringComparer.Ordinal) { [start] = new(0, null) };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.TryDequeue(out var here))
        {
            var step = routes[here];
            foreach (var next in here == start ? openExits : links.GetValueOrDefault(here) ?? [])
            {
                if (routes.TryAdd(next, new MapStep(step.Changes + 1, step.First ?? next, here))) queue.Enqueue(next);
            }
        }
        return routes;
    }
}

public readonly record struct MapStep(int Changes, string? First, string? Previous = null);
public sealed record TravelSuggestion(WorldTravelPlace Place, int Changes);
public sealed record MapGate(string Destination, Vec2 Position);
public sealed record MapMarker(Vec2 Position, string Name, string Kind);
public sealed record MapEnemy(string Name, int Level);
public sealed record MapFacility(string Kind, string Name, string? Via = null);
public sealed record MapDetails(string Name, MapEnemy[] Enemies, MapFacility[] Facilities)
{
    // 预览通常刷出的敌人，不掷宝箱、精英或剧情遭遇的随机数。
    public static MapEnemy[] RegularEnemies(MapDefinition map, BattleContent battle, int playerLevel,
        MapSpawnSelectionOptions options)
    {
        var raw = map.EnemySpawns.Select(WorldSpawn.From).ToArray();
        var selected = WorldEnemyRules.SelectMapSpawns(raw, [], playerLevel, options);
        var ids = selected.Where(s => options.Spawnable?.Invoke(s) ?? true).Select(s => s.EnemyId).ToHashSet();
        return battle.Enemies.Where(e => ids.Contains(e.Id))
            .Select(e => new MapEnemy(e.Name, EnemyStatsCalculator.Calculate(e).Level))
            .Distinct().OrderBy(e => e.Level).ThenBy(e => e.Name, StringComparer.Ordinal).ToArray();
    }

    public static bool IsFacility(string kind) => kind is "旅店" or "商店" or "融合" or "复活" or "拔剑";

    // 商店或旅店常放在只能原路返回的室内图。只计入当前开放的直达房间，不把相邻村庄算进来。
    public static IEnumerable<MapFacility> IncludeRooms(MapDefinition map, Func<MapExit, bool> open,
        Func<string, MapDefinition> load, Func<MapDefinition, IEnumerable<MapFacility>> facilities)
    {
        foreach (var facility in facilities(map)) yield return facility;
        foreach (var id in map.Exits.Where(open).Select(e => e.Destination).Distinct())
        {
            if (id == map.Id) continue;
            var room = load(id);
            if (!room.Exits.Any(e => e.Destination == map.Id) ||
                room.Exits.Any(e => e.Destination != map.Id && e.Destination != id)) continue;
            foreach (var facility in facilities(room))
                yield return facility with { Via = room.Name };
        }
    }
}

public sealed record GateDestination(string MapId, Vec2[] Positions);
public sealed record MapObjective(string Title, bool Ready, string? MapId, MapStep? Route,
    IReadOnlyList<Vec2> Here, bool Multiple, string QuestId = "");

/// <summary>一次打开地图的现场快照。记录地点、出口与任务提示，不修改传送权限和存档。</summary>
public sealed class MapGuide
{
    private readonly MapConnections _links;
    private readonly Dictionary<string, string> _names;
    private readonly Dictionary<string, MapStep> _routes;
    public MapDefinition Map { get; }
    public Vec2 Player { get; }
    public MapGate[] Gates { get; }
    public GateDestination[] Destinations { get; }
    public List<MapObjective> Objectives { get; } = [];
    public List<MapMarker> Markers { get; } = [];

    public static string? MarkerKind(QuestStatus status, bool fusion, bool shop, string? behavior,
        bool chest, bool spring)
    {
        if (chest) return "宝箱";
        if (spring) return "泉水";
        if (status == QuestStatus.Ready) return "交付";
        if (status == QuestStatus.Available) return "接取";
        if (fusion) return "融合";
        if (shop) return "商店";
        return behavior switch
        {
            NpcFunctionBehavior.Rest => "旅店",
            NpcFunctionBehavior.Revive => "复活",
            NpcFunctionBehavior.PullSword => "拔剑",
            _ => null,
        };
    }

    public string NameOf(string id) => _names.GetValueOrDefault(id, id);

    public MapGuide(MapDefinition map, Vec2 player, WorldIndex world, MapConnections links, Func<MapExit, bool> enabled)
    {
        _links = links;
        Map = map;
        Player = player;
        _names = world.Maps.ToDictionary(entry => entry.Id, entry => entry.Name);
        Gates = GroupExits(map.Exits.Where(enabled)).OrderBy(g => g.Position.Y).ThenBy(g => g.Position.X).ToArray();
        // 同一地点共用一个编号，分开的门仍各自标在原位。
        Destinations = Gates.GroupBy(g => g.Destination)
            .Select(group => new GateDestination(group.Key, group.Select(g => g.Position).ToArray())).ToArray();
        _routes = links.Routes(map.Id, Destinations.Select(d => d.MapId));
    }

    // 宽门的每个格子在对面可以有不同落点。地图标记只看本侧相邻关系，不改实际传送落点。
    private static IEnumerable<MapGate> GroupExits(IEnumerable<MapExit> exits)
    {
        foreach (var group in exits.GroupBy(e => e.Destination))
        {
            var pending = group.ToList();
            while (pending.Count > 0)
            {
                var cells = new List<MapExit> { pending[0] };
                pending.RemoveAt(0);
                for (var index = 0; index < cells.Count; ++index)
                {
                    var a = cells[index];
                    for (var i = pending.Count - 1; i >= 0; --i)
                    {
                        var b = pending[i];
                        if (a.X > b.X + b.Width || b.X > a.X + a.Width ||
                            a.Y > b.Y + b.Height || b.Y > a.Y + a.Height) continue;
                        cells.Add(b);
                        pending.RemoveAt(i);
                    }
                }
                var center = new Vec2(cells.Average(e => e.X + e.Width / 2), cells.Average(e => e.Y + e.Height / 2));
                yield return new MapGate(group.Key, center);
            }
        }
    }

    public TravelSuggestion? SuggestTravel(MapObjective? objective, IReadOnlyList<WorldTravelPlace> places,
        IReadOnlySet<string> visited) =>
        objective?.MapId is { } target && target != Map.Id
            ? _links.Shortcut(target, places.Where(p => p.EntryMapId != Map.Id && visited.Contains(p.Id)),
                objective.Route?.Changes ?? int.MaxValue)
            : null;

    public IReadOnlyList<string> PathTo(string destination)
    {
        var path = new List<string>();
        while (_routes.TryGetValue(destination, out var step) && step.Previous is { } previous)
        {
            path.Add(destination);
            destination = previous;
        }
        path.Reverse();
        return path;
    }

    private static bool EventLocations(JsonElement phase, string source)
    {
        if (phase.ValueKind != JsonValueKind.Object) return false;
        if (StoryType.Text(phase, "type") == "fixed") return StoryType.Text(phase, "source") == source;
        return phase.TryGetProperty("spots", out var list) && list.ValueKind == JsonValueKind.Array &&
               list.GetArrayLength() > 0 && list.EnumerateArray().All(spot => StoryType.Text(spot, "source") == source);
    }

    private static IEnumerable<EventSpot> QuestSpots(QuestDefinition quest, QuestStatus status, QuestJournal? journal)
    {
        var ready = status == QuestStatus.Ready;
        if (quest.Places.ValueKind != JsonValueKind.Object ||
            !quest.Places.TryGetProperty(ready ? "ready" : "active", out var phase)) return [];

        // quest-active-event 记录的是接任务那场演出的位置，不能把它当成下一步目标。
        // 只对事件记录查实际触发点，保留刷怪、物品和交付人的专用坐标。
        if (EventLocations(phase, ready ? "quest-ready-event" : "quest-active-event"))
        {
            if (journal?.Campaign is { } campaign)
            {
                var locations = campaign.EventTable.QuestLocations(journal, quest.Id, status)
                    .SelectMany(trigger => trigger.Spots).ToList();
                if (locations.Count > 0) return locations;
            }
            if (!ready) return [];
        }
        return StoryEventTable.ParseSpots(phase);
    }

    public void Track(QuestDefinition quest, QuestStatus status, QuestJournal? journal = null)
    {
        if (!QuestBook.QuestIsVisible(quest) || status is not (QuestStatus.Active or QuestStatus.Ready))
            return;
        var ready = status == QuestStatus.Ready;
        var spots = QuestSpots(quest, status, journal).Where(spot => _names.ContainsKey(spot.Map)).Distinct().ToList();
        var target = spots.OrderBy(spot => _routes.TryGetValue(spot.Map, out var step)
            ? step.Changes : int.MaxValue).FirstOrDefault();
        // 对互不连通的多个候选地点不任选一个，保留任务名称供玩家查阅。
        if (target is not null && !_routes.ContainsKey(target.Map) && spots.Any(s => s.Map != target.Map))
            target = null;
        var here = spots.Where(spot => spot.Map == Map.Id).Select(spot => spot.Point)
            .OrderBy(point => (point - Player).Length).ToArray();
        Objectives.Add(new MapObjective(quest.Title, ready, target?.Map,
            target is not null && _routes.TryGetValue(target.Map, out var route) ? route : null,
            here, spots.Count > 1, quest.Id));
    }
}
