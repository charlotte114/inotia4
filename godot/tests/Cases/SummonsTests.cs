namespace Inotia4.Domain.Tests;

using static TestData;

internal static class SummonsTests
{
    public static void Register(Harness run)
    {
        run.Case("恢复术能选中受伤的友方召唤物，驯兽与地狱之兵自身不消耗魔力", () =>
        {
            var battle = ReadBattle(FindContentRoot() ?? throw new Exception("找不到 public/content"));
            var prayer = battle.Skills["prayer-of-recovery"].Action ?? throw new Exception("缺少恢复术动作");
            var cue = prayer.Events.OfType<UnitsEvent>().Single().Cues[0];
            var caster = new Combatant("player", "party", Vec2.Zero, new CollisionBox());
            foreach (var skillId in new[] { "beast-companion", "hell-s-pawn" })
            {
                var summon = battle.Skills[skillId].Action?.CombatUnits?.OfType<SummonCombatUnit>().Single()
                    ?? throw new Exception($"缺少召唤动作 {skillId}");
                var creature = battle.Enemies.Single(enemy => enemy.Id == summon.Creature);
                run.Equal(0, creature.Attributes.MaxMana);
                run.Equal(0, creature.CommandAction?.ManaCost ?? 0);
                run.False(creature.Skills?.Any(skill => skill.ManaCost > 0) == true);

                // CHAR_SelectHealTarget 0x9a878–0x9a932 在友方角色中比较生命比例，不限于三个队伍栏位。
                var target = new Combatant(creature.Id, "party", new Vec2(16, 0), creature.Actor.Collision);
                var picked = CueTargets.Resolve(cue, caster, null, [target], healCandidates:
                [
                    new HealSlot(caster, true, true, HealTarget.Score(80, 100, false)),
                    new HealSlot(target, true, true, HealTarget.Score(1, creature.MaxHealth, true)),
                ]);
                run.Equal(target.Id, picked.Single().Id);
            }
        });

        run.Case("战术观察：命中入册、主人目标与威胁、1800 毫秒过期", () =>
        {
            var now = 0L;
            var awareness = new SummonCombatAwareness(now);
            run.False(awareness.InCombat(now), "没有交战记录不算战斗中");
            run.Equal(0, awareness.Tactics("player", ["player"]).EngagedTargetIds.Count);

            var player = new Combatant("player", "party", new Vec2(0, 0), new CollisionBox());
            var slime = new Combatant("slime", "hostile", new Vec2(40, 0), new CollisionBox());
            awareness.Contact(player, slime, now);
            run.True(awareness.InCombat(now));
            var tactics = awareness.Tactics("player", ["player"]);
            run.Equal(1, tactics.EngagedTargetIds.Count);
            run.Equal("slime", tactics.EngagedTargetIds[0]);

            var wolf = new Combatant("wolf", "hostile", new Vec2(-40, 0), new CollisionBox());
            awareness.Contact(wolf, player, now + 100);
            tactics = awareness.Tactics("player", ["player"]);
            run.Equal("slime", tactics.OwnerTargetId, "敌人打主人记成主人的目标");
            run.Equal(1, tactics.Threats.Count);
            run.Equal(("wolf", "player"), (tactics.Threats[0].EnemyId, tactics.Threats[0].TargetId));

            awareness.Observe(now + 2000, []);
            run.Equal(0, awareness.Tactics("player", ["player"]).EngagedTargetIds.Count, "过期记录被清掉");
            run.False(awareness.InCombat(now + 2000));
        });

        run.Case("敌对动作判定：无目标与指向敌人的提示都算，只作用自身的提示不算", () =>
        {
            run.True(SummonTacticsRules.IsHostileAction(new ActiveCombatAction("attacking", "t1", null)), "普攻就是敌对");

            var hostile = new SkillAction
            {
                SearchRadiusPx = 64,
                ApproachDistanceUnits = 4,
                CooldownFrames = 30,
                Events = [new UnitsEvent { Frame = 1, Cues = [new SkillEffectCue { Target = "current", TargetRangePx = 32 }] }],
            };
            var friendly = new SkillAction
            {
                SearchRadiusPx = 64,
                ApproachDistanceUnits = 4,
                CooldownFrames = 30,
                Events = [new UnitsEvent { Frame = 1, Cues = [new SkillEffectCue { Target = "self", TargetRangePx = 32 }] }],
            };
            run.True(SummonTacticsRules.IsHostileAction(
                new ActiveCombatAction("attacking", "t1", new SkillPlayback("a", hostile, 1))));
            run.False(SummonTacticsRules.IsHostileAction(
                new ActiveCombatAction("attacking", "t1", new SkillPlayback("b", friendly, 1))), "自我增益不算开战");
        });

        run.Case("召唤物跟随：离主人远就走寻路，贴身就停下", () =>
        {
            var world = new SummonTestWorld();
            var summon = world.AddSummon("summon-1", new Vec2(320, 320));
            world.OwnerPosition = new Vec2(384, 320);
            for (var frame = 0; frame < 40; frame++) summon.Step();
            run.Equal("following", summon.ActionState(), "间隔超过起跟距离就该跟着走");
            run.True(world.Followed > 0, "路径要交到物理系统手上");

            world.OwnerPosition = new Vec2(328, 320);
            for (var frame = 0; frame < 40; frame++) summon.Step();
            run.Equal("idle", summon.ActionState(), "贴身之后回到待机");
        });

        run.Case("召唤物追击：接战的敌人在射程内就出手", () =>
        {
            var world = new SummonTestWorld();
            world.OwnerPosition = new Vec2(320, 320);
            world.Tactics = new SummonTactics(["slime-1"], null, null, [], ["player"]);
            var summon = world.AddSummon("summon-1", new Vec2(320, 320));
            world.AddEnemy("slime-1", new Vec2(340, 320));
            for (var frame = 0; frame < 40; frame++) summon.Step();
            run.Equal("attacking", summon.ActionState(), "射程内直接起手");
            run.Equal("slime-1", summon.CurrentTargetId());
        });

        run.Case("召唤物脱离锁链：主人走远就回家，回到身边就不再保持回家", () =>
        {
            var world = new SummonTestWorld();
            var summon = world.AddSummon("summon-1", new Vec2(320, 320));
            world.OwnerPosition = new Vec2(530, 320);
            summon.Step();
            run.Equal("returning", summon.ActionState(), "超出 192 像素的锁链就回家");

            world.OwnerPosition = new Vec2(330, 320);
            for (var frame = 0; frame < 40; frame++) summon.Step();
            run.False(summon.ActionState() == "returning", "回到主人身边之后不再保持回家");
        });

        run.Case("召唤物被控打断：睡着就站住待机", () =>
        {
            var world = new SummonTestWorld();
            world.SummonStates = ["sleep"];
            var summon = world.AddSummon("summon-1", new Vec2(320, 320));
            world.OwnerPosition = new Vec2(384, 320);
            summon.Step();
            run.Equal("idle", summon.ActionState(), "不能行动就停在待机");
            run.True(world.Stops > 0, "禁用时要喊停移动");
        });

        run.Case("召唤物受命：接受后进入攻击，动作没做完之前拒收第二道", () =>
        {
            var world = new SummonTestWorld();
            world.OwnerPosition = new Vec2(320, 320);
            var summon = world.AddSummon("summon-1", new Vec2(320, 320));
            world.AddEnemy("slime-1", new Vec2(340, 320));
            var skill = new EnemyPlayableSkill
            {
                Id = "hell-blast",
                Action = new SkillAction
                {
                    CooldownFrames = 30,
                    ApproachDistanceUnits = 4,
                    SearchRadiusPx = 200,
                    Events =
                    [
                        new UnitsEvent { Frame = 2, Cues = [new SkillEffectCue { Target = "current", TargetRangePx = 32 }] },
                    ],
                },
                Clips = new Dictionary<string, string>(),
            };
            run.True(summon.Command(skill, null, 1), "空闲时命令被接受");
            run.Equal("attacking", summon.ActionState());
            run.False(summon.Command(skill, null, 1), "动作没做完之前不接受第二道命令");
        });

        run.Case("地狱之兵按主人的身份使用怪兽的哀嚎，伙伴和主角的威力不同", () =>
        {
            var battle = ReadBattle(FindContentRoot() ?? throw new Exception("缺少 public/content"));
            var command = battle.Enemies.Single(enemy => enemy.Id == "enemy-hell-s-pawn-1").CommandAction
                          ?? throw new Exception("缺少地狱之兵号令");
            foreach (var companion in new[] { false, true })
            {
                var world = new SummonTestWorld { OwnerPosition = new Vec2(320, 320) };
                var summon = world.AddSummon("summon-1", world.OwnerPosition);
                run.True(summon.Command(command, null, 1, companion));
                var action = summon.CombatController.ActiveAction()?.Skill?.Action;
                var unit = action?.CombatUnits?[0] as NumericUnit ?? throw new Exception("缺少号令伤害");
                run.Equal(companion ? 1920 : 1980, unit.Ranks[0].Operation.RatePerThousand);
                run.True(unit.OwnerValues == true);
            }
        });

        run.Case("召唤物存档快照：静止恢复保留主人与冷却，短期记忆清空", () =>
        {
            var world = new SummonTestWorld();
            world.OwnerPosition = new Vec2(320, 320);
            world.Tactics = new SummonTactics(["slime-1"], null, null, [], ["player"]);
            var summon = world.AddSummon("summon-1", new Vec2(320, 320));
            world.AddEnemy("slime-1", new Vec2(340, 320));
            for (var frame = 0; frame < 20; frame++) summon.Step();

            var captured = summon.CaptureState();
            run.Equal("player", captured.OwnerId, "主人是玩家");
            run.Equal("slime-1", captured.TargetId, "正在打的敌人记进快照");
            run.True(captured.FailedTargets.Count == 0, "快照只是普通字段复制，不携带寻路任务");

            var stationary = FriendlySummonAi.StationaryState(captured);
            run.Equal("idle", stationary.State, "存档恢复以静止状态起手");
            run.Equal(0, stationary.Clock);
            run.Equal(0, stationary.Path.Count);
            run.Null(stationary.TargetId);

            var restored = new SummonTestWorld().AddSummon("summon-1", new Vec2(320, 320));
            restored.RestoreState(stationary);
            run.Equal("idle", restored.ActionState());
            run.Null(restored.CurrentTargetId());
        });

        run.Case("反击档位：延迟档要挨满三下才转入战斗", () =>
        {
            run.False(PartyAi.CounterattackReady(CounterattackMode.Off, 5), "未启用永不反击");
            run.False(PartyAi.CounterattackReady(CounterattackMode.Delayed, 2), "延迟档两下还不够");
            run.True(PartyAi.CounterattackReady(CounterattackMode.Delayed, 3), "满三下开始反击");
            run.True(PartyAi.CounterattackReady(CounterattackMode.On, 0), "启用档挨一下就反击");
        });

        run.Case("自动施法阈值表：种类 × 频率 × 是否跟随", () =>
        {
            run.Equal(100, PartyAi.SkillThreshold(PartySkillKind.Chance, 2, false));
            run.Equal(30, PartyAi.SkillThreshold(PartySkillKind.Chance, 1, false));
            run.Equal(100, PartyAi.SkillThreshold(PartySkillKind.CombatChance, 2, true));
            run.Equal(50, PartyAi.SkillThreshold(PartySkillKind.CombatChance, 1, true));
            run.Equal(50, PartyAi.SkillThreshold(PartySkillKind.CombatChance, 2, false));
            run.Equal(70, PartyAi.SkillThreshold(PartySkillKind.Heal, 2, false));
            run.Equal(40, PartyAi.SkillThreshold(PartySkillKind.EmergencyHeal, 2, false));
            run.Equal(80, PartyAi.SkillThreshold(PartySkillKind.AllyCombat, 2, false));
            run.Equal(60, PartyAi.SkillThreshold(PartySkillKind.AllyCombat, 1, false));
        });

        run.Case("伙伴跟随：离队长远就走寻路，掉队太久让宿主收拢", () =>
        {
            var world = new PartyTestWorld();
            var controller = world.AddMember("ally-1", new Vec2(420, 320));
            for (var frame = 0; frame < 10; frame++) controller.Step();
            run.True(world.Followed > 0, "路径交到物理系统手上");

            for (var frame = 0; frame < 30 && world.Regroups == 0; frame++) controller.Step();
            run.True(world.Regroups > 0, "长时间没有位移要让宿主收拢");
        });

        run.Case("伙伴反击：挨打记住攻击者并朝他寻路，关闭档不记", () =>
        {
            var world = new PartyTestWorld();
            world.Counterattack = CounterattackMode.On;
            world.AddEnemy("slime", new Vec2(520, 320));
            var controller = world.AddMember("ally-1", new Vec2(320, 320));
            controller.OnContact(new AttackContact("slime", "ally-1"));
            controller.Step();
            run.True(world.Followed > 0, "射程外先朝打我的人走过去（反击意图在驱动）");

            var closed = new PartyTestWorld();
            closed.Counterattack = CounterattackMode.Off;
            closed.AddEnemy("slime", new Vec2(520, 320));
            var member = closed.AddMember("ally-1", new Vec2(320, 320));
            member.OnContact(new AttackContact("slime", "ally-1"));
            member.Step();
            run.Equal(0, closed.Followed, "未启用反击不记仇，贴着队长原地待机");
        });

        run.Case("伙伴自动施法：战斗中按种类阈值抽签出手", () =>
        {
            var world = new PartyTestWorld();
            world.InCombatValue = true;
            world.SkillList.Add(new EnemyPlayableSkill
            {
                Id = "party-smite",
                Frequency = 2,
                Action = new SkillAction
                {
                    SearchRadiusPx = 200,
                    ApproachDistanceUnits = 4,
                    CooldownFrames = 30,
                },
            });
            world.SkillKinds["party-smite"] = PartySkillKind.Chance;
            var controller = world.AddMember("ally-1", new Vec2(320, 320));
            controller.Step();
            run.True(controller.ActionState() != CombatState.Idle, "频率 2 的 chance 档必过，直接起手");
        });

        run.Case("治疗师复活：5 级与 8 级同伴倒地共 36 铜，复活后可切控", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var (hero, party) = ReadParty(root, "dark-knight");
            var first = party.JoinStory("mercenary-portia");
            var second = party.JoinStory("mercenary-olaf");
            var session = new Session { Bag = hero.Bag, Hero = hero, Journal = new QuestJournal(), Party = party };
            first.AddExperience(1_000_000, 5);
            second.AddExperience(1_000_000, 8);
            first.SetHealth(0);
            second.SetHealth(0);
            run.Equal(36, PartyRevival.Quote(session).Cost);
            session.GainMoney(35);
            run.Throws(() => PartyRevival.ReviveAtHealer(session), "金币不足");
            run.Equal(35, session.Money);
            session.GainMoney(1);
            run.Equal(2, PartyRevival.ReviveAtHealer(session).MemberIds.Count);
            run.Equal(0, session.Money);
            party.SwitchControl(second.Id);
            run.Equal(second.Id, party.ControlledId);
            run.Throws(() => PartyRevival.ReviveAtHealer(session), "没有需要复活的队员");
        });

        run.Case("治疗师复活：上阵阵亡统一报价，收钱扶起来并交回主角", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var (hero, party) = ReadParty(root, "dark-knight");
            var story = party.Catalog.Definitions.Values.First(definition => definition.SourceOrDefault == "story");
            var member = party.JoinStory(story.Id);

            var session = new Session { Bag = hero.Bag, Hero = hero, Journal = new QuestJournal(), Party = party };

            hero.SetHealth(0);
            member.SetHealth(0);
            var quote = PartyRevival.Quote(session);
            run.Equal(10 + 2 * (hero.Player.Level + member.Player.Level), quote.Cost, "基础费只收一次");
            run.Equal(2, quote.MemberIds.Count, "上阵的两个人都要算进去");

            run.Throws(() => PartyRevival.ReviveAtHealer(session), "全队阵亡");

            // 留一个活人：报价只剩主角那份；钱不够照样拒绝，而且不能把人叫起来。
            member.SetHealth(member.Player.MaxHealth);
            var remaining = PartyRevival.Quote(session);
            run.Equal(1, remaining.MemberIds.Count, "活着的人不进阵亡名单");
            session.GainMoney(remaining.Cost - 1);
            run.Throws(() => PartyRevival.ReviveAtHealer(session), "金币不足");
            run.Equal(0, hero.Player.Health, "报价失败不该动到人");

            session.GainMoney(1);
            var done = PartyRevival.ReviveAtHealer(session);
            run.Equal(0, session.Money, "只收这一次报价");
            run.Equal("player", done.MemberIds[0], "阵亡名单按上阵次序");
            run.Equal(hero.Player.MaxHealth, hero.Player.Health, "复活即回满");
            run.Equal("player", party.ControlledId, "操控权交回主角");
        });
    }
}
