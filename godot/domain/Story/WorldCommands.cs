using System.Text.Json;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 世界命令的落点，对应原版 <c>StoryWorldPort.prepare</c>。
/// 原版在节点演出开始**前**执行 world 命令（prepare → begin）：
/// 先把人摆到位置上，appear/walk 才有对象和坐标。没有这套命令，
/// 「卓拉德说去野营地等你」「伯爵站在林间空地」都只是台词。
/// </summary>
public interface IWorldCommandSink
{
    /// <summary>把一个角色摆到某张图的坐标上。<paramref name="scope"/> 为 <c>visit</c> 表示剧情临时演员。</summary>
    void Place(in WorldPlace place);

    /// <summary>从某张图撤掉角色（按 characterId，<paramref name="all"/> 表示所有实例）。</summary>
    void RemoveCharacter(string map, string? characterId, bool all);

    /// <summary>设置某图某角色的可见性。</summary>
    void SetActorVisibility(string map, string actor, string? characterId, bool visible);

    /// <summary>切到另一张图的指定坐标。</summary>
    void Travel(string map, float x, float y, string? facing);

    /// <summary>把物品掉在地面（<c>item-drop</c> 命令）；地图与坐标按命令给，可为别的图。</summary>
    void DropItem(string map, float x, float y, string item, int quantity);
}

/// <summary><c>world:place</c> 的参数。</summary>
public readonly record struct WorldPlace(
    string EntityId,
    string Map,
    string Actor,
    string? CharacterId,
    float X,
    float Y,
    string? Facing,
    bool Visible,
    string? Scope);

/// <summary>
/// world 命令解析。与演出项一样是异构 JSON，按 <c>kind</c> 分发；
/// 不认识的 kind 记进跳过清单，不假装成功。
/// </summary>
public static class WorldCommands
{
    public static void Apply(
        JsonElement command, IWorldCommandSink? sink, ICollection<string> skipped)
    {
        var body = command.TryGetProperty("command", out var nested) ? nested : command;
        var kind = StoryType.Text(body, "kind");

        if (sink is null)
        {
            skipped.Add($"world:{kind}");
            return;
        }

        switch (kind)
        {
            case "place":
            {
                if (!body.TryGetProperty("entity", out var entity) || entity.ValueKind != JsonValueKind.Object)
                {
                    skipped.Add("world:place（缺 entity）");
                    return;
                }

                sink.Place(new WorldPlace(
                    StoryType.Text(entity, "id"),
                    StoryType.Text(entity, "map"),
                    StoryType.Text(entity, "actor"),
                    entity.TryGetProperty("characterId", out var characterId) &&
                    characterId.ValueKind == JsonValueKind.String
                        ? characterId.GetString()
                        : null,
                    StoryType.Float(entity, "x"),
                    StoryType.Float(entity, "y"),
                    entity.TryGetProperty("facing", out var facing) && facing.ValueKind == JsonValueKind.String
                        ? facing.GetString()
                        : null,
                    entity.TryGetProperty("visible", out var visible) ? StoryType.Bool(entity, "visible") : true,
                    StoryType.Text(body, "scope") is { Length: > 0 } scope ? scope : null));
                return;
            }

            case "remove-character":
                sink.RemoveCharacter(
                    StoryType.Text(body, "map"),
                    body.TryGetProperty("characterId", out var removeId) && removeId.ValueKind == JsonValueKind.String
                        ? removeId.GetString()
                        : null,
                    StoryType.Bool(body, "all"));
                return;

            case "actor-visibility":
                sink.SetActorVisibility(
                    StoryType.Text(body, "map"),
                    StoryType.Text(body, "actor"),
                    body.TryGetProperty("characterId", out var visId) && visId.ValueKind == JsonValueKind.String
                        ? visId.GetString()
                        : null,
                    StoryType.Bool(body, "visible"));
                return;

            case "travel":
                sink.Travel(
                    StoryType.Text(body, "map"),
                    StoryType.Float(body, "x"),
                    StoryType.Float(body, "y"),
                    body.TryGetProperty("facing", out var travelFacing) && travelFacing.ValueKind == JsonValueKind.String
                        ? travelFacing.GetString()
                        : null);
                return;

            default:
                skipped.Add($"world:{kind}");
                return;
        }
    }
}
