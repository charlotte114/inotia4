namespace Inotia4.Domain.Tests;

sealed class PartyTestWorld
{
    public const string LeaderId = "player";

    public CounterattackMode Counterattack = CounterattackMode.Off;

    public bool InCombatValue;

    public readonly List<EnemyPlayableSkill> SkillList = [];

    public readonly Dictionary<string, string> SkillKinds = new();

    public int Regroups;

    public int Followed;

    public int Stops;

    internal readonly Dictionary<string, Vec2> _actors = new();

    public PartyTestWorld() => _actors[LeaderId] = new Vec2(320, 320);

    public PartyController AddMember(string id, Vec2 position)
    {
        _actors[id] = position;
        var port = new TestPartyPort(this);
        var combat = new CombatController(id, PartyTestAttack(), port);
        return new PartyController(id, port, combat, new FixedRandom());
    }

    public void AddEnemy(string id, Vec2 position) => _actors[id] = position;

    internal static ResolvedBasicAttack PartyTestAttack() => new()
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

    internal sealed class FixedRandom : Random
    {
        protected override double Sample() => 0.999;

        public override double NextDouble() => 0.999;
    }
}

sealed class TestPartyPort(PartyTestWorld world) : IPartyPort
{
    public int RangeBonus { get; init; }

    public int RangeBonusUnits(string id) => RangeBonus;

    public IReadOnlyList<PartyBuffSlot?> PartySlots() =>
        Candidates().Where(actor => actor.Team == "party").Select(actor => new PartyBuffSlot(actor, true, true)).ToList();

    public Combatant? Actor(string id)
    {
        if (!world._actors.TryGetValue(id, out var position)) return null;
        var team = id == "slime" ? "hostile" : "party";
        return new Combatant(id, team, position, new CollisionBox(), "south");
    }

    public IReadOnlyList<Combatant> Candidates() =>
        world._actors.Keys.Select(id => Actor(id)!).ToList();

    public string Facing() => "south";

    public void MoveToward(Vec2 position)
    {
    }

    public void Stop() => world.Stops += 1;

    public bool CanStand(Vec2 position, string? clearanceActorId = null) => true;

    public Action Play(CombatAction action, Action<int> frame, Action complete)
    {
        return () => { };
    }

    public void Frame(CombatAction action, int index, Action<string, string?> contact,
        SkillUnitsReady unitsReady, Action? areaContact = null)
    {
    }

    public void Contact(AttackContact contact)
    {
    }

    public Combatant? Leader() => Actor(PartyTestWorld.LeaderId);

    public string? FocusTarget() => null;

    public bool InCombat() => world.InCombatValue;

    public CounterattackMode Counterattack() => world.Counterattack;

    public int DamageCount() => 0;

    public void FollowPath(Func<Vec2?> nextWaypoint)
    {
        world.Followed += 1;
        nextWaypoint();
    }

    public void Regroup() => world.Regroups += 1;

    public IReadOnlyList<EnemyPlayableSkill> Skills() => world.SkillList;

    public string? SkillKind(string id) => world.SkillKinds.GetValueOrDefault(id);

    public (int Health, int MaxHealth)? Vitals(string id) => null;

    public bool Attacking(string id) => false;

    public int AttackRange() => 4;

    public Rect NavigationBounds() => new(0f, 0f, 1024f, 1024f);
}

internal sealed class ManaTestMember(string id, int health, int mana, int maxMana) : ManaMember
{
    public string Id => id;

    public int Health => health;

    public int Mana { get; private set; } = mana;

    public int MaxMana => maxMana;

    public void SetMana(int value) => Mana = value;
}

sealed class FakeNavActor(object key, CollisionBox box, Vec2 position, bool party, bool enabled = true,
    bool ghost = false) : INavigationActor
{
    public object Key => key;

    public NavigationShape Shape => NavigationShape.Of(box);

    public Vec2 Position { get; set; } = position;

    public bool Enabled => enabled;

    public bool Party => party;

    public bool Ghost => ghost;

    public bool StrictTerrain => party;
}
