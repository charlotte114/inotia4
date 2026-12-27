namespace Inotia4.Domain.Tests;

using static TestData;

internal static class WorldAndStatsTests
{
    public static void Register(Harness run)
    {
        run.Case("会话记住位置与朝向，换图才增加访问次数", () =>
        {
            var session = new Session();

            session.EnterMap("shadow-camp", new Vec2(120, 312), "south");
            run.Equal("shadow-camp", session.MapId);
            run.Equal(1, session.Visit, "第一次进图算第一次访问");

            // 同图重建不该算新访问，否则地图上的限时刷新会被反复重置。
            session.EnterMap("shadow-camp", new Vec2(200, 200), "east");
            run.Equal(1, session.Visit);
            run.Equal(200f, session.Position.X, "落点应更新");
            run.Equal("east", session.Facing);

            session.EnterMap("shadow-forest-west", new Vec2(40, 168), "west");
            run.Equal(2, session.Visit, "换图应增加访问次数");
        });

        run.Case("会话时间只前进不回退", () =>
        {
            var session = new Session();
            session.Advance(16);
            session.Advance(17);
            run.Equal(33L, session.GameTimeMs);

            session.Advance(-5);
            run.Equal(33L, session.GameTimeMs, "负数增量不该把时间拨回去");
        });

        run.Case("千分比运算按向零截断", () =>
        {
            var increase = new CombatOperation { Kind = "increase-thousandth", RatePerThousand = 250 };
            run.Equal(125, CombatOperations.Apply(100, increase));

            var decrease = new CombatOperation { Kind = "decrease-thousandth", RatePerThousand = 300 };
            run.Equal(63, CombatOperations.Apply(90, decrease), "90×0.7=63，不该四舍五入成 63.0 以外的值");

            var divide = new CombatOperation { Kind = "divide", Divisor = 0 };
            run.Equal(0, CombatOperations.Apply(100, divide), "除数为零时给 0，不抛异常");
        });

        run.Case("技能基础值取物理与魔法中较大的一条", () =>
        {
            var best = DamageFormula.BestNormalDamage(100, 500, 0, 40, 0);
            run.Equal(150, best, "物攻 100 加 50% 增幅 = 150，高于魔攻 40");
        });

        run.Case("黑暗之击先取当前较高的普攻伤害，剑之灵魂只在命中时加一次", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }
            var action = ReadSkills(root).Skills["dark-strike"].Action;
            var unit = action?.CombatUnits?.OfType<NumericUnit>().Single()
                ?? throw new InvalidOperationException("黑暗之击缺少伤害单元");
            var prepared = DamageFormula.Prepare(unit, 1, new PrimaryAttributes())
                ?? throw new InvalidOperationException("黑暗之击缺少等级公式");
            run.Equal("bestNormalDamage", prepared.Source);
            var best = DamageFormula.BestNormalDamage(100, 200, 0, 110, 500);
            run.Equal(165, best, "物理 120，魔法 165");
            var baseDamage = DamageFormula.Resolve(prepared, best);
            run.Equal(347, baseDamage, "165 × 210.5%，向零截断");
            var fighter = new Fighter { HitBase = 100, PhysicalDamageRate = 200, MagicDamageRate = 500 };
            var hit = HitResolver.RollPhysical(fighter, new Fighter(), () => 0.5, baseDamage, 210);
            run.Equal(489, hit.Damage, "物理命中只计物伤与剑之灵魂增幅，347 × (1 + 20% + 21%)");
        });

        run.Case("五维贡献按权重求和再除十截断", () =>
        {
            var unit = new NumericUnit
            {
                Effect = "damage",
                Source = "physicalAttack",
                AttributeWeights = new Dictionary<string, int> { ["strength"] = 5, ["dexterity"] = 3 },
                Ranks = [new DamageRank { FixedAddition = 7 }],
            };
            var attributes = new PrimaryAttributes { Strength = 13, Dexterity = 9 };

            var prepared = DamageFormula.Prepare(unit, 1, attributes)!;
            run.Equal(9, prepared.WeightedAddition, "(5×13 + 3×9) / 10 = 9.2，截断为 9");
            run.Equal(7, prepared.FixedAddition);
            run.Equal(116, DamageFormula.Resolve(prepared, 100), "100 + 9 + 7");
        });

        run.Case("治疗不吃固定加值", () =>
        {
            var unit = new NumericUnit
            {
                Effect = "heal",
                Source = "magicAttack",
                Ranks = [new DamageRank { FixedAddition = 50 }],
            };

            var prepared = DamageFormula.Prepare(unit, 1, new PrimaryAttributes())!;
            run.Equal(0, prepared.FixedAddition, "治疗量由权重和运算决定，固定加值被忽略");
        });

        run.Case("命中率高的攻击必定命中，并按抗性减伤", () =>
        {
            var attacker = new Fighter { Level = 10, PhysicalAttack = 200, HitBase = 100 };
            var target = new Fighter { Level = 10, PhysicalResistance = 500, EvasionBase = 0 };

            var hit = HitResolver.RollPhysical(attacker, target, () => 0.5);
            run.Equal(HitKind.Hit, hit.Kind);
            run.Equal(100, hit.Damage, "200 点伤害被 50% 抗性砍半");
        });

        run.Case("闪避值高到一定程度就会落空", () =>
        {
            var attacker = new Fighter { Level = 10, PhysicalAttack = 200, HitBase = 100 };
            var target = new Fighter { Level = 10, EvasionBase = 0, EvasionBonus = 750 };

            var hit = HitResolver.RollPhysical(attacker, target, () => 0.5);
            run.Equal(HitKind.Miss, hit.Kind, "750 闪避加成应把 500 的掷点吃掉");
        });

        run.Case("暴击按暴击率触发，伤害再乘暴击倍率", () =>
        {
            var attacker = new Fighter { Level = 10, PhysicalAttack = 100, HitBase = 100, CriticalRate = 500, CriticalDamage = 1000 };
            var target = new Fighter { Level = 10, EvasionBase = 0 };

            var critical = HitResolver.RollPhysical(attacker, target, () => 0.3);
            run.Equal(HitKind.Critical, critical.Kind);
            run.Equal(200, critical.Damage, "100 点基础伤害乘 2 倍暴击");

            var normal = HitResolver.RollPhysical(attacker, target, () => 0.9);
            run.Equal(HitKind.Hit, normal.Kind, "掷点高过暴击率就是普攻");
        });

        run.Case("盾挡会落在普攻之前的判定顺序里", () =>
        {
            var attacker = new Fighter { Level = 10, PhysicalAttack = 100, HitBase = 100 };
            var target = new Fighter { Level = 10, EvasionBase = 0, ShieldBlock = 500 };

            var blocked = HitResolver.RollPhysical(attacker, target, () => 0.3);
            run.Equal(HitKind.ShieldBlock, blocked.Kind);
            run.True(blocked.Damage < 100, $"盾挡应该减伤，实际 {blocked.Damage}");
        });

        run.Case("防御换算成减伤比例", () =>
        {
            var resolved = new Fighter { Level = 10, Defense = 220, DefenseRate = 0 }.Resolved();
            run.Equal(458, resolved.PhysicalResistance);
        });

        run.Case("冷却按有效帧数计算，到帧即可用", () =>
        {
            var cooldowns = new CooldownStore();
            cooldowns.Start("basic", 100, 800, 0);
            run.False(cooldowns.IsReady("basic", 79));
            run.True(cooldowns.IsReady("basic", 80), "加速到 80% 后 100 帧变 80 帧");
            run.Equal(10, cooldowns.RemainingFrames("basic", 70));
        });

        run.Case("战斗时钟只推进整数帧，余数留到下次", () =>
        {
            var clock = new CombatClock();
            clock.Advance(100);
            run.Equal(1L, clock.Frame, "100 毫秒是 1 帧，余 40");
            clock.Advance(20);
            run.Equal(2L, clock.Frame, "余的 40 加上 20 凑满第二帧");
        });

        run.Case("角色面板按职业基础五维算出真实数值", () =>
        {
            var catalog = new CharacterStatsCatalog
            {
                Classes = new Dictionary<string, ClassAttributes>
                {
                    ["dark-knight"] = new() { Strength = 13, Dexterity = 9, Vitality = 12, Intelligence = 9, Mentality = 5 },
                },
            };

            var panel = CharacterPanel.Calculate(catalog, new ItemCatalog(), "dark-knight", 1);

            run.Equal(10, panel.PhysicalAttack);
            run.Equal(640 + 72 * 1 + 80 * 12, panel.MaxHealth);
            run.Equal(12, panel.BaseDefense);
            run.Equal(130, panel.PhysicalResistance, "1000×12/(12+20×(1+3)) = 130");
            run.Equal(56, panel.HitBase, "4×(敏捷 9 + 精力 5)");
            run.Equal(926, panel.HitRate);
            run.Equal(173, panel.EvasionRate);
        });

        run.Case("等级只影响含等级的项", () =>
        {
            var catalog = new CharacterStatsCatalog
            {
                Classes = new Dictionary<string, ClassAttributes>
                {
                    ["dark-knight"] = new() { Strength = 13, Dexterity = 9, Vitality = 12, Intelligence = 9, Mentality = 5 },
                },
            };

            var level1 = CharacterPanel.Calculate(catalog, new ItemCatalog(), "dark-knight", 1);
            var level10 = CharacterPanel.Calculate(catalog, new ItemCatalog(), "dark-knight", 10);

            run.Equal(level1.MaxHealth + 72 * 9, level10.MaxHealth, "每级加 72 点血");
            run.Equal(level1.PhysicalAttack, level10.PhysicalAttack, "五维没变，攻击不该变");
            run.True(level10.PhysicalResistance < level1.PhysicalResistance, "等级越高，同样的防御提供的减伤越低");
        });

        run.Case("自己加的点会算进五维和派生值", () =>
        {
            var catalog = new CharacterStatsCatalog
            {
                Classes = new Dictionary<string, ClassAttributes>
                {
                    ["dark-knight"] = new() { Strength = 13, Dexterity = 9, Vitality = 12, Intelligence = 9, Mentality = 5 },
                },
            };

            var allocated = new PrimaryAttributes { Strength = 5 };
            var panel = CharacterPanel.Calculate(catalog, new ItemCatalog(), "dark-knight", 1, allocated);

            run.Equal(18, panel.Attributes.Strength);
            run.Equal(13, panel.PhysicalAttack, "力量 18×0.5 截断得 9，加敏捷 4");
        });

        run.Case("初始装备按公式得出真实面板", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("      跳过：没找到 public/content");
                return;
            }

            var stats = JsonSerializer.Deserialize<CharacterStatsCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "character-stats.json")))!;
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;

            var bag = new Bag(() => { }, items, "dark-knight", seed: true,
                new EquipmentBagRules(stats, items, "dark-knight"));
            run.Equal(2, bag.WornIds.Count, "黑暗骑士开局是长剑 + 盾");
            run.Equal("basic-longsword", bag.WornInstances["main-hand"].ItemId);
            run.Equal("basic-shield", bag.WornInstances["off-hand"].ItemId);

            var panel = CharacterPanel.Calculate(stats, items, "dark-knight", 1, null, bag.WornInstances);

            run.Equal("longsword", panel.WeaponKind);
            run.Equal(18, panel.PhysicalAttack, "武器 7 + 力量 13×0.6 截断 7 + 敏捷 9 折半 4");
            run.Equal(19, panel.MagicAttack, "魔法 5 + 智力 9 + 精力 5");
            run.Equal(24, panel.BaseDefense, "盾 12 + 体力 12");
            run.Equal(230, panel.PhysicalResistance, "1000×24/(24+20×(1+3))");
            run.Equal(956, panel.HitRate, "命中基础 56，加成 30");
            run.Equal(70, panel.CriticalRate, "默认 30 + 长剑 40");
            run.Equal(120, panel.ShieldBlock);
            run.True(panel.OffHandShield, "副手是盾时盾挡才生效");
            run.Equal(1672, panel.MaxHealth);
        });

        run.Case("武器种类决定五维换算系数", () =>
        {
            var catalog = new CharacterStatsCatalog
            {
                Classes = new Dictionary<string, ClassAttributes>
                {
                    ["dark-knight"] = new() { Strength = 13, Dexterity = 9, Vitality = 12, Intelligence = 9, Mentality = 5 },
                },
                Equipment = new Dictionary<string, EquipmentNumbers>
                {
                    ["two"] = new() { Attack = 0 },
                    ["long"] = new() { Attack = 0 },
                    ["staff"] = new() { Attack = 0 },
                },
            };

            var items = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition>
                {
                    ["two"] = new() { Kind = "two-handed", Equipment = new EquipmentSlotDefinition { Slot = "main-hand" } },
                    ["long"] = new() { Kind = "longsword", Equipment = new EquipmentSlotDefinition { Slot = "main-hand" } },
                    ["staff"] = new() { Kind = "staff", Equipment = new EquipmentSlotDefinition { Slot = "main-hand" } },
                },
            };

            CharacterPanel With(string? itemId)
            {
                var worn = new Dictionary<string, ItemInstance>();
                if (itemId is not null) worn["main-hand"] = new ItemInstance { Id = "t", ItemId = itemId };
                return CharacterPanel.Calculate(catalog, items, "dark-knight", 1, null, worn);
            }

            run.Equal(13, With("two").PhysicalAttack);
            run.Equal(11, With("long").PhysicalAttack);
            run.Equal(10, With("staff").PhysicalAttack, "法杖按 500‰ 计力量");
            run.Equal(10, With(null).PhysicalAttack, "徒手同样 500‰");

            run.Equal(8, With("staff").MagicAttack);
            run.Equal(0, With(null).MagicAttack, "空手没有魔攻");
        });

        run.Case("同一身份掷出的词条每次都一样", () =>
        {
            var first = new SeededRandom("battle:dark-knight:basic-longsword:1");
            var second = new SeededRandom("battle:dark-knight:basic-longsword:1");

            for (var index = 0; index < 8; index++) run.Equal(first.Next(0, 1000), second.Next(0, 1000));

            // 身份不同就该是另一条序列，否则所有装备会共用同一组词条。
            run.True(new SeededRandom("battle:dark-knight:basic-shield:1").Next(0, 1000000) !=
                     new SeededRandom("battle:dark-knight:basic-longsword:1").Next(0, 1000000));
        });

        run.Case("强化等级按卷轴规则加攻击", () =>
        {
            var definition = new EquipmentNumbers { Attack = 7 };
            var entry = new ItemInstance
            {
                Id = "x",
                ItemId = "basic-longsword",
                Enhancement = 5,
                Numbers = new ItemNumbers
                {
                    EnhancementRule = new EnhancementRule { Step = 1, Threshold = 3, Extra = 1 },
                },
            };

            run.Equal(15, EquipmentPowerCalculator.Power(definition, entry).Attack);

            entry.Numbers.EnhancementRule = null;
            run.Equal(7, EquipmentPowerCalculator.Power(definition, entry).Attack);
        });

        run.Case("装备校验拦住职业、槽位与等级不符", () =>
        {
            var sword = new ItemDefinition
            {
                Name = "长剑",
                Level = 1,
                Equipment = new EquipmentSlotDefinition { Slot = "main-hand", Classes = ["dark-knight", "warrior"] },
            };
            var lateSword = new ItemDefinition
            {
                Name = "晚熟长剑",
                Level = 20,
                Equipment = new EquipmentSlotDefinition { Slot = "main-hand", Classes = ["dark-knight"] },
            };

            var catalog = new ItemCatalog
            {
                Items = new Dictionary<string, ItemDefinition> { ["sword"] = sword, ["late-sword"] = lateSword },
            };
            var bag = new Bag(() => { }, catalog, "dark-knight",
                rules: new EquipmentBagRules(new CharacterStatsCatalog(), catalog, "dark-knight", () => 1));
            bag.Add("sword");
            bag.Add("late-sword");
            var swordId = bag.Entries.First(entry => entry.ItemId == "sword").Id;
            var lateId = bag.Entries.First(entry => entry.ItemId == "late-sword").Id;

            run.Equal(null, bag.EquipProblem(swordId, "main-hand"), "长剑 1 级能装");
            run.True(bag.EquipProblem(swordId, "main-hand", classId: "warlock") is not null, "术士不该能装长剑");
            run.True(bag.EquipProblem(swordId, "off-hand") is not null, "槽位不符要拦");
            run.True(bag.EquipProblem(lateId, "main-hand") is not null, "等级不够要拦");
        });
    }
}
