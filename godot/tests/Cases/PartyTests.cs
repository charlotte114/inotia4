namespace Inotia4.Domain.Tests;

using static TestData;

internal static class PartyTests
{
    public static void Register(Harness run)
    {
        run.Case("狙击增加射程后，自然之精灵仍覆盖全队，天罗地网和乱射的作用范围不变", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new Exception("找不到 public/content"));
            var world = new PartyTestWorld();
            world.AddMember("hunter", new Vec2(160, 320));
            world.AddMember("ally", new Vec2(160, 328));

            foreach (var companion in new[] { false, true })
            foreach (var bonus in new[] { 0, 4 })
            {
                var port = new TestPartyPort(world) { RangeBonus = bonus };
                List<ResolvedSkillUnit> Cast(string skillId)
                {
                    var action = catalog.SkillForGrowth(skillId, companion).Action ?? throw new Exception($"缺少技能动作 {skillId}");
                    return CombatUnitExecution.ExecuteSkillUnits(new SkillExecution
                    {
                        CasterId = "hunter", Skill = new SkillPlayback(skillId, action, 1),
                        Cues = action.Events.OfType<UnitsEvent>().Single().Cues,
                    }, new SkillExecutionPort { Port = port });
                }

                var recipients = Cast("spirit-of-nature");
                foreach (var cue in new[] { 0, 1 })
                    run.Equal("player,hunter,ally",
                        string.Join(",", recipients.Where(hit => hit.CueIndex == cue).Select(hit => hit.TargetId)),
                        "远处队友应同时获得治疗和恢复加成");

                foreach (var (id, radius) in new[] { ("net-shackles", 9), ("rampage", 14) })
                {
                    world.AddEnemy("slime", new Vec2(160 + radius * 8 + 7, 320));
                    run.True(Cast(id).Any(hit => hit.TargetId == "slime"), $"{id} 范围内");
                    world.AddEnemy("slime", new Vec2(160 + (radius + 1) * 8, 320));
                    run.False(Cast(id).Any(hit => hit.TargetId == "slime"), $"{id} 范围外");
                }
            }
        });

        run.Case("存档：45 版保留所有佣兵格与成员，46 版保存待领经验、开格和引导", () =>
        {
            var root = FindContentRoot();
            if (root is null) return;
            var (hero, party) = ReadParty(root, "dark-knight");
            hero.Bag.Add("hero-emblem");
            var member = party.Recruit(hero.Bag.Entries.First(e => e.ItemId == "hero-emblem").Id, () => 0).Member;
            var state = party.CaptureState();
            state.Members[0].PendingExperience = 7;
            state.OpenRosterSlots |= 1 << 17;
            state.RosterSlots[17] = member.Id;
            state.RosterSlots[0] = null;
            var game = new SaveGame { Format = 45, Session = new SessionState { Party = state } };
            var current = SavedGameUpgrades.Upgrade(game);
            run.Equal(SaveGameStore.SaveFormat, current.Format);
            run.Equal(TutorialHint.All, current.Session.SeenHints);
            party.RestoreState(current.Session.Party ?? throw new Exception("旧档队伍丢失"));
            run.Equal(PartyRoster.AllRosterSlots, party.CaptureState().OpenRosterSlots);
            run.Equal(member.Id, party.Snapshot().RosterSlots[17]);
            run.Equal(0, party.Get(member.Id)?.PendingExperience);

            game.Format = SaveGameStore.SaveFormat;
            game.Session.SeenHints = TutorialHint.Talk;
            var json = System.Text.Json.JsonSerializer.Serialize(game, SaveGameStore.JsonOptions);
            var copy = System.Text.Json.JsonSerializer.Deserialize<SaveGame>(json, SaveGameStore.JsonOptions);
            run.Equal(TutorialHint.Talk, copy?.Session.SeenHints);
            party.RestoreState(copy?.Session.Party ?? throw new Exception("队伍丢失"));
            run.Equal(7, party.Get(member.Id)?.PendingExperience);
            run.Equal(state.OpenRosterSlots, party.CaptureState().OpenRosterSlots);
            state.OpenRosterSlots = PartyRoster.InitialRosterSlots;
            run.Throws(() => party.RestoreState(state), "佣兵名册的开放格无效");
        });

        run.Case("伙伴：招募掷骰、十八格名册、上阵两人与放逐", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");

            hero.Bag.Add("mercenary-emblem-assassin");
            var badge = hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-assassin");
            var first = party.Recruit(badge.Id, () => 0).Member;

            run.Equal("assassin", first.ClassId, "徽章限定职业");
            run.Equal(0, hero.Bag.Count("mercenary-emblem-assassin"), "徽章被收走");
            run.Equal("player", string.Join(",", party.ActiveIds), "招募不等于上阵");
            run.Equal(18, party.Snapshot().RosterSlots.Count, "十八格名册");

            party.DeployFirstAvailable(first.Id);
            run.Equal("player," + first.Id, string.Join(",", party.ActiveIds), "第一个上阵位");
            run.True(hero.Bag.EquipmentFor(first.Id).ContainsKey("main-hand"), "伙伴穿上职业初始武器");

            hero.Bag.Add("hero-emblem", 2);
            var second = party.Recruit(hero.Bag.Entries.First(entry => entry.ItemId == "hero-emblem").Id, () => 0).Member;
            run.True(second.Definition.Elite, "英雄徽章招到精英");
            party.DeployFirstAvailable(second.Id);

            var third = party.Recruit(hero.Bag.Entries.First(entry => entry.ItemId == "hero-emblem").Id, () => .2).Member;
            run.Equal(3, party.ActiveIds.Count, "上阵位只有两个");
            run.Equal(third.Id, party.Snapshot().Reserves[0], "第三个留在候补");

            party.Reserve(first.Id);
            party.DeployFirstAvailable(third.Id);
            run.Equal("player," + third.Id + "," + second.Id, string.Join(",", party.ActiveIds), "换人上阵");

            run.True(party.SwitchControl(second.Id), "切到第二位上阵伙伴");
            run.Throws(() => party.Dismiss(second.Id), "请先将佣兵移出队伍");
            party.Reserve(second.Id);
            party.Dismiss(second.Id);
            run.Equal("player", party.ControlledId, "放逐后操控权交回主角");
            run.Equal(0, hero.Bag.EquipmentFor(second.Id).Count, "放逐时装备一并销毁");
            run.True(party.Get(second.Id) is null, "名册里不再有这个人");
        });

        run.Case("伙伴：存活的上阵成员吃经验，复活卷轴回一成资源", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            hero.Bag.Add("mercenary-emblem-priest");
            var member = party.Recruit(hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-priest").Id, () => 0).Member;
            party.DeployFirstAvailable(member.Id);

            member.SetHealth(0);
            run.True(!party.SwitchControl(member.Id), "倒下的伙伴切不过去");

            var before = member.Player.Experience;
            party.AddExperience(25);
            run.Equal(before, member.Player.Experience, "倒下的伙伴不吃经验");

            hero.Bag.Add("resurrection-scroll");
            var scroll = hero.Bag.Entries.First(entry => entry.ItemId == "resurrection-scroll");
            run.Equal("revive", party.Revive(member.Id, scroll.Id).Kind);
            run.Equal((int)Math.Floor(member.Player.MaxHealth * .1), member.Player.Health, "普通卷轴回一成生命");
            run.Equal((int)Math.Floor(member.Player.MaxMana * .1), member.Player.Mana, "魔法同样回一成");
            run.Equal(0, hero.Bag.Count("resurrection-scroll"), "卷轴被消耗");

            party.AddExperience(25);
            run.True(member.Player.Experience > before, "复活之后照常吃经验");
        });

        run.Case("伙伴：剧情入队不挤掉已上阵的人，离队返回 true", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (_, party) = ReadParty(root, "dark-knight");
            var story = party.Catalog.Definitions.Values.First(definition => definition.SourceOrDefault == "story");

            var member = party.JoinStory(story.Id);
            run.True(ReferenceEquals(party.JoinStory(story.Id), member), "重复加入返回同一个人");
            run.True(party.ActiveIds.Contains(member.Id), "有空位就上阵");
            run.True(party.LeaveStory(story.Id), "剧情伙伴可以离队");
            run.True(party.Get(member.Id) is null);
        });

        run.Case("伙伴：开局第七人保留徽章，开放任意一格后招入该格", () =>
        {
            var root = FindContentRoot();
            if (root is null) return;
            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Party = party };
            hero.Bag.Add("hero-emblem", 7);
            CompanionMember Recruit() => party.Recruit(hero.Bag.Entries.First(e => e.ItemId == "hero-emblem").Id, () => 0).Member;
            for (var i = 0; i < 6; i++) Recruit();
            run.Throws(() => Recruit(), "佣兵名册已满");
            run.Equal(1, hero.Bag.Count("hero-emblem"));
            session.GainMoney(20000);
            session.UnlockMercenarySlot(11);
            run.Equal(Recruit().Id, party.Snapshot().RosterSlots[11]);
        });

        run.Case("伙伴：名册满员时拒绝招募且不吞徽章，放逐后补进原格", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Party = party };
            session.GainMoney(19999);
            run.True(party.IsSlotOpen(5) && !party.IsSlotOpen(6));
            run.Throws(() => session.UnlockMercenarySlot(6), "金币不足");
            run.Equal(19999, session.Money);
            session.GainMoney(1);
            session.UnlockMercenarySlot(17);
            run.Equal(0, session.Money);
            run.True(party.IsSlotOpen(17) && !party.IsSlotOpen(6));
            session.GainMoney(PartyRoster.UnlockCost * 11);
            run.Throws(() => session.UnlockMercenarySlot(17), "该格已经开放");
            for (var i = 6; i < 17; i++) session.UnlockMercenarySlot(i);
            run.Equal(0, session.Money);
            var members = new List<CompanionMember>();
            for (var index = 0; index < PartyRoster.MercenarySlotCount; index += 1)
            {
                hero.Bag.Add("mercenary-emblem-black-knight");
                var badge = hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight");
                members.Add(party.Recruit(badge.Id, () => 0).Member);
            }

            var slots = party.Snapshot().RosterSlots;
            run.Equal(PartyRoster.MercenarySlotCount, slots.Count, "十八格全开");
            for (var index = 0; index < members.Count; index += 1)
                run.Equal(members[index].Id, slots[index], "按入队次序占格");

            hero.Bag.Add("mercenary-emblem-black-knight");
            var extra = hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight");
            run.Throws(() => party.Recruit(extra.Id, () => 0), "佣兵名册已满");
            run.Equal(1, hero.Bag.Count("mercenary-emblem-black-knight"), "被拒时徽章还在");

            party.Dismiss(members[4].Id);
            var replacement = party.Recruit(extra.Id, () => 0).Member;
            run.Equal(replacement.Id, party.Snapshot().RosterSlots[4], "补进空出来的那一格");
        });

        run.Case("佣兵招募：六职业在 1–105 级都用表内骰面，升级补正不提前加进招募骰", () =>
        {
            var root = FindContentRoot() ?? throw new InvalidOperationException("找不到 public/content");
            var rules = ReadParty(root, "dark-knight").Item2.Catalog.Generation;
            var maxLevel = ReadStats(root).MaxLevel;
            foreach (var (classId, dice) in rules.StatDice)
            foreach (var quality in new[] { 0, 1, 2 })
            {
                var rows = quality < 2 ? dice.Ordinary : dice.Rare;
                for (var level = 1; level <= maxLevel; level++)
                {
                    var member = CompanionProgression.Generate(rules, classId, quality, [], level, () => .999999);
                    run.Equal(level, member.Level);
                    for (var i = 0; i < rows.Length; i++)
                    {
                        var stat = PrimaryStats.All[i];
                        run.Equal(rows[i].Sides * rows[i].Count, member.BaseAttributes.Get(stat),
                            $"{classId} 品质 {quality} 在 {level} 级的 {stat} 骰面上限");
                    }
                }
            }
        });

        run.Case("佣兵成长：普通与稀有分段补正，逐级、跳级和重读结果相同", () =>
        {
            var root = FindContentRoot();
            if (root is null) return;
            var stats = ReadStats(root);
            foreach (var emblem in new[] { "mercenary-emblem-black-knight", "hero-emblem" })
            {
                var (hero, party) = ReadParty(root, "dark-knight");
                hero.Bag.Add(emblem, 2);
                CompanionMember Recruit() => party.Recruit(hero.Bag.Entries.First(e => e.ItemId == emblem).Id, () => 0).Member;
                var step = Recruit();
                var jump = Recruit();
                var growth = party.Catalog.Growth[step.ClassId];
                var initial = step.Panel.Attributes.Strength;
                var bonus = emblem == "hero-emblem" ? 9 : 6;
                foreach (var level in new[] { 26, 51, 76, 101 })
                {
                    var amount = 0;
                    while (step.Level < level)
                    {
                        var needed = stats.ExperienceToNext(step.Level) ?? throw new Exception("缺升级门槛");
                        step.AddExperience(needed);
                        amount += needed;
                    }
                    jump.AddExperience(amount);
                    var expected = initial + growth[level - 1].Strength - growth[0].Strength + bonus * ((level - 1) / 25);
                    run.Equal(expected, step.Panel.Attributes.Strength);
                    run.Equal(expected, jump.Panel.Attributes.Strength);
                }
                var saved = party.CaptureState();
                party.RestoreState(saved);
                run.Equal(step.Panel.Attributes.Strength, party.Get(step.Id)?.Panel.Attributes.Strength);
                run.Equal(12, party.Catalog.Generation.StatDice["warlock"].Ordinary[3].Count);
                run.Equal(12, party.Catalog.Generation.StatDice["ranger"].Ordinary[1].Count);
            }
        });

        run.Case("伙伴：招募按原生品质权重与属性骰掷数值，技能等级按角色等级成长", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");

            CompanionMember Recruit(string emblem, double roll)
            {
                hero.Bag.Add(emblem);
                var badge = hero.Bag.Entries.First(entry => entry.ItemId == emblem);
                return party.Recruit(badge.Id, () => roll).Member;
            }

            var common = Recruit("mercenary-emblem-black-knight", 0);
            var trained = Recruit("mercenary-emblem-black-knight", .99);
            var rare = Recruit("hero-emblem", 0);

            run.Equal(0, common.Definition.Quality ?? 0, "普通徽章招普通品质");
            run.Equal(1, trained.Definition.Quality ?? 0, "高随机值招到训练品质");
            run.Equal(2, rare.Definition.Quality ?? 0, "英雄徽章招到稀有品质");

            run.Equal(10, common.Generated.BaseAttributes.Strength, "五维来自属性骰，不是职业基础值");
            run.True(common.Generated.BaseAttributes.Strength != 13, "与职业基础五维不同");
            run.Equal(1, common.Snapshot().SkillLevels["dark-strike"], "第一个技能天生 1 级");
            run.Equal(0, common.Snapshot().SkillLevels.GetValueOrDefault("firestorm"), "没抽到的技能 0 级");
            run.True(common.Generated.SkillCaps.Count < 15, "只抽到一部分技能");
            run.Equal(2, rare.Generated.GroupSkills.Count, "稀有品质抽两条佣兵团技能");

            var skillId = "dark-strike";
            var thresholds = party.Catalog.Generation.Training[skillId].RequiredLevels;
            var cap = common.Generated.SkillCaps[skillId];

            common.Skills.UpdateLevel(thresholds[1] - 1);
            run.Equal(1, common.Skills.SkillLevels()[skillId], "没到第二个门槛还是 1 级");
            common.Skills.UpdateLevel(thresholds[1]);
            run.Equal(2, common.Skills.SkillLevels()[skillId], "过门槛升一级");
            common.Skills.UpdateLevel(105);
            run.Equal(cap, common.Skills.SkillLevels()[skillId], "封顶在掷出的上限");

            // 伙伴技能不能手改：写入只能等于成长算出来的那一份。
            var battle = ReadSkills(root);
            var draft = common.Skills.Draft(battle, common.ClassId);
            draft.Levels["firestorm"] = 9;
            run.Throws(() => common.Skills.Save(battle, common.ClassId, draft), "佣兵技能随角色等级成长");
        });

        run.Case("伙伴：招募池只收显式标了品质的定义", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");

            var survivors = party.Catalog.Definitions
                .Where(pair => pair.Value.ClassId != "dark-knight")
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            survivors["no-quality"] = new CompanionDefinition
            {
                Id = "no-quality", Name = "无名佣兵", Actor = "mercenary-black-knight",
                ClassId = "dark-knight", Source = "mercenary",
            };
            party.Catalog.Definitions.Clear();
            foreach (var pair in survivors) party.Catalog.Definitions[pair.Key] = pair.Value;

            hero.Bag.Add("mercenary-emblem-black-knight");
            var badge = hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight");
            run.Throws(() => party.Recruit(badge.Id, () => 0), "招募角色数据缺失");
        });

        run.Case("伙伴：候补也提供佣兵团技能，重复不叠加，全部放逐后失效", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");

            CompanionMember Recruit()
            {
                hero.Bag.Add("mercenary-emblem-black-knight");
                var badge = hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight");
                return party.Recruit(badge.Id, () => 0).Member;
            }

            var first = Recruit();
            var second = Recruit();
            run.Equal(100, party.GroupModifiers().GetValueOrDefault("low-health-resistance"), "黑暗骑士的佣兵团技能");

            party.AddExperience(25);
            run.Equal(0, first.Player.Experience, "候补先记在格子里");
            run.Equal(25, second.PendingExperience);
            party.CollectReserveExperience();
            run.Equal(12, first.Player.Experience);
            run.Equal(12, second.Player.Experience);

            party.Dismiss(first.Id);
            run.Equal(100, party.GroupModifiers().GetValueOrDefault("low-health-resistance"), "还有一个就还在");
            party.Dismiss(second.Id);
            run.True(!party.GroupModifiers().ContainsKey("low-health-resistance"), "全部放逐后失效");
        });

        run.Case("经验：同级蝙蝠、固定任务、击杀增幅、队友追级与候补读档结算", () =>
        {
            var root = FindContentRoot();
            if (root is null) return;
            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Hero = hero, Party = party };
            party.AddExperience(1060);
            run.Equal(530, hero.Player.Experience);
            hero.Bag.Add("mercenary-emblem-black-knight", 2);
            CompanionMember Recruit() => party.Recruit(hero.Bag.Entries
                .First(e => e.ItemId == "mercenary-emblem-black-knight").Id, () => 0).Member;
            var active = Recruit();
            var reserve = Recruit();
            party.DeployFirstAvailable(active.Id);
            var campaign = JsonSerializer.Deserialize<CampaignContent>(
                File.ReadAllText(Path.Combine(root, "content", "campaign.json")));
            var journal = new QuestJournal(campaign) { Session = session, Bag = hero.Bag };
            session.Journal = journal;
            run.True(journal.Accept("grafton-mission", "script"));
            journal.Apply(QuestCommand.EmitFact(new QuestFact
            {
                Kind = "defeat", Target = "enemy-earl-grafton-1", Quantity = 1,
                Occurrence = new QuestFactOrigin("combat", 1),
            }));
            var settlement = journal.Settle("grafton-mission");
            run.Equal(745, settlement?.Reward.Experience);
            run.Equal(745, journal.RewardReceiptFor("grafton-mission")?.Experience, "弹窗展示入账数");
            run.Equal(1, hero.Bag.Count("supreme-elixir"));
            run.Equal(1275, hero.Player.Experience);
            run.Equal(745, active.Player.Experience);
            party.AddExperience(31, 100);
            run.Equal(776, active.Player.Experience);
            hero.AddExperience(12802);
            party.AddExperience(101);
            run.Equal(831, active.Player.Experience, "低级伙伴先乘 110% 再减半");
            party.AddFixedExperience(101);
            run.Equal(881, active.Player.Experience);
            var saved = party.CaptureState();
            party.RestoreState(saved);
            party.CollectReserveExperience();
            party.CollectReserveExperience();
            run.Equal(877, party.Get(reserve.Id)?.Player.Experience, "待领的 1754 点只减半一次");
            run.Equal(0, party.Get(reserve.Id)?.PendingExperience);
            var partner = party.Get(active.Id) ?? throw new Exception("伙伴未恢复");
            partner.AddExperience(int.MaxValue, hero.Level);
            run.Equal(hero.Level, partner.Level, "伙伴不得超过主角等级");
            partner.AddExperience(1);
            var before = partner.Player.Experience;
            party.AddFixedExperience(200);
            run.Equal(before, partner.Player.Experience, "高于主角不参与结算");
        });

        run.Case("伙伴：上阵位不隐式替换，倒下时环形换人，全灭才返回 true", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");

            CompanionMember Recruit()
            {
                hero.Bag.Add("mercenary-emblem-black-knight");
                var badge = hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight");
                return party.Recruit(badge.Id, () => 0).Member;
            }

            var first = Recruit();
            var second = Recruit();
            var third = Recruit();
            party.DeployFirstAvailable(first.Id);
            party.DeployFirstAvailable(second.Id);

            run.Throws(() => party.DeployFirstAvailable(third.Id), "上阵位置已满");
            run.Throws(() => party.Deploy(third.Id, 1), "上阵位置已占用");

            party.SwitchControl(first.Id);
            first.SetHealth(0);
            run.True(!party.OnDefeat(first.Id), "还有活着的人");
            run.Equal(second.Id, party.ControlledId, "操控权交给下一个活着的上阵位");

            run.Throws(() => party.Reserve(first.Id), "阵亡队员无法移出队伍");
            second.SetHealth(0);
            party.OnDefeat(second.Id);
            run.Equal("player", party.ControlledId, "回到主角");
            run.Equal("player", string.Join(",", party.Snapshot().Living), "只剩主角活着");

            hero.SetHealth(0);
            run.True(party.OnDefeat("player"), "全灭");
            run.Equal(0, party.Snapshot().Living.Count);
        });

        run.Case("伙伴：主角倒下后鑫迪接手，最后一名上阵伙伴倒下才全灭", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            var shin = party.JoinStory("mercenary-shin");
            hero.Bag.Add("mercenary-emblem-assassin");
            var badge = hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-assassin");
            var reserve = party.Recruit(badge.Id, () => 0).Member;

            hero.SetHealth(0);
            run.True(!party.IsWipedOut, "死亡动画结束前也不能提前判负");
            run.True(!party.OnDefeat("player"));
            run.Equal(shin.Id, party.ControlledId);
            shin.SetHealth(0);
            run.True(reserve.Alive && party.IsWipedOut, "候补活着仍算全灭");
            run.True(party.OnDefeat(shin.Id));
        });

        run.Case("伙伴：复活圣文要全队阵亡，改良卷轴回满", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            hero.Bag.Add("mercenary-emblem-black-knight");
            var member = party.Recruit(hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight").Id, () => 0).Member;
            party.DeployFirstAvailable(member.Id);

            hero.Bag.Add("resurrection-prayer");
            var prayer = hero.Bag.Entries.First(entry => entry.ItemId == "resurrection-prayer");

            member.SetHealth(0);
            run.Throws(() => party.Revive(member.Id, prayer.Id), "复活圣文只能在全队阵亡时使用");
            run.Equal(1, hero.Bag.Count("resurrection-prayer"), "被拒时不消耗");

            hero.SetHealth(0);
            party.Revive("player", prayer.Id);
            run.Equal(hero.Player.MaxHealth, hero.Player.Health, "圣文回满主角生命");
            run.Equal(member.Player.MaxHealth, member.Player.Health, "圣文回满伙伴生命");
            run.Equal(member.Player.MaxMana, member.Player.Mana, "魔法同样回满");
            run.Equal(0, hero.Bag.Count("resurrection-prayer"), "圣文被消耗");
            run.Throws(() => party.Revive("player", prayer.Id), "复活道具不可用");

            member.SetHealth(0);
            hero.Bag.Add("improved-resurrection-scroll");
            party.Revive(member.Id, hero.Bag.Entries.First(entry => entry.ItemId == "improved-resurrection-scroll").Id);
            run.Equal(member.Player.MaxHealth, member.Player.Health, "改良卷轴回满生命");
            run.Equal(member.Player.MaxMana, member.Player.Mana, "改良卷轴回满魔法");
        });

        run.Case("伙伴：复活目标优先选倒下的人，不会落在活着的当前控制者身上", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            hero.Bag.Add("mercenary-emblem-black-knight");
            var member = party.Recruit(hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight").Id, () => 0).Member;
            party.DeployFirstAvailable(member.Id);

            // 全员都活着：回退到首选（由 Revive 自己决定拒绝），不擅自挑人。
            run.Equal("player", party.ReviveTarget("player"));
            run.Equal(member.Id, party.ReviveTarget(member.Id));

            // 主角倒下、佣兵活着——剧情战败北的典型现场。控制者虽是活着的佣兵，
            // 复活目标必须落在倒下的主角身上，否则卷轴总被「请选择已倒下的上阵队员」挡回。
            hero.SetHealth(0);
            run.Equal("player", party.ReviveTarget(member.Id), "控制者是活着的佣兵时也要救倒下的主角");
            run.Equal("player", party.ReviveTarget("player"));

            // 两人都倒下：优先玩家选中的那个，没选中则取第一个倒下的。
            member.SetHealth(0);
            run.Equal(member.Id, party.ReviveTarget(member.Id), "两人都倒下时尊重选中的队员");
            run.Equal("player", party.ReviveTarget("player"));

            // 卷轴作用在选出的目标上确实生效：主角活着、只有佣兵倒下时，目标就是佣兵。
            hero.SetHealth(hero.Player.MaxHealth);
            hero.Bag.Add("resurrection-scroll");
            var scroll = hero.Bag.Entries.First(entry => entry.ItemId == "resurrection-scroll");
            var target = party.ReviveTarget("player");
            run.Equal(member.Id, target, "只有佣兵倒下时目标就是佣兵，不是活着的主角");
            party.Revive(target, scroll.Id);
            run.True(party.Alive(member.Id), "卷轴救活了选中的倒下队员");
        });

        run.Case("伙伴：存档往返保留战斗上限与反击档位，不重复发放资源", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            hero.Bag.Add("mercenary-emblem-black-knight");
            var member = party.Recruit(hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight").Id, () => 0).Member;

            var maxHealth = member.Player.MaxHealth + 500;
            member.SetCombatResourceLimits(maxHealth, 400);
            member.SetHealth(maxHealth - 20);

            var state = party.CaptureState();
            party.RestoreState(state);
            var restored = party.Get(member.Id)!;
            restored.SetCombatResourceLimits(maxHealth, 400);
            run.Equal(maxHealth - 20, restored.Player.Health, "战斗上限不会被重复加上");
            run.Equal(maxHealth, restored.Player.MaxHealth);

            run.Equal(2, party.Counterattack("player"), "主角默认反击启用");
            run.Equal(2, party.Counterattack(member.Id), "伙伴默认反击启用");
            party.SetCounterattack("player", 1);
            party.SetCounterattack(member.Id, 0);
            run.Throws(() => party.SetCounterattack(member.Id, 3), "反击档位需要是 0–2");

            var again = party.CaptureState();
            party.RestoreState(again);
            run.Equal(1, party.Counterattack("player"), "主角档位跨存档保留");
            run.Equal(0, party.Counterattack(member.Id), "伙伴档位跨存档保留");
            run.Equal(0, party.Counterattack("missing"), "不存在的成员是 0");
        });

        run.Case("伙伴：资源投影只动自己那一项，上限归零时生命跟着归零", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            hero.Bag.Add("mercenary-emblem-black-knight");
            var member = party.Recruit(hero.Bag.Entries.First(entry => entry.ItemId == "mercenary-emblem-black-knight").Id, () => 0).Member;
            var baseline = member.Player;

            member.SetHealth(baseline.MaxHealth - 100);
            member.SpendMana(-40);
            member.SetCombatResourceLimits(baseline.MaxHealth + 300, baseline.MaxMana);
            run.Equal(baseline.MaxHealth - 100, member.Player.Health, "提高上限不回血");
            run.Equal(baseline.MaxMana + 40, member.Player.Mana);

            member.SetHealth(baseline.MaxHealth + 300);
            member.SetCombatResourceLimits(baseline.MaxHealth, baseline.MaxMana);
            run.Equal(baseline.MaxHealth + 300, member.Player.Health, "降低上限不立刻夹取");

            member.SetMana(20);
            run.Equal(baseline.MaxHealth + 300, member.Player.Health, "改魔法不动生命");
            member.SpendMana(-300);
            member.SetCombatResourceCapacity("maxHealth", baseline.MaxHealth);
            run.Equal(baseline.MaxHealth, member.Player.Health, "单项改上限才夹取");
            run.Equal(320, member.Player.Mana);

            member.SetCombatResourceCapacity("maxMana", baseline.MaxMana);
            run.Equal(baseline.MaxMana, member.Player.Mana);
            member.SetCombatResourceCapacity("maxHealth", 0);
            run.Equal(0, member.Player.MaxHealth);
            run.Equal(0, member.Player.Health);
            member.SetCombatResourceLimits(baseline.MaxHealth, baseline.MaxMana);
            run.Equal(0, member.Player.Health, "恢复上限不复活");
            member.SetHealth(25);
            run.Equal(25, member.Player.Health);
        });

        run.Case("伙伴：非法随机源不会动背包与名册", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            hero.Bag.Add("hero-emblem");
            var badge = hero.Bag.Entries.First(entry => entry.ItemId == "hero-emblem");

            run.Throws(() => party.Recruit(badge.Id, () => 1), "招募随机值无效");
            run.Equal(1, hero.Bag.Count("hero-emblem"), "徽章还在");
            run.Equal(0, party.Snapshot().Members.Count, "名册没变");
        });
    }
}
