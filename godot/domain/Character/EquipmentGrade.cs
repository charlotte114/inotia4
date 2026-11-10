using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Character;

/// <summary>
/// 稀有度档位与品级抽样。原版地面随机装备走 <c>GenerateGrade(0)</c>：先按稀有度权重选档，
/// 再在该档的品级里按 <c>ITEMGRADEBASE</c> 的档内权重抽；两层权重都来自原版表。
/// 对应参照原型 <c>domain/equipment-grade.ts</c>。
/// </summary>
public sealed class GradeProfile
{
    public required IReadOnlyList<int> Weights { get; init; }

    /// <summary>章节缩放：每档权重先乘这个千分比。</summary>
    public IReadOnlyList<int>? RarityScale { get; init; }

    /// <summary>保底／宝箱品质下限：低于该稀有度的档位权重清零。</summary>
    public int? MinRarity { get; init; }

    /// <summary>地面随机装备只到品级 9；unique／epic 走静态品级。</summary>
    public int? MaxGrade { get; init; }

    /// <summary>幸运：把少量权重从普通档移到稀有档，不改变槽位命中率。</summary>
    public int? Luck { get; init; }
}

/// <summary>抽中的档位，附带档位自带的两项数值。</summary>
public sealed record RolledGrade(
    int Grade, int Rarity, string GradeName, int Attack, int Defense, int OptionCount, int SocketLimit)
    : EquipmentGradeSeed(Grade, GradeName, Attack, Defense, OptionCount, SocketLimit);

public static class EquipmentGrade
{
    /// <summary>稀有度权重经过章节缩放、品质下限和幸运修正后的结果。</summary>
    public static int[] RarityWeights(GradeProfile profile)
    {
        var scale = profile.RarityScale ?? [];
        var weights = profile.Weights
            .Select((value, tier) => value * (tier < scale.Count ? scale[tier] : 1000) / 1000)
            .ToArray();

        if (profile.MinRarity is { } minRarity)
            for (var tier = 0; tier < weights.Length; tier++)
                if (tier < minRarity) weights[tier] = 0;

        var luck = Math.Clamp(profile.Luck ?? 0, 0, 50);
        if (luck > 0 && weights.Length >= 3 && weights[0] > 0)
        {
            var move = Math.Min(weights[0] / 2, luck * 2);
            weights[0] -= move;
            weights[2] += move;
        }

        return weights;
    }

    /// <summary>
    /// 按原版顺序抽稀有度与品级。返回 <c>null</c> 表示这件物品没有可用的品级档，
    /// 调用方回退到物品的 <c>defaultGrade</c>。
    /// </summary>
    public static RolledGrade? RollGrade(CharacterStatsCatalog stats, EquipmentNumbers equipment,
        GradeProfile profile, Func<double> random)
    {
        var grades = stats.Grades;
        var variants = equipment.GradeVariants;
        if (grades.Length == 0 || variants.Length == 0) return null;

        var weights = RarityWeights(profile);
        var tier = PickWeighted(weights, random);
        if (tier < 0)
        {
            // 品质下限把所有档都清空时，回退到当前可用的最高档，而不是静默掉普通物品。
            tier = weights.Length - 1;
            while (tier > 0 && weights[tier] == 0) tier -= 1;
        }

        var maxGrade = profile.MaxGrade ?? 9;
        var candidates = grades
            .Where(grade => grade.Rarity == tier && grade.Index <= maxGrade && grade.Index < variants.Length)
            .ToList();
        var pool = candidates.Count > 0
            ? candidates
            : grades.Where(grade => grade.Index <= maxGrade && grade.Index < variants.Length).ToList();
        if (pool.Count == 0) return null;

        var index = PickWeighted(pool.Select(grade => grade.Weight).ToArray(), random);
        if (index < 0) return null;

        var chosen = pool[index];
        var variant = variants[chosen.Index];
        return new RolledGrade(chosen.Index, chosen.Rarity, variant.Name, variant.Attack, variant.Defense,
            variant.OptionCount, variant.SocketLimit);
    }

    /// <summary>固定品级（unique 10、epic 11..14、固定掉落）：不重掷，直接取静态档。</summary>
    public static RolledGrade? StaticGrade(CharacterStatsCatalog stats, EquipmentNumbers equipment)
    {
        var index = equipment.DefaultGrade ?? EquipmentRoller.DefaultGrade;
        if (index < 0 || index >= equipment.GradeVariants.Length) return null;

        var variant = equipment.GradeVariants[index];
        var rarity = stats.Grades.FirstOrDefault(grade => grade.Index == index)?.Rarity ?? variant.Rarity;        return new RolledGrade(index, rarity, variant.Name, variant.Attack, variant.Defense,
            variant.OptionCount, variant.SocketLimit);
    }

    /// <summary>原版 <c>Math.floor(value * max)</c>；越界就拒绝，避免静默取到第 0 档。</summary>
    private static int Draw(Func<double> random, int max)
    {
        var value = random();
        if (double.IsNaN(value) || value < 0 || value >= 1) throw new InvalidOperationException("品级随机值无效");
        return (int)Math.Floor(value * max);
    }

    private static int PickWeighted(IReadOnlyList<int> weights, Func<double> random)
    {
        var total = 0;
        foreach (var weight in weights) total += weight;
        if (total <= 0) return -1;

        var roll = Draw(random, total);
        var sum = 0;
        for (var index = 0; index < weights.Count; index++)
        {
            sum += weights[index];
            if (roll < sum) return index;
        }

        return weights.Count - 1;
    }
}
