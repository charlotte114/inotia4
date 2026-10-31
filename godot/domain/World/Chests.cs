using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.World;

/// <summary>
/// 宝箱、泉水与可破坏物引出的敌人。
/// 对应原版 <c>EnemySpawn</c> 里这三个来源会用到的那几个字段：固定 id、敌人 id、落点，
/// 以及恒为 <c>false</c> 的 <see cref="Respawn"/>——这些怪只活到本次地图访问结束。
/// </summary>
/// <param name="Id">生成记录 id（<c>chest:访问序号:地图:实体:序号</c> 等）。</param>
/// <param name="EnemyId">battle.json 里的敌人 id。</param>
/// <param name="X">脚底世界横坐标。</param>
/// <param name="Y">脚底世界纵坐标。</param>
/// <param name="Respawn">原版这三个来源一律写 <c>false</c>：被击败后不再刷新。</param>
public sealed record ChestEnemySpawn(string Id, string EnemyId, float X, float Y, bool Respawn = false);

/// <summary>存档快照，对应原版 <c>ChestVisitsState</c>。</summary>
public sealed record ChestVisitsState(
    string? Map,
    int Visit,
    IReadOnlyList<string> Opened,
    IReadOnlyList<string> Consumed,
    IReadOnlyList<ChestEnemySpawn> Enemies);

/// <summary>
/// 开启记录与宝箱怪，属于**一次地图访问**。
/// 对应原版 <c>src/domain/chests.ts</c> 的 <c>ChestVisits</c>：
/// 同图场景重建继续使用这份记录（走过的地方不应该重新长出一个已经开过的箱子）。
/// </summary>
public sealed class ChestVisits
{
    private string? _map;
    private int _visit;
    private readonly HashSet<string> _opened = new();

    /// <summary>剧情摆放的一次性宝箱：开启后跨地图访问保持已消耗，不能反复领取。</summary>
    private readonly HashSet<string> _consumed = new();

    private readonly List<ChestEnemySpawn> _enemies = [];

    /// <summary>生成记录或本次访问变化时递增；只读投影可以据此复用上一次的结果。</summary>
    public int Revision { get; private set; }

    public string? MapId => _map;

    public IReadOnlyList<ChestEnemySpawn> Spawns => _enemies;

    public int Visit => _visit;

    /// <summary>本次访问里已经开过的箱子（按实体 id）。</summary>
    public IReadOnlyCollection<string> Opened => _opened;

    /// <summary>已经消耗掉的一次性宝箱（键是「地图:实体」，跨访问保留）。</summary>
    public IReadOnlyCollection<string> Consumed => _consumed;

    public ChestVisitsState CaptureState() => new(
        _map, _visit, _opened.ToList(), _consumed.ToList(), _enemies.ToList());

    public void RestoreState(ChestVisitsState state)
    {
        Revision++;
        _map = state.Map;
        _visit = state.Visit;
        _opened.Clear();
        foreach (var id in state.Opened) _opened.Add(id);
        _consumed.Clear();
        foreach (var id in state.Consumed ?? []) _consumed.Add(id);
        _enemies.Clear();
        _enemies.AddRange(state.Enemies ?? []);
    }

    /// <summary>
    /// 进图：换了地图才开新的一次访问——同一张图的场景重建沿用旧记录。
    /// </summary>
    public void EnterMap(string map)
    {
        if (map == _map) return;
        Revision++;
        _map = map;
        _visit++;
        _opened.Clear();
        _enemies.Clear();
    }

    private static string PersistentKey(string map, string entity) => $"{map}:{entity}";

    /// <param name="oneTime">剧情摆放的一次性宝箱：按「地图:实体」跨访问记录。</param>
    public bool IsOpened(string map, string entity, bool oneTime = false) =>
        oneTime ? _consumed.Contains(PersistentKey(map, entity)) : _map == map && _opened.Contains(entity);

    /// <summary>泉水喝出怪物：和宝箱怪走同一份生成记录，随本次地图访问一起重建。</summary>
    public void SpawnEnemy(string map, string key, string enemyId, Vec2 position)
    {
        Revision++;
        _enemies.Add(new ChestEnemySpawn($"spring:{_visit}:{map}:{key}", enemyId, position.X, position.Y));
    }

    /// <summary>可破坏物里开出的怪：同样只活到本次地图访问结束。</summary>
    public void SpawnBreakableEnemies(string map, string key, IReadOnlyList<string> enemyIds, Vec2 position)
    {
        if (map != _map) return;
        Revision++;
        for (var index = 0; index < enemyIds.Count; index += 1)
        {
            _enemies.Add(new ChestEnemySpawn(
                $"breakable:{_visit}:{map}:{key}:{index}", enemyIds[index], position.X, position.Y));
        }
    }

    /// <summary>
    /// 开箱：先记「已开」，再掷掉落；掷的过程中抛错就撤回记录（原版 try/catch 同一口径）。
    /// 返回值里的 <c>Enemies</c> 同时被记进本次访问的生成记录。
    /// </summary>
    public Drops.ChestOpenResult? Open(string map, string entity, Vec2 position,
        Func<Drops.ChestOpenResult> roll, bool oneTime = false)
    {
        if (map != _map) return null;
        var key = PersistentKey(map, entity);
        if (oneTime ? _consumed.Contains(key) : _opened.Contains(entity)) return null;

        Revision++;
        if (oneTime) _consumed.Add(key);
        else _opened.Add(entity);

        try
        {
            var result = roll();
            for (var index = 0; index < result.Enemies.Count; index += 1)
            {
                _enemies.Add(new ChestEnemySpawn(
                    $"chest:{_visit}:{map}:{entity}:{index}", result.Enemies[index], position.X, position.Y));
            }

            return result;
        }
        catch
        {
            if (oneTime) _consumed.Remove(key);
            else _opened.Remove(entity);
            throw;
        }
    }

    /// <summary>开箱淡出的时长（毫秒），对应原版 <c>CHEST_OPEN_MS</c>。</summary>
    public const int OpenMs = 600;
}

/// <summary>
/// 原版 <c>MAP_AddNPCItemLocation</c> 对宝箱的判定：每次进图重掷一次。
/// 对应 <c>src/domain/chests.ts</c> 的 <c>rollPlacement</c>。
///
/// 普通宝箱掷 1..99，不超过 29 才出现（约 29%）；优质宝箱先过同一道关，再过一道
/// 「1..99 达到 60」的关——过了才是优质宝箱，没过就降级成普通宝箱，所以优质宝箱
/// 实际约 11.6%。这一次没出现就返回 <c>null</c>。
/// </summary>
public static class ChestPlacement
{
    private const int PlacementDice = 99;

    public static MapEntity? RollPlacement(MapEntity entity, Func<double> random)
    {
        int Dice() => (int)Math.Floor(random() * PlacementDice) + 1;

        if (entity.Appear is { } appear && Dice() > appear.AtMost) return null;
        if (entity.Downgrade is { } downgrade && Dice() < downgrade.AtLeast)
            return entity.WithActor(downgrade.Actor);
        return entity;
    }
}

/// <summary>距离与朝向判定，对应 <c>src/domain/chests.ts</c> 的后半段（原版反汇编出来的常量）。</summary>
public static class ChestReach
{
    /// <summary>原版实体范围矩形 16×16、锚在脚底。</summary>
    private const float FootBoxSize = 16f;

    /// <summary><c>UTIL_GetRectDistance</c> 把两轴间隙之和右移 3 位，所以距离单位是 8 像素。</summary>
    private const float RectDistanceUnit = 8f;

    /// <summary><c>GAMESTATE_PressKeyPlay</c> 要求 <c>CHAR_GetDistance</c> 不超过 6。</summary>
    private const float RectDistanceLimit = 6f;

    /// <summary>身边 24 像素：两个脚底坐标的曼哈顿距离不超过它才算身边。</summary>
    public const float NearObjectDistance = 24f;

    /// <summary>原版 <c>PLAYER_DoCheckNearNPC</c> 的距离判定。</summary>
    public static bool NearInteractable(Vec2 from, Vec2 target) =>
        MathF.Abs(from.X - target.X) + MathF.Abs(from.Y - target.Y) <= NearObjectDistance;

    /// <summary>
    /// 身边的可交互对象。原版先按脚底曼哈顿 24 像素挑；目标自身带实体范围、把玩家挡在
    /// 24 像素外时，再用按键链路的矩形间隙档兜底。路障、栅栏这类机关体积大，
    /// 玩家只能贴着占位边缘站，靠这一档才够得着交互。
    /// </summary>
    public static bool NearInteractive(Vec2 from, Vec2 target, bool blocking) =>
        NearInteractable(from, target) || (blocking && CanReach(from, target));

    /// <summary>
    /// 原版 <c>CHAR_GetDistance</c> = <c>UTIL_GetRectDistance</c>：
    /// 两个 16×16 脚底矩形的两轴间隙之和 ÷ 8，要求不超过 6。
    /// </summary>
    public static bool CanReach(Vec2 from, Vec2 target)
    {
        var gapX = MathF.Max(0f, MathF.Abs(from.X - target.X) - FootBoxSize);
        var gapY = MathF.Max(0f, MathF.Abs(from.Y - target.Y) - FootBoxSize);
        return (gapX + gapY) / RectDistanceUnit <= RectDistanceLimit;
    }

    /// <summary>
    /// 原版 <c>GAMESTATE_PressKeyPlay</c> 在按攻击键时还要求玩家正面朝着目标：
    /// <c>CHAR_GetDirectionForCharacter</c> 给出目标所在的方向码（取间隙较大的那一轴），
    /// 必须等于玩家当前朝向，否则这一下是普攻。
    /// </summary>
    public static bool FacesTarget(Vec2 from, string facing, Vec2 target)
    {
        var dx = target.X - from.X;
        var dy = target.Y - from.Y;
        if (MathF.Abs(dx) >= MathF.Abs(dy)) return facing == (dx >= 0f ? "east" : "west");
        return facing == (dy >= 0f ? "south" : "north");
    }
}
