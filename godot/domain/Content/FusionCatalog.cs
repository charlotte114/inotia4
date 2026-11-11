using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inotia4.Domain.Content;

/// <summary>融合器配方的一条材料。</summary>
public sealed class FusionMaterial
{
    [JsonPropertyName("item")] public string Item { get; init; } = string.Empty;

    [JsonPropertyName("quantity")] public int Quantity { get; init; } = 1;
}

/// <summary>
/// 融合器的一条配方，对应原版 <c>RECIPEBASE</c> 的一行。
///
/// 原版产物字段指向「装备」这个占位条目时，表示这条配方不产出新物品，而是改造
/// 玩家选中的那件装备（混沌改数值、宝石孔多开一格）。内容里用 <see cref="Target"/>
/// 表达这种情况，<see cref="Product"/> 留空。
/// </summary>
public sealed class FusionRecipe
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>原版配方编号（176–244）。任务「把配方放进融合器」按它指认。</summary>
    [JsonPropertyName("recipeId")] public int RecipeId { get; init; }

    [JsonPropertyName("menu")] public string Menu { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>非空时表示改造已有装备，取值目前只有 <c>equipment</c>。</summary>
    [JsonPropertyName("target")] public string? Target { get; init; }

    [JsonPropertyName("product")] public string? Product { get; init; }

    /// <summary>
    /// 每级装备要花的金币：费用＝装备等级 × 这个数。原版的收费公式没反出来
    /// （SO_REVERSE.md §17.8），项目已决定合成一律免费，内容里因此是 0。
    /// </summary>
    [JsonPropertyName("costPerLevel")] public int CostPerLevel { get; init; }

    [JsonPropertyName("materials")] public FusionMaterial[] Materials { get; init; } = [];

    /// <summary>要不要玩家先选一件装备。</summary>
    [JsonIgnore] public bool NeedsTarget => Target == FusionCatalog.EquipmentTarget;
}

/// <summary>融合器的一个菜单页（原版界面上的五个页签之一）。</summary>
public sealed class FusionMenu
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
}

/// <summary>
/// 融合器配方表，对应 <c>fusion.json</c>：原版 <c>RECIPEBASE</c>（配方）＋
/// <c>MIXTUREBASE</c>（材料）两张表的内容化结果，由
/// <c>inotia4/tools/export_fusion_recipes.py</c> 生成，共 69 条、五个菜单。
/// 逆向依据见 <c>inotia4/docs/SO_REVERSE.md</c> §17。
/// </summary>
public sealed class FusionCatalog
{
    public const string PotionMenu = "potion";

    public const string GemMenu = "gem";

    public const string SocketMenu = "socket";

    public const string ChaosMenu = "chaos";

    public const string LegendaryMenu = "legendary";

    /// <summary>产物是「改造选中的装备」而不是新物品。</summary>
    public const string EquipmentTarget = "equipment";

    [JsonPropertyName("version")] public int Version { get; init; }

    [JsonPropertyName("menus")] public FusionMenu[] Menus { get; init; } = [];

    [JsonPropertyName("recipes")] public FusionRecipe[] Recipes { get; init; } = [];

    [JsonIgnore] private Dictionary<string, FusionRecipe>? _byId;

    /// <summary>按 id 取配方；没有就返回 <c>null</c>。</summary>
    public FusionRecipe? Recipe(string id)
    {
        _byId ??= Recipes.ToDictionary(recipe => recipe.Id);
        return _byId.GetValueOrDefault(id);
    }

    /// <summary>某个菜单页下的配方，保持内容里的次序（原版就是按表序显示）。</summary>
    public IReadOnlyList<FusionRecipe> OfMenu(string menu) =>
        Recipes.Where(recipe => recipe.Menu == menu).ToList();

    public static FusionCatalog Parse(JsonElement value)
    {
        var catalog = value.Deserialize<FusionCatalog>() ?? throw new InvalidOperationException("融合器配方表无效");

        if (catalog.Version != 1) throw new InvalidOperationException("融合器配方表版本不认识");
        if (catalog.Menus.Length == 0) throw new InvalidOperationException("融合器配方表没有菜单");
        if (catalog.Menus.Select(menu => menu.Id).Distinct().Count() != catalog.Menus.Length)
            throw new InvalidOperationException("融合器菜单重复");
        if (catalog.Menus.Any(menu => string.IsNullOrWhiteSpace(menu.Id) || string.IsNullOrWhiteSpace(menu.Name)))
            throw new InvalidOperationException("融合器菜单缺 id 或名字");
        if (catalog.Recipes.Length == 0) throw new InvalidOperationException("融合器配方表没有配方");
        if (catalog.Recipes.Select(recipe => recipe.Id).Distinct().Count() != catalog.Recipes.Length)
            throw new InvalidOperationException("融合器配方 id 重复");
        if (catalog.Recipes.Select(recipe => recipe.RecipeId).Distinct().Count() != catalog.Recipes.Length)
            throw new InvalidOperationException("融合器配方编号重复");

        var menus = catalog.Menus.Select(menu => menu.Id).ToHashSet();
        foreach (var recipe in catalog.Recipes)
        {
            if (string.IsNullOrWhiteSpace(recipe.Id) || string.IsNullOrWhiteSpace(recipe.Name))
                throw new InvalidOperationException("融合器配方缺 id 或名字");
            if (!menus.Contains(recipe.Menu))
                throw new InvalidOperationException($"融合器配方 {recipe.Id} 挂到了不存在的菜单 {recipe.Menu}");

            // 产物与目标必须二选一：要么给一件新东西，要么改你选中的那件。
            if ((recipe.Product is null) == (recipe.Target is null))
                throw new InvalidOperationException($"融合器配方 {recipe.Id} 的产物与目标必须二选一");
            if (recipe.Target is not null && recipe.Target != EquipmentTarget)
                throw new InvalidOperationException($"融合器配方 {recipe.Id} 的目标类型不认识：{recipe.Target}");

            if (recipe.Materials.Length == 0)
                throw new InvalidOperationException($"融合器配方 {recipe.Id} 没有材料");
            if (recipe.Materials.Select(material => material.Item).Distinct().Count() != recipe.Materials.Length)
                throw new InvalidOperationException($"融合器配方 {recipe.Id} 的材料重复");
            if (recipe.Materials.Any(material => string.IsNullOrEmpty(material.Item) || material.Quantity <= 0))
                throw new InvalidOperationException($"融合器配方 {recipe.Id} 的材料数量无效");
            if (recipe.CostPerLevel < 0)
                throw new InvalidOperationException($"融合器配方 {recipe.Id} 的费用为负");
        }

        return catalog;
    }

    /// <summary>材料与产物都得是真实物品；材料不能是装备，也不能是拾取物。</summary>
    public void Validate(ItemCatalog items)
    {
        foreach (var recipe in Recipes)
        {
            foreach (var material in recipe.Materials)
            {
                var definition = items.Items.GetValueOrDefault(material.Item);
                if (definition is null || definition.Equipment is not null || definition.IsPickup)
                    throw new InvalidOperationException($"融合器材料不存在或不可用：{recipe.Id} → {material.Item}");
            }

            if (recipe.Product is { } product && items.Items.GetValueOrDefault(product) is null)
                throw new InvalidOperationException($"融合器产物不存在：{recipe.Id} → {product}");
        }
    }
}
