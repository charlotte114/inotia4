namespace Inotia4.Domain.Tests;

using static TestData;

internal static class EnemyAiTests
{
    public static void Register(Harness run)
    {
        run.Case("仇恨算式：减率、近身与远程权重、治疗与状态", () =>
        {
            run.Equal(75, ThreatLedger.ReduceThreat(100, 250));
            run.Equal(100, ThreatLedger.ReduceThreat(100));

            run.Equal(100, ThreatLedger.CalculateDamageThreat(100, 10));
            run.Equal(80, ThreatLedger.CalculateDamageThreat(100, 31));
            run.Equal(0, ThreatLedger.CalculateDamageThreat(0, 10));

            run.Equal(20, ThreatLedger.CalculateHealingThreat(1000, 10));
            run.Equal(15, ThreatLedger.CalculateHealingThreat(1000, 31));

            run.Equal(100, ThreatLedger.CalculateStateThreat(50));
            // 先按技能的仇恨倍率换算，再扣除装备带来的减免。
            run.Equal(120, ThreatLedger.ReduceThreat(ThreatLedger.CalculateDamageThreat(100, 10, 1500), 200));
            run.Equal(24, ThreatLedger.ReduceThreat(ThreatLedger.CalculateHealingThreat(1000, 10, 1500), 200));
            run.Equal(120, ThreatLedger.ReduceThreat(ThreatLedger.CalculateStateThreat(50, 1500), 200));
        });

        run.Case("仇恨账本：新增、抬分、切换阈值与清空", () =>
        {
            var ledger = new ThreatLedger();
            run.True(ledger.Add("enemy-1", "player", 100, 3));
            run.Equal(100, ledger.Score("enemy-1", "player"));

            ledger.Add("enemy-1", "ally", 105, 4);
            run.Equal("player", ledger.Select("enemy-1", "player", _ => true));

            ledger.Add("enemy-1", "ally", 120, 5);
            run.Equal("ally", ledger.Select("enemy-1", "player", _ => true));

            run.False(ledger.RaiseTo("enemy-1", "ally", 50, 9));
            run.True(ledger.RaiseTo("enemy-1", "ally", 400, 10));
            run.Equal(400, ledger.Score("enemy-1", "ally"));

            ledger.Add("enemy-1", "taunter", 500, 11);
            ledger.Add("enemy-1", "rival", 900, 12);
            run.True(ledger.ClampCompetitors("enemy-1", "taunter", _ => true));
            run.Equal(400, ledger.Score("enemy-1", "rival"));
            run.Equal(500, ledger.Score("enemy-1", "taunter"));

            ledger.ClearOwner("enemy-1");
            run.True(ledger.Score("enemy-1", "player") is null);
        });

        run.Case("仇恨账本：越距衰减、来源门与快照校验", () =>
        {
            var ledger = new ThreatLedger();
            ledger.Add("enemy-1", "player", 100, 1);
            ledger.Add("enemy-1", "near", 3, 1);

            ledger.Decay((_, _) => true);
            run.Equal(40, ledger.Score("enemy-1", "player"));
            run.True(ledger.Score("enemy-1", "near") is null);

            run.False(ledger.Add("enemy-1", "other", 10, 2, new ThreatAdditionRules(AllowedSourceId: "player")));
            run.True(ledger.Score("enemy-1", "other") is null);

            var snapshot = ledger.CaptureState();
            var restored = new ThreatLedger();
            restored.RestoreState(snapshot);
            run.Equal(40, restored.Score("enemy-1", "player"));

            var duplicated = new ThreatLedgerState
            {
                Entries =
                [
                    new ThreatEntry { OwnerId = "a", SourceId = "b", Score = 1, UpdatedTick = 0 },
                    new ThreatEntry { OwnerId = "a", SourceId = "b", Score = 2, UpdatedTick = 0 },
                ],
            };
            run.Throws(() => restored.RestoreState(duplicated), "仇恨快照包含重复来源");
        });

        run.Case("仇恨系统：发现只记一次，按存在权重建账", () =>
        {
            var port = new TestThreatPort();
            port.Add("enemy-1", "enemy", level: 10);
            port.Add("player", "player", role: CombatThreatRole.Player);
            var threat = port.System;

            threat.Notice("enemy-1", "player");
            run.Equal(20, port.LedgerScore("enemy-1", "player"));
            run.Equal("player", threat.Select("enemy-1", null));

            threat.Notice("enemy-1", "player");
            run.Equal(20, port.LedgerScore("enemy-1", "player"));

            port.Add("player", "player", role: CombatThreatRole.Player, active: false);
            run.True(threat.Select("enemy-1", null) is null);
        });

        run.Case("仇恨系统：伤害记账与召唤物登场抢仇恨", () =>
        {
            var port = new TestThreatPort();
            port.Add("enemy-1", "enemy", level: 10, position: new Vec2(0, 0));
            port.Add("player", "player", position: new Vec2(40, 0));
            port.Add("summon", "player", role: CombatThreatRole.Summon, position: new Vec2(40, 0));
            var threat = port.System;

            threat.Notice("enemy-1", "player");
            var before = port.LedgerScore("enemy-1", "player") ?? 0;
            threat.Damage("player", "enemy-1", 100);
            run.Equal(before + 100, port.LedgerScore("enemy-1", "player"));

            threat.Notice("enemy-1", "summon");
            var summonScore = port.LedgerScore("enemy-1", "summon") ?? 0;
            run.Equal((int)Math.Ceiling((before + 100) * 120 / 100.0), summonScore);
            run.Equal("summon", threat.Select("enemy-1", null));
        });

        run.Case("嘲讽先压低其他人的仇恨，持续期间只记录施法者，到期后重新争夺", () =>
        {
            var port = new TestThreatPort();
            port.Add("wolf", "enemy");
            port.Add("knight", "party");
            port.Add("ranger", "party");
            var threat = port.System;
            threat.Damage("ranger", "wolf", 500);
            threat.Taunt("knight", "wolf");
            run.Equal("knight", port.Conditions.StateSource("wolf", "taunted"));
            run.Equal(80, port.LedgerScore("wolf", "ranger"));
            run.Equal("knight", threat.Select("wolf", "ranger"));
            threat.Damage("knight", "wolf", 10);
            run.Equal(110, port.LedgerScore("wolf", "knight"));
            port.Conditions.Update(31 * CombatClock.LogicFrameMs);
            threat.Damage("ranger", "wolf", 500);
            run.Equal(80, port.LedgerScore("wolf", "ranger"));
            port.Conditions.Update(CombatClock.LogicFrameMs);
            threat.Damage("ranger", "wolf", 500);
            run.Equal("ranger", threat.Select("wolf", "knight"));

            port.TauntDecision = StateApplicationDecision.Accept(0.5, 1, 1);
            threat.Taunt("knight", "wolf");
            port.Conditions.Update(16 * CombatClock.LogicFrameMs);
            run.True(port.Conditions.HasState("wolf", "taunted"));
            port.Conditions.Update(CombatClock.LogicFrameMs);
            run.False(port.Conditions.HasState("wolf", "taunted"));

            port.TauntDecision = StateApplicationDecision.Reject("immune");
            threat.Damage("ranger", "wolf", 500);
            threat.Taunt("knight", "wolf");
            run.Equal(88, port.LedgerScore("wolf", "ranger"), "状态免疫仍先压低仇恨");
            run.False(port.Conditions.HasState("wolf", "taunted"));
        });

        run.Case("驯兽物理命中按主人技能等级嘲讽，敌人盯着驯兽时不重掷", () =>
        {
            var catalog = ReadSkills(FindContentRoot() ?? throw new DirectoryNotFoundException("找不到 public/content"));
            var loadout = new SkillLoadout();
            run.Equal(0, SkillReactions.SummonTauntChance(catalog, loadout, false));
            loadout.Levels["beast-companion"] = 1;
            var chance = SkillReactions.SummonTauntChance(catalog, loadout, false);
            run.Equal(40, chance);
            run.Equal(50, SkillReactions.SummonTauntChance(catalog, loadout, true));
            loadout.Levels["beast-companion"] = 2;
            run.Equal(60, SkillReactions.SummonTauntChance(catalog, loadout, false));

            var port = new TestThreatPort { TargetId = "hunter" };
            port.Add("wolf", "enemy");
            port.Add("hunter", "party");
            port.Add("beast", "party", role: CombatThreatRole.Summon);
            var threat = port.System;
            threat.Damage("hunter", "wolf", 200);
            threat.SummonPhysicalHit("beast", "wolf", chance, () => 0.04);
            run.False(threat.Has("wolf", "beast"));
            threat.SummonPhysicalHit("beast", "wolf", chance, () => 0.03);
            run.Equal("beast", port.Conditions.StateSource("wolf", "taunted"));
            run.Equal("beast", threat.Select("wolf", "hunter"));
            port.TargetId = "beast";
            threat.SummonPhysicalHit("beast", "wolf", chance, () => throw new Exception("不应再次掷骰"));
        });

        run.Case("仇恨系统：清场与移除角色", () =>
        {
            var port = new TestThreatPort();
            port.Add("enemy-1", "enemy", level: 5);
            port.Add("player", "player");
            var threat = port.System;

            threat.Notice("enemy-1", "player");
            run.True(threat.Has("enemy-1", "player"));
            threat.ClearOwner("enemy-1");
            run.False(threat.Has("enemy-1", "player"));

            threat.Notice("enemy-1", "player");
            threat.RemoveActor("player");
            run.False(threat.Has("enemy-1", "player"));
        });

        run.Case("状态能力：睡眠与眩晕不能行动，定身只限制移动", () =>
        {
            var sleeping = CombatStateRules.Capabilities(["sleep"]);
            run.False(sleeping.CanAct);
            run.False(sleeping.CanMove);

            var immobilized = CombatStateRules.Capabilities(["immobilized"]);
            run.True(immobilized.CanAct);
            run.False(immobilized.CanMove);

            var stealthed = CombatStateRules.Capabilities(["stealthed"]);
            run.False(stealthed.CanTarget, "敌对选取看不到隐身");
            run.True(CombatStateRules.Capabilities(["stealthed"], hostile: false).CanTarget, "盟友治疗仍可选");

            run.False(CombatStateRules.Capabilities(["ambush"]).CanAutoApproach);
            run.False(CombatStateRules.Capabilities(["damage-immune"]).CanReceiveDamage);
        });

        run.Case("察觉范围：普通按自身，全图参战至少覆盖地图对角", () =>
        {
            var ordinary = new EnemyBehavior { AwarenessRangeUnits = 12 };
            run.Equal(12, EnemyEngagement.AwarenessRangeUnits(ordinary, null));

            var mapWide = new EnemyBehavior { AwarenessRangeUnits = 12, Engagement = "map-wide" };
            run.Equal(142, EnemyEngagement.AwarenessRangeUnits(mapWide, new Rect(0, 0, 640, 480)));

            var smallMap = new EnemyBehavior { AwarenessRangeUnits = 300, Engagement = "map-wide" };
            run.Equal(300, EnemyEngagement.AwarenessRangeUnits(smallMap, new Rect(0, 0, 64, 64)),
                "自身察觉更远时取自身");

            run.Throws(() => EnemyEngagement.AwarenessRangeUnits(mapWide, null), "全图参战的敌人缺少地图边界");
        });

        run.Case("敌人 AI：主动怪靠仇恨发现目标并追近", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(0, 0), new Vec2(120, 0))
            {
                ThreatPort = new TestEnemyThreat(),
                TargetId = "player",
            };
            var behavior = new EnemyBehavior
            {
                Aggression = "active",
                AwarenessRangeUnits = 20,
                CanMove = true,
                MoveSpeedPxPerSecond = 40,
            };
            var controller = new EnemyController("enemy-1", behavior, FakeAttack(2), port);

            controller.Step();

            run.Equal("player", controller.CurrentTargetId());
            run.Equal("chasing", controller.ActionState());
            run.True(port.Threat is not null);
            run.True(port.Moves + port.Followed > 0, "主动怪要开始靠近");
        });

        run.Case("敌人 AI：被动怪挨打之前不理人", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(0, 0), new Vec2(24, 0))
            {
                ThreatPort = new TestEnemyThreat(),
                TargetId = "player",
            };
            var behavior = new EnemyBehavior { Aggression = "passive", AwarenessRangeUnits = 20 };
            var controller = new EnemyController("enemy-1", behavior, FakeAttack(2), port);

            for (var frame = 0; frame < 10; frame += 1) controller.Step();
            run.True(controller.CurrentTargetId() is null, "没被打过就不该有目标");

            ((TestEnemyThreat)port.ThreatPort!).Add("player", 50);
            controller.Step();
            run.Equal("player", controller.CurrentTargetId());
        });

        run.Case("敌人 AI：察觉范围外不接战，全图参战不设限", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(0, 0), new Vec2(400, 0))
            {
                ThreatPort = new TestEnemyThreat(),
                TargetId = "player",
            };
            var near = new EnemyController("enemy-1", new EnemyBehavior { Aggression = "active", AwarenessRangeUnits = 10 },
                FakeAttack(2), port);
            near.Step();
            run.True(near.CurrentTargetId() is null, "400 像素远，10 个单位察觉不到");
        });

        run.Case("敌人 AI：aggression none 完全不动手", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(0, 0), new Vec2(16, 0));
            var controller = new EnemyController("enemy-1", new EnemyBehavior { Aggression = "none" }, FakeAttack(2), port);

            controller.Step();
            run.Equal("idle", controller.ActionState());
            run.True(controller.CurrentTargetId() is null);
            run.Equal(0, port.Moves + port.Followed);
        });

        run.Case("敌人 AI：没有仇恨端口时按最近的敌对候选选人", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(0, 0), new Vec2(48, 0)) { TargetId = "player" };
            var behavior = new EnemyBehavior { Aggression = "active", AwarenessRangeUnits = 20, CanMove = true };
            var controller = new EnemyController("enemy-1", behavior, FakeAttack(2), port);

            controller.Step();
            run.Equal("player", controller.CurrentTargetId());
        });

        run.Case("敌人 AI：追丢之后回家，到家转待机", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(8, 0), new Vec2(72, 0))
            {
                HomePoint = new Vec2(0, 0),
            };
            var behavior = new EnemyBehavior
            {
                Aggression = "active",
                AwarenessRangeUnits = 10,
                CanMove = true,
                MoveSpeedPxPerSecond = 40,
            };
            var controller = new EnemyController("enemy-1", behavior, FakeAttack(2), port);

            controller.Step();
            run.Equal("player", controller.CurrentTargetId());
            run.Equal("chasing", controller.ActionState());

            port.Target = port.Target with { Position = new Vec2(4000, 0) };
            controller.Step();
            run.Equal("returning", controller.ActionState());
            run.True(controller.CurrentTargetId() is null);

            port.Self = port.Self with { Position = port.HomePoint };
            controller.Step();
            run.Equal("idle", controller.ActionState());
        });

        run.Case("敌人 AI：闲逛按待机时长与随机数迈步", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(0, 0), new Vec2(400, 0))
            {
                TargetId = "player",
                Random = () => 0.01,
            };
            var behavior = new EnemyBehavior
            {
                Aggression = "passive",
                AwarenessRangeUnits = 1,
                CanMove = true,
                CanTurn = true,
                MoveSpeedPxPerSecond = 40,
                Wander = new EnemyWander { IdleDurationMs = 120 },
            };
            var controller = new EnemyController("enemy-1", behavior, FakeAttack(2), port, port.Random);

            controller.Step();
            run.Equal("idle", controller.ActionState(), "待机时间没到不迈步");

            controller.Step();
            run.Equal("wandering", controller.ActionState());
            run.True(port.Followed > 0, "迈步要交给物理系统一条路径");
        });

        run.Case("敌人 AI：释放条件按生命千分比与每场一次", () =>
        {
            var port = new TestEnemyPort("enemy-1", new Vec2(0, 0), new Vec2(400, 0))
            {
                HealthValue = (30, 100),
                TargetId = "player",
            };
            var controller = new EnemyController("enemy-1", new EnemyBehavior { Aggression = "passive" }, FakeAttack(2), port);

            run.True(controller.ReleaseAllowed("always", false, "skill-a"));
            run.True(controller.ReleaseAllowed("hp-below-30", false, "skill-a"));
            run.True(controller.ReleaseAllowed("hp-below-95", false, "skill-a"), "30% 已经低于 95% 的阈值，可放");

            port.HealthValue = (96, 100);
            run.False(controller.ReleaseAllowed("hp-below-95", false, "skill-a"));
        });
    }
}
