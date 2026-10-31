namespace InotiaStory.Domain.Combat;

/// <summary>
/// 普攻节奏（原版 <c>src/domain/combat-tempo.ts</c>，整文件）。
/// 攻速只调整普攻结束帧；出手帧和每帧时长不变，属性负数按原版读值夹到零。
/// </summary>
public static class CombatTempo
{
    public static int AttackCycleFrames(int baseFrames, int attackSpeedRate, int strikeFrame)
    {
        var adjusted = baseFrames +
                       (int)Math.Truncate(baseFrames * (1000 - Math.Max(0, attackSpeedRate)) / 1000.0);
        return Math.Max(adjusted, strikeFrame + 1);
    }
}
