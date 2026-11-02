using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 一档泉水。等级达到 <see cref="UnlockLevel"/> 才有机会随机到它，所以等级越高水越杂。
/// 对应原版 <c>src/domain/springs.ts</c> 的 <c>SpringDefinition</c>。
/// </summary>
public sealed class SpringDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("unlockLevel")] public int UnlockLevel { get; init; }
}

/// <summary>
/// 一条泉水效果。同一档内按 <see cref="Weight"/> 随机，<see cref="Text"/> 是原版喝完那句提示。
/// </summary>
public sealed class SpringEffect
{
    [JsonPropertyName("spring")] public string Spring { get; init; } = string.Empty;

    /// <summary><c>heal</c>／<c>heal-mana</c>／<c>buff</c>／<c>spawn</c>／<c>skill-point</c>。</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("weight")] public int Weight { get; init; }

    [JsonPropertyName("text")] public string Text { get; init; } = string.Empty;

    /// <summary><c>heal</c> 的回血百分比。</summary>
    [JsonPropertyName("percent")] public int? Percent { get; init; }

    /// <summary><c>buff</c> 要施加的状态，取自 <c>BATTLE_BUFF_KEYS</c>。</summary>
    [JsonPropertyName("buff")] public string? Buff { get; init; }

    /// <summary>原版机制未确证的状态只留行号，不产生效果。</summary>
    [JsonPropertyName("buffRow")] public int? BuffRow { get; init; }

    /// <summary><c>spawn</c> 要出现的敌人。</summary>
    [JsonPropertyName("enemy")] public string? Enemy { get; init; }

    /// <summary><c>skill-point</c> 加多少点。</summary>
    [JsonPropertyName("points")] public int? Points { get; init; }
}

/// <summary>
/// 恢复泉水目录（<c>public/content/springs.json</c>，5 档 20 条效果）。
/// 规则来自 <c>CHAR_MakeSpring</c>（0x18c648）与 <c>CHAR_DrinkSpring</c>（0x18c6b4）。
/// </summary>
public sealed class SpringCatalog
{
    [JsonPropertyName("version")] public int Version { get; init; }

    /// <summary>喝过之后换成的外观（原版把泉水改写成没有液体的水井，且它没有 NPC 功能）。</summary>
    [JsonPropertyName("empty")] public string Empty { get; init; } = string.Empty;

    [JsonPropertyName("springs")] public SpringDefinition[] Springs { get; init; } = [];

    [JsonPropertyName("effects")] public SpringEffect[] Effects { get; init; } = [];

    /// <summary>读入并校验，口径照搬原版 <c>parseSprings</c>：缺字段就在加载时报错。</summary>
    public static SpringCatalog Parse(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("泉水内容格式不正确");
        var catalog = value.Deserialize<SpringCatalog>()
                      ?? throw new InvalidOperationException("泉水内容格式不正确");
        if (catalog.Version != 1) throw new InvalidOperationException("泉水内容格式不正确");
        if (string.IsNullOrEmpty(catalog.Empty)) throw new InvalidOperationException("泉水内容缺少喝空后的外观");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spring in catalog.Springs)
        {
            if (string.IsNullOrEmpty(spring.Id) || string.IsNullOrEmpty(spring.Name) || spring.UnlockLevel <= 0)
                throw new InvalidOperationException($"泉水档位不正确：{spring.Id}");
            ids.Add(spring.Id);
        }

        foreach (var effect in catalog.Effects)
        {
            if (!ids.Contains(effect.Spring))
                throw new InvalidOperationException($"泉水效果挂到了不存在的档位：{effect.Spring}");
            if (effect.Weight <= 0 || string.IsNullOrEmpty(effect.Text))
                throw new InvalidOperationException($"泉水效果不完整：{effect.Spring}");
        }

        return catalog;
    }
}

/// <summary>
/// 泉水的两次掷骰。对应原版 <c>rollSpring</c> 与 <c>rollSpringEffect</c>。
/// </summary>
public static class SpringRoll
{
    /// <summary>
    /// 原版 <c>CHAR_MakeSpring</c>：按角色等级决定这次最高能到哪一档，
    /// 再在「能喝到的档位」里均匀随机一个。
    /// </summary>
    public static SpringDefinition Roll(SpringCatalog catalog, int level, Func<double> random)
    {
        var unlocked = catalog.Springs.Where(spring => level >= spring.UnlockLevel).ToList();
        if (unlocked.Count == 0) throw new InvalidOperationException($"没有等级 {level} 能喝到的泉水");
        var index = Math.Min(unlocked.Count - 1, (int)Math.Floor(random() * unlocked.Count));
        return unlocked[index];
    }

    /// <summary>
    /// 原版 <c>CHAR_DrinkSpring</c>：在这一档的候选效果里按权重随机一条。
    /// 原版掷的是 0..9999 的定值骰，权重和不足 10000 时会落空走通用提示；
    /// 这里按权重归一化、不做落空分支，差异记在 <c>work/findings/</c>（与原版一致的处理）。
    /// </summary>
    public static SpringEffect RollEffect(SpringCatalog catalog, string spring, Func<double> random)
    {
        var candidates = catalog.Effects.Where(effect => effect.Spring == spring).ToList();
        if (candidates.Count == 0) throw new InvalidOperationException($"泉水 {spring} 没有可用效果");

        var total = candidates.Sum(effect => effect.Weight);
        var roll = random() * total;
        foreach (var effect in candidates)
        {
            roll -= effect.Weight;
            if (roll < 0) return effect;
        }

        return candidates[^1];
    }
}
