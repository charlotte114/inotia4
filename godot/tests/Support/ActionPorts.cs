namespace Inotia4.Domain.Tests;

sealed class FlightRecorder : IFlightPort
{
    private readonly Func<Combatant?> _actor;

    public FlightRecorder(Func<Combatant?> actor) => _actor = actor;

    public List<FlightEvent> Events { get; } = [];

    public Combatant? Actor(string id) => _actor();

    public void Emit(FlightEvent action) => Events.Add(action);
}

sealed class TransitionRecorder : ITransitionPort
{
    private readonly Func<Combatant?> _actor;

    public TransitionRecorder(Func<Combatant?> actor) => _actor = actor;

    public List<string> Effects { get; } = [];

    public Combatant? Actor(string id) => _actor();

    public void Emit(FlightEvent action)
    {
    }

    public void Effect(string name, Vec2 position) => Effects.Add(name);
}

sealed class FollowUpProbe(SkillCatalog catalog, string classId, SkillLoadout skills) : ICombatFollowUpPort
{
    public SkillCatalog Catalog => catalog;
    public CombatRuntime Runtime { get; } = new(() => 0);
    public (string ClassId, SkillLoadout Skills)? Loadout(string id) => id == "ally" ? (classId, skills) : null;
    public Func<double> Random => () => 0;
    public bool Active() => true;
    public Combatant? Actor(string id) => new(id, id, Vec2.Zero, new CollisionBox());
    public void CasterStrikes(string casterId, CasterStrikes strikes) { }
    public ITransitionPort Flight { get; } = new TransitionRecorder(() => null);
    public List<(string Caster, string? Target, string Skill, int Level, SkillAction Action)> Hits { get; } = [];

    public void Execute(string casterId, string? targetId, string skillId, int level, SkillAction action, Vec2? origin) =>
        Hits.Add((casterId, targetId, skillId, level, action));
}

sealed class RecordingActionPort : ICombatActionPort
{
    private readonly CombatRuntime _runtime;

    public RecordingActionPort() => _runtime = new CombatRuntime(() => Frame);

    public long Frame { get; set; }

    public Dictionary<string, Combatant> Actors { get; } = [];

    public List<string> Log { get; } = [];

    public List<string> Effects { get; } = [];

    public List<string> Contacts { get; } = [];

    public List<string> Notifications { get; } = [];

    public List<int> Poses { get; } = [];

    public List<FlightRequest> FlightRequests { get; } = [];

    public List<string> Flights { get; } = [];

    public List<float> Screens { get; } = [];

    private readonly List<Action<Vec2>> _arrivals = [];

    public CombatRuntime Runtime => _runtime;

    public BattleContent Catalog { get; } = new();

    public Func<double> Random => () => 0.5;

    public Combatant? Actor(string id) => Actors.GetValueOrDefault(id);

    public IReadOnlyList<Combatant> Candidates() => Actors.Values.ToList();

    public (int Width, int Height) Viewport() => (960, 640);

    public void Pose(CombatAction action, int index) => Poses.Add(index);

    public Vec2? EffectPosition { get; private set; }

    public void Effect(string name, string variant, Vec2 position, string? placement = null, string? recipientId = null)
    {
        EffectPosition = position;
        Effects.Add(name);
        Log.Add($"effect:{name}");
    }

    public void Flight(FlightEvent flight)
    {
        Flights.Add(flight.GetType().Name);
        Log.Add($"flight:{flight.GetType().Name}");
    }

    public void Screen(float transparency) => Screens.Add(transparency);

    public void Notify(string name, IReadOnlyDictionary<string, object?> data) => Notifications.Add(name);

    public bool CanSummonAt(Vec2 position, CollisionBox bounds) => true;

    public Vec2? NearestSummonSpot(Vec2 position, CollisionBox bounds, Vec2? preferred = null) =>
        preferred ?? position;

    public void BeginSummons(string ownerId)
    {
    }

    public string? Summon(string ownerId, string enemyId, Vec2 position) => $"{enemyId}#1";

    public void Contact(string id, string? hand)
    {
        Contacts.Add(hand is null ? $"contact:{id}" : $"contact:{id}:{hand}");
        Log.Add(hand is null ? $"contact:{id}" : $"contact:{id}:{hand}");
    }

    public void Reset()
    {
        Log.Clear();
        Effects.Clear();
        Contacts.Clear();
        Notifications.Clear();
        Poses.Clear();
        FlightRequests.Clear();
        Flights.Clear();
        Screens.Clear();
    }
}

internal sealed class AttackProcTestPort(Func<double> random, List<string> log,
    int SplashCount = 0, bool ZeroChances = false)
    : AttackProcExecutor.IAttackProcPort
{
    public Func<double>? Random => random;

    public int ReadChance(string key) => ZeroChances ? 0 : 1000;

    public void ApplyDamage(int amount) => log.Add($"damage:{amount}");

    public void ApplyBuff(string key) => log.Add($"buff:{key}");

    public int FireSplash(int amount)
    {
        log.Add($"splash:{amount}");
        return SplashCount;
    }
}

internal sealed record DisturbanceActor(
    Vec2 Position, CollisionBox Bounds, string Id, bool SameCamp, bool OwnSummon, int EffectiveDefense)
    : Disturbance.IActor;

/// <summary>按顺序取骰的小队列，取空时停在最后一个值（执行器不该再取）。</summary>
internal sealed class Dice(params double[] values)
{
    private int _index;

    public double Next()
    {
        var value = values[Math.Min(_index, values.Length - 1)];
        _index += 1;
        return value;
    }
}
internal sealed class ActionDispatchProbe(List<string> log, bool stealthed = true) : IActionDispatchPort
{
    public bool IsStealthed()
    {
        log.Add("is-stealthed");
        return stealthed;
    }

    public void Work() => log.Add("work");

    public void RemoveStealth() => log.Add("remove-stealth");

    public void AfterStealthBreak() => log.Add("after-break");

    public void Sound() => log.Add("sound");
}
