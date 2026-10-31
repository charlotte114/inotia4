using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain;

/// <summary>
/// 旧存档升级链，对应原版 <c>application/saved-game.ts</c> 的 <c>SAVE_UPGRADES</c>。
///
/// 33 → 34 时剧情运行时从 1 升到 2；旧舞台快照没有新版演出需要的场景和绑定，丢弃舞台
/// 让剧情从当前节点继续，其余进度原样保留。——运行时与舞台快照在 Godot 版会话里不存在
/// （见 <see cref="SessionState"/>），这一步对 Godot 存档只是版本号推进，世界 JSON 原样透传。
/// 34 → 35 把同一技能占多格的旧快捷栏收敛成最后一格。
/// 35 → 36 收紧演员校验：世界场景里重复的同一实例只保留第一份。——同理只推进版本号。
/// 37 只改变写档方式：舞台外观不再写入，读档时重新解析。旧档里的完整外观仍然可读。
/// </summary>
public static class SavedGameUpgrades
{
    private static void Upgrade33(SaveGame game)
    {
        // 原版把 runtime.version 1→2 并丢弃旧舞台；Godot 版会话没有 runtime 字段，跳过。
        game.Format = 34;
    }

    private static void Upgrade34(SaveGame game)
    {
        foreach (var owner in game.Session.Bag.Shortcuts)
        {
            var deduped = ShortcutLayout.DedupeSkills(owner.Row);
            for (var index = 0; index < owner.Row.Count; index++)
                owner.Row[index] = index < deduped.Length ? deduped[index] : null;
        }

        game.Format = 35;
    }

    private static void Upgrade35(SaveGame game)
    {
        // 原版隐藏场景快照里的重复演员并丢弃带重复演员的舞台；Godot 版无场景快照，跳过。
        game.Format = 36;
    }

    private static void Upgrade36(SaveGame game)
    {
        game.Format = SaveGameStore.SaveFormat;
    }

    public static SaveGame Upgrade(SaveGame game)
    {
        if (game.Format == SaveGameStore.SaveFormat) return game;
        if (!SaveGameStore.IsReadableSaveFormat(game.Format))
            throw new InvalidOperationException("存档版本不受支持");
        var upgraded = Clone(game);
        while (upgraded.Format != SaveGameStore.SaveFormat)
        {
            switch (upgraded.Format)
            {
                case 33: Upgrade33(upgraded); break;
                case 34: Upgrade34(upgraded); break;
                case 35: Upgrade35(upgraded); break;
                case 36: Upgrade36(upgraded); break;
                default: throw new InvalidOperationException("存档版本不受支持");
            }
        }

        return upgraded;
    }

    /// <summary>原版 <c>structuredClone(game)</c>：整份存档深拷贝，升级在副本上进行。</summary>
    private static SaveGame Clone(SaveGame game) =>
        System.Text.Json.JsonSerializer.Deserialize<SaveGame>(
            System.Text.Json.JsonSerializer.Serialize(game, SaveGameStore.JsonOptions),
            SaveGameStore.JsonOptions) ?? throw new InvalidOperationException("存档深拷贝失败");

    /// <summary>已删除的道具在旧档里换成可用的消耗品。</summary>
    private static readonly Dictionary<string, string> LegacyBagReplacements = new()
    {
        ["handbag"] = "healing-potion-m",
        ["small-bag"] = "healing-potion-l",
        ["backpack"] = "healing-potion-xl",
        ["infinity-bag"] = "elixir",
    };

    private static readonly HashSet<string> LegacyRemovedItems =
    [
        "novice-dice", "standard-dice", "advanced-dice", "supreme-dice", "chaos-dice", "stats-reset-spell",
    ];

    private static bool IsLegacy(string? id) =>
        !string.IsNullOrEmpty(id) &&
        (LegacyBagReplacements.ContainsKey(id) || LegacyRemovedItems.Contains(id));

    private static string Replace(string id) => LegacyBagReplacements.GetValueOrDefault(id, id);

    /// <summary>
    /// 已删除的道具在旧档里这样处理：扩容背包换成可用的消耗品，其余直接丢弃。
    /// 丢弃时必须同时清掉格位与快捷栏引用，否则背包自检会拒绝整份存档。
    /// 原版还清奖励收据（receipts）与地面掉落（groundLoot）；这两个子系统在 Godot 版
    /// 会话里还没有，缺席的那两处不迁移。
    /// </summary>
    public static SaveGame MigrateLegacyItems(SaveGame game)
    {
        var session = game.Session;
        var needsMigration =
            session.Bag.Instances.Any(entry => IsLegacy(entry.ItemId)) ||
            session.Bag.Shortcuts.Any(owner => owner.Row.Any(slot => slot?.Kind == "item" && IsLegacy(slot.Id))) ||
            session.Shops.Stock.Any(pair => pair.Value.Any(offer => IsLegacy(offer.Instance.ItemId)));
        if (!needsMigration) return game;

        var migrated = Clone(game);
        var s = migrated.Session;
        var removedIds = new HashSet<string>();
        s.Bag.Instances = s.Bag.Instances
            .Select(entry => ReplaceInstanceItem(entry, Replace(entry.ItemId)))
            .Where(entry =>
            {
                if (!LegacyRemovedItems.Contains(entry.ItemId)) return true;
                removedIds.Add(entry.Id);
                return false;
            })
            .ToList();
        if (removedIds.Count > 0)
        {
            foreach (var key in s.Bag.Pouches.Keys.ToList())
                s.Bag.Pouches[key] = s.Bag.Pouches[key]
                    .Where(id => id is null || !removedIds.Contains(id)).ToList();
            s.Bag.AllCells = s.Bag.AllCells
                .Where(id => id is null || !removedIds.Contains(id)).ToList();
        }

        foreach (var owner in s.Bag.Shortcuts)
        for (var index = 0; index < owner.Row.Count; index++)
        {
            var slot = owner.Row[index];
            if (slot?.Kind != "item") continue;
            if (LegacyRemovedItems.Contains(slot.Id)) owner.Row[index] = null;
            else owner.Row[index] = slot with { Id = Replace(slot.Id) };
        }

        foreach (var pair in s.Shops.Stock)
            pair.Value.RemoveAll(offer => LegacyRemovedItems.Contains(offer.Instance.ItemId));

        return migrated;
    }

    /// <summary>实例的物品 id 是 init 属性，换 id 用 JSON 克隆（原版是就地改字段）。</summary>
    private static ItemInstance ReplaceInstanceItem(ItemInstance instance, string itemId)
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(instance, SaveGameStore.JsonOptions)!;
        node["itemId"] = itemId;
        return System.Text.Json.JsonSerializer.Deserialize<ItemInstance>(node, SaveGameStore.JsonOptions)!;
    }
}
