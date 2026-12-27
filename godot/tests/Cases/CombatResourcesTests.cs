namespace Inotia4.Domain.Tests;

using static TestData;

internal static class CombatResourcesTests
{
    public static void Register(Harness run)
    {
        run.Case("物理步：不足一毫秒的时间带入下一步，十分钟后世界和战斗时钟都没有漂移", () =>
        {
            foreach (var hz in new[] { 30, 60, 90, 120, 144 })
            {
                var clock = new PhysicsStepClock();
                var session = new Session();
                for (var step = 0; step < hz * 600; step++)
                {
                    var elapsed = clock.TakeMilliseconds(1d / hz);
                    session.Advance(elapsed);
                    session.CombatClock.Advance(elapsed);
                }
                run.Equal(600_000L, session.GameTimeMs, $"每秒 {hz} 步时的世界时间");
                run.Equal(10_000L, session.CombatTick, $"每秒 {hz} 步时的战斗帧数");
                run.Equal(0L, session.CombatClock.FractionalMs);
            }
            var partial = new PhysicsStepClock();
            run.Equal(0L, partial.TakeMilliseconds(.00075));
            run.Equal(0L, partial.TakeMilliseconds(0));
            run.Equal(1L, partial.TakeMilliseconds(.00025));
        });

        run.Case("资源默认值：成员按等级回血回魔，怪物不回血", () =>
        {
            var levelOne = CombatResources.DefaultResourceAttributes("member", 1);
            run.Equal(99, levelOne.HealthRecoveryPerPulse, "trunc((960 + 36×1) ÷ 10)");
            run.Equal(8, levelOne.ManaRecoveryPerPulse);
            run.Equal(1000, levelOne.ManaCostRate);

            var levelFifty = CombatResources.DefaultResourceAttributes("member", 50);
            run.Equal(276, levelFifty.HealthRecoveryPerPulse, "trunc((960 + 36×50) ÷ 10)");

            var monster = CombatResources.DefaultResourceAttributes("monster", 30);
            run.Equal(0, monster.HealthRecoveryPerPulse, "怪物每脉冲不回血");
            run.Equal(8, monster.ManaRecoveryPerPulse);
            run.Equal(0, monster.ManaCostRate);
        });

        run.Case("法力消耗：两个千分率相减后向零截断", () =>
        {
            run.Equal(100, CombatResources.CalculateManaCost(100, 1000, 0));
            run.Equal(80, CombatResources.CalculateManaCost(100, 800, 0));
            run.Equal(75, CombatResources.CalculateManaCost(100, 1000, 250));
            // 截断到 0 就是 0，不会因为负号变成 -0。
            run.Equal(0, CombatResources.CalculateManaCost(1, 500, 0));
        });

        run.Case("恢复脉冲：31 个逻辑帧一次，只给活着的人加", () =>
        {
            var recovery = new CombatResourceRecovery();
            IReadOnlyList<ResourceRecoveryActor> actors =
            [
                new("player", true, 1, 99, 8),
                new("dead", false, 1, 99, 8),
                new("emergency", true, 10, 0, 8, EmergencyRecovery: true),
            ];

            run.False(recovery.PulseDueAtFrame(30), "第 30 帧还不到点");
            run.True(recovery.PulseDueAtFrame(31));

            var pulses = recovery.AdvanceToFrame(31, actors);
            run.Equal(1, pulses.Count);
            run.Equal(31 * 60L, pulses[0].AtMs, "脉冲落在第 31 帧的毫秒位置");
            run.Equal(2, pulses[0].Amounts.Count, "倒地的人不进脉冲");
            run.Equal(99, pulses[0].Amounts[0].HealthAmount);
            run.Equal(30, pulses[0].Amounts[1].HealthAmount);

            run.False(recovery.PulseDueAtFrame(31), "同一帧不重复触发");
            run.True(recovery.PulseDueAtFrame(62));
        });

        run.Case("恢复脉冲：一次跨多个脉冲仍保留相位", () =>
        {
            var recovery = new CombatResourceRecovery();
            IReadOnlyList<ResourceRecoveryActor> actors = [new("player", true, 1, 99, 8)];

            var pulses = recovery.AdvanceToFrame(93, actors);
            run.Equal(3, pulses.Count, "第 31 / 62 / 93 帧各一次");
            run.Equal(31 * 60L, pulses[0].AtMs);
            run.Equal(93 * 60L, pulses[2].AtMs);
            run.False(recovery.PulseDueAtFrame(93));

            run.Throws(() => recovery.AdvanceToFrame(10, actors), "资源恢复帧无效");
        });

        run.Case("恢复脉冲：快照往返", () =>
        {
            var recovery = new CombatResourceRecovery();
            IReadOnlyList<ResourceRecoveryActor> actors = [new("player", true, 1, 99, 8)];
            recovery.AdvanceToFrame(45, actors);

            var state = recovery.CaptureState();
            run.Equal(45 * 60L, state.ElapsedMs, "推进到第 45 帧就是 2700 毫秒");
            run.Equal(61L, state.DeadlineTick, "第 31 帧之后截止帧推到 61");

            var restored = new CombatResourceRecovery();
            restored.RestoreState(state);
            run.Equal(45L, restored.CurrentTick);
            run.False(restored.PulseDueAtFrame(45));
            run.True(restored.PulseDueAtFrame(62));
        });

        run.Case("技能动作：54 个动作的站位、资源清单与逐帧索引对得上基准表", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "skill-action-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 skill-action-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var clipFrames = document.RootElement.GetProperty("clipFrames").GetInt32();
            var golden = document.RootElement.GetProperty("skills");

            var checkedSkills = 0;
            foreach (var entry in golden.EnumerateObject())
            {
                var id = entry.Name;
                var expected = entry.Value;
                var action = catalog.Skills[id].Action ?? throw new Exception($"{id} 没有解析出动作");

                run.Equal(expected.GetProperty("requiresTarget").GetBoolean(), SkillActionRules.NeedsTarget(action), $"{id} 站位需求");
                run.Equal(Join(expected.GetProperty("effectNames")), string.Join(",", SkillActionRules.SkillEffectNames(action)),
                    $"{id} 特效清单");
                run.Equal(Join(expected.GetProperty("soundNames")), string.Join(",", SkillActionRules.SkillSoundNames(action)),
                    $"{id} 音效清单");
                run.Equal(Join(expected.GetProperty("summonNames")), string.Join(",", SkillActionRules.SkillSummonNames(action)),
                    $"{id} 召唤清单");
                run.Equal(expected.GetProperty("events").GetInt32(), action.Events.Count, $"{id} 事件数");

                var frames = expected.GetProperty("eventFrames");
                if (frames.ValueKind == JsonValueKind.Null)
                {
                    run.Null(action.EventFrames, $"{id} 是连续施放动作，不该有帧索引");
                }
                else
                {
                    var pairs = frames.EnumerateArray()
                        .Select(pair => (Frame: pair[0].GetInt32(), Indices: Join(pair[1])))
                        .ToList();
                    run.Equal(pairs.Count, action.EventFrames?.Count ?? -1, $"{id} 有事件的帧数");
                    foreach (var (frame, indices) in pairs)
                    {
                        run.True(action.EventFrames!.TryGetValue(frame, out var actual), $"{id} 缺少第 {frame} 帧");
                        run.Equal(indices, string.Join(",", actual!), $"{id} 第 {frame} 帧的事件下标");
                    }
                }

                run.Equal(Join(expected.GetProperty("sequence")),
                    string.Join(",", SkillActionRules.SkillSequence(action, 1, clipFrames)), $"{id} 逻辑帧序列");
                checkedSkills += 1;
            }

            run.Equal(54, checkedSkills, "基准覆盖 54 个主动技能");
        });

        run.Case("技能动作：主角与伙伴四个朝向都能播到最后一次结算，黑暗之击不借用普攻帧数", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new Exception("缺少 public/content"));
            var checkedSkills = 0;
            foreach (var job in catalog.Classes)
            foreach (var id in job.SkillIds)
            {
                if (catalog.Skills[id].Action is null) continue;
                checkedSkills++;
                foreach (var companion in new[] { false, true })
                {
                    var skill = catalog.SkillForGrowth(id, companion);
                    var action = skill.Action ?? throw new Exception($"{id} 缺少动作");
                    foreach (var facing in new[] { "south", "west", "north", "east" })
                    for (var level = 1; level <= skill.Ranks.Count; level++)
                    {
                        var playback = new SkillPlayback(id, action, level);
                        var frames = playback.SourceFrames(job.Actor, facing);
                        run.Equal(job.Actor.Clips[$"skill-{id}-{facing}"].Frames, frames, id);
                        var duration = SkillActionRules.SkillDurationFrames(action, level, frames);
                        var events = Enumerable.Range(0, duration)
                            .SelectMany(frame => SkillActionRules.SkillPlaybackEvents(action, frame, level))
                            .OfType<UnitsEvent>().ToList();
                        var repeats = action.Repeat is null ? 1 : SkillActionRules.RepeatCount(action, level);
                        run.Equal(action.Events.OfType<UnitsEvent>().Count() * repeats, events.Count, id);
                        run.Equal(frames - 1, SkillActionRules.SkillPoseFrame(action, level, duration - 1), id);
                    }
                }
            }
            run.Equal(54, checkedSkills);

            var strike = catalog.Skills["dark-strike"].Action ?? throw new Exception("缺少黑暗之击");
            var actor = catalog.Classes.Single(job => job.Id == "dark-knight").Actor;
            var skillPlayback = new SkillPlayback("dark-strike", strike, 1);
            var port = new TestCombatPort { Target = new Combatant("target", "hostile", new Vec2(14, 0), new CollisionBox()) };
            var controller = new CombatController("caster", FakeAttack(6), port);
            run.Equal("started", controller.RequestManualSkill(skillPlayback, "target"));
            run.Null(port.PlayedAttack, "技能不能同时启动普攻");
            run.Equal(19, skillPlayback.SourceFrames(actor, port.PlayedFacing));
            port.PendingFrame?.Invoke(7);
            run.Equal(0, port.Units.Count);
            port.PendingFrame?.Invoke(8);
            run.Equal(3, port.Units.Count);
            run.Equal("target", port.Units[0].TargetId);
            run.Equal("caster", port.Units[2].TargetId);
            var unit = strike.CombatUnits?[0] as NumericUnit ?? throw new Exception("缺少直接伤害");
            run.Equal("physical", unit.Effect);
            var formula = DamageFormula.Prepare(unit, 1, new PrimaryAttributes { Strength = 10, Intelligence = 8 })
                          ?? throw new Exception("缺少伤害公式");
            run.Equal(84, DamageFormula.Resolve(formula, 20), "(20 + 10 × 1.2 + 8) × 210.5%");
        });

        run.Case("技能动作：连续施放按整次施放取事件，靶子倒下后停在整击边界", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var fixture = Path.Combine(root, "..", "godot", "tests", "data", "skill-action-output.json");
            if (!File.Exists(fixture)) { Console.WriteLine("      跳过：没有 skill-action-output.json 基准"); return; }

            var catalog = JsonSerializer.Deserialize<SkillCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
            catalog.Prepare();

            using var document = JsonDocument.Parse(File.ReadAllText(fixture));
            var golden = document.RootElement.GetProperty("skills");

            var checkedSkills = 0;
            foreach (var entry in golden.EnumerateObject())
            {
                if (!entry.Value.TryGetProperty("playback", out var playback)) continue;

                var action = catalog.Skills[entry.Name].Action!;
                var frame = 0;
                foreach (var expectedEvents in playback.EnumerateArray())
                {
                    var actual = SkillActionRules.SkillPlaybackEvents(action, frame, 1)
                        .Select(DescribeSkillEvent).ToList();
                    run.Equal(Join(expectedEvents), string.Join(",", actual), $"{entry.Name} 第 {frame} 帧的事件");
                    frame += 1;
                }

                var stop = entry.Value.GetProperty("repeatStop");
                var state = new SkillActionRules.SkillRepeatState();
                SkillActionRules.SettleSkillRepeat(action, 3, 1, false, state);
                run.Equal(stop.GetProperty("stoppedAtFrame").ValueKind == JsonValueKind.Null
                        ? null
                        : stop.GetProperty("stoppedAtFrame").GetInt32(),
                    state.StoppedAtFrame, $"{entry.Name} 停止帧");
                run.Equal(stop.GetProperty("skippedFrames").GetInt32(),
                    SkillActionRules.SkillRepeatSkippedFrames(action, 1, state), $"{entry.Name} 跳过的动画条目");
                checkedSkills += 1;
            }

            run.Equal(2, checkedSkills, "基准里有两个连续施放动作");
        });

        run.Case("主角和伙伴施放技能前检查自己的盾牌、地狱之兵和生命值", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new Exception("缺少 public/content"));
            foreach (var companion in new[] { false, true })
            {
                bool Ready(string id, int hp = 100, bool shield = false, bool summon = false)
                {
                    var action = catalog.SkillForGrowth(id, companion).Action ?? throw new Exception(id);
                    return SkillActionRules.CanSelectPartySkill(action, hp, 100, shield, summon);
                }
                foreach (var id in new[] { "shield-bash", "divine-strike" })
                {
                    run.False(Ready(id));
                    run.True(Ready(id, shield: true));
                }
                run.False(Ready("monster-s-scream"));
                run.True(Ready("monster-s-scream", summon: true));
                run.False(Ready("pain-overture", hp: 5));
                run.True(Ready("pain-overture", hp: 6));
                run.True(Ready("dark-strike", hp: 1));
            }
        });

        run.Case("技能冷却：绝对截止帧、千分率缩放与快照", () =>
        {
            long now = 0;
            var store = new CombatCooldownStore(() => now);
            var port = store.ForActor("player");

            run.True(port.IsReady("skill-a"));
            port.Start("skill-a", 100);
            run.False(port.IsReady("skill-a"));

            var snapshot = port.Snapshot();
            run.Equal(6000L, snapshot["skill-a"].RemainingMs);
            run.Equal(6000L, snapshot["skill-a"].DurationMs);

            now = 60;
            run.Equal(2400L, port.Snapshot()["skill-a"].RemainingMs, "过了一秒剩两秒");

            now = 100;
            run.True(port.IsReady("skill-a"));
            run.False(port.Snapshot().ContainsKey("skill-a"), "到点的冷却不进快照");

            port.Start("skill-b", 101, 500);
            var b = store.CaptureState().Actors.Single(actor => actor.ActorId == "player")
                .Skills.Single(skill => skill.SkillId == "skill-b");
            run.Equal(50L, b.Deadline.DurationFrames);
            run.Equal(150L, b.Deadline.ReadyFrame);

            port.Start("skill-c", 1, 0);
            run.False(store.CaptureState().Actors.Single(actor => actor.ActorId == "player")
                .Skills.Any(skill => skill.SkillId == "skill-c"));
        });

        run.Case("快捷位单独查询技能冷却，与快照一致且不会串角色", () =>
        {
            long now = 12;
            var store = new CombatCooldownStore(() => now);
            var port = store.ForActor("player");
            port.Start("fire", 30);
            var saved = store.CaptureState();
            now += 7;
            run.Equal(port.Snapshot()["fire"], store.ActiveCooldown("player", "fire"));
            run.True(store.ActiveCooldown("ally", "fire") is null);
            store.SetFree("player", true);
            run.True(store.ActiveCooldown("player", "fire") is null);
            store.SetFree("player", false);
            port.Reset();
            run.True(store.ActiveCooldown("player", "fire") is null);
            store.RestoreState(saved);
            run.Equal(port.Snapshot()["fire"], store.ActiveCooldown("player", "fire"));
            now = 42;
            run.True(store.ActiveCooldown("player", "fire") is null);
        });

        run.Case("技能冷却：GM 无冷却开关不写快照，快照往返保留截止帧", () =>
        {
            long now = 10;
            var store = new CombatCooldownStore(() => now);
            var port = store.ForActor("player");
            port.Start("skill-a", 30);

            store.SetFree("player", true);
            run.True(port.IsReady("skill-a"), "无冷却开关打开后一律就绪");
            run.Equal(0, port.Snapshot().Count, "无冷却的角色不写快照");
            store.SetFree("player", false);
            run.False(port.IsReady("skill-a"), "关掉开关后旧的冷却还在");

            port.Start("skill-b", 30);
            var captured = store.CaptureState();

            // 清冷却保留开关：复活流程不该顺手关掉调试开关。
            store.SetFree("player", true);
            port.Reset();
            run.True(port.IsReady("skill-b"));
            run.True(store.IsFree("player"), "重置不动调试开关");
            store.SetFree("player", false);

            var restored = new CombatCooldownStore(() => now);
            restored.RestoreState(captured);
            var restoredPort = restored.ForActor("player");
            run.False(restoredPort.IsReady("skill-a"), "快照往返保留截止帧");
            run.False(restoredPort.IsReady("skill-b"));

            restored.RemoveActor("player");
            run.True(restoredPort.IsReady("skill-b"), "角色离队后冷却一起清掉");
        });

        run.Case("会话：战斗时钟、技能冷却与恢复相位随存档往返", () =>
        {
            var root = FindContentRoot();
            if (root is null)
            {
                Console.WriteLine("      跳过：没找到 public/content");
                return;
            }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);

            Session NewSession(BattleCharacter card)
            {
                var journal = new QuestJournal();
                var result = new Session { Bag = card.Bag, Hero = card, Journal = journal };
                return result;
            }

            var session = NewSession(hero);
            // 100 毫秒 = 1 帧 + 40 毫秒余数；余数必须跟着存档走，否则读档后每次推进都白送一点。
            session.AdvanceCombatFrames(100, _ => true);
            run.Equal(1L, session.CombatTick);
            run.Equal(40L, session.CombatClock.FractionalMs);

            var halting = NewSession(new BattleCharacter("dark-knight", stats, items));
            halting.AdvanceCombatFrames(100, _ => false);
            run.Equal(1L, halting.CombatTick, "第一帧之后被叫停");
            run.Equal(0L, halting.CombatClock.FractionalMs, "停下时不再累积余数");

            session.Cooldowns.ForActor("player").Start("skill-a", 30);
            session.ResourceRecovery.AdvanceToFrame(session.CombatTick, []);

            var json = JsonSerializer.Serialize(session.CaptureState(), SaveGameStore.JsonOptions);
            var snapshot = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;

            var restoredHero = new BattleCharacter("dark-knight", stats, items);
            var restored = NewSession(restoredHero);
            restored.RestoreState(snapshot);

            run.Equal(1L, restored.CombatTick, "时钟帧号跟着存档回来");
            run.Equal(40L, restored.CombatClock.FractionalMs, "不足一帧的余数也要回来");
            run.Equal(1800L, restored.Cooldowns.ForActor("player").Snapshot()["skill-a"].RemainingMs,
                "读档后技能该还在冷却里");
            run.Equal(60L, restored.ResourceRecovery.CaptureState().ElapsedMs, "恢复时钟对齐到整帧");
            run.Equal(session.ResourceRecovery.CaptureState().DeadlineTick,
                restored.ResourceRecovery.CaptureState().DeadlineTick, "脉冲相位不变");

            snapshot.CombatClock = null;
            snapshot.Cooldowns = null;
            snapshot.ResourceRecovery = new CombatResourceRecoveryState { ElapsedMs = 3000, DeadlineTick = 10 };
            var fromLegacy = NewSession(new BattleCharacter("dark-knight", stats, items));
            fromLegacy.RestoreState(snapshot);
            run.Equal(50L, fromLegacy.CombatTick, "3000 毫秒折算成 50 帧");
            run.Equal(0L, fromLegacy.CombatClock.FractionalMs);
            run.Equal(3000L, fromLegacy.ResourceRecovery.CaptureState().ElapsedMs);
            run.Equal(0, fromLegacy.Cooldowns.CaptureState().Actors.Count, "旧档没有冷却记录");
        });
    }
}
