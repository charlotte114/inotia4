using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 菜单面板的内容表，对应 <c>public/content/menu-panels.json</c>。
///
/// 背包页要用的是三样：图框／格子／按钮那批图片（<see cref="Assets"/>）、
/// 十个装备槽的落点（<see cref="EquipmentSlots"/>）、以及职业预览立绘（<see cref="Classes"/>）。
/// 技能页、队伍页、存档页的字段还没接，按需再补。
/// </summary>
public sealed class MenuPanelsCatalog
{
    /// <summary>图片键 → 相对 <c>public/</c> 的路径。界面层按名字取，不写死文件名。</summary>
    [JsonPropertyName("assets")] public Dictionary<string, string> Assets { get; init; } = new();

    /// <summary>十个装备槽：界面次序、中文名、左框内落点、空槽图标。</summary>
    [JsonPropertyName("equipmentSlots")] public EquipmentSlotPlacement[] EquipmentSlots { get; init; } = [];

    /// <summary>职业 id → 预览立绘。左栏人物洞在立绘缺失时才用得到。</summary>
    [JsonPropertyName("classes")] public Dictionary<string, ClassPanelInfo> Classes { get; init; } = new();

    /// <summary>
    /// 提示键 → 文案。合成被拒的理由（<c>craft-target</c> 之类）与装备操作的提示都从这里取，
    /// 与原版 <c>menuPanels.itemMessages[notice]</c> 同一条查表。
    /// </summary>
    [JsonPropertyName("itemMessages")] public Dictionary<string, string> ItemMessages { get; init; } = new();

    /// <summary>技能格在网格里的行列（15 项：两列主动 + 一列被动）。</summary>
    [JsonPropertyName("skillPositions")] public SkillPositionInfo[] SkillPositions { get; init; } = [];

    /// <summary>三列的列标题图：主动技能1／主动技能2／被动技能。</summary>
    [JsonPropertyName("skillColumns")] public SkillColumnInfo[] SkillColumns { get; init; } = [];

    /// <summary>技能页的固定文案（初始化按钮、自动反击标题）。</summary>
    [JsonPropertyName("skillPanel")] public SkillPanelInfo SkillPanel { get; init; } = new();

    /// <summary>人物页的标签与立绘；技能页只取「技能点:」这一条标签。</summary>
    [JsonPropertyName("character")] public CharacterPanelInfo Character { get; init; } = new();

    public string? Asset(string key) => Assets.GetValueOrDefault(key);

    /// <summary>取一条提示文案；表里没有就退回键名，免得界面空着。</summary>
    public string Message(string key) => ItemMessages.GetValueOrDefault(key) ?? key;

    /// <summary>按界面次序取装备槽；内容里没有时退回 <see cref="Ui.BagLayouts.EquipmentSlotOrder"/> 的顺序。</summary>
    public string SlotName(string slotId)
    {
        foreach (var slot in EquipmentSlots)
            if (slot.Id == slotId) return slot.Name;
        return slotId;
    }
}

/// <summary>一个装备槽在左框里的落点（相对左框 x=85）。</summary>
public sealed class EquipmentSlotPlacement
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }

    [JsonPropertyName("emptyIcon")] public string? EmptyIcon { get; init; }
}

/// <summary>菜单里的职业一栏，目前只用到预览立绘。</summary>
public sealed class ClassPanelInfo
{
    [JsonPropertyName("preview")] public string Preview { get; init; } = string.Empty;
}

/// <summary>技能格在网格里的行列。目录页三列等距 91，AI 页只取前两列、按 182 摆。</summary>
public sealed class SkillPositionInfo
{
    [JsonPropertyName("column")] public int Column { get; init; }

    [JsonPropertyName("row")] public int Row { get; init; }
}

/// <summary>一列的标题图（72×17），画在滚动内容的 (1+index*91, 0)。</summary>
public sealed class SkillColumnInfo
{
    [JsonPropertyName("label")] public string Label { get; init; } = string.Empty;

    [JsonPropertyName("image")] public string Image { get; init; } = string.Empty;
}

/// <summary>技能页自己的几条文案。</summary>
public sealed class SkillPanelInfo
{
    [JsonPropertyName("labels")] public SkillPanelLabels Labels { get; init; } = new();
}

public sealed class SkillPanelLabels
{
    [JsonPropertyName("counterattackTitle")] public string CounterattackTitle { get; init; } = string.Empty;

    [JsonPropertyName("initialSkillPoints")] public string InitialSkillPoints { get; init; } = string.Empty;

    [JsonPropertyName("resetButton")] public string ResetButton { get; init; } = string.Empty;
}

/// <summary>人物页那一块；技能页只读 <see cref="Labels"/> 里的「技能点:」。</summary>
public sealed class CharacterPanelInfo
{
    [JsonPropertyName("labels")] public CharacterPanelLabels Labels { get; init; } = new();

    [JsonPropertyName("portraits")] public Dictionary<string, CharacterPortraitInfo> Portraits { get; init; } = new();

    /// <summary>右下那一列战斗数值的名字，次序与 <c>CharacterValues.CombatValues</c> 一一对应。</summary>
    [JsonPropertyName("combatLabels")] public string[] CombatLabels { get; init; } = [];
}

public sealed class CharacterPanelLabels
{
    [JsonPropertyName("statPoints")] public string StatPoints { get; init; } = string.Empty;

    [JsonPropertyName("skillPoints")] public string SkillPoints { get; init; } = string.Empty;

    [JsonPropertyName("health")] public string Health { get; init; } = string.Empty;

    [JsonPropertyName("mana")] public string Mana { get; init; } = string.Empty;

    [JsonPropertyName("experience")] public string Experience { get; init; } = string.Empty;
}

/// <summary>一个立绘的两种尺寸：菜单里的大图，与队伍列里的小头像。</summary>
public sealed class CharacterPortraitInfo
{
    [JsonPropertyName("image")] public string Image { get; init; } = string.Empty;

    [JsonPropertyName("partyIcon")] public string PartyIcon { get; init; } = string.Empty;
}
