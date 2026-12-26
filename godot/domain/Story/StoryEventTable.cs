using System.Collections.Generic;
using System.Text.Json;
using Inotia4.Domain.World;

namespace Inotia4.Domain.Story;

public sealed class StoryEventTable
{
    private readonly List<StoryEventTrigger> _triggers = [];
    private readonly Dictionary<(string Quest, QuestStatus Status), List<StoryEventTrigger>> _questLocations = [];

    public StoryEventTable(JsonElement[] events)
    {
        foreach (var element in events)
        {
            var trigger = Parse(element);
            if (trigger is null) continue;
            _triggers.Add(trigger);
            if (trigger.Source is not ("region" or "near") || trigger.Spots.Count == 0) continue;
            foreach (var stage in StoryCondition.RequiredQuestStages(trigger.Condition))
            {
                if (!_questLocations.TryGetValue(stage, out var locations)) _questLocations[stage] = locations = [];
                locations.Add(trigger);
            }
        }
    }

    public IReadOnlyList<StoryEventTrigger> Triggers => _triggers;

    /// <summary>按当前任务、选项和事件进度筛掉未解锁或已播过的地点。</summary>
    public IEnumerable<StoryEventTrigger> QuestLocations(QuestJournal journal, string quest, QuestStatus status)
    {
        if (!_questLocations.TryGetValue((quest, status), out var events)) yield break;
        foreach (var trigger in events)
        {
            if (!trigger.Repeat && (journal.EventStarted(trigger.Id) || journal.EventDone(trigger.Id))) continue;
            if (trigger.TestCondition(journal, null)) yield return trigger;
        }
    }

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

        if (element.TryGetProperty("place", out var place)) trigger.Spots = ParseSpots(place);
        return trigger.Id.Length > 0 && trigger.Script.Length > 0 ? trigger : null;
    }

    internal static List<EventSpot> ParseSpots(JsonElement place)
    {
        var spots = new List<EventSpot>();

        if (place.ValueKind != JsonValueKind.Object)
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

    public required string Source { get; init; }

    public string Key { get; init; } = string.Empty;

    public bool Repeat { get; init; }

    public required string Script { get; init; }

    public string Map { get; init; } = string.Empty;

    public Rect? Region { get; set; }

    public string Near { get; init; } = string.Empty;

    public string? NearCharacterId { get; init; }

    /// <summary>
    /// 事件绑定的世界实体。内容里目前一条也没写，
    /// 但引用校验要对它做存在性检查，所以照样解析，不丢字段。
    /// </summary>
    public string Entity { get; init; } = string.Empty;

    public List<EventSpot> Spots { get; set; } = [];

    private readonly JsonElement _condition;
    internal StoryCondition.TriggerTest TestCondition { get; private init; } = static (_, _) => true;

    public JsonElement Condition
    {
        get => _condition;
        init
        {
            _condition = value;
            TestCondition = StoryCondition.PrepareTrigger(value);
        }
    }
}

public sealed record EventSpot(string Map, Vec2 Point);

public sealed class ActorPlacement
{
    public required string Id { get; init; }

    public required string Actor { get; init; }

    public string? CharacterId { get; init; }

    public required string Map { get; init; }

    public float X { get; init; }

    public float Y { get; init; }

    public string? Facing { get; init; }

    public string? AfterInteractScript { get; init; }

    public JsonElement Condition { get; init; }
}
