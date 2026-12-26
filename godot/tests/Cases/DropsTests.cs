namespace Inotia4.Domain.Tests;

using static TestData;

internal static class DropsTests
{
    public static void Register(Harness run)
    {
        run.Case("掉落目录：合法结构过校验，缺字段与装备池错误要报错", () =>
        {
            var catalog = ParsedDropCatalog();
            run.Equal(2, catalog.Version);

            var broken = DropCatalogNode();
            ((JsonObject)broken).Remove("enemies");
            run.Throws(() => Drops.ParseDrops(
                    JsonDocument.Parse(broken.ToJsonString()).RootElement,
                    DropItems(), ["enemy-slime-1"]),
                "掉落目录版本或结构无效", "enemies 缺失要报错");

            var badPool = DropCatalogNode();
            ((JsonObject)((JsonObject)badPool["pools"]!)["slime"]!)["consumable"] = new JsonArray(
                new JsonObject { ["item"] = "unknown-item", ["weight"] = 1000 });
            run.Throws(() => Drops.ParseDrops(
                    JsonDocument.Parse(badPool.ToJsonString()).RootElement,
                    DropItems(), ["enemy-slime-1"]),
                "随机掉落池无效", "池子里的物品必须存在");
        });

        run.Case("怪物掉落：0 概率槽位不出货，金币槽按等级公式算金额", () =>
        {
            var catalog = ParsedDropCatalog();
            var rewards = Drops.RollEnemyDrops(catalog, "enemy-slime-1", 5, Zero());
            var money = rewards.OfType<Drops.DropReward.MoneyDrop>().Single();
            run.Equal(50, money.Amount);
        });

        run.Case("任务掉落：阈值用 1..99 的闭区间掷点，已达标不再掉", () =>
        {
            var catalog = ParsedDropCatalog();
            var quests = new IReadOnlyList<Drops.QuestDropRequirement>[]
            {
                [new Drops.QuestDropRequirement("slime-jelly", 3, 0)],
            };
            var hit = Drops.RollQuestDrops(catalog, "enemy-slime-1", quests, Zero());
            run.Equal(1, hit.Count, "1 ≤ 阈值 50，命中");

            var done = Drops.RollQuestDrops(catalog, "enemy-slime-1",
                [[new Drops.QuestDropRequirement("slime-jelly", 3, 3)]], Zero());
            run.Equal(0, done.Count, "已经持有够数，不再掉");
        });

        run.Case("景物掉落：按容器等级封顶玩家等级，普通槽成功后抽池子", () =>
        {
            var catalog = ParsedDropCatalog();
            var result = Drops.RollBreakableLoot(catalog, new CharacterStatsCatalog(), "bush", 1, 100, Zero());
            var item = result.Rewards.OfType<Drops.DropReward.ItemDrop>().Single();
            run.Equal("slime-jelly", item.Item);
        });

        run.Case("怪物掉落：装备槽带保底加值必中，品级快照进奖励", () =>
        {
            var catalog = ParsedDropCatalog();
            var result = Drops.RollEnemyLoot(catalog, new CharacterStatsCatalog(), "enemy-slime-1", 5, 5, Zero(),
                options: new Drops.EnemyLootOptions(EquipmentBonus: 10000));
            var item = result.Rewards.OfType<Drops.DropReward.ItemDrop>().Single();
            run.Equal("sword-1", item.Item);
            run.Null(item.Roll);
        });

        run.Case("保底：连败累计、出货清零、首杀只认一次", () =>
        {
            var pity = new LootPity();
            var config = new Drops.PityConfig
            {
                Equipment = new Drops.RatePair { StepPermille = 100, CapPermille = 500 },
                Rare = new Drops.RatePair { StepPermille = 50, CapPermille = 250 },
            };
            pity.RecordEnemy("player", equipment: false, bestRarity: 0, withinWindow: true);
            pity.RecordEnemy("player", equipment: false, bestRarity: 0, withinWindow: true);
            run.Equal(200, pity.EquipmentBonus("player", config));
            run.Equal(100, pity.RareBonus("player", config));

            pity.RecordEnemy("player", equipment: true, bestRarity: 1, withinWindow: true);
            run.Equal(0, pity.EquipmentBonus("player", config), "出了装备清零");
            run.Equal(150, pity.RareBonus("player", config), "稀有度不足 2 只清装备计数，rare 继续累计");

            run.True(pity.TakeBossFirstDefeat("enemy-boss-1"));
            run.False(pity.TakeBossFirstDefeat("enemy-boss-1"), "首杀保底只触发一次");
            var (_, minRarity) = Drops.FirstBossGuarantee(new Drops.PityConfig
            {
                Equipment = config.Equipment,
                Rare = config.Rare,
                BossGuarantee = new Drops.BossGuaranteeConfig { Equipment = true, MinRarity = 2 },
            }, firstDefeat: true);
            run.Equal(2, minRarity);
        });

        run.Case("地面掉落：拾取半径与飞行排除、每图 64 件封顶、快照往返", () =>
        {
            var store = new GroundLootStore();
            store.Add("map-1", 10, 10, [new Drops.DropReward.MoneyDrop(30)]);
            store.Add("map-1", 10, 10, [new Drops.DropReward.ItemDrop("slime-jelly")]);
            store.Add("map-1", 40, 10, [new Drops.DropReward.MoneyDrop(5)]);
            store.Add("map-2", 10, 10, [new Drops.DropReward.MoneyDrop(1)]);
            run.Equal(3, store.ForMap("map-1").Count);
            run.Equal(1, store.ForMap("map-2").Count);

            store.AddFlying("map-1", (0, 0), (10, 10, 2), "gem-1", 500);
            run.Equal(4, store.ForMap("map-1").Count);
            var near = store.CollectNearby("map-1", 10, 10, _ => true);
            run.Equal(2, near.Count, "飞行中的宝石与 30px 外的金币不在附近");

            store.Advance("map-1", 600);
            near = store.CollectNearby("map-1", 10, 10, _ => true);
            run.Equal(1, near.Count, "落地后的宝石可拾");
            run.Equal(1, store.ForMap("map-1").Count, "只剩 30px 外的那枚金币");

            var before = store.CaptureState().NextId;
            store.Add("map-3", 0, 0, Enumerable.Range(0, 66)
                .Select(_ => (Drops.DropReward)new Drops.DropReward.MoneyDrop(1)).ToList());
            run.Equal(64, store.ForMap("map-3").Count);
            run.Equal(before + 3, store.ForMap("map-3")
                .Min(drop => int.Parse(drop.Id["ground-".Length..])), "最早的两件被淘汰");

            store.AddFlying("map-4", (0, 0), (5, 5, 1), "gem-2", 800);
            var state = store.CaptureState();
            var restored = new GroundLootStore();
            restored.RestoreState(state);
            run.Equal(store.ForMap("map-4").Count, restored.ForMap("map-4").Count);
            run.True(restored.ForMap("map-4").Single().Flight is not null, "飞行状态随快照保留");
        });

        run.Case("掉落奖励的 JSON：kind 判别形状固定，往返无损", () =>
        {
            var instance = new ItemInstance { Id = "inst-1", ItemId = "sword-1", Quantity = 1 };
            var roll = new Drops.DropRoll(2, "精良", 12, 4, 1, 0, 1, Sockets: true);
            var options = SaveGameStore.JsonOptions;
            var json = JsonSerializer.Serialize<Drops.DropReward>(
                new Drops.DropReward.ItemDrop("sword-1", instance, roll), options);
            var node = JsonNode.Parse(json)!.AsObject();
            run.Equal("item", (string?)node["kind"]);
            run.Equal("sword-1", (string?)node["item"]);
            run.Equal(1, (int?)node["quantity"]);

            var back = JsonSerializer.Deserialize<Drops.DropReward>(json, options);
            run.True(back is Drops.DropReward.ItemDrop restored && restored.Item == "sword-1" &&
                     restored.Instance!.ItemId == "sword-1" && restored.Roll!.Rarity == 1 && restored.Roll.Sockets);

            var moneyJson = JsonSerializer.Serialize<Drops.DropReward>(new Drops.DropReward.MoneyDrop(30), options);
            run.Equal("money", (string?)JsonNode.Parse(moneyJson)!["kind"]);
            var moneyBack = (Drops.DropReward.MoneyDrop)JsonSerializer.Deserialize<Drops.DropReward>(moneyJson, options)!;
            run.Equal(30, moneyBack.Amount);
        });



        run.Case("职业表：六个职业、默认职业、战斗动作与素材齐全", () =>
        {
            var root = ContentContentRoot();
            if (root is null) return;

            var catalog = JsonSerializer.Deserialize<StoryClassCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "story-classes.json")), SaveGameStore.JsonOptions)!;

            run.Equal(6, catalog.Classes.Length);
            run.Equal("dark-knight", catalog.DefaultClass);
            run.Equal(6, catalog.Classes.Select(info => info.Id).Distinct().Count(), "职业 id 不能重复");
            run.True(catalog.Default is not null, "默认职业要在表里");

            foreach (var info in catalog.Classes)
            {
                run.False(string.IsNullOrEmpty(info.Name), $"{info.Id} 缺名字");
                run.False(string.IsNullOrEmpty(info.Description), $"{info.Id} 缺说明");
                run.Equal(5, info.Attributes.Length, $"{info.Id} 应当有五行初始值");
                run.Equal(1, info.Player.Level, $"{info.Id} 应当从 1 级开局");

                foreach (var clip in new[] { "idle", "walk", "attack" })
                foreach (var direction in new[] { "south", "west", "north", "east" })
                    run.True(info.PlayerActor.Clips.ContainsKey($"{clip}-{direction}"),
                        $"{info.Id} 缺 {clip}-{direction}");

                run.True(info.PreviewActor.Clips.Count > 0, $"{info.Id} 缺预览立绘");

                foreach (var path in new[]
                         {
                             info.Icon, catalog.Background, catalog.Assets.Selected, catalog.Assets.Title,
                             catalog.Assets.Start, catalog.Assets.StartPressed, catalog.Assets.DescriptionTop,
                             catalog.Assets.AttributesTop, catalog.Assets.PanelLeft, catalog.Assets.PanelRight,
                         })
                {
                    run.True(File.Exists(Path.Combine(root, path)), $"素材缺失：{path}");
                }
            }
        });

        run.Case("职业外观：职业战斗动作覆盖同名片段，剧情姿态保留，身份不变", () =>
        {
            static ActorClip Clip(int frames) => new() { FrameWidth = 31, FrameHeight = 41, Frames = frames };

            var storyIdle = Clip(14);
            var classIdle = Clip(12);
            var lieSide = Clip(3);
            var hero = new ActorDefinition
            {
                Id = "kiyan",
                Name = "凯恩",
                Portrait = "kiyan",
                Clips = new Dictionary<string, ActorClip> { ["idle-south"] = storyIdle, ["lie-side"] = lieSide },
            };
            var selected = new StoryClassInfo
            {
                Id = "assassin",
                PlayerActor = new ActorDefinition
                {
                    Id = "battle-assassin",
                    Clips = new Dictionary<string, ActorClip> { ["idle-south"] = classIdle, ["attack-east"] = Clip(7) },
                },
            };

            var merged = StoryClassAppearance.Merge(hero, selected);
            run.Equal("kiyan", merged.Id, "身份仍是主角");
            run.True(ReferenceEquals(merged.Clips["idle-south"], classIdle), "同名片段用职业的");
            run.True(ReferenceEquals(merged.Clips["lie-side"], lieSide), "剧情姿态必须保留");
            run.True(merged.Clips.ContainsKey("attack-east"), "职业独有的动作也要带上");

            // 原定义不能被改（合并返回新对象）。
            run.Equal(2, hero.Clips.Count);
            run.False(hero.Clips.ContainsKey("attack-east"));

            run.True(ReferenceEquals(hero, StoryClassAppearance.Merge(hero, null)));
        });

        run.Case("职业与数值表对齐：每个职业都有基础五维与初始装备", () =>
        {
            var root = ContentContentRoot();
            if (root is null) return;

            var catalog = JsonSerializer.Deserialize<StoryClassCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "story-classes.json")), SaveGameStore.JsonOptions)!;
            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")), SaveGameStore.JsonOptions)!;

            foreach (var info in catalog.Classes)
            {
                run.True(stats.Classes.ContainsKey(info.Id), $"数值表缺职业 {info.Id}");
                run.True(items.StartingEquipment.ContainsKey(info.Id), $"初始装备表缺职业 {info.Id}");
                run.True(items.StartingEquipmentOf(info.Id).Count > 0, $"{info.Id} 的初始装备是空的");
            }
        });



        run.Case("宝箱记录：开箱只记一次、同图重建沿用、换图清空生成记录", () =>
        {
            var visits = new ChestVisits();
            visits.EnterMap("shadow-camp");
            run.Equal(1, visits.Visit);

            var result = visits.Open("shadow-camp", "chest-1", new Vec2(64, 96),
                () => new Drops.ChestOpenResult([new Drops.DropReward.MoneyDrop(5)], ["enemy-ancient-mimic-1"]));
            run.True(result is not null, "第一次开箱要有结果");
            run.True(visits.IsOpened("shadow-camp", "chest-1"), "开过就是开过了");
            run.Null(visits.Open("shadow-camp", "chest-1", new Vec2(64, 96),
                () => new Drops.ChestOpenResult([], [])), "同一个箱子不能再开一次");

            run.Equal(1, visits.Spawns.Count);
            run.Equal("chest:1:shadow-camp:chest-1:0", visits.Spawns[0].Id);
            run.Equal("enemy-ancient-mimic-1", visits.Spawns[0].EnemyId);
            run.False(visits.Spawns[0].Respawn, "宝箱怪只活到本次访问结束");

            visits.EnterMap("shadow-camp");
            run.Equal(1, visits.Visit, "同图不算新访问");
            run.True(visits.IsOpened("shadow-camp", "chest-1"));
            run.Equal(1, visits.Spawns.Count);

            visits.EnterMap("shadow-forest-west");
            run.Equal(2, visits.Visit);
            run.False(visits.IsOpened("shadow-forest-west", "chest-1"));
            run.Equal(0, visits.Spawns.Count);
        });

        run.Case("一次性宝箱：按「地图:实体」跨访问保留，掷点抛错要撤回记录", () =>
        {
            var visits = new ChestVisits();
            visits.EnterMap("mansion");
            run.True(visits.Open("mansion", "chest-a", Vec2.Zero,
                () => new Drops.ChestOpenResult([], []), oneTime: true) is not null);
            run.True(visits.IsOpened("mansion", "chest-a", oneTime: true));

            visits.EnterMap("village");
            visits.EnterMap("mansion");
            run.True(visits.IsOpened("mansion", "chest-a", oneTime: true), "换图往返之后仍算已消耗");
            run.Null(visits.Open("mansion", "chest-a", Vec2.Zero,
                () => new Drops.ChestOpenResult([], []), oneTime: true), "一次性宝箱只能领一次");

            var broken = new ChestVisits();
            broken.EnterMap("mansion");
            run.Throws(() => broken.Open("mansion", "chest-b", Vec2.Zero,
                    () => throw new InvalidOperationException("宝箱掉落规则缺失"), oneTime: true), "宝箱掉落规则缺失");
            run.False(broken.IsOpened("mansion", "chest-b", true), "失败不应留下已消耗记录");
            run.True(broken.Open("mansion", "chest-b", Vec2.Zero,
                () => new Drops.ChestOpenResult([], []), oneTime: true) is not null, "撤回之后还能再开");
        });

        run.Case("进图随机人物：黑店 4/99，古老武器 15/99 且只选一个落点", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var sites = Directory.EnumerateFiles(Path.Combine(root, "content", "maps"), "*.json")
                .SelectMany(path => JsonSerializer.Deserialize<MapDefinition>(File.ReadAllText(path))?.Entities ?? [])
                .ToArray();
            var vendors = sites.Where(site => site.CharacterId == "npc-6").ToArray();
            var swords = sites.Where(site => site.CharacterId == "npc-39").ToArray();
            run.Equal(11, vendors.Length);
            run.Equal(23, swords.Length);
            foreach (var vendor in vendors)
            {
                run.Equal(vendor, ChestPlacement.RollSites([vendor], false, DiceValues(4)).Single());
                run.False(ChestPlacement.RollSites([vendor], false, DiceValues(5)).Any());
                run.False(ChestPlacement.RollSites([vendor], true, DiceValues(1)).Any());
            }
            foreach (var sword in swords)
            {
                run.Equal(sword, ChestPlacement.RollSites([sword], false, DiceValues(15)).Single());
                run.False(ChestPlacement.RollSites([sword], false, DiceValues(16)).Any());
            }

            run.Equal(swords[1], ChestPlacement.RollSites(swords.Take(2), false, DiceValues(1, 99)).Single());
            run.False(ChestPlacement.RollSites(swords, false, DiceValues(16, 1)).Any());
        });

        run.Case("出现判定：1..99 闭区间，优质宝箱没过第二道关就降级", () =>
        {
            MapEntity Chest() => new()
            {
                Id = "improved-chest-1",
                Actor = "improved-treasure-box",
                Appear = new EntityAppearRule { AtMost = 29 },
                Downgrade = new EntityDowngradeRule { AtLeast = 60, Actor = "treasure-box" },
            };

            run.Null(ChestPlacement.RollPlacement(Chest(), DiceValues(30)), "掷出 30 超过 29，这次不摆");
            var appeared = ChestPlacement.RollPlacement(Chest(), DiceValues(29, 60));
            run.True(appeared is not null, "掷出 29 在 29 以内，要出现");
            run.Equal("improved-treasure-box", appeared!.Actor, "第二道关过了还是优质宝箱");

            var downgraded = ChestPlacement.RollPlacement(Chest(), DiceValues(29, 59));
            run.Equal("treasure-box", downgraded!.Actor, "第二道关没过降级成普通宝箱");
            run.Equal("improved-chest-1", downgraded.Id, "降级只换角色，摆放 id 不变");

            var plain = new MapEntity { Id = "merchant-1", Actor = "merchant" };
            run.True(ReferenceEquals(plain, ChestPlacement.RollPlacement(plain, DiceValues(1))));
        });

        run.Case("交互距离：24 像素曼哈顿、矩形间隙档、朝向判定", () =>
        {
            var from = new Vec2(100, 100);
            run.True(ChestReach.NearInteractable(from, new Vec2(124, 100)), "24 像素以内算身边");
            run.False(ChestReach.NearInteractable(from, new Vec2(125, 100)), "25 像素就不算了");

            run.True(ChestReach.NearInteractive(from, new Vec2(164, 100), blocking: true), "间隙 48 → 刚好够得着");
            run.False(ChestReach.NearInteractive(from, new Vec2(165, 100), blocking: true), "间隙 49 → 够不着");
            run.False(ChestReach.NearInteractive(from, new Vec2(164, 100), blocking: false), "非阻挡对象只有 24 像素");

            run.True(ChestReach.FacesTarget(from, "east", new Vec2(140, 100)));
            run.False(ChestReach.FacesTarget(from, "north", new Vec2(140, 100)));
            run.True(ChestReach.FacesTarget(from, "south", new Vec2(100, 140)));
            run.True(ChestReach.FacesTarget(from, "west", new Vec2(60, 110)));
            run.True(ChestReach.FacesTarget(from, "east", new Vec2(100, 100)), "同一格两轴间隙相等，按东西算且 dx=0 视为朝东");
        });

        run.Case("交互范围按碰撞盒分档：人形只认 24 像素，大机关贴着边才够得着", () =>
        {
            var from = new Vec2(100, 100);
            var person = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };

            run.True(ChestReach.NearInteractive(from, new Vec2(124, 100), person), "人形 NPC 正东 24 像素：够得着");
            run.False(ChestReach.NearInteractive(from, new Vec2(125, 100), person), "人形 NPC 25 像素：够不着");
            run.False(ChestReach.NearInteractive(from, new Vec2(164, 100), person), "旧的 48 像素兜底不再命中人形");

            var tall = new CollisionBox { X = -8, Y = -16, Width = 16, Height = 24 };
            run.False(ChestReach.NearInteractive(from, new Vec2(125, 100), tall), "16×24 人形仍是 25 像素够不着");
            run.False(ChestReach.NearInteractive(from, new Vec2(100, 125), tall), "16×24 人形脚下 25 像素也够不着");
            run.False(ChestReach.NearInteractive(new Vec2(100, 60), new Vec2(100, 100), tall), "16×24 人形从上方隔着 40 像素不触发");

            var barricade = new CollisionBox { X = -24, Y = -24, Width = 48, Height = 32 };
            run.True(ChestReach.NearInteractive(from, new Vec2(140, 100), barricade), "48×32 路障侧面贴边（空隙 8）");
            run.False(ChestReach.NearInteractive(from, new Vec2(141, 100), barricade), "离开路障侧面 9 像素");
            run.True(ChestReach.NearInteractive(from, new Vec2(100, 76), barricade), "48×32 路障上方贴边（空隙 8）");
            run.False(ChestReach.NearInteractive(from, new Vec2(100, 75), barricade), "离开路障下沿 9 像素");

            var fence = new CollisionBox { X = -8, Y = -32, Width = 16, Height = 40 };
            run.True(ChestReach.NearInteractive(new Vec2(100, 60), new Vec2(100, 100), fence), "16×40 栅栏从上方贴着顶边也能交互");

            run.True(ChestReach.NearInteractive(from, new Vec2(124, 100), (CollisionBox?)null), "没有碰撞盒时只认 24 像素");
            run.False(ChestReach.NearInteractive(from, new Vec2(125, 100), (CollisionBox?)null), "没有碰撞盒 25 像素就不算");
        });

        run.Case("宝箱掉落：按档位与等级结算，等级越界要报错", () =>
        {
            var catalog = ParsedDropCatalog();
            var stats = new CharacterStatsCatalog();

            var loot = Drops.RollChestLoot(catalog, stats, "ordinary", 5, 5, Zero());
            run.Equal(1, loot.Rewards.Count);
            run.True(loot.Rewards[0] is Drops.DropReward.MoneyDrop, "普通宝箱这一档只有金币");

            run.Throws(() => Drops.RollChestLoot(catalog, stats, "ordinary", 0, 5, Zero()), "宝箱掉落等级无效");
            run.Throws(() => Drops.RollChestLoot(catalog, stats, "boss", 5, 5, Zero()), "宝箱掉落规则缺失");
        });

        run.Case("宝箱记录快照：开启、消耗与宝箱怪随存档往返", () =>
        {
            var visits = new ChestVisits();
            visits.EnterMap("shadow-camp");
            visits.Open("shadow-camp", "chest-1", new Vec2(64, 96),
                () => new Drops.ChestOpenResult([], ["enemy-ancient-mimic-1"]));
            visits.SpawnBreakableEnemies("shadow-camp", "bush-1", ["enemy-bat-1", "enemy-bat-1"], new Vec2(32, 32));
            visits.SpawnEnemy("shadow-camp", "spring-1", "enemy-slime-1", new Vec2(48, 48));

            var state = visits.CaptureState();
            var json = JsonSerializer.Serialize(state, SaveGameStore.JsonOptions);
            var back = new ChestVisits();
            back.RestoreState(JsonSerializer.Deserialize<ChestVisitsState>(json, SaveGameStore.JsonOptions)!);

            run.Equal("shadow-camp", back.MapId);
            run.Equal(1, back.Visit);
            run.True(back.IsOpened("shadow-camp", "chest-1"));
            run.Equal(4, back.Spawns.Count, "宝箱怪 + 两只景物怪 + 泉水怪");
            run.Equal("breakable:1:shadow-camp:bush-1:1", back.Spawns[2].Id);
            run.Equal("spring:1:shadow-camp:spring-1", back.Spawns[3].Id);
        });
    }
}
