using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 世界目录：地图清单、角色定义与景物素材索引，对应 <c>public/content/world.json</c>。
/// </summary>
public sealed class WorldIndex
{
    [JsonPropertyName("version")] public int Version { get; set; }

    [JsonPropertyName("maps")] public MapEntry[] Maps { get; set; } = Array.Empty<MapEntry>();

    [JsonPropertyName("actors")] public Dictionary<string, ActorDefinition> Actors { get; set; } = new();

    [JsonPropertyName("props")] public PropEntry[] Props { get; set; } = Array.Empty<PropEntry>();
}

public sealed class MapEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>相对内容根目录的地图定义路径，例如 <c>content/maps/xxx.json</c>。</summary>
    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;
}

/// <summary>景物键到 PNG 的映射。地图 feature 只引用键，不直接写路径。</summary>
public sealed class PropEntry
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;

    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;
}
