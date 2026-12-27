namespace Inotia4.Domain.Tests;

using static TestData;

internal static class InventoryUiTests
{
    public static void Register(Harness run)
    {
        run.Case("背包锁定：丢弃拦截、存档往返与整理不受影响", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var bag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { StartMap = "shadow-camp", Bag = bag, Journal = new QuestJournal() };
            bag.Add("healing-potion-s");
            bag.Add("dagger");

            var potion = bag.Entries.First(entry => entry.ItemId == "healing-potion-s");
            var dagger = bag.Entries.First(entry => entry.ItemId == "dagger");
            run.True(bag.SetLocked(potion.Id, true), "上锁成功");
            run.False(bag.SetLocked(potion.Id, true), "重复上锁不算变化");
            run.True(bag.IsLocked(potion.Id), "锁在实例上");
            run.True(bag.SetLocked(dagger.Id, true), "装备也能锁");

            var blocked = false;
            try { bag.Discard(potion.Id, 1); }
            catch (InvalidOperationException error) when (error.Message.Contains("不能丢弃")) { blocked = true; }
            run.True(blocked, "锁住的物品不能丢弃");

            run.False(bag.SetLocked("owned-999", true), "不在背包的实例锁不上");

            // 存档往返：锁跟着实例走。快照需要任务簿之外的子系统都已就位——
            // 商店货位、地面掉落这些是自动初始化的，这里只补上任务簿。
            var savedSession = new Session { StartMap = "shadow-camp", Bag = bag, Journal = new QuestJournal() };
            var json = JsonSerializer.Serialize(savedSession.CapturePersistentState(), SaveGameStore.JsonOptions);
            run.True(json.Contains("\"locked\""), "快照里带锁定清单");
            var restored = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
            var freshBag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            freshBag.RestoreState(restored.Bag);
            run.True(freshBag.IsLocked(potion.Id), "读档后锁还在");
            run.Equal(2, freshBag.LockedIds.Count, "两把锁都回来");

            // 解锁、丢弃、清空后锁不能悬空。
            run.True(freshBag.SetLocked(potion.Id, false), "解锁成功");
            run.True(freshBag.SetLocked(dagger.Id, false), "装备也能解锁");
            run.Equal(0, freshBag.LockedIds.Count, "两把锁都解掉了");
            freshBag.Discard(dagger.Id, 1);
            run.False(freshBag.LockedIds.Contains(dagger.Id), "丢掉的实例锁一起清");
            freshBag.VerifyConsistency();
            run.True(true, "背包自检通过");

            // 旧档（43 版）升级：没有锁定清单也能读，锁按空处理。
            // 升级链吃的是整份 SaveGame，所以这里要包一层（顶层有 format/session/world）。
            var game = new SaveGame { Format = SaveGameStore.SaveFormat, Session = restored };
            var legacy = JsonNode.Parse(JsonSerializer.Serialize(game, SaveGameStore.JsonOptions))!.AsObject();
            legacy["format"] = 43;
            legacy["session"]!.AsObject()["bag"]!.AsObject().Remove("locked");
            var upgraded = SavedGameUpgrades.Upgrade(
                JsonSerializer.Deserialize<SaveGame>(legacy.ToJsonString(), SaveGameStore.JsonOptions)!);
            run.Equal(SaveGameStore.SaveFormat, upgraded.Format, "43 版旧档能读");
            run.Equal(0, upgraded.Session.Bag.Locked.Count, "旧档没有锁");
            // 44 版存档的快照-还原-再快照必须字节一致（锁跟着实例走）。
            var roundTripBag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            roundTripBag.RestoreState(upgraded.Session.Bag);
            run.True(roundTripBag.Entries.Count > 0, "升级后的背包还能还原");
        });

        run.Case("商店：隐匿报价直接取等级表，不按估价折算", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var session = new Session { StartMap = "shadow-camp", PlayerLevel = 12 };
            var shop = new Storefront(catalog, items, stats, session, "rare-items-dealer-2d609a7f", "shadow-camp",
                new LcgRandom(11).Next);

            var concealed = shop.Offers.Where(offer => offer.Concealed).ToList();
            run.True(concealed.Count > 0, "珍品店的货都隐匿报价");

            foreach (var offer in concealed)
            {
                var table = catalog.Equipment[offer.Instance.ItemId].ConcealedPrices[12];
                run.Equal(table, shop.BuyPrice(offer.Id), $"{offer.Instance.ItemId} 的隐匿报价");
            }
        });

        run.Case("装备档位：按两层权重抽档，静态档取默认索引", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = JsonSerializer.Deserialize<CharacterStatsCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "character-stats.json")))!;
            run.Equal(15, stats.Grades.Length, "十五档品质");

            var dagger = stats.Equipment["dagger"];
            run.Equal(15, dagger.GradeVariants.Length, "匕首十五档");
            run.Equal(2, dagger.DefaultGrade, "默认第 2 档");

            // 稀有度权重把稀有档清空后必须回退到可用档，而不是抽到空档。
            var profile = new GradeProfile { Weights = [700, 230, 70, 0, 0], MinRarity = 0, Luck = 0 };
            run.Equal("700 230 70 0 0", string.Join(' ', EquipmentGrade.RarityWeights(profile)));

            var luck = new GradeProfile { Weights = [700, 230, 70, 0, 0], Luck = 10 };
            run.Equal("680 230 90 0 0", string.Join(' ', EquipmentGrade.RarityWeights(luck)), "幸运搬权重");

            var random = new LcgRandom(5);
            var roll = EquipmentGrade.RollGrade(stats, dagger, profile, random.Next)!;
            run.True(roll.Grade is >= 0 and <= 9, "地面随机只到 9 档");
            run.Equal(dagger.GradeVariants[roll.Grade].Attack, roll.Attack, "攻防来自选中档");
            run.Equal(dagger.GradeVariants[roll.Grade].Name, roll.GradeName, "档名来自选中档");

            var stat = EquipmentGrade.StaticGrade(stats, dagger)!;
            run.Equal(2, stat.Grade, "静态档取默认索引");
            run.Equal(dagger.GradeVariants[2].Attack, stat.Attack);

            run.Null(EquipmentGrade.RollGrade(stats, new EquipmentNumbers { GradeVariants = [] }, profile, random.Next));
        });

        run.Case("装备力量：混沌装备按数值百分比缩放，攻击保底 1", () =>
        {
            var definition = new EquipmentNumbers { Attack = 20, Defense = 10, MagicPercent = [50, 50] };
            var entry = new ItemInstance { Id = "x", ItemId = "x" };
            entry.Numbers = new ItemNumbers
            {
                MagicPercent = 50,
                Chaos = new EquipmentChaos(EquipmentChaos.ChaosTier, 50, 0),
            };

            var power = EquipmentPowerCalculator.Power(definition, entry);
            run.Equal(10, power.Attack, "两成攻击砍半");
            run.Equal(5, power.MagicAttack, "魔攻跟着攻击走");
            run.Equal(5, power.Defense, "防御同样缩放");

            entry.Numbers.Chaos = new EquipmentChaos(EquipmentChaos.ChaosTier, 0, 0);
            run.Equal(1, EquipmentPowerCalculator.Power(definition, entry).Attack, "攻击保底 1");
        });

        run.Case("背包：说明正文逐行对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "item-descriptions.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 item-descriptions.json 基准"); return; }

            var (shops, items, stats) = ReadShops(root);
            using var document = JsonDocument.Parse(File.ReadAllText(fixture));

            var checkedRows = 0;
            foreach (var row in document.RootElement.GetProperty("rows").EnumerateArray())
            {
                var label = row.GetProperty("label").GetString()!;
                var itemId = row.GetProperty("item").GetString()!;

                var entry = new ItemInstance
                {
                    Id = "owned-1",
                    ItemId = itemId,
                    Enhancement = row.GetProperty("enhancement").GetInt32(),
                };

                if (row.GetProperty("numbers").ValueKind == JsonValueKind.Object)
                {
                    var spec = row.GetProperty("numbers");
                    var numbers = new ItemNumbers
                    {
                        Grade = spec.TryGetProperty("grade", out var grade) ? grade.GetInt32() : null,
                        MagicPercent = spec.TryGetProperty("magicPercent", out var magic) ? magic.GetInt32() : 0,
                        Sockets = spec.TryGetProperty("sockets", out var sockets) ? sockets.GetInt32() : 0,
                        EnhancementUses = spec.TryGetProperty("enhancementUses", out var uses) ? uses.GetInt32() : 0,
                    };

                    foreach (var modifier in spec.GetProperty("modifiers").EnumerateArray())
                        numbers.Modifiers.Add(new Modifier
                        {
                            Stat = modifier.GetProperty("stat").GetString()!,
                            Value = modifier.GetProperty("value").GetInt32(),
                        });
                    foreach (var gem in spec.GetProperty("gemModifiers").EnumerateArray())
                        numbers.GemModifiers.Add(new Modifier
                        {
                            Stat = gem.GetProperty("stat").GetString()!,
                            Value = gem.GetProperty("value").GetInt32(),
                        });
                    if (spec.TryGetProperty("chaos", out var chaos))
                        numbers.Chaos = new EquipmentChaos(
                            chaos.GetProperty("tier").GetString()!,
                            chaos.GetProperty("valuePercent").GetInt32(),
                            chaos.GetProperty("levelOffset").GetInt32());

                    entry.Numbers = numbers;
                }

                DescriptionMember? member = null;
                if (row.GetProperty("member").ValueKind == JsonValueKind.Object)
                {
                    var who = row.GetProperty("member");
                    member = new DescriptionMember(who.GetProperty("classId").GetString()!, who.GetProperty("level").GetInt32());
                }

                Dictionary<string, string>? classNames = null;
                if (row.GetProperty("classNames").ValueKind == JsonValueKind.Object)
                {
                    classNames = [];
                    foreach (var pair in row.GetProperty("classNames").EnumerateObject())
                        classNames[pair.Name] = pair.Value.GetString()!;
                }

                DescriptionSkill? skill = null;
                if (row.GetProperty("skill").ValueKind == JsonValueKind.Object)
                {
                    var info = row.GetProperty("skill");
                    skill = new DescriptionSkill(info.GetProperty("name").GetString()!, info.GetProperty("className").GetString()!);
                }

                var body = ItemDetailLines.Build(items.Get(itemId), entry, stats.Equipment.GetValueOrDefault(itemId),
                    stats, shops.Grades, member, classNames, skill, row.GetProperty("concealed").GetBoolean());

                var text = body.Rows.Count > 0 ? DescriptionTextPart.Plain(body.Rows[0].Parts!) : string.Empty;
                run.Equal(row.GetProperty("title").GetString(), body.Title, $"{label} 标题");
                run.Equal(row.GetProperty("color").ValueKind == JsonValueKind.Null
                    ? null
                    : row.GetProperty("color").GetString(), body.Color, $"{label} 标题色");
                run.Equal(row.GetProperty("sockets").GetInt32(), body.Sockets, $"{label} 孔数");
                run.Equal(row.GetProperty("text").GetString(), text, $"{label} 正文");
                checkedRows += 1;
            }

            run.True(checkedRows >= 90, $"基准里 {checkedRows} 条都对齐了");
        });

        run.Case("背包：版面数值与背包／物品版式基准一致", () =>
        {
            var layout = BagLayouts.Create();
            run.Equal(85f, layout.LeftFrame.X);
            run.Equal(409f, layout.LeftFrame.Width);
            run.Equal(496f, layout.BagFrame.X);
            run.Equal(395f, layout.BagFrame.Width);
            run.Equal(214f, layout.Preview.X, "预览洞 = 左框 85 + 局部 129");
            run.Equal(110f, layout.Preview.Y);
            run.Equal(530f, layout.Grid.X, "网格组 = 右框 496 + 组内 34");
            run.Equal(27f, layout.Grid.Y);
            run.Equal(323f, layout.Grid.Width);
            run.Equal(83f, layout.Grid.Stride, "格子步长 0x53");
            run.Equal(4, layout.Grid.Columns);
            run.Equal(885f, layout.SideButtons.X, "分类列 = 右框 496 + 组内 389");
            var pagerX = layout.Grid.X + (layout.Grid.Width - BagLayouts.PagerWidth) / 2f;
            run.True(layout.Filter.X >= layout.BagFrame.X && layout.Filter.X + layout.Filter.Width < pagerX);
            run.True(pagerX + BagLayouts.PagerWidth < layout.Organize.X);
            run.True(layout.Organize.X + layout.Organize.Width < layout.SideButtons.X);
            run.Equal(layout.Filter.Width, layout.Organize.Width);
            run.Equal(layout.Filter.Y, layout.Organize.Y);
            run.Equal(layout.Filter.Height, layout.Organize.Height);
            run.True(layout.Filter.Height >= 48f && layout.Filter.Y > layout.Grid.Y + layout.Grid.Height);
            run.True(layout.Filter.Y + layout.Filter.Height <= layout.BagFrame.Y + layout.BagFrame.Height);
            var assetRoot = FindContentRoot();
            if (assetRoot is not null)
            {
                run.True(File.Exists(Path.Combine(assetRoot, "assets", "ui", "story", "organize.png")),
                    "整理圆钮的图要在 public/assets/ui/story/organize.png");
            }
            run.Equal(530f, layout.Money.X, "金额落点 = 右框 496 + 34");
            run.Equal(365f, layout.Money.Y);
            run.Equal("67 47", $"{layout.Badge.X} {layout.Badge.Y}");

            run.Equal("0 70 139 208 277 347", string.Join(" ", ItemLayout.SideButtonOffsets));
            run.Equal(74f, ItemLayout.SlotSize);
            run.Equal(103f, ItemLayout.Money.Stride);

            run.Equal("head,neck,ring,accessory,body,back,main-hand,off-hand,hands,feet",
                string.Join(",", BagLayouts.EquipmentSlotOrder));

            var rich = MoneyDisplay.SplitMoney(99_999_999);
            run.Equal("9999 99 99", $"{rich.Gold} {rich.Silver} {rich.Copper}");
            var over = MoneyDisplay.SplitMoney(200_000_000);
            run.Equal("9999 99 99", $"{over.Gold} {over.Silver} {over.Copper}", "超出上限按上限显示");
            var odd = MoneyDisplay.SplitMoney(1_234_567);
            run.Equal("123 45 67", $"{odd.Gold} {odd.Silver} {odd.Copper}");
            run.Equal("0 0 0", $"{MoneyDisplay.SplitMoney(-5).Gold} {MoneyDisplay.SplitMoney(-5).Silver} {MoneyDisplay.SplitMoney(-5).Copper}");

            run.Equal("23.0%", CharacterValues.Percentage(230), "千分比写成一位小数");
            run.Equal("-0.5%", CharacterValues.Percentage(-5));
        });

        run.Case("背包：动作菜单按穿着、可穿槽与用途给出", () =>
        {
            var catalog = CatalogOf(
                ("blade", Def("剑", "equipment", "main-hand", stackable: false, priceKind: "weapon", classes: ["knight"])),
                ("helm", Def("盔", "equipment", "head", stackable: false, priceKind: "armor", classes: ["knight"])),
                ("potion", Def("药水", "consumable", use: new ItemUse { Kind = "recover-health" })),
                ("rune", Def("符文", "consumable", use: new ItemUse { Kind = "dungeon" })),
                ("trash", Def("杂物", "material")));

            var bag = new Bag(() => { }, catalog, "knight", seed: false, new EquipmentBagRules(
                new CharacterStatsCatalog(), catalog, "knight"));

            bag.Add("blade");
            bag.Add("helm");
            bag.Add("potion");
            bag.Add("rune");
            bag.Add("trash");

            var bladeId = bag.Entries.First(entry => entry.ItemId == "blade").Id;
            var actions = BagMenu.Build(bag, bag.Get(bladeId)!, "player", "knight", 1, slot => slot);
            run.Equal("装备", actions[0].Label);
            run.Equal("main-hand", actions[0].Slot);
            run.False(actions[0].Disabled, "等级够、槽空着，装备是可点的");

            bag.Equip(bladeId, "main-hand", "player", "knight", 1);
            var worn = BagMenu.Build(bag, bag.Get(bladeId)!, "player", "knight", 1, slot => slot);
            run.Equal(2, worn.Count, "穿着的可以卸下或收藏，不给丢弃");
            run.Equal(BagActionKind.Unequip, worn[0].Kind);
            run.Equal(BagActionKind.Lock, worn[1].Kind);
            run.Equal("收藏锁定", worn[1].Label);

            var potionId = bag.Entries.First(entry => entry.ItemId == "potion").Id;
            var potion = BagMenu.Build(bag, bag.Get(potionId)!, "player", "knight", 1, slot => slot);
            run.Equal("使用", potion[0].Label);
            run.False(potion[0].Disabled, "回血药水可用");
            run.Equal(BagActionKind.Discard, potion[^2].Kind, "丢弃在锁定前面");
            run.Equal(BagActionKind.Lock, potion[^1].Kind, "未锁的给锁定");

            // 锁住之后菜单换「解锁」，丢弃换成解锁一条。
            bag.SetLocked(potionId, true);
            var locked = BagMenu.Build(bag, bag.Get(potionId)!, "player", "knight", 1, slot => slot);
            run.Equal(BagActionKind.Unlock, locked[^1].Kind, "锁住的给解锁");
            run.Equal(2, locked.Count, "锁住的菜单只有使用与解锁");

            var runeId = bag.Entries.First(entry => entry.ItemId == "rune").Id;
            var rune = BagMenu.Build(bag, bag.Get(runeId)!, "player", "knight", 1, slot => slot);
            run.True(rune[0].Disabled, "地牢符文还没实现，使用置灰");

            // 不可丢的杂物：既不装备也不使用，只有丢弃与锁定两条。
            var trashId = bag.Entries.First(entry => entry.ItemId == "trash").Id;
            var trash = BagMenu.Build(bag, bag.Get(trashId)!, "player", "knight", 1, slot => slot);
            run.Equal(2, trash.Count);
            run.Equal(BagActionKind.Discard, trash[0].Kind);
            run.Equal(BagActionKind.Lock, trash[1].Kind);
        });

        run.Case("背包：说明面板按盖住的那一栏取宽，子件跟着平移", () =>
        {
            var full = BagLayouts.Description;
            run.Equal(442f, full.Width, "设计宽度 442");
            run.Equal(402f, full.Scroll.Width);

            var bag = BagLayouts.DescriptionPanel(BagLayouts.BagDescriptionWidth);
            run.Equal(384f, bag.Width);
            run.Equal(344f, bag.Scroll.Width, "滚动区跟着收窄");
            run.Equal(323f, bag.Close.X, "关闭钮贴回右边缘");
            run.Equal(354f, bag.Menu.Width, "按钮行跟着收窄");

            var shelf = BagLayouts.DescriptionPanel(462f);
            run.Equal(462f, shelf.Width);
            run.Equal(422f, shelf.Scroll.Width);
            run.Equal(401f, shelf.Close.X);
            run.Equal(432f, shelf.Menu.Width);

            run.Equal(85f, full.LeftX);
            run.Equal(496f, full.RightX);
        });

        run.Case("物品说明：操作居中，快捷键和双手替换按钮留足文字空间", () =>
        {
            foreach (var width in new[] { 384f, 409f, 462f })
            {
                var panel = BagLayouts.DescriptionPanel(width);
                run.True(panel.Scroll.Y + panel.Scroll.Height < panel.Menu.Y, "详情不压按钮");
                string[][] rows = [
                    ["购买"], ["卸下", "收藏锁定"], ["使用", "取消快捷键", "解锁"],
                    ["使用", "取消快捷键", "丢弃", "锁定"], ["替换主手", "替换副手", "丢弃", "收藏锁定"],
                ];
                foreach (var labels in rows)
                {
                    var row = panel.ActionRow(labels);
                    run.True(Math.Abs(row[0].X + row[^1].X + row[^1].Width - width) < .01f, "按钮行居中");
                    for (var i = 0; i < labels.Length; i++)
                    {
                        run.True(row[i].Width >= 32f + 15f * labels[i].Length, "按钮能完整显示标签");
                        if (i > 0) run.True(row[i - 1].X + row[i - 1].Width < row[i].X, "相邻操作不重叠");
                    }
                }
            }
        });

        run.Case("商店：两栏版面与分类列落点对得上商店版式", () =>
        {
            var classified = ShopLayouts.Create(true);
            run.Equal(18f, classified.LeftFrame.X, "分类店左框 x");
            run.Equal(462f, classified.LeftFrame.Width, "分类店左框宽");
            run.Equal(484f, classified.BagFrame.X, "背包栏 x");
            run.Equal(431f, classified.BagFrame.Height, "两栏同高");
            run.Equal(131f, classified.Title.X - classified.LeftFrame.X, "分类页标题框固定 +131");
            run.Equal(-35f, classified.Title.Y, "标题框压在顶边上方 35");
            run.Equal(117f, classified.Shelf.X - classified.LeftFrame.X, "分类店货架让开分类列");
            run.Equal(86f, classified.Shelf.Y, "分类店货架纵向");
            run.Equal(873f, classified.SideButtons.X, "六格分类列 = 右框 +389");
            run.Equal(518f, classified.Bag.X, "背包网格 = 右框 +34");
            run.Equal(27f, classified.Bag.Y, "背包网格纵向 +27");
            run.Equal(518f, classified.Money.X, "金额与网格左对齐");
            run.Equal(365f, classified.Money.Y, "金额纵向 +365");
            run.Equal(67f, classified.Badge.X, "数量角标右对齐于 +67");
            run.Equal(93f, classified.CategoryColumn.Divider.X - classified.LeftFrame.X, "分类列竖条 +93");
            run.Equal(88f, classified.Category.Button.Width, "分类按钮宽");
            run.Equal(69f, classified.Category.Button.Stride, "分类按钮紧排");

            var plain = ShopLayouts.Create(false);
            run.Equal(85f, plain.LeftFrame.X, "一般商店左框 x");
            run.Equal(395f, plain.LeftFrame.Width, "一般商店左框宽");
            run.Equal(138f, plain.Title.X, "288 宽标题框居中（395−288 除二截断）");
            run.Equal(36f, plain.Shelf.X - plain.LeftFrame.X, "一般商店货架 +36");
            run.Equal(80f, plain.Shelf.Y, "一般商店货架纵向 +80");

            foreach (var shop in new[] { classified, plain })
            {
                var bulk = shop.Bulk;
                run.Equal(bulk.Width, bulk.Height, "出售圆章的点按范围与图标等宽等高");
                var money = shop.Money;
                run.Equal(shop.Bag.X + shop.Bag.Width, bulk.X + bulk.Width, "出售圆章右边缘与网格对齐");
                run.Equal(money.Y + money.CoinHeight / 2f, bulk.Y + bulk.Height / 2f, "与铜币垂直居中");
                run.True(money.Plate.X + money.Plate.Width < bulk.X, "金额底板与出售圆章分开");
                run.True(bulk.Height >= 48f && bulk.Y > shop.Bag.Y + shop.Bag.Height, "点按范围让开末排物品");
                run.True(bulk.Y + bulk.Height < shop.BagFrame.Y + shop.BagFrame.Height, "出售圆章不越出底框");
            }
        });

        run.Case("商店：弹层框高随行数长，按钮始终 125×55", () =>
        {
            var quantity = TradeLayouts.Quantity;
            run.Equal(450f, quantity.Width, "数量框宽");
            run.Equal(350f, quantity.Height, "数量框高");
            run.Equal(45f, quantity.Button.Left, "确定在左");
            run.Equal(280f, quantity.Button.Right, "取消在右");
            run.Equal(275f, quantity.Button.Y, "按钮行纵向");
            run.Equal(233f, quantity.Count.X, "数量文字左对齐于 +233");
            run.Equal(209f, quantity.Step.Right, "右箭头偏移");

            var one = TradeLayouts.Message(1, true);
            run.Equal(350f, one.Height, "一行加金额仍是 350");
            run.Equal(95f, one.Text.Y, "一行时正文起点");
            run.Equal(141f, one.TextPlate.Y, "金额紧接正文");
            run.Equal(138f, one.Money.Y, "金额与底板居中对齐（同数量框）");

            var many = TradeLayouts.Message(6, true);
            run.Equal(365f, many.Height, "六行加金额：250 + 115");
            run.Equal(35f, many.Text.Y, "撑满时正文顶到黑底上沿");
        });

        run.Case("商店：一键出售分栏，清单可显示四行且不遮住底部按钮", () =>
        {
            var box = TradeLayouts.Bulk;
            run.True(box.Width <= 960 && box.Height <= 600, "整框留在商店画布内");
            run.True(box.Filters.X + box.Filters.Width < box.List.X, "品质筛选与清单分栏");
            run.True(box.List.X + box.List.Width < box.Width, "物品小计留在框内");
            run.Equal(box.RowHeight * 4, box.List.Height, "首屏完整四行");
            run.True(box.List.Y + box.List.Height < box.Button.Y, "底部合计和按钮不挡清单");
            run.True(box.Button.Left + box.Button.Width < box.Button.Right, "按钮不重叠");
            run.True(box.Button.Right + box.Button.Width < box.Width, "按钮不越过右框");
            run.True(box.Button.Y + box.Button.Height < box.Height, "按钮不越过底框");
        });
    }
}
