namespace Inotia4.Domain.Tests;

internal static class TestData
{
    /// <summary>被动修正的比对口径必须和基准脚本一致：只取该运算种类真正用到的操作数。</summary>
    internal static string DescribeModifier(AttributeModifier modifier)
    {
        var operation = modifier.Operation;
        var value = operation.Kind switch
        {
            "multiply" => operation.Factor,
            "divide" => operation.Divisor,
            "keep" => 0,
            _ when operation.Kind.EndsWith("-thousandth") => operation.RatePerThousand,
            _ => operation.Amount,
        };
        return $"{modifier.Attribute}:{operation.Kind}:{value}";
    }

    internal static BattleBuffEffect MakeBuff(int durationMs, int maxStacks = 1, int tickMs = 0,
        List<BuffPeriodicEffect>? periodic = null, List<AttributeModifier>? modifiers = null,
        List<string>? states = null, BuffSimulationFrames? frames = null, List<BuffLoopEffect>? loops = null) => new()
    {
        DurationMs = durationMs,
        TickMs = tickMs,
        MaxStacks = maxStacks,
        Periodic = periodic ?? [],
        Modifiers = modifiers ?? [],
        States = states ?? [],
        SimulationFrames = frames,
        LoopEffects = loops,
    };

    internal static string DescribeSkillEvent(SkillEvent skillEvent) => skillEvent switch
    {
        UnitsEvent units => $"units:{units.Cues.Count}@{units.Frame}",
        SummonEvent summon => $"summon:{string.Join(",", summon.Creatures.Select(creature => creature.EnemyId))}@{summon.Frame}",
        FeedbackEvent feedback => $"feedback@{feedback.Frame}",
        CaptureTargetsEvent capture => $"capture-targets@{capture.Frame}",
        CapturedEffectEvent captured => $"captured-effect@{captured.Frame}",
        CastEvent cast => $"cast@{cast.Frame}",
        CasterEvent caster => $"caster@{caster.Frame}",
        SwingEvent swing => $"swing@{swing.Frame}",
        ImpactEvent impact => $"impact@{impact.Frame}",
        SpawnEvent spawn => $"spawn@{spawn.Frame}",
        ScreenEvent screen => $"screen@{screen.Frame}",
        _ => throw new Exception($"未知事件：{skillEvent.GetType().Name}"),
    };

    internal static string Join(JsonElement array) =>
        string.Join(",", array.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Number
            ? item.GetRawText()
            : item.GetString()));

    internal static float PathLength(Vec2 start, IReadOnlyList<Vec2> path)
    {
        var total = 0f;
        var previous = start;
        foreach (var point in path)
        {
            total += GoalQuery.Distance(previous, point);
            previous = point;
        }

        return total;
    }

    internal static CollisionGrid Grid(string[] rows, int tileSize = 16)
    {
        var columns = rows[0].Length;
        var blocked = new List<bool>(rows.Length * columns);
        foreach (var row in rows)
        {
            foreach (var cell in row) blocked.Add(cell == '#');
        }

        return new CollisionGrid(new MapDefinition
        {
            TileSize = tileSize,
            Columns = columns,
            Rows = rows.Length,
            Width = columns * tileSize,
            Height = rows.Length * tileSize,
            Blocked = blocked.ToArray(),
        });
    }

    internal static string? FindContentRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "public", "content", "world.json");
            if (File.Exists(candidate)) return Path.Combine(directory.FullName, "public");
            directory = directory.Parent;
        }

        return null;
    }

    internal static (ShopCatalog Catalog, ItemCatalog Items, CharacterStatsCatalog Stats) ReadShops(string root){
        var items = JsonSerializer.Deserialize<ItemCatalog>(
            File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
        var stats = JsonSerializer.Deserialize<CharacterStatsCatalog>(
            File.ReadAllText(Path.Combine(root, "content", "character-stats.json")))!;
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "content", "shops.json")));
        return (ShopCatalog.Parse(document.RootElement, stats), items, stats);
    }

    internal static CharacterStatsCatalog ReadStats(string root) =>
        JsonSerializer.Deserialize<CharacterStatsCatalog>(
            File.ReadAllText(Path.Combine(root, "content", "character-stats.json")))!;

    internal static SkillCatalog ReadSkills(string root)
    {
        var catalog = JsonSerializer.Deserialize<SkillCatalog>(
            File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;
        catalog.Prepare();
        return catalog;
    }

    internal static BattleContent ReadBattle(string root) =>
        JsonSerializer.Deserialize<BattleContent>(
            File.ReadAllText(Path.Combine(root, "content", "battle.json")), SkillActionJson.Options)!;

    internal static (BattleCharacter Hero, PartyRoster Party) ReadParty(string root, string classId)
    {
        var stats = ReadStats(root);
        var items = JsonSerializer.Deserialize<ItemCatalog>(
            File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
        var companions = JsonSerializer.Deserialize<CompanionCatalog>(
            File.ReadAllText(Path.Combine(root, "content", "companions.json")))!;
        var hero = new BattleCharacter(classId, stats, items);
        return (hero, new PartyRoster(hero, stats, items, companions, () => { }));
    }

    internal static ShopOffer FakeOffer(string id) => new()
    {
        Id = id,
        Instance = new ItemInstance { Id = id, ItemId = "healing-potion-s" },
        Limited = true,
        Concealed = false,
    };

    internal static ItemDefinition Def(string name, string category, string? slot = null, bool stackable = true,
        ItemUse? use = null, int level = 1, int sockets = 0, bool enchantable = false, bool locked = false,
        bool twoHanded = false, bool dualWield = false, string? priceKind = null, bool discardable = true,
        string[]? classes = null)
    {
        return new ItemDefinition
        {
            Name = name,
            Category = category,
            Stackable = stackable,
            Discardable = discardable,
            Level = level,
            PriceKind = priceKind,
            Use = use,
            Equipment = slot is null
                ? null
                : new EquipmentSlotDefinition
                {
                    // 空表是「谁都不能穿」；夹具默认给暗黑骑士，供各测试按需覆盖。
                    Slot = slot, Classes = classes ?? ["dark-knight"], TwoHanded = twoHanded, DualWield = dualWield,
                    Locked = locked, SocketCapacity = sockets, Enchantable = enchantable,
                },
        };
    }

    internal static ItemCatalog CatalogOf(params (string Id, ItemDefinition Definition)[] items)
    {
        var catalog = new ItemCatalog();
        foreach (var (id, definition) in items) catalog.Items[id] = definition;
        return catalog;
    }

    internal static JsonObject DropCatalogNode(int version = 2) => new JsonObject
    {
        ["version"] = version,
        ["questItems"] = new JsonObject
        {
            ["enemy-slime-1"] = new JsonArray(
                new JsonObject { ["item"] = "slime-jelly", ["threshold"] = 50 }),
        },
        ["chests"] = new JsonObject
        {
            ["ordinary"] = new JsonObject
            {
                ["pool"] = "slime", ["rolls"] = 1,
                ["chances"] = new JsonObject
                {
                    ["money"] = 100, ["equipment"] = 0, ["consumable"] = 0,
                    ["upgrade"] = 0, ["crafting"] = 0, ["misc"] = 0, ["unique"] = 0, ["fixed"] = 0,
                },
                ["fixed"] = new JsonArray(),
                ["uniqueChance"] = new JsonObject { ["numerator"] = 100, ["levelOffset"] = 2 },
            },
            ["improved"] = new JsonObject
            {
                ["pool"] = "slime", ["rolls"] = 3,
                ["chances"] = new JsonObject
                {
                    ["money"] = 0, ["equipment"] = 0, ["consumable"] = 0,
                    ["upgrade"] = 0, ["crafting"] = 0, ["misc"] = 0, ["unique"] = 0, ["fixed"] = 0,
                },
                ["fixed"] = new JsonArray(),
                ["uniqueChance"] = new JsonObject { ["numerator"] = 100, ["levelOffset"] = 2 },
            },
        },
        ["breakables"] = new JsonObject
        {
            ["bush"] = new JsonObject
            {
                ["pool"] = "slime", ["rolls"] = 1,
                ["chances"] = new JsonObject
                {
                    ["money"] = 0, ["equipment"] = 0, ["consumable"] = 500,
                    ["upgrade"] = 0, ["crafting"] = 0, ["misc"] = 0, ["unique"] = 0, ["fixed"] = 0,
                },
                ["fixed"] = new JsonArray(),
                ["uniqueChance"] = new JsonObject { ["numerator"] = 100, ["levelOffset"] = 2 },
            },
        },
        ["enemies"] = new JsonObject
        {
            ["enemy-slime-1"] = new JsonObject
            {
                ["level"] = 5, ["pool"] = "slime", ["rolls"] = 1,
                ["chances"] = new JsonObject
                {
                    ["money"] = 100, ["equipment"] = 0, ["consumable"] = 0,
                    ["upgrade"] = 0, ["crafting"] = 0, ["misc"] = 0, ["unique"] = 0, ["fixed"] = 0,
                },
                ["fixed"] = new JsonArray(),
            },
        },
        ["pools"] = new JsonObject
        {
            ["slime"] = new JsonObject
            {
                ["consumable"] = new JsonArray(
                    new JsonObject { ["item"] = "slime-jelly", ["weight"] = 1000 }),
            },
        },
        ["equipment"] = new JsonObject
        {
            ["weapon"] = new JsonArray(new JsonObject { ["item"] = "sword-1", ["dropLevel"] = 1 }),
            ["armor"] = new JsonArray(),
            ["special"] = new JsonArray(),
            ["unique"] = new JsonArray(),
            ["epic"] = new JsonArray(),
        },
    };

    internal static ItemCatalog DropItems() => JsonSerializer.Deserialize<ItemCatalog>(
        """{"items":{"sword-1":{"category":"equipment"},"slime-jelly":{"category":"consumable"}}}""",
        SaveGameStore.JsonOptions)!;

    internal static Drops.DropCatalog ParsedDropCatalog(int version = 2) => Drops.ParseDrops(
        JsonDocument.Parse(DropCatalogNode(version).ToJsonString()).RootElement,
        DropItems(), ["enemy-slime-1", "enemy-bush-1"]);

    internal static Func<double> Zero() => () => 0.0;

    internal static string? ContentContentRoot() => FindContentRoot();

    internal static Func<double> DiceValues(params int[] values)
    {
        var index = 0;
        return () => (values[Math.Min(index++, values.Length - 1)] - 1 + 0.5) / 99.0;
    }

    internal static EnemyDefinition EnemyDef(string id, int? level, int maxHealth, int physicalAttack,
        int defense = 0, int hitBonus = 0, int evasionBonus = 0) => new()
    {
        Id = id,
        Name = id,
        Level = level,
        MaxHealth = maxHealth,
        Attributes = new EnemyAttributes
        {
            PhysicalAttack = physicalAttack,
            Defense = defense,
            HitBonus = hitBonus,
            EvasionBonus = evasionBonus,
        },
    };

    internal static EnemySpawn Spawn(string id, int? tierLevel = null, bool breakable = false, bool respawn = true) => new()
    {
        Id = id, EnemyId = $"enemy-{id}", X = 100, Y = 200, TierLevel = tierLevel,
        BreakableEligible = breakable, Respawn = respawn ? null : false,
    };

    internal static ResolvedBasicAttack FakeAttack(int strikeFrame, BasicAttackStrike[]? strikes = null) => new()
    {
        Definition = new BasicAttackDefinition
        {
            CycleFrames = strikeFrame + 2,
            FrameDurationMs = 60,
            StrikeFrame = strikeFrame,
            Strikes = strikes,
            ApproachDistanceUnits = 4,
            SearchRadiusPx = 64,
        },
        EffectiveCycleFrames = strikeFrame + 2,
        DurationMs = (strikeFrame + 2) * 60,
        Clips = new Dictionary<string, string>(),
        Sequence = new Dictionary<string, int[]>(),
    };
}
