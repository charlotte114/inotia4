using System;
using System.Collections.Generic;
using System.Linq;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 场景演员的唯一实例键与查重（原版 <c>actor-census.ts</c>）。
///
/// <c>characterId</c> 是人物编号，不是实例编号：同一张图上可以有多盏火把、几块同样的
/// 路障或多名同外观士兵。真正判断「这是不是同一个人」要用这份来源键：
/// 地图摆放（<c>world:</c>）→ 队员（<c>member:</c>）→ 敌人（<c>enemy:</c>）→ 剧情替身（<c>story:</c>）。
/// </summary>
public static class ActorCensus
{
    /// <summary>一个演员的实例键；来源字段优先级与原版一致。</summary>
    public static string InstanceKey(SceneActorSaved actor)
    {
        if (!string.IsNullOrEmpty(actor.WorldEntityId)) return $"world:{actor.WorldEntityId}";
        if (!string.IsNullOrEmpty(actor.MemberId)) return $"member:{actor.MemberId}";
        if (!string.IsNullOrEmpty(actor.EnemyKey)) return $"enemy:{actor.EnemyKey}";
        return $"story:{actor.Id}";
    }

    /// <summary>
    /// 同一实例键出现两个可见演员，就是舞台上多画了一份；
    /// 隐藏的那份不算画面重复（原版 <c>duplicateVisibleActors</c>）。
    /// </summary>
    public static Dictionary<string, List<SceneActorSaved>> DuplicateVisibleActors(
        IReadOnlyList<SceneActorSaved> actors)
    {
        var groups = new Dictionary<string, List<SceneActorSaved>>();
        foreach (var actor in actors)
        {
            if (!actor.Visible || actor.Removed == true || actor.StageHidden == true) continue;
            var key = InstanceKey(actor);
            if (!groups.TryGetValue(key, out var same)) groups[key] = same = [];
            same.Add(actor);
        }

        foreach (var key in groups.Where(pair => pair.Value.Count < 2).Select(pair => pair.Key).ToList())
            groups.Remove(key);
        return groups;
    }

    /// <summary>
    /// 在解析舞台、检查点和恢复快照的边界上执行，防止重复演员静默进入画面
    /// （原版 <c>assertUniqueActorInstances</c>；<paramref name="context"/> 是出错时
    /// 指明边界的前缀，如「剧情场景快照」「剧情舞台」）。
    /// </summary>
    public static void AssertUnique(IReadOnlyList<SceneActorSaved> actors, string context)
    {
        var duplicates = DuplicateVisibleActors(actors);
        if (duplicates.Count == 0) return;
        var detail = string.Join("；", duplicates.Select(pair =>
            $"{pair.Key} → {string.Join(", ", pair.Value.Select(actor => actor.Id))}"));
        throw new InvalidOperationException($"{context}演员实例重复：{detail}");
    }
}
