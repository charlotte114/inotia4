namespace InotiaStory.Domain.Combat;

/// <summary>一次吸蓝的结果：双方魔力与真正扣掉的量。</summary>
public readonly record struct ManaDrainResult(int TargetMana, int CasterMana, int Deducted);

/// <summary>
/// 吸蓝（原版 <c>src/domain/mana-drain.ts</c>，整文件）。
/// 吸收量按公式计算；目标魔力不足只限制扣除量，施法者仍获得完整吸收量。
/// </summary>
public static class ManaDrain
{
    public static ManaDrainResult Drain(int amount, int targetMana, int casterMana, int casterMaxMana)
    {
        var gain = Math.Max(0, (int)Math.Truncate((double)amount));
        return new ManaDrainResult(
            Math.Max(0, targetMana - gain),
            Math.Min(casterMaxMana, casterMana + gain),
            Math.Min(targetMana, gain));
    }
}
