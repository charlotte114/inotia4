namespace Inotia4.Domain.Tests;

using static TestData;

internal static class NavigationTests
{
    public static void Register(Harness run)
    {
        run.Case("开阔地中心可以站", () =>
        {
            var grid = Grid([
                "...",
                "...",
                "...",
            ]);
            run.True(grid.CanStandOnTerrain(24, 24));
        });

        run.Case("越出地图边界一律不可站", () =>
        {
            var grid = Grid([
                "...",
                "...",
                "...",
            ]);
            run.False(grid.CanStandOnTerrain(-4, 24));
            run.False(grid.CanStandOnTerrain(48 + 8, 24));
            run.False(grid.CanStandOnTerrain(24, -4));
        });

        run.Case("窄足底可以贴住墙，再靠近就会被挡住", () =>
        {
            // 第 0 列是墙，占 x 0..16。脚点半边长 4 像素，所以 x=20 时足底刚好从 16 开始。
            var grid = Grid([
                "#...",
                "#...",
                "#...",
            ]);
            run.True(grid.CanStandOnTerrain(20, 24), "足底左缘压在墙的右边界上应该算站得住");
            run.False(grid.CanStandOnTerrain(18, 24), "足底探进墙里应该站不住");
        });

        run.Case("矩形跨格时任意一格挡住就不可站", () =>
        {
            var grid = Grid([
                "...",
                "..#",
                "...",
            ]);
            run.False(grid.CanStandInRect(new Rect(0, 16, 40, 16)));
            run.True(grid.CanStandInRect(new Rect(0, 16, 30, 16)));
        });

        run.Case("斜走被挡住一轴时，另一轴仍然滑出去", () =>
        {
            var grid = Grid([
                "..#",
                "..#",
                "..#",
            ]);
            var moved = MovementSolver.Step(grid, new Vec2(24, 8), new Vec2(4, 4), 8f);
            run.Equal(0f, moved.X, "横轴应被墙挡住");
            run.Equal(4f, moved.Y, "纵轴应照常前进");

            // 单步不超过半个碰撞盒时按足底半径 4 判，
            // 只有跨过半格才升级成整盒。所以 4 像素的一步按足底判，脚点能贴到墙边。
            var small = MovementSolver.Step(grid, new Vec2(24, 8), new Vec2(4, 4),
                body: new Rect(-8, -8, 16, 16));
            run.Equal(4f, small.X, "小步走窄足底，脚点能贴到墙边");
            run.Equal(4f, small.Y, "纵轴照常");

            var boxed = MovementSolver.Step(grid, new Vec2(24, 8), new Vec2(10, 4),
                body: new Rect(-8, -8, 16, 16));
            run.Equal(0f, boxed.X, "大步按整盒判，横轴被挡");
            run.Equal(4f, boxed.Y, "碰撞盒版纵轴照常滑出去");
        });

        run.Case("一格高的走廊：小步按窄足底能过去，整盒会卡在半像素上", () =>
        {
            var grid = Grid([
                "#####",
                ".....",
                "#####",
            ]);
            var body = new Rect(-8, -8, 16, 16);

            var through = MovementSolver.Step(grid, new Vec2(40, 24.3f), new Vec2(-8, 0), body: body);
            run.Equal(-8f, through.X, "小步走窄足底，能沿走廊过去");

            var blocked = MovementSolver.Step(grid, new Vec2(40, 24.3f), new Vec2(-12, 0), body: body);
            run.Equal(0f, blocked.X, "大步按整盒判，半像素偏移也过不去");
        });

        run.Case("两个轴都通时整段位移都生效", () =>
        {
            var grid = Grid([
                "...",
                "...",
                "...",
            ]);
            var moved = MovementSolver.Step(grid, new Vec2(8, 8), new Vec2(3, 2));
            run.Equal(3f, moved.X);
            run.Equal(2f, moved.Y);
        });

        run.Case("八方向输入归一化后不比分单轴更快", () =>
        {
            var diagonal = MovementSolver.NormalizeAxis(new Vec2(1, 1));
            run.Near(1f, diagonal.Length, 1e-5f);
            var single = MovementSolver.NormalizeAxis(new Vec2(1, 0));
            run.Equal(1f, single.X);
        });

        run.Case("通行表比行列数短时不越界，按挡住处理", () =>
        {
            var lenient = new MapDefinition
            {
                TileSize = 16,
                Columns = 4,
                Rows = 4,
                Blocked = [],
            };
            var grid = new CollisionGrid(lenient);
            run.False(grid.CanStandOnTerrain(8, 8), "缺数据时宁可不让人站，也不要抛异常");
        });

        run.Case("真实内容能按当前字段名解析出来", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("      跳过：没找到 public/content，说明测试不是在仓库里跑的");
                return;
            }

            var mapPath = Path.Combine(root, "content", "maps", "shadow-camp.json");
            var map = JsonSerializer.Deserialize<MapDefinition>(File.ReadAllText(mapPath))!;

            run.Equal("shadow-camp", map.Id);
            run.Equal(25, map.Columns);
            run.Equal(30, map.Rows);
            run.Equal(400, map.Width);
            run.Equal(480, map.Height);
            run.Equal(25 * 30, map.Blocked.Length, "blocked 应覆盖整张图");
            run.True(map.Features.Length > 0, "景物没解析出来说明字段名对不上");
            run.Equal(16, map.TileSize);

            // 剧情起点 (120, 312) 必须站得住，否则一进游戏就卡在墙里。
            var grid = new CollisionGrid(map);
            run.True(grid.CanStandOnTerrain(120, 312), "剧情起点不可站");

            var world = JsonSerializer.Deserialize<WorldIndex>(
                File.ReadAllText(Path.Combine(root, "content", "world.json")))!;
            run.True(world.Maps.Length > 400, "地图清单条数异常");
            run.True(world.Actors.ContainsKey("kiyan"), "主角定义没解析出来");
            run.True(world.Actors["kiyan"].Clips.ContainsKey("walk-south"), "行走片段缺失");
        });

        run.Case("空地上能直线走到目标", () =>
        {
            var grid = Grid([
                "..........",
                "..........",
                "..........",
            ]);
            var path = Pathfinding.Find(new Vec2(16, 24), new GoalQuery(grid, new Vec2(120, 24)));
            run.True(path is not null, "空地上不该找不到路");
            run.True(path!.Count > 0);

            // 终点判定是「距目标一格以内」，所以路点会停在目标前 8 像素，这是原实现的口径。
            run.True(GoalQuery.Distance(path[^1], new Vec2(120, 24)) <= 8.01f, "路点应落在目标一格以内");
            run.Near(24f, path[^1].Y, 0.01f, "直线行走不该偏离同一横行");
        });

        run.Case("遇到墙会绕行，而不是直接穿过去", () =>
        {
            var grid = Grid([
                "..........",
                ".#######..",
                "..........",
            ]);
            var start = new Vec2(8, 24);
            var path = Pathfinding.Find(start, new GoalQuery(grid, new Vec2(152, 24)));
            run.True(path is not null, "绕行路径不该为空");
            run.True(PathLength(start, path!) > 160f, "直线距离 144，绕行必然更长");
        });

        run.Case("目标被围死时判为不可达", () =>
        {
            var grid = Grid([
                ".....",
                ".###.",
                ".#.#.",
                ".###.",
                ".....",
            ]);
            var path = Pathfinding.Find(new Vec2(8, 8), new GoalQuery(grid, new Vec2(40, 40)));
            run.True(path is null, "围死的目标应该判不可达，而不是绕不完的圈");
        });

        run.Case("斜行不能从两个障碍的夹角穿过去", () =>
        {
            var grid = Grid([
                ".....",
                "..#..",
                ".#...",
                ".....",
            ]);
            var start = new Vec2(24, 24);
            var path = Pathfinding.Find(start, new GoalQuery(grid, new Vec2(40, 40)));
            run.True(path is not null, "这两块墙之间应该还能绕过去");

            var straight = MathF.Sqrt(16f * 16f + 16f * 16f);
            var length = PathLength(start, path!);
            run.True(length > straight + 8f, $"直线 {straight:F1}，实际 {length:F1}：说明是绕行而不是斜穿");
        });

        run.Case("预算用尽时返回 pending，不能当成无路", () =>
        {
            var grid = Grid([
                "..........",
                "..........",
                "..........",
            ]);
            var search = new PathSearch(new Vec2(16, 24), new GoalQuery(grid, new Vec2(140, 24)));

            var first = search.Step(1);
            run.Equal(PathStatus.Pending, first.Status, "只给 1 个节点预算，不该立刻下结论");

            var rounds = 0;
            while (!search.IsComplete && rounds++ < 5000) search.Step(64);
            run.True(search.IsComplete, "分帧累加预算后应该能搜完");
        });

        run.Case("走位能真的走到终点", () =>
        {
            var grid = Grid([
                "..........",
                "..........",
                "..........",
            ]);
            var speed = 8f * 1000f / 60f;
            var start = new Vec2(16, 24);
            var route = new WalkRoute(grid, start, new Vec2(120, 24), speed);
            var position = start;
            var frames = 0;

            while (route.State == WalkState.Walking && frames++ < 3000)
            {
                var waypoint = route.Next(position, 1000f / 60f);
                if (waypoint is null) continue;

                var toTarget = waypoint.Value - position;
                var distance = toTarget.Length;
                if (distance < 1e-4f) continue;

                var step = MathF.Min(speed / 60f, distance);
                position += new Vec2(toTarget.X / distance * step, toTarget.Y / distance * step);
            }

            run.Equal(WalkState.Arrived, route.State, $"最终状态 {route.State}，停在 ({position.X:F1}, {position.Y:F1})");
        });

        run.Case("四向角色的朝东片段靠自身镜像位，不被摆放点翻转抵消", () =>
        {
            var actor = new ActorDefinition();
            actor.Clips["walk-west"] = new ActorClip { FrameWidth = 39, FrameHeight = 43, Frames = 8 };
            actor.Clips["walk-east"] = new ActorClip { FrameWidth = 39, FrameHeight = 43, Frames = 8, MirrorX = true };

            var east = actor.Clips["walk-east"];
            var west = actor.Clips["walk-west"];

            run.True(actor.IsDirectional, "有东西向片段就该算四向素材");
            run.True(actor.IsMirrored(east, false), "朝东的图要靠片段自带的镜像位翻出来");
            run.False(actor.IsMirrored(west, false));
            run.True(actor.IsMirrored(east, true), "摆放点的 flip 不能把东西向镜像抵消掉");
            run.False(actor.IsMirrored(west, true), "四向角色应忽略摆放点的 flip");
        });

        run.Case("单向素材仍然听摆放点的翻转", () =>
        {
            var torch = new ActorDefinition();
            torch.Clips["idle-south"] = new ActorClip { FrameWidth = 32, FrameHeight = 32, Frames = 4 };

            run.False(torch.IsDirectional);
            run.False(torch.IsMirrored(torch.Clips["idle-south"], false));
            run.True(torch.IsMirrored(torch.Clips["idle-south"], true));
        });

        run.Case("真实主角的朝东片段确实带镜像位", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("      跳过：没找到 public/content");
                return;
            }

            var world = JsonSerializer.Deserialize<WorldIndex>(
                File.ReadAllText(Path.Combine(root, "content", "world.json")))!;
            var hero = world.Actors["kiyan"];

            run.True(hero.IsDirectional);
            run.True(hero.Clips["walk-east"].MirrorX, "walk-east 若不带镜像位，人往右走会背对行进方向");
            run.False(hero.Clips["walk-west"].MirrorX);
        });
    }
}
