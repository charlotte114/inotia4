namespace Inotia4.Domain.Tests;

sealed class WorldStateSink(StoryWorldState world) : IWorldCommandSink
{
    public readonly List<StoryWorldCommand> Commands = [];

    public void Apply(StoryWorldCommand command)
    {
        Commands.Add(command);
        world.Apply(command);
    }

    public void DropItem(string map, float x, float y, string item, int quantity) { }
}

sealed class LcgRandom(uint seed = 12345u)
{
    private uint _state = seed;

    public double Next()
    {
        _state = unchecked(_state * 1664525u + 1013904223u);
        return _state / 4294967296.0;
    }
}

sealed class WorldCommandSpy(
    List<WorldPlace> placed,
    List<(string, string?, bool)> removed,
    List<(string, string, string?, bool)> visibilities,
    List<(string, float, float)> travels) : IWorldCommandSink
{
    public void Apply(StoryWorldCommand command)
    {
        switch (command)
        {
            case PlaceCommand place when place.Entity is { } entity:
                placed.Add(new WorldPlace(entity.Id, entity.Map!, entity.Actor!, entity.CharacterId,
                    entity.X ?? 0f, entity.Y ?? 0f, entity.Facing, entity.Visible != false,
                    place.VisitScope ? "visit" : null));
                break;
            case RemoveCharacterCommand remove:
                removed.Add((remove.Map, remove.CharacterId, remove.All));
                break;
            case ActorVisibilityCommand visibility:
                visibilities.Add((visibility.Map, visibility.Actor, visibility.CharacterId, visibility.Visible));
                break;
            case TravelCommand travel:
                travels.Add((travel.Destination.Map, travel.Destination.X, travel.Destination.Y));
                break;
        }
    }

    public void DropItem(string map, float x, float y, string item, int quantity) =>
        drops.Add((map, x, y, item, quantity));

    public readonly List<(string Map, float X, float Y, string Item, int Quantity)> drops = [];
}

sealed class MemorySaveStorage : ISaveStorage
{
    public readonly Dictionary<string, string> Items = new();

    public string? GetItem(string key) => Items.TryGetValue(key, out var value) ? value : null;

    public void SetItem(string key, string value) => Items[key] = value;

    public void RemoveItem(string key) => Items.Remove(key);
}

sealed class MemoryStorage
{
    private readonly Dictionary<string, string> _items = [];

    public string? Read(string key) => _items.TryGetValue(key, out var value) ? value : null;

    public void Write(string key, string value) => _items[key] = value;

    public void Set(string key, string value) => _items[key] = value;
}

sealed class FakeAutoSavePorts : IAutoSavePorts
{
    public int Writes;
    public bool EnabledOn = true;
    public bool LockedOn;
    public SaveGame? CaptureResult = new SaveGame { Format = SaveGameStore.SaveFormat };

    public SaveGame? Capture() => CaptureResult;

    public void Write(SaveGame game) => Writes += 1;

    public bool Enabled() => EnabledOn;

    public bool Locked() => LockedOn;
}
