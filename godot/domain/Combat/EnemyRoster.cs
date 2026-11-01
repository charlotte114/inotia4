namespace InotiaStory.Domain.Combat;

/// <summary>
/// 地图上一个敌人实例（原版 <c>battle.ts</c> 的 <c>PlacedEnemy</c>）：
/// <see cref="Key"/> 是生成点的稳定 id（同图重建靠它认回同一个敌人）。
/// </summary>
public sealed class PlacedEnemy
{
    public required string Key { get; init; }

    public required string EnemyId { get; set; }

    public float X { get; set; }

    public float Y { get; set; }

    /// <summary>当前血量；没写过表示按计算出的上限。</summary>
    public int? Health { get; set; }

    /// <summary>当前魔力；没写过表示按计算出的上限。</summary>
    public int? Mana { get; set; }

    /// <summary>覆盖内容里的等级（召唤物按主人等级派生时用）。</summary>
    public int? Level { get; set; }

    public bool? Elite { get; set; }

    public PlacedEnemy Clone() => new()
    {
        Key = Key, EnemyId = EnemyId, X = X, Y = Y, Health = Health, Mana = Mana, Level = Level, Elite = Elite,
    };
}

/// <summary>名册快照（原版 <c>EnemyRoster.captureState</c>）：成员、实例序号与模拟队伍人数。</summary>
public sealed record EnemyRosterState(IReadOnlyList<PlacedEnemy> Enemies, int Sequence, int PartySize);

/// <summary>
/// 管理地图敌人及召唤物的实例状态（原版 <c>src/domain/enemy-roster.ts</c> 的 <c>EnemyRoster</c>）。
/// 只存身份与血魔，不含外观；外观由场景按 <see cref="PlacedEnemy.Key"/> 对齐。
/// </summary>
public class EnemyRoster
{
    private readonly List<PlacedEnemy> _enemies = [];

    private readonly List<Action> _listeners = [];

    private int _sequence;

    private int _partySize = 1;

    public IReadOnlyList<PlacedEnemy> Enemies => _enemies;

    /// <summary>模拟队伍人数：影响敌人生命与攻击、经验。</summary>
    public int PartySize => _partySize;

    public EnemyRosterState CaptureState() => new(
        _enemies.Select(enemy => enemy.Clone()).ToArray(), _sequence, _partySize);

    public virtual void RestoreState(EnemyRosterState state)
    {
        _enemies.Clear();
        _enemies.AddRange(state.Enemies.Select(enemy => enemy.Clone()));
        _sequence = state.Sequence;
        _partySize = state.PartySize;
        Notify();
    }

    /// <summary>名册变化时回调。返回退订委托。</summary>
    public IDisposable Subscribe(Action listener)
    {
        _listeners.Add(listener);
        return new Unsubscribe(this, listener);
    }

    private void Notify()
    {
        foreach (var listener in _listeners.ToArray()) listener();
    }

    /// <summary>登记一个敌人并分配实例标识。</summary>
    public PlacedEnemy PlaceEnemy(string enemyId, float x, float y)
    {
        var placed = new PlacedEnemy { Key = $"enemy-{++_sequence}", EnemyId = enemyId, X = x, Y = y };
        _enemies.Add(placed);
        Notify();
        return placed;
    }

    /// <summary>按稳定实例标识恢复一个生成点（同图重建时用）。</summary>
    public void RestoreEnemy(PlacedEnemy placed)
    {
        if (_enemies.Any(enemy => enemy.Key == placed.Key)) return;
        _enemies.Add(placed.Clone());
        Notify();
    }

    /// <summary>移出名单；外观由场景负责销毁。</summary>
    public void RemoveEnemy(string key)
    {
        if (_enemies.All(enemy => enemy.Key != key)) return;
        _enemies.RemoveAll(enemy => enemy.Key == key);
        Notify();
    }

    /// <summary>更新站位或召唤落点。</summary>
    public void MoveEnemy(string key, float x, float y)
    {
        var placed = _enemies.FirstOrDefault(enemy => enemy.Key == key);
        if (placed is null) return;
        placed.X = x;
        placed.Y = y;
    }

    /// <summary>按实例标识与内容定义算一份带血魔的数值快照；找不到就当没有。</summary>
    public EnemySnapshot? EnemySnapshot(string key, Content.EnemyDefinition definition, int playerLevel = 1,
        int sceneLevel = 1)
    {
        var placed = _enemies.FirstOrDefault(enemy => enemy.Key == key && enemy.EnemyId == definition.Id);
        if (placed is null) return null;

        var stats = EnemyStatsCalculator.Calculate(definition, new EnemyStatsOptions(
            Level: placed.Level, Elite: placed.Elite, PartySize: _partySize,
            PlayerLevel: playerLevel, SceneLevel: sceneLevel));
        return new EnemySnapshot(key, definition.Name, stats,
            BoundedHealth(placed.Health ?? stats.MaxHealth, stats.MaxHealth),
            BoundedHealth(placed.Mana ?? stats.MaxMana, stats.MaxMana));
    }

    public virtual void SetEnemyHealth(string key, int value, Content.EnemyDefinition definition)
    {
        var placed = _enemies.FirstOrDefault(enemy => enemy.Key == key && enemy.EnemyId == definition.Id);
        var snapshot = EnemySnapshot(key, definition);
        if (placed is null || snapshot is null) return;

        var health = BoundedHealth(value, snapshot.MaxHealth);
        if (health == snapshot.Health) return;
        placed.Health = health;
        Notify();
    }

    public virtual void SetEnemyMana(string key, int value, Content.EnemyDefinition definition)
    {
        var placed = _enemies.FirstOrDefault(enemy => enemy.Key == key && enemy.EnemyId == definition.Id);
        var snapshot = EnemySnapshot(key, definition);
        if (placed is null || snapshot is null) return;

        var mana = BoundedHealth(value, snapshot.MaxMana);
        if (mana == snapshot.Mana) return;
        placed.Mana = mana;
        Notify();
    }

    /// <summary>
    /// 改模拟队伍人数：先算好全部新血量，再一次性写入，订阅者读到的血量与上限保持一致。
    /// </summary>
    public virtual void SetPartySize(int size, IReadOnlyList<Content.EnemyDefinition> definitions)
    {
        EnemyStatsCalculator.PartySize(size);
        if (size == _partySize) return;

        var changes = new List<(PlacedEnemy Placed, int? Health)>();
        foreach (var placed in _enemies)
        {
            var definition = definitions.FirstOrDefault(enemy => enemy.Id == placed.EnemyId)
                             ?? throw new InvalidOperationException($"怪物内容缺失：{placed.EnemyId}");
            var before = EnemySnapshot(placed.Key, definition)!;
            var after = EnemyStatsCalculator.Calculate(definition, new EnemyStatsOptions(
                Level: placed.Level, Elite: placed.Elite, PartySize: size));
            var minimumHealth = before.Health > 0 ? 1 : 0;
            changes.Add((placed, placed.Health is null
                ? null
                : Math.Max(minimumHealth, (int)Math.Truncate(before.Health * (double)after.MaxHealth / before.MaxHealth))));
        }

        _partySize = size;
        foreach (var (placed, health) in changes) placed.Health = health;
        Notify();
    }

    /// <summary>把血量夹到 0..上限（原版 <c>boundedHealth</c>）。</summary>
    public static int BoundedHealth(int value, int maxHealth) => Math.Max(0, Math.Min(value, maxHealth));

    private sealed class Unsubscribe(EnemyRoster owner, Action listener) : IDisposable
    {
        public void Dispose() => owner._listeners.Remove(listener);
    }
}
