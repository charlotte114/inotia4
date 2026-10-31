using System;

namespace InotiaStory.Domain.Character;

/// <summary>混沌合成的档位：<c>chaos</c> 或 <c>epic-chaos</c>。</summary>
public sealed record EquipmentChaos(string Tier, int ValuePercent, int LevelOffset)
{
    public const string ChaosTier = "chaos";
    public const string EpicChaosTier = "epic-chaos";
}

/// <summary>混沌卷轴规则：数值增减区间、上下限、等级偏移的除数。</summary>
public sealed record ChaosRule(
    int[] ValueDelta, int[] ValueBounds, int LevelDiceDivisor, int LevelClampDivisor);

/// <summary>
/// 混沌装备与原版的装备等级口径，对应 <c>domain/chaos-equipment.ts</c>。
/// 只有这两条规则被背包事务用到，掷骰本身留给合成系统。
/// </summary>
public static class ChaosEquipment
{
    /// <summary>装备等级条件受混沌偏移影响；100 级以内装备最多要求 100 级。</summary>
    public static int EquipmentLevel(int itemLevel, ItemInstance entry)
    {
        var limit = itemLevel <= 100 ? 100 : 105;
        return Math.Max(0, Math.Min(limit, itemLevel + (entry.Numbers?.Chaos?.LevelOffset ?? 0)));
    }

    /// <summary>
    /// 掷一次混沌结果。原版两次包含端点的掷骰取平均，负数向零截断。
    /// 数值百分比在原值上加减并夹在上下限内；等级偏移按物品等级的两个除数分别定半径与夹取。
    /// </summary>
    public static EquipmentChaos RollChaos(int itemLevel, ItemInstance entry, string tier, ChaosRule rule,
        Func<double> random)
    {
        int Die(int min, int max)
        {
            var value = random();
            if (double.IsNaN(value) || value < 0 || value >= 1) throw new InvalidOperationException("随机结果无效");
            return min + (int)Math.Floor(value * (max - min + 1));
        }

        int Average(int min, int max) => (int)((Die(min, max) + Die(min, max)) / 2.0);

        var delta = Average(rule.ValueDelta[0], rule.ValueDelta[1]);
        var radius = (int)(itemLevel / (double)rule.LevelDiceDivisor);
        var limit = (int)(itemLevel / (double)rule.LevelClampDivisor);

        var valuePercent = Math.Max(rule.ValueBounds[0],
            Math.Min(rule.ValueBounds[1], (entry.Numbers?.Chaos?.ValuePercent ?? 100) + delta));

        return new EquipmentChaos(tier, valuePercent,
            Math.Max(-limit, Math.Min(limit, Average(-radius, radius))));
    }
}
