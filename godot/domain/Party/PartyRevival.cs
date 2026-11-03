using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain.Party;

/// <summary>
/// 治疗师复活的报价（原版 <c>party-revival.ts</c> 的 <c>HealerRevivalQuote</c>）：
/// 本次上阵的阵亡队员一起报，基础费用只收一次。
/// </summary>
public sealed record HealerRevivalQuote(int Cost, IReadOnlyList<string> MemberIds);

/// <summary>
/// 治疗师复活：盘点上阵的阵亡队员、统一报价、收钱、把人扶起来。
/// 对应原版 <c>party-revival.ts</c> 的 <c>healerRevivalQuote</c> 与 <c>reviveAtHealer</c>。
///
/// 与原版一致的三条拒绝：没人需要复活、全队阵亡（要用复活圣文或回检查点）、钱不够。
/// </summary>
public static class PartyRevival
{
    /// <summary>按本次上阵的阵亡队员报价；没人倒下时报价 0，名单为空。</summary>
    public static HealerRevivalQuote Quote(Session session)
    {
        var party = session.Party;
        if (party is null) return new HealerRevivalQuote(0, []);

        var fallen = new List<(string Id, int Level)>();
        foreach (var id in party.ActiveIds)
        {
            var health = HealthOf(session, id);
            if (health is null || health.Value > 0) continue;
            fallen.Add((id, LevelOf(session, id)));
        }

        return fallen.Count == 0
            ? new HealerRevivalQuote(0, [])
            : new HealerRevivalQuote(10 + 2 * fallen.Sum(entry => entry.Level),
                [.. fallen.Select(entry => entry.Id)]);
    }

    /// <summary>
    /// 收钱把上阵的阵亡队员全体扶起来，操控权交回主角。
    /// 场景拿到报价后要把这些人摆到治疗师旁边（原版注释：the scene places these members beside the healer visitor）。
    /// </summary>
    public static HealerRevivalQuote ReviveAtHealer(Session session)
    {
        var quote = Quote(session);
        var party = session.Party;
        if (party is null || quote.MemberIds.Count == 0)
            throw new InvalidOperationException("没有需要复活的队员");
        if (party.LivingIds.Count == 0)
            throw new InvalidOperationException("全队阵亡时请使用复活圣文或返回检查点");
        if (session.Money < quote.Cost)
            throw new InvalidOperationException("金币不足");

        session.Transaction(() =>
        {
            session.SpendMoney(quote.Cost);
            foreach (var id in quote.MemberIds)
            {
                if (id == "player")
                {
                    var hero = session.Hero;
                    if (hero is null) continue;
                    hero.ClearCombatResourceLimits();
                    hero.Recover();
                }
                else if (session.Party?.Get(id) is { } member)
                {
                    member.ClearCombatResourceLimits();
                    member.Recover();
                }
            }

            party.SwitchControl("player");
        });

        return quote;
    }

    private static int? HealthOf(Session session, string id) =>
        id == "player" ? session.Hero?.Player.Health : session.Party?.Get(id)?.Player.Health;

    private static int LevelOf(Session session, string id) =>
        id == "player" ? session.Hero?.Player.Level ?? 0 : session.Party?.Get(id)?.Player.Level ?? 0;
}
