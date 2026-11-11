using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;

namespace Inotia4.Domain;

/// <summary>合成材料条目。</summary>
public sealed class CraftingMaterial
{
    [JsonPropertyName("item")] public string Item { get; init; } = string.Empty;

    [JsonPropertyName("quantity")] public int Quantity { get; init; } = 1;
}

/// <summary>一档合成（<c>chaos</c> 或 <c>epic-chaos</c>）。</summary>
public sealed class CraftingOperation
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>每级装备要花的金币：费用＝装备等级 × 这个数。</summary>
    [JsonPropertyName("costPerLevel")] public int CostPerLevel { get; init; }

    [JsonPropertyName("materials")] public CraftingMaterial[] Materials { get; init; } = [];

    [JsonPropertyName("rule")] public CraftingRule Rule { get; init; } = new();
}

/// <summary>合成对装备数值的改动规则，与混沌卷轴同一套。</summary>
public sealed class CraftingRule
{
    [JsonPropertyName("valueDelta")] public int[] ValueDelta { get; init; } = [0, 0];

    [JsonPropertyName("valueBounds")] public int[] ValueBounds { get; init; } = [0, 100];

    [JsonPropertyName("levelDiceDivisor")] public int LevelDiceDivisor { get; init; } = 1;

    [JsonPropertyName("levelClampDivisor")] public int LevelClampDivisor { get; init; } = 1;
}

/// <summary>合成目录，对应 <c>crafting.json</c>：固定两档。</summary>
public sealed class CraftingCatalog
{
    [JsonPropertyName("operations")] public Dictionary<string, CraftingOperation> Operations { get; init; } = new();

    public const string ChaosTier = "chaos";
    public const string EpicChaosTier = "epic-chaos";

    /// <summary>
    /// 解析并校验合成目录。原版 <c>parseCrafting</c> 要求恰好两档、每档四样材料、
    /// 数值上下限分别是 0–150 与 0–200；对不上就是内容坏了，直接拒绝。
    /// </summary>
    public static CraftingCatalog Parse(JsonElement value)
    {
        var catalog = value.Deserialize<CraftingCatalog>() ?? throw new InvalidOperationException("合成目录无效");
        if (catalog.Operations.Count != 2) throw new InvalidOperationException("合成目录无效");

        foreach (var tier in new[] { ChaosTier, EpicChaosTier })
        {
            if (!catalog.Operations.TryGetValue(tier, out var operation) ||
                string.IsNullOrWhiteSpace(operation.Name) ||
                operation.CostPerLevel < 0 ||
                operation.Materials.Length != 4 ||
                operation.Materials.Select(material => material.Item).Distinct().Count() != 4 ||
                operation.Materials.Any(material => string.IsNullOrEmpty(material.Item) || material.Quantity <= 0))
                throw new InvalidOperationException("合成目录无效");

            var rule = operation.Rule;
            if (rule.LevelDiceDivisor <= 0 || rule.LevelClampDivisor <= 0 ||
                rule.ValueDelta.Length != 2 || rule.ValueBounds.Length != 2 ||
                rule.ValueDelta[0] > rule.ValueDelta[1] || rule.ValueBounds[0] > rule.ValueBounds[1] ||
                rule.ValueBounds[0] != 0 || rule.ValueBounds[1] != (tier == ChaosTier ? 150 : 200))
                throw new InvalidOperationException("合成目录无效");
        }

        return catalog;
    }

    /// <summary>材料必须是普通物品：不能是装备，也不能是拾取物。</summary>
    public void Validate(ItemCatalog items)
    {
        foreach (var operation in Operations.Values)
            foreach (var material in operation.Materials)
            {
                var definition = items.Items.GetValueOrDefault(material.Item);
                if (definition is null || definition.Equipment is not null || definition.IsPickup)
                    throw new InvalidOperationException($"合成材料不存在：{material.Item}");
            }
    }

    /// <summary>合成被拒的原因，界面按它取文案。</summary>
    public static class Notice
    {
        public const string Target = "craft-target";
        public const string Incompatible = "craft-incompatible";
        public const string Epic = "craft-epic";
        public const string NeedsChaos = "craft-needs-chaos";
        public const string Max = "craft-max";
        public const string Money = "craft-money";
        public const string Materials = "craft-materials";

        /// <summary>传说装备那一页一条配方都没学会（原版 35299）。</summary>
        public const string NoRecipe = "craft-no-recipe";
    }
}

/// <summary>合成被拒。原版同名字段带着提示类别。</summary>
public sealed class CraftingError(string notice) : Exception("无法进行合成")
{
    public string Notice { get; } = notice;
}

/// <summary>一次合成的报价：目标、背包版本、花费。确认时要拿同一份报价复核。</summary>
public sealed record CraftingQuote(string Tier, string Target, int Revision, int Cost);

/// <summary>
/// 装备合成，对应原版 <c>crafting.ts</c> 的 <c>EquipmentCrafting</c>。
///
/// 流程是「先核对 → 出报价 → 确认时再核对 → 一次性提交」：报价里记着背包版本，
/// 提交时版本变了就作废，免得玩家在说明面板改过装备还按旧价合成。
/// </summary>
public sealed class EquipmentCrafting(CraftingCatalog catalog, ItemCatalog items, Session session, Bag bag)
{
    public CraftingCatalog Catalog => catalog;

    public Bag Bag => bag;

    /// <summary>这件装备现在能不能合成这一档；能就返回 <c>null</c>。</summary>
    public string? TargetProblem(string tier, string? target)
    {
        var entry = target is null ? null : bag.Get(target);
        if (entry is null || !bag.Entries.Any(item => item.Id == target)) return CraftingCatalog.Notice.Target;

        var definition = items.Get(entry.ItemId);
        var kind = definition.PriceKind;
        if (entry.Numbers is null || definition.Equipment is null ||
            (kind != "weapon" && kind != "armor"))
            return CraftingCatalog.Notice.Incompatible;

        var chaos = entry.Numbers.Chaos;
        if (tier == CraftingCatalog.ChaosTier)
        {
            if (chaos?.Tier == CraftingCatalog.EpicChaosTier) return CraftingCatalog.Notice.Epic;
            if ((chaos?.ValuePercent ?? 100) >= catalog.Operations[CraftingCatalog.ChaosTier].Rule.ValueBounds[1])
                return CraftingCatalog.Notice.Max;
        }
        else
        {
            if (chaos is null) return CraftingCatalog.Notice.NeedsChaos;
            if (chaos.Tier == CraftingCatalog.EpicChaosTier &&
                chaos.ValuePercent >= catalog.Operations[CraftingCatalog.EpicChaosTier].Rule.ValueBounds[1])
                return CraftingCatalog.Notice.Max;
        }

        return null;
    }

    public CraftingQuote Quote(string tier, string? target)
    {
        if (target is null) throw new CraftingError(CraftingCatalog.Notice.Target);
        if (TargetProblem(tier, target) is { } problem) throw new CraftingError(problem);

        var entry = bag.Get(target)!;
        var operation = catalog.Operations[tier];
        var cost = items.Get(entry.ItemId).Level * operation.CostPerLevel;

        if (operation.Materials.Any(material => bag.Count(material.Item) < material.Quantity))
            throw new CraftingError(CraftingCatalog.Notice.Materials);
        if (session.Money < cost) throw new CraftingError(CraftingCatalog.Notice.Money);

        return new CraftingQuote(tier, target, bag.Revision, cost);
    }

    public void Commit(CraftingQuote quote, Func<double> random)
    {
        if (bag.Revision != quote.Revision) throw new CraftingError(CraftingCatalog.Notice.Target);

        var current = Quote(quote.Tier, quote.Target);
        var entry = bag.Get(current.Target)!;
        var operation = catalog.Operations[current.Tier];
        var definition = items.Get(entry.ItemId);

        var chaos = ChaosEquipment.RollChaos(definition.Level, entry, current.Tier,
            new ChaosRule(operation.Rule.ValueDelta, operation.Rule.ValueBounds,
                operation.Rule.LevelDiceDivisor, operation.Rule.LevelClampDivisor),
            random);

        // 掷骰的回调可能改过背包或金币，这里再核一次。
        if (bag.Revision != current.Revision) throw new CraftingError(CraftingCatalog.Notice.Target);
        Quote(current.Tier, current.Target);

        // 三步写操作包进事务：中途抛错就整体回滚，不留「扣了材料没换到装备」的半写状态
        //（原版 commit 的最后一行是 session.transaction）。
        session.Transaction(() =>
        {
            bag.ApplyChaos(current.Target, chaos, current.Revision);
            foreach (var material in operation.Materials) bag.Remove(material.Item, material.Quantity);
            // 原版配方表里没有费用字段，合成一律不收费；保留报价里的 Cost 只为兼容旧档与界面。
            if (current.Cost > 0) session.SpendMoney(current.Cost);
        });
    }
}
