namespace Inotia4.Domain.Tests;

using static TestData;

internal static class SkillsAndMenusTests
{
    public static void Register(Harness run)
    {
        run.Case("快捷栏方案：三个独立的十二格方案按身份和职业保存，覆盖需同意", () =>
        {
            var storage = new MemorySaveStorage();
            var presets = new ShortcutPresets(storage);
            var root = FindContentRoot() ?? throw new InvalidOperationException("找不到技能目录");
            var catalog = ReadSkills(root);
            var bag = new Bag();
            var skills = new SkillConfiguration();
            var target = new ShortcutPresetTarget("player", "dark-knight", bag, skills, catalog);
            var slash = new ShortcutEntry(ShortcutEntry.SkillKind, "dark-strike");
            var row = ShortcutLayout.EmptyRow();
            for (var slot = 0; slot < 3; slot++)
            {
                row[slot + 6] = slash;
                run.True(presets.Save(target, slot, row, false));
                row[slot + 6] = null;
            }
            var restored = new ShortcutPresets(storage);
            run.False(restored.Save(target, 1, row, false), "未经确认不覆盖已有方案");
            run.False(restored.Save(target, 0, [slash], true), "不完整的方案不能覆盖");
            for (var slot = 0; slot < 3; slot++)
            {
                var loaded = restored.Preview(target, slot) ?? throw new InvalidOperationException("未保存");
                run.Equal(12, loaded.Saved.Length);
                run.Equal(slash, loaded.Saved[slot + 6]);
            }
            run.True(restored.Save(target, 1, row, true));
            run.False(restored.Contains(target with { ClassId = "warlock" }, 0));
            var partner = target with { Owner = "story-one" };
            run.False(restored.Contains(partner, 0));
            run.True(restored.Save(partner, 0, row, false));
            run.True(new ShortcutPresets(storage).Contains(partner with { Owner = "mercenary-two" }, 0));
            run.False(new ShortcutPresets(NoSaveStorage.Instance).Save(target, 0, row, false));
            storage.Items[storage.Items.Keys.Single()] = "invalid";
            var broken = new ShortcutPresets(storage);
            run.False(broken.Readable);
            run.False(broken.Save(target, 0, row, false), "不覆盖损坏的文件");
        });

        run.Case("快捷栏方案：应用时重查已学技能和库存，不串人、不挪格、不改变页码", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("找不到技能目录");
            var catalog = ReadSkills(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json"))) ?? throw new InvalidOperationException();
            var bag = new Bag(catalog: items);
            bag.Add("healing-potion-s");
            bag.Add("basic-longsword");
            var skills = new SkillConfiguration();
            skills.DebugInstallLevels("dark-knight", new Dictionary<string, int> { ["dark-strike"] = 1 });
            skills.SetShortcutPage("dark-knight", 1);
            var target = new ShortcutPresetTarget("ally", "dark-knight", bag, skills, catalog);
            var bar = ShortcutBar.For(bag, "ally", []);
            var hero = ShortcutBar.For(bag, "player", ["dark-strike"]);
            var original = hero.Row();
            var row = ShortcutLayout.EmptyRow();
            row[0] = new ShortcutEntry(ShortcutEntry.SkillKind, "dark-strike");
            row[1] = new ShortcutEntry(ShortcutEntry.SkillKind, "touch-of-agony");
            row[2] = new ShortcutEntry(ShortcutEntry.ItemKind, "basic-longsword");
            row[3] = new ShortcutEntry(ShortcutEntry.SkillKind, catalog.SkillsOf("dark-knight")
                .First(id => id != "dark-strike" && catalog.Skills[id].IsActive));
            row[6] = new ShortcutEntry(ShortcutEntry.ItemKind, "healing-potion-s");
            row[11] = row[0];
            var presets = new ShortcutPresets(new MemorySaveStorage());
            run.True(presets.Save(target, 0, row, false));
            run.Equal(3, presets.Preview(target, 0)?.Skipped);
            bag.Remove("healing-potion-s", 1);
            var rev = bag.Revision;
            run.Equal(4, presets.Apply(target, 0)?.Skipped);
            run.Equal(rev + 1, bag.Revision, "两页一次提交");
            run.Equal(1, bar.Row().Count(entry => entry is not null));
            run.Equal(row[11], bar.Row()[11], "重复技能只保留最后一格");
            run.True(original.SequenceEqual(hero.Row()));
            run.Equal(1, skills.ShortcutPage("dark-knight"));
            run.Equal(1, skills.ActiveSkills(catalog, "dark-knight").Count);
            bag.Add("healing-potion-s");
            presets.Apply(target, 0);
            run.Equal(row[6], bar.Row()[6], "补货后再次应用原方案");
            run.Equal(1, bag.Count("healing-potion-s"));
            row[0] = row[6] = row[11] = null;
            run.True(presets.Save(target, 1, row, false));
            rev = bag.Revision;
            run.True(presets.Apply(target, 1) is null, "方案全失效不能清空当前配置");
            run.Equal(rev, bag.Revision);
        });

        run.Case("技能成长：九十门技能两种身份各有八级，伙伴档位覆盖主角档位", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var catalog = ReadSkills(root);
            run.Equal(90, catalog.Skills.Count, "技能总数");

            foreach (var (id, skill) in catalog.Skills)
            {
                run.True(skill.Companion is not null, $"{id} 缺少伙伴成长块");
                foreach (var member in new[] { "player", "story-companion", "recruited-companion" })
                {
                    var selected = catalog.SkillForGrowth(id, member != "player");
                    var levels = selected.Ranks.Select(rank => rank.Level).ToList();
                    run.Equal("1,2,3,4,5,6,7,8", string.Join(",", levels), $"{id}/{member} 的级次");
                }
            }

            var hero = catalog.SkillForGrowth("dark-strike", false);
            var companion = catalog.SkillForGrowth("dark-strike", true);
            run.True(!ReferenceEquals(hero.Ranks, companion.Ranks), "伙伴用的是另一份等级表");
            run.Equal(1, hero.Ranks[0].PointCost);
            run.Equal(2, companion.Ranks[0].PointCost);
        });

        run.Case("技能耗蓝：按施法者的等级取对应成长表，缺少等级不能当作免费", () =>
        {
            var skill = new SkillDefinition
            {
                Ranks = [new SkillRank { Level = 1, ManaCost = 25 }, new SkillRank { Level = 2, ManaCost = 50 }],
                Companion = new SkillGrowthDefinition
                {
                    Ranks = [new SkillRank { Level = 3, ManaCost = 0 }, new SkillRank { Level = 1, ManaCost = 40 }],
                },
            };
            run.Equal(25, skill.BaseManaCost(1, companion: false));
            run.Equal(40, skill.BaseManaCost(1, companion: true));
            run.Equal(0, skill.BaseManaCost(3, companion: true));
            run.True(skill.BaseManaCost(0, companion: true) is null);
            run.True(skill.BaseManaCost(2, companion: true) is null, "伙伴不能借用主角的等级表");
            run.True(skill.BaseManaCost(3, companion: false) is null, "主角不能借用伙伴的等级表");
        });

        run.Case("菜单重置：两种重置都确认后单独扣两万铜，余额不足或重复操作不扣", () =>
        {
            var root = FindContentRoot();
            if (root is null) return;
            var (hero, party) = ReadParty(root, "dark-knight");
            var catalog = ReadSkills(root);
            var skills = new StorySkillProgression(hero, catalog);
            var session = new Session { Hero = hero, Bag = hero.Bag, Skills = skills, Party = party, Journal = new QuestJournal() };
            hero.AddExperience(40000);
            hero.Allocate("strength", 1);
            skills.Learn(catalog.SkillsOf(hero.ClassId)[0]);
            session.GainMoney(19999);
            run.Throws(session.ResetAttributesAtMenu, "金币不足");
            run.Throws(session.ResetSkillsAtMenu, "金币不足");
            run.Equal(19999, session.Money);
            run.Equal(1, hero.Allocated.Strength);
            run.Equal(0, skills.ResetVersion);
            session.GainMoney(1);
            session.ResetAttributesAtMenu();
            run.Equal(0, hero.Allocated.Strength);
            run.Equal(0, session.Money);
            session.GainMoney(20000);
            run.Throws(session.ResetAttributesAtMenu, "还没有分配能力点");
            session.ResetSkillsAtMenu();
            run.Equal(1, skills.ResetVersion);
            run.Equal(0, session.Money);
            run.Throws(session.ResetSkillsAtMenu, "还没有学习新技能或提升技能等级");
        });

        run.Case("技能成长：主角的技能点记在角色卡上，初始化只清药水与已花掉的", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var catalog = ReadSkills(root);
            var hero = new BattleCharacter("dark-knight", stats, items);
            var progression = new StorySkillProgression(hero, catalog);

            hero.AddExperience((stats.ExperienceToNext(1) ?? 0) + (stats.ExperienceToNext(2) ?? 0));
            run.Equal(2, progression.Points, "3 级给两点");

            var skillId = catalog.SkillsOf("dark-knight")[0];
            var cost = catalog.Skills[skillId].Ranks[1].PointCost;
            var learned = progression.Learn(skillId);
            run.Equal(2, learned, "学到 2 级");
            run.Equal(2 - cost, progression.Points, "扣掉这一级的 pointCost");

            hero.GrantSkillPoint();
            run.Equal(3 - cost, progression.Points, "药水加一点");

            progression.Reset();
            run.Equal(2, progression.Points, "初始化后只剩等级带来的那两点");
            run.Equal(1, progression.Draft(catalog, "dark-knight").LevelOf(skillId), "回到初始技能");
            run.Equal(1, progression.ResetVersion, "初始化次数 +1");
        });

        run.Case("技能成长：物品用途里的技能书、洗点与灵药都由技能进度结算", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var catalog = ReadSkills(root);
            var hero = new BattleCharacter("dark-knight", stats, items);
            var progression = new StorySkillProgression(hero, catalog);

            run.Equal("获得 1 个技能点", progression.ApplyItem(ItemUseRules.SkillPointItem), "卓越灵药给一点技能点");
            run.Equal(1, progression.Points);

            run.Equal("已初始化技能与技能点", progression.ApplyItem("skills-reset-spell"), "洗点药水走技能进度");

            run.True(progression.ApplyItem("healing-potion-s") is null, "其它用途不由技能进度结算");
        });

        run.Case("商店：点货先弹说明，不可出售直接提示", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var bag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { StartMap = "shadow-camp", Bag = bag };
            var shop = new Storefront(catalog, items, stats, session, "crooked-street-vendor-582a688d", "shadow-camp");
            var trade = new ShopTrade(shop, session);

            var offer = shop.Offers.First(item => !item.Sold);
            run.True(trade.Select(TradeKind.Buy, offer.Id), "选中货架上的第一件");
            run.Equal(TradeStep.Description, trade.Step, "先停在说明面板");
            run.True(!trade.ModalOpen, "说明面板不算弹层");

            trade.BeginTrade();
            run.Equal(trade.Maximum() > 1 ? TradeStep.Quantity : TradeStep.Confirm, trade.Step,
                "能多买的问数量，否则直接确认");
            trade.Cancel();
            run.True(!trade.Active, "取消后没有选中");

            // 任务物品不能卖：跳过说明直接给提示框。
            var questId = items.Items.First(pair => pair.Value.Category == "quest").Key;
            bag.Add(questId);
            var questEntry = bag.Entries.First(entry => entry.ItemId == questId);
            run.True(trade.Select(TradeKind.Sell, questEntry.Id), "选得中任务物品");
            run.Equal(TradeStep.Notice, trade.Step, "不可出售直接落到提示");
        });

        run.Case("商店：数量上限按堆叠与限购、确认后一进一出", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (catalog, items, stats) = ReadShops(root);
            var bag = new Bag(() => { }, items, "dark-knight", rules: new EquipmentBagRules(stats, items, "dark-knight"));
            var session = new Session { StartMap = "shadow-camp", Bag = bag };
            var shop = new Storefront(catalog, items, stats, session, "merchandise-dealer-b09d9585", "shadow-camp");
            var trade = new ShopTrade(shop, session);

            var potion = shop.Offers.First(offer => offer.Instance.ItemId == "healing-potion-s");
            trade.Select(TradeKind.Buy, potion.Id);
            run.Equal(99, trade.Maximum(), "常驻堆叠商品一次一组九十九");

            trade.BeginTrade();
            run.Equal(TradeStep.Quantity, trade.Step, "能多买的先问数量");
            trade.Adjust(1);
            run.Equal(2, trade.Quantity, "加一件");
            trade.Adjust(-5);
            run.Equal(1, trade.Quantity, "减到 1 就停");
            trade.Adjust(1);
            run.Equal(2, trade.Quantity, "再要一件");

            var price = shop.BuyPrice(potion.Id);
            session.GainMoney(price * 3);
            trade.ToConfirm();
            run.Equal(TradeStep.Confirm, trade.Step, "确定后进确认框");
            run.Equal(price * 2, trade.Total(), "总额 = 单价 × 数量");
            run.True(!trade.Insufficient(), "钱够");

            run.Equal<string?>(null, trade.Confirm(), "买入成功");
            run.Equal(price, session.Money, "三瓶的钱扣掉两瓶");
            run.Equal(2, bag.Count("healing-potion-s"), "两瓶入包");
            run.True(!trade.Active, "成交后没有选中");

            var lamp = new Storefront(catalog, items, stats, session, "lamp-dealer-007", "silent-cave-depths",
                new LcgRandom(3).Next);
            var second = new ShopTrade(lamp, session);
            var expensive = lamp.Offers.FirstOrDefault(offer => !offer.Sold && lamp.BuyPrice(offer.Id) > session.Money);
            if (expensive is not null)
            {
                second.Select(TradeKind.Buy, expensive.Id);
                second.BeginTrade();
                second.ToConfirm();
                run.True(second.Insufficient(), "买不起");
                run.Equal("金币不足", second.Confirm(), "报金币不足");
            }
        });

        run.Case("技能页：展示行、说明正文与下一级预览逐字对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "skill-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 skill-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var golden = document.RootElement.GetProperty("skills");

            var ranksChecked = 0;
            var levelsChecked = 0;

            foreach (var entry in golden.EnumerateObject())
            {
                var id = entry.Name;
                run.True(catalog.Skills.ContainsKey(id), $"技能表缺 {id}");
                var skill = catalog.Skills[id];

                foreach (var (expectedRank, index) in entry.Value.GetProperty("ranks").EnumerateArray()
                             .Select((value, position) => (value, position)))
                {
                    var actual = SkillDisplay.Entries(skill, skill.Ranks[index])
                        .Select(item => $"{item.Label}|{item.Text}");
                    var want = expectedRank.GetProperty("entries").EnumerateArray().Select(item => item.GetString());
                    run.Equal(string.Join("\n", want), string.Join("\n", actual), $"{id} 第 {index + 1} 级的详情行");
                    run.Equal(expectedRank.GetProperty("pointCost").GetInt32(), skill.Ranks[index].PointCost,
                        $"{id} 第 {index + 1} 级的技能点消耗");
                    ranksChecked++;
                }

                foreach (var level in entry.Value.GetProperty("levels").EnumerateArray())
                {
                    var value = level.GetProperty("level").GetInt32();

                    var description = DescriptionTextPart.Plain(SkillDetailLines.DescriptionParts(skill, value));
                    run.Equal(level.GetProperty("description").GetString(), description, $"{id} LV{value} 的说明正文");

                    var expectedLearning = level.GetProperty("learning").GetString()!;
                    if (expectedLearning.Length > 0)
                    {
                        var requirements = new SkillLearningRequirements(value, 3, 0, 7, false, false, true);
                        var learning = DescriptionTextPart.Plain(SkillDetailLines.LearningParts(skill.Name, value, requirements));
                        run.Equal(expectedLearning, learning, $"{id} LV{value} 的学习条件");
                    }

                    var preview = SkillDetailLines.NextLevelPreview(skill.Ranks, value, skill.Kind,
                            skill.NormalMaxLevel, skill.Display)
                        .Select(row => $"{row.Label}|{row.From}|{row.To}|{row.Kind}");
                    var expectedPreview = level.GetProperty("preview").EnumerateArray().Select(item => item.GetString());
                    run.Equal(string.Join("\n", expectedPreview), string.Join("\n", preview), $"{id} LV{value} 的下一级预览");

                    levelsChecked++;
                }
            }

            Console.WriteLine($"      覆盖 {golden.EnumerateObject().Count()} 门技能、{ranksChecked} 级数值、{levelsChecked} 段说明");
            run.True(ranksChecked > 400, "等级数据太少，基准可能没生成完整");
        });

        run.Case("技能页：职业表与初始技能点口径", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var stats = JsonSerializer.Deserialize<CharacterStatsCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "character-stats.json")))!;

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "..", "godot", "tests", "data", "skill-output.json")));
            var goldenClasses = document.RootElement.GetProperty("classes").EnumerateArray().ToList();
            run.Equal(goldenClasses.Count, catalog.Classes.Length, "职业数量");
            foreach (var expected in goldenClasses)
            {
                var id = expected.GetProperty("id").GetString()!;
                var skills = expected.GetProperty("skills").EnumerateArray().Select(item => item.GetString()!).ToList();
                run.Equal(string.Join(",", skills), string.Join(",", catalog.SkillsOf(id)), $"{id} 的技能表次序");
            }

            var hero = new BattleCharacter("dark-knight", stats, items);
            var progression = new StorySkillProgression(hero, catalog);
            run.Equal(0, progression.Points, "1 级没有技能点");

            var draft = progression.Draft(catalog, "dark-knight");
            var skillIds = catalog.SkillsOf("dark-knight");
            run.Equal(1, draft.LevelOf(skillIds[0]), "初始主动技能是 1 级");
            run.Equal(0, draft.LevelOf(skillIds[1]), "第二个技能从 0 级开始");

            hero.AddExperience((stats.ExperienceToNext(1) ?? 0) + (stats.ExperienceToNext(2) ?? 0));
            run.Equal(3, hero.Level, "喂够经验升到 3 级");
            var rank = progression.LearningRequirements(skillIds[0]);
            run.Equal(2, progression.Points, "3 级给两点技能点");
            var before = progression.Points;
            var next = progression.Learn(skillIds[0]);
            run.Equal(2, next, "学到 2 级");
            run.Equal(before - catalog.Skills[skillIds[0]].Ranks[1].PointCost, progression.Points, "扣的是 2 级的 pointCost");
            run.True(progression.InvestedPoints() > 0, "投入点数按累计行统计");

            progression.Reset();
            run.Equal(2, progression.Points, "初始化后只剩等级带来的技能点");
            run.Equal(1, progression.Draft(catalog, "dark-knight").LevelOf(skillIds[0]), "初始化后回到初始技能");
        });

        run.Case("任务日志：分组、排序与详情正文逐字对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "quest-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 quest-output.json 基准"); return; }

            var campaign = JsonSerializer.Deserialize<CampaignContent>(
                File.ReadAllText(Path.Combine(root, "content", "campaign.json")))!;

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var runs = document.RootElement.GetProperty("runs");

            static Dictionary<string, QuestProgress> States(JsonElement source) =>
                source.EnumerateObject().ToDictionary(
                    quest => quest.Name,
                    quest => new QuestProgress
                    {
                        Status = quest.Value.GetProperty("status").GetString() switch
                        {
                            "active" => QuestStatus.Active,
                            "ready" => QuestStatus.Ready,
                            "completed" => QuestStatus.Completed,
                            "available" => QuestStatus.Available,
                            _ => QuestStatus.Locked,
                        },
                        Goals = quest.Value.GetProperty("goals").EnumerateObject().ToDictionary(
                            goal => goal.Name, goal => goal.Value.GetInt32()),
                        CompletedCycles = quest.Value.TryGetProperty("completedCycles", out var cycles) ? cycles.GetInt32() : 0,
                    });

            var groupsChecked = 0;
            foreach (var runCase in new[] { "A", "B" })
            {
                var states = States(document.RootElement.GetProperty("states").GetProperty(runCase));
                var golden = runs.GetProperty(runCase).EnumerateArray().ToList();
                var actual = QuestJournalView.Groups(campaign, states);
                run.Equal(golden.Count, actual.Count, $"第 {runCase} 轮的组数");
                for (var index = 0; index < Math.Min(golden.Count, actual.Count); index += 1)
                {
                    var expected = golden[index];
                    var group = actual[index];
                    run.Equal(expected.GetProperty("id").GetString(), group.Definition.Id, $"第 {runCase} 轮第 {index + 1} 组的 id");
                    run.Equal(expected.GetProperty("kind").GetString(), group.Definition.Kind, $"{group.Definition.Id} 的主支线");
                    run.Equal(expected.GetProperty("ready").GetBoolean(), group.Ready, $"{group.Definition.Id} 的可交付标记");
                    var entries = expected.GetProperty("entries").EnumerateArray().ToList();
                    run.Equal(entries.Count, group.Entries.Count, $"{group.Definition.Id} 的段数");
                    for (var entry = 0; entry < Math.Min(entries.Count, group.Entries.Count); entry += 1)
                    {
                        run.Equal(entries[entry].GetProperty("id").GetString(), group.Entries[entry].Quest.Id,
                            $"{group.Definition.Id} 第 {entry + 1} 段的任务 id");
                        run.Equal(entries[entry].GetProperty("status").GetString(),
                            group.Entries[entry].State.Status switch
                            {
                                QuestStatus.Active => "active",
                                QuestStatus.Ready => "ready",
                                QuestStatus.Completed => "completed",
                                _ => "other",
                            }, $"{group.Definition.Id} 第 {entry + 1} 段的状态");
                    }

                    run.Equal(expected.GetProperty("text").GetString(),
                        QuestJournalView.Text(group, id => id), $"{group.Definition.Id} 的详情正文");
                    groupsChecked++;
                }
            }

            var samples = 0;
            foreach (var sample in document.RootElement.GetProperty("textLayout").EnumerateArray())
            {
                var value = sample.GetProperty("value").GetString()!;
                var merged = new List<string>();
                foreach (var part in QuestTextLayout.Parts(value))
                {
                    var rendered = part.IsBreak ? "BREAK" : $"{part.Tone.ToString().ToLower()}|{part.Text}";
                    if (part.IsBreak || merged.Count == 0 || merged[^1].StartsWith("BREAK") ||
                        merged[^1].Split('|')[0] != part.Tone.ToString().ToLower())
                        merged.Add(rendered);
                    else merged[^1] = merged[^1] + part.Text;
                }

                var parts = merged.AsEnumerable();
                var expectedParts = sample.GetProperty("parts").EnumerateArray().Select(item => item.GetString());
                run.Equal(string.Join("\n", expectedParts), string.Join("\n", parts), "控制符拆段");

                static float Measure(string text) => text.Length * 10f;
                var lines = QuestTextLayout.Layout(QuestTextLayout.Parts(value), 100f, Measure);
                var actualLines = lines.Select(line => string.Join("\n", line.Runs
                        .Select(runItem => $"{runItem.Tone.ToString().ToLower()}|{runItem.X}|{runItem.Text}"))
                    + $"\nWIDTH|{line.Width}");
                var expectedLines = sample.GetProperty("lines").EnumerateArray().Select(line =>
                    string.Join("\n", line.GetProperty("runs").EnumerateArray().Select(item => item.GetString()))
                    + $"\nWIDTH|{line.GetProperty("width").GetSingle()}");
                run.Equal(string.Join("||", expectedLines), string.Join("||", actualLines), "断行与色段");
                samples++;
            }

            var runA = runs.GetProperty("A").EnumerateArray().Count();
            var runB = runs.GetProperty("B").EnumerateArray().Count();
            Console.WriteLine($"      覆盖 {runA} + {runB} 组任务、{groupsChecked} 段正文、{samples} 段排版");
        });
    }
}
