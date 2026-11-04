namespace InotiaStory.Domain.Combat;

/// <summary>
/// 一个队伍槽（原版 <c>PartyBuffSlot</c>）。<c>Active</c>：仍参与战斗，
/// 同一动作链内等待死亡结算的成员仍算 active；<c>HasDisplay</c>：有显示形态。
/// </summary>
public sealed record PartyBuffSlot(Combatant Actor, bool Active, bool HasDisplay);

/// <summary>
/// 队伍增益的选人（原版 <c>src/domain/party-buff-targets.ts</c> 与 <c>party-slots.ts</c>）。
/// </summary>
public static class PartyBuffTargets
{
    /// <summary>上阵队伍固定三个战斗槽：主角加两名佣兵。</summary>
    public const int ActivePartySlotCount = 3;

    /// <summary>范围单位为 8 像素的离散近似距离，0 表示不限制距离。</summary>
    public static List<Combatant> Resolve(
        Combatant caster, IReadOnlyList<PartyBuffSlot?> slots, int rangeUnits)
    {
        var result = new List<Combatant>();
        foreach (var slot in slots.Take(ActivePartySlotCount))
        {
            if (slot is null || !slot.Active || !slot.HasDisplay) continue;
            if (slot.Actor.Team != caster.Team) continue;
            if (rangeUnits >= 1 &&
                (int)Math.Floor(BasicAttackRules.TargetDistance(caster.Position, slot.Actor.Position) / 8.0) > rangeUnits)
                continue;
            result.Add(slot.Actor);
        }

        return result;
    }
}
