namespace Inotia4.Domain.Tests;

using static TestData;

internal static class ReactionsTests
{
    public static void Register(Harness run)
    {
        run.Case("战斗控制器：技能扣蓝、先占冷却，单元按触发项落到目标身上", () =>
        {
            var action = new SkillAction
            {
                CooldownFrames = 90,
                ApproachDistanceUnits = 4,
                SearchRadiusPx = 200,
                CombatUnits = [new SimpleCombatUnit { Effect = "visual" }],
                Events =
                [
                    new UnitsEvent
                    {
                        Frame = 2,
                        Cues = [new SkillEffectCue { Target = "current", TargetRangePx = 32 }],
                    },
                ],
            };
            var skill = new SkillPlayback("dark-strike", action, 1, 30);
            var store = new CombatCooldownStore(() => 0);
            var port = new TestCombatPort { Store = store, Mana = 100 };
            port.Target = new Combatant("player", "player", new Vec2(20, 0), new CollisionBox(), "south");
            var controller = new CombatController("caster", null, port);

            run.Equal("started", controller.Request(skill, "player"));
            run.Equal(30, port.Spent, "起手就扣蓝");
            run.False(store.ForActor("caster").IsReady("dark-strike"), "起手就占冷却");

            port.PendingFrame?.Invoke(2);
            run.Equal(1, port.Units.Count, "第 2 帧派发一次单元");
            run.Equal("player", port.Units[0].TargetId);
            run.Equal("dark-strike", port.Units[0].Skill.Id);

            port.PendingComplete?.Invoke();
            run.Equal(CombatState.Idle, controller.State);
            run.Equal("cooldown", controller.Request(skill, "player"));
        });

        run.Case("完美配合、战斗本能和不屈意志只清受益者的全部技能冷却", () =>
        {
            var store = new CombatCooldownStore(() => 0);
            var runtime = new CombatRuntime(() => 0);
            var actor = store.ForActor("caster");
            var other = store.ForActor("other");
            runtime.RegisterActor("caster", new CombatController("caster", null, new TestCombatPort { Store = store }));
            other.Start("dark-strike", 45);
            SkillReaction[] learned = [new CleverFellowReaction { ChanceThreshold = 1000 }];
            foreach (var reaction in new SkillReactionEvent[]
                     {
                         new SummonPhysicalSuccessEvent { OwnerId = "caster" },
                         new PhysicalInstinctEvent { OwnerId = "caster", ChanceThreshold = 1000 },
                         new PhysicalDefenseInstinctEvent { OwnerId = "caster", Outcome = "miss", ChanceThreshold = 1000 },
                     })
            {
                actor.Start("dark-strike", 45);
                actor.Start("dark-attack", 90);
                var command = SkillReactions.Resolve(learned, reaction, new ReactionPorts(1234, false)).Single();
                runtime.ResetSkillCooldowns(((ResetReactionCooldownsCommand)command).TargetId);
                run.Equal(0, actor.Snapshot().Count, reaction.Kind);
                run.False(other.IsReady("dark-strike"), reaction.Kind);
            }
        });

        run.Case("效果解释器：物理单元走命中结算，无敌只挡血量不挡其它单元", () =>
        {
            var conditions = new CombatConditions();
            var port = new TestEffectPort(conditions);
            var executor = new CombatEffectExecutor(port);

            var action = new SkillAction
            {
                CooldownFrames = 0,
                ApproachDistanceUnits = 4,
                SearchRadiusPx = 100,
                CombatUnits =
                [
                    new NumericUnit
                    {
                        Effect = "physical",
                        Source = "physicalAttack",
                        Ranks = [new DamageRank { FixedAddition = 10 }],
                    },
                ],
            };
            var skill = new SkillPlayback("test-strike", action, 1);

            var result = executor.Execute(new SkillUnitHit
            {
                CasterId = "caster", Skill = skill, CueIndex = 0, TargetId = "enemy",
            });
            run.Equal(SkillUnitOutcome.Success, result);
            run.Equal(1, port.Hits.Count);
            run.Equal(HitKind.Hit, port.Hits[0].Kind);
            run.Equal(10, port.Hits[0].Damage);

            conditions.SetInvincible("enemy", true);
            var blocked = executor.Execute(new SkillUnitHit
            {
                CasterId = "caster", Skill = skill, CueIndex = 0, TargetId = "enemy",
            });
            run.Equal(SkillUnitOutcome.Failure, blocked);
            run.Equal(1, port.Shown.Count, "挡下来的那一下也要给表现层一个 0 伤害");
            run.Equal(0, port.Shown[0].Damage);

            run.Equal(SkillUnitOutcome.Skipped, executor.Execute(new SkillUnitHit
            {
                CasterId = "caster", Skill = skill, CueIndex = 0, TargetId = "gone",
            }));
            run.Equal(SkillUnitOutcome.Failure, executor.Execute(new SkillUnitHit
            {
                CasterId = "gone", Skill = skill, CueIndex = 0, TargetId = "enemy",
            }));
        });

        run.Case("圣徒之牺牲先分担伤害，祭司只对自己分到的部分计算抗性", () =>
        {
            var priest = new Fighter { PhysicalResistance = 200, MagicResistance = 500 };
            var critical = new HitResult(HitKind.Critical, 101);
            var physical = HitResolver.HolySacrifice(critical, "physical", 275, priest);
            run.Equal(new HitResult(HitKind.Critical, 74), physical.TargetHit);
            run.Equal(21, physical.ProtectorDamage, "先分担 27 点，再减免 20%");

            var magic = HitResolver.HolySacrifice(critical, "magic", 241, priest);
            run.Equal(new HitResult(HitKind.Critical, 77), magic.TargetHit);
            run.Equal(12, magic.ProtectorDamage, "伙伴祭司分担 24 点，再减免 50%");
            foreach (var rate in new[] { 0, 1, 1000 })
                run.Equal((critical, 0), HitResolver.HolySacrifice(critical, "physical", rate, priest),
                    "分担不足一点或超过可分担值时保留原伤害");
        });

        run.Case("圣徒之牺牲对技能命中只结算一次，队友只承受分担后的余量", () =>
        {
            var transferred = new List<int>();
            var port = new TestEffectPort(new CombatConditions())
            {
                ResolveReactions = (hit, kind) =>
                {
                    var split = HitResolver.HolySacrifice(hit, kind, 275, new Fighter());
                    transferred.Add(split.ProtectorDamage);
                    return split.TargetHit;
                },
            };
            var action = new SkillAction
            {
                CooldownFrames = 0,
                ApproachDistanceUnits = 4,
                SearchRadiusPx = 100,
                CombatUnits = [new NumericUnit
                {
                    Effect = "magic", Ranks = [new DamageRank { FixedAddition = 100 }],
                }],
            };
            var result = new CombatEffectExecutor(port).Execute(new SkillUnitHit
            {
                CasterId = "caster", TargetId = "enemy", CueIndex = 0, Skill = new SkillPlayback("test", action, 1),
            });
            run.Equal(SkillUnitOutcome.Success, result);
            run.Equal(27, transferred.Single());
            run.Equal(73, port.Hits.Single().Damage);
        });

        run.Case("伙伴追击使用自己的地狱之落雷和天之怒雷，未学天之怒雷时不触发", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }
            var catalog = ReadSkills(root);
            var learned = new SkillLoadout();
            learned.Levels["lightning-of-hell"] = 1;
            var warlock = new FollowUpProbe(catalog, "warlock", learned);
            CombatFollowUps.Run("lightning-of-hell", "ally", "enemy", warlock);
            warlock.Runtime.Step(1);
            var bolt = warlock.Hits.Single();
            run.Equal("ally", bolt.Caster);
            run.Equal("enemy", bolt.Target);
            run.True(ReferenceEquals(catalog.Skills["lightning-of-hell"].Companion?.FollowUpAction, bolt.Action));

            learned = new SkillLoadout();
            learned.Levels["god-of-justice"] = 1;
            var priest = new FollowUpProbe(catalog, "priest", learned);
            CombatFollowUps.Run("god-of-justice", "ally", "enemy", priest);
            run.True(priest.Runtime.Idle);
            run.Equal(0, priest.Hits.Count);
            learned.Levels["celestial-lightning"] = 3;
            CombatFollowUps.Run("god-of-justice", "ally", "enemy", priest);
            for (var frame = 1; frame <= 8; frame++) priest.Runtime.Step(frame);
            var strike = priest.Hits.Single();
            run.Equal("celestial-lightning", strike.Skill);
            run.Equal(3, strike.Level);
            run.True(ReferenceEquals(catalog.Skills[strike.Skill].Companion?.Action, strike.Action));
        });

        run.Case("技能反应：22 门技能的特效清单对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }
            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "reactions-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 reactions-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var effects = document.RootElement.GetProperty("effects");
            var checkedSkills = 0;
            foreach (var entry in effects.EnumerateObject())
            {
                var skill = catalog.Skills[entry.Name];
                var expected = entry.Value.EnumerateArray().Select(item => item.GetString()!).ToList();
                var actual = SkillReactions.Effects(skill).ToList();
                run.Equal(string.Join(",", expected), string.Join(",", actual), $"{entry.Name} 特效清单");
                checkedSkills += 1;
            }

            run.Equal(22, checkedSkills, "基准覆盖 22 门带反应的技能");
        });

        run.Case("技能反应：六个职业的已学反应对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }
            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "reactions-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 reactions-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var checkedClasses = 0;
            foreach (var entry in document.RootElement.GetProperty("learned").EnumerateArray())
            {
                var classId = entry.GetProperty("classId").GetString()!;
                var loadout = new SkillLoadout();
                foreach (var id in entry.GetProperty("skills").EnumerateArray())
                    loadout.Levels[id.GetString()!] = 3;

                var kinds = SkillReactions.LearnedReactions(catalog, classId, loadout)
                    .Select(reaction => reaction.Kind);
                var expected = entry.GetProperty("kinds").EnumerateArray().Select(item => item.GetString()!);
                run.Equal(string.Join(",", expected), string.Join(",", kinds), $"{classId} 已学反应");
                checkedClasses += 1;
            }

            run.Equal(6, checkedClasses, "基准覆盖 6 个职业");
        });

        run.Case("技能反应：26 个事件阶段逐条对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }
            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "reactions-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 reactions-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var checkedCases = 0;
            foreach (var entry in document.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = entry.GetProperty("name").GetString()!;
                var skill = catalog.Skills[entry.GetProperty("skillId").GetString()!];
                var reactions = skill.ReactionsByRank![entry.GetProperty("rank").GetInt32()]!;
                var seed = (uint)entry.GetProperty("seed").GetInt32();
                var ports = new ReactionPorts(seed, entry.GetProperty("noLearnedBuff").GetBoolean());
                var reactionEvent = BuildSkillReactionEvent(entry.GetProperty("event"));

                var actual = SkillReactions.Resolve(reactions, reactionEvent, ports)
                    .Select(item => CanonicalAny(item)).ToList();
                var expected = entry.GetProperty("commands").EnumerateArray()
                    .Select(item => CanonicalAny(item)).ToList();

                run.Equal(string.Join(" | ", expected), string.Join(" | ", actual), name);
                checkedCases += 1;
            }

            run.Equal(26, checkedCases, "基准覆盖 26 条事件用例");
        });

        run.Case("技能反应：嗜血的顺序是「先恢复、再读回魔」", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }
            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "reactions-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 reactions-output.json 基准"); return; }

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var checkedCases = 0;
            foreach (var entry in document.RootElement.GetProperty("bloodThirst").EnumerateArray())
            {
                var random = new Mulberry32((uint)entry.GetProperty("seed").GetInt32());
                var lifeDrain = entry.GetProperty("lifeDrain").GetInt32();
                var mana = entry.GetProperty("mana").GetInt32();
                var commands = new List<SkillReactionCommand>();

                SkillReactions.ExecuteBloodThirst(new BloodThirstEvent
                {
                    OwnerId = "owner",
                    OpponentId = "opponent",
                    DamageKind = "physical",
                    Outcome = "hit",
                    HitDamage = entry.GetProperty("hitDamage").GetInt32(),
                    ChanceThreshold = entry.GetProperty("chanceThreshold").GetInt32(),
                }, random.Next, () => lifeDrain, () => mana, commands.Add);

                var expected = entry.GetProperty("commands").EnumerateArray().Select(item => CanonicalAny(item)).ToList();
                run.Equal(string.Join(" | ", expected), string.Join(" | ", commands.Select(item => CanonicalAny(item))),
                    $"嗜血 {lifeDrain}/{mana}");
                checkedCases += 1;
            }

            run.Equal(4, checkedCases, "基准覆盖 4 条嗜血用例");
        });

        run.Case("增益反应：真实增益上的六种反应对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }
            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "reactions-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 reactions-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var checkedCases = 0;
            foreach (var entry in document.RootElement.GetProperty("buffReactions").EnumerateArray())
            {
                var key = entry.GetProperty("buffId").GetString()!;
                var parts = key.Split('#');
                var skill = catalog.Skills[parts[0]];
                var unitIndex = int.Parse(parts[1].Split('@')[0]);
                var rankIndex = int.Parse(parts[1].Split('@')[1]);
                var unit = (BuffCombatUnit)skill.Action!.CombatUnits![unitIndex];
                var reactions = unit.Ranks[rankIndex].Effect.Reactions!;

                var reactionEvent = BuildBuffReactionEvent(entry.GetProperty("event"));
                var actual = BuffReactions.Resolve(reactions, reactionEvent).Select(item => CanonicalAny(item)).ToList();
                var expected = entry.GetProperty("commands").EnumerateArray().Select(item => CanonicalAny(item)).ToList();

                run.Equal(string.Join(" | ", expected), string.Join(" | ", actual),
                    $"{key} {entry.GetProperty("reactionKind").GetString()}");
                checkedCases += 1;
            }

            run.True(checkedCases >= 60, $"基准覆盖整套增益反应（实际 {checkedCases} 条）");
        });

        run.Case("战斗运行时：定时任务按帧到点，同帧按登记次序", () =>
        {
            long frame = 100;
            var runtime = new CombatRuntime(() => frame);
            var log = new List<string>();

            runtime.Schedule("a", 2, () => log.Add("late"));
            runtime.Schedule("a", 0, () => log.Add("first"));
            runtime.Schedule("a", 0, () => log.Add("second"));

            frame += 1;
            runtime.Step(frame);
            run.Equal("first,second", string.Join(",", log), "第 1 帧只跑到点的任务");

            frame += 1;
            runtime.Step(frame);
            run.Equal("first,second,late", string.Join(",", log), "第 2 帧补上延迟两帧那条");

            run.True(runtime.Idle, "跑完就没有在途内容");
            run.Equal(0, runtime.PendingCount, "待执行数归零");

            // 取消回调在到点之前就不该再执行。
            var cancelled = runtime.Schedule("a", 1, () => log.Add("never"));
            cancelled();
            frame += 1;
            runtime.Step(frame);
            run.False(log.Contains("never"), "取消过的任务不执行");

            var threw = false;
            try { runtime.Step(frame + 2); } catch (InvalidOperationException) { threw = true; }
            run.True(threw, "必须逐逻辑帧推进");
        });

        run.Case("战斗运行时：动作逐帧推进、周期末收尾", () =>
        {
            long frame = 0;
            var runtime = new CombatRuntime(() => frame);
            var definition = new BasicAttackDefinition
            {
                CycleFrames = 6,
                FrameDurationMs = CombatClock.LogicFrameMs,
                StrikeFrame = 2,
                Timing = "fixed-animation",
            };
            var attack = new ResolvedBasicAttack
            {
                Definition = definition,
                EffectiveCycleFrames = 6,
                DurationMs = 360,
                Clips = new Dictionary<string, string>(),
                Sequence = new Dictionary<string, int[]>(),
            };
            var action = new CombatAction
            {
                Caster = new Combatant("hero", "player", Vec2.Zero, new CollisionBox()),
                Facing = "south",
                BasicAttack = attack,
                GetAttackSpeedRate = () => 0,
            };

            var frames = new List<int>();
            var completed = 0;
            runtime.Play(action, new ActionTiming(6, CombatClock.LogicFrameMs), frames.Add, () => completed += 1);

            frame += 1;
            runtime.Step(frame);
            run.Equal("1", string.Join(",", frames), "第 1 帧推进到 1");

            run.True(runtime.HasPendingBasicStrike("hero"), "出手帧还没到，仍算有待落的普攻");
            while (frames.Count < 5)
            {
                frame += 1;
                runtime.Step(frame);
            }

            run.Equal("1,2,3,4,5", string.Join(",", frames), "推进到第 5 帧");
            run.False(runtime.HasPendingBasicStrike("hero"), "过了出手帧就不算待落");

            frame += 1;
            runtime.Step(frame);
            run.Equal(1, completed, "周期末收尾一次");
            run.True(runtime.Idle, "收尾后没有在途动作");

            run.False(frames.Contains(0), "第 0 帧不由运行时派发");
        });

        run.Case("战斗运行时：在途攻击逐段推进并在抵达时回调", () =>
        {
            long frame = 0;
            var runtime = new CombatRuntime(() => frame);
            var target = new Combatant("enemy", "enemy", new Vec2(0, 0), new CollisionBox());
            var port = new FlightRecorder(() => target);

            var arrived = 0;
            runtime.Fly(new FlightRequest
            {
                OwnerId = "hero",
                Effect = "arrow",
                Position = new Vec2(0, 0),
                TargetId = "enemy",
                Kind = "trace",
                StepDistancePx = 4,
                StepDurationMs = CombatClock.LogicFrameMs,
            }, port, _ => arrived += 1);

            run.Equal(1, port.Events.OfType<FlightStartEvent>().Count(), "先发一条起步");
            run.True(port.Events.OfType<FlightStepEvent>().Any(), "立刻走第一段");

            for (var index = 0; index < 40 && arrived == 0; index += 1)
            {
                frame += 1;
                runtime.Step(frame);
            }

            run.Equal(1, arrived, "抵达时回调一次");
            run.True(port.Events.OfType<FlightEndEvent>().Any(), "收尾事件");

            var live = true;
            var port2 = new FlightRecorder(() => live ? target : null);
            var arrived2 = 0;
            runtime.Fly(new FlightRequest
            {
                OwnerId = "hero",
                Effect = "arrow",
                Position = new Vec2(0, 0),
                TargetId = "enemy",
                Kind = "trace",
                StepDistancePx = 4,
                StepDurationMs = CombatClock.LogicFrameMs,
            }, port2, _ => arrived2 += 1);
            live = false;
            frame += 1;
            runtime.Step(frame);
            for (var index = 0; index < 40 && !port2.Events.OfType<FlightEndEvent>().Any(); index += 1)
            {
                frame += 1;
                runtime.Step(frame);
            }

            run.Equal(0, arrived2, "目标没了不算抵达");
            run.True(port2.Events.OfType<FlightEndEvent>().Any(), "目标消失也要收尾");
        });

        run.Case("战斗运行时：原地过渡到点落位，暂停冻结全部内容", () =>
        {
            long frame = 0;
            var runtime = new CombatRuntime(() => frame);
            var target = new Combatant("enemy", "enemy", new Vec2(32, 16), new CollisionBox());
            var port = new TransitionRecorder(() => target);

            Vec2? landed = null;
            runtime.Transition("hero", new SkillTransition
            {
                Kind = "stationary",
                SwitchFrame = 2,
                StepDistancePx = 8,
                OffsetX = 0,
                OffsetY = 0,
            }, target, new Vec2(0, 0), port, spot => landed = spot);

            run.Null(landed, "切换帧没到不落位");
            frame += 1;
            runtime.Step(frame);
            run.Null(landed, "第 1 帧仍不落位");
            frame += 1;
            runtime.Step(frame);
            run.Equal("32,16", $"{landed!.Value.X},{landed.Value.Y}", "到切换帧落在目标身上");

            runtime.SetPaused("control", true);
            run.True(runtime.Paused, "有主就暂停");
            run.Equal("control", string.Join(",", runtime.PauseOwners), "暂停人名单");

            // 暂停期间调用方本来就不该推进（推进见到暂停直接返回、也不动帧号），
            // 所以这里只验证「任务挂着不动」。
            var ran = false;
            runtime.Schedule("hero", 0, () => ran = true);
            run.False(ran, "暂停期间任务不执行");
            run.Equal(1, runtime.PendingCount, "暂停期间任务留在队列里");

            runtime.SetPaused("control", false);
            frame += 1;
            runtime.Step(frame);
            run.True(ran, "解除暂停后补上");
        });

        string CanonicalAny(object value) => value switch
        {
            SkillReactionCommand skill => CanonicalSkill(skill),
            BuffReactionCommand buff => CanonicalBuff(buff),
            JsonElement json => CanonicalJson(json),
            _ => throw new Exception($"未处理的命令对象：{value.GetType().Name}"),
        };

        SkillReactionEvent BuildSkillReactionEvent(JsonElement item)
        {
            string Text(string name, string fallback = "") =>
                item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()! : fallback;
            int Number(string name) =>
                item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
                    ? value.GetInt32() : 0;
            bool Flag(string name) =>
                item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

            var kind = Text("kind");
            var owner = Text("ownerId");
            var opponent = Text("opponentId");
            var damage = Text("damageKind", "physical");
            var outcome = Text("outcome", "hit");

            return kind switch
            {
                "attack-success" => new AttackSuccessEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    HitDamage = Number("hitDamage"), OtherLifeDrainPerThousand = Number("otherLifeDrainPerThousand"),
                },
                "physical-attack-effects" => new PhysicalAttackEffectsEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    ArmorBreakChance = Number("armorBreakChance"),
                },
                "physical-revenge" => new PhysicalRevengeEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    ChanceThreshold = Number("chanceThreshold"),
                },
                "physical-instinct" => new PhysicalInstinctEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    ChanceThreshold = Number("chanceThreshold"), MainHandTwoHanded = Flag("mainHandTwoHanded"),
                },
                "physical-defense-instinct" => new PhysicalDefenseInstinctEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    ChanceThreshold = Number("chanceThreshold"),
                },
                "physical-flare" => new PhysicalFlareEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    Hand = item.TryGetProperty("hand", out _) ? Text("hand") : null,
                },
                "blood-thirst" => new BloodThirstEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    HitDamage = Number("hitDamage"), ChanceThreshold = Number("chanceThreshold"),
                },
                "attack-effects" => new AttackEffectsEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    ActionId = Text("actionId"), HasMoltenArmor = Flag("hasMoltenArmor"),
                },
                "summon-attack-success" => new SummonAttackSuccessEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                },
                "summon-physical-success" => new SummonPhysicalSuccessEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                },
                "physical-block" => new PhysicalBlockEvent { OwnerId = owner },
                "molten-reflection-completed" => new MoltenReflectionCompletedEvent
                {
                    OwnerId = owner, OpponentId = opponent,
                },
                "physical-hit-received" => new PhysicalHitReceivedEvent { OwnerId = owner },
                "blood-revenge" => new BloodRevengeEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                },
                "action-stealth-break" => new ActionStealthBreakEvent { OwnerId = owner },
                "direct-heal-accepted" => new DirectHealAcceptedEvent
                {
                    OwnerId = owner, TargetId = Text("targetId"),
                },
                "skill-attack-success" => new SkillAttackSuccessEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                },
                _ => throw new Exception($"基准里有未知的事件种类：{kind}"),
            };
        }

        BuffReactionEvent BuildBuffReactionEvent(JsonElement item)
        {
            string Text(string name, string fallback = "") =>
                item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()! : fallback;
            int Number(string name) =>
                item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
                    ? value.GetInt32() : 0;

            var kind = Text("kind");
            var owner = Text("ownerId");
            var opponent = Text("opponentId");
            var damage = Text("damageKind", "physical");
            var outcome = Text("outcome", "hit");

            return kind switch
            {
                "physical-avoidance" => new PhysicalAvoidanceEvent
                {
                    OwnerId = owner, DamageKind = damage, Outcome = outcome,
                },
                "physical-success" => new PhysicalSuccessEvent
                {
                    OwnerId = owner, DamageKind = damage, Outcome = outcome,
                },
                "weapon-block-counter" => new WeaponBlockCounterEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                },
                "weapon-block-stun" => new WeaponBlockStunEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                },
                "physical-success-party" => new PhysicalSuccessPartyEvent
                {
                    OwnerId = owner, DamageKind = damage, Outcome = outcome,
                    PartyIds = item.GetProperty("partyIds").EnumerateArray().Select(entry => entry.GetString()!).ToList(),
                },
                "physical-success-threat" => new PhysicalSuccessThreatEvent
                {
                    OwnerId = owner, OpponentId = opponent, DamageKind = damage, Outcome = outcome,
                    HitDamage = Number("hitDamage"),
                },
                _ => throw new Exception($"基准里有未知的增益事件种类：{kind}"),
            };
        }

        string CanonicalSkill(SkillReactionCommand command) => command switch
        {
            ApplyReactionBuffCommand buff => $"apply-buff|{buff.SourceId}|{buff.TargetId}|{buff.Buff.Key}",
            ApplyPartyBuffCommand party => $"apply-party-buff|{party.SourceId}|{party.Buff.Key}",
            PlayReactionEffectCommand play => $"play-effect|{play.TargetId}|{play.Effect}",
            RestoreReactionHealthCommand health => $"restore-health|{health.TargetId}|{health.Amount}",
            RestoreReactionManaCommand mana => $"restore-mana|{mana.TargetId}|{mana.Amount}",
            ResetReactionCooldownsCommand reset => $"reset-skill-cooldowns|{reset.TargetId}",
            _ => throw new Exception($"未处理的反应命令：{command.Kind}"),
        };

        string CanonicalBuff(BuffReactionCommand command) => command switch
        {
            ApplyBuffReactionCommand buff => $"apply-buff|{buff.SourceId}|{buff.TargetId}|{buff.Buff.Key}",
            RestoreBuffManaCommand mana => $"restore-mana|{mana.TargetId}|{mana.Amount}",
            PlayBuffReactionEffectCommand play => $"play-effect|{play.TargetId}|{play.Effect}",
            RedistributeThreatCommand threat => $"redistribute-threat|{threat.SourceId}|{threat.TargetId}|{threat.Damage}",
            ApplyBuffStateCommand state =>
                $"apply-state|{state.AttributeOwner}|{state.TargetId}|{state.State}|{state.DurationAttribute}",
            _ => throw new Exception($"未处理的增益命令：{command.Kind}"),
        };

        string CanonicalJson(JsonElement item)
        {
            var kind = item.GetProperty("kind").GetString()!;
            string Text(string name) =>
                item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
            int Number(string name) =>
                item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

            return kind switch
            {
                "apply-buff" => $"apply-buff|{Text("sourceId")}|{Text("targetId")}|{Text("buffKey")}",
                "apply-party-buff" => $"apply-party-buff|{Text("sourceId")}|{Text("buffKey")}",
                "play-effect" => $"play-effect|{Text("targetId")}|{Text("effect")}",
                "restore-health" => $"restore-health|{Text("targetId")}|{Number("amount")}",
                "restore-mana" => $"restore-mana|{Text("targetId")}|{Number("amount")}",
                "reset-skill-cooldowns" => $"reset-skill-cooldowns|{Text("targetId")}",
                "redistribute-threat" => $"redistribute-threat|{Text("sourceId")}|{Text("targetId")}|{Number("damage")}",
                "apply-state" =>
                    $"apply-state|{Text("attributeOwner")}|{Text("targetId")}|{Text("state")}|{Text("durationAttribute")}",
                _ => throw new Exception($"基准里有未知的命令种类：{kind}"),
            };
        }
    }
}
