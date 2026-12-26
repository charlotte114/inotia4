namespace Inotia4.Domain.Tests;

sealed class SummonTestWorld
{
    public const string OwnerId = "player";

    public readonly CollisionGrid Grid;

    public Vec2 OwnerPosition;

    public SummonTactics? Tactics;

    public List<string>? SummonStates;

    public int Stops;

    public int Followed;

    private readonly Dictionary<string, (string Team, Vec2 Position)> _actors = new();

    private FriendlySummonController? _summon;

    private string? _summonId;

    public SummonTestWorld(int tiles = 40)
    {
        var blocked = new bool[tiles * tiles];
        Grid = new CollisionGrid(new MapDefinition
        {
            TileSize = 16,
            Columns = tiles,
            Rows = tiles,
            Width = tiles * 16,
            Height = tiles * 16,
            Blocked = blocked,
        });
    }

    public FriendlySummonController AddSummon(string id, Vec2 position)
    {
        _actors[id] = ("player", position);
        _actors[OwnerId] = ("player", OwnerPosition);
        _summonId = id;
        var behavior = new EnemyBehavior
        {
            Aggression = "active",
            AwarenessRangeUnits = 20,
            MoveSpeedPxPerSecond = 80,
            CanMove = true,
        };
        _summon = new FriendlySummonController(id, OwnerId, FriendlySummonRole.HellSoldier, behavior,
            SummonFakeAttack(), new TestSummonPort(this));
        return _summon;
    }

    public void AddEnemy(string id, Vec2 position) => _actors[id] = ("hostile", position);

    public FriendlySummonController Summon => _summon ?? throw new Exception("还没召唤");

    public IReadOnlyList<Combatant> ActorsForPort() => _actors.Keys.Select(id => Actor(id)!).ToList();

    public void Sync() => _actors[OwnerId] = ("player", OwnerPosition);

    public Combatant? Actor(string id)
    {
        if (!_actors.TryGetValue(id, out var entry)) return null;
        var position = id == OwnerId ? OwnerPosition : entry.Position;
        var states = id == _summonId ? SummonStates : null;
        return new Combatant(id, entry.Team, position, new CollisionBox(), "south", states);
    }

    internal static ResolvedBasicAttack SummonFakeAttack() => new()
    {
        Definition = new BasicAttackDefinition
        {
            CycleFrames = 4,
            FrameDurationMs = 60,
            StrikeFrame = 2,
            ApproachDistanceUnits = 4,
            SearchRadiusPx = 64,
        },
        EffectiveCycleFrames = 4,
        DurationMs = 240,
        Clips = new Dictionary<string, string>(),
        Sequence = new Dictionary<string, int[]>(),
    };
}

sealed class TestSummonPort(SummonTestWorld world) : IFriendlySummonPort
{
    public CombatAction? LastAction;

    public Action? PendingComplete;

    public Combatant? Actor(string id) => world.Actor(id);

    public IReadOnlyList<Combatant> Candidates() =>
        world.ActorsForPort();

    public string Facing() => "south";

    public void MoveToward(Vec2 position)
    {
    }

    public void Stop() => world.Stops += 1;

    public bool CanStand(Vec2 position, string? clearanceActorId = null) =>
        world.Grid.CanStandOnTerrain(position.X, position.Y);

    public Action Play(CombatAction action, Action<int> frame, Action complete)
    {
        PendingComplete = complete;
        LastAction = action;
        return () => { };
    }

    public void Frame(CombatAction action, int index, Action<string, string?> contact,
        SkillUnitsReady unitsReady, Action? areaContact = null)
    {
        _ = unitsReady;
        _ = areaContact;
        if (action.Skill is not null || action.BasicAttack is null) return;
        foreach (var hand in BasicAttackRules.StrikesAtFrame(action.BasicAttack, index))
            if (action.Target is { } target) contact(target.Id, hand);
    }

    public void Contact(AttackContact contact)
    {
    }

    public void FollowPath(Func<Vec2?> nextWaypoint)
    {
        world.Followed += 1;
        nextWaypoint();
    }

    public Vec2 Home() => world.OwnerPosition;

    public (int Current, int Maximum)? Health(string id) => id == SummonTestWorld.OwnerId ? (100, 100) : null;

    public Rect NavigationBounds() => world.Grid.Bounds;

    public IStandability NavigationSnapshot() => world.Grid;

    public SummonTactics Tactics() =>
        world.Tactics ?? new SummonTactics([], null, null, [], [SummonTestWorld.OwnerId]);

    public bool TryRecall() => false;

    public bool AutonomousTarget(string id) => true;
}
