using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Domain;

public sealed record MaterialEnemy(string Name, EnemyLocationHint? Location);

/// <summary>查询材料可能的来源，不打开商店、不掷掉落。箱子和随机商品能出的等级随场景变化。</summary>
public sealed record FusionMaterialSources(
    FusionRecipe? Recipe, string[] Shops, string[] RandomShops, string[] Breakables,
    bool FromChest, MaterialEnemy[] Enemies)
{
    public static FusionMaterialSources Find(string item, FusionCatalog fusion, ShopCatalog shops,
        Drops.DropCatalog drops, BattleContent battle, IReadOnlyDictionary<string, EnemyLocationHint> locations)
    {
        bool InRandomStock(ShopStockRule rule) =>
            rule.Kind == ShopStockRule.KindRandomStock && rule.Attempts > 0 &&
            rule.Profile is { } id && shops.Profiles.TryGetValue(id, out var profile) &&
            profile.Pools.Any(pool => profile.Chances.GetValueOrDefault(pool.Key) > 0 &&
                pool.Value.Any(choice => choice.Weight > 0 &&
                    (choice.Item == item || choice.Tiers?.Any(tier => tier.Item == item) == true)));

        bool CanDrop(string poolId, Dictionary<string, int> chances, Drops.FixedDrop[] fixedDrops, int? level)
        {
            if (chances.GetValueOrDefault("fixed") > 0 &&
                fixedDrops.Any(drop => drop.Weight > 0 && drop.Item == item)) return true;
            if (drops.Pools is null || !drops.Pools.TryGetValue(poolId, out var pool)) return false;
            return pool.Any(group => chances.GetValueOrDefault(group.Key) > 0 &&
                group.Value.Any(choice => choice.Weight > 0 && (level is int at
                    ? Drops.ItemAtLevel(choice, at) == item
                    : choice.Item == item || choice.Tiers?.Any(tier => tier.Item == item) == true)));
        }

        bool FromContainer(Drops.ChestDropRule rule) =>
            rule.Rolls > 0 && CanDrop(rule.Pool, rule.Chances, rule.Fixed, null);

        var enemies = battle.Enemies.Where(enemy => Drops.BreakableKindOf(enemy.Id) is null &&
                drops.Enemies?.GetValueOrDefault(enemy.Id) is { NoNormalDrops: not true, Rolls: > 0 } rule &&
                CanDrop(rule.Pool, rule.Chances, rule.Fixed, rule.Level))
            .OrderBy(enemy => enemy.Level)
            .Select(enemy => new MaterialEnemy(enemy.Name, locations.GetValueOrDefault(enemy.Id)))
            .OrderBy(enemy => enemy.Location is null)
            .ThenBy(enemy => enemy.Location?.Changes)
            .DistinctBy(enemy => enemy.Name).ToArray();
        var breakables = Drops.BreakableEnemyIds
            .Where(pair => drops.Breakables?.GetValueOrDefault(pair.Key) is { } rule && FromContainer(rule))
            .Select(pair => battle.Enemies.FirstOrDefault(enemy => enemy.Id == pair.Value)?.Name)
            .OfType<string>().ToArray();

        return new FusionMaterialSources(fusion.Recipes.FirstOrDefault(recipe => recipe.Product == item),
            shops.Shops.Values.Where(shop => shop.FixedStock.Contains(item)).Select(shop => shop.Name).Distinct().ToArray(),
            shops.Shops.Values.Where(shop => shop.StockRules.Any(InRandomStock)).Select(shop => shop.Name).Distinct().ToArray(),
            breakables, drops.Chests?.Values.Any(FromContainer) == true, enemies);
    }
}
