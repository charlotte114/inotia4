namespace Inotia4.Domain.Tests;

sealed class TestThreatPort : ICombatThreatPort
{
    private readonly Dictionary<string, CombatThreatActor> _actors = [];
    private readonly CombatThreatSystem _system;
    public long Tick { get; set; }

    public TestThreatPort() => _system = new CombatThreatSystem(this);

    public CombatThreatSystem System => _system;

    public void Add(
        string id,
        string team,
        int level = 1,
        CombatThreatRole? role = null,
        bool active = true,
        Vec2? position = null)
    {
        _actors[id] = new CombatThreatActor
        {
            Id = id,
            Team = team,
            Position = position ?? new Vec2(0, 0),
            Bounds = new CollisionBox(),
            Active = active,
            Level = level,
            SightRangeUnits = 12,
            TracksThreat = team == "enemy",
            Role = role,
        };
    }

    public int? LedgerScore(string ownerId, string sourceId) =>
        _system.CaptureState().Entries
            .FirstOrDefault(entry => entry.OwnerId == ownerId && entry.SourceId == sourceId)?.Score;

    public CombatThreatActor? Actor(string id) => _actors.GetValueOrDefault(id);

    public IReadOnlyList<CombatThreatActor> Actors() => [.. _actors.Values];

    public string? TargetId { get; set; }

    public string? CurrentTarget(string ownerId) => TargetId;

    public long LogicTick() => Tick;

    public int GenerationRate(string sourceId) => 1000;

    public int ReductionRate(string sourceId) => 0;

    public (int Physical, int Magic) NormalDamage(string sourceId) => (100, 0);

    public CombatConditions Conditions { get; } = new();

    public StateApplicationDecision TauntDecision { get; set; } = StateApplicationDecision.Accept(1, 1, 1);

    public StateApplicationDecision ResolveTaunt(string sourceId, string targetId) => TauntDecision;

    public void CombatStarted(string ownerId)
    {
    }
}

sealed class TestEnemyThreat : IEnemyThreatPort
{
    private readonly ThreatLedger _ledger = new();

    public void Add(string source, int score) => _ledger.Add("self", source, score, 0);

    public void Clear() => _ledger.ClearOwner("self");

    public string? Select(string? current) => _ledger.Select("self", current, _ => true);

    public void Notice(string source) => _ledger.Add("self", source, 1, 0);

    public bool Has(string source) => _ledger.Score("self", source) is not null;
}

sealed class TestEnemyPort : IEnemyPort
{
    public TestEnemyPort(string id, Vec2 self, Vec2 target)
    {
        Self = new Combatant(id, "enemy", self, new CollisionBox(), "south");
        Target = new Combatant("player", "player", target, new CollisionBox(), "south");
    }

    public Combatant Self;
    public Combatant Target;
    public string? TargetId;
    public (int Current, int Maximum)? HealthValue;
    public Vec2 HomePoint;
    public Func<double> Random = () => 0.5;

    public IEnemyThreatPort? ThreatPort;
    public IEnemyThreatPort? Threat => ThreatPort;

    public int Moves;
    public int Followed;
    public int Stops;
    public string FacingValue = "south";
    public Action<int>? PendingFrame;
    public Action? PendingComplete;

    public Combatant? Actor(string id) =>
        id == Self.Id ? Self : id == Target.Id ? Target : null;

    public IReadOnlyList<Combatant> Candidates() => [Target];

    public string Facing() => FacingValue;

    public void MoveToward(Vec2 position) => Moves += 1;

    public void Stop() => Stops += 1;

    public bool CanStand(Vec2 position, string? clearanceActorId = null) => true;

    public Action Play(CombatAction action, Action<int> frame, Action complete)
    {
        PendingFrame = frame;
        PendingComplete = complete;
        FacingValue = action.Facing;
        return () => { };
    }

    public void Frame(CombatAction action, int index, Action<string, string?> contact,
        SkillUnitsReady unitsReady, Action? areaContact = null)
    {
        _ = unitsReady;
        if (action.Skill is not null || action.BasicAttack is null) return;
        foreach (var hand in BasicAttackRules.StrikesAtFrame(action.BasicAttack, index))
            if (action.Target is { } target) contact(target.Id, hand);
    }

    public void Contact(AttackContact contact)
    {
    }

    public void FollowPath(Func<Vec2?> nextWaypoint)
    {
        Followed += 1;
        nextWaypoint();
    }

    public void FinishPlayback()
    {
        PendingComplete?.Invoke();
        PendingComplete = null;
    }

    public Vec2 Home() => HomePoint;

    public (int Current, int Maximum)? Health(string id) => HealthValue;

    public Rect NavigationBounds() => new(0, 0, 1024, 1024);

    public void Face(string facing) => FacingValue = facing;
}

sealed class TestCombatPort : ICombatPort
{
    public ResolvedBasicAttack? PlayedAttack { get; private set; }

    public NavigationWorld? Navigation { get; init; }

    public bool? CanPlaceBody(Vec2 position, string? clearanceActorId = null) =>
        Navigation?.CanPlaceBody(NavigationShape.Of(Caster.Bounds), position);

    public bool? CanReach(Vec2 position) =>
        Navigation?.Path(NavigationShape.Of(Caster.Bounds), Caster.Position, position) is not null;

    public void Relocate(Vec2 position, string? clearanceActorId = null) =>
        Caster = Caster with { Position = position };

    public Combatant Caster = new("caster", "enemy", new Vec2(0, 0), new CollisionBox());
    public Combatant? Target;
    public string PlayedFacing = string.Empty;
    public Action<int>? PendingFrame;
    public Action? PendingComplete;
    public Action? PendingCancel;
    public bool Cancelled;
    public int Moves;
    public bool Stopped;
    public List<(string Caster, string Target, string Hand)> Contacts = [];
    public List<SkillUnitHit> Units = [];
    public CombatCooldownStore? Store;
    public int Mana = 100;
    public int Spent;

    public IActorCooldownPort Cooldowns => Store?.ForActor(Caster.Id) ?? AlwaysReadyCooldownPort.Instance;

    public bool CanSpendMana(int cost) => Mana >= cost;

    public bool SpendMana(int cost)
    {
        if (Mana < cost) return false;
        Mana -= cost;
        Spent += cost;
        return true;
    }

    public SkillUnitOutcome Unit(SkillUnitHit hit)
    {
        Units.Add(hit);
        return SkillUnitOutcome.Success;
    }

    public Combatant? Actor(string id) =>
        id == Caster.Id ? Caster : id == Target?.Id ? Target : null;

    public IReadOnlyList<Combatant> Candidates() => Target is null ? [] : [Target];

    public string Facing() => Caster.Facing ?? "south";

    public void MoveToward(Vec2 position) => Moves += 1;

    public void Stop() => Stopped = true;

    public bool CanStand(Vec2 position, string? clearanceActorId = null) => true;

    public Action Play(CombatAction action, Action<int> frame, Action complete)
    {
        PlayedFacing = action.Facing;
        PlayedAttack = action.BasicAttack;
        PendingFrame = frame;
        PendingComplete = complete;
        // 取消回调只中断表现，不能反过来调完成回调（取消是纯中断）。
        PendingCancel = () => Cancelled = true;
        return PendingCancel;
    }

    public void Frame(CombatAction action, int index, Action<string, string?> contact,
        SkillUnitsReady unitsReady, Action? areaContact = null)
    {
        _ = areaContact;
        if (action.Skill is { } skill)
        {
            foreach (var item in SkillActionRules.SkillPlaybackEvents(skill.Action, index, skill.Level ?? 1,
                         action.RepeatState))
                if (item is UnitsEvent units)
                    unitsReady(new SkillUnitsArrival { Event = units, SelectedTargetId = action.Target?.Id });
            return;
        }

        if (action.BasicAttack is null) return;
        foreach (var hand in BasicAttackRules.StrikesAtFrame(action.BasicAttack, index))
            if (action.Target is { } target) contact(target.Id, hand);
    }

    public void Contact(AttackContact contact) =>
        Contacts.Add((contact.CasterId, contact.TargetId, contact.Hand ?? "main-hand"));
}

sealed class TestSkillUnitPort : ISkillUnitSequencePort
{
    public required IReadOnlyList<IReadOnlyList<string>> TargetsByCue { get; init; }

    public Func<int, string, SkillUnitOutcome> UnitResult { get; init; } = (_, _) => SkillUnitOutcome.Success;

    public IReadOnlyList<string> Targets(int cueIndex) => TargetsByCue[cueIndex];

    public SkillUnitOutcome Unit(int cueIndex, string targetId) => UnitResult(cueIndex, targetId);
}

sealed class TestBuffResourcePort : IBuffResourcePort
{
    public int Captured { get; private set; }

    public int Applied { get; private set; }

    public string? LastActorId { get; private set; }

    public ResourceCapacities CaptureResourceCapacities(string actorId)
    {
        Captured += 1;
        LastActorId = actorId;
        return new ResourceCapacities(1672, 100);
    }

    public void OnApply(string actorId, BattleBuffEffect effect, ResourceCapacities entry)
    {
        Applied += 1;
        LastActorId = actorId;
    }
}

sealed class TestEffectPort : ICombatEffectPort
{
    private readonly HashSet<string> _actors = ["caster", "enemy"];

    public TestEffectPort(CombatConditions conditions) => Conditions = conditions;

    public CombatConditions Conditions { get; }

    public CombatThreatSystem? Threat => null;

    public List<HitResult> Hits { get; } = [];

    public List<HitResult> Shown { get; } = [];

    public double Random() => 0.0;

    public T Run<T>(Func<T> work) => work();

    public bool Available(string id) => _actors.Contains(id);

    public bool PartySide(string id) => id == "caster";

    public Fighter? Fighter(string id) => id switch
    {
        "caster" => new Fighter { Level = 1, HitBase = 100, PhysicalAttack = 10 },
        "enemy" => new Fighter { Level = 1, HitBase = 100 },
        _ => null,
    };

    public Vec2? Position(string id) => _actors.Contains(id) ? Vec2.Zero : null;

    public Vitals? Vitals(string id) => _actors.Contains(id) ? new Vitals(100, 50, 100) : null;

    public int Attribute(string id, string key) => 0;

    public string ValueSourceId(string id, ICombatUnit unit) => id;

    public PreparedDamage? Prepare(SkillUnitHit hit) =>
        DamageFormula.Prepare((NumericUnit)hit.Skill.Action.CombatUnits![hit.CueIndex], hit.Skill.Level ?? 1,
            PrimaryAttributeMath.Zero());

    public bool ApplyBuff(string id, string buffId, int strength, BattleBuffEffect effect, string sourceId) => true;

    public StateApplicationRequest StateRequest(string sourceId, string targetId, string state) =>
        new() { State = state, SourceRelation = "hostile", Kind = "action" };

    public void StateAccepted(string targetId, string state)
    {
    }

    public SkillUnitOutcome CommandSummons(SkillUnitHit hit) => SkillUnitOutcome.Success;

    public SkillUnitOutcome Summon(SkillUnitHit hit, SummonCombatUnit unit, int rank) => SkillUnitOutcome.Success;

    public void RestoreHealth(string id, int amount)
    {
    }

    public void SetMana(string id, int value)
    {
    }

    public void HealAccepted(string sourceId, string targetId)
    {
    }

    public SkillReactionBuff? LearnedBuff(string id, string key) => null;

    public int RearBonus(string sourceId, string targetId) => 0;

    public Func<HitResult, string, HitResult>? ResolveReactions { get; init; }

    public HitResult Reactions(SkillUnitHit hit, HitResult result, string kind, Vec2? position) =>
        ResolveReactions?.Invoke(result, kind) ?? result;

    public void Hit(SkillUnitHit hit, HitResult result, HitPresentation presentation) => Hits.Add(result);

    public void DropMana(string id, int damage, Vec2? position, string? kind)
    {
    }

    public void ShowHit(SkillUnitHit hit, HitResult result, HitPresentation presentation) => Shown.Add(result);
}

sealed class ReactionPorts : ISkillReactionPorts
{
    private readonly Mulberry32 _random;
    private readonly bool _noLearnedBuff;

    public ReactionPorts(uint seed, bool noLearnedBuff)
    {
        _random = new Mulberry32(seed);
        _noLearnedBuff = noLearnedBuff;
    }

    public double Random() => _random.Next();

    public SkillReactionBuff? LearnedBuff(string ownerId, string skill) => _noLearnedBuff
        ? null
        : new SkillReactionBuff(skill, 5004, new BattleBuffEffect { DurationMs = 6000, TickMs = 0 });
}

sealed class Mulberry32
{
    private uint _state;

    public Mulberry32(uint seed) => _state = seed;

    public double Next()
    {
        unchecked
        {
            _state += 0x6D2B79F5u;
            var t = _state;
            t = (t ^ (t >> 15)) * (t | 1u);
            t ^= t + (t ^ (t >> 7)) * (t | 61u);
            return (t ^ (t >> 14)) / 4294967296.0;
        }
    }
}
