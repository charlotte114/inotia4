namespace Inotia4.Domain.Tests;

using static TestData;

internal static class SaveValidationTests
{
    public static void Register(Harness run)
    {
        run.Case("读档战斗校验：脏档拒绝，正常档静止化", () =>
        {
            WorldSnapshotState Build()
            {
                var state = new WorldSnapshotState();
                state.Party.Add(new WorldMemberSaved
                {
                    Id = "player", X = 10, Y = 20, Facing = "south",
                    Ai = new PartyControllerState
                    {
                        Path = [new Vec2(1, 1), new Vec2(2, 2)],
                        Destination = new Vec2(50, 50),
                        DestinationTarget = "enemy-1",
                        Accumulator = 3.5,
                    },
                });
                state.Enemies.Add(new WorldEnemySaved
                {
                    Id = "enemy-1", EnemyId = "enemy-sewer-rat-1", X = 30, Y = 40, Health = 7,
                    Facing = "north",
                    EnemyAi = new EnemyControllerState
                    {
                        State = "chasing", TargetId = "player", PendingReturn = true,
                        ThreatCombatActive = true, Accumulator = 9, Clock = 100, NextPathAt = 7,
                        LastProgressAt = 3, IdleElapsed = 2,
                        Path = [new Vec2(11, 12)], Destination = new Vec2(10, 20),
                        WanderDestination = new Vec2(5, 5), ProgressPosition = new Vec2(9, 9),
                        Combat = new CombatSnapshot { State = "attacking", TargetId = "player" },
                        SpentOnce = ["enemy-1:special"],
                    },
                });
                return state;
            }

            var catalog = new HashSet<string> { "enemy-sewer-rat-1" };

            var state = Build();
            CombatSnapshotValidation.Validate(state, catalog, []);
            CombatSnapshotValidation.Stationaryize(state);

            var ai = state.Enemies[0].EnemyAi!;
            run.Equal("idle", ai.State, "敌人状态回 idle");
            run.Null(ai.TargetId, "目标清空");
            run.Equal(0, ai.Path.Count, "路径清空");
            run.Null(ai.Destination, "目的地清空");
            run.Null(ai.WanderDestination, "漫游点清空");
            run.False(ai.PendingReturn, "回家标记清空");
            run.Equal(0.0, ai.Accumulator, "累加器清零");
            run.Equal("idle", ai.Combat?.State, "战斗子状态回 idle");
            run.Null(ai.Combat?.TargetId, "战斗子状态目标清空");
            run.Equal(100L, ai.Clock, "时钟保留");
            run.Equal(2L, ai.IdleElapsed, "闲置计时保留");
            run.Equal(1, ai.SpentOnce?.Count ?? 0, "每场一次的记录保留");

            var partyAi = state.Party[0].Ai!;
            run.Equal(0, partyAi.Path.Count, "伙伴路径清空");
            run.Null(partyAi.Destination, "伙伴目的地清空");
            run.Null(partyAi.DestinationTarget, "伙伴目标清空");
            run.Equal(0.0, partyAi.Accumulator, "伙伴累加器清零");

            void Rejects(Action<WorldSnapshotState> corrupt, string label)
            {
                var broken = Build();
                corrupt(broken);
                var threw = false;
                try { CombatSnapshotValidation.Validate(broken, catalog, []); }
                catch (InvalidOperationException) { threw = true; }
                run.True(threw, label);
            }

            Rejects(broken => broken.Enemies[0].EnemyId = "enemy-does-not-exist", "未知的敌人种类被拒");
            Rejects(broken => broken.Enemies.Add(broken.Enemies[0]), "重复的场上键被拒");
            Rejects(broken => broken.Enemies[0].Health = -1, "负生命被拒");
            Rejects(broken => broken.Enemies[0].X = double.NaN, "非有限坐标被拒");
            Rejects(broken => broken.Party[0].Facing = "up", "非法朝向被拒");
            Rejects(broken => broken.Enemies[0].SummonedBy = "enemy-1", "主人指向自己被拒");
            Rejects(broken => broken.Enemies[0].SummonedBy = "ghost-9", "主人不在场上被拒");

            Rejects(broken =>
            {
                broken.Enemies[0].SummonedBy = "enemy-2";
                broken.Enemies.Add(new WorldEnemySaved
                {
                    Id = "enemy-2", EnemyId = "enemy-sewer-rat-1", SummonedBy = "enemy-1",
                });
            }, "召唤主人关系成环被拒");

            // 上阵成员名下的召唤物必须挂友方召唤那一套行为：挂着敌方行为就是脏档
            // （敌方行为分支里遇到友方身份直接抛错）。
            var withSummon = Build();
            withSummon.Enemies[0].SummonedBy = "ally-1";
            var friendlyKindRejected = false;
            try { CombatSnapshotValidation.Validate(withSummon, catalog, ["ally-1"]); }
            catch (InvalidOperationException) { friendlyKindRejected = true; }
            run.True(friendlyKindRejected, "上阵成员名下的召唤物挂敌方行为被拒");

            EnemyControllerState Variant(EnemyControllerState source, string? state = null,
                double? accumulator = null, long? clock = null) => new()
            {
                State = state ?? source.State, TargetId = source.TargetId, PendingReturn = source.PendingReturn,
                ThreatCombatActive = source.ThreatCombatActive, Accumulator = accumulator ?? source.Accumulator,
                Clock = clock ?? source.Clock, NextPathAt = source.NextPathAt, Path = source.Path,
                Destination = source.Destination, DestinationRange = source.DestinationRange,
                ProgressPosition = source.ProgressPosition, LastProgressAt = source.LastProgressAt,
                IdleElapsed = source.IdleElapsed, WanderDestination = source.WanderDestination,
                Combat = source.Combat, SpentOnce = source.SpentOnce,
            };

            Rejects(broken => broken.Enemies[0].EnemyAi = Variant(broken.Enemies[0].EnemyAi!, state: "sleeping"),
                "未知的敌人行为状态被拒");
            Rejects(broken => broken.Enemies[0].EnemyAi = Variant(broken.Enemies[0].EnemyAi!, accumulator: double.NaN),
                "累加器是 NaN 被拒");
            Rejects(broken => broken.Enemies[0].EnemyAi = Variant(broken.Enemies[0].EnemyAi!, clock: -5),
                "负时钟被拒");
            Rejects(broken => broken.Enemies[0].SummonAi = new FriendlySummonState
                {
                    OwnerId = "player", Role = "hell-soldier", State = "following",
                }, "野生怪带召唤行为被拒");

            // 友方召唤：主人必须在活动队伍里，分工要跟种类对上。
            var summonCatalog = new HashSet<string> { "enemy-hell-s-pawn-1" };
            WorldEnemySaved Friendly(string ownerId = "ally-1", string role = "hell-soldier",
                string? aiOwner = null) => new()
            {
                Id = "summon-1", EnemyId = "enemy-hell-s-pawn-1", SummonedBy = ownerId, Facing = "south",
                SummonAi = new FriendlySummonState
                {
                    OwnerId = aiOwner ?? ownerId, Role = role, State = "following",
                },
            };

            var good = new WorldSnapshotState();
            good.Enemies.Add(Friendly());
            CombatSnapshotValidation.Validate(good, summonCatalog, ["ally-1"]);
            run.True(true, "主人是上阵成员、分工对得上的召唤物放行");

            void RejectsSummon(WorldEnemySaved enemy, string label)
            {
                var broken = new WorldSnapshotState();
                broken.Enemies.Add(enemy);
                var threw = false;
                try { CombatSnapshotValidation.Validate(broken, summonCatalog, ["ally-1"]); }
                catch (InvalidOperationException) { threw = true; }
                run.True(threw, label);
            }

            RejectsSummon(Friendly(role: "beast"), "分工与种类对不上被拒");
            RejectsSummon(Friendly(ownerId: "ally-9"), "主人不在队伍里被拒");

            RejectsSummon(Friendly(aiOwner: "ally-2"), "行为状态里的主人与召主字段不一致被拒");

            var noState = Friendly();
            noState.SummonAi = null;
            RejectsSummon(noState, "友方召唤缺行为状态被拒");

            var wrongKind = Friendly();
            wrongKind.EnemyAi = new EnemyControllerState { State = "idle" };
            RejectsSummon(wrongKind, "友方召唤用了敌方行为状态被拒");
        });
    }
}
