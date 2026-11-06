namespace InotiaStory.Domain.Combat;

/// <summary>
/// 读档时的战斗快照校验与静止化（原版 <c>src/domain/combat-snapshot.ts</c> 的 <c>prepareCombatRestore</c>）。
///
/// 原版在读档铺回世界之前做两件事，缺一件都会出问题：
/// <list type="number">
/// <item>校验结构。脏档、内容改版后的旧档、手改过的存档都会在这里被拒，
/// 而不是等到深处某个下标越界、或者 AI 追一个不存在的目标时再崩。</item>
/// <item>把所有战斗单位静止化。快照里的路径、目标、攻击阶段属于存档那一刻；
/// 照着铺回去，读档瞬间怪就会带着旧路径跑起来，玩家还没看清画面就已经被围。</item>
/// </list>
///
/// 与 Godot 形态的对应：原版校验 <c>roster.enemies</c>（名册，含召唤物），
/// Godot 的召唤物只存在世界快照里，所以校验对象是 <c>state.Enemies</c>。
/// 原版的 <c>summonGroups</c> 分组在 Godot 侧是从 <c>summonedBy</c> 现推的，没有单独一份要对。
/// </summary>
public static class CombatSnapshotValidation
{
    private static readonly string[] Facings = ["north", "south", "east", "west"];

    /// <summary>
    /// 校验世界快照里的战斗部分；不通过就抛 <see cref="InvalidOperationException"/>。
    /// 调用方负责把它变成「读档失败」的提示——宁可拒绝读档，也别把半份脏状态铺进世界。
    /// </summary>
    /// <param name="state">刚反序列化出来的世界快照。</param>
    /// <param name="enemyIds">内容目录里的敌人 id（原版 <c>catalog.enemies</c>）。</param>
    /// <param name="partyIds">当前上阵的成员 id（原版 <c>party.activeIds</c>）。</param>
    /// <param name="playerId">主角的战斗身份。</param>
    public static void Validate(WorldSnapshotState state, IReadOnlySet<string> enemyIds,
        IReadOnlyCollection<string> partyIds, string playerId = "player")
    {
        // 反序列化时 JSON 里的 null 会盖掉字段默认值，这里要自己兜住。
        if (state.Party is null) throw new InvalidOperationException("战斗快照结构无效：party 不是数组");
        if (state.Enemies is null) throw new InvalidOperationException("战斗快照结构无效：enemies 不是数组");

        var members = new HashSet<string>(partyIds) { playerId };
        var actors = new HashSet<string>();

        foreach (var saved in state.Party)
        {
            if (saved is null) throw new InvalidOperationException("战斗队员快照无效：空条目");
            if (!members.Contains(saved.Id))
                throw new InvalidOperationException($"战斗队员快照无效：{saved.Id} 不在上阵名单里");
            if (!actors.Add(saved.Id))
                throw new InvalidOperationException($"战斗队员快照无效：{saved.Id} 重复");
            if (Array.IndexOf(Facings, saved.Facing) < 0)
                throw new InvalidOperationException($"战斗队员快照无效：{saved.Id} 的朝向是 {saved.Facing}");
            if (!double.IsFinite(saved.X) || !double.IsFinite(saved.Y))
                throw new InvalidOperationException($"战斗队员快照无效：{saved.Id} 的坐标不是有限数");
        }

        foreach (var saved in state.Enemies)
        {
            if (saved is null) throw new InvalidOperationException("战斗敌人快照无效：空条目");
            if (string.IsNullOrEmpty(saved.Id))
                throw new InvalidOperationException("战斗敌人快照无效：缺少场上键");
            if (!actors.Add(saved.Id))
                throw new InvalidOperationException($"战斗敌人快照无效：{saved.Id} 重复");
            if (saved.EnemyId is not { Length: > 0 } enemyId || !enemyIds.Contains(enemyId))
                throw new InvalidOperationException($"战斗敌人快照无效：{saved.Id} 的种类 {saved.EnemyId} 不在内容里");
            if (saved.X is { } x && !double.IsFinite(x) || saved.Y is { } y && !double.IsFinite(y))
                throw new InvalidOperationException($"战斗敌人快照无效：{saved.Id} 的坐标不是有限数");
            // 敌人的魔力账还没接（见报告 P2 第 16 条），快照里只有生命，就只校这一项。
            if (saved.Health is < 0)
                throw new InvalidOperationException($"战斗敌人快照无效：{saved.Id} 的生命为负");
            if (saved.SummonRemainingMs is < 0)
                throw new InvalidOperationException($"召唤状态数值无效：{saved.Id} 的剩余寿命为负");
        }

        ValidateSummonOwners(state.Enemies, members);
    }

    /// <summary>
    /// 召唤主人引用：必须指向场上的另一条记录或一名上阵成员，且沿主人链走下去不能绕回自己。
    /// 原版逐条走一遍 <c>summonedBy</c> 判环，理由相同——环会让「撤掉主人的召唤物」死循环。
    /// </summary>
    private static void ValidateSummonOwners(IReadOnlyList<WorldEnemySaved> enemies, HashSet<string> members)
    {
        var byId = new Dictionary<string, WorldEnemySaved>();
        foreach (var saved in enemies) byId[saved.Id] = saved;

        foreach (var saved in enemies)
        {
            if (saved.SummonedBy is not { Length: > 0 } owner) continue;
            if (owner == saved.Id)
                throw new InvalidOperationException($"召唤主人引用无效：{saved.Id} 的主人指向自己");
            if (!members.Contains(owner) && !byId.ContainsKey(owner))
                throw new InvalidOperationException($"召唤主人引用无效：{saved.Id} 的主人 {owner} 不在场上");

            var visited = new HashSet<string> { saved.Id };
            var cursor = owner;
            while (cursor.Length > 0)
            {
                if (!visited.Add(cursor))
                    throw new InvalidOperationException($"召唤主人关系包含循环：{saved.Id} → {cursor}");
                cursor = byId.TryGetValue(cursor, out var next) && next.SummonedBy is { Length: > 0 } up
                    ? up
                    : string.Empty;
            }
        }
    }

    /// <summary>
    /// 静止化（原版 <c>prepareCombatRestore</c> 的改写部分）：把「正在追、正在打」的现场
    /// 全部压回待机，只留跨读档有意义的记忆。幂等，读档与检查点回退都可以过一遍。
    /// </summary>
    public static void Stationaryize(WorldSnapshotState state)
    {
        foreach (var saved in state.Party)
        {
            if (saved?.Ai is not { } ai) continue;
            // 原版：`saved.ai.path=[];destination=undefined;destinationTarget=undefined;accumulator=0`。
            // 这几项都是可变属性，就地清掉即可。
            ai.Path.Clear();
            ai.Destination = null;
            ai.DestinationTarget = null;
            ai.Accumulator = 0;
        }

        foreach (var saved in state.Enemies)
        {
            if (saved is null) continue;
            if (saved.EnemyAi is not null) saved.EnemyAi = saved.EnemyAi.Stationary();
            if (saved.SummonAi is not null) saved.SummonAi = FriendlySummonAi.StationaryState(saved.SummonAi);
        }
    }
}
