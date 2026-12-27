namespace Inotia4.Domain.Tests;

using static TestData;

internal static class CombatConditionsTests
{
    private sealed class LearnedBuffPorts(SkillCatalog catalog, SkillLoadout loadout, bool companion)
        : ISkillReactionPorts
    {
        public double Random() => 0;

        public SkillReactionBuff? LearnedBuff(string ownerId, string skill) =>
            SkillReactions.LearnedBuff(catalog, loadout, skill, companion);
    }

    public static void Register(Harness run)
    {
        run.Case("剑之灵魂按黑暗之击的已学等级给下一击加伤，主角和伙伴各取自己的数值", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new Exception("找不到 public/content"));
            var loadout = new SkillLoadout();
            loadout.Levels["soul-sword"] = 1;
            run.True(SkillReactions.LearnedBuff(catalog, loadout, "dark-strike", false) is null);
            foreach (var (companion, level, bonus) in new[] { (false, 1, 210), (false, 4, 300), (true, 1, 220) })
            {
                loadout.Levels["dark-strike"] = level;
                var learned = SkillReactions.LearnedReactions(catalog, "dark-knight", loadout, companion);
                var commands = SkillReactions.Resolve(learned,
                    new AttackSuccessEvent { OwnerId = "caster", OpponentId = "enemy" },
                    new LearnedBuffPorts(catalog, loadout, companion));
                var applied = commands.OfType<ApplyReactionBuffCommand>().Single();
                var buff = applied.Buff;
                var conditions = new CombatConditions();
                conditions.ApplyBuff(applied.TargetId, buff.Key, buff.RankPriority, buff.Effect, applied.SourceId);
                run.Equal(bonus, conditions.Attribute("caster", "skillDamageBonus", 0));

                var port = new TestEffectPort(conditions);
                var executor = new CombatEffectExecutor(port);
                var action = catalog.SkillForGrowth("phantom-clash", companion).Action
                    ?? throw new Exception("幻影之剑缺少动作");
                var hit = new SkillUnitHit
                {
                    CasterId = "caster", TargetId = "enemy", Skill = new SkillPlayback("phantom-clash", action, 1),
                    CueIndex = 0, PreparedDamage = new PreparedDamage("none", 0, 100, CombatOperation.Keep()),
                };
                executor.Execute(hit);
                executor.Execute(hit);
                run.Equal(100 + bonus / 10, port.Hits[0].Damage);
                run.Equal(100, port.Hits[1].Damage, "加伤只消耗一次");
            }
        });

        run.Case("读取已学增益时区分穿透防具触发的破甲和主动技能自身的效果", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new Exception("找不到 public/content"));
            var loadout = new SkillLoadout();
            loadout.Levels["armor-penetration"] = 1;
            loadout.Levels["whist"] = 1;
            run.Equal("armor-break", SkillReactions.LearnedBuff(catalog, loadout, "armor-penetration", false)?.Key);
            run.Equal("whist", SkillReactions.LearnedBuff(catalog, loadout, "whist", false)?.Key);
        });

        run.Case("黑暗奇袭在第八帧查通路，背后封闭换侧面，四面不通不位移也不打伤害", () =>
        {
            var start = new Vec2(80, 128);
            var rear = new Vec2(80, 56);
            var skill = new SkillPlayback("dark-attack", new SkillAction
            {
                CooldownFrames = 60, ApproachDistanceUnits = 11, SearchRadiusPx = 88,
                RearTeleport = new RearTeleport { Frame = 8 },
                CombatUnits = [new NumericUnit { Effect = "physical", Source = "physicalAttack" }],
                Events =
                [
                    new UnitsEvent
                    {
                        Frame = 8, Cues = [new SkillEffectCue { Target = "area", TargetRangePx = 40 }],
                    },
                ],
            }, 1);
            foreach (var (wall, destination) in new[] { (-1, rear), (8, new Vec2(104, 80)), (14, start) })
            {
                var blocked = new bool[20 * 20];
                if (wall >= 0) Array.Fill(blocked, true, wall * 20, 20);
                var grid = new CollisionGrid(new MapDefinition
                {
                    TileSize = 8, Columns = 20, Rows = 20, Blocked = blocked,
                });
                var port = new TestCombatPort
                {
                    Navigation = new NavigationWorld("raid", grid, () => []),
                    Caster = new Combatant("caster", "player", start, new CollisionBox()),
                    Target = new Combatant("target", "enemy", new Vec2(80, 80), new CollisionBox(), "south"),
                };
                var controller = new CombatController("caster", null, port);
                run.Equal(true, port.CanPlaceBody(rear), "背后仍有可站的空地");
                run.Equal("started", controller.Request(skill, "target"));
                port.PendingFrame?.Invoke(7);
                run.Equal(start, port.Caster.Position);
                run.Equal(0, port.Units.Count);
                port.PendingFrame?.Invoke(8);
                run.Equal(destination, port.Caster.Position, $"阻挡行 {wall}");
                run.Equal(destination == start ? 0 : 1, port.Units.Count, $"阻挡行 {wall}");
            }
        });

        run.Case("单元序列：同一目标失败后跳过，设置属性的单元不受限制", () =>

        {
            var units = new List<ICombatUnit>
            {
                new NumericUnit { Effect = "physical" },
                new SetAttributeUnit { Effect = "set-attribute", Attribute = "moveSpeed" },
                new ClearAttributeUnit { Effect = "clear-attribute", Attribute = "moveSpeed" },
            };
            var port = new TestSkillUnitPort
            {
                TargetsByCue = [["t1", "t2"], ["t1", "t2"], ["t1", "t2"]],
                UnitResult = (cue, target) => cue == 0 && target == "t2" ? SkillUnitOutcome.Failure : SkillUnitOutcome.Success,
            };

            var results = SkillUnitSequence.Resolve(units, port);
            run.Equal("0:t1:Success,0:t2:Failure,1:t1:Success,1:t2:Success,2:t1:Success,2:t2:Success",
                string.Join(",", results.Select(r => $"{r.CueIndex}:{r.TargetId}:{r.Outcome}")));
        });

        run.Case("单元序列：一次结算最多 16 个目标", () =>
        {
            var units = new List<ICombatUnit> { new NumericUnit { Effect = "physical" } };
            var many = Enumerable.Range(0, 20).Select(index => $"t{index}").ToArray();
            var port = new TestSkillUnitPort { TargetsByCue = [many] };

            var results = SkillUnitSequence.Resolve(units, port);
            run.Equal(16, results.Count);
            run.Equal("t15", results[^1].TargetId);
        });

        run.Case("忍者的黑暗奇袭和酷寒之剑舞按八方向距离覆盖最后一格", () =>
        {
            // ACTUNITBASE 55–57，CHAR_CanCatchTarget 0x9a998 调 MAP_GetWaitCoordDistance。
            var catalog = ReadSkills(FindContentRoot() ?? throw new Exception("找不到 public/content"));
            var caster = new Combatant("caster", "player", Vec2.Zero, new CollisionBox());
            Combatant Enemy(string id, int x, int y) => new(id, "enemy", new Vec2(x, y), new CollisionBox());
            foreach (var companion in new[] { false, true })
            foreach (var (id, radius, diagonal) in new[] { ("dark-attack", 40, 34), ("freeze-extreme", 72, 57) })
            {
                var action = catalog.SkillForGrowth(id, companion).Action ?? throw new Exception($"缺少技能动作 {id}");
                var edge = Enemy("edge", radius + 7, 0);
                var corner = Enemy("corner", diagonal, diagonal);
                var outside = Enemy("outside", radius + 8, 0);
                var cues = action.Events.OfType<UnitsEvent>().Single().Cues;
                foreach (var cue in cues)
                {
                    var targets = CueTargets.Resolve(cue, caster, edge, [edge, corner, outside]);
                    run.Equal("edge,corner", string.Join(",", targets.Select(actor => actor.Id)), $"{id} 伙伴={companion}");
                }
            }
        });

        run.Case("技能几何：固定落点过渡按帧抵达", () =>
        {
            var start = new Vec2(0, 0);
            var target = new Vec2(100, 0);

            var first = SkillGeometry.PositionTransitionStep(start, target, 12, 0, 3);
            run.Equal(new Vec2(12, 0), first.Position);
            run.False(first.Arrived);

            var last = SkillGeometry.PositionTransitionStep(start, target, 12, 3, 3);
            run.Equal(target, last.Position, "到指定帧就强制落到目标点");
            run.True(last.Arrived);
        });

        run.Case("命中结算门：死亡动作排队到最外层，同一目标只执行最后一次登记", () =>
        {
            var gate = new CombatHitResolution();
            var order = new List<string>();

            gate.DeferDefeat("enemy-1", () => order.Add("immediate"));
            run.Equal("immediate", string.Join(",", order));

            order.Clear();
            var nested = gate.Run(() =>
            {
                gate.DeferDefeat("enemy-1", () => order.Add("first"));
                run.True(gate.IsAwaitingDefeat("enemy-1"), "结算中算「待判死」");

                gate.DeferDefeat("enemy-1", () => order.Add("second"));
                run.Equal(0, order.Count, "结算没结束前不执行死亡动作");

                return gate.Run(() => gate.IsAwaitingDefeat("enemy-1"));
            });

            run.True(nested, "内层结算看到的仍是「待判死」");
            run.Equal("second", string.Join(",", order), "最外层结束时只执行最后登记的那一次");
            run.False(gate.IsAwaitingDefeat("enemy-1"), "结算结束后不再挂起");
        });

        run.Case("36 门被动逐门学习：主角和伙伴各级的属性与触发效果都能生效", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new Exception("缺少 public/content"));
            var count = 0;
            foreach (var job in catalog.Classes)
            foreach (var id in job.SkillIds)
            {
                if (catalog.Skills[id].IsActive) continue;
                count++;
                foreach (var companion in new[] { false, true })
                {
                    var skill = catalog.SkillForGrowth(id, companion);
                    var loadout = new SkillLoadout();
                    for (var rank = 0; rank < skill.Ranks.Count; rank++)
                    {
                        loadout.Levels[id] = rank + 1;
                        var expected = skill.ReactionsByRank?[rank] ?? [];
                        var reactions = SkillReactions.LearnedReactions(catalog, job.Id, loadout, companion);
                        run.True(reactions.SequenceEqual(expected), $"{id} 第 {rank + 1} 级的触发效果");
                        var units = skill.PassiveUnits ?? [];
                        run.True(units.Count + reactions.Count > 0, $"{id} 没有任何被动效果");
                        foreach (var unit in units)
                        {
                            var weapon = unit.Condition switch
                            {
                                "weapon-mace" => "mace",
                                "weapon-short-or-long-sword" => "longsword",
                                "weapon-two-handed" => "two-handed",
                                _ => "unarmed",
                            };
                            var modifiers = PassiveSkills.PassiveModifiers(catalog, job.Id, loadout, weapon,
                                unit.Condition == "stealthed", companion);
                            run.True(modifiers.Any(m => m.Attribute == unit.Attribute &&
                                m.Operation == unit.Ranks[rank]), $"{id} 第 {rank + 1} 级的 {unit.Attribute}");
                        }
                    }
                }
            }
            run.Equal(36, count);
        });

        run.Case("被动修正：六个职业 × 七种主手 × 隐身 × 两级逐项对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "passive-modifiers-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 passive-modifiers-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var checkedCases = 0;
            foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
            {
                var classId = item.GetProperty("classId").GetString()!;
                var weapon = item.GetProperty("weapon").GetString()!;
                var stealthed = item.GetProperty("stealthed").GetBoolean();
                var level = item.GetProperty("level").GetInt32();

                var loadout = new SkillLoadout();
                foreach (var id in catalog.Class(classId)!.SkillIds) loadout.Levels[id] = level;

                var actual = PassiveSkills.PassiveModifiers(catalog, classId, loadout, weapon, stealthed)
                    .Select(DescribeModifier);
                var expected = item.GetProperty("modifiers").EnumerateArray().Select(value => value.GetString()!);
                run.Equal(string.Join(",", expected), string.Join(",", actual),
                    $"{classId}／{weapon}／隐身={stealthed}／{level} 级");
                checkedCases += 1;
            }

            run.Equal(168, checkedCases, "基准覆盖 168 组");
        });

        run.Case("概率门槛：1000 必成，其余对 1–999 的随机数严格小于", () =>
        {
            run.True(ActionStateRules.PassesChanceThreshold(1000, () => 0.999), "1000 不看随机数");
            run.True(ActionStateRules.PassesChanceThreshold(500, () => 0.0), "掷出 1 < 500");
            run.False(ActionStateRules.PassesChanceThreshold(500, () => 0.5), "掷出 500 不算通过");
            run.True(ActionStateRules.PassesChanceThreshold(501, () => 0.5), "掷出 500 < 501");
        });

        run.Case("状态单元取值：等级越界钳到两端，等级表为空不施加", () =>
        {
            var unit = new StateCombatUnit
            {
                Effect = "state",
                State = "stun",
                Ranks =
                [
                    new StateUnitRank { ChanceThreshold = 1000, DurationMs = 500 },
                    new StateUnitRank { ChanceThreshold = 1000, DurationMs = 900 },
                ],
            };

            run.Equal(500, ActionStateRules.ResolveActionState(unit, 0, () => 0).DurationMs);
            run.Equal(900, ActionStateRules.ResolveActionState(unit, 9, () => 0).DurationMs);

            var empty = new StateCombatUnit { Effect = "state", State = "stun" };
            var (applies, duration) = ActionStateRules.ResolveActionState(empty, 1, () => 0);
            run.False(applies);
            run.Equal(0, duration);
        });

        run.Case("伙伴眩晕敌人和敌人眩晕伙伴都能生效，召唤物按所在阵营判抵抗", () =>
        {
            var ally = new Combatant("ally", "party", Vec2.Zero, new CollisionBox());
            var summon = ally with { Id = "summon" };
            var enemy = ally with { Id = "enemy", Team = "hostile" };
            static StateApplicationDecision Stun(Combatant? caster, Combatant? target, int resistance = 0) =>
                StateApplication.Resolve(new StateApplicationRequest
                {
                    State = "stun", Kind = "action", ChanceThreshold = 1000,
                    SourceRelation = StateApplication.SourceRelation(caster, target),
                    ResistanceThreshold = resistance,
                }, () => 0);

            run.True(Stun(ally, enemy).Allowed);
            run.True(Stun(enemy, ally).Allowed);
            run.Equal("resisted", Stun(summon, enemy, 1000).Reason);
            run.Equal("resisted", Stun(enemy, summon, 1000).Reason);
            run.Equal("friendly", StateApplication.SourceRelation(summon, ally));
            run.Equal("missing-source", Stun(null, ally).Reason);
            run.Equal("missing-source", Stun(ally, null).Reason);
        });

        run.Case("状态施加：无来源、概率、免疫、抵抗四个拒绝理由", () =>
        {
            static StateApplicationRequest Request(string relation, string kind, int chance = 1000, int immunity = 0,
                int resistance = 0, StateApplicationRules? rules = null) => new()
            {
                State = "stun",
                SourceRelation = relation,
                Kind = kind,
                ChanceThreshold = chance,
                SpecificImmunityValue = immunity,
                ResistanceThreshold = resistance,
                Rules = rules,
            };

            run.Equal("missing-source", StateApplication.Resolve(Request("none", "action"), () => 0).Reason);
            run.Equal("chance", StateApplication.Resolve(Request("hostile", "action", chance: 100), () => 0.5).Reason);
            run.Equal("immune", StateApplication.Resolve(Request("hostile", "buff", immunity: 1), () => 0).Reason);
            run.Equal("immune", StateApplication.Resolve(
                Request("hostile", "buff", rules: new StateApplicationRules { ImmuneToAllStates = true }), () => 0).Reason);
            run.Equal("immune", StateApplication.Resolve(
                Request("hostile", "buff", rules: new StateApplicationRules { ImmuneStates = ["stun"] }), () => 0).Reason);

            run.Equal("resisted", StateApplication.Resolve(Request("hostile", "buff", resistance: 500), () => 0.0).Reason);
            run.Equal(null, StateApplication.Resolve(Request("hostile", "buff", resistance: 500), () => 0.9).Reason);
            run.Equal(null, StateApplication.Resolve(Request("friendly", "buff", resistance: 500), () => 0.0).Reason);

            var allowed = StateApplication.Resolve(Request("hostile", "buff", rules: new StateApplicationRules
            {
                DurationScale = 0.5,
                FrameDurationScale = 0.5,
                BuffDurationScaleByState = new Dictionary<string, double> { ["stun"] = 0.5 },
            }), () => 0);
            run.True(allowed.Allowed);
            run.Equal(0.5, allowed.DurationScale);
            run.Equal(0.5, allowed.BuffDurationScale);
            run.Equal(0.5, allowed.FrameDurationScale);
        });

        run.Case("状态时长：15/10 换算、折半分支与帧龄折算", () =>
        {
            var profile = StateApplication.FrameStateDurationProfile(100);
            run.Equal(150, profile.Normal.LastActiveFrame);
            run.Equal(75, profile.TargetShortened!.LastActiveFrame, "50 先折半成 50 再按 15/10 换算");

            StateApplicationDecision Accept(double duration, double buff) => StateApplicationDecision.Accept(duration, buff, 1);

            run.Equal(150, StateApplication.SelectStateDurationProfile(profile, Accept(1, 1)).LastActiveFrame);
            run.Equal(75, StateApplication.SelectStateDurationProfile(profile, Accept(0.5, 1)).LastActiveFrame);

            var halved = new StateDurationProfile
            {
                Normal = new StateDurationBound { LastActiveFrame = 150 },
                BuffShortened = new StateDurationBound { LastActiveFrame = 90 },
            };
            run.Equal(90, StateApplication.SelectStateDurationProfile(halved, Accept(1, 0.5)).LastActiveFrame);

            var scaled = StateApplicationDecision.Accept(1, 1, 0.5);
            run.Equal(75, StateApplication.SelectStateDurationProfile(profile, scaled).LastActiveFrame);
            run.Throws(() => StateApplication.SelectStateDurationProfile(halved, Accept(0.5, 1)), "状态持续方案缺少 targetShortened");
        });

        run.Case("增益容器：强度覆盖、叠层放大操作数与临时属性优先", () =>
        {
            var conditions = new CombatConditions();
            var buff = MakeBuff(1000, maxStacks: 3, modifiers: [new AttributeModifier
            {
                Attribute = "defense", Operation = new CombatOperation { Kind = "add", Amount = 100 },
            }]);

            run.True(conditions.ApplyBuff("player", "guard", 10, buff));
            run.Equal(110, conditions.Attribute("player", "defense", 10));

            run.True(conditions.ApplyBuff("player", "guard", 10, buff));
            run.Equal(210, conditions.Attribute("player", "defense", 10));
            run.Equal(2, conditions.Snapshot("player").Single().StackCount);

            run.False(conditions.ApplyBuff("player", "guard", 5, buff));
            run.Equal(210, conditions.Attribute("player", "defense", 10));

            conditions.SetTemporaryAttribute("player", "defense", 777);
            run.Equal(777, conditions.Attribute("player", "defense", 10));
            conditions.ClearTemporaryAttribute("player", "defense");
            run.Equal(210, conditions.Attribute("player", "defense", 10));

            conditions.RemoveBuff("player", "guard");
            run.Equal(10, conditions.Attribute("player", "defense", 10));
        });

        run.Case("增益容器：帧计时状态到期与状态门", () =>
        {
            var conditions = new CombatConditions();
            conditions.ApplyStateFrames("player", "stun", 2);
            run.True(conditions.HasState("player", "stun"));
            run.True(conditions.CannotAct("player"));
            run.False(conditions.CanMove("player"));

            conditions.Update(180);
            run.True(conditions.HasState("player", "stun"), "第 3 帧还没到期");
            conditions.Update(60);
            run.False(conditions.HasState("player", "stun"));
            run.True(conditions.CanAct("player"));

            conditions.ApplyState("player", "stealthed", 1000);
            run.False(conditions.CanTarget("player"));
            run.True(conditions.CanTarget("player", hostile: false));
        });

        run.Case("增益容器：毫秒增益按 tickMs 回调周期效果", () =>
        {
            var conditions = new CombatConditions();
            var ticks = new List<int>();
            var buff = MakeBuff(250, tickMs: 100, periodic: [new FixedDamageTick
            {
                Kind = "fixed-damage", Amount = 5,
            }]);

            conditions.ApplyBuff("player", "poison", 1, buff);
            conditions.Update(100, tick =>
            {
                run.Equal("player", tick.TargetId);
                run.Equal("poison", tick.BuffId);
                ticks.Add(((FixedDamageTick)tick.Effect).Amount);
            });

            run.Equal("5,5", string.Join(",", ticks));
            run.True(conditions.HasBuff("player", "poison"));

            conditions.Update(300);
            run.False(conditions.HasBuff("player", "poison"), "过了 250 毫秒自然到期");
        });

        run.Case("增益容器：显式解除状态连带母增益，自然到期只删节点", () =>
        {
            var conditions = new CombatConditions();
            var buff = MakeBuff(1000, states: ["stun"]);

            conditions.ApplyBuff("player", "hammer", 1, buff);
            run.True(conditions.HasBuff("player", "hammer"));
            run.True(conditions.HasState("player", "stun"));
            run.Equal("hammer", conditions.Snapshot("player").Single(entry => entry.Kind == "state").OwnerBuff);

            conditions.RemoveState("player", "stun");
            run.False(conditions.HasBuff("player", "hammer"), "显式解除状态会连带移除母增益");

            conditions.ApplyBuff("player", "hammer", 1, buff);
            conditions.Update(1000);
            run.False(conditions.HasBuff("player", "hammer"));
            run.False(conditions.HasState("player", "stun"), "自然到期把状态一起带走");
        });

        run.Case("增益容器：快照往返与持续特效的帧龄门槛", () =>
        {
            var conditions = new CombatConditions();
            var buff = MakeBuff(4560, frames: new BuffSimulationFrames { LastActiveFrame = 75 },
                loops: [new BuffLoopEffect { Effect = "soul-sword", FirstFrameAge = 2 }]);

            conditions.ApplyBuff("player", "dark-strike", 101, buff);
            conditions.ApplyStateFrames("player", "stun", 5);

            var state = conditions.CaptureState();
            var restored = new CombatConditions();
            restored.RestoreState(state);

            run.True(restored.HasBuff("player", "dark-strike"));
            run.True(restored.HasState("player", "stun"));
            run.Equal(75, restored.BuffLifetimeFrames("player", "dark-strike"));

            run.Equal(0, restored.BuffLoopFrames("player").Count);
            restored.Update(60);
            run.Equal(0, restored.BuffLoopFrames("player").Count, "年龄 1 还没到门槛");
            restored.Update(60);
            run.Equal("soul-sword", string.Join(",", restored.BuffLoopFrames("player").Select(frame => frame.Effect)));
        });

        run.Case("周期效果：固定伤害叠层、血咒双命令与治疗加成", () =>
        {
            var attributes = new CombatActorAttributes
            {
                PhysicalAttack = 100,
                MagicAttack = 100,
                PhysicalDamageRate = 100,
                MagicDamageRate = 0,
                StealthDamageRate = 0,
                MaxHealth = 1000,
                PrimaryAttributes = new PrimaryAttributes { Intelligence = 20, Mentality = 10 },
            };
            var source = new PeriodicSource
            {
                ClassId = "priest",
                Attributes = attributes,
                LifeFeastRate = 0,
                AttributeValue = attribute => attribute == "magicAttack" ? 200 : 0,
            };

            var fixedDamage = CombatPeriodic.Resolve(
                new FixedDamageTick { Kind = "fixed-damage", Amount = 7 },
                new PeriodicContext { BuffId = "poisoned", StackCount = 2, Source = source, TargetHealingRate = 1000 });
            run.Equal(14, fixedDamage.Single().Amount, "固定伤害按层数乘");

            var curse = CombatPeriodic.Resolve(
                new MagicCurseTick { Kind = "magic-curse", RatePerThousand = 1000, HealEffect = "drain" },
                new PeriodicContext { BuffId = "blood-curse", StackCount = 1, Source = source, TargetHealingRate = 1000 });
            run.Equal(2, curse.Count, "先恢复、再打伤害");
            run.True(curse[0] is HealSourceCommand, "没有血之盛宴时恢复给自己");
            run.Equal("drain", ((HealSourceCommand)curse[0]).Effect);
            run.Equal(132, curse[0].Amount);
            run.Equal(132, curse[1].Amount);

            var healing = CombatPeriodic.Resolve(
                new HealingTick
                {
                    Kind = "healing", Attribute = "magicAttack", Operation = new CombatOperation { Kind = "keep" },
                },
                new PeriodicContext { BuffId = "light-command", StackCount = 1, Source = source, TargetHealingRate = 500 });
            run.Equal(101, healing.Single().Amount, "200×50% = 100，再加 精力 10/10 = 1");

            var normal = CombatPeriodic.Resolve(
                new NormalDamageTick { Kind = "normal-damage", Operation = new CombatOperation { Kind = "keep" } },
                new PeriodicContext { BuffId = "burn", StackCount = 1, Source = source, TargetHealingRate = 1000 });
            run.Equal(100, normal.Single().Amount);

            run.Throws(() => CombatPeriodic.Resolve(
                new MagicCurseTick { Kind = "magic-curse", RatePerThousand = 100 },
                new PeriodicContext { BuffId = "blood-curse", StackCount = 1, Source = null, TargetHealingRate = 1000 }),
                "requires its source actor");
        });

        run.Case("战斗视图：副手不是盾时盾挡清零，减伤按增益重算", () =>
        {
            var conditions = new CombatConditions();
            var baseFighter = new Fighter
            {
                Level = 1,
                PhysicalAttack = 18,
                Defense = 24,
                DefenseRate = 0,
                ShieldBlock = 120,
                MaxHealth = 1672,
            };

            var plain = conditions.FighterView("player", baseFighter);
            run.Equal(120, plain.ShieldBlock);
            run.Equal(230, plain.PhysicalResistance, "24 点防御对 1 级角色是 230‰ 减伤");

            conditions.ApplyBuff("player", "guardian", 1, MakeBuff(1000, modifiers: [new AttributeModifier
            {
                Attribute = "defense", Operation = new CombatOperation { Kind = "increase-thousandth", RatePerThousand = 500 },
            }]));
            var guarded = conditions.FighterView("player", baseFighter);
            run.Equal(36, guarded.Defense, "24 × 1.5 = 36");
            run.True(guarded.PhysicalResistance > plain.PhysicalResistance, "防御涨了减伤也要涨");

            var noShield = conditions.FighterView("player", baseFighter, equipment: new FighterEquipment
            {
                OffhandShield = false,
            });
            run.Equal(0, noShield.ShieldBlock, "实际副手不是盾就没有盾挡");
        });

        run.Case("增益容器：挂增益时先取上限快照，再把效果交给资源端口", () =>
        {
            var port = new TestBuffResourcePort();
            var conditions = new CombatConditions(port);
            conditions.ApplyBuff("player", "guardian", 1, MakeBuff(1000));

            run.Equal(1, port.Captured, "挂载前后各取一次上限快照");
            run.Equal(1, port.Applied);
            run.Equal("player", port.LastActorId);
            conditions.RemoveBuff("player", "guardian");
            run.Equal(2, port.Captured, "移除时也取一次，好让上限变化能被回填");
        });

        run.Case("技能施放：真实内容里 54 个动作的每个单元都能落地", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            var conditions = new CombatConditions();
            var port = new TestEffectPort(conditions);
            var executor = new CombatEffectExecutor(port);

            var actions = 0;
            var units = 0;
            var success = 0;
            var failure = 0;
            var skipped = 0;
            foreach (var skill in catalog.Skills.Values)
            {
                if (skill.Action?.CombatUnits is not { Count: > 0 } list) continue;
                actions += 1;
                for (var index = 0; index < list.Count; index += 1)
                {
                    units += 1;
                    var outcome = executor.Execute(new SkillUnitHit
                    {
                        CasterId = "caster",
                        Skill = new SkillPlayback(skill.Id, skill.Action, 1),
                        CueIndex = index,
                        TargetId = "enemy",
                    });
                    if (outcome == SkillUnitOutcome.Success) success += 1;
                    else if (outcome == SkillUnitOutcome.Skipped) skipped += 1;
                    else failure += 1;
                }
            }

            run.Equal(54, actions, "主动动作数");
            run.Equal(109, units, "结算单元数");
            run.Equal(units, success + failure + skipped, "每个单元都要给出一个结果");
            run.True(success > 60, $"多数单元应当结算成功（实际 {success}）");
            run.Equal(0, skipped, "同一批假角色上不该出现跳过");
        });

        run.Case("战斗规则：选点／治疗／队伍增益／冲锋／背后瞬移／三条公式逐项对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "combat-rules-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 combat-rules-output.json 基准"); return; }

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var data = document.RootElement;

            static Vec2 Point(JsonElement value) =>
                new(value.GetProperty("x").GetSingle(), value.GetProperty("y").GetSingle());

            static Combatant Actor(JsonElement value)
            {
                var bounds = value.GetProperty("bounds");
                var box = new CollisionBox
                {
                    X = bounds.GetProperty("x").GetSingle(),
                    Y = bounds.GetProperty("y").GetSingle(),
                    Width = bounds.GetProperty("width").GetSingle(),
                    Height = bounds.GetProperty("height").GetSingle(),
                };
                var states = value.TryGetProperty("states", out var list)
                    ? list.EnumerateArray().Select(item => item.GetString()!).ToList()
                    : null;
                return new Combatant(value.GetProperty("id").GetString()!, value.GetProperty("team").GetString()!,
                    Point(value.GetProperty("position")), box,
                    value.TryGetProperty("facing", out var facing) ? facing.GetString() : null, states);
            }

            static List<Combatant> Actors(JsonElement list) => list.EnumerateArray().Select(Actor).ToList();

            var splash = data.GetProperty("splashSelect");
            var splashSource = Actor(splash.GetProperty("source"));
            var splashPool = Actors(splash.GetProperty("pool"));
            var splashRange = splash.GetProperty("rangeUnits").GetInt32();
            foreach (var item in splash.GetProperty("cases").EnumerateArray())
            {
                var options = item.GetProperty("options");
                var selection = AttackSplash.SelectCenter(splashSource, splashPool, splashRange,
                    options.TryGetProperty("currentTargetId", out var current) ? current.GetString() : null,
                    options.TryGetProperty("gazeTargetId", out var gaze) ? gaze.GetString() : null,
                    options.TryGetProperty("retainCurrentTarget", out var retain) && retain.GetBoolean());
                var expectedTarget = item.GetProperty("targetId");
                run.Equal(expectedTarget.ValueKind == JsonValueKind.Null ? null : expectedTarget.GetString(),
                    selection.TargetId, $"选点目标 {options}");
                run.Equal(Point(item.GetProperty("center")), selection.Center, $"选点中心 {options}");
                run.Equal(item.GetProperty("consumedGaze").GetBoolean(), selection.ConsumedGaze, "消耗凝视");
            }

            var splashTargets = data.GetProperty("splashTargets");
            run.Equal(string.Join(",", splashTargets.GetProperty("targets").EnumerateArray().Select(item => item.GetString())),
                string.Join(",", AttackSplash.Targets(Actor(splashTargets.GetProperty("source")),
                    Point(splashTargets.GetProperty("center")), Actors(splashTargets.GetProperty("pool")),
                    splashTargets.GetProperty("rangeUnits").GetInt32()).Select(actor => actor.Id)));

            foreach (var item in data.GetProperty("healScore").GetProperty("cases").EnumerateArray())
                run.Equal(item.GetProperty("score").GetInt32(),
                    HealTarget.Score(item.GetProperty("health").GetInt32(), item.GetProperty("maxHealth").GetInt32(),
                        item.GetProperty("dealt").GetBoolean()));

            var heal = data.GetProperty("healSelect");
            var healSlots = heal.GetProperty("slots").EnumerateArray().Select(item => new HealSlot(
                Actor(item.GetProperty("actor")), item.GetProperty("active").GetBoolean(),
                item.GetProperty("hasDisplay").GetBoolean(),
                item.TryGetProperty("score", out var score) ? score.GetInt32() : null)).ToList();
            run.Equal(heal.GetProperty("target").GetString(),
                HealTarget.Select(Actor(heal.GetProperty("caster")), healSlots, heal.GetProperty("rangeUnits").GetInt32()).Id);

            var party = data.GetProperty("partyBuff");
            var partyCaster = Actor(party.GetProperty("caster"));
            var partySlots = party.GetProperty("slots").EnumerateArray().Select(item => new PartyBuffSlot(
                Actor(item.GetProperty("actor")), item.GetProperty("active").GetBoolean(),
                item.GetProperty("hasDisplay").GetBoolean())).ToList();
            foreach (var item in party.GetProperty("cases").EnumerateArray())
                run.Equal(string.Join(",", item.GetProperty("targets").EnumerateArray().Select(value => value.GetString())),
                    string.Join(",", PartyBuffTargets.Resolve(partyCaster, partySlots,
                        item.GetProperty("rangeUnits").GetInt32()).Select(actor => actor.Id)),
                    $"队伍增益 range={item.GetProperty("rangeUnits").GetInt32()}");

            var chargeBlock = data.GetProperty("charge");
            var definition = chargeBlock.GetProperty("charge");
            var charge = new SkillCharge
            {
                ArrivalFrame = definition.GetProperty("arrivalFrame").GetInt32(),
                CloseDistanceUnits = definition.GetProperty("closeDistanceUnits").GetInt32(),
                LungeDistancePx = definition.GetProperty("lungeDistancePx").GetSingle(),
                StoppingDistanceUnits = definition.GetProperty("stoppingDistanceUnits").GetInt32(),
                GridSizePx = definition.GetProperty("gridSizePx").GetInt32(),
            };
            foreach (var item in chargeBlock.GetProperty("cases").EnumerateArray())
            {
                var blocked = item.GetProperty("blocked").EnumerateArray().Select(value => value.GetString()!)
                    .ToHashSet();
                var plan = TargetCharge.Plan(
                    new Combatant("caster", "player", Point(item.GetProperty("caster")), new CollisionBox()),
                    new Combatant("target", "enemy", Point(item.GetProperty("target")), new CollisionBox()),
                    charge, point => !blocked.Contains($"{point.X},{point.Y}"));
                var expectedDestination = item.GetProperty("destination");
                run.Equal(expectedDestination.ValueKind == JsonValueKind.Null ? (Vec2?)null : Point(expectedDestination),
                    plan?.Destination, $"冲锋落点 {item.GetProperty("name").GetString()}");
                run.Equal(item.GetProperty("close").ValueKind == JsonValueKind.Null ? (bool?)null : item.GetProperty("close").GetBoolean(),
                    plan?.Close, $"冲锋贴身标记 {item.GetProperty("name").GetString()}");
            }

            // 背后瞬移：四向、边界裁剪、不可达。
            foreach (var item in data.GetProperty("rearTeleport").GetProperty("cases").EnumerateArray())
            {
                var blocked = item.GetProperty("blocked").EnumerateArray().Select(value => value.GetString()!)
                    .ToHashSet();
                var bounds = item.GetProperty("bounds");
                var spot = RearTeleportRules.Plan(
                    new Combatant("caster", "player", Point(item.GetProperty("caster")), new CollisionBox()),
                    new Combatant("target", "enemy", Point(item.GetProperty("target")), new CollisionBox(),
                        item.TryGetProperty("facing", out var targetFacing) ? targetFacing.GetString() : "south"),
                    point => !blocked.Contains($"{point.X},{point.Y}"),
                    point => !blocked.Contains($"{point.X},{point.Y}"),
                    bounds.ValueKind == JsonValueKind.Null
                        ? null
                        : new Rect(bounds.GetProperty("x").GetSingle(), bounds.GetProperty("y").GetSingle(),
                            bounds.GetProperty("width").GetSingle(), bounds.GetProperty("height").GetSingle()));
                var expectedSpot = item.GetProperty("spot");
                run.Equal(expectedSpot.ValueKind == JsonValueKind.Null ? (Vec2?)null : Point(expectedSpot), spot,
                    $"瞬移落点 {item.GetProperty("name").GetString()}");
            }

            var arithmetic = data.GetProperty("arithmetic");
            foreach (var item in arithmetic.GetProperty("drain").EnumerateArray())
            {
                var result = ManaDrain.Drain(item.GetProperty("amount").GetInt32(), item.GetProperty("targetMana").GetInt32(),
                    item.GetProperty("casterMana").GetInt32(), item.GetProperty("maxMana").GetInt32());
                run.Equal(item.GetProperty("targetManaAfter").GetInt32(), result.TargetMana, "吸蓝后的目标魔力");
                run.Equal(item.GetProperty("casterManaAfter").GetInt32(), result.CasterMana, "吸蓝后的施法者魔力");
                run.Equal(item.GetProperty("deducted").GetInt32(), result.Deducted);
            }

            foreach (var item in arithmetic.GetProperty("healing").EnumerateArray())
                run.Equal(item.GetProperty("amount").GetInt32(),
                    ActionHealing.Apply(37, item.GetProperty("rate").GetInt32()));

            foreach (var item in arithmetic.GetProperty("cycle").EnumerateArray())
                run.Equal(item.GetProperty("frames").GetInt32(),
                    CombatTempo.AttackCycleFrames(item.GetProperty("base").GetInt32(),
                        item.GetProperty("rate").GetInt32(), item.GetProperty("strike").GetInt32()));

            var cues = data.GetProperty("cueTargets");
            var cueCaster = Actor(cues.GetProperty("caster"));
            var cuePool = Actors(cues.GetProperty("pool"));
            var cueSlots = cues.GetProperty("slots").EnumerateArray().Select(item => (PartyBuffSlot?)new PartyBuffSlot(
                Actor(item.GetProperty("actor")), item.GetProperty("active").GetBoolean(),
                item.GetProperty("hasDisplay").GetBoolean())).ToList();
            int? HealScoreOf(string id) => id == "self" ? 90 : id == "ally-near" ? 40 : null;
            foreach (var item in cues.GetProperty("cases").EnumerateArray())
            {
                var bonus = item.TryGetProperty("rangeBonus", out var rangeBonus) ? rangeBonus.GetInt32() : 0;
                var selectedId = item.GetProperty("selected");
                var selected = selectedId.ValueKind == JsonValueKind.Null
                    ? null
                    : cuePool.FirstOrDefault(actor => actor.Id == selectedId.GetString());
                var picked = CueTargets.Resolve(item.GetProperty("target").GetString()!,
                    item.GetProperty("range").GetSingle(),
                    item.GetProperty("metric").ValueKind == JsonValueKind.Null ? null : item.GetProperty("metric").GetString(),
                    cueCaster, selected, cuePool, cueSlots, bonus, HealScoreOf);
                run.Equal(string.Join(",", item.GetProperty("targets").EnumerateArray().Select(value => value.GetString())),
                    string.Join(",", picked.Select(actor => actor.Id)),
                    $"触发项 {item.GetProperty("target").GetString()} range={item.GetProperty("range").GetInt32()}");
            }
        });
    }
}
