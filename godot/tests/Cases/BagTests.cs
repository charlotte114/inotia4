namespace Inotia4.Domain.Tests;

using static TestData;

internal static class BagTests
{
    private sealed class ScrollMember(string id, int health) : IRecoveryMember
    {
        public string Id => id;
        public int Health { get; private set; } = health;
        public int MaxHealth => 100;
        public int Mana { get; private set; }
        public int MaxMana => 100;
        public void SetHealth(int value) => Health = value;
        public void SetMana(int value) => Mana = value;
    }

    public static void Register(Harness run)
    {
        run.Case("经验卷轴：三人各获得 100% 战斗经验增幅、两卷轴共享冷却、可共存且随战斗帧到期", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("没找到 public/content");
            var items = JsonSerializer.Deserialize<ItemCatalog>(File.ReadAllText(Path.Combine(root, "content", "items.json")))
                ?? throw new InvalidOperationException("没找到物品表");
            var bag = new Bag(catalog: items);
            bag.Add(PartyScrolls.Experience, 2);
            bag.Add(PartyScrolls.Potential);
            var clock = new RecoveryItems();
            var conditions = new CombatConditions();
            IRecoveryMember[] party = [new ScrollMember("player", 100), new ScrollMember("a", 1), new ScrollMember("b", 75)];
            RecoveryResult Use(string item, int reduction = 0) =>
                clock.Use(bag, bag.Entries.Single(entry => entry.ItemId == item).Id, party, "player",
                    new RecoveryModifiers(CooldownReductionMs: reduction), conditions: conditions);
            run.Equal(3, Use(PartyScrolls.Experience).Effects.Count);
            run.Equal("scroll-cooldown", Use(PartyScrolls.Potential).Reason);
            run.False(clock.Cooldown().Cooling, "恢复药有独立冷却");
            clock.Advance(16 * CombatClock.LogicFrameMs);
            run.True(Use(PartyScrolls.Potential, 2700).Used);
            run.True(Use(PartyScrolls.Experience).Used, "佣兵缩短 45 帧后可立即使用");
            run.Equal(0, bag.Count(PartyScrolls.Experience));
            foreach (var member in party)
                run.Equal(100, conditions.Attribute(member.Id, "battleExperienceBonusPercent", 0));
            run.Equal(130, conditions.Attribute("b", "defense", 100));
            conditions.Update(9901 * CombatClock.LogicFrameMs);
            run.Equal(100, conditions.Attribute("player", "battleExperienceBonusPercent", 0));
            run.False(conditions.HasBuff("a", PartyScrolls.Potential));
            var save = conditions.CaptureState();
            PartyScrolls.RemoveFromSave(save, new SessionState(), _ => 100, _ => []);
            run.True(save.Buffs.Values.All(list => list.Count == 0));
            conditions.Update(CombatClock.LogicFrameMs);
            run.Equal(0, conditions.Attribute("player", "battleExperienceBonusPercent", 0));
        });

        run.Case("潜力卷轴：仅前三个出战位的存活者获得五项增益，同级刷新、过期还原、全失败不扣", () =>
        {
            const string scroll = PartyScrolls.Potential;
            var items = CatalogOf((scroll, Def("潜力提升卷轴", "consumable", use: new ItemUse { Kind = ItemUseRules.PartyBuff })));
            var bag = new Bag(catalog: items);
            bag.Add(scroll, 3);
            var entry = bag.Entries.Single();
            run.True(BagMenu.UseProblem(bag, entry) is null);
            run.Throws(() => bag.Use(entry.Id), ItemUseRules.UseInterfaceOnly);
            var clock = new RecoveryItems();
            var conditions = new CombatConditions();
            IRecoveryMember[] party = [new ScrollMember("player", 100), new ScrollMember("down", 0),
                new ScrollMember("ally", 30), new ScrollMember("reserve", 100)];
            RecoveryResult Use() => clock.Use(bag, entry.Id, party, "player", conditions: conditions);
            run.True(Use().Effects.SequenceEqual(["player", "ally"]));
            var stats = new[] { "physicalAttack", "magicAttack", "maxHealth", "defense", "magicResistance" };
            foreach (var stat in stats)
            {
                run.Equal(131, conditions.Attribute("player", stat, 101));
                run.Equal(131, conditions.Attribute("ally", stat, 101));
                run.Equal(101, conditions.Attribute("down", stat, 101));
                run.Equal(101, conditions.Attribute("reserve", stat, 101));
            }
            clock.Advance(15 * CombatClock.LogicFrameMs);
            conditions.Update(15 * CombatClock.LogicFrameMs);
            run.Equal("scroll-cooldown", Use().Reason);
            run.Equal(2, bag.Count(scroll));
            clock.Advance(CombatClock.LogicFrameMs);
            run.True(Use().Used);
            run.Equal(130, conditions.Attribute("player", "physicalAttack", 100), "刷新不叠加");
            conditions.Update(2926 * CombatClock.LogicFrameMs);
            run.True(conditions.HasBuff("player", scroll));
            conditions.Update(CombatClock.LogicFrameMs);
            foreach (var stat in stats) run.Equal(101, conditions.Attribute("player", stat, 101));

            clock.Advance(16 * CombatClock.LogicFrameMs);
            var stronger = new BattleBuffEffect { DurationMs = 60000, TickMs = 0 };
            foreach (var id in new[] { "player", "ally" }) conditions.ApplyBuff(id, scroll, 2, stronger);
            run.False(Use().Used);
            run.Equal(1, bag.Count(scroll));
            run.True(clock.ScrollCooldown() is null);
        });

        run.Case("潜力卷轴：检查点保留计时，磁盘快照清除增益并恢复主角和队友生命上限", () =>
        {
            const string scroll = PartyScrolls.Potential;
            var bag = new Bag(catalog: CatalogOf((scroll,
                Def("潜力提升卷轴", "consumable", use: new ItemUse { Kind = ItemUseRules.PartyBuff }))));
            bag.Add(scroll);
            var conditions = new CombatConditions();
            var clock = new RecoveryItems();
            run.True(clock.Use(bag, bag.Entries.Single().Id, [new ScrollMember("player", 100),
                new ScrollMember("ally", 100)], "player", conditions: conditions).Used);
            conditions.ReadResourceCapacity("player", "maxHealth", () => 130);
            var save = conditions.CaptureState();
            var session = new SessionState
            {
                Hero = new BattleCharacterState { Health = 130, ResourceLimits = (130, 40) },
                Party = new PartyState { Members = [new CompanionState
                {
                    Id = "ally", Source = "story", DefinitionId = "ally", Health = 120, CombatResourceLimits = (130, 25),
                }] },
                Recovery = clock.CaptureState(),
            };
            PartyScrolls.RemoveFromSave(save, session, _ => 100, _ => []);
            var loaded = new CombatConditions();
            loaded.RestoreState(save);
            run.False(loaded.HasBuff("player", scroll));
            run.False(loaded.HasBuff("ally", scroll));
            run.Equal(100, loaded.ReadResourceCapacity("player", "maxHealth", () => 100));
            run.Equal(100, session.Hero.Health);
            run.Equal((100, 40), session.Hero.ResourceLimits);
            run.Equal(100, session.Party.Members.Single().Health);
            run.Equal((100, 25), session.Party.Members.Single().CombatResourceLimits);
            run.Equal(-1L, session.Recovery.NextScrollTick);
            run.True(conditions.HasBuff("player", scroll));
            loaded.RestoreState(conditions.CaptureState());
            run.True(loaded.HasBuff("ally", scroll));
        });

        run.Case("三种封印盒逐千分位按原表权重抽取，技能书仍独立解封", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("没找到 public/content");
            var items = JsonSerializer.Deserialize<ItemCatalog>(File.ReadAllText(Path.Combine(root, "content", "items.json")))
                ?? throw new InvalidOperationException("没找到物品表");
            foreach (var (id, count, firstWeight) in new[]
                     {
                         ("sealed-necklace-chest", 10, 20), ("sealed-armor-chest", 24, 10),
                         ("sealed-weapon-chest", 52, 5),
                     })
            {
                var rewards = items.Get(id).Use?.Rewards ?? [];
                run.Equal(count, rewards.Length);
                run.Equal(firstWeight, rewards[0].Weight);
                var expected = rewards.SelectMany(r => Enumerable.Repeat(r.Item, r.Weight)).ToList();
                run.Equal(1000, expected.Count);
                for (var draw = 0; draw < 1000; draw++)
                {
                    var bag = new Bag(catalog: items);
                    bag.Add(id);
                    var result = bag.Use(bag.Entries.Single().Id, random: () => draw / 1000d);
                    run.Equal(expected[draw], result.Rewards.Single().Item, $"{id} 掷点 {draw}");
                }
            }

            var books = new Bag(catalog: items);
            books.Add("sealed-skillbook-black-knight");
            var book = books.Use(books.Entries.Single().Id, random: () => 0.999);
            run.Equal("skillbook", book.Rewards.Single().Item);
            run.Equal(items.ClassSkillsOf("dark-knight")[^1], book.Skill);
        });

        run.Case("背包按左右手把装备拆成武器与防具，不重不漏", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;

            var equipment = items.Items.Where(pair => pair.Value.Category == "equipment" && !pair.Value.IsPickup)
                .Select(pair => pair.Key).ToList();
            var weapons = equipment.Where(id => InventoryViews.PouchFor(items.Items[id]) == InventoryPouch.Weapon).ToList();
            var armour = equipment.Where(id => InventoryViews.PouchFor(items.Items[id]) == InventoryPouch.Armor).ToList();

            run.Equal(equipment.Count, weapons.Count + armour.Count, "武器与防具刚好覆盖全部装备");
            run.True(weapons.Count > 0 && armour.Count > 0, "两边都不该为空");
            run.Equal(InventoryPouch.Weapon, InventoryViews.PouchFor(items.Items["basic-longsword"]));
            run.Equal(InventoryPouch.Weapon, InventoryViews.PouchFor(items.Items["basic-shield"]));
            run.Equal(InventoryPouch.Armor, InventoryViews.PouchFor(items.Items["robe"]));
            run.Equal(InventoryPouch.Consumable, InventoryViews.PouchFor(items.Items["healing-potion-m"]));
        });

        run.Case("按成员查装备与回复词条，换装和读档立即生效", () =>
        {
            var catalog = CatalogOf(
                ("sword", Def("剑", "equipment", "main-hand", stackable: false)),
                ("staff", Def("法杖", "equipment", "main-hand", stackable: false)));
            var bag = new Bag(catalog: catalog);
            var hero = bag.AddEquipped("sword", "main-hand", "player");
            var ally = bag.AddEquipped("staff", "main-hand", "ally");
            var state = bag.CaptureState();
            var numbers = new ItemNumbers();
            numbers.Modifiers.Add(new Modifier { Stat = "manaRegen", Value = 7 });
            numbers.GemModifiers.Add(new Modifier { Stat = "spellExpert", Value = 40 });
            state.Instances.Single(item => item.Id == ally).Numbers = numbers;
            bag.RestoreState(state);
            run.Equal("sword", bag.EquippedItemId("player", "main-hand"));
            run.Equal("staff", bag.EquippedItemId("ally", "main-hand"));
            run.Equal(null, bag.EquippedItemId("missing", "main-hand"));
            run.Equal(0, EquipmentAttributes.Recovery(bag, "player").ManaCostReductionRate);
            run.Equal(40, EquipmentAttributes.Recovery(bag, "ally").ManaCostReductionRate);
            run.Equal(7, EquipmentAttributes.Recovery(bag, "ally").ManaRecoveryPerPulse);
            bag.Unequip("main-hand", "ally");
            run.Equal(null, bag.EquippedItemId("ally", "main-hand"));
            run.Equal(0, EquipmentAttributes.Recovery(bag, "ally").ManaCostReductionRate);
            bag.RestoreState(state);
            run.Equal(40, EquipmentAttributes.Recovery(bag, "ally").ManaCostReductionRate);
            run.Equal(hero, bag.EquipmentFor("player")["main-hand"]);
        });

        run.Case("装备对比：双手武器同时换下剑盾，计算强化、词条和宝石，伙伴不借主角装备", () =>
        {
            var catalog = CatalogOf(
                ("sword", Def("剑", "equipment", "main-hand", stackable: false)),
                ("shield", Def("盾", "equipment", "off-hand", stackable: false)),
                ("great", Def("大剑", "equipment", "main-hand", stackable: false, twoHanded: true)));
            var stats = new CharacterStatsCatalog();
            stats.Equipment["sword"] = new EquipmentNumbers { Attack = 8, CriticalRate = 10 };
            stats.Equipment["shield"] = new EquipmentNumbers { Defense = 9 };
            stats.Equipment["great"] = new EquipmentNumbers { Attack = 12, CriticalRate = 15 };
            stats.Modifiers["criticalRate"] = new ModifierDescriptor { Label = "暴击率", Percent = true };
            var bag = new Bag(catalog: catalog, classId: "dark-knight");
            bag.AddEquipped("sword", "main-hand", "player");
            bag.AddEquipped("shield", "off-hand", "player");
            bag.Add("great");
            var state = bag.CaptureState();
            var great = state.Instances.Single(item => item.ItemId == "great");
            great.Enhancement = 2;
            great.Numbers = new ItemNumbers
            {
                EnhancementRule = new EnhancementRule { Step = 3 },
                Modifiers = { new Modifier { Stat = "criticalRate", Value = 2 } },
                GemModifiers = { new Modifier { Stat = "criticalRate", Value = 8 } },
            };
            bag.RestoreState(state);
            var revision = bag.Revision;
            var comparison = EquipmentComparison.For(bag, stats, bag.Entries.Single(),
                "main-hand", "player", "dark-knight", 1);
            run.Equal(2, comparison.Removed.Count);
            run.Equal(10, comparison.Rows.Single(row => row.Label == "物理攻击").Change);
            run.Equal(-9, comparison.Rows.Single(row => row.Label == "防御力").Change);
            var critical = comparison.Rows.Single(row => row.Label == "暴击率");
            run.Equal("1.5%", critical.Format(critical.Change));
            var ally = EquipmentComparison.For(bag, stats, bag.Entries.Single(),
                "main-hand", "ally", "dark-knight", 1);
            run.Equal(0, ally.Removed.Count);
            run.Equal(18, ally.Rows.Single(row => row.Label == "物理攻击").Change);
            run.Equal(revision, bag.Revision);
            run.Equal("shield", bag.EquippedItemId("player", "off-hand"));
        });

        run.Case("装备对比：两枚戒指按选择的替换位置独立比较", () =>
        {
            var catalog = CatalogOf(("ring", Def("戒指", "equipment", "ring", stackable: false)));
            var bag = new Bag(catalog: catalog, classId: "dark-knight");
            var first = bag.AddEquipped("ring", "ring", "player");
            var second = bag.AddEquipped("ring", "accessory", "player");
            bag.Add("ring");
            var stats = new CharacterStatsCatalog();
            EquipmentComparison Preview(string slot) =>
                EquipmentComparison.For(bag, stats, bag.Entries.Single(), slot, "player", "dark-knight", 1);
            run.Equal(first, Preview("ring").Removed.Single().Id);
            run.Equal(second, Preview("accessory").Removed.Single().Id);
            var selected = BagMenu.Build(bag, bag.Entries.Single(), "player", "dark-knight", 1,
                slot => slot, preferredSlot: "accessory");
            run.Equal("accessory", selected.Single(action => action.Kind == BagActionKind.Equip).Slot);
        });

        run.Case("装备收藏：同名装备按实例保护，穿脱、存档、整理和离队都能正确处理", () =>
        {
            var catalog = CatalogOf(
                ("potion", Def("药水", "consumable")),
                ("blade", Def("剑", "equipment", "main-hand", stackable: false)));
            var bag = new Bag(catalog: catalog, classId: "dark-knight");
            bag.Add("potion");
            bag.Add("blade", 2);
            var favorite = bag.Entries.Last(entry => entry.ItemId == "blade").Id;
            bag.SetLocked(bag.Entries.Single(entry => entry.ItemId == "potion").Id, true);
            bag.Equip(favorite, "main-hand", "ally");
            run.True(bag.SetLocked(favorite, true), "可直接收藏穿戴中的装备");
            var json = JsonSerializer.Serialize(bag.CaptureState());
            var restored = new Bag(catalog: catalog, classId: "dark-knight");
            restored.RestoreState(JsonSerializer.Deserialize<BagState>(json) ?? throw new InvalidOperationException());
            run.True(restored.IsLocked(favorite));
            restored.Unequip("main-hand", "ally");
            restored.Organize();
            var filter = new EquipmentFilter(FavoritesOnly: true);
            var found = filter.Select(restored, new CharacterStatsCatalog(), "player", "dark-knight", 1).Single();
            run.Equal(favorite, found.Entry?.Id, "同名装备和已锁药水不能混进收藏");
            run.Equal(favorite, restored.AllCells[found.Cell]?.Id);
            var menu = BagMenu.Build(restored, restored.Get(favorite) ?? throw new InvalidOperationException(),
                "player", "dark-knight", 1, slot => slot);
            run.False(menu.Any(action => action.Kind == BagActionKind.Discard));
            run.True(menu.Any(action => action.Kind == BagActionKind.Unlock && action.Label == "取消收藏"));
            restored.Equip(favorite, "main-hand", "ally");
            restored.RemoveOwner("ally", false);
            run.False(restored.LockedIds.Contains(favorite));
            restored.VerifyConsistency();
        });

        run.Case("装备筛选：品质、部位、队员等级与职业取交集，筛选保留真实格号", () =>
        {
            var catalog = CatalogOf(
                ("potion", Def("药水", "consumable")),
                ("helm", Def("头盔", "equipment", "head", stackable: false)),
                ("blade", Def("剑", "equipment", "main-hand", stackable: false, level: 5)));
            var stats = new CharacterStatsCatalog
            {
                Grades = [new GradeDefinition { Rarity = 0 }, new GradeDefinition { Rarity = 2 }],
            };
            stats.Equipment["blade"] = new EquipmentNumbers { DefaultGrade = 1 };
            var bag = new Bag(catalog: catalog, classId: "dark-knight");
            bag.Add("potion");
            bag.Add("helm");
            bag.Add("blade");
            var revision = bag.Revision;
            var filter = new EquipmentFilter(MinimumRating: 1, WearableOnly: true);
            List<InventorySlot<ItemInstance>> Select(EquipmentFilter rule, int level, string job = "dark-knight") =>
                rule.Select(bag, stats, "ally", job, level);
            run.Equal(2, Select(new EquipmentFilter(), 1).Count);
            run.Equal(0, Select(filter, 4).Count);
            run.Equal(0, Select(filter, 5, "warlock").Count);
            run.Equal(0, Select(filter with { Slot = "head" }, 5).Count);
            run.Equal(0, Select(filter with { MinimumRating = 3 }, 5).Count);
            var blade = Select(filter with { Slot = "main-hand" }, 5).Single();
            run.Equal("blade", blade.Entry?.ItemId);
            run.Equal(2, blade.Cell);
            run.Equal(revision, bag.Revision);
        });

        run.Case("堆叠物品合并、不可堆叠物品一件一格", () =>
        {
            var catalog = CatalogOf(
                ("potion", Def("药水", "consumable")),
                ("sword", Def("剑", "equipment", "main-hand", stackable: false)));
            var bag = new Bag(() => { }, catalog);

            bag.Add("potion", 3);
            bag.Add("potion", 2);
            run.Equal(1, bag.Entries.Count, "同一种可堆叠物品只占一个实例");
            run.Equal(5, bag.Count("potion"));

            bag.Add("sword", 2);
            run.Equal(2, bag.Entries.Count(entry => entry.ItemId == "sword"), "武器一件一个实例");
            bag.VerifyConsistency();
        });

        run.Case("拖动物品：同袋交换、跨袋拒绝、原格留空", () =>
        {
            var catalog = CatalogOf(
                ("potion", Def("药水", "consumable")), ("potion2", Def("药水二", "consumable")),
                ("sword", Def("剑", "equipment", "main-hand", stackable: false)));
            var bag = new Bag(() => { }, catalog);
            bag.Add("potion");
            bag.Add("potion2");
            bag.Add("sword");

            var drinks = bag.PouchCells[InventoryPouch.Consumable];
            var first = drinks[0]!.Id;
            var second = drinks[1]!.Id;

            run.True(bag.PlaceInCell(first, InventoryViewKind.Consumable, 1), "同袋内可以交换");
            run.Equal(second, bag.PouchCells[InventoryPouch.Consumable][0]!.Id);
            run.Equal(first, bag.PouchCells[InventoryPouch.Consumable][1]!.Id);

            var sword = bag.Entries.First(entry => entry.ItemId == "sword").Id;
            run.False(bag.PlaceInCell(sword, InventoryViewKind.Consumable, 0), "武器不能拖进消耗袋");
            run.False(bag.PlaceInCell(first, InventoryViewKind.Consumable, 1), "落回自己那一格不算移动");
            bag.VerifyConsistency();
        });

        run.Case("整理收拢空位、按分类与名称排序，重复整理不再通知", () =>
        {
            var catalog = CatalogOf(
                ("potion", Def("药水", "consumable")), ("herb", Def("草药", "material")),
                ("sword", Def("剑", "equipment", "main-hand", stackable: false)));
            var notifications = 0;
            var bag = new Bag(() => notifications++, catalog);

            bag.Add("potion");
            bag.Add("herb");
            bag.Add("sword");
            bag.PlaceInCell(bag.Entries.First(entry => entry.ItemId == "potion").Id,
                InventoryViewKind.Consumable, 5);
            run.Equal(6, bag.PouchCells[InventoryPouch.Consumable].Count, "有空格时袋会长到那一格");

            bag.Organize();
            var before = notifications;
            var categories = bag.AllCells.Where(entry => entry is not null).Select(entry => entry!.ItemId).ToList();
            run.Equal("sword", categories[0], "装备排在最前");
            run.Equal("potion", categories[1]);
            run.Equal("herb", categories[2]);
            run.Equal(3, bag.AllCells.Count, "空位被收拢");

            bag.Organize();
            run.Equal(before, notifications, "顺序与空位都没变就不通知");
        });

        run.Case("穿脱原子完成：双手武器挤掉副手，副手先要有主手", () =>
        {
            var catalog = new ItemCatalog
            {
                DualWieldClasses = ["warrior"],
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["sword"] = Def("剑", "equipment", "main-hand", stackable: false, priceKind: "weapon", classes: ["warrior"]),
                    ["greatsword"] = Def("巨剑", "equipment", "main-hand", stackable: false, twoHanded: true, classes: ["warrior"]),
                    ["shield"] = Def("盾", "equipment", "off-hand", stackable: false, classes: ["warrior"]),
                },
            };
            var bag = new Bag(() => { }, catalog, "warrior");

            bag.Add("sword");
            bag.Add("greatsword");
            bag.Add("shield");
            string Id(string item) => bag.Entries.First(entry => entry.ItemId == item).Id;

            bag.Equip(Id("sword"), "main-hand");
            bag.Equip(Id("shield"), "off-hand");
            run.Equal(2, bag.WornIds.Count);

            string Worn() => string.Join(",", bag.WornInstances.Keys.OrderBy(slot => slot));
            var before = Worn();
            var plan = bag.PlanEquip(Id("greatsword"), "main-hand");
            run.Equal(before, Worn(), "只算计划不动背包");
            run.Equal(1, plan.Count, "双手武器会挤掉副手");

            bag.Equip(Id("greatsword"), "main-hand");
            run.Equal("greatsword", bag.WornInstances["main-hand"].ItemId);
            run.False(bag.WornIds.ContainsKey("off-hand"));
            run.Equal(1, bag.Count("shield"), "换下的盾回到背包");
            bag.VerifyConsistency();
        });

        run.Case("装备判定与实际穿脱同口径，且不改变背包", () =>
        {
            var catalog = CatalogOf(
                ("sword", Def("剑", "equipment", "main-hand", stackable: false, level: 1)),
                ("late", Def("晚熟剑", "equipment", "main-hand", stackable: false, level: 20)));
            var bag = new Bag(() => { }, catalog, "dark-knight",
                rules: new EquipmentBagRules(new CharacterStatsCatalog(), catalog, "dark-knight", () => 1));

            bag.Add("sword");
            bag.Add("late");
            var sword = bag.Entries.First(entry => entry.ItemId == "sword").Id;
            var late = bag.Entries.First(entry => entry.ItemId == "late").Id;
            var revision = bag.Revision;

            run.Null(bag.EquipProblem(sword, "main-hand"), "1 级长剑能装");
            run.True(bag.EquipProblem(late, "main-hand") is not null, "等级不够要说明原因");
            run.True(bag.EquipProblem(sword, "off-hand") is not null, "槽位不符要拦");
            run.Equal(revision, bag.Revision, "判定不写背包");
            run.Equal(0, bag.WornIds.Count);
        });

        run.Case("坏掉的背包状态在恢复时被拒，原状态保留", () =>
        {
            var catalog = CatalogOf(("potion", Def("药水", "consumable")));
            var bag = new Bag(() => { }, catalog);
            bag.Add("potion", 2);

            var state = bag.CaptureState();
            state.AllCells.Clear();
            var refused = false;
            try { bag.RestoreState(state); }
            catch (InvalidOperationException) { refused = true; }

            run.True(refused, "全部页缺物品就是不签");
            run.Equal(2, bag.Count("potion"), "拒绝后背包原样保留");
        });

        run.Case("用途没实现的物品被拒且不消耗，卓越灵药能过", () =>
        {
            var catalog = CatalogOf(
                ("rune", Def("符文", "consumable", use: new ItemUse { Kind = ItemUseRules.Dungeon })),
                ("odd", Def("怪东西", "consumable", use: new ItemUse { Kind = ItemUseRules.Consume })),
                ("supreme-elixir", Def("卓越灵药", "consumable", use: new ItemUse { Kind = ItemUseRules.Consume })));
            var bag = new Bag(() => { }, catalog);
            bag.Add("rune");
            bag.Add("odd");
            bag.Add("supreme-elixir");

            string Id(string item) => bag.Entries.First(entry => entry.ItemId == item).Id;

            run.Throws(() => bag.Use(Id("rune")), ItemUseRules.UseNotImplemented);
            run.Throws(() => bag.Use(Id("odd")), ItemUseRules.UseNotImplemented);
            run.Equal(1, bag.Count("rune"), "拒绝时不消耗");
            run.Equal(1, bag.Count("odd"));

            var result = bag.Use(Id("supreme-elixir"));
            run.Equal(ItemUseRules.Consume, result.Kind);
            run.Equal(0, bag.Count("supreme-elixir"), "能用就正常消耗");
        });

        run.Case("强化与宝石写在实例上，孔满不再镶嵌", () =>
        {
            var catalog = CatalogOf(
                ("sword", Def("剑", "equipment", "main-hand", stackable: false, sockets: 1,
                    enchantable: true, priceKind: "weapon")),
                ("scroll", Def("强化卷轴", "material", use: new ItemUse { Kind = ItemUseRules.Enchant, Target = "weapon" })),
                ("gem", Def("宝石", "material", use: new ItemUse { Kind = ItemUseRules.Socket })));
            var bag = new Bag(() => { }, catalog);
            bag.Add("sword");
            bag.Add("gem");
            bag.Add("gem");
            bag.Add("scroll");

            var sword = bag.Entries.First(entry => entry.ItemId == "sword").Id;
            string First(string item) => bag.Entries.First(entry => entry.ItemId == item).Id;

            var enchanted = bag.Use(First("scroll"), sword);
            run.Equal(1, bag.Get(sword)!.Enhancement, "没有强化规则时按必定 +1");
            run.Equal("剑 强化 +1", enchanted.Message);

            bag.Use(First("gem"), sword);
            run.Equal(1, bag.Get(sword)!.Gems.Count);

            var full = false;
            try { bag.Use(First("gem"), sword); }
            catch (ItemApplicationException error) { full = error.Notice == ItemNotice.SocketFull; }
            run.True(full, "孔满要给 socket-full");
            run.Equal(1, bag.Count("gem"), "被拒的宝石不消耗");
            bag.VerifyConsistency();
        });

        run.Case("快捷栏：同一技能只留最后一格，库存见底清掉物品格", () =>
        {
            var catalog = CatalogOf(("potion", Def("药水", "consumable")));
            var bag = new Bag(() => { }, catalog);
            bag.Add("potion", 1);

            var bar = ShortcutBar.For(bag, "player", ["slash", "heal"], "potion");
            run.Equal(12, bar.Row().Length);
            run.Equal("slash", bar.Row()[0]!.Id);
            run.Equal("potion", bar.Row()[5]!.Id);

            bar.Assign(1, 0, new ShortcutEntry(ShortcutEntry.SkillKind, "slash"));
            run.Equal(1, bar.Row().Count(entry => entry is { Kind: ShortcutEntry.SkillKind, Id: "slash" }),
                "同一技能只剩一格");
            run.True(bar.Assigned(ShortcutEntry.SkillKind, "slash"));

            bag.Remove("potion", 1);
            run.False(bar.Row().Any(entry => entry is { Kind: ShortcutEntry.ItemKind, Id: "potion" }),
                "药水用光，快捷栏里的物品格一起清掉");
        });
    }
}
