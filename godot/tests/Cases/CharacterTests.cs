namespace Inotia4.Domain.Tests;

using static TestData;

internal static class CharacterTests
{
    public static void Register(Harness run)
    {
        run.Case("角色卡：面板按背包版本与等级缓存，三者任一变化才重算", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);

            var first = hero.Panel;
            run.True(ReferenceEquals(hero.Panel, first), "背包与等级都没变时复用同一份面板");

            var material = items.Items.First(pair => !pair.Value.IsPickup && pair.Value.Category == "material").Key;
            hero.Bag.Add(material);
            run.True(!ReferenceEquals(hero.Panel, first), "背包变化后重新计算");

            var afterBag = hero.Panel;
            hero.AddExperience(stats.ExperienceToNext(1) ?? 0);
            run.True(!ReferenceEquals(hero.Panel, afterBag), "升级后重新计算");

            var afterLevel = hero.Panel;
            hero.Allocate("strength", 1);
            run.True(!ReferenceEquals(hero.Panel, afterLevel), "分配属性后重新计算");

            var afterAllocation = hero.Panel;
            var state = hero.CaptureState();
            state.Allocation["strength"] += 1;
            hero.RestoreState(state);
            run.True(!ReferenceEquals(hero.Panel, afterAllocation), "读档恢复属性后重新计算");
        });

        run.Case("角色卡：经验跨过原生门槛，升级回满，满级停住", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var threshold = stats.ExperienceToNext(1) ?? 0;

            hero.SetHealth(1);
            hero.SetMana(2);
            run.Equal(0, hero.AddExperience(threshold - 1), "差一点不升级");
            run.Equal(1, hero.Level);
            run.Equal(threshold - 1, hero.Player.Experience);
            run.Equal(1, hero.Player.Health, "没升级就不回血");
            run.Equal(2, hero.Player.Mana);

            run.Equal(1, hero.AddExperience(1), "补上最后一点升一级");
            run.Equal(2, hero.Level);
            run.Equal(0, hero.Player.Experience);
            run.Equal(hero.Player.MaxHealth, hero.Player.Health, "升级回满生命");
            run.Equal(hero.Player.MaxMana, hero.Player.Mana, "升级回满魔法");

            var second = stats.ExperienceToNext(2) ?? 0;
            var third = stats.ExperienceToNext(3) ?? 0;
            run.Equal(2, hero.AddExperience(second + third + 7), "一次跨两级");
            run.Equal(4, hero.Level);
            run.Equal(7, hero.Player.Experience);

            run.Throws(() => hero.AddExperience(-1), "经验奖励无效");
            hero.AddExperience(int.MaxValue);
            run.Equal(stats.MaxLevel, hero.Level, "满级");
            run.Equal(0, hero.AddExperience(100), "满级不再吃经验");
            run.Equal(0, hero.Player.Experience, "满级经验清零");
        });

        run.Case("角色卡：能力点与技能点的原生余额，初始化只清自己那份", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var initial = hero.Panel;

            run.Equal(0, hero.StatPoints, "1 级没有能力点");
            run.Equal(0, hero.SkillPoints, "1 级没有技能点");
            run.Throws(() => hero.Allocate("strength", 1), "没有可分配的属性点");

            var next = hero.Player.NextLevelExperience;
            hero.AddExperience(next);
            run.Equal(stats.StatPointsPerLevel, hero.StatPoints, "升级给能力点");
            run.Equal(stats.SkillPointsPerLevel, hero.SkillPoints, "升级给技能点");

            hero.Allocate("vitality", 1);
            run.Equal(initial.MaxHealth + 72 + 80, hero.Panel.MaxHealth, "每级 72 点生命、每点体力 80 点");
            run.Equal(stats.StatPointsPerLevel - 1, hero.StatPoints);
            hero.Allocate("vitality", -1);
            run.Equal(stats.StatPointsPerLevel, hero.StatPoints, "减回去还回点数");
            run.Throws(() => hero.Allocate("vitality", -1), "该属性没有已分配的点数");

            hero.AddExperience(int.MaxValue);
            run.Equal(stats.MaxLevel, hero.Level);
            run.Equal((stats.MaxLevel - 1) * stats.StatPointsPerLevel, hero.StatPoints, "满级能力点");
            run.Equal((stats.MaxLevel - 1) * stats.SkillPointsPerLevel, hero.SkillPoints, "满级技能点");
            run.Equal(0, hero.Player.NextLevelExperience, "满级没有下一级门槛");

            hero.Allocate("intelligence", 1);
            hero.ResetAttributes();
            run.Equal((stats.MaxLevel - 1) * stats.StatPointsPerLevel, hero.StatPoints, "初始化还回全部点数");
            run.Equal(0, PrimaryAttributeMath.Total(hero.Allocated), "已分配归零");
            run.Equal(hero.Player.MaxHealth, hero.Player.Health, "初始化后按新上限回血");
        });

        run.Case("角色卡：战斗期资源上限只覆盖读数，不清零也不提前夹取", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var baseline = hero.Player;

            hero.SetHealth(baseline.MaxHealth - 100);
            hero.SetMana(baseline.MaxMana - 20);
            hero.SetCombatResourceLimits(baseline.MaxHealth + 300, baseline.MaxMana + 40);
            run.Equal(baseline.MaxHealth + 300, hero.Player.MaxHealth);
            run.Equal(baseline.MaxHealth - 100, hero.Player.Health, "提高上限不自动回血");
            run.Equal(baseline.MaxMana + 40, hero.Player.MaxMana);
            run.Equal(baseline.MaxMana - 20, hero.Player.Mana);

            hero.SetHealth(baseline.MaxHealth + 300);
            hero.SetMana(baseline.MaxMana + 40);
            hero.SetCombatResourceLimits(baseline.MaxHealth, baseline.MaxMana);
            run.Equal(baseline.MaxHealth, hero.Player.MaxHealth);
            run.Equal(baseline.MaxHealth + 300, hero.Player.Health, "降低上限也不立刻夹取");
            run.Equal(baseline.MaxMana, hero.Player.MaxMana);
            run.Equal(baseline.MaxMana + 40, hero.Player.Mana);

            hero.SetCombatResourceCapacity("maxHealth", baseline.MaxHealth);
            run.Equal(baseline.MaxHealth, hero.Player.Health, "单项改上限才夹取这一项");
            run.Equal(baseline.MaxMana + 40, hero.Player.Mana);

            hero.SetCombatResourceCapacity("maxMana", baseline.MaxMana);
            run.Equal(baseline.MaxMana, hero.Player.Mana);

            hero.SetCombatResourceCapacity("maxHealth", 0);
            run.Equal(0, hero.Player.MaxHealth);
            run.Equal(0, hero.Player.Health, "上限归零时生命跟着归零");
            hero.SetCombatResourceLimits(baseline.MaxHealth, baseline.MaxMana);
            run.Equal(0, hero.Player.Health, "恢复上限不会把人复活");
            hero.SetHealth(25);
            run.Equal(25, hero.Player.Health);
        });

        run.Case("角色卡：资源写入口只动自己那一项，负数技能消耗按余额拒绝", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var baseline = hero.Player;

            run.True(hero.SpendMana(-50), "负消耗通过");
            run.Equal(baseline.MaxMana + 50, hero.Player.Mana);
            hero.SetHealth(baseline.MaxHealth - 50);

            hero.SetCombatResourceLimits(baseline.MaxHealth - 100, baseline.MaxMana);
            hero.SetMana(20);
            run.Equal(baseline.MaxHealth - 50, hero.Player.Health, "改魔法不动生命");

            hero.SetCombatResourceCapacity("maxHealth", 0);
            run.Equal(0, hero.Player.MaxHealth);
            run.Equal(0, hero.Player.Health);
            run.Equal(20, hero.Player.Mana);
            hero.SetCombatResourceLimits(baseline.MaxHealth, baseline.MaxMana);
            run.Equal(0, hero.Player.Health, "恢复上限不会把人复活");
            hero.SetHealth(25);
            run.Equal(25, hero.Player.Health);
        });

        run.Case("角色卡：提高体力后再同步战斗上限，不会把倒下的人复活", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);

            hero.AddExperience(stats.ExperienceToNext(1) ?? 0);
            hero.SetCombatResourceLimits(hero.Panel.MaxHealth, hero.Panel.MaxMana);
            var previousMaximum = hero.Player.MaxHealth;

            hero.SetHealth(0);
            hero.Allocate("vitality", 1);
            hero.SetCombatResourceLimits(hero.Panel.MaxHealth, hero.Panel.MaxMana);
            run.Equal(previousMaximum + 80, hero.Player.MaxHealth, "体力 +1 带来 80 点生命上限");
            run.Equal(0, hero.Player.Health, "仍是倒下的状态");

            hero.ClearCombatResourceLimits();
            run.Equal(0, hero.Player.Health, "清掉战斗上限也不复活");
        });

        run.Case("角色卡：穿脱装备按等级判定，卸下后实例的掷骰原样保留", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("warrior", stats, items);
            var bag = hero.Bag;

            foreach (var (id, definition) in items.Items)
                if (!definition.IsPickup) bag.Add(id);

            var high = bag.Entries.First(entry =>
            {
                var definition = items.Items[entry.ItemId];
                return definition.Equipment is { DualWield: true, Locked: false } equipment &&
                       equipment.Allows(hero.ClassId) && definition.Level > 90;
            });
            var low = bag.Entries.First(entry =>
            {
                var definition = items.Items[entry.ItemId];
                return definition.Equipment is { DualWield: true, Locked: false } equipment &&
                       equipment.Allows(hero.ClassId) && definition.Level == 1;
            });

            var before = bag.EquipmentFor("player");
            run.Throws(() => bag.Equip(high.Id, "main-hand"), "需要等级");
            run.Equal(before.Count, bag.EquipmentFor("player").Count, "被拒后装备表不变");

            hero.AddExperience(int.MaxValue);
            bag.Equip(high.Id, "main-hand");
            bag.Equip(low.Id, "off-hand");
            var rolled = bag.Get(high.Id)!;
            bag.Unequip("main-hand");

            run.True(!bag.EquipmentFor("player").ContainsKey("main-hand"), "主手空出来");
            run.True(!bag.EquipmentFor("player").ContainsKey("off-hand"), "双持副手跟着卸下");
            run.Equal(rolled.Numbers!.MagicPercent, bag.Get(high.Id)!.Numbers!.MagicPercent, "掷骰原样保留");
            run.Equal(rolled.Numbers.EnhancementUses, bag.Get(high.Id)!.Numbers!.EnhancementUses);
            run.True(bag.Entries.Any(entry => entry.Id == low.Id), "副手回到背包");
            run.Equal(hero.Panel.MaxHealth, hero.Player.Health);
        });

        run.Case("角色卡：固定掷骰可复现，强化改真实攻击，宝石词条只并一次", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var replica = new BattleCharacter("dark-knight", stats, items);

            // 这条用例先把全部非拾取物品塞进背包，再挑卷轴与宝石。
            // 掷骰的对照要在「两边都还是开局物品」时做，否则格位次序对不上。
            var replicaEntries = replica.Bag.Entries;
            var heroEntries = hero.Bag.Entries;
            run.Equal(replicaEntries.Count, heroEntries.Count, "同职业开局背包格数相同");
            for (var index = 0; index < replicaEntries.Count; index += 1)
            {
                run.Equal(replicaEntries[index].ItemId, heroEntries[index].ItemId, "开局物品次序一致");
                run.Equal(replicaEntries[index].Numbers?.MagicPercent, heroEntries[index].Numbers?.MagicPercent, "掷骰一致");
            }

            foreach (var (id, definition) in items.Items)
                if (!definition.IsPickup) hero.Bag.Add(id);

            var bag = hero.Bag;
            var weaponId = bag.WornIds["main-hand"];
            var weapon = bag.Get(weaponId)!;
            run.Equal(3, weapon.Numbers!.EnhancementUses, "长剑开局三次强化耐久");

            var scroll = bag.Entries.First(entry =>
            {
                var use = items.Items[entry.ItemId].Use;
                return use is { Kind: "enchant", Target: "weapon", MaxLevel: 33 };
            });

            var before = hero.Panel;
            var power = EquipmentPowerCalculator.Power(stats.GetEquipment(weapon.ItemId), weapon);
            bag.Use(scroll.Id, weaponId, null, () => 0.99);
            var enhanced = bag.Get(weaponId)!;
            run.Equal(1, enhanced.Enhancement, "强化到 +1");
            run.Equal(2, enhanced.Numbers!.EnhancementUses, "耐久用掉一次");

            var newPower = EquipmentPowerCalculator.Power(stats.GetEquipment(weapon.ItemId), enhanced);
            run.Equal(power.Attack + 1, newPower.Attack, "长剑每级 +1 攻");
            run.Equal(before.PhysicalAttack + 1, hero.Panel.PhysicalAttack, "面板攻击跟着涨");

            var mismatch = bag.Entries.First(entry =>
            {
                var use = items.Items[entry.ItemId].Use;
                return use is { Kind: "enchant", Target: "weapon", MaxLevel: 66 };
            });
            run.Equal("与一般的强化卷轴不同。", bag.TargetProblem(mismatch.Id, weaponId), "换一张不同档的卷轴被拒");

            var view = bag.Get(weaponId)!;
            view.Numbers!.Modifiers.Add(new Modifier { Stat = "strength", Value = 999 });
            run.Equal(enhanced.Numbers.Modifiers.Count, bag.Get(weaponId)!.Numbers!.Modifiers.Count, "副本改动不回写");

            var socketed = bag.Entries.First(entry =>
            {
                var definition = items.Items[entry.ItemId];
                return definition.Equipment is { Locked: false } equipment && equipment.Allows(hero.ClassId) &&
                       (entry.Numbers?.Sockets ?? 0) > 0;
            });
            var gem = bag.Entries.First(entry => items.Items[entry.ItemId].Use?.Kind == "socket");
            var modifier = gem.Numbers!.Modifiers[0];
            bag.Use(gem.Id, socketed.Id);
            var socketedAfter = bag.Get(socketed.Id)!;
            run.Equal(1, socketedAfter.Numbers!.GemModifiers.Count, "宝石词条并进装备");
            run.Equal(modifier.Stat, socketedAfter.Numbers.GemModifiers[0].Stat);
            run.Equal(modifier.Value, socketedAfter.Numbers.GemModifiers[0].Value);
            run.Equal(1, socketedAfter.Gems.Count, "宝石记在实例上");

            run.Throws(() => bag.Use(gem.Id, socketed.Id), "物品已不在背包中");
            hero.Recover();
            run.Equal(1, bag.Get(socketed.Id)!.Numbers!.GemModifiers.Count, "重算面板不会重复并词条");
        });

        run.Case("角色卡：混沌卷轴先判成败、不消耗耐久，普通卷轴第二次判定再升一级", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var bag = hero.Bag;

            foreach (var (id, definition) in items.Items)
                if (!definition.IsPickup) bag.Add(id);

            run.True(stats.Enchantments.ContainsKey("chaos-weapon-scroll"), "混沌武器卷轴有规则");
            run.True(stats.Enchantments.ContainsKey("chaos-armor-scroll"), "混沌防具卷轴有规则");
            run.Equal(300, stats.EnhancementRuleFor("sp-weapon-enhance-scroll", "dagger")?.BonusChance,
                "特级卷轴的第二次判定阈值 +300");
            run.True(stats.EnhancementRuleFor("novice-weapon-scroll", "dagger")?.BonusChance is null,
                "普通卷轴没有加成");

            var chaos = bag.Entries.First(entry =>
            {
                var use = items.Items[entry.ItemId].Use;
                return use is { Kind: "enchant", Target: "weapon", RequiresEnhanced: true };
            });
            var weaponId = bag.WornIds["main-hand"];

            run.Equal("至少需要强化+1以上。", bag.TargetProblem(chaos.Id, weaponId), "混沌卷轴要求先强化过");

            void AtLevel(int level)
            {
                var state = bag.CaptureState();
                var target = state.Instances.First(entry => entry.Id == weaponId);
                target.Enhancement = level;
                target.Numbers!.EnhancementUses = 0;
                bag.RestoreState(state);
            }

            AtLevel(20);
            bag.Use(chaos.Id, weaponId, null, () => 0.999);
            run.Equal(19, bag.Get(weaponId)!.Enhancement, "混沌失败降一级");
            run.Equal(0, bag.Get(weaponId)!.Numbers!.EnhancementUses, "混沌卷轴不消耗耐久");

            bag.Add(chaos.ItemId);
            var second = bag.Entries.First(entry => entry.ItemId == chaos.ItemId && entry.Id != chaos.Id).Id;

            AtLevel(1);
            bag.Use(second, weaponId, null, () => 0);
            run.Equal(3, bag.Get(weaponId)!.Enhancement, "混沌成功升两级");
            run.Equal(0, bag.Get(weaponId)!.Numbers!.EnhancementUses, "仍不消耗耐久");
        });

        run.Case("角色卡：法杖与宝珠的魔攻走掷出的武器百分比", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("warlock", stats, items);
            var weapon = hero.Bag.WornInstances["main-hand"];

            run.Equal(130, weapon.Numbers!.MagicPercent, "术士法杖的魔法占比掷到 130");
            var power = EquipmentPowerCalculator.Power(stats.GetEquipment(weapon.ItemId), weapon);
            run.True(power.MagicAttack > 0, "法杖有魔攻分量");

            var panel = CharacterPanel.Calculate(stats, items, "warlock", 1, null,
                new Dictionary<string, ItemInstance> { ["main-hand"] = weapon });
            run.Equal(power.MagicAttack + 9 + 6, panel.MagicAttack, "法杖 600‰ 智力 + 600‰ 精力");

            var enhanced = weapon.DeepClone();
            enhanced.Enhancement = 10;
            enhanced.Numbers!.EnhancementRule = new EnhancementRule { Step = 7, Threshold = 10, Extra = 1 };
            run.Equal(power.Attack + 71,
                EquipmentPowerCalculator.Power(stats.GetEquipment(weapon.ItemId), enhanced).Attack,
                "十级强化：7×10 + 超过阈值那一级再 +1");
        });
    }
}
