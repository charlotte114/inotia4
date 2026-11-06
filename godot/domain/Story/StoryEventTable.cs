using System.Collections.Generic;
using System.Text.Json;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 剧情事件触发器。<c>campaign.json</c> 的 <c>events</c> 一共 593 条，决定「什么时候开演哪段剧本」：
/// <list type="bullet">
/// <item><c>region</c>：走到某张图的矩形区域里（178 条，是最主要的触发方式）；</item>
/// <item><c>quest</c>：任务到了某个状态（192 条），在任何地方都会触发；</item>
/// <item><c>near</c>：靠近某个世界物件（92 条）；</item>
/// <item><c>choice</c>：某个选项被选过（101 条）；</item>
/// <item><c>battle</c>：战斗中的条件（19 条，例如敌人血量低于 30%）；</item>
/// <item><c>map-entry</c>：进入某张图（1 条）；<c>event</c>：另一段事件完成后（9 条）。</item>
/// </list>
/// </summary>
public sealed class StoryEventTable
{
    private readonly List<StoryEventTrigger> _triggers = [];

    public StoryEventTable(JsonElement[] events)
    {
        foreach (var element in events)
        {
            var trigger = Parse(element);
            if (trigger is not null) _triggers.Add(trigger);
        }
    }

    /// <summary>按内容顺序排列的触发器。原版按序检查，先到先触发。</summary>
    public IReadOnlyList<StoryEventTrigger> Triggers => _triggers;

    private static StoryEventTrigger? Parse(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;

        var trigger = new StoryEventTrigger
        {
            Id = StoryType.Text(element, "id"),
            Source = StoryType.Text(element, "source"),
            Key = StoryType.Text(element, "key"),
            Repeat = StoryType.Bool(element, "repeat"),
            Script = StoryType.Text(element, "script"),
            Map = StoryType.Text(element, "map"),
            Near = StoryType.Text(element, "near"),
            Entity = StoryType.Text(element, "entity"),
            NearCharacterId = element.TryGetProperty("nearCharacterId", out var nearCharacter) &&
                              nearCharacter.ValueKind == JsonValueKind.String
                ? nearCharacter.GetString()
                : null,
            Condition = element.TryGetProperty("condition", out var condition) ? condition : default,
        };

        if (element.TryGetProperty("region", out var region) && region.ValueKind == JsonValueKind.Object)
        {
            trigger.Region = new Rect(
                StoryType.Float(region, "x"),
                StoryType.Float(region, "y"),
                StoryType.Float(region, "width"),
                StoryType.Float(region, "height"));
        }

        trigger.Spots = ParseSpots(element);
        return trigger.Id.Length > 0 && trigger.Script.Length > 0 ? trigger : null;
    }

    /// <summary>
    /// 触发地点。<c>fixed</c> 是一个点，<c>alternatives</c> 是若干个点里的任意一个；
    /// <c>current</c> 没有地点限制。region 事件另有矩形，单独放在 <see cref="StoryEventTrigger.Region"/>。
    /// </summary>
    private static List<EventSpot> ParseSpots(JsonElement element)
    {
        var spots = new List<EventSpot>();

        if (!element.TryGetProperty("place", out var place) || place.ValueKind != JsonValueKind.Object)
            return spots;

        if (StoryType.Text(place, "type") == "fixed")
        {
            spots.Add(new EventSpot(StoryType.Text(place, "map"),
                new Vec2(StoryType.Float(place, "x"), StoryType.Float(place, "y"))));
            return spots;
        }

        if (place.TryGetProperty("spots", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var spot in list.EnumerateArray())
                spots.Add(new EventSpot(StoryType.Text(spot, "map"),
                    new Vec2(StoryType.Float(spot, "x"), StoryType.Float(spot, "y"))));
        }

        return spots;
    }
}

public sealed class StoryEventTrigger
{
    public required string Id { get; init; }

    /// <summary>region / quest / near / choice / battle / map-entry / event / start。</summary>
    public required string Source { get; init; }

    /// <summary>
    /// 事件键：quest 是任务 id、near 是人物 id、battle 是 <c>health-below-30:&lt;敌人&gt;</c>。
    /// 场景按它把「刚发生的事」匹配到候选事件。
    /// </summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>可重复触发；默认一次性（播完记 completed 后不再起）。</summary>
    public bool Repeat { get; init; }

    public required string Script { get; init; }

    /// <summary>region 与 map-entry 事件限定的地图。</summary>
    public string Map { get; init; } = string.Empty;

    /// <summary>region 事件的矩形；其它来源为 <c>null</c>。</summary>
    public Rect? Region { get; set; }

    /// <summary>
    /// near 事件要「靠近谁」：角色（世界物件）的 actor id，原版 <c>event.near</c>。
    /// 判定是走到这个角色的身边，不是走到它当年被摆放的坐标附近——角色可能被剧情搬走。
    /// </summary>
    public string Near { get; init; } = string.Empty;

    /// <summary>
    /// near 事件要求的角色身份（原版 <c>event.nearCharacterId</c>）：同一个 actor 在不同剧情里
    /// 换成不同的人，靠它区分。缺席表示只认 actor。
    /// </summary>
    public string? NearCharacterId { get; init; }

    /// <summary>
    /// 事件绑定的世界实体（原版 <c>event.entity</c>）。内容里目前一条也没写，
    /// 但引用校验要对它做存在性检查，所以照样解析，不丢字段。
    /// </summary>
    public string Entity { get; init; } = string.Empty;

    /// <summary>触发地点。<c>current</c> 类事件这里是空表。</summary>
    public List<EventSpot> Spots { get; set; } = [];

    public JsonElement Condition { get; init; }
}

public sealed record EventSpot(string Map, Vec2 Point);

/// <summary>一条 NPC 摆放规则：旗标（或 always）满足时，把某个角色摆到某张图的坐标上。</summary>
public sealed class ActorPlacement
{
    public required string Id { get; init; }

    public required string Actor { get; init; }

    public string? CharacterId { get; init; }

    public required string Map { get; init; }

    public float X { get; init; }

    public float Y { get; init; }

    /// <summary>摆放时的朝向（进图条件摆放会写）；没写就是 <c>south</c>。</summary>
    public string? Facing { get; init; }

    /// <summary>和这个人交互完之后要演的剧本（原版 <c>entity.afterInteractScript</c>）。</summary>
    public string? AfterInteractScript { get; init; }

    /// <summary><c>flag</c> 或 <c>always</c>。空表示无条件。</summary>
    public JsonElement Condition { get; init; }
}
