using System.Linq;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 职业表，对应 <c>public/content/story-classes.json</c>。这里只取「id → 中文名」：
/// 等级行与「适合职业」两处要显示名字。职业立绘、初始数值那些归别的模块。
/// </summary>
public sealed class StoryClassCatalog
{
    [JsonPropertyName("defaultClass")] public string DefaultClass { get; init; } = string.Empty;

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
}

/// <summary>一个职业的身份：id、显示名，以及人物页那五行属性的中文名。</summary>
public sealed class StoryClassInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 五行的名字（力量／敏捷／体力／智力／精力），次序与 <c>PRIMARY_STATS</c> 一致。
    /// 内容里的 <c>value</c> 是职业初始值，界面不读——数值一律由 <c>character-stats.json</c> 算。
    /// </summary>
    [JsonPropertyName("attributes")] public StoryClassAttribute[] Attributes { get; init; } = [];
}

/// <summary>一行属性的名字与职业初始值。</summary>
public sealed class StoryClassAttribute
{
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("value")] public int Value { get; init; }
}
