using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 物品表，对应 <c>public/content/items.json</c>，与参照原型 <c>domain/items.ts</c> 的
/// <c>ItemCatalog</c> 同形。
///
/// 字段按「背包事务要用」的范围解析：装备槽位与职业限制、堆叠与丢弃、用途与奖励、
/// 初始装备与初始随身物品、快捷栏默认物品、职业技能、配方。图标与图鉴文本留给界面层。
/// </summary>
public sealed class ItemCatalog
{
    [JsonPropertyName("items")] public Dictionary<string, ItemDefinition> Items { get; init; } = new();

    /// <summary>职业到「槽位 → 物品 id」的初始装备表。</summary>
    [JsonPropertyName("startingEquipment")]
    public Dictionary<string, Dictionary<string, string>> StartingEquipment { get; init; } = new();

    /// <summary>开局随身带的消耗品，例如五瓶中红。</summary>
    [JsonPropertyName("startingInventory")] public List<ItemReward> StartingInventory { get; init; } = [];

    /// <summary>默认放进快捷栏第一组第六格的物品 id。</summary>
    [JsonPropertyName("startingShortcut")] public string StartingShortcut { get; init; } = string.Empty;

    [JsonPropertyName("dualWieldClasses")] public string[] DualWieldClasses { get; init; } = [];

    /// <summary>商店常驻商品。</summary>
    [JsonPropertyName("merchantItems")] public string[] MerchantItems { get; init; } = [];

    /// <summary>职业到可学技能 id。技能书的「请选择本职业的技能」按它判。</summary>
    [JsonPropertyName("classSkills")] public Dictionary<string, string[]> ClassSkills { get; init; } = new();

    /// <summary>套装配方：配方 id → 名称、产物与材料。</summary>
    [JsonPropertyName("recipes")] public Dictionary<string, RecipeDefinition> Recipes { get; init; } = new();

    /// <summary>技能书说明：技能 id → 名字与所属职业。说明面板在技能书那一段用。</summary>
    [JsonPropertyName("skillDescriptions")]
    public Dictionary<string, SkillDescription> SkillDescriptions { get; init; } = new();

    public ItemDefinition Get(string itemId) =>
        Items.TryGetValue(itemId, out var definition)
            ? definition
            : throw new KeyNotFoundException($"物品不存在：{itemId}");

    public bool Has(string itemId) => Items.ContainsKey(itemId);

    /// <summary>表里到底有没有物品定义。空表表示这个会话没接内容，校验时跳过引用检查。</summary>
    public bool HasDefinitions => Items.Count > 0;

    /// <summary>某个职业的初始装备。没有配置就当空手开局。</summary>
    public IReadOnlyDictionary<string, string> StartingEquipmentOf(string classId) =>
        StartingEquipment.TryGetValue(classId, out var slots)
            ? slots
            : (IReadOnlyDictionary<string, string>)new Dictionary<string, string>();

    public IReadOnlyList<string> ClassSkillsOf(string classId) =>
        ClassSkills.TryGetValue(classId, out var skills) ? skills : [];
}

public sealed class ItemDefinition
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>落在地面上的小图与锚点（原版 <c>groundSprite</c>）。</summary>
    [JsonPropertyName("groundSprite")] public GroundItemSprite? GroundSprite { get; init; }

    /// <summary>物品种类，例如 <c>longsword</c> / <c>shield</c> / <c>consumable</c>。
    /// 武器类型直接决定五维换算系数，是数值口径的一部分，不能当纯展示字段看。</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("typeName")] public string TypeName { get; init; } = string.Empty;

    /// <summary>四类之一：<c>equipment</c> / <c>consumable</c> / <c>material</c> / <c>quest</c>。
    /// 背包袋位按它分配，见 <see cref="Character.InventoryViews.PouchFor"/>。</summary>
    [JsonPropertyName("category")] public string Category { get; init; } = string.Empty;

    /// <summary>佩戴等级要求。</summary>
    [JsonPropertyName("level")] public int Level { get; init; } = 1;

    /// <summary>是否可堆叠。缺省按可堆叠处理，与原版 <c>stackable ?? true</c> 同口径。</summary>
    [JsonPropertyName("stackable")] public bool Stackable { get; init; } = true;

    [JsonPropertyName("discardable")] public bool Discardable { get; init; }

    [JsonPropertyName("sellable")] public bool Sellable { get; init; }

    /// <summary>定价口径：<c>weapon</c> / <c>armor</c> / <c>accessory</c> / <c>fixed</c>。
    /// 强化卷轴的适用范围按它判（武器卷只能贴武器）。</summary>
    [JsonPropertyName("priceKind")] public string? PriceKind { get; init; }

    [JsonPropertyName("pricePremium")] public bool PricePremium { get; init; }

    /// <summary>能否登记到快捷栏。</summary>
    [JsonPropertyName("shortcut")] public bool Shortcut { get; init; }

    /// <summary>原版固定金币价；装备的价值由掷出的数值决定，这个字段只是底价。</summary>
    [JsonPropertyName("basePrice")] public int BasePrice { get; init; }

    [JsonPropertyName("storeListed")] public bool StoreListed { get; init; }

    /// <summary>地面拾取即生效的物品（元气球之类），不能进背包。</summary>
    [JsonPropertyName("pickup")] public JsonElement? Pickup { get; init; }

    [JsonPropertyName("equipment")] public EquipmentSlotDefinition? Equipment { get; init; }

    [JsonPropertyName("use")] public ItemUse? Use { get; init; }

    /// <summary>图鉴正文。说明面板在没有 <see cref="DescriptionParts"/> 时用它，颜色固定蓝色。</summary>
    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    /// <summary>带色说明片段。内容里有它就不用 <see cref="Description"/>。</summary>
    [JsonPropertyName("descriptionParts")] public DescriptionTextPart[]? DescriptionParts { get; init; }

    /// <summary>背包格里的图标，相对 <c>public/</c> 的路径。</summary>
    [JsonPropertyName("icon")] public string Icon { get; init; } = string.Empty;

    public bool IsEquipment => Equipment is not null;

    public bool IsPickup => Pickup is not null;
}

public sealed class EquipmentSlotDefinition
{
    /// <summary>槽位：<c>main-hand</c> / <c>off-hand</c> / <c>body</c> 等十种。</summary>
    [JsonPropertyName("slot")] public string Slot { get; init; } = string.Empty;

    /// <summary>能装备该物品的职业。</summary>
    [JsonPropertyName("classes")] public string[] Classes { get; init; } = [];

    [JsonPropertyName("twoHanded")] public bool TwoHanded { get; init; }

    [JsonPropertyName("dualWield")] public bool DualWield { get; init; }

    /// <summary>不可穿脱（剧情固定装备），不进可装备槽位列表。</summary>
    [JsonPropertyName("locked")] public bool Locked { get; init; }

    [JsonPropertyName("socketCapacity")] public int SocketCapacity { get; init; }

    /// <summary>能否贴强化卷轴。</summary>
    [JsonPropertyName("enchantable")] public bool Enchantable { get; init; }

    /// <summary>说明面板里额外那几行：强化耐久、攻速、职业加成。</summary>
    [JsonPropertyName("description")] public EquipmentDescription? Description { get; init; }

    /// <summary>
    /// 这件装备能否给该职业穿。原版 <c>rule.classes.includes(classId)</c> 没有「空表全员」的
    /// 例外——<c>classes</c> 为空就是谁都不能穿（原版内容也不存在这种装备）。
    /// </summary>
    public bool Allows(string classId) => Classes.Length > 0 && System.Array.IndexOf(Classes, classId) >= 0;
}

/// <summary>
/// 装备在说明面板里的附加信息，对应 <c>items.json</c> 的 <c>equipment.description</c>。
/// 三样都可选：不给就按 <see cref="ShowEnhancementUses"/> 的默认口径判。
/// </summary>
public sealed class EquipmentDescription
{
    /// <summary>是否显示「强化耐久度」。缺省时武器与防具必显示，见 <c>ItemDescriptionLines</c>。</summary>
    [JsonPropertyName("showEnhancementUses")] public bool? ShowEnhancementUses { get; init; }

    /// <summary>攻速一行，内容里已经是整句（例如「攻击速度 快」）。</summary>
    [JsonPropertyName("attackSpeed")] public string? AttackSpeed { get; init; }

    /// <summary>职业加成那几行，带色片段。</summary>
    [JsonPropertyName("classAttributes")] public DescriptionTextPart[] ClassAttributes { get; init; } = [];
}

/// <summary>一条物品奖励：物品 id 与数量。任务奖励、礼盒内容、配方材料共用。</summary>
public sealed class ItemReward
{
    [JsonPropertyName("item")] public string Item { get; init; } = string.Empty;

    [JsonPropertyName("quantity")] public int Quantity { get; init; }
}

/// <summary>一次性回复。原版 <c>ITEMRECOVERBASE</c> 的 bit3 把两种算法分开。</summary>
public sealed class ItemRecovery
{
    /// <summary><c>amount</c> 或 <c>rate</c>。</summary>
    [JsonPropertyName("mode")] public string Mode { get; init; } = "amount";

    [JsonPropertyName("minHealth")] public int MinHealth { get; init; }

    [JsonPropertyName("maxHealth")] public int MaxHealth { get; init; }

    [JsonPropertyName("ratePercent")] public int RatePercent { get; init; }

    [JsonPropertyName("restoresMana")] public bool RestoresMana { get; init; }

    [JsonPropertyName("cooldownMs")] public int CooldownMs { get; init; }
}

/// <summary>持续回复：时限内每次资源回复脉冲额外恢复的点数。</summary>
public sealed class ItemRegeneration
{
    [JsonPropertyName("durationMs")] public int DurationMs { get; init; }

    [JsonPropertyName("healthRecoveryPerPulse")] public int HealthRecoveryPerPulse { get; init; }

    [JsonPropertyName("manaRecoveryPerPulse")] public int ManaRecoveryPerPulse { get; init; }
}

/// <summary>物品用途，对应参照原型 <c>ItemUse</c>。</summary>
public sealed class ItemUse
{
    /// <summary>十六种之一，见 <see cref="ItemUseRules.Kinds"/>。</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("recovery")] public ItemRecovery? Recovery { get; init; }

    [JsonPropertyName("regenerate")] public ItemRegeneration? Regenerate { get; init; }

    [JsonPropertyName("rewards")] public ItemReward[] Rewards { get; init; } = [];

    /// <summary>解封类物品产出哪个职业的技能书。</summary>
    [JsonPropertyName("classId")] public string? ClassId { get; init; }

    [JsonPropertyName("elite")] public bool Elite { get; init; }

    [JsonPropertyName("recipes")] public string[] Recipes { get; init; } = [];

    /// <summary>强化卷轴的适用范围：<c>weapon</c> 或 <c>armor</c>。</summary>
    [JsonPropertyName("target")] public string? Target { get; init; }

    [JsonPropertyName("maxLevel")] public int? MaxLevel { get; init; }

    [JsonPropertyName("requiresEnhanced")] public bool RequiresEnhanced { get; init; }
}

/// <summary>技能书的说明：技能名与所属职业名。</summary>
public sealed class SkillDescription
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("className")] public string ClassName { get; init; } = string.Empty;
}

/// <summary>套装配方。</summary>
public sealed class RecipeDefinition
{    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("result")] public string Result { get; init; } = string.Empty;

    [JsonPropertyName("materials")] public ItemReward[] Materials { get; init; } = [];
}

/// <summary>地面小图：贴图路径、原生尺寸与绘制锚点（原版 <c>GroundItemSprite</c>）。</summary>
public sealed class GroundItemSprite
{
    [JsonPropertyName("file")] public string File { get; init; } = string.Empty;

    [JsonPropertyName("width")] public float Width { get; init; }

    [JsonPropertyName("height")] public float Height { get; init; }

    [JsonPropertyName("anchorX")] public float AnchorX { get; init; }

    [JsonPropertyName("anchorY")] public float AnchorY { get; init; }
}
