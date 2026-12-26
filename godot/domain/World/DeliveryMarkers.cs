using System.Collections.Generic;
using System.Linq;

namespace Inotia4.Domain.World;

/// <summary>只标记本图内已知的交付点，或下一张图确实可达的门。</summary>
public sealed class DeliveryMarkers(MapGuide guide)
{
    public HashSet<Vec2> Doors { get; } = guide.Gates.Where(gate =>
            guide.Objectives.Any(goal => goal.Ready && goal.Here.Count == 0 &&
                                         goal.Route?.First == gate.Destination))
        .Select(gate => gate.Position).ToHashSet();

    public HashSet<Vec2> Local { get; } = guide.Objectives.Where(goal => goal.Ready)
        .SelectMany(goal => goal.Here).ToHashSet();
}
