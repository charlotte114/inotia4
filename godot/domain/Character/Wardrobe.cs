using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Character;

/// <summary>外观图集里的一块（原版 <c>CostumePiece</c>）。</summary>
public sealed class CostumePiece
{
    [JsonPropertyName("texture")] public string Texture { get; init; } = string.Empty;

    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }

    [JsonPropertyName("width")] public float Width { get; init; }

    [JsonPropertyName("height")] public float Height { get; init; }

    [JsonPropertyName("anchorX")] public float AnchorX { get; init; }

    [JsonPropertyName("anchorY")] public float AnchorY { get; init; }
}

/// <summary>一帧里的一块身体部件（原版 <c>CostumePart</c>）。</summary>
public sealed class CostumePart
{
    [JsonPropertyName("part")] public string Part { get; init; } = string.Empty;

    [JsonPropertyName("piece")] public int Piece { get; init; }

    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }

    [JsonPropertyName("scaleX")] public float ScaleX { get; init; }

    [JsonPropertyName("scaleY")] public float ScaleY { get; init; }

    [JsonPropertyName("angle")] public float Angle { get; init; }

    [JsonPropertyName("alpha")] public float Alpha { get; init; }
}

/// <summary>一个姿态：横向镜像、帧率与逐帧的部件表（原版 <c>CostumePose</c>）。</summary>
public sealed class CostumePose
{
    [JsonPropertyName("mirrorX")] public bool MirrorX { get; init; }

    [JsonPropertyName("frameRate")] public float FrameRate { get; init; }

    [JsonPropertyName("frames")] public List<List<CostumePart>> Frames { get; init; } = [];
}

/// <summary>伙伴外观：固定部件不随装备变化，其余部件按变体表覆盖（原版 <c>companions[]</c>）。</summary>
public sealed class WardrobeCompanion
{
    [JsonPropertyName("variants")] public Dictionary<string, string> Variants { get; init; } = [];

    [JsonPropertyName("fixedParts")] public List<string> FixedParts { get; init; } = [];
}

/// <summary>某职业在某组武器下的姿态与动作覆盖（原版 <c>skillStances</c>）。</summary>
public sealed class WardrobeSkillStance
{
    [JsonPropertyName("poses")] public Dictionary<string, string> Poses { get; init; } = [];

    [JsonPropertyName("actions")] public Dictionary<string, SkillAction?> Actions { get; init; } = [];
}

/// <summary>一件装备的外观：主手与副手各一组「部件 → 变体」。</summary>
public sealed class WardrobeEquipmentAppearance
{
    [JsonPropertyName("main")] public Dictionary<string, string> Main { get; init; } = [];

    [JsonPropertyName("offHand")] public Dictionary<string, string> OffHand { get; init; } = [];
}

/// <summary>
/// 换装目录（原版 <c>src/domain/wardrobe.ts</c> 的 <c>WardrobeCatalog</c>）。
/// 它也持有「每对武器 → 普攻规则」的配方，所以战斗侧要用它取当前装备的普攻。
/// </summary>
public sealed class WardrobeCatalog
{
    /// <summary>这名角色原始外观本身带盾（原版 <c>defaultShield</c>）。</summary>
    [JsonPropertyName("defaultShield")] public bool DefaultShield { get; init; }

    [JsonPropertyName("companions")] public Dictionary<string, WardrobeCompanion>? Companions { get; init; }

    /// <summary>「主手种类:副手种类」→ 普攻规则（31 条，装备普攻的来源）。</summary>
    [JsonPropertyName("attacks")] public Dictionary<string, BasicAttackDefinition> Attacks { get; init; } = [];

    /// <summary>「主手:副手」→ 狂气动画缺失时的等待帧数。</summary>
    [JsonPropertyName("frenzyWaitFrames")] public Dictionary<string, int>? FrenzyWaitFrames { get; init; }

    [JsonPropertyName("frenzyAttacks")] public Dictionary<string, WardrobeAttack>? FrenzyAttacks { get; init; }

    [JsonPropertyName("dualWieldAttacks")] public Dictionary<string, WardrobeAttack>? DualWieldAttacks { get; init; }

    /// <summary>职业 → 片段名 → 文件。</summary>
    [JsonPropertyName("skills")] public Dictionary<string, Dictionary<string, string>> Skills { get; init; } = [];

    [JsonPropertyName("skillStances")] public Dictionary<string, Dictionary<string, WardrobeSkillStance>> SkillStances { get; init; } = [];

    [JsonPropertyName("textures")] public List<WardrobeTexture> Textures { get; init; } = [];

    [JsonPropertyName("sprites")] public Dictionary<string, CostumePiece> Sprites { get; init; } = [];

    [JsonPropertyName("variants")] public Dictionary<string, List<string?>> Variants { get; init; } = [];

    [JsonPropertyName("defaults")] public Dictionary<string, string> Defaults { get; init; } = [];

    [JsonPropertyName("equipment")] public Dictionary<string, WardrobeEquipmentAppearance> Equipment { get; init; } = [];

    /// <summary>姿态 id → 姿态（部件逐帧表）。</summary>
    [JsonPropertyName("poses")] public Dictionary<string, CostumePose> Poses { get; init; } = [];

    /// <summary>「主手:副手」→ 片段名 → 姿态 id（人物动作的默认来源）。</summary>
    [JsonPropertyName("stances")] public Dictionary<string, Dictionary<string, string>> Stances { get; init; } = [];
}

/// <summary>图集文件（原版 <c>textures[]</c>）。</summary>
public sealed class WardrobeTexture
{
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    [JsonPropertyName("file")] public string File { get; init; } = string.Empty;
}

/// <summary>
/// 带四向片段的普攻规则（原版 <c>dualWieldAttacks</c>／<c>frenzyAttacks</c> 的
/// <c>BasicAttackDefinition &amp; {clips}</c> 交集类型）。普通普攻的片段名是写死的四向。
/// </summary>
public sealed class WardrobeAttack : BasicAttackDefinition
{
    [JsonPropertyName("clips")] public Dictionary<string, string> Clips { get; init; } = [];
}

/// <summary>
/// 换装配方的产物（原版 <c>costumeRecipe</c> 的返回值）。战斗侧只用后半段的攻击配方，
/// 外观侧用前面的变体与姿态——两边读的是同一份目录，所以保持同一个函数。
/// </summary>
public sealed class CostumeRecipe
{
    public required Dictionary<string, string> Variants { get; init; }

    public required Dictionary<string, string?> Poses { get; init; }

    public required Dictionary<string, SkillAction?> Actions { get; init; }

    /// <summary>当前这组武器的普攻规则；缺条目表示没有。</summary>
    public BasicAttackDefinition? Attack { get; init; }

    public WardrobeAttack? DualWieldAttack { get; init; }

    public WardrobeAttack? FrenzyAttack { get; init; }

    public int? FrenzyWaitFrames { get; init; }
}

/// <summary>
/// 换装规则的纯函数部分（对照 <c>src/domain/wardrobe.ts</c> 整文件）。
/// </summary>
public static class WardrobeRules
{
    public static string PoseRelativeFile(string id) => $"wardrobe/poses/{Uri.EscapeDataString(id)}.json";

    public static string PoseFile(string id) => $"content/{PoseRelativeFile(id)}";

    /// <summary>只认真实副手物品的盾牌类别；<c>defaultShield</c> 表示这名角色的原始外观本身带盾。</summary>
    public static bool HasOffhandShield(ItemCatalog items,
        IReadOnlyDictionary<string, string> equipment, bool defaultShield = false)
    {
        if (equipment.TryGetValue("off-hand", out var offhand))
            return items.Items.TryGetValue(offhand, out var item) && item.Kind == "shield";
        return defaultShield;
    }

    /// <summary>
    /// 按当前装备算一套外观与攻击配方。缺装备外观或这组武器没有姿态时直接抛错——
    /// 原版同样把这两条当内容错误，而不是悄悄退回默认值。
    /// </summary>
    public static CostumeRecipe CostumeRecipe(WardrobeCatalog catalog, ItemCatalog items,
        IReadOnlyDictionary<string, string> equipment, string? classId = null, string? appearanceId = null)
    {
        WardrobeCompanion? companion = appearanceId is not null
            ? catalog.Companions?.GetValueOrDefault(appearanceId)
            : null;

        var variants = new Dictionary<string, string>(catalog.Defaults);
        if (companion is not null)
            foreach (var (part, variant) in companion.Variants) variants[part] = variant;

        foreach (var (slot, id) in equipment)
        {
            if (!catalog.Equipment.TryGetValue(id, out var appearance))
                throw new ArgumentException($"装备外观缺失：{id}");
            if (!items.Items.TryGetValue(id, out var item) || item.Equipment is null)
                throw new ArgumentException($"装备定义缺失：{id}");

            // 副手武器（可双持）用副手外观，其余一律用主手外观。
            var parts = slot == "off-hand" && item.Equipment.DualWield ? appearance.OffHand : appearance.Main;
            foreach (var (part, variant) in parts)
            {
                if (companion is { } value && value.FixedParts.Contains(part)) continue;
                variants[part] = variant;
            }
        }

        var main = equipment.TryGetValue("main-hand", out var mainId)
            ? items.Items.GetValueOrDefault(mainId)?.Kind ?? "unarmed"
            : "unarmed";
        var off = equipment.TryGetValue("off-hand", out var offId)
            ? items.Items.GetValueOrDefault(offId)?.Kind ?? "empty"
            : "empty";

        var stanceKey = $"{main}:{off}";
        if (!catalog.Stances.TryGetValue(stanceKey, out var stance))
            throw new ArgumentException("这组武器缺少人物动作");

        var skillStance = classId is not null
            ? catalog.SkillStances.GetValueOrDefault(classId)?.GetValueOrDefault(stanceKey)
            : null;

        // 姿态的合并次序：这组武器的基础姿态 → 职业片段 → 职业在这组武器下的姿态。
        // 逐条抄进来而不是 new(stance)：基础姿态表的值类型是非空的 string，
        // 目标表允许「这一项没有片段」的 null，直接拷贝会被当成泛型实参不匹配。
        Dictionary<string, string?> poses = new();
        foreach (var (name, file) in stance) poses[name] = file;
        if (classId is not null)
        {
            if (catalog.Skills.GetValueOrDefault(classId) is { } classClips)
                foreach (var (name, file) in classClips) poses[name] = file;
            if (skillStance is not null)
                foreach (var (name, file) in skillStance.Poses) poses[name] = file;
        }

        return new CostumeRecipe
        {
            Variants = variants,
            Poses = poses,
            Actions = skillStance?.Actions ?? [],
            Attack = catalog.Attacks.GetValueOrDefault(stanceKey),
            DualWieldAttack = catalog.DualWieldAttacks?.GetValueOrDefault(stanceKey),
            FrenzyAttack = catalog.FrenzyAttacks?.GetValueOrDefault(stanceKey),
            // 注意不能写成 GetValueOrDefault：缺键时它给 0，会被当成「有等待帧数」。
            FrenzyWaitFrames = catalog.FrenzyWaitFrames is { } waits &&
                               waits.TryGetValue(stanceKey, out var waitFrames)
                ? waitFrames
                : null,
        };
    }
}
