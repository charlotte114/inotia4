using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.World;

public sealed record ChestEnemySpawn(string Id, string EnemyId, float X, float Y, bool Respawn = false);

public sealed record ChestVisitsState(
    string? Map,
    int Visit,
    IReadOnlyList<string> Opened,
    IReadOnlyList<string> Consumed,
    IReadOnlyList<ChestEnemySpawn> Enemies);

public sealed class ChestVisits
{
    private string? _map;
    private int _visit;
    private readonly HashSet<string> _opened = new();

    /// <summary>剧情摆放的一次性宝箱：开启后跨地图访问保持已消耗，不能反复领取。</summary>
    private readonly HashSet<string> _consumed = new();

    private readonly List<ChestEnemySpawn> _enemies = [];

    public int Revision { get; private set; }

    public string? MapId => _map;

    public IReadOnlyList<ChestEnemySpawn> Spawns => _enemies;

    public int Visit => _visit;

    public IReadOnlyCollection<string> Opened => _opened;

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

    public bool IsOpened(string map, string entity, bool oneTime = false) =>
        oneTime ? _consumed.Contains(PersistentKey(map, entity)) : _map == map && _opened.Contains(entity);

    public void SpawnEnemy(string map, string key, string enemyId, Vec2 position)
    {
        Revision++;
        _enemies.Add(new ChestEnemySpawn($"spring:{_visit}:{map}:{key}", enemyId, position.X, position.Y));
    }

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

    public const int OpenMs = 600;
}

/// <summary>
/// 宝箱的出现判定：每次进图重掷一次。
///
/// 普通宝箱掷 1..99，不超过 29 才出现（约 29%）；优质宝箱先过同一道关，再过一道
/// 「1..99 达到 60」的关——过了才是优质宝箱，没过就降级成普通宝箱，所以优质宝箱
/// 实际约 11.6%。这一次没出现就返回 <c>null</c>。
/// </summary>
public static class ChestPlacement
{
    private const int PlacementDice = 99;

    /// <summary>黑店只在允许存档的地图出现。古老武器先掷一次，再从本图候选点选一个。</summary>
    public static IEnumerable<MapEntity> RollSites(IEnumerable<MapEntity> sites, bool noSave, Func<double> random)
    {
        var swords = new List<MapEntity>();
        foreach (var site in sites)
        {
            if (site.CharacterId == "npc-39") swords.Add(site);
            else if (!(noSave && site.CharacterId == "npc-6") && RollPlacement(site, random) is { } placed)
                yield return placed;
        }

        if (swords.Count == 0 || RollPlacement(swords[0], random) is null) yield break;
        yield return swords[swords.Count == 1 ? 0 : (int)(random() * swords.Count)];
    }

    public static MapEntity? RollPlacement(MapEntity entity, Func<double> random)
    {
        int Dice() => (int)Math.Floor(random() * PlacementDice) + 1;

        if (entity.Appear is { } appear && Dice() > appear.AtMost) return null;
        if (entity.Downgrade is { } downgrade && Dice() < downgrade.AtLeast)
            return entity.WithActor(downgrade.Actor);
        return entity;
    }
}

public static class ChestReach
{
    private const float FootBoxSize = 16f;
    private const float FootHalf = FootBoxSize / 2f;

    /// <summary>人形 NPC 最高 24 像素（商人、旅店老板、融合器都是 16×24），超过就算大体积物件。</summary>
    private const float HumanoidHeight = 24f;

    /// <summary>脚底方框贴着物件碰撞盒时允许的最大空隙：8 像素（一个距离单位）。</summary>
    private const float ContactGap = 8f;

    /// <summary><c>UTIL_GetRectDistance</c> 把两轴间隙之和右移 3 位，所以距离单位是 8 像素。</summary>
    private const float RectDistanceUnit = 8f;

    /// <summary><c>GAMESTATE_PressKeyPlay</c> 要求 <c>CHAR_GetDistance</c> 不超过 6。</summary>
    private const float RectDistanceLimit = 6f;

    public const float NearObjectDistance = 24f;

    /// <summary>近距离交互：两个脚底坐标的曼哈顿距离在 24 像素以内（<c>PLAYER_DoCheckNearNPC</c> 的判定）。</summary>
    public static bool NearInteractable(Vec2 from, Vec2 target) =>
        MathF.Abs(from.X - target.X) + MathF.Abs(from.Y - target.Y) <= NearObjectDistance;

    /// <summary>
    /// 剧情「靠近某人」触发器沿用 6 个距离单位（48 像素）的矩形间隙档。
    /// 玩家主动交互不走这一档，见带碰撞盒的重载。
    /// </summary>
    public static bool NearInteractive(Vec2 from, Vec2 target, bool blocking) =>
        NearInteractable(from, target) || (blocking && CanReach(from, target));

    /// <summary>
    /// 实际交互范围：人形 NPC／宝箱／泉水只认 24 像素曼哈顿距离；
    /// 路障、栅栏、大门这类碰撞盒比人形大的物件，还允许脚底 16×16 方框贴着碰撞盒
    /// （空隙不超过 8 像素）。旧口径对所有带碰撞盒的角色都套 48 像素兜底，
    /// 普通 NPC 在四格外按攻击键也会变成交谈，所以这里按碰撞盒大小分档。
    /// </summary>
    public static bool NearInteractive(Vec2 from, Vec2 target, CollisionBox? body) =>
        NearInteractable(from, target) ||
        (body is not null && IsBulky(body) && TouchesBody(from, target, body));

    private static bool IsBulky(CollisionBox body) =>
        body.Width > FootBoxSize || body.Height > HumanoidHeight;

    /// <summary>
    /// 玩家脚底 16×16 方框与目标碰撞盒的两轴间隙之和不超过 8 像素。
    /// 碰撞盒坐标是相对目标脚底锚点的矩形（如路障是 x=-24..24、y=-24..8）。
    /// </summary>
    private static bool TouchesBody(Vec2 from, Vec2 target, CollisionBox body)
    {
        var left = target.X + body.X;
        var right = left + body.Width;
        var top = target.Y + body.Y;
        var bottom = top + body.Height;

        var playerLeft = from.X - FootHalf;
        var playerRight = from.X + FootHalf;
        var playerTop = from.Y - FootHalf;
        var playerBottom = from.Y + FootHalf;

        var gapX = MathF.Max(0f, MathF.Max(left - playerRight, playerLeft - right));
        var gapY = MathF.Max(0f, MathF.Max(top - playerBottom, playerTop - bottom));
        return gapX + gapY <= ContactGap;
    }

    /// <summary>
    /// 够不够得着：<c>CHAR_GetDistance</c> 走 <c>UTIL_GetRectDistance</c>，
    /// 两个 16×16 脚底矩形的两轴间隙之和 ÷ 8，要求不超过 6。
    /// </summary>
    public static bool CanReach(Vec2 from, Vec2 target)
    {
        var gapX = MathF.Max(0f, MathF.Abs(from.X - target.X) - FootBoxSize);
        var gapY = MathF.Max(0f, MathF.Abs(from.Y - target.Y) - FootBoxSize);
        return (gapX + gapY) / RectDistanceUnit <= RectDistanceLimit;
    }

    /// <summary>
    /// 按交互键还要求玩家正面朝着目标：<c>CHAR_GetDirectionForCharacter</c> 给出目标所在的
    /// 方向码（取间隙较大的那一轴），必须等于玩家当前朝向，否则这一下是普攻。
    /// </summary>
    public static bool FacesTarget(Vec2 from, string facing, Vec2 target)
    {
        var dx = target.X - from.X;
        var dy = target.Y - from.Y;
        if (MathF.Abs(dx) >= MathF.Abs(dy)) return facing == (dx >= 0f ? "east" : "west");
        return facing == (dy >= 0f ? "south" : "north");
    }
}
