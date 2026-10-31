namespace InotiaStory.Domain.Story;

/// <summary>剧本里的遭遇战计划：在哪张图、布哪些怪。</summary>
public sealed class EncounterPlan
{
    /// <summary>本次遭遇的实例 id：<c>剧本:节点:内容 id</c>（原版 <c>`${run.id}:${node.id}:${id}`</c>）。</summary>
    public required string Id { get; init; }

    /// <summary>内容里写的那个 id（原版 <c>definitionId</c>）：同一段战斗重播时实例 id 会变，它不变。</summary>
    public string DefinitionId { get; init; } = string.Empty;

    /// <summary>战斗发生的地图；空串表示沿用当前地图。</summary>
    public string Map { get; init; } = string.Empty;

    public IReadOnlyList<EncounterSpawn> Spawns { get; init; } = [];
}

public sealed record EncounterSpawn(string Id, string EnemyId, float X, float Y);

/// <summary>遭遇战的结果分支。原版只区分胜与败。</summary>
public sealed class EncounterOutcomes
{
    [System.Text.Json.Serialization.JsonPropertyName("won")]
    public StoryTarget? Won { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("lost")]
    public StoryTarget? Lost { get; init; }
}
