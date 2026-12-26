namespace Inotia4.Domain.Tests;

using static TestData;

internal static class ContentValidationTests
{
    public static void Register(Harness run)
    {
        run.Case("内容形状校验：世界与地图的字段名、尺幅与标识", () =>
        {
            JsonObject Hero() => new()
            {
                ["id"] = "hero",
                ["name"] = "主角",
                ["description"] = "",
                ["clips"] = new JsonObject(),
                ["portrait"] = null,
            };
            JsonObject World() => new()
            {
                ["version"] = 1,
                ["maps"] = new JsonArray(new JsonObject
                {
                    ["id"] = "m1", ["name"] = "测试图", ["file"] = "content/maps/m1.json",
                }),
                ["actors"] = new JsonObject { ["hero"] = Hero() },
                ["portraits"] = new JsonObject(),
                ["props"] = new JsonArray(),
            };
            JsonObject Map() => new()
            {
                ["id"] = "m1",
                ["name"] = "测试图",
                ["width"] = 32,
                ["height"] = 32,
                ["tileSize"] = 16,
                ["columns"] = 2,
                ["rows"] = 2,
                ["blocked"] = new JsonArray(false, false, false, false),
                ["ground"] = "assets/ground.png",
                ["canopy"] = "assets/canopy.png",
                ["features"] = new JsonArray(),
                ["entities"] = new JsonArray(),
                ["exits"] = new JsonArray(),
            };

            WorldShape.ValidateWorld(World());
            WorldShape.ValidateMap(Map(), "m1");

            run.Throws(() =>
            {
                var world = World();
                world.Remove("version");
                WorldShape.ValidateWorld(world);
            }, "world.version", "缺必填字段");
            run.Throws(() =>
            {
                var world = World();
                world["versoin"] = 1;
                WorldShape.ValidateWorld(world);
            }, "world.versoin: 未定义字段", "字段名敲错");
            run.Throws(() =>
            {
                var map = Map();
                map["width"] = "32";
                WorldShape.ValidateMap(map, "m1");
            }, "map.m1.width", "尺寸写成字符串");

            // 可选字段：缺省可以，乱写不行——「缺键」与「显式 null」必须分开判。
            run.Throws(() =>
            {
                var world = World();
                ((JsonObject)world["actors"]!["hero"]!)["chest"] = "wood";
                WorldShape.ValidateWorld(world);
            }, "需要 ordinary/improved", "宝箱档位非法");

            run.Throws(() =>
            {
                var map = Map();
                map["blocked"] = new JsonArray(false);
                WorldShape.ValidateMap(map, "m1");
            }, "格数不匹配", "格数与行列对不上");
            run.Throws(() =>
            {
                var map = Map();
                map["tileSize"] = 8;
                WorldShape.ValidateMap(map, "m1");
            }, "尺寸不匹配", "宽高不等于列数×格宽");
            run.Throws(() =>
            {
                var map = Map();
                map["water"] = new JsonArray(3, 1);
                WorldShape.ValidateMap(map, "m1");
            }, "水格索引需要严格递增", "水格逆序");
            run.Throws(() =>
            {
                var map = Map();
                map["lootLevel"] = 300;
                WorldShape.ValidateMap(map, "m1");
            }, "掉落等级需要在 0–255 之间", "掉落等级越界");
            run.Throws(() =>
            {
                var map = Map();
                var entities = (JsonArray)map["entities"]!;
                entities.Add(new JsonObject { ["id"] = "e1", ["actor"] = "hero", ["x"] = 1, ["y"] = 2 });
                entities.Add(new JsonObject { ["id"] = "e1", ["actor"] = "hero", ["x"] = 3, ["y"] = 4 });
                WorldShape.ValidateMap(map, "m1");
            }, "标识重复", "摆放 id 重复");
            run.Throws(() =>
            {
                var map = Map();
                map["enemySpawns"] = new JsonArray(new JsonObject
                {
                    ["id"] = "s1", ["enemyId"] = "goblin", ["x"] = 99, ["y"] = 1,
                });
                WorldShape.ValidateMap(map, "m1");
            }, "敌人站位超出地图", "刷怪点在图外");
            run.Throws(() =>
            {
                var map = Map();
                ((JsonArray)map["exits"]!).Add(new JsonObject
                {
                    ["x"] = 0, ["y"] = 0, ["width"] = 16, ["height"] = 16,
                    ["destination"] = "m1", ["facing"] = "south", ["exitFacing"] = "south",
                });
                WorldShape.ValidateMap(map, "m1");
            }, "spawn: 需要对象", "出口缺落点");
        });

        run.Case("内容形状校验：真实内容的世界与地图全部通过", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var world = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "content", "world.json")))!;
            WorldShape.ValidateWorld(world);

            var maps = world["maps"]!.AsArray();
            var floor = 0;
            var overhead = 0;
            var weatherMaps = 0;
            var points = 0;
            foreach (var entry in maps)
            {
                var file = entry!["file"]!.GetValue<string>();
                var node = JsonNode.Parse(File.ReadAllText(Path.Combine(root, file)))!;
                WorldShape.ValidateMap(node, entry["id"]!.GetValue<string>());
                if (node["features"] is JsonArray features)
                    foreach (var feature in features)
                    {
                        if (feature?["layer"]?.GetValue<string>() == "floor") floor++;
                        if (feature?["layer"]?.GetValue<string>() == "overhead") overhead++;
                    }
                if (node["weather"] is not JsonArray weather) continue;
                weatherMaps++;
                points += weather.Count;
                foreach (var point in weather)
                    run.True(File.Exists(Path.Combine(root, "assets/weather", $"{point?["kind"]}.png")));
            }
            run.Equal(273, floor, "底层没有地砖时仍要画景物");
            run.Equal(67, overhead, "包括书房吊灯在内的上层景物");
            run.Equal(129, weatherMaps);
            run.Equal(465, points);
        });

        run.Case("内容形状校验：物品、商店、伙伴与职业表的坏档能报在具体路径上", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            JsonNode Load(string name) => JsonNode.Parse(
                File.ReadAllText(Path.Combine(root, "content", name)))!;

            CatalogShape.ValidateItems(Load("items.json"));
            CatalogShape.ValidateShopCatalog(Load("shops.json"));
            CatalogShape.ValidateCompanionCatalog(Load("companions.json"));
            CatalogShape.ValidateStoryClassCatalog(Load("story-classes.json"));

            var items = Load("items.json");
            var entry = ((JsonObject)items["items"]!).First();
            var itemId = entry.Key;
            ((JsonObject)entry.Value!).Remove("stackable");
            run.Throws(() => CatalogShape.ValidateItems(items), $"items.items.{itemId}.stackable", "物品缺必填字段");

            items = Load("items.json");
            ((JsonObject)((JsonObject)items["items"]!).First().Value!)["category"] = "gear";
            run.Throws(() => CatalogShape.ValidateItems(items), "需要 equipment/consumable/material/quest", "物品分类非法");

            items = Load("items.json");
            ((JsonObject)((JsonObject)items["items"]!).First().Value!)["stackabel"] = true;
            run.Throws(() => CatalogShape.ValidateItems(items), "未定义字段", "物品字段名敲错");

            items = Load("items.json");
            var firstReward = items["items"]?["sealed-necklace-chest"]?["use"]?["rewards"]?[0]?.AsObject()
                ?? throw new InvalidDataException("缺少封印盒奖励");
            firstReward["weight"] = 19;
            run.Throws(() => CatalogShape.ValidateItems(items), "权重总和必须为 1000");
            firstReward.Remove("weight");
            run.Throws(() => CatalogShape.ValidateItems(items), "必须为每个候选指定权重");

            var shops = Load("shops.json");
            var shopEntries = (JsonObject)shops["shops"]!;
            shopEntries.Remove(shopEntries.First().Key);
            run.Throws(() => CatalogShape.ValidateShopCatalog(shops), "需要 18 个商店 NPC", "商店数量不足");

            shops = Load("shops.json");
            ((JsonObject)((JsonObject)shops["shops"]!).First().Value!)["priceRatePercent"] = 0;
            run.Throws(() => CatalogShape.ValidateShopCatalog(shops), "必须是正整数", "价格倍率写成 0");

            var companions = Load("companions.json");
            var firstCompanion = ((JsonObject)companions["definitions"]!).First();
            ((JsonObject)firstCompanion.Value!)["id"] = "someone-else";
            run.Throws(() => CatalogShape.ValidateCompanionCatalog(companions), "伙伴标识不一致", "伙伴 id 不一致");

            var classes = Load("story-classes.json");
            ((JsonObject)((JsonArray)classes["classes"]!)[0]!["playerActor"]!).Remove("headAnchor");
            run.Throws(() => CatalogShape.ValidateStoryClassCatalog(classes), "头顶状态条需要人物头部锚点", "缺头部锚点");
        });

        run.Case("内容形状校验：数值表与界面目录的坏档也能报出来", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            JsonNode Load(string name) => JsonNode.Parse(
                File.ReadAllText(Path.Combine(root, "content", name)))!;

            UiShape.ValidateCharacterStats(Load("character-stats.json"));
            UiShape.ValidateStatusHud(Load("status-hud.json"));
            UiShape.ValidateControlSkin(Load("control-skin.json"));
            UiShape.ValidateStoryInterface(Load("story-interface.json"));
            UiShape.ValidateMenuPanels(Load("menu-panels.json"));

            var stats = Load("character-stats.json");
            ((JsonArray)stats["experience"]!).RemoveAt(0);
            run.Throws(() => UiShape.ValidateCharacterStats(stats), "经验表必须覆盖全部等级", "经验表少一级");

            stats = Load("character-stats.json");
            var levels = (JsonArray)stats["experience"]!;
            levels[0] = null;
            run.Throws(() => UiShape.ValidateCharacterStats(stats), "仅满级可以没有下一级经验", "非满级缺经验值");

            var hud = Load("status-hud.json");
            ((JsonObject)hud["assets"]!).Remove("player-shadow");
            run.Throws(() => UiShape.ValidateStatusHud(hud), "状态素材缺失 player-shadow", "状态素材缺项");

            hud = Load("status-hud.json");
            var colors = (JsonArray)hud["levelColors"]!;
            colors[0] = new JsonObject { ["minDifference"] = 1, ["color"] = "#ffffff" };
            run.Throws(() => UiShape.ValidateStatusHud(hud), "等级阈值必须按降序排列", "等级色没降序");

            hud = Load("status-hud.json");
            ((JsonObject)hud["target"]!["gauge"]!)["x"] = 400;
            run.Throws(() => UiShape.ValidateStatusHud(hud), "血条超出面板", "血条越界");

            var menu = Load("menu-panels.json");
            ((JsonArray)menu["equipmentSlots"]!).RemoveAt(0);
            run.Throws(() => UiShape.ValidateMenuPanels(menu), "需要十个独立装备槽", "装备槽少一个");

            menu = Load("menu-panels.json");
            ((JsonObject)((JsonArray)menu["skillPositions"]!)[0]!)["column"] = 3;
            run.Throws(() => UiShape.ValidateMenuPanels(menu), "技能位置超出排列范围", "技能位越界");

            var skin = Load("control-skin.json");
            ((JsonObject)skin).Remove("stick-base");
            run.Throws(() => UiShape.ValidateControlSkin(skin), "操作素材缺失 stick-base", "操作素材缺项");

            var face = Load("story-interface.json");
            ((JsonObject)face["player"]!)["health"] = 99999;
            run.Throws(() => UiShape.ValidateStoryInterface(face), "当前状态超过上限", "初始血量超过上限");
        });

        run.Case("内容形状校验：战斗与换装的坏档能报在具体路径上", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            JsonNode Load(string name) => JsonNode.Parse(
                File.ReadAllText(Path.Combine(root, "content", name)))!;

            BattleShape.ValidateBattle(Load("battle.json"));
            WardrobeShape.ValidateWardrobe(Load("wardrobe.json"));

            var battle = Load("battle.json");
            var attackId = ((JsonObject)battle["basicAttacks"]!).First().Key;
            ((JsonObject)((JsonObject)battle["basicAttacks"]!)[attackId]!).Remove("cycleFrames");
            run.Throws(() => BattleShape.ValidateBattle(battle),
                $"battle.basicAttacks.{attackId}.cycleFrames", "普攻缺必填字段");

            battle = Load("battle.json");
            var skillId = ((JsonObject)battle["skills"]!).First().Key;
            ((JsonObject)((JsonObject)battle["skills"]!)[skillId]!)["kind"] = "toggle";
            run.Throws(() => BattleShape.ValidateBattle(battle), "需要 active/passive", "技能分类非法");

            battle = Load("battle.json");
            skillId = ((JsonObject)battle["skills"]!).First().Key;
            ((JsonObject)((JsonObject)((JsonObject)battle["skills"]!)[skillId]!)["action"]!)["cooldonFrames"] = 3;
            run.Throws(() => BattleShape.ValidateBattle(battle), "未定义字段", "动作字段敲错");

            battle = Load("battle.json");
            foreach (var (_, skill) in (JsonObject)battle["skills"]!)
            {
                var units = ((skill?["action"] as JsonObject)?["combatUnits"] as JsonArray)?
                    .Select(node => node as JsonObject)
                    .FirstOrDefault(unit => unit?["effect"]?.GetValue<string>() == "buff");
                var effect = (JsonObject)((JsonArray)units!["ranks"]!)[0]!["effect"]!;
                if (effect["simulationFrames"] is not JsonObject frames) continue;
                effect["durationMs"] = 4561;
                run.Throws(() => BattleShape.ValidateBattle(battle),
                    "需要首个逻辑处理到到期之间的时长", "增益帧计时对不上");
                break;
            }

            battle = Load("battle.json");
            ((JsonObject)((JsonArray)battle["enemies"]!)[0]!)["level"] = 200;
            run.Throws(() => BattleShape.ValidateBattle(battle), "怪物等级上限为 107", "怪物等级越界");

            battle = Load("battle.json");
            var digitName = ((JsonArray)((JsonObject)((JsonObject)battle["feedback"]!)["digits"]!)["enemy"]!)[0]!.GetValue<string>();
            ((JsonObject)battle["attackEffects"]!).Remove(digitName);
            run.Throws(() => BattleShape.ValidateBattle(battle), $"feedback.{digitName}", "反馈素材缺失");

            var wardrobe = Load("wardrobe.json");
            ((JsonObject)((JsonObject)wardrobe["sprites"]!).First().Value!)["texture"] = "wardrobe-parts-9";
            run.Throws(() => WardrobeShape.ValidateWardrobe(wardrobe), "部件纹理不存在", "部件纹理写错");

            wardrobe = Load("wardrobe.json");
            var stanceId = ((JsonObject)wardrobe["stances"]!).First().Key;
            ((JsonObject)wardrobe["attacks"]!).Remove(stanceId);
            run.Throws(() => WardrobeShape.ValidateWardrobe(wardrobe), "wardrobe.attacks", "普攻规则缺失");

            wardrobe = Load("wardrobe.json");
            var dual = (JsonObject)((JsonObject)wardrobe["dualWieldAttacks"]!).First().Value!;
            dual["strikes"] = new JsonArray(
                new JsonObject { ["frame"] = 1, ["hand"] = "offhand" },
                new JsonObject { ["frame"] = 3, ["hand"] = "main-hand" });
            run.Throws(() => WardrobeShape.ValidateWardrobe(wardrobe), "双持出手顺序无效", "双持出手顺序颠倒");

            wardrobe = Load("wardrobe.json");
            var pose = (JsonObject)((JsonObject)wardrobe["poses"]!).First().Value!;
            ((JsonArray)((JsonArray)pose["frames"]!)[0]!)[0]!["alpha"] = 2;
            run.Throws(() => WardrobeShape.ValidateWardrobe(wardrobe), "部件变换无效", "部件透明度越界");
        });

        run.Case("数值收尾：空职业表不可穿、名字按数字排、整理保持同序、保底档校验", () =>
        {
            var catalog = CatalogOf(
                ("plain", Def("素剑", "equipment", "main-hand", stackable: false, classes: [])),
                ("knight", Def("骑士剑", "equipment", "main-hand", stackable: false)));
            var bag = new Bag(() => { }, catalog, "dark-knight");
            bag.Add("plain");
            bag.Add("knight");
            var plain = bag.Entries.First(entry => entry.ItemId == "plain").Id;
            var knight = bag.Entries.First(entry => entry.ItemId == "knight").Id;
            run.True(bag.EquipProblem(plain, "main-hand") is not null, "空职业表不可穿");
            run.Null(bag.EquipProblem(knight, "main-hand"), "写了职业就能穿");

            var items = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["stone-10"] = new() { Name = "封印石10", Category = "material" },
                    ["stone-2"] = new() { Name = "封印石2", Category = "material" },
                    ["amulet"] = new() { Name = "护符", Category = "material" },
                },
            };
            var ordered = InventoryViews.Organized(
                new Dictionary<string, int> { ["stone-10"] = 1, ["stone-2"] = 1, ["amulet"] = 1 }, items.Items);
            run.Equal("stone-2,stone-10,amulet", string.Join(",", ordered), "数字感知排序");

            var stack = CatalogOf(("gem", Def("同石", "material")));
            var gemBag = new Bag(() => { }, stack, "dark-knight");
            gemBag.Add("gem", 1);
            for (var index = 0; index < 20; index += 1) gemBag.Add("gem");
            var before = gemBag.AllCells.Select(cell => cell?.Id ?? string.Empty).ToList();
            gemBag.Organize();
            run.Equal(string.Join(",", before),
                string.Join(",", gemBag.AllCells.Select(cell => cell?.Id ?? string.Empty)), "同 rank 保持原序");

            var pity = new LootPity();
            pity.RestoreState(pity.CaptureState());
            run.Throws(() => pity.RestoreState(new LootPity.LootPityState(2, [], [], [])),
                "掉落保底状态无效", "版本不对");
            run.Throws(() => pity.RestoreState(new LootPity.LootPityState(1,
                [new KeyValuePair<string, LootPity.PityCounters>("m", new LootPity.PityCounters(-1, 0))], [], [])),
                "掉落保底计数无效", "负计数");
            pity.RestoreState(new LootPity.LootPityState(0, [], [], []));
        });

        run.Case("数值收尾：伙伴经验表缺项时停在原地", () =>
        {
            var stats = new CharacterStatsCatalog
            {
                MaxLevel = 3,
                Experience = [10, null, null],
                Classes = new Dictionary<string, ClassAttributes>
                {
                    ["dark-knight"] = new() { Strength = 13, Dexterity = 9, Vitality = 12, Intelligence = 9, Mentality = 5 },
                },
            };
            var items = new ItemCatalog();
            var companions = new CompanionCatalog
            {
                Definitions = new Dictionary<string, CompanionDefinition>
                {
                    ["c1"] = new() { Id = "c1", Name = "伙伴", Actor = "hero", ClassId = "dark-knight", Source = "story" },
                },
                Growth = new Dictionary<string, PrimaryAttributes[]>
                {
                    ["dark-knight"] = Enumerable.Range(0, 3).Select(_ => new PrimaryAttributes
                    {
                        Strength = 13, Dexterity = 9, Vitality = 12, Intelligence = 9, Mentality = 5,
                    }).ToArray(),
                },
            };
            var hero = new BattleCharacter("dark-knight", stats, items);
            var party = new PartyRoster(hero, stats, items, companions, () => { });

            var member = party.JoinStory("c1");
            member.AddExperience(100);
            run.Equal(2, member.Level, "升到 2 级后表缺项停升");
            run.Equal(90, member.Player.Experience, "多余经验留在当前级");
        });

        run.Case("内容形状校验：剧情目录的坏档与坏图能报在具体路径上", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            JsonNode Load() => JsonNode.Parse(
                File.ReadAllText(Path.Combine(root, "content", "campaign.json")))!;

            CampaignShape.ValidateCampaign(Load());

            var campaign = Load();
            var quest = (JsonObject)((JsonArray)campaign["quests"]!)[0]!;
            quest.Remove("progressText");
            run.Throws(() => CampaignShape.ValidateCampaign(campaign),
                $"campaign.quests[0].progressText", "任务缺必填字段");

            campaign = Load();
            var popupScript = (JsonObject)campaign["scripts"]!.AsObject().First().Value!;
            run.Throws(() =>
            {
                var node = (JsonObject)popupScript["nodes"]![0]!;
                ((JsonArray)node["presentation"]!).Add(new JsonObject
                {
                    ["type"] = "quest-popup", ["kind"] = "start", ["quest"] = "no-such-quest",
                });
                CampaignShape.ValidateCampaign(campaign);
            }, "提示任务不存在", "提示任务不存在");

            campaign = Load();
            run.Throws(() =>
            {
                var script = (JsonObject)campaign["scripts"]!["event-1"]!;
                var node = script["nodes"]!.AsArray().OfType<JsonObject>()
                    .First(n => n["id"]!.GetValue<string>() == "scene-2");
                ((JsonObject)((JsonArray)node["presentation"]!)[0]!)["type"] = "dance";
                CampaignShape.ValidateCampaign(campaign);
            }, "未定义演出动作 dance", "演出动作类型写错");

            campaign = Load();
            run.Throws(() =>
            {
                var script = (JsonObject)campaign["scripts"]!["event-1"]!;
                var node = script["nodes"]!.AsArray().OfType<JsonObject>()
                    .First(n => n["id"]!.GetValue<string>() == "scene-2");
                var parallel = (JsonObject)((JsonArray)node["presentation"]!).AsArray()
                    .OfType<JsonObject>().First(action => action["type"]!.GetValue<string>() == "parallel");
                ((JsonArray)parallel["actions"]!).Add(((JsonArray)parallel["actions"]!)[0]!.DeepClone());
                CampaignShape.ValidateCampaign(campaign);
            }, "并行动作重复控制同一个人物或镜头", "并行动作重复控制");

            campaign = Load();
            run.Throws(() =>
            {
                var script = (JsonObject)campaign["scripts"]!.AsObject().First().Value!;
                var node = (JsonObject)script["nodes"]![0]!;
                ((JsonArray)node["commands"]!).Add(new JsonObject
                {
                    ["type"] = "quest", ["command"] = new JsonObject { ["type"] = "accept", ["quest"] = "no-such-quest" },
                });
                CampaignShape.ValidateCampaign(campaign);
            }, "命令任务不存在 no-such-quest", "命令任务不存在");

            campaign = Load();
            run.Throws(() =>
            {
                var script = (JsonObject)campaign["scripts"]!.AsObject().First().Value!;
                var nodes = (JsonArray)script["nodes"]!;
                nodes.Add(nodes[0]!.DeepClone());
                CampaignShape.ValidateCampaign(campaign);
            }, "节点重复或为空", "节点重复");

            campaign = Load();
            run.Throws(() =>
            {
                var script = (JsonObject)campaign["scripts"]!.AsObject().First().Value!;
                script["entry"] = "no-such-node";
                CampaignShape.ValidateCampaign(campaign);
            }, "入口不存在", "入口缺失");

            campaign = Load();
            run.Throws(() =>
            {
                foreach (var (_, script) in (JsonObject)campaign["scripts"]!)
                foreach (var node in (JsonArray)script!["nodes"]!)
                {
                    var exit = node!["exit"] as JsonObject;
                    if (exit?["type"]?.GetValue<string>() != "choice") continue;
                    var cases = (JsonObject)exit["cases"]!;
                    var key = cases.First().Key;
                    var target = cases[key];
                    cases.Remove(key);
                    cases["no-such-option"] = target;
                    CampaignShape.ValidateCampaign(campaign);
                    return;
                }

                throw new InvalidOperationException("内容里没有带分支出口的节点");
            }, "选项与分支出口不匹配", "分支出口指向不存在的选项");
        });

        run.Case("内容关系校验：真实内容全部通过，改坏一处能报出来", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            // battle.json 的动作是联合类型，要挂与加载器同一套转换器（不然技能事件解析不了）。
            var options = new JsonSerializerOptions { AllowTrailingCommas = true };
            SkillActionJson.Configure(options);
            T Read<T>(string name) =>
                JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(root, "content", name)), options)!;

            var items = Read<ItemCatalog>("items.json");
            var skills = Read<SkillCatalog>("battle.json");
            var shops = Read<ShopCatalog>("shops.json");
            var world = Read<WorldIndex>("world.json");
            var stats = Read<CharacterStatsCatalog>("character-stats.json");

            // ① 真实内容必须全过——三条校验覆盖 2000+ 件物品、全部商店与数值表。
            var failed = string.Empty;
            try
            {
                ContentValidation.ValidateItemSkills(items, skills);
                ContentValidation.ValidateShops(shops, items, world);
                ContentValidation.ValidateCharacterStats(stats, items, skills);
            }
            catch (InvalidDataException error) { failed = error.Message; }
            run.Equal(string.Empty, failed, "真实内容通过三项关系校验");

            // ①b 后三条：剧情物品、伙伴、菜单职业。真实内容同样必须全过。
            var companions = Read<CompanionCatalog>("companions.json");
            var menu = Read<MenuPanelsCatalog>("menu-panels.json");
            var campaign = Read<CampaignContent>("campaign.json");
            var face = Read<StoryInterfaceAssets>("story-interface.json");
            failed = string.Empty;
            try
            {
                ContentValidation.ValidateStoryItems(campaign, items);
                ContentValidation.ValidateCompanions(companions, world, skills, stats, campaign);
                ContentValidation.ValidateMenuClasses(menu, skills);
                ContentValidation.ValidateStoryPortraits(world, face);
            }
            catch (InvalidDataException error) { failed = error.Message; }
            run.Equal(string.Empty, failed, "真实内容通过剧情物品/伙伴/菜单三项校验");

            // ② 改坏一处必须报出来，否则上面的「通过」没有意义。
            string Break(Action action)
            {
                try { action(); return string.Empty; }
                catch (InvalidDataException error) { return error.Message; }
            }

            var missingSkillClass = new ItemCatalog
            {
                Items = items.Items,
                ClassSkills = new Dictionary<string, string[]>(items.ClassSkills),
            };
            missingSkillClass.ClassSkills.Remove(skills.Classes[0].Id);
            run.True(Break(() => ContentValidation.ValidateItemSkills(missingSkillClass, skills)).Contains("职业数量不匹配"),
                "少一个职业的技能候选会被拒");

            var wrongOrder = new ItemCatalog
            {
                Items = items.Items,
                ClassSkills = new Dictionary<string, string[]>(items.ClassSkills),
            };
            var firstClass = skills.Classes[0];
            if (firstClass.SkillIds.Length >= 2)
            {
                var swapped = firstClass.SkillIds.ToArray();
                (swapped[0], swapped[1]) = (swapped[1], swapped[0]);
                wrongOrder.ClassSkills[firstClass.Id] = swapped;
                run.True(Break(() => ContentValidation.ValidateItemSkills(wrongOrder, skills)).Contains("不匹配"),
                    "候选顺序与职业表不一致会被拒");
            }

            var missingItem = new ShopCatalog
            {
                Shops = new Dictionary<string, ShopDefinition>(shops.Shops),
                LampShop = shops.LampShop,
                MapShopLevels = shops.MapShopLevels,
                Profiles = shops.Profiles,
                Equipment = shops.Equipment,
            };
            var shopId = shops.Shops.Keys.First();
            missingItem.Shops[shopId] = new ShopDefinition
            {
                Name = shops.Shops[shopId].Name,
                FixedStock = ["item-that-does-not-exist"],
            };
            run.True(Break(() => ContentValidation.ValidateShops(missingItem, items, world)).Contains("固定商品不存在"),
                "商店卖不存在的物品会被拒");

            var missingStats = new CharacterStatsCatalog
            {
                MaxLevel = stats.MaxLevel,
                Equipment = new Dictionary<string, EquipmentNumbers>(stats.Equipment),
                Gems = new Dictionary<string, ModifierRange[][]>(stats.Gems),
                Enchantments = stats.Enchantments,
                Classes = new Dictionary<string, ClassAttributes>(stats.Classes),
                Experience = stats.Experience,
                Grades = stats.Grades,
                Modifiers = stats.Modifiers,
            };
            missingStats.Classes.Remove(skills.Classes[0].Id);
            run.True(Break(() => ContentValidation.ValidateCharacterStats(missingStats, items, skills)).Contains("职业缺失"),
                "数值表缺职业会被拒");

            var goalItem = campaign.Quests.SelectMany(quest => quest.Goals)
                .FirstOrDefault(goal => goal.Kind is "item" or "recruit");
            if (goalItem is not null)
            {
                var strippedItems = new ItemCatalog
                {
                    Items = new Dictionary<string, ItemDefinition>(items.Items),
                    ClassSkills = items.ClassSkills,
                };
                strippedItems.Items.Remove(goalItem.Target);
                run.True(Break(() => ContentValidation.ValidateStoryItems(campaign, strippedItems))
                        .Contains("任务目标物品不存在"),
                    "任务目标指向不存在的物品会被拒");
            }

            var trimmedCompanions = new CompanionCatalog
            {
                Definitions = companions.Definitions,
                Growth = new Dictionary<string, PrimaryAttributes[]>(companions.Growth),
                Generation = companions.Generation,
                GroupSkills = companions.GroupSkills,
            };
            trimmedCompanions.Growth.Remove(companions.Definitions.Values.First().ClassId);
            run.True(Break(() => ContentValidation.ValidateCompanions(trimmedCompanions, world, skills, stats))
                    .Contains("伙伴成长等级不完整"),
                "伙伴成长表缺职业会被拒");

            var noMenuClasses = new MenuPanelsCatalog
            {
                Classes = new Dictionary<string, ClassPanelInfo>(),
            };
            run.True(Break(() => ContentValidation.ValidateMenuClasses(noMenuClasses, skills))
                    .Contains("职业数量不匹配"),
                "菜单缺职业资料会被拒");

            // ①c 换装与音频：真实内容同样必须全过。
            var wardrobe = Read<WardrobeCatalog>("wardrobe.json");
            var audio = Read<AudioCatalog>("audio.json");
            var battle = Read<BattleContent>("battle.json");
            failed = string.Empty;
            try
            {
                ContentValidation.ValidateWardrobe(wardrobe, items, skills, battle);
                ContentValidation.ValidateAudio(audio, items, world, battle, skills, wardrobe);
            }
            catch (InvalidDataException error) { failed = error.Message; }
            run.Equal(string.Empty, failed, "真实内容通过换装与音频覆盖校验");

            // ② 换装：拿掉一件装备的外观必须报出来。
            var equipped = items.Items.First(entry => entry.Value.Equipment is not null &&
                                                      wardrobe.Equipment.ContainsKey(entry.Key));
            var noOutfit = new WardrobeCatalog
            {
                Poses = wardrobe.Poses,
                Variants = wardrobe.Variants,
                Equipment = new Dictionary<string, WardrobeEquipmentAppearance>(wardrobe.Equipment),
                Skills = wardrobe.Skills,
                SkillStances = wardrobe.SkillStances,
                Attacks = wardrobe.Attacks,
            };
            noOutfit.Equipment.Remove(equipped.Key);
            run.True(Break(() => ContentValidation.ValidateWardrobe(noOutfit, items, skills, battle))
                    .Contains("缺少装备外观"),
                $"拿掉 {equipped.Key} 的外观会被拒");

            var lostMap = world.Maps[0].Id;
            var noMapAudio = new AudioCatalog
            {
                Version = audio.Version,
                Music = audio.Music,
                Effects = audio.Effects,
                MenuMusic = audio.MenuMusic,
                Maps = new Dictionary<string, AudioMapEntry>(audio.Maps),
                Enemies = audio.Enemies,
                Combat = audio.Combat,
                Skills = audio.Skills,
                Ui = audio.Ui,
            };
            noMapAudio.Maps.Remove(lostMap);
            noMapAudio.Maps["ghost-map"] = new AudioMapEntry();
            run.True(Break(() => ContentValidation.ValidateAudio(noMapAudio, items, world, battle, skills, wardrobe))
                    .Contains("地图音频缺失"),
                $"拿掉 {lostMap} 的音频会被拒");

            var weaponKind = audio.Combat.Weapons.Keys.First(kind => kind != "unarmed");
            var lostSound = audio.Combat.Weapons[weaponKind].Normal[0].Sound;
            var noWeaponCue = new AudioCatalog
            {
                Version = audio.Version,
                Music = audio.Music,
                Effects = new Dictionary<string, string>(audio.Effects),
                MenuMusic = audio.MenuMusic,
                Maps = audio.Maps,
                Enemies = audio.Enemies,
                Combat = audio.Combat,
                Skills = audio.Skills,
                Ui = audio.Ui,
            };
            noWeaponCue.Effects.Remove(lostSound);
            run.True(Break(() => ContentValidation.ValidateAudio(noWeaponCue, items, world, battle, skills, wardrobe))
                    .Contains("武器反馈音效缺失"),
                $"删掉武器音效 {lostSound} 会被拒");

            MapDefinition LoadMapFile(string id)
            {
                var entry = world.Maps.First(map => map.Id == id);
                return JsonSerializer.Deserialize<MapDefinition>(
                    File.ReadAllText(Path.Combine(root, entry.File)), options)!;
            }

            failed = string.Empty;
            try { ContentValidation.ValidateMaps(world, LoadMapFile, battle, campaign); }
            catch (InvalidDataException error) { failed = error.Message; }
            run.Equal(string.Empty, failed, "真实内容通过地图与剧情引用校验");

            string BreakMap(string targetId, Action<MapDefinition> mutate) => Break(() => ContentValidation.ValidateMaps(
                world,
                id =>
                {
                    var map = LoadMapFile(id);
                    if (id == targetId) mutate(map);
                    return map;
                },
                battle, campaign));

            var exitMap = world.Maps[0].Id;
            run.True(BreakMap(exitMap, map => map.Exits = [.. map.Exits, new MapExit { Destination = "ghost-map" }])
                    .Contains("出口目标缺失"),
                "出口指向不存在的地图会被拒");

            var entityMap = world.Maps.First(entry => LoadMapFile(entry.Id).Entities.Length > 0).Id;
            var withActor = BreakMap(entityMap, map => map.Entities[0].Actor = "ghost-actor");
            run.True(withActor.Contains("人物缺失"), $"摆放引用不存在的人物会被拒（{withActor}）");

            var spawnMap = world.Maps.First(entry => LoadMapFile(entry.Id).EnemySpawns.Length >= 2).Id;
            var duplicated = BreakMap(spawnMap, map => map.EnemySpawns[1].Id = map.EnemySpawns[0].Id);
            run.True(duplicated.Contains("敌人出生点标识重复"), $"刷怪点标识重复会被拒（{duplicated}）");

            CampaignContent WithPlace(string json) => new()
            {
                Quests =
                [
                    new QuestDefinition
                    {
                        Id = "quest-x",
                        Places = JsonDocument.Parse(json).RootElement.Clone(),
                    },
                ],
            };

            string BreakPlace(string json) => Break(() => ContentValidation.ValidateStoryPlaces(
                WithPlace(json),
                id => id == exitMap,
                id => id == exitMap ? (100, 100) : null));

            run.True(BreakPlace("""{"available":{"type":"fixed","map":"ghost-map","x":10,"y":10}}""")
                    .Contains("地点地图缺失"),
                "地点指向不存在的地图会被拒");
            var farSpot = "{\"active\":{\"type\":\"alternatives\",\"spots\":[{\"map\":\"" + exitMap + "\",\"x\":500,\"y\":10}]}}";
            run.True(BreakPlace(farSpot).Contains("地点坐标超出地图"), "地点坐标超出地图会被拒");

            var goodSpot = "{\"ready\":{\"type\":\"fixed\",\"map\":\"" + exitMap + "\",\"x\":10,\"y\":10}}";
            run.Equal(string.Empty, BreakPlace(goodSpot), "合法地点通过");
        });

        run.Case("剧情引用与演出校验：真实内容全过，改坏一处能报出来", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var options = new JsonSerializerOptions { AllowTrailingCommas = true };
            SkillActionJson.Configure(options);
            T Read<T>(string name) =>
                JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(root, "content", name)), options)!;

            var world = Read<WorldIndex>("world.json");
            var battle = Read<BattleContent>("battle.json");
            var items = Read<ItemCatalog>("items.json");
            var campaign = Read<CampaignContent>("campaign.json");
            var audio = Read<AudioCatalog>("audio.json");

            MapDefinition LoadMap(string id) =>
                JsonSerializer.Deserialize<MapDefinition>(
                    File.ReadAllText(Path.Combine(root, world.Maps.First(map => map.Id == id).File)), options)!;

            string Fail(Action action)
            {
                try { action(); return string.Empty; }
                catch (InvalidDataException error) { return error.Message; }
            }

            var storyMaps = new Dictionary<string, MapDefinition>();
            foreach (var id in StoryValidation.ReferenceMaps(campaign)) storyMaps[id] = LoadMap(id);

            run.True(storyMaps.Count >= 260, $"剧情引用覆盖 {storyMaps.Count} 张图");
            run.Equal(string.Empty, Fail(() => StoryValidation.ValidateReferences(campaign, world, battle, storyMaps, items)),
                "真实内容通过剧情引用校验");
            StoryPerformanceValidation.StoryPerformanceReport? walked = null;
            run.Equal(string.Empty, Fail(() => walked = StoryPerformanceValidation.Validate(campaign, world, audio, storyMaps)),
                "真实内容通过演出校验（含落位与走位）");
            run.True(walked is { Nodes: >= 3000, Stages: >= 700, Walks: >= 900 },
                $"走查规模：节点 {walked?.Nodes}、舞台 {walked?.Stages}、走位 {walked?.Walks}");

            var map = storyMaps["shadow-camp"];
            JsonElement Item(string json) => JsonDocument.Parse(json).RootElement.Clone();

            var stage = Item("""
                {"type":"stage","map":"shadow-camp","x":100,"y":100,"facing":"south","playerVisible":true,
                 "cast":[{"id":"a","actor":"shadow-soldier","memberId":"ally-1","x":120,"y":120,"visible":true}]}
                """);

            CampaignContent Mini(JsonElement[] presentation, string startActor = "shadow-soldier",
                string startMap = "shadow-camp", float startX = 40f) => new()
            {
                Start = new CampaignStart { Map = startMap, X = startX, Y = 40, Actor = startActor },
                Scripts = new Dictionary<string, StoryScript>
                {
                    ["mini"] = new StoryScript
                    {
                        Entry = "n1",
                        Nodes =
                        [
                            new StoryNode
                            {
                                Id = "n1",
                                Presentation = presentation,
                                Exit = new StoryExit { Type = "end" },
                            },
                        ],
                    },
                },
            };

            var miniMaps = new Dictionary<string, MapDefinition> { ["shadow-camp"] = map };

            run.True(Fail(() => StoryPerformanceValidation.Validate(
                        Mini([Item("""{"type":"dialogue","actor":"ghost-actor","text":"喂"}""")]), world, audio, miniMaps))
                    .Contains("对白人物缺失 ghost-actor"),
                "对白人物不存在会被拒");

            run.True(Fail(() => StoryPerformanceValidation.Validate(
                        Mini([Item("""{"type":"sound","sound":"ghost-sound"}""")]), world, audio, miniMaps))
                    .Contains("音效缺失 ghost-sound"),
                "演出的音效不存在会被拒");

            run.True(Fail(() => StoryPerformanceValidation.Validate(
                        Mini([Item("""{"type":"walk","target":"ghost","x":100,"y":100}""")]), world, audio, miniMaps))
                    .Contains("人物未出场 ghost"),
                "还没登台就走位会被拒");

            var blockedIndex = Array.IndexOf(map.Blocked, true);
            var blockedX = blockedIndex % map.Columns * map.TileSize + 8f;
            var blockedY = blockedIndex / map.Columns * map.TileSize + 8f;
            var unreachable = Fail(() => StoryPerformanceValidation.Validate(
                Mini([stage, Item($$"""{"type":"walk","target":"a","x":{{blockedX}},"y":{{blockedY}}}""")]),
                world, audio, miniMaps));
            run.True(unreachable.Contains("道路不可达 a"), $"走进阻挡格会被拒（{unreachable}）");

            // 舞台所在的地图必须真的在目录里。
            run.True(Fail(() => StoryPerformanceValidation.Validate(
                        Mini([Item("""{"type":"stage","map":"ghost-map","x":1,"y":1,"facing":"south","playerVisible":true}""")]),
                        world, audio, miniMaps))
                    .Contains("地图缺失 ghost-map"),
                "舞台指向不存在的地图会被拒");

            var ghostHero = Fail(() => StoryValidation.ValidateReferences(
                Mini([stage], startActor: "ghost-actor"), world, battle, miniMaps, items));
            run.True(ghostHero.Contains("主角不存在 ghost-actor"), $"主角不存在会被拒（{ghostHero}）");

            run.True(Fail(() => StoryValidation.ValidateReferences(Mini([stage], startX: 99999f), world, battle, miniMaps, items))
                    .Contains("位置超出地图 start"),
                "起点越界会被拒");

            run.True(Fail(() => StoryValidation.ValidateReferences(campaign, world, battle,
                        new Dictionary<string, MapDefinition>(), items))
                    .Contains("地图不存在"),
                "剧情图没加载会被拒");

            var staged = Mini([stage]);
            run.True(StoryValidation.ReferenceMaps(staged).Contains("shadow-camp"), "舞台地图进剧情引用清单");
        });
    }
}
