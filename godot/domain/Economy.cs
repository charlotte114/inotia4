namespace InotiaStory.Domain;

/// <summary>
/// 金币换算，对应原版 <c>economy.ts</c>。体验版把作者态的金币统一放大 10 倍，
/// 掉落与任务奖励都走这里，别在别处再乘一次。
/// </summary>
public static class Economy
{
    /// <summary>体验版金币获取倍率。</summary>
    public const int MoneyGainMultiplier = 10;

    /// <summary>把作者态的金币数量换算成实际发放数量；调用方保证传入非负整数。</summary>
    public static int MoneyGain(int basis) => basis * MoneyGainMultiplier;
}
