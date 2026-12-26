namespace Inotia4.Domain.Tests;

internal static class AssistTests
{
    public static void Register(Harness run)
    {
        run.Case("自动拾取默认关闭，切换五档装备品质后可重读，坏设置不启用", () =>
        {
            string? raw = null;
            AssistSettings Load() => new(_ => raw, (_, text) => raw = text);
            var settings = Load();
            run.Null(settings.PickupMinRarity);
            for (var rarity = 0; rarity <= 4; rarity++)
            {
                settings.CyclePickup();
                run.Equal(rarity, Load().PickupMinRarity);
            }
            settings.CyclePickup();
            run.Null(Load().PickupMinRarity);
            raw = """{"pickupMinRarity":5}""";
            run.Null(Load().PickupMinRarity);
            raw = "{";
            run.Null(Load().PickupMinRarity);
        });

        run.Case("自动拾取按装备的掉落品质筛选，任务物品和金币照收，仍能走近拾取低品质装备", () =>
        {
            var loot = new GroundLootStore();
            var items = new ItemCatalog();
            items.Items["sword"] = new ItemDefinition { Equipment = new EquipmentSlotDefinition() };
            items.Items["quest"] = new ItemDefinition();
            var stats = new CharacterStatsCatalog { Grades = [new GradeDefinition { Rarity = 3 }] };
            stats.Equipment["sword"] = new EquipmentNumbers { DefaultGrade = 0 };
            var filter = new AutoPickup(3, items, stats, _ => true);
            static Drops.DropReward Gear(int rarity) => new Drops.DropReward.ItemDrop("sword",
                Roll: new Drops.DropRoll(0, "", 0, 0, 0, 0, rarity, false));
            loot.Add("a", 60, 0, [Gear(2), Gear(3), Gear(4), new Drops.DropReward.ItemDrop("sword"),
                new Drops.DropReward.ItemDrop("quest"), new Drops.DropReward.MoneyDrop(9)]);
            run.Equal(0, loot.CollectNearby("a", 0, 0, _ => true).Count);
            var rejected = 0;
            var taken = loot.CollectNearby("a", 0, 0, _ => true, _ => rejected++, filter);
            run.Equal(5, taken.Count);
            run.Equal(0, rejected, "过滤不触发背包满提示");
            run.True(loot.ForMap("a").Single().Reward is Drops.DropReward.ItemDrop { Roll.Rarity: 2 });
            run.Equal(1, loot.CollectNearby("a", 48, 12, _ => true, autoPickup: filter).Count);
        });

        run.Case("自动拾取遵守地图、距离、地形和落地限制，接收失败仍留在地上", () =>
        {
            var loot = new GroundLootStore();
            var filter = new AutoPickup(0, new ItemCatalog(), new CharacterStatsCatalog(), p => p.X < 20);
            loot.Add("a", 40, 0, [new Drops.DropReward.MoneyDrop(1)]);
            loot.Add("a", 0, AutoPickup.Radius + 1, [new Drops.DropReward.MoneyDrop(2)]);
            loot.Add("b", 0, 0, [new Drops.DropReward.MoneyDrop(3)]);
            loot.AddFlying("a", (0, 0), (0, AutoPickup.Radius, 0), "mana", 60);
            var revision = loot.Revision;
            run.Equal(0, loot.CollectNearby("a", 0, 0, _ => true, autoPickup: filter).Count);
            run.Equal(revision, loot.Revision);
            loot.Advance("a", 60);
            var rejected = 0;
            run.Equal(0, loot.CollectNearby("a", 0, 0, _ => false, _ => rejected++, filter).Count);
            run.Equal(1, rejected);
            run.Equal(1, loot.CollectNearby("a", 0, 0, _ => true, autoPickup: filter).Count);
            run.Equal(2, loot.ForMap("a").Count);
            run.Equal(1, loot.ForMap("b").Count);
        });
    }
}
