using System;
using System.Collections.Generic;
using System.Linq;

namespace InotiaStory.Domain.World;

/// <summary>存档快照，对应原版 <c>SpringVisitsState</c>。</summary>
public sealed record SpringVisitsState(string? Map, IReadOnlyList<string> Used);

/// <summary>
/// 一次地图访问里喝空过的泉水。对应原版 <c>src/domain/springs.ts</c> 的 <c>SpringVisits</c>：
/// 原版喝过就把这口泉水改成水井外观，重新进图时地图对象会重建，
/// 所以泉水和宝箱一样按「每次进图重置」记录。
/// </summary>
public sealed class SpringVisits
{
    private string? _map;
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);

    public string? MapId => _map;

    public SpringVisitsState CaptureState() => new(_map, _used.ToList());

    public void RestoreState(SpringVisitsState state)
    {
        _map = state.Map;
        _used.Clear();
        foreach (var id in state.Used) _used.Add(id);
    }

    /// <summary>换图才清；同图重建继续沿用（走过的地方不该重新长满）。</summary>
    public void EnterMap(string map)
    {
        if (map == _map) return;
        _map = map;
        _used.Clear();
    }

    public bool IsEmpty(string map, string entity) => _map == map && _used.Contains(entity);

    /// <summary>记一口喝空的泉水。地图对不上时忽略——那口泉水属于上一次访问。</summary>
    public void Drain(string map, string entity)
    {
        if (map != _map) return;
        _used.Add(entity);
    }
}
