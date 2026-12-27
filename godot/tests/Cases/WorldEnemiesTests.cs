namespace Inotia4.Domain.Tests;

using static TestData;

internal static class WorldEnemiesTests
{
    public static void Register(Harness run)
    {
        run.Case("敌人数值：等级换算、取整口径与经验修正", () =>
        {
            var bat = EnemyDef("enemy-bat-1", 5, 120, 10, defense: 5);
            var stats = EnemyStatsCalculator.Calculate(bat, new EnemyStatsOptions(PlayerLevel: 1));

            run.Equal(5, stats.Level);
            run.False(stats.SceneLevel, "内容里有等级就不算关卡等级");
            run.Equal(120, stats.MaxHealth);
            run.Equal(10, stats.PhysicalAttack);
            run.Equal(60, stats.HitBase, "命中基值 = 等级×4+40");
            run.Equal(15, stats.EvasionBase, "闪避基值 = 等级+10");
            run.Equal(900, stats.HitRate, "(60×1000+20000)/(60+5+35) + 0 + 100");
            run.Equal(174, stats.EvasionRate, "1000 - (5000×5+1000000)/(25+15+1200)");
            run.Equal(30, stats.PhysicalResistance, "1000×5/(5+20×8)");
            run.Equal(220, stats.BaseExperience, "物攻×10 + 生命上限");
            run.Equal(308, stats.Experience, "主角 1 级、敌人 5 级：+4 档");
        });

        run.Case("敌人数值：队伍人数与精英系数", () =>
        {
            var bat = EnemyDef("enemy-bat-1", 5, 120, 10, defense: 5);

            var party = EnemyStatsCalculator.Calculate(bat,
                new EnemyStatsOptions(PartySize: 2, PlayerLevel: 1));
            run.Equal(144, party.MaxHealth, "两人队：生命 ×1.2");
            run.Equal(12, party.PhysicalAttack, "两人队：物攻 ×1.2");
            run.Equal(246, party.Experience, "经验 ×0.8 后再按等级差修正");

            var elite = EnemyStatsCalculator.Calculate(bat, new EnemyStatsOptions(Elite: true));
            run.Equal(432, elite.MaxHealth, "精英：生命 ×3.6");
            run.Equal(12, elite.PhysicalAttack, "精英：物攻 ×1.2");

            var noLevel = EnemyStatsCalculator.Calculate(EnemyDef("enemy-bush-1", null, 1, 0),
                new EnemyStatsOptions(SceneLevel: 7));
            run.True(noLevel.SceneLevel, "内容没写等级时按关卡等级标记");
            run.Equal(7, noLevel.Level);
        });

        run.Case("敌人数值：越界参数要报错", () =>
        {
            var bat = EnemyDef("enemy-bat-1", 5, 120, 10);
            run.Throws(() => EnemyStatsCalculator.Calculate(bat, new EnemyStatsOptions(Level: 0)), "怪物等级");
            run.Throws(() => EnemyStatsCalculator.Calculate(bat, new EnemyStatsOptions(Level: 108)), "怪物等级");
            run.Throws(() => EnemyStatsCalculator.Calculate(bat, new EnemyStatsOptions(PartySize: 4)), "队伍人数");
            run.Throws(() => EnemyStatsCalculator.Calculate(bat, new EnemyStatsOptions(PlayerLevel: 106)), "主角等级");
        });

        run.Case("敌人名册：登记、改血、换站位与快照往返", () =>
        {
            var roster = new EnemyRoster();
            var bat = EnemyDef("enemy-bat-1", 3, 100, 10);

            var placed = roster.PlaceEnemy("enemy-bat-1", 10, 20);
            run.Equal("enemy-1", placed.Key, "实例键按序号分配");
            run.Equal(1, roster.Enemies.Count);

            roster.MoveEnemy(placed.Key, 30, 40);
            run.Equal(30f, roster.Enemies[0].X);

            var snapshot = roster.EnemySnapshot(placed.Key, bat, playerLevel: 1);
            run.Equal(100, snapshot!.MaxHealth);
            run.Equal(100, snapshot.Health, "没写过血量就按上限");

            roster.SetEnemyHealth(placed.Key, 40, bat);
            run.Equal(40, roster.EnemySnapshot(placed.Key, bat)!.Health);
            roster.SetEnemyHealth(placed.Key, 9999, bat);
            run.Equal(100, roster.EnemySnapshot(placed.Key, bat)!.Health, "血量要夹到上限");

            var state = roster.CaptureState();
            var other = new EnemyRoster();
            other.RestoreState(state);
            run.Equal(1, other.Enemies.Count);
            run.Equal(100, other.EnemySnapshot(placed.Key, bat)!.Health, "快照带得回当前血量（已被夹到上限）");

            other.RemoveEnemy(placed.Key);
            run.Equal(0, other.Enemies.Count);
        });

        run.Case("档位选择：按主角等级取最高不超出的档", () =>
        {
            WorldSpawn Tier(string id, int tier) => new(id, $"enemy-{id}", 0, 0, tier);

            var raw = new[] { Tier("a", 5), Tier("b", 5), Tier("c", 43), Tier("d", 94) };
            run.Equal(2, WorldEnemyRules.SelectMapSpawns(raw, [], 1).Count, "1 级取最低档");
            run.Equal("c", WorldEnemyRules.SelectMapSpawns(raw, [], 43)[0].Id);
            run.Equal("d", WorldEnemyRules.SelectMapSpawns(raw, [], 100)[0].Id);

            var quest = WorldEnemyRules.SelectMapSpawns(raw, [], 1,
                new MapSpawnSelectionOptions(new HashSet<string> { "enemy-d" }));
            run.True(quest.Any(spawn => spawn.Id == "d"), "任务敌人要保留");

            // 选中档在当前剧情下全不可生成时，只回退到更低的一档。
            var fallback = WorldEnemyRules.SelectMapSpawns(raw, [], 43,
                new MapSpawnSelectionOptions(null, spawn => spawn.Id == "a"));
            run.Equal(2, fallback.Count, "回退到更低一档时，那一档的槽整批补上");
            run.True(fallback.All(spawn => spawn.Id is "a" or "b"));
        });

        run.Case("世界名册：档位、可破坏物替换与宝箱怪都在同一份名单里", () =>
        {
            var session = new Session();
            session.EnterMap("test-map", new Vec2(0, 0), "south");

            var mapSpawns = new[]
            {
                new EnemySpawn { Id = "s1", EnemyId = "enemy-bat-1", X = 10, Y = 10, TierLevel = 5, BreakableEligible = true },
                new EnemySpawn { Id = "s2", EnemyId = "enemy-bat-1", X = 20, Y = 20, TierLevel = 5 },
                new EnemySpawn { Id = "s3", EnemyId = "enemy-bat-1", X = 30, Y = 30, TierLevel = 40 },
            };

            var roster = new WorldEnemyRoster(session, "test-map", mapSpawns, [], heroLevel: 1,
                breakableSpawn: "jar", random: () => 0.01);

            run.Equal(2, roster.Spawns.Count, "1 级只取 5 档的两个槽");
            run.Equal(2, roster.Enemies.Count, "名册成员与刷怪点一致");
            run.Equal("enemy-jar-1", roster.Source("s1")!.EnemyId, "可破坏物槽换成本图的罐子怪");
            run.Equal("enemy-bat-1", roster.Source("s2")!.EnemyId, "不可替换的槽保持原怪");

            session.Chests.SpawnEnemy("test-map", "spring-1", "enemy-bat-1", new Vec2(50, 50));
            var (added, removed) = roster.Refresh();
            run.Equal(1, added.Count, "宝箱怪进名单");
            run.Equal(0, removed.Count);
            run.True(roster.Spawns.Any(spawn => spawn.Id.StartsWith("spring:")), "生成记录也在刷怪点里");
        });

        run.Case("世界名册：击败后从名单撤下，复活计时到了再回来", () =>
        {
            var session = new Session();
            session.EnterMap("test-map", new Vec2(0, 0), "south");

            var mapSpawns = new[] { new EnemySpawn { Id = "s1", EnemyId = "enemy-bat-1", X = 10, Y = 10 } };
            var roster = new WorldEnemyRoster(session, "test-map", mapSpawns, [], heroLevel: 1, breakableSpawn: null);
            run.Equal(1, roster.Enemies.Count);

            session.MarkEnemyDefeated("s1", respawn: true);
            var (added, removed) = roster.Refresh();
            run.Equal(0, added.Count);
            run.Equal(1, removed.Count, "死掉的怪要撤下");
            run.Equal("s1", removed[0]);

            session.Advance(Session.DefaultEnemyRespawnMs);
            var again = roster.Refresh();
            run.Equal(1, again.Added.Count, "计时到了重新上场");
            run.Equal("s1", again.Added[0].Key);
        });

        run.Case("世界名册：同帧撤下多只、复活和读档后不会改写之前的变化清单", () =>
        {
            var session = new Session();
            session.EnterMap("field", new Vec2(0, 0), "south");
            var roster = new WorldEnemyRoster(session, "field",
                [new EnemySpawn { Id = "a", EnemyId = "bat" }, new EnemySpawn { Id = "b", EnemyId = "bat" }],
                [], heroLevel: 1, breakableSpawn: null);
            var before = roster.CaptureState();
            session.MarkEnemyDefeated("a", respawn: true);
            session.MarkEnemyDefeated("b", respawn: false);
            var defeated = roster.Refresh();
            run.Equal("a,b", string.Join(",", defeated.Removed));
            run.Equal(0, roster.Enemies.Count);
            session.Advance(Session.DefaultEnemyRespawnMs - 1);
            run.Equal(0, roster.Refresh().Added.Count);
            session.Advance(1);
            var returned = roster.Refresh();
            run.Equal("a", returned.Added.Single().Key);
            roster.RestoreState(before);
            run.Equal("b", roster.Refresh().Removed.Single());
            run.Equal("a,b", string.Join(",", defeated.Removed));
            run.Equal("a", returned.Added.Single().Key);
            run.Equal(0, roster.Refresh().Added.Count);
        });

        run.Case("敌人死亡状态：一次性生成点永久不回，换图也不清", () =>
        {
            var session = new Session();
            session.EnterMap("first-map", new Vec2(0, 0), "south");
            var once = Spawn("once", respawn: false);
            var normal = Spawn("normal");

            run.True(session.CanSpawnEnemy(once));
            session.MarkEnemyDefeated("once", respawn: false);
            session.MarkEnemyDefeated("normal", respawn: true);
            run.False(session.CanSpawnEnemy(once));
            run.False(session.CanSpawnEnemy(normal));

            session.EnterMap("another-map", new Vec2(0, 0), "south");
            run.False(session.CanSpawnEnemy(once), "永久死亡跨图保留");
            run.True(session.CanSpawnEnemy(normal), "普通怪的死亡计时随换图清掉");

            var state = new SessionState
            {
                Enemies = new Dictionary<string, EnemyState>
                {
                    ["once"] = new() { Health = 0, DeadPermanently = true },
                    ["normal"] = new() { Health = 12, DeadUntilMs = 60000 },
                },
            };
            var json = JsonSerializer.Serialize(state, SaveGameStore.JsonOptions);
            var back = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
            run.True(back.Enemies["once"].DeadPermanently);
            run.Equal(12, back.Enemies["normal"].Health);
            run.Equal(60000L, back.Enemies["normal"].DeadUntilMs);

            var legacy = JsonSerializer.Deserialize<SessionState>("""{"Money":0}""", SaveGameStore.JsonOptions)!;
            run.Equal(0, legacy.Enemies.Count, "旧档没有 enemies 字段就按空表");
        });

        run.Case("剧情世界：登记副本顶掉静态副本，过场副本只活一次访问", () =>
        {
            var world = new StoryWorldState();
            var baseList = new[]
            {
                new MapEntity { Id = "npc-1", Actor = "guard", X = 10f, Y = 20f, CharacterId = "char-1" },
                new MapEntity { Id = "npc-2", Actor = "guard", X = 30f, Y = 40f, CharacterId = "char-2" },
            };

            world.Apply(new TravelCommand(new StoryLocation { Map = "map-a", X = 0f, Y = 0f }));
            run.Equal(1, world.Visit, "第一次转场就是第 1 次访问");

            world.Apply(new PlaceCommand(new StoryEntityState
            {
                Id = "quest-npc-located-char-1", Map = "map-a", Actor = "guard", CharacterId = "char-1",
                Authority = PlacementAuthority.Registered, X = 50f, Y = 60f,
            }));

            var projected = world.ProjectEntities("map-a", baseList);
            run.Equal(2, projected.Count, "登记副本顶掉静态副本后仍是两个人物");
            run.Equal(50f, projected.First(entity => entity.CharacterId == "char-1").X, "位置按登记副本");
            run.Equal("npc-2", projected.Single(entity => entity.CharacterId == "char-2").Id);
            run.True(world.IsPlaced("quest-npc-located-char-1"));
            run.False(world.IsPlaced("npc-1"), "静态摆放不算剧情登记");

            world.Apply(new PlaceCommand(new StoryEntityState
            {
                Id = "story-temp", Map = "map-a", Actor = "guard", CharacterId = "char-3",
                X = 1f, Y = 2f,
            }, VisitScope: true));
            run.True(world.ProjectEntities("map-a", []).Any(entity => entity.Id == "story-temp"));
            world.Apply(new TravelCommand(new StoryLocation { Map = "map-b", X = 0f, Y = 0f }));
            run.False(world.ProjectEntities("map-a", []).Any(entity => entity.Id == "story-temp"),
                "换图后过场副本作废");

            var ahead = new StoryWorldState();
            ahead.Apply(new TravelCommand(new StoryLocation { Map = "map-a", X = 0f, Y = 0f }));
            ahead.Apply(new PlaceCommand(new StoryEntityState
            {
                Id = "story-ahead", Map = "map-b", Actor = "guard", CharacterId = "char-4", X = 5f, Y = 6f,
            }, VisitScope: true));
            ahead.Apply(new TravelCommand(new StoryLocation { Map = "map-b", X = 0f, Y = 0f }));
            run.Equal(2, ahead.Visit);
            run.True(ahead.ProjectEntities("map-b", []).Any(entity => entity.Id == "story-ahead"),
                "提前为下一张图摆的过场人物进图时在位");
        });

        run.Case("剧情世界：remove-character 与 actor-visibility 挡住静态副本", () =>
        {
            var world = new StoryWorldState();
            world.Apply(new TravelCommand(new StoryLocation { Map = "map-a", X = 0f, Y = 0f }));

            var baseList = new[]
            {
                new MapEntity { Id = "npc-1", Actor = "guard", X = 10f, Y = 20f, CharacterId = "char-1" },
                new MapEntity { Id = "npc-2", Actor = "merchant", X = 30f, Y = 40f, CharacterId = "char-2" },
            };

            world.Apply(new RemoveCharacterCommand("char-1", "map-a", true));
            var afterRemove = world.ProjectEntities("map-a", baseList);
            run.False(afterRemove.Any(entity => entity.CharacterId == "char-1"), "静态副本被挡住");
            run.True(afterRemove.Any(entity => entity.CharacterId == "char-2"));
            run.False(world.ActorVisible("map-a", "guard", "char-1"));

            // 重新登记要撤销这条标记，否则重新登场的人物永远不出现。
            world.Apply(new PlaceCommand(new StoryEntityState
            {
                Id = "quest-npc-located-char-1", Map = "map-a", Actor = "guard", CharacterId = "char-1",
                X = 12f, Y = 22f, Authority = PlacementAuthority.Registered,
            }));
            run.True(world.ActorVisible("map-a", "guard", "char-1"), "重新登记撤销不在场标记");
            run.True(world.ProjectEntities("map-a", baseList).Any(entity => entity.CharacterId == "char-1"));

            world.Apply(new ActorVisibilityCommand("map-a", "merchant", "char-2", false));
            var hidden = world.ProjectEntities("map-a", baseList);
            run.False(hidden.Any(entity => entity.CharacterId == "char-2"));
            world.Apply(new ActorVisibilityCommand("map-a", "merchant", "char-2", true));
            run.True(world.ProjectEntities("map-a", baseList).Any(entity => entity.CharacterId == "char-2"));

            run.True(world.Visible("quest-npc-located-char-1"));
            world.Apply(new ToggleEntityCommand("hide", "quest-npc-located-char-1"));
            run.False(world.Visible("quest-npc-located-char-1"));
            world.Apply(new ToggleEntityCommand("show", "quest-npc-located-char-1"));
            run.True(world.Visible("quest-npc-located-char-1"));
            world.Apply(new ToggleEntityCommand("remove", "quest-npc-located-char-1"));
            run.False(world.Visible("quest-npc-located-char-1"));
            run.False(world.ProjectEntities("map-a", baseList)
                .Any(entity => entity.Id == "quest-npc-located-char-1"));
        });

        run.Case("剧情世界：敌人禁用、换位与按名移除", () =>
        {
            var world = new StoryWorldState();
            world.Apply(new TravelCommand(new StoryLocation { Map = "map-a", X = 0f, Y = 0f }));

            run.True(world.EnemyAvailable("map-a", "enemy-bat-1"));
            run.True(world.EnemyAvailable("map-b", "enemy-bat-1"), "按图禁用只影响那一张图");
            world.Apply(new EnemyAvailabilityCommand("map-a", "enemy-bat-1", false));
            run.False(world.EnemyAvailable("map-a", "enemy-bat-1"));
            world.Apply(new EnemyAvailabilityCommand("map-a", "enemy-bat-1", true));
            run.True(world.EnemyAvailable("map-a", "enemy-bat-1"));

            world.Apply(new EnemyLocationCommand("enemy-bat-1",
                new StoryLocation { Map = "map-a", X = 12f, Y = 34f }));
            var spawns = world.EnemySpawns("map-a");
            run.Equal(1, spawns.Count);
            run.Equal("story-located-enemy-bat-1", spawns[0].Id, "剧情落点有自己的稳定 id");
            run.Equal(12f, spawns[0].X);
            run.Equal(0, world.EnemySpawns("map-b").Count, "落点按图归属");

            world.Apply(new EnemyLocationCommand("enemy-bat-1", null));
            run.Equal(0, world.EnemySpawns("map-a").Count, "落点可以撤销");

            world.Apply(new RemoveEnemyCommand("enemy-bat-1", "map-a", true));
            run.Equal(1, world.PendingEnemyRemovals.Count);
            run.Equal("enemy-bat-1", world.PendingEnemyRemovals[0].EnemyId);
            run.True(world.PendingEnemyRemovals[0].All);
            world.ConsumeEnemyRemovals();
            run.Equal(0, world.PendingEnemyRemovals.Count, "取走之后清空");

            run.Throws(() => world.Apply(new PlaceCommand(new StoryEntityState
            {
                Id = "", Map = "map-a", Actor = "guard", X = 1f, Y = 1f,
            })), "剧情角色位置无效", "缺 id 的登记要当场报错");
        });

        run.Case("剧情世界：出口、旗标、选择、外观与队伍状态", () =>
        {
            var world = new StoryWorldState();
            var exit = new MapExit
            {
                X = 0f, Y = 0f, Width = 16f, Height = 16f, Destination = "map-b", Spawn = new MapPoint(),
            };

            run.True(world.ExitEnabled("map-a", exit), "没被关过的出口是开的");
            world.Apply(new ExitCommand(StoryWorldState.StoryExitId("map-a", exit), false));
            run.False(world.ExitEnabled("map-a", exit));
            world.Apply(new ExitCommand(StoryWorldState.StoryExitId("map-a", exit), true));
            run.True(world.ExitEnabled("map-a", exit));

            run.False(world.HasFlag("met-earl"));
            world.Apply(new FlagCommand("met-earl", true));
            run.True(world.HasFlag("met-earl"));
            world.Apply(new FlagCommand("met-earl", false));
            run.False(world.HasFlag("met-earl"));

            run.Equal(null, world.Choice("ask"));
            world.Apply(new ChoiceCommand("ask", "yes"));
            run.Equal("yes", world.Choice("ask"));
            run.Equal("yes", world.ChoiceValues()["ask"]);

            run.Equal("guard", world.ActorAppearance("guard"), "没换过外观就是自己");
            world.Apply(new ActorAppearanceCommand("guard", "guard-alt"));
            run.Equal("guard-alt", world.ActorAppearance("guard"));

            world.Apply(new PartyBuffCommand("shield", 3));
            run.Equal(1, world.PendingPartyBuffs.Count);
            run.Equal(3, world.PendingPartyBuffs[0].Strength);
            world.ConsumePartyBuffs(1);
            run.Equal(0, world.PendingPartyBuffs.Count, "取走之后清空");

            var revision = world.Revision;
            world.Apply(new FlagCommand("another", true));
            run.True(world.Revision > revision);
        });

        run.Case("剧情世界：遭遇战状态与非法快照", () =>
        {
            var world = new StoryWorldState();
            world.Apply(new EncounterCommand(new StoryEncounter
            {
                Id = "enc-1", Map = "map-a", DefinitionId = "boss-1",
                Spawns = [new StoryEncounterSpawn { Id = "s1", EnemyId = "enemy-bat-1", X = 1f, Y = 2f }],
            }));
            run.Equal(0, world.ActiveEncounters.Count, "刚建好的遭遇还没开打");
            world.Apply(new EncounterResultCommand("enc-1", "active"));
            run.Equal(1, world.ActiveEncounters.Count);
            run.Equal("active", world.EncounterStatuses()["enc-1"].Status);
            world.Apply(new EncounterResultCommand("enc-1", "won"));
            run.Equal(0, world.ActiveEncounters.Count);

            run.Throws(() => world.Apply(new EncounterResultCommand("enc-1", "lost")),
                "剧情遭遇结果冲突", "已经判过的遭遇不能改判");
            run.Throws(() => world.Apply(new EncounterCommand(new StoryEncounter
            {
                Id = "enc-1", Map = "map-a",
                Spawns = [new StoryEncounterSpawn { Id = "s1", EnemyId = "enemy-bat-1", X = 0f, Y = 0f }],
            })), "剧情遭遇实例已经存在");
            run.Throws(() => world.Apply(new EncounterResultCommand("missing", "won")),
                "剧情遭遇不存在");

            run.Throws(() => new StoryWorldState().RestoreState(new StoryWorldSnapshot { MapVisit = -1 }),
                "剧情地图访问版本无效", "负的访问号要拒绝");
            run.Throws(() => new StoryWorldState().RestoreState(new StoryWorldSnapshot
            {
                Encounters = [new StoryEncounter { Id = "enc-2", Map = "", Spawns = [] }],
            }), "剧情遭遇快照无效", "缺地图的遭遇要拒绝");
            run.Throws(() => new StoryWorldState().RestoreState(new StoryWorldSnapshot
            {
                Entities = [new StoryEntityState { Id = "e1", Facing = "northeast" }],
            }), "剧情角色快照朝向无效");
        });

        run.Case("剧情世界：快照 JSON 往返", () =>
        {
            var world = new StoryWorldState();
            world.Apply(new TravelCommand(new StoryLocation { Map = "map-a", X = 4f, Y = 8f, Facing = "east" }));
            world.Apply(new FlagCommand("met-earl", true));
            world.Apply(new ChoiceCommand("ask", "yes"));
            world.Apply(new ActorAppearanceCommand("guard", "guard-alt"));
            world.Apply(new PartyBuffCommand("shield", 3));
            world.Apply(new PlaceCommand(new StoryEntityState
            {
                Id = "quest-npc-located-char-1", Map = "map-a", Actor = "guard", CharacterId = "char-1",
                X = 50f, Y = 60f, Facing = "north", Authority = PlacementAuthority.Registered,
            }));
            world.Apply(new EnemyLocationCommand("enemy-bat-1",
                new StoryLocation { Map = "map-a", X = 12f, Y = 34f }, NoRespawn: true));
            world.Apply(new RemoveEnemyCommand("enemy-bat-2", null, false));

            var json = JsonSerializer.Serialize(world.CaptureState(), SaveGameStore.JsonOptions);
            var copy = new StoryWorldState();
            copy.RestoreState(JsonSerializer.Deserialize<StoryWorldSnapshot>(json, SaveGameStore.JsonOptions)!);

            run.Equal(world.Visit, copy.Visit, "访问号往返");
            run.Equal("map-a", copy.CurrentLocation!.Map);
            run.Equal("east", copy.CurrentLocation.Facing);
            run.True(copy.HasFlag("met-earl"));
            run.Equal("yes", copy.Choice("ask"));
            run.Equal("guard-alt", copy.ActorAppearance("guard"));
            run.Equal(1, copy.PendingPartyBuffs.Count);
            run.Equal("north", copy.Entity("quest-npc-located-char-1")!.Facing);
            run.Equal(1, copy.EnemySpawns("map-a").Count);
            run.Equal(false, copy.EnemySpawns("map-a")[0].Respawn, "不刷新的落点往返后仍是 false");
            run.Equal(1, copy.PendingEnemyRemovals.Count);
            run.False(copy.PendingEnemyRemovals[0].All);
            var reprojected = copy.ProjectEntities("map-a", []);
            run.Equal(1, reprojected.Count, "重投影只剩快照里登记的那一个");
            run.Equal("quest-npc-located-char-1", reprojected[0].Id);

            var legacy = JsonSerializer.Deserialize<SessionState>("""{"Money":0}""", SaveGameStore.JsonOptions)!;
            run.Equal(null, legacy.StoryWorld, "旧档缺 storyWorld 就是空");
        });

        run.Case("进图条件摆放：条件成立才摆，且只活一次访问", () =>
        {
            const string json = """
            {
              "start": { "map": "map-a", "x": 0, "y": 0, "actor": "kiyan" },
              "scripts": {},
              "quests": [],
              "mapEntryPlacements": [
                { "id": "entry-1", "characterId": "char-1", "actor": "guard", "map": "map-a",
                  "x": 10, "y": 20, "facing": "east",
                  "condition": { "type": "flag", "flag": "luna-here" } }
              ]
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            run.Equal(1, campaign.EntryPlacements.Count, "进图摆放要解析出来");
            run.Equal("east", campaign.EntryPlacements[0].Facing, "facing 也要解析");

            var session = new Session { Journal = new QuestJournal(campaign) };
            session.MapEntryPlacements = campaign.EntryPlacements;

            void Travel(string map) => session.StoryWorld.Apply(
                new TravelCommand(new StoryLocation { Map = map, X = 0f, Y = 0f }));

            Travel("map-a");
            session.EnterMap("map-a", new Vec2(0f, 0f), "south");
            run.Equal(null, session.StoryWorld.Entity("entry-1"), "条件不成立就不摆");

            session.Journal!.SetFlag("luna-here", true);
            Travel("map-b");
            session.EnterMap("map-b", new Vec2(0f, 0f), "south");
            Travel("map-a");
            session.EnterMap("map-a", new Vec2(0f, 0f), "south");
            var placed = session.StoryWorld.Entity("entry-1");
            run.True(placed is not null, "条件成立后进图要摆出来");
            run.Equal(session.StoryWorld.Visit, placed!.MapVisit, "记成当前访问号");
            run.Equal("east", placed.Facing);

            Travel("map-b");
            run.False(session.StoryWorld.ProjectEntities("map-a", []).Any(entity => entity.Id == "entry-1"),
                "换图后进图人物失效");
        });

        run.Case("剧本 waitEncounter：落成遭遇实例写进剧情世界，结果回填后才续走", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "prep",
                  "nodes": [
                    {
                      "id": "prep",
                      "presentation": [],
                      "commands": [],
                      "exit": {
                        "type": "waitEncounter",
                        "encounter": {
                          "id": "battle",
                          "map": "declared-map",
                          "mapFromStage": true,
                          "status": "prepared",
                          "spawns": [
                            { "id": "enemy-0", "enemyId": "enemy-bat-1", "x": 10, "y": 20 },
                            { "id": "enemy-1", "enemyId": "enemy-bat-1", "x": 30, "y": 40 }
                          ]
                        },
                        "outcomes": {
                          "won": { "script": "s", "node": "won" },
                          "lost": { "script": "s", "node": "lost" }
                        }
                      }
                    },
                    { "id": "won", "presentation": [{ "type": "dialogue", "text": "赢了" }], "commands": [], "exit": { "type": "end" } },
                    { "id": "lost", "presentation": [{ "type": "dialogue", "text": "输了" }], "commands": [], "exit": { "type": "end" } }
                  ]
                }
              }
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var world = new StoryWorldState();
            var director = new StoryDirector(campaign, new QuestJournal(), worldSink: new WorldStateSink(world));
            director.CurrentMap = "stage-map";
            director.Start("s");

            var step = director.Next();
            run.Equal(StoryStepKind.Encounter, step.Kind);
            run.Equal("s:prep:battle", step.Encounter!.Id, "实例 id＝剧本:节点:内容 id");
            run.Equal("battle", step.Encounter.DefinitionId, "内容里的 id 留着，重播也认得同一场战斗");
            run.Equal("stage-map", step.Encounter.Map, "mapFromStage 落到当前地图");
            run.Equal(2, step.Encounter.Spawns.Count);

            var encounter = world.Encounter("s:prep:battle")!;
            run.Equal("active", encounter.Status, "登记成 active，名册才会把怪布到场上");
            run.Equal("stage-map", encounter.Map);

            run.True(director.ResolveEncounter(true), "配了 won 分支就要接上");
            run.Equal("won", world.Encounter("s:prep:battle")!.Status, "结果写回剧情世界");
            run.Equal("赢了", StoryType.Text(director.Next().Item, "text"));
        });

        run.Case("剧本遭遇没有结果分支时判负也不卡住", () =>
        {
            const string json = """
            {
              "scripts": {
                "s": {
                  "entry": "prep",
                  "nodes": [
                    {
                      "id": "prep",
                      "presentation": [],
                      "commands": [],
                      "exit": {
                        "type": "waitEncounter",
                        "encounter": { "id": "battle", "map": "m", "spawns": [] },
                        "outcomes": {}
                      }
                    }
                  ]
                }
              }
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var world = new StoryWorldState();
            var director = new StoryDirector(campaign, new QuestJournal(), worldSink: new WorldStateSink(world));
            director.Start("s");
            run.Equal(StoryStepKind.Encounter, director.Next().Kind);

            run.False(director.ResolveEncounter(false), "没配 lost 就不能假装接上了");
            run.True(director.PendingEncounterId is null, "挂起的遭遇要放掉，否则下一场会被顶掉");
            // 结果仍然写回：遭遇状态必须离场，否则名册会一直挂着这场战斗的怪。
            run.Equal("lost", world.Encounter("s:prep:battle")!.Status);
        });

        run.Case("东部祭坛：封印守护者落在实际地下城，离开后撤下", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            const string dungeon = "sealed-dungeon-1-3-3275afd4";
            var world = new StoryWorldState();
            world.Apply(new TravelCommand(new StoryLocation { Map = dungeon }));
            var journal = new QuestJournal(campaign);
            var director = new StoryDirector(campaign, journal, worldSink: new WorldStateSink(world))
                { CurrentMap = dungeon };
            director.Start("event-373");
            while (director.Next().Kind == StoryStepKind.Presentation) { }

            // 原包 eventdata 28661 在 0x0d0b 放出角色 369，28667 接取任务 326。
            run.Equal(QuestStatus.Active, journal.StatusOf("quest-326"));
            var guard = world.EnemySpawns(dungeon).Single();
            run.Equal("enemy-elf-seal-protector-1", guard.EnemyId);
            run.True(guard.X == 216 && guard.Y == 184 && guard.Respawn == false);
            run.Equal(0, world.EnemySpawns("shadow-camp").Count);
            world.Apply(new TravelCommand(new StoryLocation { Map = "shadow-camp" }));
            run.Equal(0, world.EnemySpawns(dungeon).Count);
        });

        run.Case("东部祭坛：守护者战封住西北两门，恢复现场后仍封闭，击败后全部开放", () =>
        {
            const string dungeon = "sealed-dungeon-1-3-3275afd4";
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            var map = JsonSerializer.Deserialize<MapDefinition>(File.ReadAllText(
                Path.Combine(root, "content", "maps", dungeon + ".json"))) ?? throw new InvalidDataException();
            var world = new StoryWorldState();
            world.Apply(new TravelCommand(new StoryLocation { Map = dungeon }));
            var journal = new QuestJournal(campaign);
            var director = new StoryDirector(campaign, journal, worldSink: new WorldStateSink(world))
                { CurrentMap = dungeon };
            run.Equal(6, map.Exits.Length);
            run.True(map.Exits.All(exit => world.ExitEnabled(dungeon, exit)));
            director.Start("event-373");
            while (director.Next().Kind == StoryStepKind.Presentation) { }

            // 原包 eventdata 28668–28671 摆放西口的四块透明巨石，28796–28798 解除两处封锁。
            var state = world.CaptureState();
            var rocks = state.Entities.Where(e => e.Map == dungeon && e.CharacterId == "npc-303").ToList();
            run.Equal(4, rocks.Count);
            run.True(rocks.All(e => e.X == 8 && e.MapVisit == world.Visit && world.Visible(e.Id)));
            run.True(rocks.Select(e => e.Y).Order().SequenceEqual(new float?[] { 344, 360, 376, 392 }));
            run.True(map.Exits.All(exit => !world.ExitEnabled(dungeon, exit)));

            var json = JsonSerializer.Serialize(state, SaveGameStore.JsonOptions);
            world.RestoreState(JsonSerializer.Deserialize<StoryWorldSnapshot>(json, SaveGameStore.JsonOptions)
                ?? throw new InvalidDataException());
            run.True(map.Exits.All(exit => !world.ExitEnabled(dungeon, exit)));
            var guardian = world.EnemySpawns(dungeon).Single();
            new QuestTracker(campaign, journal).ReportDefeat(guardian.EnemyId);
            run.Equal(QuestStatus.Ready, journal.StatusOf("quest-326"));
            director.Start("event-374");
            while (director.Next().Kind == StoryStepKind.Presentation) { }
            run.Equal(QuestStatus.Completed, journal.StatusOf("quest-326"));
            run.True(rocks.All(e => !world.Visible(e.Id)));
            run.True(map.Exits.All(exit => world.ExitEnabled(dungeon, exit)));
        });

        run.Case("剧本换幕：开演前的敌人落点使用新舞台，指定地图的命令保持原样", () =>
        {
            const string json = """
            {"scripts":{"test":{"entry":"first","nodes":[
              {"id":"first","presentation":[{"type":"stage","map":"placeholder","mapFromWorld":true}],
               "commands":[{"type":"world","command":{"kind":"enemy-location","mapFromStage":true,
                   "enemyId":"scout","location":{"map":"placeholder","x":8,"y":8}}}],
               "exit":{"type":"next","target":{"script":"test","node":"second"}}},
              {"id":"second","presentation":[{"type":"stage","map":"castle"}],
               "commands":[
                 {"type":"world","command":{"kind":"enemy-location","mapFromStage":true,"enemyId":"guard","location":{"map":"placeholder","x":8,"y":24}}},
                 {"type":"world","command":{"kind":"enemy-location","enemyId":"other","location":{"map":"forest","x":8,"y":24}}}],
               "exit":{"type":"end"}}
            ]}}}
            """;
            var campaign = JsonSerializer.Deserialize<CampaignContent>(json) ?? throw new InvalidDataException();
            var world = new StoryWorldState();
            var director = new StoryDirector(campaign, worldSink: new WorldStateSink(world))
                { CurrentMap = "village", StageMap = "old" };
            director.Start("test");
            run.Equal("scout", world.EnemySpawns("village").Single().EnemyId);
            director.Next();
            director.Next();
            run.Equal("guard", world.EnemySpawns("castle").Single().EnemyId);
            run.Equal("other", world.EnemySpawns("forest").Single().EnemyId);
        });

        run.Case("礼堂：院长退场前的位置不再生成第二名战斗敌人", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            var encounter = campaign.Scripts["event-119"].Nodes.Single(n => n.Exit.Type == "waitEncounter")
                .Exit.Encounter.Deserialize<StoryEncounter>(SaveGameStore.JsonOptions)
                ?? throw new InvalidDataException("缺少礼堂遭遇战");
            // 原包 eventdata 14694 退场，14696 重新出场，14703 在新位置发起战斗。
            var abbot = encounter.Spawns.Single();
            run.Equal("enemy-mutated-abbot-1", abbot.EnemyId);
            run.True(abbot.X == 152 && abbot.Y == 248, "只保留坐标字段 2319 的战斗位置");
        });

        run.Case("读档续上遭遇后，已触发但没播出的首领剧情只能由原生成点补接", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            const string map = "hall-of-abyss-f7a501f5";
            const string battle = "event-336:done:event-336-battle";
            const string boss = "enemy-alexander-2";
            var hit = new Session.EnemySource(battle + ":enemy-0", map, 248, 232);
            var journal = new QuestJournal(campaign);
            journal.RestoreEvents(new StoryEventState { Started = ["event-336", "event-337"] });
            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Journal = journal, Bag = hero.Bag, Hero = hero, Party = party };
            session.EnterMap(map, new Vec2(248, 232), "south");
            session.StoryWorld.Apply(new EncounterCommand(new StoryEncounter
            {
                Id = battle, Map = map, Status = "active",
                Spawns = [new StoryEncounterSpawn { Id = "enemy-0", EnemyId = boss }],
            }));
            var director = new StoryDirector(campaign, journal, session: session);
            run.True(director.HealthChanged(boss, 1, 0, 100, hit).ScriptId is null, "未续上战斗");
            run.True(director.Resume(new StoryCursorState
            {
                Script = "event-336", Node = "done", EventId = "event-336", EncounterId = battle,
            }, out _));
            run.True(director.HealthChanged(boss, 1, 0, 100, hit with { Id = "other" }).ScriptId is null);
            run.True(director.HealthChanged(boss, 1, 0, 100, hit with { Map = "other" }).ScriptId is null);
            run.True(director.HealthChanged(boss, 90, 80, 100, hit).ScriptId is null);
            run.Equal("event-337", director.HealthChanged(boss, 1, 0, 100, hit).ScriptId);
            journal.MarkEventDone("event-337");
            run.False(director.HealthChanged(boss, 1, 0, 100, hit).Handled, "已播完的阶段不再接管");
        });

        run.Case("首领转阶段只撤下本场指定的敌人，剩余敌人仍须正常清场", () =>
        {
            var session = new Session();
            session.EnterMap("test-map", new Vec2(0, 0), "south");
            session.StoryWorld.Apply(new EncounterCommand(new StoryEncounter
            {
                Id = "s:prep:battle",
                DefinitionId = "battle",
                Map = "test-map",
                Status = "active",
                Spawns =
                [
                    new StoryEncounterSpawn { Id = "enemy-0", EnemyId = "enemy-bat-1", X = 10, Y = 10 },
                    new StoryEncounterSpawn { Id = "enemy-1", EnemyId = "enemy-bat-1", X = 20, Y = 20 },
                ],
            }));

            var roster = new WorldEnemyRoster(session, "test-map", [], [], heroLevel: 1, breakableSpawn: null,
                story: new StoryWorldEnemyWorld(session.StoryWorld));

            const string key = "s:prep:battle:enemy-0";
            run.False(roster.WithdrawForStory("s:prep:other", key, "enemy-bat-1"));
            run.False(roster.WithdrawForStory("s:prep:battle", key, "enemy-other"));
            run.False(roster.WithdrawForStory("s:prep:battle", "enemy-0", "enemy-bat-1"));
            run.True(roster.WithdrawForStory("s:prep:battle", key, "enemy-bat-1"));
            run.False(roster.WithdrawForStory("s:prep:battle", key, "enemy-bat-1"), "不能二次退场");
            run.True(session.EnemyVitals(key).DeadPermanently);
            run.Equal(0, roster.Refresh().Added.Count, "剧情撤下后不能立即重刷");
            run.Equal("s:prep:battle:enemy-1", roster.Enemies.Single().Key);
            run.Equal(0, roster.CompletedEncounters.Count);
            session.MarkEnemyDefeated("s:prep:battle:enemy-1", respawn: false);
            run.Equal("s:prep:battle", roster.CompletedEncounters.Single().Id);
        });

        run.Case("名册：剧情遭遇按实例 id 上场，全灭才算打完", () =>
        {
            var session = new Session();
            session.EnterMap("test-map", new Vec2(0, 0), "south");
            session.StoryWorld.Apply(new EncounterCommand(new StoryEncounter
            {
                Id = "s:prep:battle",
                DefinitionId = "battle",
                Map = "test-map",
                Status = "active",
                Spawns =
                [
                    new StoryEncounterSpawn { Id = "enemy-0", EnemyId = "enemy-bat-1", X = 10, Y = 10 },
                    new StoryEncounterSpawn { Id = "enemy-1", EnemyId = "enemy-bat-1", X = 20, Y = 20 },
                ],
            }));

            var roster = new WorldEnemyRoster(session, "test-map", [], [], heroLevel: 1, breakableSpawn: null,
                story: new StoryWorldEnemyWorld(session.StoryWorld));

            run.Equal(2, roster.Spawns.Count, "遭遇的怪都进刷怪点");
            run.True(roster.Spawns.All(spawn => spawn.Id.StartsWith("s:prep:battle:")), "生成点 id 带实例前缀");
            run.False(roster.Spawns[0].Respawn, "遭遇怪是一次性的，打完不再刷");
            run.Equal(2, roster.Enemies.Count);
            run.Equal(0, roster.CompletedEncounters.Count, "还站着就不算打完");

            session.MarkEnemyDefeated("s:prep:battle:enemy-0", respawn: false);
            var first = roster.Refresh();
            run.Equal(1, first.Removed.Count, "死掉的撤下");
            run.Equal(0, roster.CompletedEncounters.Count, "还剩一只就不算打完");

            session.MarkEnemyDefeated("s:prep:battle:enemy-1", respawn: false);
            roster.Refresh();
            run.Equal(1, roster.CompletedEncounters.Count, "全灭即打完");

            session.StoryWorld.Apply(new EncounterResultCommand("s:prep:battle", "won"));
            roster.Refresh();
            run.Equal(0, roster.Spawns.Count, "打完的遭遇不再往场上布怪");
            run.Equal(0, roster.CompletedEncounters.Count);
        });

        run.Case("永恒之森：安葬只移除交互的那具尸体，不能重复计数", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var campaign = JsonSerializer.Deserialize<CampaignContent>(File.ReadAllText(
                Path.Combine(root, "content", "campaign.json"))) ?? throw new InvalidDataException();
            const string quest = "quest-261";
            const string map = "eternal-forest-7-1bc06bd6";
            const string actor = "story-fey-s-body-240d653d";
            var journal = new QuestJournal(campaign);
            journal.Book.InstallTrustedState(new QuestBookState
            {
                Quests = [KeyValuePair.Create(quest, new QuestProgress { Status = QuestStatus.Active })],
                RunningQuestIds = [quest],
            });
            var session = new Session { Journal = journal };
            session.StoryWorld.Apply(new TravelCommand(new StoryLocation { Map = map, X = 0, Y = 0 }));
            session.EnterMap(map, new Vec2(0, 0), "south");
            var director = new StoryDirector(campaign, journal, session: session);
            for (var i = 0; i < 8; i++)
            {
                var source = new Session.EnemySource($"elf-{i}", map, 16 * i, 32);
                var enemy = i % 2 == 0 ? "enemy-elves-wrath-1" : "enemy-elven-archer-wrath-1";
                run.True(director.HealthChanged(enemy, 100, i % 2 == 0 ? 30 : 0, 100, source).Handled);
            }
            for (var i = 0; i < 8; i++)
            {
                var instance = $"quest-target:elf-{i}";
                run.True(session.StoryWorld.Visible(instance));
                run.True(session.Interact(actor, instance, "npc-435"));
                run.True(session.StoryWorld.Entity(instance)?.Removed == true);
                run.False(session.Interact(actor, instance, "npc-435"));
                run.Equal(i + 1, journal.GoalCount(quest, "objective"));
            }
            run.Equal(QuestStatus.Ready, journal.StatusOf(quest));
        });

        run.Case("名册：被捕捉的生成点不算清场", () =>
        {
            var campaign = new CampaignContent
            {
                Quests =
                [
                    new QuestDefinition
                    {
                        Id = "quest-capture",
                        Goals = [new QuestGoal { Id = "objective", Kind = "interact", Target = "npc-a", Quantity = 1 }],
                        TargetChanges =
                        [
                            new QuestTargetChange { Goal = "objective", EnemyId = "enemy-bat-1", Actor = "npc-a" },
                        ],
                    },
                ],
            };
            var journal = new QuestJournal(campaign);
            journal.Book.InstallTrustedState(new QuestBookState
            {
                Quests = [KeyValuePair.Create("quest-capture", new QuestProgress { Status = QuestStatus.Active })],
                RunningQuestIds = ["quest-capture"],
            });

            var session = new Session { Journal = journal };
            session.EnterMap("test-map", new Vec2(0, 0), "south");
            session.StoryWorld.Apply(new EncounterCommand(new StoryEncounter
            {
                Id = "s:prep:battle",
                DefinitionId = "battle",
                Map = "test-map",
                Status = "active",
                Spawns =
                [
                    new StoryEncounterSpawn { Id = "enemy-0", EnemyId = "enemy-bat-1", X = 10, Y = 10 },
                    new StoryEncounterSpawn { Id = "enemy-1", EnemyId = "enemy-bat-1", X = 20, Y = 20 },
                ],
            }));

            var roster = new WorldEnemyRoster(session, "test-map", [], [], heroLevel: 1, breakableSpawn: null,
                story: new StoryWorldEnemyWorld(session.StoryWorld));

            run.True(session.WeakenQuestTarget("enemy-bat-1",
                new Session.EnemySource("s:prep:battle:enemy-0", "test-map", 10, 10)), "第一只换成捕捉目标");
            run.True(session.WeakenQuestTarget("enemy-bat-1",
                new Session.EnemySource("s:prep:battle:enemy-1", "test-map", 20, 20)), "第二只换成捕捉目标");
            run.True(session.EnemyVitals("s:prep:battle:enemy-0").Capture is not null, "源生成点带 capture");
            run.False(roster.WithdrawForStory("s:prep:battle", "s:prep:battle:enemy-0", "enemy-bat-1"),
                "捕捉目标还等玩家交互，不能当成首领退场");
            run.Equal(0, roster.CompletedEncounters.Count, "被剧情接走的生成点不算清场");
        });
    }
}
