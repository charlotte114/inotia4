using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 职业表，对应 <c>public/content/story-classes.json</c>（原版 <c>src/domain/story-class.ts</c>）。
///
/// 这张表有两个用处：
/// <list type="bullet">
/// <item>等级行与「适合职业」只读 id 与中文名；</item>
/// <item>职业选择场景要读版面素材、说明、五行初始值、预览立绘；开局装配还要读战斗动作
/// （<see cref="StoryClassInfo.PlayerActor"/>）并合进主角外观。</item>
/// </list>
/// </summary>
public sealed class StoryClassCatalog
{
    [JsonPropertyName("defaultClass")] public string DefaultClass { get; init; } = string.Empty;

    /// <summary>职业选择场景的整屏背景（800×640 贴在版面 x=80 处）。</summary>
    [JsonPropertyName("background")] public string Background { get; init; } = string.Empty;

    [JsonPropertyName("assets")] public StoryClassAssets Assets { get; init; } = new();

    [JsonPropertyName("classes")] public StoryClassInfo[] Classes { get; init; } = [];

    /// <summary>职业 id → 中文名。说明面板的「适合职业」按它拼。</summary>
    public Dictionary<string, string> Names()
    {
        var names = new Dictionary<string, string>();
        foreach (var info in Classes) names[info.Id] = info.Name;
        return names;
    }

    public string NameOf(string classId) => Names().GetValueOrDefault(classId, classId);

    /// <summary>取一个职业；人物页要它的五行属性名。</summary>
    public StoryClassInfo? Class(string classId) =>
        Classes.FirstOrDefault(info => info.Id == classId);

    /// <summary>默认职业（内容里的 <c>defaultClass</c>）；找不到就退回第一个。</summary>
    public StoryClassInfo? Default => Class(DefaultClass) ?? Classes.FirstOrDefault();
}

/// <summary>职业选择场景用到的版面素材，对应原版 <c>StoryClassCatalog.assets</c>。</summary>
public sealed class StoryClassAssets
{
    /// <summary>选中那一格上叠的加亮框（叠加混合）。</summary>
    [JsonPropertyName("selected")] public string Selected { get; init; } = string.Empty;

    /// <summary>顶部标题条，上面已经印好「选择职业」。</summary>
    [JsonPropertyName("title")] public string Title { get; init; } = string.Empty;

    [JsonPropertyName("back")] public string Back { get; init; } = string.Empty;

    [JsonPropertyName("start")] public string Start { get; init; } = string.Empty;

    [JsonPropertyName("startPressed")] public string StartPressed { get; init; } = string.Empty;

    /// <summary>说明面板的上边沿。</summary>
    [JsonPropertyName("descriptionTop")] public string DescriptionTop { get; init; } = string.Empty;

    /// <summary>五行数值面板的上边沿。</summary>
    [JsonPropertyName("attributesTop")] public string AttributesTop { get; init; } = string.Empty;

    [JsonPropertyName("panelLeft")] public string PanelLeft { get; init; } = string.Empty;

    [JsonPropertyName("panelRight")] public string PanelRight { get; init; } = string.Empty;
}

/// <summary>一个职业：身份、说明、立绘，以及开局要用的两份角色定义。</summary>
public sealed class StoryClassInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>说明面板里的正文（职业故事）。</summary>
    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    /// <summary>职业图标（选择格里那一张 116×114 的图）。</summary>
    [JsonPropertyName("icon")] public string Icon { get; init; } = string.Empty;

    /// <summary>
    /// 五行的名字（力量／敏捷／体力／智力／精力），次序与 <c>PRIMARY_STATS</c> 一致。
    /// 内容里的 <c>value</c> 是职业初始值，界面不读——数值一律由 <c>character-stats.json</c> 算。
    /// </summary>
    [JsonPropertyName("attributes")] public StoryClassAttribute[] Attributes { get; init; } = [];

    /// <summary>选择格上方站着的预览（只有一段待机）。原版 <c>previewActor</c>。</summary>
    [JsonPropertyName("previewActor")] public ActorDefinition PreviewActor { get; init; } = new();

    /// <summary>进世界后主角的战斗动作（四向待机／行走／攻击）。原版 <c>playerActor</c>。</summary>
    [JsonPropertyName("playerActor")] public ActorDefinition PlayerActor { get; init; } = new();

    /// <summary>该职业的开局状态。原版 <c>StoryClass.player</c>。</summary>
    [JsonPropertyName("player")] public StoryClassPlayerState Player { get; init; } = new();
}

/// <summary>一行属性的名字与职业初始值。</summary>
public sealed class StoryClassAttribute
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("value")] public int Value { get; init; }
}

/// <summary>职业开局的血、魔法与经验，对应原版 <c>StoryPlayerState</c> 里这张表带的字段。</summary>
public sealed class StoryClassPlayerState
{
    [JsonPropertyName("level")] public int Level { get; init; } = 1;

    [JsonPropertyName("health")] public int Health { get; init; }

    [JsonPropertyName("maxHealth")] public int MaxHealth { get; init; }

    [JsonPropertyName("mana")] public int Mana { get; init; }

    [JsonPropertyName("maxMana")] public int MaxMana { get; init; }

    [JsonPropertyName("experience")] public int Experience { get; init; }

    [JsonPropertyName("nextLevelExperience")] public int NextLevelExperience { get; init; }
}
