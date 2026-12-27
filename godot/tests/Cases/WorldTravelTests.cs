namespace Inotia4.Domain.Tests;

using static TestData;

internal static class WorldTravelTests
{
    public static void Register(Harness run)
    {
        run.Case("世界旅行：有站位回上次站位，没有就用入口默认点", () =>
        {
            var travel = new WorldTravel();
            run.False(travel.TryResolve("shadow-camp", out _), "没去过不能传送");

            travel.EnterMap("shadow-camp", new Vec2(999, 999), "west");
            run.True(travel.TryResolve("shadow-camp", out var initial), "去过就能传送");
            run.Equal("shadow-camp", initial.MapId);
            run.Equal(120f, initial.Position.X, "没站位时回目录默认出生点");
            run.Equal(312f, initial.Position.Y);
            run.Equal("south", initial.Facing);

            travel.Remember("shadow-camp", new Vec2(200, 250), "east");
            run.True(travel.TryResolve("shadow-camp", out var moved));
            run.Equal(200f, moved.Position.X, "走过以后记下最后站位");
            run.Equal(250f, moved.Position.Y);
            run.Equal("east", moved.Facing);

            travel.EnterMap("shadow-camp", new Vec2(40, 40), "north");
            run.True(travel.TryResolve("shadow-camp", out var reentered));
            run.Equal(200f, reentered.Position.X, "重新进图不会用入口点冲掉最后站位");
            run.Equal(250f, reentered.Position.Y);
            run.Equal("east", reentered.Facing, "朝向仍取最后离开时的朝向");

            travel.EnterMap("shadow-forest-west", new Vec2(10, 20), "south");
            travel.Remember("shadow-forest-west", new Vec2(30, 40), "north");
            run.True(travel.TryResolve("shadow-camp", out var offMap));
            run.Equal(200f, offMap.Position.X, "在其他地图行走不改主要地点站位");

            travel.Remember("shadow-camp", new Vec2(float.NaN, 10), "west");
            run.True(travel.TryResolve("shadow-camp", out var badMove));
            run.Equal(200f, badMove.Position.X, "坏坐标不会冲掉已记站位");
        });

        run.Case("世界旅行：会话接入、快照往返与事务回滚", () =>
        {
            var session = new Session { Bag = new Bag(), Journal = new QuestJournal() };
            session.EnterMap("shadow-camp", new Vec2(120, 312), "south");
            session.Moved(new Vec2(210, 230), "west");
            session.EnterMap("sanctus-church", new Vec2(136, 328), "east");
            session.Moved(new Vec2(180, 300), "south");

            var snapshot = session.CaptureState();
            var travelState = snapshot.Travel;
            run.True(travelState is not null, "会话快照带旅行记录");
            if (travelState is null) return;
            run.True(travelState.Visited.Contains("shadow-camp") && travelState.Visited.Contains("sanctus-church"),
                "两个地点都在访问清单");

            var json = JsonSerializer.Serialize(snapshot, SaveGameStore.JsonOptions);
            var roundTrip = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
            var restored = new Session { Bag = new Bag(), Journal = new QuestJournal() };
            restored.RestoreState(roundTrip);
            run.True(restored.Travel.IsVisited("shadow-camp") && restored.Travel.IsVisited("sanctus-church"),
                "读回后访问记录还在");
            run.True(restored.Travel.TryResolve("shadow-camp", out var landing));
            run.Equal(210f, landing.Position.X, "读回后站位也还在");
            run.Equal("west", landing.Facing);

            var recaptured = JsonSerializer.Serialize(restored.CapturePersistentState(), SaveGameStore.JsonOptions);
            run.Equal(json, recaptured, "恢复后再抓一份与最初逐字一致");

            run.Throws(() => restored.Transaction(() =>
            {
                restored.EnterMap("kamuran-village-ea786378", new Vec2(312, 328), "west");
                restored.Moved(new Vec2(99, 99), "north");
                throw new InvalidOperationException("boom");
            }), "boom");
            run.False(restored.Travel.IsVisited("kamuran-village"), "事务失败把新访问退回去");
            run.True(restored.Travel.IsVisited("sanctus-church"), "原有访问不受影响");
            run.True(restored.Travel.TryResolve("sanctus-church", out var afterRollback));
            run.Equal(180f, afterRollback.Position.X, "站位也回滚到事务前");
        });

        run.Case("世界旅行：读档过滤未知地点、坏坐标与非法朝向", () =>
        {
            var travel = new WorldTravel();
            travel.RestoreState(new WorldTravelState
            {
                Visited = ["shadow-camp", "ghost-place", "shadow-camp", "sanctus-church", "kamuran-village"],
                Positions =
                [
                    new WorldTravelPositionState { Place = "ghost-place", Map = "ghost-map", X = 1, Y = 2, Facing = "south" },
                    new WorldTravelPositionState
                    {
                        Place = "shadow-camp", Map = "shadow-camp", X = 177, Y = 266, Facing = "north",
                    },
                    new WorldTravelPositionState
                    {
                        Place = "shadow-camp", Map = "wrong-map", X = 1, Y = 2, Facing = "south",
                    },
                    new WorldTravelPositionState
                    {
                        Place = "sanctus-church", Map = "sanctus-church", X = float.NaN, Y = 10, Facing = "east",
                    },
                    new WorldTravelPositionState
                    {
                        Place = "kamuran-village", Map = "kamuran-village-ea786378", X = 1, Y = 2, Facing = "sideways",
                    },
                ],
            });

            run.Equal(3, travel.Visited.Count, "未知地点被滤掉、重复只算一次");
            run.False(travel.IsVisited("ghost-place"));
            run.True(travel.IsVisited("kamuran-village"), "有访问记录但朝向坏，只是丢掉站位");

            run.True(travel.TryResolve("shadow-camp", out var camp));
            run.Equal(177f, camp.Position.X, "合法站位保留，地图不一致的重复项被忽略");
            run.Equal("north", camp.Facing);

            run.True(travel.TryResolve("sanctus-church", out var church));
            run.Equal(136f, church.Position.X, "NaN 站位被丢弃后回入口默认点");
            run.Equal(328f, church.Position.Y);
            run.Equal("east", church.Facing);

            travel.RestoreState(null);
            run.Equal(0, travel.Visited.Count, "空状态按没去过处理");
            travel.RestoreState(new WorldTravelState());
            run.Equal(0, travel.Visited.Count);
        });

        run.Case("存档格式 45：44 版无旅行记录可读，旅行记录随档往返", () =>
        {
            run.True(SaveGameStore.IsReadableSaveFormat(45), "45 版仍在可读范围");
            run.True(SaveGameStore.IsReadableSaveFormat(44), "44 版仍在可读范围");

            var session = new Session { Bag = new Bag(), Journal = new QuestJournal() };
            session.EnterMap("shadow-camp", new Vec2(120, 312), "south");
            session.Moved(new Vec2(134, 280), "east");

            var game = new SaveGame
            {
                Format = SaveGameStore.SaveFormat,
                Summary = new SaveSummary { ClassId = "dark-knight" },
                Session = session.CapturePersistentState(),
            };
            var json = JsonSerializer.Serialize(game, SaveGameStore.JsonOptions);
            run.True(json.Contains("\"travel\"") && json.Contains("\"visited\"") && json.Contains("\"positions\""),
                "新档写出旅行段");

            var readable = JsonSerializer.Deserialize<SaveGame>(json, SaveGameStore.JsonOptions)!;
            run.True(readable.Session.Travel is not null, "反序列化带回旅行记录");

            // 44 版没有 travel 段：升到 45 后按「没去过任何地点」处理，读档不崩。
            var legacyNode = JsonNode.Parse(json)!.AsObject();
            legacyNode["format"] = 44;
            legacyNode["session"]!.AsObject().Remove("travel");
            var legacy = JsonSerializer.Deserialize<SaveGame>(legacyNode.ToJsonString(), SaveGameStore.JsonOptions)!;
            var upgraded = SavedGameUpgrades.Upgrade(legacy);
            run.Equal(SaveGameStore.SaveFormat, upgraded.Format, "44 版逐级升到当前版本");
            run.Null(upgraded.Session.Travel, "旧档没有旅行段");

            var fresh = new Session { Bag = new Bag(), Journal = new QuestJournal() };
            fresh.RestoreState(upgraded.Session);
            run.Equal(0, fresh.Travel.Visited.Count, "旧档恢复后按空记录处理");
            run.False(fresh.Travel.TryResolve("shadow-camp", out _), "旧档里未记录的地点不能传送");
        });

        run.Case("快速传送：记住的脚点在门外但脚底压到出口时，就近退出门区，安全站位不偏移", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var church = JsonSerializer.Deserialize<MapDefinition>(
                File.ReadAllText(Path.Combine(root, "content", "maps", "sanctus-church.json")))
                ?? throw new InvalidDataException("教会地图缺失");
            var travel = new WorldTravel();
            travel.EnterMap(church.Id, new Vec2(136, 328), "east");
            travel.Remember(church.Id, new Vec2(136, 329), "south");
            var restored = new WorldTravel();
            restored.RestoreState(travel.CaptureState());
            run.True(restored.TryResolve("sanctus-church", out var landing));
            run.True(church.Exits.Any(exit => exit.OverlapsFoot(landing.Position)), "脚底压进门区 1 像素");
            run.Equal(new Vec2(136, 328), landing.ResolvePosition(church), "退回可走的门外站位");
            run.Equal("south", landing.Facing);
            var safe = new Vec2(135.75f, 328);
            run.False(church.Exits.Any(exit => exit.OverlapsFoot(safe)), "刚好贴边不是进入出口");
            run.Equal(safe, (landing with { Position = safe }).ResolvePosition(church), "安全小数坐标不取整");
        });

        run.Case("地图出口：所有格都能踩到，切图后能走出回程保护范围", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var maps = Directory.EnumerateFiles(Path.Combine(root, "content", "maps"), "*.json")
                .Select(file => JsonSerializer.Deserialize<MapDefinition>(File.ReadAllText(file))
                    ?? throw new InvalidDataException(file))
                .ToDictionary(map => map.Id);
            var grids = maps.ToDictionary(pair => pair.Key, pair => new CollisionGrid(pair.Value));
            var directions = new[] { new Vec2(16, 0), new Vec2(-16, 0), new Vec2(0, 16), new Vec2(0, -16) };
            var links = new HashSet<(string From, string To)>();
            var total = 0;
            foreach (var map in maps.Values)
            foreach (var exit in map.Exits)
            {
                total++;
                if (map.Id != exit.Destination) links.Add((map.Id, exit.Destination));
                var gate = new Vec2(exit.X + exit.Width / 2, exit.Y + exit.Height / 2);
                var label = $"{map.Id} {gate} → {exit.Destination}";
                run.True(grids[map.Id].CanStand(gate), label);
                var destination = grids[exit.Destination];
                var requested = new Vec2(exit.Spawn.X, exit.Spawn.Y);
                var arrival = destination.ResolveArrival(requested);
                if (destination.CanStand(requested)) run.Equal(requested, arrival, label);
                run.True(destination.CanStand(arrival) && CanLeave(destination, arrival), label);
            }
            run.Equal(3073, total);
            run.Equal(765, links.Count);
            foreach (var place in WorldTravelCatalog.Places)
            {
                var map = maps[place.EntryMapId];
                var grid = grids[map.Id];
                var point = place.EntrySpawn;
                run.True(grid.CanStand(point) && CanLeave(grid, point), $"{place.Name} 落点可以站立和走出");
                run.False(map.Exits.Any(e => e.OverlapsFoot(point)), $"{place.Name} 默认落点脚底不能压住出口");
                foreach (var exit in map.Exits)
                {
                    var gate = new Vec2(exit.X + exit.Width / 2, exit.Y + exit.Height / 2);
                    var landing = new WorldTravelLanding(place.Id, map.Id, gate, exit.Facing);
                    var resolved = landing.ResolvePosition(map);
                    run.True(grid.CanStand(resolved) && !map.Exits.Any(e => e.OverlapsFoot(resolved)),
                        $"{place.Name} 从出口 {gate} 传回时，落点 {resolved} 应能站立且不触发任何出口");
                }
                run.False(map.EnemySpawns.Any(e => e.X == point.X && e.Y == point.Y), $"{place.Name} 落点不能和怪物重合");
            }
            var camp = grids["shadow-camp"];
            var saved = new Vec2(122.3571f, 274.7474f);
            run.Equal(saved, camp.ResolveArrival(saved), "合法旧档位置保留小数");
            run.Equal(new Vec2(520, 104), grids["goblin-s-lair-2-86774f0b"].ResolveArrival(new Vec2(616, 88)),
                "哥布林厨房出口越界，回到最近的空地");
            run.Equal(new Vec2(568, 632), grids["beacon-hill-floor-1-7f80ae24"].ResolveArrival(new Vec2(584, 632)),
                "烽火台入口在墙内，向左一格");

            bool CanLeave(CollisionGrid grid, Vec2 start)
            {
                var visited = new HashSet<Vec2> { start };
                var pending = new Queue<Vec2>();
                pending.Enqueue(start);
                while (pending.TryDequeue(out var point))
                foreach (var step in directions)
                {
                    var next = point + step;
                    if (!visited.Add(next) || !Pathfinding.CanTraverse(point, next, grid.CanStand)) continue;
                    if ((next - start).Length > 24f) return true;
                    pending.Enqueue(next);
                }
                return false;
            }
        });

        run.Case("区域地图：416 张地图的有向连接、当前出口开关和任务地点", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("未找到 public");
            T Read<T>(string file) where T : class =>
                JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(root, "content", file)))
                ?? throw new InvalidDataException(file);
            var world = Read<WorldIndex>("world.json");
            var links = Read<Dictionary<string, string[]>>("map-links.json");
            var network = new MapConnections(links);
            run.Equal(world.Maps.Length, links.Count, "没有额外的地图");
            foreach (var entry in world.Maps)
                network.Validate(Read<MapDefinition>($"maps/{entry.Id}.json"));
            var camp = Read<MapDefinition>("maps/shadow-camp.json");
            var guide = new MapGuide(camp, Vec2.Zero, world, network, _ => true);
            run.Equal(1, guide.Gates.Length, "四个相邻出口格应为一扇门");
            run.Equal(new Vec2(392, 336), guide.Gates[0].Position, "营地东门在地图右侧的真实中心");
            var campaign = Read<CampaignContent>("campaign.json");
            foreach (var place in WorldTravelCatalog.Places)
            foreach (var trigger in campaign.EventTable.Triggers)
            {
                if (trigger.Map != place.EntryMapId || trigger.Region is not { } area) continue;
                var point = place.EntrySpawn;
                run.False(point.X >= area.X && point.X < area.Right && point.Y >= area.Y && point.Y < area.Bottom,
                    $"{place.Name} 默认落点不能触发 {trigger.Id}");
            }
            var quest = campaign.FindQuest("grafton-mission") ?? throw new InvalidDataException("伯爵任务缺失");
            guide.Track(quest, QuestStatus.Active);
            run.Equal(quest.Id, guide.Objectives.Single().QuestId, "重新打开地图时按任务编号恢复选择");
            run.Equal("shadow-forest-west", guide.Objectives.Single().Route?.First, "从营地东门去沉默之洞");
            run.Equal(4, guide.Objectives.Single().Route?.Changes ?? -1, "经两片丛林、两层洞窟");
            var path = guide.PathTo("silent-cave-depths");
            run.True(path.Count == 4 && path[0] == "shadow-forest-west" && path[^1] == "silent-cave-depths",
                "经过的地图依次排列且包含终点");
            guide.Track(quest, QuestStatus.Ready);
            var delivery = guide.Objectives.Last();
            run.True(delivery.Ready && delivery.Multiple, "可交付时改用交付点");
            run.Equal(new Vec2(264, 344), delivery.Here.Single(), "优先本图的交付人位置");
            var blocked = new MapGuide(camp, Vec2.Zero, world, network, _ => false);
            blocked.Track(quest, QuestStatus.Completed);
            blocked.Track(quest, QuestStatus.Available);
            blocked.Track(new QuestDefinition { Hidden = true }, QuestStatus.Active);
            run.Equal(0, blocked.Objectives.Count, "完成、未接与隐藏任务不标点");
            blocked.Track(quest, QuestStatus.Active);
            run.Null(blocked.Objectives.Single().Route, "禁用出口不指路");
            run.Equal(0, blocked.Gates.Length, "屏蔽禁用门");
            run.False(network.Routes("shadow-camp", ["shadow-forest-west"]).ContainsKey("berkel-capital"),
                "剧情跳转不当成步行出口");
        });

        run.Case("区域地图：剧情目标使用当前可触发地点，不能把玩家带回领取位置", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            var journal = new QuestJournal(campaign);
            var quest = campaign.FindQuest("quest-139") ?? throw new InvalidDataException("任务 139 缺失");
            var world = new WorldIndex { Maps = [
                new MapEntry { Id = "leiden-s-house-42b05b3c" }, new MapEntry { Id = "berkel-capital" },
            ] };
            var guide = new MapGuide(new MapDefinition { Id = "berkel-capital" }, Vec2.Zero, world,
                new MapConnections(new Dictionary<string, string[]>()), _ => true);
            guide.Track(quest, QuestStatus.Active, journal);
            run.Null(guide.Objectives.Last().MapId, "条件未满足时不返回接取点");
            journal.Accept(quest.Id, "script");
            guide.Track(quest, QuestStatus.Active, journal);
            var target = guide.Objectives.Last();
            run.Equal("berkel-capital", target.MapId);
            var trigger = campaign.EventTable.Triggers.Single(t => t.Id == "event-168");
            run.Equal(trigger.Spots.Single().Point, target.Here.Single(), "首都边缘的剧情触发区");
            journal.MarkEventStarted(trigger.Id);
            guide.Track(quest, QuestStatus.Active, journal);
            run.Null(guide.Objectives.Last().MapId, "剧情已开始就撤下旧地点");
            journal.MarkEventDone(trigger.Id);
            guide.Track(quest, QuestStatus.Active, journal);
            run.Null(guide.Objectives.Last().MapId, "播完不重复标注");
        });

        run.Case("区域地图：首都宽门只标一次，武器店两扇门共用一个地名", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("未找到 public");
            var file = Path.Combine(root, "content", "maps", "berkel-capital.json");
            var map = JsonSerializer.Deserialize<MapDefinition>(File.ReadAllText(file)) ?? throw new InvalidDataException(file);
            var network = new MapConnections(new Dictionary<string, string[]>());
            var guide = new MapGuide(map, Vec2.Zero, new WorldIndex(), network, _ => true);
            run.Equal(8, guide.Destinations.Length, "八个目的地各列一次");
            run.Equal(9, guide.Gates.Length, "九处独立门标");
            var north = guide.Destinations.Single(d => d.MapId == "divine-berkelen-knights-5824a33e");
            run.Equal(new Vec2(488, 8), north.Positions.Single(), "三个落点不同的相邻格共用中心门标");
            var shop = guide.Destinations.Single(d => d.MapId == "weapons-store-217e4dc9");
            run.Equal(2, shop.Positions.Length, "两扇门均可见");
            var closed = new MapGuide(map, Vec2.Zero, new WorldIndex(), network, exit => exit.Y != 0 || exit.X != 480);
            run.Equal(2, closed.Destinations.Single(d => d.MapId == north.MapId).Positions.Length,
                "中间一格关闭时，不跨过它合并两侧");
        });

        run.Case("区域地图：不同的门不合并，候选点不跨区域猜测", () =>
        {
            var world = new WorldIndex { Maps = new[] { "A", "B", "C", "D" }.Select(id => new MapEntry { Id = id }).ToArray() };
            var map = new MapDefinition { Id = "A", Exits =
            [
                new MapExit { X = 0, Width = 16, Height = 16, Destination = "B" },
                new MapExit { X = 144, Width = 16, Height = 16, Destination = "B" },
            ] };
            var network = new MapConnections(new Dictionary<string, string[]> { ["B"] = ["A"] });
            var guide = new MapGuide(map, Vec2.Zero, world, network, _ => true);
            run.Equal(2, guide.Gates.Length, "不同门分别标记");
            guide.Track(new QuestDefinition
            {
                Places = JsonSerializer.Deserialize<JsonElement>("""
                    {"active":{"type":"alternatives","spots":[{"map":"C","x":8,"y":8},{"map":"D","x":8,"y":8}]}}
                    """)
            }, QuestStatus.Active);
            run.Null(guide.Objectives.Single().MapId, "不在无法步行抵达的候选点中任取其一");
            guide.Track(new QuestDefinition(), QuestStatus.Ready);
            run.Null(guide.Objectives.Last().MapId, "没有坐标不生成伪标点");
        });

        run.Case("地点详情：怪物分档按剧情过滤并去重，只列开放出口连接的独立房间", () =>
        {
            var map = new MapDefinition { Id = "town", EnemySpawns = [
                new() { EnemyId = "wolf", TierLevel = 1 }, new() { EnemyId = "wolf", TierLevel = 1 },
                new() { EnemyId = "bear", TierLevel = 10 }],
                Exits = [new() { Destination = "inn" }, new() { Destination = "inn" },
                    new() { Destination = "shop" }, new() { Destination = "other" }] };
            var battle = new BattleContent { Enemies = [new() { Id = "wolf", Name = "狼", Level = 3 },
                new() { Id = "bear", Name = "熊", Level = 12 }] };
            run.Equal(new MapEnemy("熊", 12), MapDetails.RegularEnemies(map, battle, 11, new()).Single());
            run.Equal(new MapEnemy("狼", 3), MapDetails.RegularEnemies(map, battle, 11,
                new(Spawnable: s => s.EnemyId != "bear")).Single());
            run.Equal(0, MapDetails.RegularEnemies(map, battle, 1, new(Spawnable: _ => false)).Length);
            var facilities = MapDetails.IncludeRooms(map, e => e.Destination != "shop",
                id => new MapDefinition { Id = id, Name = id, Exits = id == "other"
                    ? [new() { Destination = "town" }, new() { Destination = "path" }]
                    : [new() { Destination = "town" }] },
                area => area.Id == "town" ? [] : [new MapFacility("旅店", "店主")]).ToArray();
            run.Equal(new MapFacility("旅店", "店主", "inn"), facilities.Single());
        });

        run.Case("区域地图：交付与接取优先于商店、融合，普通人物不标记", () =>
        {
            string? Kind(QuestStatus status, string? behavior = null, bool shop = false, bool fusion = false) =>
                MapGuide.MarkerKind(status, fusion, shop, behavior, false, false);
            run.Equal("交付", Kind(QuestStatus.Ready, shop: true));
            run.Equal("接取", Kind(QuestStatus.Available, fusion: true));
            run.Equal("商店", Kind(QuestStatus.Active, shop: true));
            run.Equal("融合", Kind(QuestStatus.Locked, fusion: true));
            run.Equal("复活", Kind(QuestStatus.Locked, "revive"));
            run.Equal("旅店", Kind(QuestStatus.Locked, "rest"));
            run.Equal("拔剑", Kind(QuestStatus.Locked, "pull-sword"));
            run.Equal("宝箱", MapGuide.MarkerKind(QuestStatus.Active, false, false, null, true, false));
            run.Equal("泉水", MapGuide.MarkerKind(QuestStatus.Active, false, false, null, false, true));
            run.Null(Kind(QuestStatus.Locked));
        });

        run.Case("世界地图：四类地标，按单向出口推荐能减少换图次数的已访问入口", () =>
        {
            var places = WorldTravelCatalog.Places;
            run.Equal(4, places.Select(p => p.Kind).Distinct().Count());
            var camp = places.Single(p => p.Id == "shadow-camp");
            var hall = places.Single(p => p.Id == "shadow-hall");
            var church = places.Single(p => p.Id == "sanctus-church");
            var links = new MapConnections(new Dictionary<string, string[]>
            {
                [camp.EntryMapId] = ["X"], ["X"] = ["goal"], [hall.EntryMapId] = ["goal"],
                ["goal"] = [church.EntryMapId],
            });
            var guide = new MapGuide(new MapDefinition { Id = "here" }, Vec2.Zero, new WorldIndex(), links, _ => true);
            var objective = new MapObjective("测试", false, "goal", null, [], false);
            var visited = new HashSet<string> { church.Id };
            run.Null(guide.SuggestTravel(objective, places, visited));
            visited.Add(camp.Id);
            run.Equal(2, guide.SuggestTravel(objective, places, visited)?.Changes);
            visited.Add(hall.Id);
            run.Equal(hall.Id, guide.SuggestTravel(objective, places, visited)?.Place.Id);
            run.Null(guide.SuggestTravel(objective with { Route = new MapStep(1, "goal") }, places, visited));
            run.Equal(0, guide.SuggestTravel(objective with { MapId = church.EntryMapId }, places, visited)?.Changes);
            run.Null(guide.SuggestTravel(objective with { MapId = "here" }, places, visited));
        });

        run.Case("地图方位：首都、沙漠、兽人沼泽和艾多伦出入口的相对方向", () =>
        {
            var places = WorldTravelCatalog.Places.ToDictionary(place => place.Id);
            void North(string north, string south) =>
                run.True(places[north].WorldY < places[south].WorldY, $"{north} 应在 {south} 北侧");
            void East(string east, string west) =>
                run.True(places[east].WorldX > places[west].WorldX, $"{east} 应在 {west} 东侧");

            // 任务说明 cardinal-summons、44、116、184、208 和各区相邻图的出口。
            North("divine-knights", "imperial-capital");
            North("sanctus-church", "imperial-capital");
            East("sanctus-church", "imperial-capital");
            East("berkel-monastery", "imperial-capital");
            East("old-sanctuary", "arnen-city");
            North("arnen-city", "kamuran-village");
            East("kamuran-village", "hakan-desert");
            East("kamuran-village", "dwarf-tribe");
            North("kamuran-village", "dwarf-tribe");
            North("border-gateway", "pendrik-village");
            East("steel-orc-tribe", "noxious-sanctum");
            North("steel-orc-tribe", "hwagan-canyon");
            North("eldorn-gateway", "piolren-meadows");
            East("eldorn-gateway", "piolren-meadows");
            North("rinoen-village", "eldorn-gateway");
            East("rinoen-village", "eldorn-gateway");
            East("deponin-village", "rinoen-village");
            // 礼堂经北门进首都。荒野南门通卡姆兰村，哈怒恩丛林在修道院西边。
            North("imperial-capital", "shadow-hall");
            North("kamuran-wilds", "kamuran-village");
            East("kamuran-wilds", "hakan-desert");
            East("berkel-monastery", "hanun-forest");
            North("pendrik-village", "land-of-exile");
            East("hwagan-canyon", "fort-of-screams");
            East("ronarck-cliffs", "piolren-meadows");
            East("eldorn-gateway", "ronarck-cliffs");
            North("deponin-village", "oogle-habitat");

            // 任务 362、268、243、247，剧情 303 和万年雪丛林往浓雾森林的西行路线。
            North("drow-soul", "rinoen-village");
            East("drow-soul", "rinoen-village");
            North("snow-crossroad", "drow-soul");
            East("drow-soul", "snow-crossroad");
            East("snow-crossroad", "snow-fey-village");
            East("white-valley", "snow-fey-village");
            North("northern-winds", "white-valley");
            North("mist-village", "eternal-snow");
            East("eternal-snow", "mist-village");

            // 神殿入口向南过冥河，任务 315、365 从宁静平原向东进入领悟之森。
            North("elven-sanctuary", "abyss-gate");
            North("abyss-gate", "afterlife-gate");
            North("afterlife-gate", "rebirth-gate");
            East("elven-sanctuary", "lonely-plains");
            run.Equal(places.Count, places.Values.Select(place => place.MapLabel).Distinct().Count(), "图上简称唯一");
        });

        run.Case("世界旅行：旧档只保留原有传送权限，新入口到访后再解锁", () =>
        {
            string[] original = ["shadow-camp", "sanctus-church", "old-sanctuary", "arnen-city",
                "imperial-capital", "hakan-desert", "kamuran-village", "dwarf-tribe", "border-gateway",
                "pendrik-village", "land-of-exile", "divine-knights", "steel-orc-tribe", "hwagan-canyon",
                "noxious-sanctum", "berkel-monastery", "deponin-village", "rinoen-village",
                "eldorn-gateway", "piolren-meadows"];
            var travel = new WorldTravel();
            travel.RestoreState(new WorldTravelState { Visited = [.. original] });
            run.True(travel.Visited.SetEquals(original));
            foreach (var place in WorldTravelCatalog.Places)
            {
                run.Equal(original.Contains(place.Id), travel.TryResolve(place.Id, out _), place.Name);
                travel.EnterMap(place.EntryMapId, place.EntrySpawn, place.EntryFacing);
            }
            var restored = new WorldTravel();
            restored.RestoreState(travel.CaptureState());
            foreach (var place in WorldTravelCatalog.Places)
            {
                run.True(restored.TryResolve(place.Id, out var landing), place.Name);
                run.Equal(place.EntryMapId, landing.MapId);
                run.Equal(place.EntrySpawn, landing.Position);
                run.Equal(place.EntryFacing, landing.Facing);
            }
        });

        run.Case("世界旅行目录：38 个主要地点通过校验，改坏能报错", () =>
        {
            var places = WorldTravelCatalog.Places;
            run.Equal(38, places.Count, "主线传送地点");
            run.Equal(places.Count, places.Select(place => place.Id).Distinct().Count(), "地点标识唯一");
            run.Equal(places.Count, places.Select(place => place.EntryMapId).Distinct().Count(), "入口地图唯一");

            static bool MapExists(string id) => id != "ghost-map";
            static (int Width, int Height)? Extent(string id) => id == "ghost-map" ? null : (1000, 1000);

            string Break(Action<List<WorldTravelPlace>> mutate)
            {
                var copy = places.ToList();
                mutate(copy);
                try
                {
                    ContentValidation.ValidateWorldTravel(copy, MapExists, Extent);
                    return string.Empty;
                }
                catch (InvalidDataException error)
                {
                    return error.Message;
                }
            }

            run.Equal(string.Empty, Break(_ => { }), "真实目录通过校验");

            run.True(Break(list => list.Add(list[0] with { EntryMapId = "another-map" }))
                    .Contains("地点标识"), "地点标识重复会被拒");
            run.True(Break(list => list[1] = list[1] with { EntryMapId = list[0].EntryMapId })
                    .Contains("入口地图标识"), "两个地点共用一个入口地图会被拒");
            run.True(Break(list => list[0] = list[0] with { EntryMapId = "ghost-map" })
                    .Contains("入口地图缺失"), "入口地图不存在会被拒");
            run.True(Break(list => list[0] = list[0] with { EntrySpawn = new Vec2(1500, 1500) })
                    .Contains("入口出生点超出地图"), "默认出生点越界会被拒");
            run.True(Break(list => list[0] = list[0] with { EntryFacing = "sideways" })
                    .Contains("入口朝向无效"), "朝向不在四个方向会被拒");
            run.True(Break(list => list[0] = list[0] with { WorldX = float.NaN })
                    .Contains("世界地图坐标无效"), "世界坐标 NaN 会被拒");
            run.True(Break(list => list[1] = list[1] with { WorldY = 1.5f })
                    .Contains("世界地图坐标无效"), "世界坐标超出 0..1 会被拒");
        });
    }
}
