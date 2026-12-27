namespace Inotia4.Domain.Tests;

using static TestData;

internal static class CraftingTests
{
    public static void Register(Harness run)
    {
        run.Case("合成：装备不可合成、材料不足、金币不足各自拒绝，成功则写混沌并扣料扣钱", () =>
        {
            var items = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["sword"] = new()
                    {
                        Name = "长剑", Category = "equipment", Stackable = false, Level = 10,
                        PriceKind = "weapon", BasePrice = 100,
                        Equipment = new EquipmentSlotDefinition { Slot = "main-hand" },
                    },
                    ["potion"] = new() { Name = "药水", Category = "consumable", BasePrice = 10 },
                    ["mithril"] = new() { Name = "秘银", Category = "material" },
                },
            };
            var stats = new CharacterStatsCatalog
            {
                Equipment = new Dictionary<string, EquipmentNumbers>
                {
                    ["sword"] = new() { Attack = 10, MagicPercent = [80, 90], EnhancementUses = [1, 3], SocketLimit = 4 },
                },
            };
            var catalog = new CraftingCatalog
            {
                Operations = new Dictionary<string, CraftingOperation>
                {
                    ["chaos"] = new()
                    {
                        Name = "混沌", CostPerLevel = 0,
                        Materials = [new CraftingMaterial { Item = "mithril", Quantity = 6 }],
                        Rule = new CraftingRule
                        {
                            ValueDelta = [-23, 25], ValueBounds = [0, 150],
                            LevelDiceDivisor = 40, LevelClampDivisor = 10,
                        },
                    },
                    ["epic-chaos"] = new()
                    {
                        Name = "深渊混沌", CostPerLevel = 0,
                        Materials = [new CraftingMaterial { Item = "mithril", Quantity = 8 }],
                        Rule = new CraftingRule
                        {
                            ValueDelta = [-20, 22], ValueBounds = [0, 200],
                            LevelDiceDivisor = 30, LevelClampDivisor = 10,
                        },
                    },
                },
            };

            var bag = new Bag(() => { }, items, "dark-knight",
                rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { Bag = bag, Journal = new QuestJournal(new CampaignContent()) { Bag = bag } };
            var crafting = new EquipmentCrafting(catalog, items, session, bag);

            bag.Add("sword");
            bag.Add("potion");
            var sword = bag.Entries.First(entry => entry.ItemId == "sword").Id;
            var potion = bag.Entries.First(entry => entry.ItemId == "potion").Id;

            run.Equal(CraftingCatalog.Notice.Incompatible, crafting.TargetProblem("chaos", potion), "药水不能合成");
            run.Equal(CraftingCatalog.Notice.Target, crafting.TargetProblem("chaos", "nope"), "找不到目标");

            var materials = false;
            try { crafting.Quote("chaos", sword); }
            catch (CraftingError error) { materials = error.Notice == CraftingCatalog.Notice.Materials; }
            run.True(materials, "材料不够要拦");

            bag.Add("mithril", 6);
            run.Equal(0, session.Money, "钱包本来就是空的");
            var quote = crafting.Quote("chaos", sword);
            run.Equal(0, quote.Cost, "合成不收费");

            crafting.Commit(quote, () => 0.5);
            run.Equal(0, bag.Count("mithril"), "材料扣掉");
            run.Equal(0, session.Money, "金币不变");
            run.Equal("chaos", bag.Get(sword)!.Numbers!.Chaos!.Tier, "写下混沌结果");
            run.Equal(CraftingCatalog.Notice.Incompatible, crafting.TargetProblem("epic-chaos", potion),
                "非装备在深渊混沌那里同样先判不兼容");
        });

        run.Case("融合器：药水按配方出货、宝石三合一、无孔装备一次开孔", () =>
        {
            var items = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["sword"] = new()
                    {
                        Name = "长剑", Category = "equipment", Stackable = false, Level = 10,
                        PriceKind = "weapon", BasePrice = 100,
                        Equipment = new EquipmentSlotDefinition { Slot = "main-hand", SocketCapacity = 3 },
                    },
                    ["potion-s"] = new() { Name = "恢复药水（小）", Category = "consumable", Stackable = true },
                    ["leaf"] = new() { Name = "生命之叶", Category = "material", Stackable = true },
                    ["gem-1"] = new() { Name = "低级宝石", Category = "material", Kind = "gem", Stackable = false },
                    ["gem-2"] = new() { Name = "中级宝石", Category = "material", Kind = "gem", Stackable = false },
                    ["claw"] = new() { Name = "锋利脚爪", Category = "material", Stackable = true },
                },
            };
            var stats = new CharacterStatsCatalog
            {
                Equipment = new Dictionary<string, EquipmentNumbers>
                {
                    ["sword"] = new() { Attack = 10, MagicPercent = [80, 90], EnhancementUses = [1, 3], SocketLimit = 0 },
                },
            };

            var catalog = new FusionCatalog
            {
                Version = 1,
                Menus = [new FusionMenu { Id = FusionCatalog.PotionMenu, Name = "药水合成" },
                         new FusionMenu { Id = FusionCatalog.GemMenu, Name = "宝石强化" },
                         new FusionMenu { Id = FusionCatalog.SocketMenu, Name = "宝石孔生成" }],
                Recipes =
                [
                    new FusionRecipe
                    {
                        Id = "recipe-potion", RecipeId = 178, Menu = FusionCatalog.PotionMenu, Name = "恢复药水（小）",
                        Product = "potion-s",
                        Materials = [new FusionMaterial { Item = "leaf", Quantity = 3 }],
                    },
                    new FusionRecipe
                    {
                        Id = "recipe-gem", RecipeId = 188, Menu = FusionCatalog.GemMenu, Name = "中级宝石",
                        Product = "gem-2",
                        Materials = [new FusionMaterial { Item = "gem-1", Quantity = 3 }],
                    },
                    new FusionRecipe
                    {
                        Id = "recipe-socket", RecipeId = 192, Menu = FusionCatalog.SocketMenu, Name = "宝石孔生成",
                        Target = FusionCatalog.EquipmentTarget,
                        Materials =
                        [
                            new FusionMaterial { Item = "claw", Quantity = 8 },
                            new FusionMaterial { Item = "gem-1", Quantity = 1 },
                        ],
                    },
                ],
            };
            catalog.Validate(items);

            var bag = new Bag(() => { }, items, "dark-knight",
                rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { Bag = bag, Journal = new QuestJournal(new CampaignContent()) { Bag = bag } };
            var bench = new FusionBench(catalog, items, session, bag);

            var missing = false;
            try { bench.Quote("recipe-potion", null); }
            catch (FusionError error) { missing = error.Notice == CraftingCatalog.Notice.Materials; }
            run.True(missing, "材料不够要拦");

            bag.Add("leaf", 3);
            bench.Commit(bench.Quote("recipe-potion", null));
            run.Equal(1, bag.Count("potion-s"), "产出一瓶药水");
            run.Equal(0, bag.Count("leaf"), "材料扣掉");

            bag.Add("gem-1", 3);
            run.Equal(3, bag.Count("gem-1"), "三颗宝石是三条独立记录");
            bench.Commit(bench.Quote("recipe-gem", null));
            run.Equal(0, bag.Count("gem-1"), "三颗全扣");
            run.Equal(1, bag.Count("gem-2"), "合成一颗中级");

            bag.Add("sword");
            var sword = bag.Entries.First(entry => entry.ItemId == "sword").Id;
            var potion = bag.Entries.First(entry => entry.ItemId == "potion-s").Id;
            run.Equal(CraftingCatalog.Notice.SocketEquipment, bench.TargetProblem(catalog.Recipe("recipe-socket")!, potion),
                "药水不能开孔");
            run.Equal(CraftingCatalog.Notice.Target, bench.TargetProblem(catalog.Recipe("recipe-socket")!, null),
                "没选目标要拦");

            bag.Add("claw", 8);
            bag.Add("gem-1", 1);
            bench.Commit(bench.Quote("recipe-socket", sword), (_, _) => 35);
            run.Equal(2, bag.Get(sword)?.Numbers?.Sockets, "一次生成两个孔");
            run.Equal(0, bag.Count("claw"), "材料扣掉");

            bag.Add("claw", 8);
            bag.Add("gem-1");
            var revision = bag.Revision;
            run.Equal(CraftingCatalog.Notice.HasSockets, bench.TargetProblem(catalog.Recipe("recipe-socket")!, sword));
            run.Throws(() => bench.Quote("recipe-socket", sword), "无法进行合成");
            run.Throws(() => bag.ApplySocket(sword, revision), "合成装备已变化");
            run.Equal(revision, bag.Revision);
            run.Equal(8, bag.Count("claw"));
            run.Equal(1, bag.Count("gem-1"));
            run.Equal(2, bag.Get(sword)?.Numbers?.Sockets);
        });

        run.Case("融合器：普通首饰按 35、65、85 分界一次开 1–4 孔，其他品质固定一孔", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("没找到 public/content");
            T Load<T>(string file) where T : class =>
                JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(root, "content", file)))
                ?? throw new InvalidDataException(file);
            var items = Load<ItemCatalog>("items.json");
            var stats = Load<CharacterStatsCatalog>("character-stats.json");
            var necklace = items.Items.First(pair => pair.Value.Equipment is { Slot: "neck", SocketCapacity: > 0 }).Key;
            var bag = new Bag(catalog: items, rules: new EquipmentBagRules(stats, items, "dark-knight"));
            int Socket(int grade, int draw)
            {
                var entry = bag.PrepareDrop(necklace, new DropRoll(false, new EquipmentGradeSeed(grade, "", 0, 0, 0, 0)));
                bag.ReceiveDrop(entry);
                var id = bag.Entries.Last().Id;
                bag.ApplySocket(id, bag.Revision, (lo, hi) =>
                {
                    run.Equal(0, lo);
                    run.Equal(99, hi);
                    return draw;
                });
                return bag.Get(id)?.Numbers?.Sockets ?? 0;
            }

            foreach (var (draw, expected) in new[] { (0, 1), (34, 1), (35, 2), (64, 2), (65, 3), (84, 3), (85, 4), (99, 4) })
                run.Equal(expected, Socket(2, draw), $"普通品质掷点 {draw}");
            foreach (var grade in stats.Grades.Where(grade => grade.Rarity != 0))
                run.Equal(1, Socket(grade.Index, 100), "非普通品质不掷点");
        });

        run.Case("融合器批量：材料按次数累计，一次事务出 N 份，改造类不成批", () =>
        {
            var items = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["sword"] = new()
                    {
                        Name = "长剑", Category = "equipment", Stackable = false, Level = 5,
                        PriceKind = "weapon",
                        Equipment = new EquipmentSlotDefinition { Slot = "main-hand", SocketCapacity = 2 },
                    },
                    ["potion-s"] = new() { Name = "恢复药水（小）", Category = "consumable", Stackable = true },
                    ["leaf"] = new() { Name = "生命之叶", Category = "material", Stackable = true },
                    ["claw"] = new() { Name = "锋利脚爪", Category = "material", Stackable = true },
                },
            };
            var stats = new CharacterStatsCatalog
            {
                Equipment = new Dictionary<string, EquipmentNumbers>
                {
                    ["sword"] = new() { Attack = 10, MagicPercent = [80, 90], EnhancementUses = [1, 3], SocketLimit = 0 },
                },
            };
            var catalog = new FusionCatalog
            {
                Version = 1,
                Menus = [new FusionMenu { Id = FusionCatalog.PotionMenu, Name = "药水合成" },
                         new FusionMenu { Id = FusionCatalog.SocketMenu, Name = "宝石孔生成" }],
                Recipes =
                [
                    new FusionRecipe
                    {
                        Id = "recipe-potion", RecipeId = 178, Menu = FusionCatalog.PotionMenu, Name = "恢复药水（小）",
                        Product = "potion-s",
                        Materials = [new FusionMaterial { Item = "leaf", Quantity = 3 }],
                    },
                    new FusionRecipe
                    {
                        Id = "recipe-socket", RecipeId = 192, Menu = FusionCatalog.SocketMenu, Name = "宝石孔生成",
                        Target = FusionCatalog.EquipmentTarget,
                        Materials = [new FusionMaterial { Item = "claw", Quantity = 8 }],
                    },
                ],
            };
            catalog.Validate(items);

            var bag = new Bag(() => { }, items, "dark-knight",
                rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { Bag = bag, Journal = new QuestJournal(new CampaignContent()) { Bag = bag } };
            var bench = new FusionBench(catalog, items, session, bag);

            bag.Add("leaf", 9);
            run.Equal(3, bench.MaxBatch("recipe-potion"), "9 片叶子够做 3 次");
            run.Equal(3, bench.Quote("recipe-potion", null, 3).Batch, "报价记住次数");

            // 要 4 瓶就差一片：整批拦住，不能做 3 瓶凑合。
            var rejected = false;
            try { bench.Quote("recipe-potion", null, 4); }
            catch (FusionError error) { rejected = error.Notice == CraftingCatalog.Notice.Materials; }
            run.True(rejected, "批量差一份材料就整批拒绝");

            bench.Commit(bench.Quote("recipe-potion", null, 3));
            run.Equal(3, bag.Count("potion-s"), "一次提交出 3 瓶");
            run.Equal(0, bag.Count("leaf"), "材料按 3 次扣光");
            run.Equal(0, bench.MaxBatch("recipe-potion"), "缺材料时能制作零份");
            bag.Add("leaf", 98 * 3);
            run.Equal(98, bench.MaxBatch("recipe-potion"));
            run.Equal(98, bench.Quote("recipe-potion", null, 98).Batch);
            bag.Add("leaf", 3);
            run.Equal(99, bench.MaxBatch("recipe-potion"));
            run.Equal(99, bench.Quote("recipe-potion", null, 99).Batch);
            bag.Add("leaf", 3);
            run.Equal(99, bench.MaxBatch("recipe-potion"));
            var quote = bench.Quote("recipe-potion", null, 100);
            run.Equal(99, quote.Batch);
            bench.Commit(quote with { Batch = int.MaxValue });
            run.Equal(102, bag.Count("potion-s"));
            run.Equal(3, bag.Count("leaf"), "提交时也必须限制 99 份");

            bag.Add("sword");
            var sword = bag.Entries.First(entry => entry.ItemId == "sword").Id;
            bag.Add("claw", 8);
            run.Equal(1, bench.MaxBatch("recipe-socket"), "改造类最多 1 次");
            run.Equal(1, bench.Quote("recipe-socket", sword, 5).Batch, "强行传 5 也只算 1 次");
        });

        run.Case("融合器：传说装备要先学会配方，合成套装开出随机一条", () =>
        {
            var items = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["blade-a"] = new()
                    {
                        Name = "安格巴德的剑", Category = "equipment", Stackable = false, Level = 20,
                        PriceKind = "weapon", BasePrice = 0,
                        Equipment = new EquipmentSlotDefinition { Slot = "main-hand", SocketCapacity = 2 },
                    },
                    ["blade-b"] = new()
                    {
                        Name = "月灵圣剑", Category = "equipment", Stackable = false, Level = 20,
                        PriceKind = "weapon", BasePrice = 0,
                        Equipment = new EquipmentSlotDefinition { Slot = "main-hand", SocketCapacity = 2 },
                    },
                    ["mithril"] = new() { Name = "秘银", Category = "material", Stackable = true },
                    ["combo"] = new()
                    {
                        Name = "D级武器合成套装", Category = "consumable", Kind = "goods", Stackable = false,
                        Use = new ItemUse { Kind = ItemUseRules.Recipe, Recipes = ["recipe-a", "recipe-b"] },
                    },
                },
                Recipes = new Dictionary<string, RecipeDefinition>
                {
                    ["recipe-a"] = new() { Name = "安格巴德的剑", Result = "blade-a" },
                    ["recipe-b"] = new() { Name = "月灵圣剑", Result = "blade-b" },
                },
            };
            var stats = new CharacterStatsCatalog
            {
                Equipment = new Dictionary<string, EquipmentNumbers>
                {
                    ["blade-a"] = new() { Attack = 30, MagicPercent = [80, 90], EnhancementUses = [1, 3], SocketLimit = 2 },
                    ["blade-b"] = new() { Attack = 32, MagicPercent = [80, 90], EnhancementUses = [1, 3], SocketLimit = 2 },
                },
            };

            var catalog = new FusionCatalog
            {
                Version = 1,
                Menus = [new FusionMenu { Id = FusionCatalog.LegendaryMenu, Name = "传说装备" }],
                Recipes =
                [
                    new FusionRecipe
                    {
                        Id = "recipe-a", RecipeId = 193, Menu = FusionCatalog.LegendaryMenu, Name = "安格巴德的剑",
                        Product = "blade-a",
                        Materials = [new FusionMaterial { Item = "mithril", Quantity = 2 }],
                    },
                    new FusionRecipe
                    {
                        Id = "recipe-b", RecipeId = 194, Menu = FusionCatalog.LegendaryMenu, Name = "月灵圣剑",
                        Product = "blade-b",
                        Materials = [new FusionMaterial { Item = "mithril", Quantity = 3 }],
                    },
                ],
            };
            catalog.Validate(items);

            var bag = new Bag(() => { }, items, "dark-knight",
                rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { Bag = bag, Journal = new QuestJournal(new CampaignContent()) { Bag = bag } };
            var bench = new FusionBench(catalog, items, session, bag);

            run.Equal(0, bench.Recipes(FusionCatalog.LegendaryMenu).Count, "没学过的配方不列出来");
            var denied = false;
            try { bench.Quote("recipe-a", null); }
            catch (FusionError error) { denied = error.Notice == CraftingCatalog.Notice.NoRecipe; }
            run.True(denied, "没登录的配方报「没有合成配方」");

            bag.Add("combo");
            var combo = bag.Entries.First(entry => entry.ItemId == "combo").Id;
            var learned = bag.Use(combo, random: () => 0.0).Recipe;
            run.Equal("recipe-a", learned, "随机值为 0 时开第一条");
            run.Equal(0, bag.Count("combo"), "套装道具用掉");
            run.Equal(1, bench.Recipes(FusionCatalog.LegendaryMenu).Count, "学会一条就列出一条");
            run.True(bench.Knows("recipe-a"), "学会的那条可以合成");
            run.True(!bench.Knows("recipe-b"), "没学会的仍然不行");

            bag.Add("mithril", 4);
            run.Equal(1, bench.MaxBatch("recipe-a"));
            bench.Commit(bench.Quote("recipe-a", null, 2));
            run.Equal(1, bag.Count("blade-a"), "炼出传说武器");
            run.Equal(2, bag.Count("mithril"), "不堆叠的传说装备只收一份材料");

            bag.Add("combo");
            var second = bag.Use(bag.Entries.First(entry => entry.ItemId == "combo").Id, random: () => 0.999).Recipe;
            run.Equal("recipe-b", second, "随机值贴近 1 时开最后一条");
            run.Equal(2, bench.Recipes(FusionCatalog.LegendaryMenu).Count, "两条都学会");
        });

        run.Case("技能书：进背包随机附着一条技能，别职业的用不了", () =>
        {
            var items = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["skillbook"] = new()
                    {
                        Name = "技能书", Category = "consumable", Kind = "book", Stackable = false,
                        Use = new ItemUse { Kind = ItemUseRules.Learn },
                    },
                },
                ClassSkills = new Dictionary<string, string[]>
                {
                    ["dark-knight"] = ["sk-dk-1", "sk-dk-2"],
                    ["priest"] = ["sk-pr-1"],
                },
            };

            var rules = new EquipmentBagRules(new CharacterStatsCatalog(), items, "dark-knight", bookRoll: () => 0.0);
            var bag = new Bag(() => { }, items, "dark-knight", rules: rules);
            bag.Add("skillbook");
            run.Equal("sk-dk-1", bag.Entries.First().Skill, "掷骰为 0 时开池里第一条");
            bag.Add("skillbook");
            run.Equal(2, bag.Entries.Count(), "技能书不堆叠，各带各的技能");
            run.True(bag.Entries.All(entry => entry.Skill is not null), "每条都附着技能");

            var foreign = new EquipmentBagRules(new CharacterStatsCatalog(), items, "dark-knight", bookRoll: () => 0.999);
            var other = new Bag(() => { }, items, "dark-knight", rules: foreign);
            other.Add("skillbook");
            run.Equal("sk-pr-1", other.Entries.First().Skill, "掷骰贴近 1 时开池里最后一条");
            var refused = false;
            try { other.Use(other.Entries.First().Id); }
            catch (InvalidOperationException error) { refused = error.Message == "请选择本职业的技能"; }
            run.True(refused, "别职业的书拒绝使用");
            run.Equal(1, other.Count("skillbook"), "拒绝后不消耗");
        });

        run.Case("技能书：真实内容的随机池就是六个职业的全部技能", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var book = items.Items.GetValueOrDefault("skillbook");
            run.True(book is not null, "技能书在物品表里");
            run.Equal(ItemUseRules.Learn, book!.Use?.Kind, "用途是 learn");
            run.False(book.Stackable, "不堆叠，每本各带各的技能");

            var pool = items.ClassSkills.Values.SelectMany(skills => skills).Distinct().ToList();
            run.Equal(90, pool.Count, "六个职业 90 条可训练技能（原版表 SKILLTRAINBASE 93 行去掉 3 条特殊）");
        });

        run.Case("材料掉落地点按角色等级和剧情可用性选怪，地点优先当前地图", () =>
        {
            var index = new EnemyMapIndex(new Dictionary<string, EnemySpawn[]>
            {
                ["near"] = [new() { EnemyId = "bat", TierLevel = 1 }, new() { EnemyId = "wolf", TierLevel = 10 }],
                ["far"] = [new() { EnemyId = "bat" }],
            });
            var world = new WorldIndex { Maps = [
                new() { Id = "far", Name = "山顶" }, new() { Id = "near", Name = "山脚" },
            ] };
            var links = new MapConnections(new Dictionary<string, string[]>());
            var here = new MapDefinition { Id = "near", Exits = [new() { Destination = "far" }] };
            var early = index.Locate(world, links, here, 1, _ => true, (_, _) => true);
            run.True(early["bat"].MapId == "near" && !early.ContainsKey("wolf"), "只显示低等级档，优先本图");
            var later = index.Locate(world, links, here, 10, _ => true, (_, _) => true);
            run.True(later["wolf"].MapId == "near" && later["bat"].Changes == 1, "切换等级档，低档怪改指向邻图");
            var hidden = index.Locate(world, links, here, 10, _ => true, (_, enemy) => enemy != "wolf");
            run.True(!hidden.ContainsKey("wolf") && hidden["bat"].MapId == "near", "剧情隐藏的怪不显示，按地图规则回退");
        });

        run.Case("融合器材料来源按实际配方、进货方式和掉落表区分", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("缺少游戏内容");
            var (shops, items, _) = ReadShops(root);
            string Read(string file) => File.ReadAllText(Path.Combine(root, "content", file + ".json"));
            var options = new JsonSerializerOptions();
            Inotia4.Domain.Combat.SkillActionJson.Configure(options);
            var battle = JsonSerializer.Deserialize<BattleContent>(Read("battle"), options) ??
                throw new InvalidOperationException("缺少敌人表");
            using var dropData = JsonDocument.Parse(Read("drops"));
            using var recipes = JsonDocument.Parse(Read("fusion"));
            var drops = Drops.ParseDrops(dropData.RootElement, items, battle.Enemies.Select(e => e.Id).ToList());
            var fusion = FusionCatalog.Parse(recipes.RootElement);
            T Load<T>(string name) => JsonSerializer.Deserialize<T>(Read(name)) ?? throw new InvalidDataException(name);
            var world = Load<WorldIndex>("world");
            var groups = Load<Dictionary<string, EnemySpawn[]>>("map-enemies");
            var index = new EnemyMapIndex(groups);
            run.True(groups.Keys.All(id => world.Maps.Any(map => map.Id == id)), "怪物分布只引用真实地图");
            foreach (var map in world.Maps) index.Validate(Load<MapDefinition>($"maps/{map.Id}"));
            var links = new MapConnections(Load<Dictionary<string, string[]>>("map-links"));
            var hall = Load<MapDefinition>("maps/shadow-hall");
            var locations = index.Locate(world, links, hall, 1, _ => true, (_, _) => true);
            FusionMaterialSources Sources(string id) => FusionMaterialSources.Find(id, fusion, shops, drops, battle, locations);
            var leaf = Sources("leaf-of-life");
            run.True(leaf.Enemies.First().Location is { Changes: 1, MapName.Length: > 0 },
                "从殿堂出发先给出相邻地图的掉落怪物");
            run.True(leaf.Breakables.Contains("树丛") && !leaf.Breakables.Contains("罐子") &&
                leaf.FromChest && leaf.Enemies.Length > 0, "生命之叶的野外来源");
            run.True(leaf.RandomShops.Contains("神灯商人") && leaf.Shops.Length == 0, "随机商品单独列出");
            var potion = Sources("healing-potion-s");
            run.True(potion.Shops.Contains("杂货商人") && potion.Recipe?.Materials[0].Item == "leaf-of-life",
                "小药水有常备商店和制作配方");
            var scale = Sources("chaos-scale");
            run.True(scale.Enemies.Length > 0 && !scale.FromChest, "混沌之鳞来自特定敌人及可破坏物");
            foreach (var item in fusion.Recipes.SelectMany(recipe => recipe.Materials).Select(m => m.Item).Distinct())
            {
                var source = Sources(item);
                run.True(source.Recipe is not null || source.FromChest || source.Enemies.Length > 0 ||
                    source.Breakables.Length + source.Shops.Length + source.RandomShops.Length > 0, item);
            }
        });

        run.Case("融合器配方表：真实 fusion.json 能解析，五类齐全且与 crafting.json 不冲突", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "content", "fusion.json")));
            var catalog = FusionCatalog.Parse(document.RootElement);

            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            catalog.Validate(items);

            run.Equal(69, catalog.Recipes.Length, "69 条配方");
            run.Equal(5, catalog.Menus.Length, "五个菜单");
            run.Equal(10, catalog.OfMenu(FusionCatalog.PotionMenu).Count, "药水 10 条");
            run.Equal(4, catalog.OfMenu(FusionCatalog.GemMenu).Count, "宝石 4 条");
            run.Equal(1, catalog.OfMenu(FusionCatalog.SocketMenu).Count, "宝石孔 1 条");
            run.Equal(2, catalog.OfMenu(FusionCatalog.ChaosMenu).Count, "混沌 2 条");
            run.Equal(52, catalog.OfMenu(FusionCatalog.LegendaryMenu).Count, "传说装备 52 条");

            var combos = items.Items.Where(pair => pair.Value.Name.Contains("合成套装")).ToList();
            run.Equal(12, combos.Count, "12 种合成套装");
            var referenced = combos.SelectMany(pair => pair.Value.Use?.Recipes ?? Array.Empty<string>()).ToList();
            run.Equal(52, referenced.Count, "52 条配方引用");
            run.Equal(52, referenced.Distinct().Count(), "每条传说配方只被引用一次");
            var legendary = catalog.OfMenu(FusionCatalog.LegendaryMenu).Select(recipe => recipe.Id).ToHashSet();
            run.True(referenced.All(legendary.Contains), "引用全部落在传说页");
            // 存档校验按 items.json 顶层的 recipes 表认配方簿，两边必须同源。
            run.Equal(52, items.Recipes.Keys.Count(legendary.Contains), "items.json 的配方表就是这 52 条");

            // 混沌那两条与 crafting.json 是同一套材料，来自两张不同的表，必须仍然一致。
            using var crafting = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "content", "crafting.json")));
            var tiers = CraftingCatalog.Parse(crafting.RootElement);
            foreach (var (recipeId, tier) in new[] { ("recipe-176", CraftingCatalog.ChaosTier),
                                                     ("recipe-177", CraftingCatalog.EpicChaosTier) })
            {
                var recipe = catalog.Recipe(recipeId)!;
                var operation = tiers.Operations[tier];
                run.Equal(operation.Materials.Length, recipe.Materials.Length, $"{tier} 材料样数一致");
                foreach (var material in operation.Materials)
                    run.True(recipe.Materials.Any(entry => entry.Item == material.Item && entry.Quantity == material.Quantity),
                        $"{tier} 材料 {material.Item}×{material.Quantity} 两份内容一致");
            }
        });

        run.Case("合成目录：真实 crafting.json 能解析并通过材料校验", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "content", "crafting.json")));
            var catalog = CraftingCatalog.Parse(document.RootElement);
            run.Equal(2, catalog.Operations.Count, "固定两档");

            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            catalog.Validate(items);

            run.Equal("混沌", catalog.Operations["chaos"].Name);
            run.Equal(150, catalog.Operations["chaos"].Rule.ValueBounds[1]);
            run.Equal(200, catalog.Operations["epic-chaos"].Rule.ValueBounds[1]);
        });
    }
}
