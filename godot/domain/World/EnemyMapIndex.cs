using Inotia4.Domain.Content;

namespace Inotia4.Domain.World;

public sealed record EnemyLocationHint(string MapId, string MapName, int Changes);

/// <summary>每张图只保留各档出现过的怪物种类，查看材料时不必加载地图场景。</summary>
public sealed class EnemyMapIndex(IReadOnlyDictionary<string, EnemySpawn[]> maps)
{
    public void Validate(MapDefinition map)
    {
        var expected = map.EnemySpawns.Select(spawn => (spawn.EnemyId, spawn.TierLevel)).ToHashSet();
        var listed = maps.GetValueOrDefault(map.Id) ?? [];
        if (!expected.SetEquals(listed.Select(spawn => (spawn.EnemyId, spawn.TierLevel))))
            throw new InvalidDataException($"{map.Id} 怪物分布已变化，请运行 godot/tools/build_map_links.py");
    }

    // 只作掉落地点提示。出口更少的路线排在前面，跨剧情区域的地图仍可作为例子。
    public IReadOnlyDictionary<string, EnemyLocationHint> Locate(WorldIndex world, MapConnections links,
        MapDefinition current, int level, Func<MapExit, bool> open, Func<string, string, bool> available)
    {
        var routes = links.Routes(current.Id, current.Exits.Where(open).Select(gate => gate.Destination));
        var result = new Dictionary<string, EnemyLocationHint>();
        foreach (var map in world.Maps)
        {
            if (!maps.TryGetValue(map.Id, out var entries)) continue;
            var distance = routes.TryGetValue(map.Id, out var step) ? step.Changes : int.MaxValue;
            var spawns = entries.Select(WorldSpawn.From).ToArray();
            bool Visible(WorldSpawn spawn) => available(map.Id, spawn.EnemyId);
            var selected = WorldEnemyRules.SelectMapSpawns(spawns, [], level, new MapSpawnSelectionOptions(Spawnable: Visible));
            foreach (var spawn in selected.Where(Visible))
            {
                if (result.TryGetValue(spawn.EnemyId, out var known) && known.Changes <= distance) continue;
                result[spawn.EnemyId] = new EnemyLocationHint(map.Id, map.Name, distance);
            }
        }
        return result;
    }
}
