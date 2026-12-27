namespace Inotia4.Domain.Tests;

using static TestData;

internal static class ShopTests
{
    public static void Register(Harness run)
    {
        run.Case("神灯商人：杂货店可买神灯，神灯商人常备两种增益卷轴和开放之符文", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("没找到 public/content");
            var (catalog, items, stats) = ReadShops(root);
            var bag = new Bag(catalog: items);
            var session = new Session { StartMap = "shadow-camp", Bag = bag };
            session.GainMoney(7700);
            var vendor = new Storefront(catalog, items, stats, session, "merchandise-dealer-b09d9585", "shadow-camp");
            run.Equal(400, vendor.Buy(vendor.Offers.First(offer => offer.Instance.ItemId == "lamp").Id, 1));
            run.Equal(ItemUseRules.Merchant, bag.Use(bag.Entries.Single().Id).Kind);
            var lamp = new Storefront(catalog, items, stats, session, catalog.LampShop, "shadow-camp",
                new LcgRandom(7).Next);
            foreach (var (item, price) in new[]
                     {
                         (PartyScrolls.Potential, 1700), (PartyScrolls.Experience, 3600), (ItemUseRules.AbsoluteRune, 2000),
                     })
            {
                var offer = lamp.Offers.Single(offer => !offer.Limited && offer.Instance.ItemId == item);
                run.Equal(price, lamp.Buy(offer.Id, 1));
                run.Equal(1, bag.Count(item));
            }
            run.Equal(0, session.Money);
            var rune = bag.Entries.Single(entry => entry.ItemId == ItemUseRules.AbsoluteRune);
            run.Equal(ItemUseRules.DungeonUseHint, BagMenu.UseProblem(bag, rune));
            run.Throws(() => bag.Use(rune.Id), ItemUseRules.DungeonUseHint);
            run.Equal(1, bag.Count(ItemUseRules.AbsoluteRune));
        });

        run.Case("商店表：真实 shops.json 能解析，装备键序与内容一致", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var stats = JsonSerializer.Deserialize<CharacterStatsCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "character-stats.json")))!;
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "content", "shops.json")));
            var catalog = ShopCatalog.Parse(document.RootElement, stats);

            run.Equal(18, catalog.Shops.Count, "固定十八家店");
            run.Equal("神灯商人", catalog.Shops[catalog.LampShop].Name);
            run.Equal(15, catalog.Grades.Length);
            run.Equal(662, catalog.Equipment.Count, "662 条装备模板");

            // 随机货架取「前 64 条」，所以装备表的键序必须与 JSON 一致，字典枚举顺序得当作契约。
            var first = catalog.Equipment.Keys.Take(3).ToArray();
            run.Equal("dagger short-sword dirk", string.Join(' ', first), "装备键序按内容原样");

            var dagger = catalog.Equipment["dagger"];
            run.Equal(15, dagger.Variants!.Length, "十五档");
            run.Equal(128, dagger.ConcealedPrices.Length, "128 级隐匿报价");
            run.Equal(4, dagger.Variants[0].Attack, "生锈的匕首攻击");
            run.Equal("生锈的", dagger.Variants[0].GradeName);
            run.Equal(3, catalog.MapShopLevels["shadow-training-dungeon1-5e8c19b4"], "地图等级");

            // 分类图片齐全：每家店的分类都要有图标与选中态图标，否则商店面板画不出来。
            foreach (var shop in catalog.Shops.Values)
                foreach (var category in shop.Categories)
                {
                    run.True(catalog.Assets.ContainsKey($"{category}-selected"), $"{category} 缺少选中态图片");
                    run.True(items.Items.Count > 0);
                }
        });

        run.Case("商店估价：买价与卖价逐项对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "shop-prices.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 shop-prices.json 基准"); return; }

            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var stats = JsonSerializer.Deserialize<CharacterStatsCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "character-stats.json")))!;

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));

            ItemInstance Worn(string id) => new()
            {
                Id = "owned-1",
                ItemId = id,
                Enhancement = 5,
                Numbers = new ItemNumbers
                {
                    MagicPercent = 80,
                    Sockets = 2,
                    EnhancementUses = 3,
                    BaseAttack = 11,
                    BaseDefense = 4,
                    EnhancementRule = new EnhancementRule { Step = 2, Threshold = 4, Extra = 3 },
                    Modifiers = { new Modifier { Stat = "strength", Value = 3 }, new Modifier { Stat = "criticalRate", Value = 9 } },
                },
            };

            foreach (var row in document.RootElement.GetProperty("rows").EnumerateArray())
            {
                var id = row[0].GetString()!;
                run.Equal(row[1].GetInt32(), ShopValues.ItemValue(items, stats, id), $"{id} 裸价");
                run.Equal(row[2].GetInt32(), ShopValues.ItemValue(items, stats, id, Worn(id)), $"{id} 穿戴价");
            }

            foreach (var row in document.RootElement.GetProperty("sales").EnumerateArray())
            {
                var id = row[0].GetString()!;
                run.Equal(row[1].GetInt32(), ShopValues.SaleValue(ShopValues.ItemValue(items, stats, id)), $"{id} 回收价");
            }

            run.Equal(0, ShopValues.SaleValue(0), "零价物品没有回收价");
        });

        run.Case("商店：分类货架按物品种类铺满十六格", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var session = new Session { StartMap = "shadow-camp" };
            var shop = new Storefront(catalog, items, stats, session, "weapons-dealer-f31d78ce", "shadow-camp");

            run.Equal("dagger", shop.Category, "默认选中第一个分类");
            run.Equal(9, shop.Offers.Count, "内容里九把可售匕首，全部上架");
            run.True(shop.Offers.Count <= 16, "货架显示前十六格");

            foreach (var offer in shop.Offers)
            {
                run.Equal("dagger", items.Get(offer.Instance.ItemId).Kind, "只上匕首");
                run.False(offer.Limited, "分类货架不限购");
                run.True(offer.Instance.Numbers is not null, "分类货架是装备，必须掷数值");
            }

            var before = shop.Offers[0].Id;
            shop.SelectCategory("dagger");
            run.Equal(before, shop.Offers[0].Id, "同一分类不重铺");
            shop.SelectCategory("longsword");
            run.Equal("longsword", items.Get(shop.Offers[0].Instance.ItemId).Kind, "换分类后换成长剑");

            var missing = false;
            try { shop.SelectCategory("shield"); }
            catch (InvalidOperationException) { missing = true; }
            run.True(missing, "分类不在店内要报错");
        });

        run.Case("商店：限定货位全图共十六格，换图才清空", () =>
        {
            var visits = new ShopVisits();
            visits.EnterMap("shadow-camp");

            var firstCapacity = 0;
            var first = visits.Open("a", capacity =>
            {
                firstCapacity = capacity;
                return Enumerable.Range(0, 10).Select(index => FakeOffer($"a-{index}")).ToList();
            });
            run.Equal(16, firstCapacity, "第一家店拿到十六格");
            run.Equal(10, first.Count);

            var secondCapacity = 0;
            visits.Open("b", capacity => { secondCapacity = capacity; return []; });
            run.Equal(6, secondCapacity, "货位按已占用数递减");

            var again = visits.Open("a", _ => throw new Exception("不该再上货"));
            run.Equal(10, again.Count);
            run.Equal("a-0", again[0].Id);

            run.Equal("merchandise-1", visits.Identity());
            run.Equal("merchandise-2", visits.Identity());

            visits.EnterMap("shadow-camp");
            var sameMap = 0;
            visits.Open("c", capacity => { sameMap = capacity; return []; });
            run.Equal(6, sameMap, "同图不清空");

            visits.EnterMap("silent-cave-depths");
            var newMap = 0;
            visits.Open("d", capacity => { newMap = capacity; return []; });
            run.Equal(16, newMap, "换图后货位复位");

            var state = visits.CaptureState();
            var restored = new ShopVisits();
            restored.RestoreState(state);
            var restoredCapacity = 0;
            restored.Open("e", capacity => { restoredCapacity = capacity; return []; });
            run.Equal(16 - 0, restoredCapacity, "还原后按同一张图继续");
        });

        run.Case("商店：货架不超过十六格，全图限购货合计也就十六件", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var session = new Session { StartMap = "shadow-camp", PlayerLevel = 10 };

            var crooked = new Storefront(catalog, items, stats, session, "crooked-street-vendor-582a688d",
                "shadow-camp", new LcgRandom().Next);
            run.True(crooked.Offers.Count is > 4 and <= 16, "四件常驻 + 随机货，最多十六格");
            run.Equal(4, crooked.Offers.Count(offer => !offer.Limited), "常驻商品四件");

            var lamp = new Storefront(catalog, items, stats, session, "lamp-dealer-007", "shadow-camp",
                new LcgRandom(7).Next);
            var limited = crooked.Offers.Count(offer => offer.Limited) + lamp.Offers.Count(offer => offer.Limited);
            run.True(limited <= 16, $"全图限购货 {limited} 件不该超过十六");

            var weapons = new Storefront(catalog, items, stats, new Session { StartMap = "shadow-camp" },
                "weapons-dealer-f31d78ce", "shadow-camp");
            run.True(weapons.Offers.Count is > 0 and <= 16, $"货架 {weapons.Offers.Count} 件，不超过十六");
        });

        run.Case("商店：买价按店家倍率、卖价按回收价，金币一进一出", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var bag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { StartMap = "shadow-camp", Bag = bag };
            var shop = new Storefront(catalog, items, stats, session, "merchandise-dealer-b09d9585", "shadow-camp");

            var potion = shop.Offers.First(offer => offer.Instance.ItemId == "healing-potion-s");
            var price = ShopValues.ItemValue(items, stats, "healing-potion-s");
            run.Equal(price, shop.BuyPrice(potion.Id), "杂货店倍率 100%，价格就是估价");

            session.GainMoney(price * 3);
            var paid = shop.Buy(potion.Id, 2);
            run.Equal(price * 2, paid, "买两瓶的钱");
            run.Equal(price, session.Money, "钱包扣掉");
            run.Equal(2, bag.Count("healing-potion-s"), "两瓶入包");

            var tooMany = false;
            try { shop.Buy(potion.Id, 100); }
            catch (InvalidOperationException error) when (error.Message.Contains("购买数量无效")) { tooMany = true; }
            run.True(tooMany, "超过一组要拦");

            var entry = bag.Entries.First(item => item.ItemId == "healing-potion-s");
            var sale = shop.SellPrice(entry);
            run.Equal(ShopValues.SaleValue(price), sale, "回收价");
            var earned = shop.Sell(entry.Id, 1);
            run.Equal(sale, earned, "卖一瓶的收入");
            run.Equal(price + sale, session.Money, "钱回到钱包");
            run.Equal(1, bag.Count("healing-potion-s"), "背包剩一瓶");

            session.PartyModifiers = () => new Dictionary<string, int>
            {
                ["buy-discount"] = 100,
                ["sell-price"] = 200,
            };
            run.Equal(price - price / 10, shop.BuyPrice(potion.Id), "一成折扣");
            run.Equal(ShopValues.SaleValue(price) + ShopValues.SaleValue(price) / 5, shop.SellPrice(entry), "两成加成");

            var rare = new Storefront(catalog, items, stats, new Session { StartMap = "shadow-camp" }, "rare-items-dealer-2d609a7f",
                "shadow-camp", new LcgRandom(3).Next);
            var limited = rare.Offers.First();
            run.True(limited.Limited, "珍品店都是掷出来的限购货");
            var overLimit = false;
            try { rare.Buy(limited.Id, 2); }
            catch (InvalidOperationException error) when (error.Message.Contains("购买数量无效")) { overLimit = true; }
            run.True(overLimit, "限购一件");
        });

        run.Case("一键出售：品质上限、锁定保留、金币与单价一致", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var bag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { StartMap = "shadow-camp", Bag = bag, Journal = new QuestJournal() };
            var shop = new Storefront(catalog, items, stats, session, "merchandise-dealer-b09d9585", "shadow-camp");

            // 两瓶药水（一个堆叠实例）、两件普通档匕首（默认第 2 档＝稀有度 0）。
            session.GainMoney(1000000);
            shop.Buy(shop.Offers.First(offer => offer.Instance.ItemId == "healing-potion-s").Id, 2);
            bag.Add("dagger");
            bag.Add("dagger");

            var daggers = bag.Entries.Where(entry => entry.ItemId == "dagger").ToList();
            var potion = bag.Entries.First(entry => entry.ItemId == "healing-potion-s");
            run.True(daggers.Count == 2, "两把匕首入包");
            run.Equal(2, potion.Quantity, "两瓶药水堆在一格");
            run.True(daggers.All(entry => entry.Numbers?.Grade is 2), "匕首按默认档掷出普通（第 2 档）");
            run.True(items.Items["dagger"].Sellable, "匕首可出售");

            // 仅装备：药水不进账单，两把匕首都在。
            var gearOnly = shop.QuoteBulkSale(0, equippedOnly: true);
            run.Equal(2, gearOnly.Count, "仅装备时只有两把匕首");

            // 不勾仅装备：药水加匕首都能卖。
            var full = shop.QuoteBulkSale(0);
            run.Equal(4, full.Count, "普通档四件全可卖");
            run.Equal(2, full.Items.Count, "同品质匕首合并，药水堆叠单列");
            run.Equal(2, full.Items.Single(line => line.ItemId == "dagger").Quantity, "匕首合计两件");
            run.Equal(2, full.Items.Single(line => line.Rating is null).Quantity, "药水按瓶数计");
            run.Equal(full.Total, full.Items.Sum(line => line.Income), "逐行合计等于整批售价");
            run.Equal(0, gearOnly.Items.Single().Rating, "仅装备排除药水");

            // 珍稀档上限不改变这四件（包里没有更高品质的货）。
            run.Equal(4, shop.QuoteBulkSale(3).Count, "珍稀档同样四件");

            // 锁住药水堆与一把匕首：堆叠锁整格，数量一起算。
            bag.SetLocked(potion.Id, true);
            bag.SetLocked(daggers[0].Id, true);

            var quote = shop.QuoteBulkSale(3);
            run.Equal(1, quote.Count, "只剩没锁的那把匕首");
            run.Equal(1, quote.Items.Single().Quantity, "锁定物品不出现在预览明细里");
            run.Equal(3, quote.Locked, "锁住的是两瓶药水加一把匕首");
            run.Equal((long)shop.SellPrice(daggers[1]), quote.Total, "账单金额 = 单价 × 件数");

            // 锁定物品点不进交易，先给提示。
            var trade = new ShopTrade(shop, session);
            run.True(trade.Select(TradeKind.Sell, daggers[0].Id), "选得中锁住的装备");
            run.Equal(TradeStep.Notice, trade.Step, "锁定直接落提示");
            run.True(trade.NoticeMessage.Contains("锁定"), "提示说的是锁定");

            var moneyBefore = session.Money;
            var rejected = false;
            try { shop.Sell(daggers[0].Id, 1); }
            catch (InvalidOperationException error) when (error.Message.Contains("锁定")) { rejected = true; }
            run.True(rejected, "跳过界面的单件出售也必须保护收藏");
            run.Equal(moneyBefore, session.Money);
            run.Equal(2, bag.Count("dagger"));

            // 真正整批卖：按珍稀档全清（未锁部分）。锁住的堆叠药水整格保留。
            var before = session.Money;
            var earned = shop.SellBulk(3);
            run.Equal(before + earned, session.Money, "金币进账");
            run.Equal(2, bag.Count("healing-potion-s"), "锁住的药水两瓶都在");
            run.Equal(1, bag.Entries.Count(entry => entry.ItemId == "dagger"), "锁住的匕首还在");
            run.True(bag.Entries.First(entry => entry.ItemId == "dagger").Locked, "剩件的锁还在");

            // 空手再点：只剩锁住的，没有可卖物品。
            var empty = shop.QuoteBulkSale(3);
            run.Equal(0, empty.Count, "卖完之后没有可卖的");
            run.Equal("锁定的物品先解锁才能出售", empty.EmptyReason, "只剩锁定时点明原因");
            var thrown = false;
            try { shop.SellBulk(3); }
            catch (InvalidOperationException error) when (error.Message.Contains("锁定的物品")) { thrown = true; }
            run.True(thrown, "空手整批卖要拦");

            // 品质参数非法要拦。
            var badRange = false;
            try { shop.QuoteBulkSale(4); }
            catch (InvalidOperationException error) when (error.Message.Contains("出售品质无效")) { badRange = true; }
            run.True(badRange, "品质上限超出范围要拦");
        });

        run.Case("一键出售：品质分档、仅装备开关与高品保留", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var bag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { StartMap = "shadow-camp", Bag = bag, Journal = new QuestJournal() };
            var shop = new Storefront(catalog, items, stats, session, "merchandise-dealer-b09d9585", "shadow-camp");

            bag.Add("healing-potion-s");
            bag.Add("dagger");

            // 仅装备：药水不进账单，匕首在。
            var gearOnly = shop.QuoteBulkSale(0, equippedOnly: true);
            run.Equal(1, gearOnly.Count, "仅装备时只有匕首");
            var mixed = shop.QuoteBulkSale(0);
            run.Equal(2, mixed.Count, "不勾仅装备时药水加匕首都能卖");

            // 评分口径：普通档匕首评 0，珍稀档评 3。
            var dagger = bag.Entries.First(entry => entry.ItemId == "dagger");
            var definition = items.Items["dagger"];
            run.Equal(0, ItemRating.Of(definition, dagger.ItemId, dagger, stats), "默认档匕首评普通");
            run.Equal("普通", ItemRating.LabelOf(0), "普通的名字");
            run.Equal("珍稀", ItemRating.LabelOf(3), "珍稀的名字");
            run.Equal(3, ItemRating.OfRarity(4), "稀有度 4 按珍稀计");
            var rareGrade = stats.Grades.First(grade => grade.Rarity >= ItemRating.MaxRating);
            bag.ReceiveDrop(bag.PrepareDrop("dagger", new DropRoll(true,
                new EquipmentGradeSeed(rareGrade.Index, rareGrade.Name, 0, 0, 0, 0))));
            var rows = shop.QuoteBulkSale(3, equippedOnly: true).Items;
            run.Equal(2, rows.Count, "同名不同品质的装备分行列出");
            run.Equal(3, rows[0].Rating, "高品质装备排在前面");
            run.Equal(0, rows[1].Rating, "普通装备另列一行");
        });
        run.Case("一键出售：清单即账单、上限拦截与空原因文案", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            Bag NewBag() => new(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));

            // 一件珍稀匕首 + 一瓶药水：品质筛选只管装备，药水在最低档也照卖。
            var bag = NewBag();
            var session = new Session { StartMap = "shadow-camp", Bag = bag, Journal = new QuestJournal() };
            var shop = new Storefront(catalog, items, stats, session, "merchandise-dealer-b09d9585", "shadow-camp");

            var rareGrade = stats.Grades.First(grade => grade.Rarity >= ItemRating.MaxRating);
            bag.ReceiveDrop(bag.PrepareDrop("dagger", new DropRoll(true,
                new EquipmentGradeSeed(rareGrade.Index, rareGrade.Name, 0, 0, 0, 0))));
            bag.Add("healing-potion-s");

            var rare = bag.Entries.First(entry => entry.ItemId == "dagger");
            run.Equal(ItemRating.MaxRating, ItemRating.Of(items.Items["dagger"], rare.ItemId, rare, stats), "匕首按珍稀档算");

            var low = shop.QuoteBulkSale(0);
            run.Equal(1, low.Count, "普通档下只卖药水，珍稀匕首保留");
            var potionPrice = (long)shop.SellPrice(bag.Entries.First(entry => entry.ItemId == "healing-potion-s"));
            run.Equal(potionPrice, low.Total, "账单金额只含药水");

            var before = session.Money;
            var sold = shop.SellBulk(0);
            run.Equal(low.Total, sold, "实际卖得的钱与账单一致");
            run.Equal(sold, low.Items.Single().Income, "低档预览只含药水，明细与实际成交相同");
            run.Equal(before + low.Total, session.Money, "金币按账单入账");
            run.True(bag.Entries.Any(entry => entry.ItemId == "dagger"), "超档匕首没被卖");
            run.True(!bag.Entries.Any(entry => entry.ItemId == "healing-potion-s"), "药水已卖光");

            // 勾仅装备且只剩锁住的装备：空原因要说「锁定」，不能说「没有装备」。
            bag.SetLocked(rare.Id, true);
            var lockedGear = shop.QuoteBulkSale(3, equippedOnly: true);
            run.Equal(0, lockedGear.Count, "锁住的匕首不进账单");
            run.Equal("锁定的物品先解锁才能出售", lockedGear.EmptyReason, "锁住装备时的空原因");

            // 任务物品被锁时，只在它会进入本次筛选范围时提醒。
            var questId = items.Items.First(pair => pair.Value.Category == "quest").Key;
            bag.Add(questId);
            var quest = bag.Entries.First(entry => entry.ItemId == questId);
            bag.SetLocked(quest.Id, true);
            run.False(shop.QuoteBulkSale(3, equippedOnly: true).LockedContainsUnsellable, "仅装备时不提任务物品");
            run.True(shop.QuoteBulkSale(3).LockedContainsUnsellable, "全选时提醒锁定的任务物品");

            // 钱包已经快到上限：整批拒绝，金币和背包都不动。
            var bag2 = NewBag();
            var session2 = new Session { StartMap = "shadow-camp", Bag = bag2, Journal = new QuestJournal() };
            bag2.Add("healing-potion-s", 2);
            var shop2 = new Storefront(catalog, items, stats, session2, "merchandise-dealer-b09d9585", "shadow-camp");
            var price = shop2.QuoteBulkSale(0).Total;
            session2.GainMoney((int)(int.MaxValue - price + 1));
            var capped = false;
            try { shop2.SellBulk(0); }
            catch (InvalidOperationException error) when (error.Message.Contains("此物品无法出售")) { capped = true; }
            run.True(capped, "超过钱包上限整批拒绝");
            run.Equal(2, bag2.Count("healing-potion-s"), "拒绝后背包原封不动");
            run.Equal((long)int.MaxValue - price + 1, session2.Money, "拒绝后金币原封不动");
        });
    }
}
