using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>一次冲锋的计划：落点，以及「已经贴身、只做顶身动作」的标记。</summary>
public readonly record struct ChargePlan(Vec2 Destination, bool Close);

/// <summary>
/// 冲锋落点搜索（原版 <c>src/domain/target-charge.ts</c>，整文件）。
/// 场景提供物理世界的占用查询，规则只处理网格路径。
/// </summary>
public static class TargetCharge
{
    private const int MaxPathSearchSteps = 101;

    public static ChargePlan? Plan(
        Combatant caster, Combatant target, SkillCharge charge, Func<Vec2, bool> canStand)
    {
        if (BasicAttackRules.AttackDistance(caster.Position, caster.Bounds, target.Position, target.Bounds) - 2 <
            charge.CloseDistanceUnits)
            return new ChargePlan(caster.Position, true);

        var size = charge.GridSizePx;
        var start = new GridPoint((int)MathF.Floor(caster.Position.X / size),
            (int)MathF.Floor(caster.Position.Y / size));
        var goal = new GridPoint((int)MathF.Floor(target.Position.X / size),
            (int)MathF.Floor(target.Position.Y / size));

        var open = new List<GridStep> { new(start, 0) };
        var costs = new Dictionary<GridPoint, int> { [start] = 0 };

        for (var visited = 0; open.Count > 0 && visited < MaxPathSearchSteps; visited += 1)
        {
            // 原版每次取「已走步数 + 曼哈顿距离」最小的一格；排序稳定，同分先来的先展开。
            open.Sort((a, b) => a.Cost + Distance(a.Point, goal) - (b.Cost + Distance(b.Point, goal)));
            var current = open[0];
            open.RemoveAt(0);
            if (current.Cost != costs[current.Point]) continue;

            var destination = new Vec2(current.Point.X * size, current.Point.Y * size);
            if (Distance(current.Point, goal) <= charge.StoppingDistanceUnits && canStand(destination))
                return new ChargePlan(destination, false);

            foreach (var (dx, dy) in Neighbours)
            {
                var next = new GridPoint(current.Point.X + dx, current.Point.Y + dy);
                var cost = current.Cost + 1;
                if (cost >= costs.GetValueOrDefault(next, int.MaxValue)) continue;
                if (!canStand(new Vec2(next.X * size, next.Y * size))) continue;
                costs[next] = cost;
                open.Add(new GridStep(next, cost));
            }
        }

        return null;
    }

    private static readonly (int Dx, int Dy)[] Neighbours = [(-1, 0), (0, -1), (0, 1), (1, 0)];

    private readonly record struct GridPoint(int X, int Y);

    private readonly record struct GridStep(GridPoint Point, int Cost);

    private static int Distance(GridPoint a, GridPoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
}
