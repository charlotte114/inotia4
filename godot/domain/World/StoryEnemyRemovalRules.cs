namespace InotiaStory.Domain.World;

/// <summary>
/// 剧情移除敌人的选人规则（对照 <c>src/domain/world-enemies.ts</c> 的
/// <c>applyStoryEnemyRemovals</c> 里「选哪些」那一段）。
///
/// 场景负责真的摘节点、清仇恨与广播；这里只回答「这批命令要移除哪几个场上键」，
/// 好让这条规则能被对拍钉住——它错一位，剧情就可能多杀或少杀怪。
/// </summary>
public static class StoryEnemyRemovalRules
{
    /// <summary>一条移除命令（原版 <c>storyWorld.pendingEnemyRemovals</c> 的条目）。</summary>
    public readonly record struct Command(string? Map, string EnemyId, bool All);

    /// <summary>场上的一只怪（只取规则用得到的两个字段）。</summary>
    public readonly record struct Placed(string Key, string EnemyId);

    /// <summary>
    /// 按命令顺序挑出要移除的场上键。三条口径：
    /// <list type="number">
    /// <item>命令指定了地图就只在那张图上生效；</item>
    /// <item>同一种怪里，<c>all</c> 为真时全取，否则只取第一只；</item>
    /// <item>前面命令已经移除过的不再重复计数（原版 <c>removed</c> 集合）。</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<string> Select(string map, IReadOnlyList<Command> commands,
        IReadOnlyList<Placed> enemies)
    {
        var removed = new HashSet<string>();
        var picked = new List<string>();

        foreach (var command in commands)
        {
            if (command.Map is { Length: > 0 } target && target != map) continue;

            var matches = enemies
                .Where(enemy => !removed.Contains(enemy.Key) && enemy.EnemyId == command.EnemyId)
                .ToList();

            foreach (var enemy in command.All ? matches : matches.Take(1).ToList())
            {
                picked.Add(enemy.Key);
                removed.Add(enemy.Key);
            }
        }

        return picked;
    }
}
