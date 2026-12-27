namespace Inotia4.Domain.Tests;

using static TestData;

internal static class AttacksTests
{
    public static void Register(Harness run)
    {
        run.Case("近战普攻按三段循环人物与刀光，双手武器第三击晚一帧，取消后从首击开始", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("连击回归需要 public/content");
            var wardrobe = JsonSerializer.Deserialize<WardrobeCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "wardrobe.json")), SkillActionJson.Options)
                ?? throw new InvalidDataException("换装目录缺失");
            var battle = ReadBattle(root);
            run.Equal(25, wardrobe.AttackFollowUps.Count);
            run.False(wardrobe.AttackFollowUps.ContainsKey("bow:empty"));
            foreach (var (stance, firstPose, swing, hitFrame) in new[]
                     {
                         ("longsword:shield", 3992, "sword-swing", 4),
                         ("dagger:dagger", 4055, "dagger-swing", 2),
                         ("two-handed:empty", 4073, "heavy-swing", 4),
                     })
            {
                var moves = wardrobe.Stances[stance];
                var actor = new ActorDefinition
                {
                    Clips = moves.ToDictionary(pair => pair.Key,
                        pair => new ActorClip { Frames = wardrobe.Poses[pair.Value].Frames.Count }),
                };
                ResolvedBasicAttack Resolve(BasicAttackDefinition attack, Dictionary<string, string> clips,
                    IReadOnlyList<ResolvedBasicAttack>? next = null) =>
                    BasicAttackRules.Resolve(new Dictionary<string, BasicAttackDefinition> { [stance] = attack },
                        actor, new BasicAttackBinding { ProfileId = stance, Clips = clips }, followUps: next);
                var normal = Resolve(wardrobe.Attacks[stance],
                    BasicAttackRules.Facings.ToDictionary(face => face, face => $"attack-{face}"),
                    wardrobe.AttackFollowUps[stance].Select(step => Resolve(step, step.Clips)).ToArray());
                var port = new TestCombatPort
                {
                    Target = new Combatant("player", "player", new Vec2(16, 0), new CollisionBox()),
                };
                var controller = new CombatController("caster", normal, port);
                var firstSequence = true;
                foreach (var step in new[] { 1, 2, 3, 1, 2, 1 })
                {
                    run.Equal("started", controller.RequestTarget("player"));
                    var current = port.PlayedAttack ?? throw new InvalidOperationException("未出手");
                    run.Equal($"pose-{firstPose + (step - 1) * 3}-south-ticks-0", moves[current.Clips["south"]]);
                    run.Equal("east", port.PlayedFacing);
                    var effect = step == 1 ? swing : $"{swing}-{step}";
                    run.Equal(effect, current.Definition.Swings.Single());
                    run.True(battle.EffectClip(effect, "east")?.MirrorX == true);
                    run.True(battle.EffectClip(effect, "west")?.MirrorX == false);
                    var strike = hitFrame + (stance == "two-handed:empty" && step == 3 ? 1 : 0);
                    run.Equal(strike, current.StrikeFrame);
                    run.Equal(strike - (hitFrame == 2 ? 0 : 1), current.SwingFrame);
                    port.PendingFrame?.Invoke(strike - 1);
                    run.Equal(0, port.Contacts.Count);
                    port.PendingFrame?.Invoke(strike);
                    run.Equal(1, port.Contacts.Count);
                    port.Contacts.Clear();
                    port.PendingComplete?.Invoke();
                    if (step == 2 && !firstSequence) controller.Cancel();
                    if (step == 3) firstSequence = false;
                }
            }
        });

        run.Case("普攻序列：周期短于素材就截取，长于素材就压末帧", () =>
        {
            run.Equal("0,1,2", string.Join(",", BasicAttackRules.AttackSequence(5, 3)));
            run.Equal("0,1,2,2,2", string.Join(",", BasicAttackRules.AttackSequence(3, 5)));
            run.Throws(() => BasicAttackRules.AttackSequence(0, 3), "普攻源动画帧数无效");
            run.Throws(() => BasicAttackRules.AttackSequence(3, 0), "普攻周期帧数无效");
        });

        run.Case("待机帧：素材范围内照常画动作，超出后按待机取模", () =>
        {
            run.True(BasicAttackRules.IdlePoseFrame(3, 8, 14) is null, "还在素材范围内");
            run.Equal(1, BasicAttackRules.IdlePoseFrame(8, 8, 7), "8 % 7 = 1");
            run.True(BasicAttackRules.IdlePoseFrame(3, 8, 0) is null, "没有待机片段就不接管");
        });

        run.Case("出手帧：单击按 strikeFrame，双击按 strikes 各自取", () =>
        {
            var single = FakeAttack(4);
            run.True(BasicAttackRules.Events(single, 3).Swing is false && BasicAttackRules.Events(single, 3).Strike is false);
            run.Equal(1, BasicAttackRules.StrikesAtFrame(single, 4).Count, "命中帧只派发一次");
            run.Equal("main-hand", BasicAttackRules.StrikesAtFrame(single, 4)[0]);

            var dual = FakeAttack(4, [
                new BasicAttackStrike { Frame = 2, Hand = "main-hand" },
                new BasicAttackStrike { Frame = 7, Hand = "offhand" },
            ]);
            run.Equal("main-hand", BasicAttackRules.StrikesAtFrame(dual, 2)[0]);
            run.Equal("offhand", BasicAttackRules.StrikesAtFrame(dual, 7)[0]);
            run.Equal(0, BasicAttackRules.StrikesAtFrame(dual, 4).Count, "配置了 strikes 时 strikeFrame 不再派发");
        });

        run.Case("普攻解析：真实职业按绑定取规则与四向序列", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("没找到 public/content，跳过普攻解析用例");
                return;
            }

            var battle = ReadBattle(root);
            run.True(battle.BasicAttacks.Count >= 90, $"普攻规则 {battle.BasicAttacks.Count} 份");
            run.True(battle.Classes.Length >= 6, $"职业 {battle.Classes.Length} 个");

            var knight = battle.Classes.First(@class => @class.Id == "dark-knight");
            var attack = BasicAttackRules.Resolve(battle.BasicAttacks, knight.Actor, knight.BasicAttack);
            run.Equal("longsword-slash", knight.BasicAttack!.ProfileId);
            run.Equal(10, attack.EffectiveCycleFrames, "长剑周期 10 帧");
            run.Equal(600, attack.DurationMs, "10 × 60 毫秒");
            run.Equal(4, attack.StrikeFrame, "长剑第 4 帧命中");
            run.Equal(4, attack.ApproachDistanceUnits);
            run.Equal("attack-south", attack.Clips["south"]);
            run.Equal(10, attack.Sequence["south"].Length, "攻击素材只有 8 帧，序列要补满 10 个逻辑帧");
            run.Equal(7, attack.Sequence["south"][8], "超出素材的部分重复引用末帧");

            var failures = battle.Enemies
                .Where(enemy => enemy.BasicAttack is not null &&
                                (enemy.BasicAttack.ProfileId is not { Length: > 0 } ||
                                 !battle.BasicAttacks.ContainsKey(enemy.BasicAttack.ProfileId)))
                .Select(enemy => enemy.Id).ToArray();
            run.Equal(0, failures.Length, $"普攻规则缺失的敌人：{string.Join(",", failures)}");
        });

        run.Case("魔力宝石掉落与派发收尾：阈值、方向回退、破隐次序", () =>
        {
            var pickup = new ManaPickupDefinition
            {
                PercentOfCollectorMaxMana = 20,
                HitDrop = new ManaHitDropDefinition
                {
                    RollMaximum = 999,
                    SkillThreshold = 10,
                    WeaponThresholds = new Dictionary<string, int> { ["longsword"] = 70 },
                    JitterPx = 0,
                    Directions =
                    [
                        new ManaDropDirection { Name = "a", X = 10, Y = 0, Clip = new EffectClip { Frames = 9, FrameRate = 16.66f } },
                        new ManaDropDirection { Name = "b", X = -10, Y = 0, Clip = new EffectClip { Frames = 9, FrameRate = 16.66f } },
                    ],
                },
            };

            static ManaLanding? Roll(ManaPickupDefinition pickup, double[] dice, Func<Vec2, bool> reachable) =>
                ManaGems.RollManaGem(pickup, 13, "skill", null, new Vec2(100, 100), reachable, new Dice(dice).Next);

            var landed = Roll(pickup, [0.0], _ => true);
            run.True(landed is not null, "过阈值线就掉落");
            run.Equal(110, landed!.X, "按方向 a 的偏移落在 (110,100)");

            // 第一个方向不可达 → 回退到第二个方向。
            run.Equal(90, Roll(pickup, [0.0], point => point.X < 100)!.X, "回退到方向 b");
            // 全部不可达时仍然返回最后一次尝试的落点：宝石会落地，只是捡不到。
            run.Equal(90, Roll(pickup, [0.0], _ => false)!.X, "全部不可达也留下落点");

            run.True(Roll(pickup, [0.999], _ => true) is null, "越过阈值线不掉");
            run.True(ManaGems.RollManaGem(pickup, 0, "skill", null, new Vec2(100, 100), _ => true,
                new Dice([0.0]).Next) is null, "零伤害不掉");
            run.True(ManaGems.RollManaGem(pickup, 13, "weapon", "bow", new Vec2(100, 100), _ => true,
                new Dice([0.0]).Next) is null, "没有阈值不掉");

            var members = new List<ManaTestMember>
            {
                new("player", 100, 10, 200),
                new("ally", 50, 50, 100),
                new("dead", 0, 0, 100),
            };
            var recovery = ManaGems.RecoverManaPickup(pickup, [.. members.Cast<ManaMember>()], "player");
            run.True(recovery is not null, "有活着的收集者就能收");
            run.Equal(40, recovery!.Amount, "按收集者上限的 20% 算");
            // 两名活人都没满，所以都算「真正回了蓝」；倒下的人跳过。
            run.Equal("player,ally", string.Join(",", recovery.Restored), "只回没满的活人");
            run.Equal("player,ally", string.Join(",", recovery.Effects), "特效给所有被结算到的活人");
            run.Equal(50, members[0].Mana, "主角回到 10+40");
            run.Equal(90, members[1].Mana, "盟友按自己上限夹取");
            run.True(ManaGems.RecoverManaPickup(pickup, [members[2]], "dead") is null, "收集者倒下就收不了");

            var log = new List<string>();
            ActionDispatch.Run(true, new ActionDispatchProbe(log));
            run.Equal("is-stealthed,work,remove-stealth,after-break,sound", string.Join(",", log), "破隐次序");
            log.Clear();
            ActionDispatch.Run(false, new ActionDispatchProbe(log, stealthed: false));
            run.Equal("work,sound", string.Join(",", log), "不破隐就只跑主体与音效");
        });

        run.Case("暗击按职业计算普攻基数，黑魔导和祭司使用魔攻，其余使用物攻", () =>
        {
            foreach (var (id, expected) in new[]
                     {
                         ("warlock", 90), ("priest", 90), ("dark-knight", 66),
                         ("assassin", 66), ("warrior", 66), ("ranger", 66),
                     })
            {
                var damage = DamageFormula.NormalDamageForClass(20, 100, 0, 25, 200, id);
                var log = new List<string>();
                new AttackProcExecutor().Execute(damage, new AttackProcTestPort(() => 0, log, SplashCount: 1));
                run.True(log.Contains($"damage:{expected}"), id);
            }
        });

        run.Case("攻击附率执行器：六阶段按序掷骰、火附溅射决定下一段、重入被拒", () =>
        {
            var log = new List<string>();
            var executor = new AttackProcExecutor();

            Dice dice = new(Enumerable.Repeat(0.0, 8).ToArray());
            var result = executor.Execute(1000, new AttackProcTestPort(dice.Next, log, SplashCount: 1));
            run.Equal(AttackProcExecutor.AttackProcStatus.Completed, result.Status);
            run.Equal(6, result.StagesExecuted, "六段全部执行");
            run.True(log.Contains("damage:700"), "风击伤害 700‰");
            run.True(log.Contains("buff:attack-stun"), "风击带眩晕");
            run.Equal(1, log.Count(entry => entry == "splash:500"), "火附走溅射");
            run.True(log.Contains("buff:attack-slow"), "冰击带减速");
            run.True(log.Contains("buff:divine-defense-break"), "圣击带破防");
            run.True(log.Contains("buff:darkness-strike-impact"), "暗击带重击");
            run.True(log.Contains("buff:poisoned"), "毒击带中毒");

            log.Clear();
            var retryDice = new Dice(0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0);
            var retry = executor.Execute(1000, new AttackProcTestPort(retryDice.Next, log, SplashCount: 0));
            run.Equal(AttackProcExecutor.AttackProcStatus.Completed, retry.Status);
            run.Equal(7, retry.StagesExecuted, "风击 + 两次火附 + 跳过的一次 + 其余三段");
            run.Equal(1, log.Count(entry => entry == "splash:500"), "只有第一次火附走了溅射");
            run.True(log.Contains("buff:attack-stun"), "风击在第一段");
            run.True(log.Contains("buff:poisoned"), "毒击在最后一段");

            log.Clear();
            var zero = executor.Execute(1000, new AttackProcTestPort(() => 0.0, log, ZeroChances: true));
            run.Equal(6, zero.StagesExecuted, "零概率仍走完六段");
            run.Equal(0, log.Count, "零概率不结算");

            var busy = executor.Execute(1000, new AttackProcTestPort(() =>
            {
                var nested = executor.Execute(1000, new AttackProcTestPort(() => 0.0, log, ZeroChances: true));
                run.Equal(AttackProcExecutor.AttackProcStatus.Reentrant, nested.Status, "执行中再入被拒");
                return 0.0;
            }, log, ZeroChances: true), budget: 0);
            run.Equal(AttackProcExecutor.AttackProcStatus.BudgetExhausted, busy.Status);
        });

        run.Case("魔焰装甲：反射基数、溅射掷骰与目标剔除", () =>
        {
            run.Equal(120, MoltenArmor.ReflectionDamage(new MoltenArmor.DefenseSource("monster", PhysicalAttack: 120, 0, 0), 1000));
            run.Equal(180, MoltenArmor.ReflectionDamage(
                new MoltenArmor.DefenseSource("character", 0, Defense: 150, DefenseRate: 200), 1000));
            run.Equal(60, MoltenArmor.ReflectionDamage(
                new MoltenArmor.DefenseSource("monster", PhysicalAttack: 120, 0, 0), 500), "千分率按比例");
            run.Equal(0, MoltenArmor.ReflectionDamage(
                new MoltenArmor.DefenseSource("monster", PhysicalAttack: 120, 0, 0), -50), "负千分率按 0 算");

            run.Equal(60, MoltenArmor.RollSplash(120, 1000, () => 0.0), "阈值拉满必中，溅射取一半");
            run.Equal(null, MoltenArmor.RollSplash(120, 100, () => 0.999), "骰 1000 不小于阈值 100 时未中");
            run.Equal(0, MoltenArmor.RollSplash(0, 1000, () => 0.0), "零伤害也可能成功溅出 0 点");

            var source = new Combatant("defender", "enemy", new Vec2(100, 100), new CollisionBox());
            var attacker = new Combatant("attacker", "player", new Vec2(132, 100), new CollisionBox());
            var bystander = new Combatant("bystander", "player", new Vec2(116, 100), new CollisionBox());
            var targets = MoltenArmor.SplashTargets(source, new Vec2(116, 100), [attacker, bystander], "attacker");
            run.Equal(1, targets.Count);
            run.Equal("bystander", targets[0].Id, "原攻击者被剔除");
        });

        run.Case("扰乱按受击者自己的等级及主角或伙伴的触发率判定", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new DirectoryNotFoundException("找不到 public/content"));
            var skills = new SkillLoadout();
            bool Trigger(bool companion, int roll) =>
                Disturbance.Triggers(catalog, "ranger", skills, companion, () => (roll - 0.5) / 999);

            run.False(Trigger(false, 1));
            run.False(Trigger(true, 1));
            skills.Levels["disturbance"] = 1;
            run.True(Trigger(false, 139));
            run.False(Trigger(false, 140));
            run.True(Trigger(true, 109));
            run.False(Trigger(true, 110));
            skills.Levels["disturbance"] = 2;
            run.True(Trigger(true, 169));
            run.False(Trigger(true, 170));
        });

        run.Case("扰乱候选：格距门槛、召唤物优先、有效防御严格更高", () =>
        {
            DisturbanceActor Actor(string id, Vec2 position, bool sameCamp, bool ownSummon, int defense) =>
                new(position, new CollisionBox(), id, sameCamp, ownSummon, defense);

            var self = Actor("self", new Vec2(0, 0), true, false, 100);

            var enemy = Actor("enemy", new Vec2(8, 0), false, false, 500);
            var far = Actor("far", new Vec2(600, 0), true, false, 500);
            var weaker = Actor("weaker", new Vec2(16, 0), true, false, 90);
            var stronger = Actor("stronger", new Vec2(16, 0), true, false, 140);

            var pick = Disturbance.Candidate(self, [enemy, far, weaker, stronger]);
            run.Equal("stronger", pick);

            var summon = Actor("summon", new Vec2(16, 0), true, true, 10);
            run.Equal("summon", Disturbance.Candidate(self, [stronger, summon]));

            var first = Actor("first", new Vec2(16, 0), true, false, 140);
            var second = Actor("second", new Vec2(24, 0), true, false, 140);
            run.Equal("first", Disturbance.Candidate(self, [first, second]));
        });

        run.Case("佣兵团修正：低血抗性、武器/护甲增幅与概率判定", () =>
        {
            var effects = new Dictionary<string, int>
            {
                ["low-health-resistance"] = 40,
                ["sword-damage"] = 30,
                ["plate-defense"] = 20,
                ["leather-physical-damage"] = 25,
                ["cloth-magic-damage"] = 15,
                ["bow-damage"] = 35,
                ["two-hand-damage"] = 45,
                ["magic-damage"] = 10,
                ["magic-resistance"] = 50,
                ["critical-damage"] = 60,
            };

            static string Describe(IReadOnlyList<AttributeModifier> list) =>
                string.Join(" ", list.Select(item => $"{item.Attribute}+{item.Operation.Amount}"));

            var worn = PartyCombat.PartyCombatModifiers(effects, "longsword", "leather", 100, 100);
            run.Equal("physicalDamageRate+30 magicDamageRate+30 physicalDamageRate+25 magicDamageRate+10 magicResistance+50 criticalDamage+60",
                Describe(worn), "长剑与皮甲各自的增幅");

            var low = PartyCombat.PartyCombatModifiers(effects, "bow", "plate", 30, 100);
            run.Equal("physicalResistanceBonus+40 magicResistance+40 defenseRate+20 physicalDamageRate+35 magicDamageRate+10 magicResistance+50 criticalDamage+60",
                Describe(low), "低血、弓与板甲");

            var twoHand = PartyCombat.PartyCombatModifiers(new Dictionary<string, int>(), "two-handed", "cloth", 100, 100);
            run.Equal(0, twoHand.Count, "没有佣兵团技能时不产出任何修正");

            var draws = 0;
            double Draw(double value) { draws += 1; return value; }
            run.True(PartyCombat.PartyProcSucceeds(900, () => Draw(0.0)), "骰 1 < 900");
            run.False(PartyCombat.PartyProcSucceeds(900, () => Draw(0.999)), "骰 999 不低于 900");
            draws = 0;
            run.False(PartyCombat.PartyProcSucceeds(0, () => Draw(0.0)), "阈值 0 恒失败");
            run.Equal(0, draws, "阈值 0 不取骰");
        });

        run.Case("换装配方：装备普攻、双持外观与盾判定；狂气动画记忆可往返", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("换装回归需要 public/content");
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var wardrobe = JsonSerializer.Deserialize<WardrobeCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "wardrobe.json")), SkillActionJson.Options)!;
            var battle = ReadBattle(root);

            // 主角开局那组装备：换装配方给的普攻必须与 battle.json 里同名规则逐项一致。
            var equipment = new Dictionary<string, string>
            {
                ["main-hand"] = "basic-longsword",
                ["off-hand"] = "basic-shield",
            };
            var recipe = WardrobeRules.CostumeRecipe(wardrobe, items, equipment, "dark-knight");
            run.True(recipe.Attack is not null, "这组武器有普攻规则");
            var fromWardrobe = recipe.Attack!;
            var fromBattle = battle.BasicAttacks["longsword-slash"];
            run.Equal(fromBattle.CycleFrames, fromWardrobe.CycleFrames, "周期帧一致");
            run.Equal(fromBattle.StrikeFrame, fromWardrobe.StrikeFrame, "出手帧一致");
            run.Equal(fromBattle.Damage.Source, fromWardrobe.Damage.Source, "伤害来源一致");
            run.True(recipe.FrenzyAttack is not null, "长剑加盾有狂气动作");
            run.Equal(4, recipe.FrenzyAttack!.Clips.Count, "狂气动作四向齐全");
            run.True(recipe.FrenzyWaitFrames is null, "有狂气动作时不配等待帧数");

            var assassin = new Dictionary<string, string> { ["main-hand"] = "basic-dagger", ["off-hand"] = "basic-dagger" };
            var dual = WardrobeRules.CostumeRecipe(wardrobe, items, assassin, "assassin");
            run.True(dual.DualWieldAttack is not null, "短剑双持有一套双持动作");
            run.Equal(4, dual.DualWieldAttack!.Clips.Count, "双持动作四向齐全");

            run.True(WardrobeRules.HasOffhandShield(items, equipment), "装了盾");
            run.False(WardrobeRules.HasOffhandShield(items, assassin), "副手是武器不算盾");
            run.False(WardrobeRules.HasOffhandShield(items, new Dictionary<string, string>()), "没装副手且目录默认不带盾");
            run.True(WardrobeRules.HasOffhandShield(items, new Dictionary<string, string>(), defaultShield: true), "默认带盾的角色算有盾");

            var threw = false;
            try
            {
                WardrobeRules.CostumeRecipe(wardrobe, items, new Dictionary<string, string> { ["main-hand"] = "no-such-item" });
            }
            catch (ArgumentException)
            {
                threw = true;
            }

            run.True(threw, "缺装备外观要报错");

            var memory = new FrenzyAnimationMemory();
            run.Equal(9, memory.Select("player", null, 9), "没有动画时用初值");
            run.Equal(7, memory.Select("player", 7, 9), "有动画就用动画帧数");
            run.Equal(7, memory.Select("player", null, 9), "再缺动画时退回上次记住的");
            memory.UpdateEquipment("player", 5);
            run.Equal(5, memory.Select("player", null, 9), "换装更新已记过的角色");
            memory.UpdateEquipment("ally", 5);
            run.Equal(4, memory.Select("ally", null, 4), "没记过的角色不被换装写入");
            var captured = memory.CaptureState();
            var restored = new FrenzyAnimationMemory();
            restored.RestoreState(captured);
            run.Equal(5, restored.Select("player", null, 0), "快照往返保留帧数");
            restored.RemoveActor("player");
            run.Equal(3, restored.Select("player", null, 3), "移出队伍就忘掉");
        });

        run.Case("战斗本能按攻击者自己的主手武器提高重置概率，伙伴也能受益", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("战斗本能回归需要 public/content");
            var (hero, _) = ReadParty(root, "dark-knight");
            var bag = hero.Bag;
            bag.AddEquipped("basic-greatsword", "main-hand", "warrior-ally");
            bag.AddEquipped("basic-longsword", "main-hand", "sword-ally");
            run.False(EquipmentAttributes.HasTwoHandedWeapon(bag, "player"));
            run.False(EquipmentAttributes.HasTwoHandedWeapon(bag, "unarmed"));

            var loadout = new SkillLoadout();
            loadout.Levels["warrior-s-instinct"] = 1;
            var modifiers = PassiveSkills.PassiveModifiers(ReadSkills(root), "warrior", loadout,
                "two-handed", companion: true);
            var chance = AttributeModifier.Apply("cooldownResetChance", 0, modifiers);
            run.Equal(10, chance);

            // 固定掷出 12，落在单手阈值 10 和双手阈值 15 之间。
            IReadOnlyList<SkillReactionCommand> Attack(string owner) => SkillReactions.Resolve([],
                new PhysicalInstinctEvent
                {
                    OwnerId = owner, ChanceThreshold = chance,
                    MainHandTwoHanded = EquipmentAttributes.HasTwoHandedWeapon(bag, owner),
                }, new ReactionPorts(7, false));
            run.Equal(0, Attack("sword-ally").Count);
            var reset = (ResetReactionCooldownsCommand)Attack("warrior-ally").Single();
            run.Equal("warrior-ally", reset.TargetId);
        });

        run.Case("双持连击按出手帧区分主副手，副手使用各自的武器和强化数值", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("双持回归需要 public/content");
            var (_, items, stats) = ReadShops(root);
            var wardrobe = JsonSerializer.Deserialize<WardrobeCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "wardrobe.json")), SkillActionJson.Options)
                ?? throw new InvalidDataException("换装目录缺失");
            var attacks = wardrobe.DualWieldAttacks ?? throw new InvalidDataException("双持动作缺失");
            var bag = new Bag(catalog: items);
            bag.AddEquipped("basic-longsword", "main-hand", "player");
            var dagger = bag.AddEquipped("basic-dagger", "off-hand", "player");
            bag.AddEquipped("basic-dagger", "main-hand", "ally");
            bag.AddEquipped("basic-longsword", "off-hand", "ally");
            var state = bag.CaptureState();
            var enhanced = state.Instances.Single(item => item.Id == dagger);
            enhanced.Numbers = new ItemNumbers { BaseAttack = 6, EnhancementRule = new EnhancementRule { Step = 3 } };
            enhanced.Enhancement = 2;
            bag.RestoreState(state);

            foreach (var (owner, stance, expected) in new[]
                     {
                         ("player", "longsword:dagger", 18), // (20 - 7) / 2 + 12
                         ("ally", "dagger:longsword", 14),   // (20 - 5) / 2 + 7
                     })
            {
                var attack = attacks[stance];
                var strikes = attack.Strikes ?? throw new InvalidDataException("双持打击帧缺失");
                var damage = DamageFormula.Prepare(attack.Damage, 1, new PrimaryAttributes())
                    ?? throw new InvalidDataException("双持伤害缺失");
                int Hit(string? hand) => BasicAttackRules.StrikeDamage(damage, 20, hand, bag, owner, stats);
                run.Equal(2, strikes.Length);
                run.Equal(20, Hit(strikes[0].Hand), "首击用面板攻击力");
                run.Equal(expected, Hit(strikes[1].Hand), "次击扣主手、减半并加副手攻击力");
                run.Equal(20, Hit(null), "未标手的普通攻击不折减");
            }

            var scaled = new PreparedDamage("physicalAttack", 3, 4, new CombatOperation { Kind = "multiply", Factor = 2 });
            run.Equal(44, BasicAttackRules.StrikeDamage(scaled, 20, "offhand", bag, "player", stats),
                "先合计加成，再按副手换算，最后乘倍率");
        });

        run.Case("装备词条：攻击附率、减仇恨、副手率与恢复三件", () =>
        {
            static ItemInstance With(params (string Stat, int Value)[] modifiers)
            {
                var item = new ItemInstance { Id = "x", ItemId = "x" };
                item.Numbers = new ItemNumbers();
                foreach (var (stat, value) in modifiers) item.Numbers.Modifiers.Add(new Modifier { Stat = stat, Value = value });
                return item;
            }

            var procs = EquipmentAttributes.AttackProcs(
            [
                With(("fire", 120), ("wind", 90)),
                With(("freeze", 60), ("fire", 30)),
                With(("divine", 10), ("darkness", 20), ("poison", 40)),
            ]);
            run.Equal(150, procs.FireSplashChance, "火附率两件累加");
            run.Equal(90, procs.WindStrikeChance);
            run.Equal(60, procs.FrostStrikeChance);
            run.Equal(10, procs.DivineStrikeChance);
            run.Equal(20, procs.DarknessStrikeChance);
            run.Equal(40, procs.PoisonStrikeChance);

            var threat = EquipmentAttributes.ThreatReduction([With(("aggroReduction", -100)), With(("aggroReduction", 250))]);
            run.Equal(150, threat);

            run.Equal(0, EquipmentAttributes.BaseOffhandAttackChance("warlock", "dagger", "leather"));
            run.Equal(140, EquipmentAttributes.BaseOffhandAttackChance("assassin", "dagger", "plate"));
            run.Equal(100, EquipmentAttributes.BaseOffhandAttackChance("assassin", "longsword", ""));
            run.Equal(90, EquipmentAttributes.BaseOffhandAttackChance("warrior", "axe", ""));
            run.Equal(190, EquipmentAttributes.BaseOffhandAttackChance("assassin", "dagger", "leather"));

            var draws = 0;
            double Draw(double value) { draws += 1; return value; }
            run.False(EquipmentAttributes.ChooseDualWield("warlock", true, () => Draw(0.0), () => 900), "非双持职业不掷");
            run.False(EquipmentAttributes.ChooseDualWield("assassin", false, () => Draw(0.0), () => 900), "没有副手不掷");
            run.Equal(0, draws, "没资格时连骰子都不取");
            run.True(EquipmentAttributes.ChooseDualWield("assassin", true, () => Draw(0.0), () => 900), "骰 1 < 900");
            run.False(EquipmentAttributes.ChooseDualWield("assassin", true, () => Draw(0.999), () => 0), "率为零也掷，但不中");
            run.Equal(2, draws, "有资格时每次取一次骰");

            run.Equal(120, EquipmentAttributes.OffhandPhysicalAttack(200, 80, 60));

            var recovery = EquipmentAttributes.Recovery(
                [With(("lifeSteal", -30), ("manaRegen", 12), ("spellExpert", 40))]);
            run.Equal(0, recovery.LifeDrainPerThousand, "吸血负值钳到零");
            run.Equal(12, recovery.ManaRecoveryPerPulse);
            run.Equal(40, recovery.ManaCostReductionRate);
        });

        run.Case("特效索引与命中反馈：真实内容按四向片段与五组数字解析", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("没找到 public/content，跳过特效索引用例");
                return;
            }

            var battle = ReadBattle(root);
            run.Equal(164, battle.AttackEffects.Count, "含三种近战武器第二、第三击的六套刀光");

            run.True(battle.AttackEffects.TryGetValue("sword-swing", out var swing), "有 sword-swing");
            run.Equal(4, swing!.Clips.Count, "四向齐全");
            var south = battle.EffectClip("sword-swing", "south");
            run.True(south is not null, "取得到 south 片段");
            run.Equal(3, south!.Frames, "south 三帧");
            run.Equal(38, south.FrameWidth);
            run.True(south.Layers.Length >= 1, "片段至少一层");

            run.True(ReferenceEquals(battle.EffectClip("sword-swing", "up"), south), "未知朝向退回 south");
            run.True(battle.EffectClip("sword-swing", "north") is not null, "north 存在");
            run.True(battle.EffectClip("no-such-effect", "south") is null, "缺特效返回空");

            var feedback = battle.Feedback;
            run.True(feedback is not null, "feedback 解析出来了");
            run.Equal(3, feedback!.Digits.Enemy.Length, "敌方数字三张");
            run.Equal(1, feedback.Digits.Miss.Length, "落空数字一张");
            run.Equal(5, feedback.NormalImpacts.Length);
            run.Equal(4, feedback.CriticalBursts.Length);
            run.Equal(6, feedback.ShakeOffsets.Length);
            run.Equal(-6f, feedback.ShakeOffsets[0].X);
            run.Equal(6f, feedback.ShakeOffsets[1].Y);
        });

        run.Case("普攻解析：绑定缺失与固定动画不匹配都要报错", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("没找到 public/content，跳过普攻解析用例");
                return;
            }

            var battle = ReadBattle(root);
            var knight = battle.Classes.First(@class => @class.Id == "dark-knight");

            run.Throws(() => BasicAttackRules.Resolve(battle.BasicAttacks, knight.Actor, null), "角色没有普攻");
            run.Throws(() => BasicAttackRules.Resolve(battle.BasicAttacks, knight.Actor,
                new BasicAttackBinding { ProfileId = "missing-profile", Clips = knight.BasicAttack!.Clips }), "普攻规则缺失");
            run.Throws(() => BasicAttackRules.Resolve(battle.BasicAttacks, knight.Actor,
                new BasicAttackBinding
                {
                    ProfileId = "longsword-slash",
                    Clips = new Dictionary<string, string> { ["south"] = "attack-south" },
                }), "普攻动画绑定缺失");

            // 固定动画必须与素材帧数一致：把周期改成对不上的数就报错。
            var fixedDefinition = new BasicAttackDefinition
            {
                Timing = "fixed-animation",
                CycleFrames = 999,
                FrameDurationMs = 60,
                StrikeFrame = 4,
            };
            run.Throws(() => BasicAttackRules.Resolve(
                new Dictionary<string, BasicAttackDefinition> { ["fixed"] = fixedDefinition },
                knight.Actor,
                new BasicAttackBinding
                {
                    ProfileId = "fixed",
                    Clips = knight.BasicAttack!.Clips,
                }), "固定普攻周期与素材帧数不匹配");
        });

        run.Case("距离口径：选敌近似距离、评分与碰撞盒射程", () =>
        {
            run.Equal(11, BasicAttackRules.TargetDistance(new Vec2(0, 0), new Vec2(8, 8)), "八方向近似：8+8−2−4+1");
            run.Equal(0f, BasicAttackRules.TargetScore(new Vec2(0, 0), new Vec2(60, 0), "south", 50f), "超出半径不参与选敌");
            run.Equal(44f, BasicAttackRules.TargetScore(new Vec2(0, 0), new Vec2(0, 14), "south", 50f), "正前方加分 8");
            run.Equal(36f, BasicAttackRules.TargetScore(new Vec2(0, 0), new Vec2(0, 14), "north", 50f), "背后没有加分");
            run.Equal(36f, BasicAttackRules.TargetScore(new Vec2(0, 0), new Vec2(0, 14), "east", 50f), "正南目标对面向东的角色没有前向加分");

            var box = new CollisionBox { X = -8, Y = -8, Width = 16, Height = 16 };
            run.Equal(2, BasicAttackRules.AttackDistance(new Vec2(100, 100), box, new Vec2(100, 100), box), "重叠只算近身余量 2");
            run.Equal(2, BasicAttackRules.AttackDistance(new Vec2(100, 100), box, new Vec2(116, 100), box), "盒沿相贴仍是 2");
            run.Equal(4, BasicAttackRules.AttackDistance(new Vec2(100, 100), box, new Vec2(132, 100), box), "每 8 像素加 1");
            run.Equal(6, BasicAttackRules.AttackDistance(new Vec2(100, 100), box, new Vec2(148, 100), box));
        });

        run.Case("朝向与投射物：斜向取整口径与到达判定", () =>
        {
            run.Equal("east", BasicAttackRules.FaceTarget(new Vec2(0, 0), new Vec2(10, 5)));
            run.Equal("south", BasicAttackRules.FaceTarget(new Vec2(0, 0), new Vec2(5, 10)));
            run.Equal("west", BasicAttackRules.FaceTarget(new Vec2(0, 0), new Vec2(-1, 0)));

            run.Equal(0, BasicAttackRules.ProjectileHeading(new Vec2(0, 0), new Vec2(10, 0)), "正右为零度");
            run.Equal(90, BasicAttackRules.ProjectileHeading(new Vec2(0, 0), new Vec2(0, 10)), "正下为九十度");
            run.Equal(180, BasicAttackRules.ProjectileHeading(new Vec2(0, 0), new Vec2(-10, 0)));
            run.Equal(270, BasicAttackRules.ProjectileHeading(new Vec2(0, 0), new Vec2(0, -10)));

            var (position, arrived) = BasicAttackRules.ProjectileStep(new Vec2(0, 0), new Vec2(16, 0), 4);
            run.False(arrived);
            run.Equal(4, (int)position.X);

            var (landed, done) = BasicAttackRules.ProjectileStep(new Vec2(0, 0), new Vec2(3, 0), 4);
            run.True(done, "目标就在脚边就直接到达");
            run.Equal(3, (int)landed.X);
        });

        run.Case("出手控制器：进入射程按命中帧结算，动作走完回 idle", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("没找到 public/content，跳过出手控制器用例");
                return;
            }

            var battle = ReadBattle(root);
            var knight = battle.Classes.First(@class => @class.Id == "dark-knight");
            var attack = BasicAttackRules.Resolve(battle.BasicAttacks, knight.Actor, knight.BasicAttack);
            var box = new CollisionBox();
            var port = new TestCombatPort
            {
                Caster = new Combatant("enemy", "enemy", new Vec2(100, 100), box, "south"),
                Target = new Combatant("player", "player", new Vec2(100, 100), box, "north"),
            };
            var controller = new CombatController("enemy", attack, port);

            run.Equal("started", controller.RequestTarget("player"));
            run.Equal(CombatState.Attacking, controller.State, "贴着打不用接近");
            run.Equal(0, port.Contacts.Count, "第 0 帧还不是命中帧");
            run.Equal("south", port.PlayedFacing, "出手按目标方向转身");

            for (var index = 1; index <= 9; index += 1) port.PendingFrame!(index);
            run.Equal(1, port.Contacts.Count, "第 4 帧只结算一次");
            run.Equal(("enemy", "player", "main-hand"), port.Contacts[0]);

            port.PendingComplete!();
            run.Equal(CombatState.Idle, controller.State, "动作周期走完回到待机");

            port.Contacts.Clear();
            run.Equal("started", controller.RequestTarget());
            for (var index = 1; index <= 9; index += 1) port.PendingFrame!(index);
            port.PendingComplete!();
            run.Equal(1, port.Contacts.Count, "第二轮动作也只命中一次");
        });

        run.Case("出手控制器：够不着先追近，取消后立刻收手", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("没找到 public/content，跳过出手控制器用例");
                return;
            }

            var battle = ReadBattle(root);
            var knight = battle.Classes.First(@class => @class.Id == "dark-knight");
            var attack = BasicAttackRules.Resolve(battle.BasicAttacks, knight.Actor, knight.BasicAttack);
            var box = new CollisionBox();
            var port = new TestCombatPort
            {
                Caster = new Combatant("enemy", "enemy", new Vec2(100, 100), box, "south"),
                Target = new Combatant("player", "player", new Vec2(300, 100), box, "north"),
            };
            var controller = new CombatController("enemy", attack, port);

            run.Equal("started", controller.RequestTarget("player"));
            run.Equal(CombatState.Approaching, controller.State, "够不着先接近");
            run.Equal(1, port.Moves, "向目标走了一步");
            run.Equal(0, port.Contacts.Count, "接近中不出手");

            port.Target = port.Target with { Position = new Vec2(110, 100) };
            controller.Update();
            run.Equal(CombatState.Attacking, controller.State);

            controller.Cancel();
            run.Equal(CombatState.Idle, controller.State);
            run.True(port.Cancelled, "表现层的动作要跟着取消");
            run.True(controller.SelectedTargetId is null, "取消同时清掉选中目标");

            port.Target = null;
            controller.Update();
            run.Equal(CombatState.Idle, controller.State);
        });
    }
}
