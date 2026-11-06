using InotiaStory.Domain.Party;
using InotiaStory.Domain.Story;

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

    /// <summary>
    /// 剧情物品引用（原版 <c>validateStoryItems</c>）：任务目标、接取／交付物品、奖励物品与职业，
    /// 以及剧本命令里给／收／丢／穿的物品，都得落在物品表里。
    ///
    /// 这类错不会崩：写错一个 id，玩家交任务时就是悄悄少给一件东西，或者「给物品」那条命令
    /// 变成空操作。505 个任务、几千条命令，靠眼睛对不出来。
    ///
    /// 原版还校验 <c>campaign.enemyPlacements[].rewardItem</c>；Godot 的战役模型没解析这张表
    /// （敌人由世界索引的刷怪点驱动），这一条暂时没有对象。
    /// </summary>
    public static void ValidateStoryItems(CampaignContent campaign, ItemCatalog items)
    {
        foreach (var quest in campaign.Quests)
        {
            foreach (var goal in quest.Goals)
                if (goal.Kind is "item" or "recruit")
                    Require(items.Items.ContainsKey(goal.Target), quest.Id, "任务目标物品不存在");

            foreach (var handover in quest.OnAcceptItems.Concat(quest.HandoverItems))
                Require(items.Items.ContainsKey(handover.Item), quest.Id, "任务收付物品不存在");

            if (quest.Rewards is not { } rewards) continue;
            foreach (var reward in rewards.Items)
            {
                Require(items.Items.ContainsKey(reward.Item), quest.Id, $"奖励物品不存在 {reward.Item}");
                foreach (var classId in reward.ClassIds)
                    Require(items.ClassSkills.ContainsKey(classId), quest.Id, $"奖励职业不存在 {classId}");
            }
        }

        foreach (var script in campaign.Scripts.Values)
        foreach (var node in script.Nodes)
        foreach (var command in node.Commands)
        {
            var type = StoryType.Text(command, "type");
            if (type is not ("item-give" or "item-take" or "item-drop" or "equip" or "unequip-destroy"))
                continue;

            var item = StoryType.Text(command, "item");
            var found = items.Items.TryGetValue(item, out var entry);
            Require(found, node.Id, "剧情命令物品不存在");
            if (type == "equip")
                Require(entry!.Equipment is not null, node.Id, "剧情穿戴物品需要是装备");
        }
    }

    /// <summary>
    /// 伙伴表（原版 <c>validateCompanions</c>）：外观能在世界里走（有碰撞盒）、职业与四向动作齐、
    /// 技能动作齐、成长表满级、品质合法、固定技能与职业一致；训练表与职业绑定、等级递增；
    /// 徽章品质概率合计 100；佣兵团技能池四项齐全、属性骰两档各五项；
    /// 最后是剧情脚本里 <c>party-join</c>／<c>party-leave</c> 引用的伙伴必须登记成剧情伙伴。
    /// </summary>
    public static void ValidateCompanions(CompanionCatalog catalog, WorldIndex world, SkillCatalog skills,
        CharacterStatsCatalog stats, CampaignContent? campaign = null)
    {
        string[] directions = ["north", "south", "east", "west"];

        foreach (var (id, definition) in catalog.Definitions)
        {
            Require(id == definition.Id, id, "伙伴标识不一致");

            var hasActor = world.Actors.TryGetValue(definition.Actor, out var actor);
            Require(hasActor && actor!.Collision is not null, id, "伙伴缺少可移动外观");

            var character = skills.Classes.FirstOrDefault(entry => entry.Id == definition.ClassId);
            Require(character is not null, id, "伙伴职业不存在");

            foreach (var clip in new[] { "idle", "walk", "attack" })
            foreach (var direction in directions)
                Require(actor!.Clips.ContainsKey($"{clip}-{direction}"), id, $"伙伴动作缺失：{clip}-{direction}");

            // 只有真正带动作的技能才需要四向施法片段；被动技能没有 action。
            foreach (var skillId in character!.SkillIds)
                if (skills.Skills.TryGetValue(skillId, out var skill) && skill.Action is not null)
                    foreach (var direction in directions)
                        Require(actor.Clips.ContainsKey($"skill-{skillId}-{direction}"), id,
                            $"伙伴技能动作缺失：{skillId}-{direction}");

            Require(catalog.Growth.TryGetValue(definition.ClassId, out var growth) &&
                    growth.Length == stats.MaxLevel, id, "伙伴成长等级不完整");
            Require(definition.Quality is null or <= 3, id, "佣兵品质无效");

            foreach (var skillId in definition.FixedSkills)
                Require(catalog.Generation.Training.TryGetValue(skillId, out var training) &&
                        training.ClassId == definition.ClassId, id, "固定技能职业不一致");
        }

        foreach (var (id, training) in catalog.Generation.Training)
        {
            var character = skills.Classes.FirstOrDefault(entry => entry.Id == training.ClassId);
            Require(character is not null && character.SkillIds.Contains(id), id, "佣兵成长技能不存在");
            Require(skills.Skills.TryGetValue(id, out var skill) &&
                    training.RequiredLevels.Length == training.MaxLevel &&
                    training.MaxLevel <= skill.NormalMaxLevel, id, "佣兵技能成长不完整");
            Require(training.RequiredLevels
                    .Select((level, index) => index == 0 || level > training.RequiredLevels[index - 1])
                    .All(ok => ok), id, "佣兵技能成长等级需要递增");
        }

        foreach (var (id, emblem) in catalog.Generation.Emblems)
            Require(emblem.QualityWeights.Length == 4 && emblem.QualityWeights.Sum() == 100, id,
                "徽章品质概率需要合计100");

        foreach (var (classId, pool) in catalog.Generation.GroupPools)
        {
            Require(pool.Length == 4 && pool.All(id => catalog.GroupSkills.ContainsKey(id)), classId,
                "佣兵团技能池不完整");
            Require(catalog.Generation.StatDice.TryGetValue(classId, out var dice) &&
                    dice.Ordinary.Length == 5 && dice.Rare.Length == 5, classId, "佣兵属性骰子不完整");
        }

        if (campaign is null) return;
        foreach (var script in campaign.Scripts.Values)
        foreach (var node in script.Nodes)
        foreach (var command in node.Commands)
        {
            var type = StoryType.Text(command, "type");
            if (type is not ("party-join" or "party-leave")) continue;

            var companion = StoryType.Text(command, "companion");
            Require(catalog.Definitions.TryGetValue(companion, out var definition) &&
                    definition.SourceOrDefault == "story", companion, "剧情伙伴未定义");
        }
    }

    /// <summary>
    /// 对白立绘覆盖（原版 <c>validateStoryPortraits</c>）：人物定义里挂了 <c>portrait</c> 键的，
    /// 那个键必须在界面资源表里有图。
    ///
    /// 原版是拿 <c>world.portraits</c> 的键去查 <c>storyInterface.portraits</c>（触屏版要覆盖全部立绘）；
    /// Godot 的对白直接按人物定义上的键查界面资源表，所以这里逐个人物查——口径更贴近实际取图那一行。
    /// 缺图不会崩：那一句只是没立绘，玩家看到的是「这个人怎么没有脸」。
    /// </summary>
    public static void ValidateStoryPortraits(WorldIndex world, StoryInterfaceAssets face)
    {
        foreach (var (id, actor) in world.Actors)
            if (actor.Portrait is { Length: > 0 } key)
                Require(face.Portraits.ContainsKey(key), id, $"缺少立绘 {key}");
    }

    /// <summary>
    /// 菜单里的职业资料（原版 <c>validateMenuClasses</c>）：职业数一致，每个职业都有预览立绘那一条，
    /// 且技能数与技能格数（15）对得上——缺了它，技能页会把 15 个格子画满空框。
    /// </summary>
    public static void ValidateMenuClasses(MenuPanelsCatalog menu, SkillCatalog skills)
    {
        Require(menu.Classes.Count == skills.Classes.Length, "menuPanels.classes", "职业数量不匹配");
        foreach (var character in skills.Classes)
            Require(menu.Classes.ContainsKey(character.Id) &&
                    character.SkillIds.Length == menu.SkillPositions.Length,
                character.Id, "缺少职业菜单资料或技能排列不匹配");
    }
}
