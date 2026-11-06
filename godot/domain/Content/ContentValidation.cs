namespace InotiaStory.Domain.Content;

/// <summary>
/// 内容关系校验（原版 <c>src/application/content-validation.ts</c> 里不依赖 shape 解析的那批）。
///
/// 原版的 <c>shape()</c> 同时干两件事：校验字段形状、把值转成目录对象。Godot 用反序列化
/// 顶替了解析那半，但「引用的 id 存不存在」这类关系**反序列化管不了**——写错一个技能名、
/// 商店卖一件不存在的物品，都会静默变成空引用，直到玩家点开那个面板才炸。
///
/// 所以这里只做关系校验：原版 <c>parseWardrobe</c>、<c>parseBattle</c> 那类「顺便解析」的
/// 不重复实现，只搬 <c>validate*</c> 函数体。
/// 校验失败一律抛 <see cref="InvalidDataException"/>，与原版 <c>requireValue</c> 的 Error 对应。
/// </summary>
public static class ContentValidation
{
    /// <summary>原版 <c>requireValue(condition, path, message)</c>。</summary>
    private static void Require(bool condition, string path, string message)
    {
        if (!condition) throw new InvalidDataException($"内容无效 {path}: {message}");
    }

    /// <summary>
    /// 物品技能候选与职业技能表逐项对齐（原版 <c>validateItemSkills</c>）。
    ///
    /// 两份表分别来自 items.json 与 battle.json，顺序也必须一致——技能树的候选顺序决定
    /// 玩家点出来的技能顺序，错一位就是「点了火球学到冰箭」。
    /// </summary>
    public static void ValidateItemSkills(ItemCatalog items, SkillCatalog skills)
    {
        Require(items.ClassSkills.Count == skills.Classes.Length, "items.classSkills", "职业数量不匹配");

        foreach (var character in skills.Classes)
        {
            var candidates = items.ClassSkills.GetValueOrDefault(character.Id);
            Require(candidates is not null, character.Id, "物品技能候选缺少这个职业");
            Require(candidates!.SequenceEqual(character.SkillIds), character.Id, "物品技能候选与职业不匹配");
        }
    }

    /// <summary>
    /// 商店引用的物品与地图（原版 <c>validateShops</c>）。
    ///
    /// 固定商品还要求「不是拾取物」——那类条目是地上的掉落物，放进柜台会卖出一个
    /// 打开就报错的空物品。
    /// </summary>
    public static void ValidateShops(ShopCatalog shops, ItemCatalog items, WorldIndex world)
    {
        foreach (var (id, shop) in shops.Shops)
        {
            Require(id == shops.LampShop || world.Actors.ContainsKey(id), id, "商店人物不存在");
            foreach (var item in shop.FixedStock)
                Require(items.Items.TryGetValue(item, out var entry) && entry.Pickup is null, id,
                    $"固定商品不存在 {item}");
        }

        foreach (var profile in shops.Profiles.Values)
        foreach (var pool in profile.Pools.Values)
        foreach (var choice in pool)
        {
            // 分档商品按等级换名，两种形态都要落在物品表里。
            var candidates = choice.Tiers is { Length: > 0 } tiers
                ? tiers.Select(tier => tier.Item)
                : [choice.Item];
            foreach (var item in candidates)
                if (item is { Length: > 0 })
                    Require(items.Items.ContainsKey(item), "shops.profiles", $"随机商品不存在 {item}");
        }

        foreach (var id in shops.Equipment.Keys)
            Require(items.Items.TryGetValue(id, out var entry) && entry.Equipment is not null, id, "随机装备不存在");

        foreach (var map in world.Maps)
            Require(shops.MapShopLevels.ContainsKey(map.Id), map.Id, "地图商品等级不存在");
    }

    /// <summary>
    /// 角色数值表与物品表互为镜像（原版 <c>validateCharacterStats</c>）：
    /// 每件装备/宝石/卷轴都要有对应数值，反过来每条数值也要有对应物品。
    /// </summary>
    public static void ValidateCharacterStats(CharacterStatsCatalog stats, ItemCatalog items, SkillCatalog skills)
    {
        foreach (var character in skills.Classes)
            Require(stats.Classes.ContainsKey(character.Id), "characterStats", $"职业缺失 {character.Id}");

        foreach (var (id, item) in items.Items)
        {
            if (item.Equipment is not null)
                Require(stats.Equipment.ContainsKey(id), "characterStats", $"装备缺失 {id}");
            if (item.Use?.Kind == ItemUseRules.Socket)
                Require(stats.Gems.ContainsKey(id), "characterStats", $"宝石缺失 {id}");
        }

        foreach (var id in stats.Equipment.Keys)
            Require(items.Items.TryGetValue(id, out var entry) && entry.Equipment is not null, "characterStats",
                $"装备引用无效 {id}");

        foreach (var id in stats.Gems.Keys)
            Require(items.Items.TryGetValue(id, out var entry) && entry.Use?.Kind == ItemUseRules.Socket,
                "characterStats", $"宝石引用无效 {id}");

        foreach (var (id, kinds) in stats.Enchantments)
        {
            Require(items.Items.TryGetValue(id, out var entry) && entry.Use?.Kind == ItemUseRules.Enchant,
                "characterStats", $"卷轴引用无效 {id}");

            // 附魔rule按装备类型分组（weapon / armor / …），每个类型至少要有一件装备能承接。
            foreach (var kind in kinds.Keys)
            {
                var found = items.Items.Values.Any(item => item.Equipment is not null && item.Kind == kind);
                Require(found, "characterStats", $"装备类型无效 {kind}");
            }
        }
    }
}
