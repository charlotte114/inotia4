namespace Inotia4.Domain.Tests;

using static TestData;

internal static class CheckpointsAndMovementTests
{
    public static void Register(Harness run)
    {
        run.Case("检查点：快照与现场隔离，回退拿到记录那一刻的进度", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, _) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Journal = new QuestJournal() };
            session.GainMoney(100);

            var checkpoint = new SessionCheckpoint<WorldSnapshotState>();
            checkpoint.Capture(session, new CheckpointLocation("shadow-camp", 120, 312),
                new WorldSnapshotState
                {
                    Location = new WorldLocationSaved { Map = "shadow-camp", X = 120, Y = 312, Facing = "west" },
                });

            session.SpendMoney(40);
            run.Equal(60, session.Money);

            // peek 给的是深拷贝：外面改它不该污染检查点。
            var peeked = checkpoint.Peek()!;
            peeked.Session.Money = 1;

            checkpoint.Capture(session, new CheckpointLocation("shadow-camp", 200, 300), new WorldSnapshotState());
            var restored = checkpoint.Restore(session)!.Value;
            run.Equal(60, session.Money, "回退到重新记录的那一刻");
            run.Equal(200f, (float)restored.Location.X, "落点跟着最近一次记录");

            checkpoint.Clear();
            run.False(checkpoint.Available);
            run.True(checkpoint.Peek() is null);
        });

        run.Case("检查点：恢复不改掉记录本身，能反复回退到同一刻", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, _) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Journal = new QuestJournal() };
            session.GainMoney(80);

            // Capture 现在直接收下调用方给的状态（不再整份深拷贝，见 SessionCheckpoint.Capture 的注释），
            // 隔离留在 Restore 那一头：恢复出去的对象被玩法改了，检查点本身不能被改。
            var checkpoint = new SessionCheckpoint<WorldSnapshotState>();
            checkpoint.Capture(session, new CheckpointLocation("shadow-camp", 120, 312),
                new WorldSnapshotState
                {
                    Location = new WorldLocationSaved { Map = "shadow-camp", X = 120, Y = 312, Facing = "west" },
                });

            var first = checkpoint.Restore(session)!.Value;
            run.Equal(80, session.Money, "回退到记录那一刻");

            session.SpendMoney(70);
            first.World.Location.X = 999f;
            var second = checkpoint.Restore(session)!.Value;
            run.Equal(80, session.Money, "第二次回退仍是记录那一刻的钱");
            run.Equal(120f, (float)second.Location.X, "落点没有被上一次恢复改掉");
            run.Equal(120f, second.World.Location.X, "世界状态也没有被上一次恢复改掉");
        });

        run.Case("会话事务：中途抛错整份回滚", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, _) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Journal = new QuestJournal() };
            session.GainMoney(50);

            run.Throws(() => session.Transaction(() =>
            {
                session.SpendMoney(30);
                throw new InvalidOperationException("boom");
            }), "boom");
            run.Equal(50, session.Money, "钱要退回去");

            var value = session.Transaction(() =>
            {
                session.SpendMoney(30);
                return 7;
            });
            run.Equal(7, value, "成功时原样返回");
            run.Equal(20, session.Money);
        });

        run.Case("伙伴落点：不叠在主角身上，整盒站在能走到的地方", () =>
        {
            var grid = Grid([
                "................",
                "................",
                "................",
                "................",
                "................",
                "................",
                "................",
                "................",
            ]);

            var box = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };
            var player = new FakeNavActor("player", box, new Vec2(128, 64), party: false);
            var nav = new NavigationWorld("test", grid, () => [player]);

            var landing = PartyPlacement.ChoosePartyLanding(nav, NavigationShape.Of(box), player.Position,
                new NavigationIgnore("ally", Party: true));

            run.True(landing is not null, "空地上必须找得到落点");
            var spot = landing!.Value;
            run.True(MathF.Abs(spot.X - player.Position.X) > 0.01f || MathF.Abs(spot.Y - player.Position.Y) > 0.01f,
                "落点不能和主角重合（主角会挡住伙伴）");
            run.True(nav.TerrainFree(spot), "落点脚点要能站");
            run.True(nav.CanPlaceBody(NavigationShape.Of(box), spot, new NavigationIgnore("ally", Party: true)),
                "落点整盒要放得下");
        });

        run.Case("伙伴落点：被墙围住的空地不算落点，换到走得到的那一侧", () =>
        {
            var grid = Grid([
                ".........",
                ".#######.",
                ".#.....#.",
                ".#.....#.",
                ".#######.",
                ".........",
            ]);

            var box = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };
            var player = new FakeNavActor("player", box, new Vec2(40, 8), party: false);
            var nav = new NavigationWorld("test", grid, () => [player]);

            run.False(nav.TerrainRoute(player.Position, new Vec2(64, 48)), "围栏里的空地走不进去");
            run.True(nav.TerrainRoute(player.Position, new Vec2(40, 88)), "围栏下方是连通的");

            var landing = PartyPlacement.ChoosePartyLanding(nav, NavigationShape.Of(box), player.Position,
                new NavigationIgnore("ally", Party: true));
            run.True(landing is not null, "地图上必须还有落点");
            var spot = landing!.Value;
            var insidePocket = spot.X > 32f && spot.X < 96f && spot.Y > 32f && spot.Y < 64f;
            run.False(insidePocket, "落点不能选在走不进去的围栏里");
            run.True(nav.TerrainFree(spot), "落点脚点要能站");
        });

        run.Case("整组落位：剧情把人摆在主角身上时，主角挤到旁边（evictionsFor）", () =>
        {
            var grid = Grid([
                "................",
                "................",
                "................",
                "................",
                "................",
                "................",
            ]);

            var box = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };
            var player = new FakeNavActor("player", box, new Vec2(128, 64), party: false);
            var npc = new FakeNavActor("npc", box, new Vec2(32, 64), party: false);
            var nav = new NavigationWorld("test", grid, () => [player, npc]);

            var placements = new List<NavigationPlacement>
            {
                new(npc, new Vec2(128, 64)),
                new(player, new Vec2(128, 64)),
            };
            var evicted = nav.EvictionsFor(placements, new HashSet<object> { "player" });

            run.Equal(1, evicted.Count, "只有主角要让位");
            run.Equal("player", evicted[0].Actor.Key, "让位的是主角");
            run.True(evicted[0].Position.X != 128f || evicted[0].Position.Y != 64f, "主角不能留在原地");

            // 让位后的点必须站得住，且整组落位成立。
            var settled = placements
                .Select(p => p.Actor.Key is "player" ? new NavigationPlacement(p.Actor, evicted[0].Position) : p)
                .ToList();
            run.True(nav.CanPlace(NavigationShape.Of(box), evicted[0].Position, player), "主角的新落点要站得住");
            run.True(nav.CanSettleAll(settled), "挤开之后整组落位成立");
        });

        run.Case("整组落位：不在落位表里的现有角色一律让开，权威落位不动", () =>
        {
            var grid = Grid([
                "................",
                "................",
                "................",
                "................",
                "................",
                "................",
            ]);

            var box = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };
            var placed = new FakeNavActor("placed", box, new Vec2(32, 64), party: false);
            var bystander = new FakeNavActor("bystander", box, new Vec2(128, 64), party: false);
            var nav = new NavigationWorld("test", grid, () => [placed, bystander]);

            var placements = new List<NavigationPlacement> { new(placed, new Vec2(128, 64)) };
            var evicted = nav.EvictionsFor(placements);

            run.Equal(1, evicted.Count, "被压住的旁观者要让开");
            run.Equal("bystander", evicted[0].Actor.Key, "让位的是没被登记的那个人");
            run.True(nav.CanPlace(NavigationShape.Of(box), evicted[0].Position, bystander), "让位后的点要站得住");

            bystander.Position = evicted[0].Position;
            run.True(nav.CanPlace(NavigationShape.Of(box), new Vec2(128, 64), placed), "权威落位保持在原地");
        });

        run.Case("整组落位：位置没变的内容实体豁免，队伍单位不豁免（canSettleAll）", () =>
        {
            var grid = Grid([
                "................",
                "................",
                "................",
                "................",
            ]);

            var box = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };
            var crate = new FakeNavActor("crate", box, new Vec2(-20, 64), party: false);
            var ally = new FakeNavActor("ally", box, new Vec2(-20, 64), party: true);
            var nav = new NavigationWorld("test", grid, () => [crate, ally]);

            run.True(nav.CanSettleAll([new NavigationPlacement(crate, new Vec2(-20, 64))]),
                "内容实体位置没变：就算压在地图外也放行");
            run.False(nav.CanSettleAll([new NavigationPlacement(ally, new Vec2(-20, 64))]),
                "队伍单位位置没变也要整盒成立");
            run.False(nav.CanPlaceAll([new NavigationPlacement(crate, new Vec2(-20, 64))]),
                "canPlaceAll 不豁免：整组重放会判它非法");
        });

        run.Case("增益着色：颜色矩阵按帧取色，叠加层保持 0→0", () =>
        {
            var colors = new[]
            {
                new BuffColor { Red = 100, Green = 0, Blue = 0 },
                new BuffColor { Red = 0, Green = 50, Blue = 0 },
            };

            var first = StatusColorRules.Matrix(colors, 0);
            run.Equal(1f - 100f / 255f, first[0], "红通道按颜色压暗");
            run.Equal(100f, first[4], "红的偏移就是颜色值");
            run.Equal(1f, first[6], "绿通道这一帧没被动过");
            run.Equal(0f, first[9], "绿的偏移这一帧是 0");

            var second = StatusColorRules.Matrix(colors, 1);
            run.Equal(1f, second[0], "第二帧红通道不压暗");
            run.Equal(50f, second[9], "第二帧换成绿的偏移");
            run.Equal(1f - 50f / 255f, second[6], "第二帧绿通道压暗");

            // 叠加／滤色的层以黑色为单位元：矩阵必须保持 0 → 0。
            var additive = StatusColorRules.Matrix(colors, 0, hitFlash: false, blackBackdrop: true);
            run.Equal(1f + 100f / 255f, additive[0], "叠加层按增益量提亮");
            run.Equal(0f, additive[4], "叠加层不能有偏移（否则黑背景被抬起来）");
            run.Equal(0f, additive[3], "叠加层的 alpha 系数是 0");
            run.Equal(1f, additive[18], "alpha 本身透传");

            // 受击闪白：GRP_SetGamma(50) 把系数减半、偏移加上 128 倍原系数。
            var flash = StatusColorRules.Matrix(colors, 0, hitFlash: true);
            run.Equal((1f - 100f / 255f) * 0.5f, flash[0], "闪白把系数减半");
            run.Equal(100f + 128f * (1f - 100f / 255f), flash[4], "闪白把偏移抬到一半灰");

            var identity = StatusColorRules.Matrix([], 0);
            run.Equal(1f, identity[0], "空颜色是恒等矩阵");
            run.Equal(0f, identity[4], "恒等矩阵没有偏移");
        });

        run.Case("剧情姿态名单：前缀匹配，行走与待机不算姿态", () =>
        {
            run.Equal(14, StoryPoses.Names.Length, "名单是 14 个姿态");
            run.True(StoryPoses.IsPose("cry-west"), "姿态的定向片段算姿态");
            run.True(StoryPoses.IsPose("fall-down-south"), "带连字符的姿态名也要认");
            run.True(StoryPoses.IsPose("skill-2-north"), "skill-2 也在名单里");
            run.False(StoryPoses.IsPose("idle-south"), "待机不是姿态");
            run.False(StoryPoses.IsPose("walk-east"), "行走不是姿态");
            run.False(StoryPoses.IsPose("attack-north"), "普攻不是姿态");
            run.False(StoryPoses.IsPose("cry"), "光有姿态名没有朝向不算片段");
        });

        run.Case("导航：同阵营不挡路，主角与敌人会挡住人", () =>
        {
            var grid = Grid([
                "........",
                "........",
                "........",
                "........",
            ]);

            var box = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };
            var player = new FakeNavActor("player", box, new Vec2(64, 32), party: false);
            var ally = new FakeNavActor("ally", box, new Vec2(64, 32 + 24), party: true);
            var enemy = new FakeNavActor("enemy", box, new Vec2(64 + 24, 32), party: false);
            var nav = new NavigationWorld("test", grid, () => [player, ally, enemy]);
            var shape = NavigationShape.Of(box);

            run.False(nav.CanPlaceBody(shape, player.Position), "主角的位置放不下第二个人");
            run.False(nav.CanPlaceBody(shape, enemy.Position), "敌人的位置也占着");
            run.True(nav.CanPlaceBody(shape, ally.Position, new NavigationIgnore("ally-2", Party: true)),
                "伙伴的位置对另一个伙伴是空的（同阵营不占位）");
            run.True(nav.CanPlaceBody(shape, new Vec2(20, 20)), "空地放得下");
        });

        run.Case("对白逐字：24 毫秒出 2 个字，余数留到下一次", () =>
        {
            var typed = new TypeProgress();
            typed.Reset();

            run.Equal(0, typed.Advance(23, 100), "23 毫秒还没到一档");
            run.Equal(0, typed.Revealed);

            run.Equal(2, typed.Advance(1, 100), "满 24 毫秒出 2 个字");
            run.Equal(2, typed.Revealed);

            // 一次跨三档 → 6 个字；多出来的半档留到下一次，不能攒进这个字里。
            run.Equal(6, typed.Advance(24 * 3 + 12, 100), "三档 6 个字");
            run.Equal(8, typed.Revealed);
            run.Equal(0, typed.Advance(11, 100), "余下 11 毫秒不够一档");

            typed.Reset();
            run.Equal(4, typed.Advance(1000, 4), "总数封顶");
            run.Equal(4, typed.Revealed);
            run.Equal(0, typed.Advance(1000, 4), "到顶之后不再推进");

            typed.Reset();
            run.Equal(0, typed.Advance(1000, 0), "空句子不出字");

            typed.Reset();
            typed.Advance(23, 100);
            typed.Complete(100);
            run.Equal(100, typed.Revealed, "补全到结尾");
            typed.Reset();
            run.Equal(0, typed.Revealed, "重开一句从 0 开始");
        });

        run.Case("剧情运行表：身份、序号、游标、状态与快照", () =>
        {
            var table = new StoryRunTable();

            var firstRun = table.Begin("event-41", "start", "event-41", "event-41");
            run.Equal("run-1", firstRun.Id, "第一条运行按序号起名");
            run.Equal("event-41@1", firstRun.Occurrence, "实例键是事件 id 加序号");
            run.Equal("running", table.StatusOf("event-41"));
            run.Equal("idle", table.StatusOf("event-99"), "没跑过的事件是 idle");

            table.MoveTo("event-41", "second");
            run.Equal("second", table.Current?.Node, "游标跟着节点走");

            table.Waiting(true);
            run.Equal("waiting", table.StatusOf("event-41"));
            table.Complete();
            run.Equal("waiting", table.StatusOf("event-41"), "等待中不结账");

            table.Waiting(false);
            run.Equal("running", table.StatusOf("event-41"), "战斗接上后回到 running");
            table.Complete();
            run.Equal("completed", table.StatusOf("event-41"));
            run.Equal("event-41", string.Join(',', table.CompletedEvents));

            table.Begin("event-41", "start", "event-41", "event-41");
            run.Equal("run-2", table.Current?.Id, "第二次是新的一条运行");
            run.Equal("event-41@2", table.Current?.Occurrence);
            run.Equal("running", table.StatusOf("event-41"), "还在演就是 running，不看已完成名单");

            var snapshot = table.Capture();
            var restored = new StoryRunTable();
            restored.Restore(snapshot);
            run.Equal(table.Sequence, restored.Sequence, "序号跟着快照走");
            run.Equal("running", restored.StatusOf("event-41"));
            run.Equal("start", restored.Current?.Node, "游标跟着快照走");
            run.Equal("event-41", string.Join(',', restored.CompletedEvents));

            run.Throws(() => restored.Restore(new StoryRunSnapshot
            {
                Runs = [new StoryRunEntry { Id = "run-1", Status = "running" },
                        new StoryRunEntry { Id = "run-1", Status = "running" }],
                Sequence = 1,
            }), "剧情运行标识无效");
            run.Throws(() => restored.Restore(new StoryRunSnapshot
            {
                Runs = [new StoryRunEntry { Id = "run-1", Status = "flying" }],
                Sequence = 1,
            }), "剧情运行状态无效");

            restored.Restore(null);
            run.Equal(0, restored.Sequence);
            run.Equal("idle", restored.StatusOf("event-41"));
        });

        run.Case("剧情游标随存档往返：读档从那个节点接着演", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Party = party, Journal = new QuestJournal() };
            session.StoryCursor = new StoryCursorState
            {
                Script = "event-41", Node = "second", EventId = "event-41", EncounterId = "event-41:second:battle",
            };

            var summary = SaveGameStore.SaveSummary(session, "shadow-camp", "黑暗骑士团营地", "黑暗骑士", "p.png");
            var json = JsonSerializer.Serialize(
                SaveGameStore.CaptureSaveGame(session, null, summary), SaveGameStore.JsonOptions);
            run.True(json.Contains("\"storyCursor\""), "存档里带上剧情游标");

            var game = JsonSerializer.Deserialize<SaveGame>(json, SaveGameStore.JsonOptions)!;
            run.Equal("second", game.Session.StoryCursor?.Node, "节点进了存档");
            run.Equal("event-41:second:battle", game.Session.StoryCursor?.EncounterId, "挂着的遭遇也进了存档");

            var (freshHero, freshParty) = ReadParty(root, "dark-knight");
            var fresh = new Session
            {
                Bag = freshHero.Bag, Hero = freshHero, Party = freshParty, Journal = new QuestJournal(),
            };
            SaveGameStore.RestoreSaveGame(fresh, game);
            run.Equal("event-41", fresh.ConsumePendingStoryCursor()?.EventId, "读档后取得到游标");
            run.Null(fresh.ConsumePendingStoryCursor(), "续播只发生一次");

            var legacy = JsonNode.Parse(json)!.AsObject();
            legacy["format"] = 39;
            legacy["session"]!.AsObject().Remove("storyCursor");
            var upgraded = SavedGameUpgrades.Upgrade(
                JsonSerializer.Deserialize<SaveGame>(legacy.ToJsonString(), SaveGameStore.JsonOptions)!);
            run.Equal(SaveGameStore.SaveFormat, upgraded.Format, "39 版旧档能读");
            run.Null(upgraded.Session.StoryCursor, "旧档按没有演到一半处理");
        });

        run.Case("暗影猎手手动走位解除埋伏和狙击，持续移动时速度逐步恢复", () =>
        {
            var battle = ReadBattle(FindContentRoot() ?? throw new Exception("找不到 public/content"));
            var ambush = battle.Skills["ambush"].Action?.CombatUnits?.OfType<BuffCombatUnit>().Single().Ranks[0]
                ?? throw new Exception("缺少埋伏增益");
            var sniping = battle.Skills["sniping"].ReactionsByRank?[0]?.OfType<SnipingReaction>().Single().Buff
                ?? throw new Exception("缺少狙击增益");
            var conditions = new CombatConditions();
            foreach (var id in new[] { "hero", "ally" })
                conditions.ApplyBuff(id, "ambush", ambush.Strength, ambush.Effect);
            conditions.ApplyBuff("hero", sniping.Key, sniping.RankPriority, sniping.Effect);
            run.Equal(260, conditions.Attribute("hero", "physicalDamageRate", 0));
            run.Equal(170, conditions.Attribute("hero", "criticalRate", 0));
            run.Equal(4, conditions.Attribute("hero", "attackRangeBonusUnits", 0));

            conditions.BreakAmbushOnMove("hero", battle.StatusAttackBuffs);
            run.False(conditions.HasState("hero", "ambush"));
            run.True(conditions.CanAutoApproach("hero"));
            run.Equal(0, conditions.Attribute("hero", "physicalDamageRate", 0));
            run.Equal(0, conditions.Attribute("hero", "criticalRate", 0));
            run.Equal(0, conditions.Attribute("hero", "attackRangeBonusUnits", 0));
            run.True(conditions.HasState("ally", "ambush"), "不影响其他角色");

            foreach (var expected in new[] { 250, 500, 750, 1000 })
            {
                conditions.BreakAmbushOnMove("hero", battle.StatusAttackBuffs);
                run.Equal(expected, conditions.Attribute("hero", "moveSpeed", 1000));
                conditions.Update(15 * CombatClock.LogicFrameMs);
            }
            run.Null(conditions.BuffLifetimeFrames("hero", "ambush-recovery"));
            conditions.Update(12000);
            conditions.BreakAmbushOnMove("ally", battle.StatusAttackBuffs);
            run.Equal(1000, conditions.Attribute("ally", "moveSpeed", 1000), "自然到期后移动不减速");
        });

        run.Case("移动速度折算：水面减半、属性缩放、只在末尾取整", () =>
        {
            const double playerSpeed = 8.0 * 1000.0 / 60.0;

            run.Equal(133f, MovementSpeedRule.Apply(playerSpeed, 1, 1000, false), "岸上按基准速度");
            run.Equal(66f, MovementSpeedRule.Apply(playerSpeed, 1, 1000, true), "水格减半");
            run.Equal(33f, MovementSpeedRule.Apply(playerSpeed, 1, 500, true), "属性减半再踩水");
            run.Equal(266f, MovementSpeedRule.Apply(playerSpeed, 2, 1000, false), "GM 倍率直接相乘");

            run.Equal(15f, MovementSpeedRule.Apply(7.5, 1, 2000, false), "只在末尾向零截断一次");
            run.Equal(0f, MovementSpeedRule.Apply(playerSpeed, 1, -100, false), "负倍率夹到 0");
            run.Equal(0f, MovementSpeedRule.Apply(0, 1, 1000, true), "零基准仍是零");

            run.Equal(150f, MovementSpeedRule.Apply(100, 1, 1000, false, SprintRule.SpeedMultiplier), "疾跑 1.5 倍");
            run.Equal(75f, MovementSpeedRule.Apply(100, 1, 1000, true, SprintRule.SpeedMultiplier),
                "疾跑后踩水仍照常减半");
            run.Equal(22f, MovementSpeedRule.Apply(7.5, 1, 2000, false, SprintRule.SpeedMultiplier),
                "疾跑也只在末尾向零截断一次：7.5×2×1.5=22.5→22");
            run.Equal(200f, MovementSpeedRule.Apply(playerSpeed, 1, 1000, false, SprintRule.SpeedMultiplier),
                "基准速度 133.33 的 1.5 倍是 200（截断只做一次）");
        });

        run.Case("疾跑范围：主动怪照到就挡，被动怪不挡，盯着队伍的人挡", () =>
        {
            var player = new Vec2(0f, 0f);
            run.True(SprintRule.Allowed(player, []), "没有敌人就能跑");

            run.True(SprintRule.Allowed(player,
                    [new SprintThreat(new Vec2(0f, 0f), 5, ActivelyHunts: false, TargetsParty: false, Hostile: true)]),
                "被动怪就在身边也不挡");
            run.False(SprintRule.Allowed(player,
                    [new SprintThreat(new Vec2(8f, 0f), 1, ActivelyHunts: true, TargetsParty: false, Hostile: true)]),
                "主动怪进入察觉范围（边界格也算）就挡");
            run.True(SprintRule.Allowed(player,
                    [new SprintThreat(new Vec2(16f, 0f), 1, ActivelyHunts: true, TargetsParty: false, Hostile: true)]),
                "主动怪在察觉范围外不挡");
            run.False(SprintRule.Allowed(player,
                    [new SprintThreat(new Vec2(320f, 0f), 1, ActivelyHunts: false, TargetsParty: true, Hostile: true)]),
                "被动怪正盯着队伍时，离得再远也挡");
            run.True(SprintRule.Allowed(player,
                    [new SprintThreat(new Vec2(0f, 0f), 5, ActivelyHunts: true, TargetsParty: true, Hostile: false)]),
                "自己阵营的召唤物不算敌人");
        });

        run.Case("疾跑门控：按下时安全才起跑，被打断后必须松开重按", () =>
        {
            var gate = new SprintGate();

            gate.Update(true, true);
            run.True(gate.Sprinting, "安全时按下起跑");

            gate.Update(true, false);
            run.False(gate.Sprinting, "敌人进入范围就停");

            gate.Update(true, true);
            run.False(gate.Sprinting, "还按着时不会自动续跑");

            gate.Update(false, true);
            gate.Update(true, true);
            run.True(gate.Sprinting, "松开再按且安全才重新起跑");

            gate.Update(false, true);
            run.False(gate.Sprinting, "松开即停");

            gate.Update(true, false);
            run.False(gate.Sprinting, "不安全时按下不起跑");

            gate.Update(true, true);
            run.False(gate.Sprinting, "这次按住期间中途变安全也不自动起跑");
        });
    }
}
