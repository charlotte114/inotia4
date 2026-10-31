namespace InotiaStory.Domain.Combat;

/// <summary>
/// 普通治疗量（原版 <c>src/domain/action-healing.ts</c>，整文件）。
/// 读取施法者治疗倍率；零倍率保持基础量，正倍率乘后向零取整。
/// </summary>
public static class ActionHealing
{
    public static int Apply(int amount, int healingPowerRate)
    {
        var rate = Math.Max(0, healingPowerRate);
        return rate > 0 ? (int)Math.Truncate(amount * (double)rate / 1000) : amount;
    }
}
