using System;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 带作用域的演员实例引用（原版 <c>actor-ref.ts</c>）。
///
/// 地图实体编号只在单图唯一，所以 world 必须带地图；敌人实例只在一次战斗/遭遇里唯一，
/// 所以 combat 带地图与遭遇作用域；剧情替身只在一次演出运行里唯一。
/// alias 只是本次演出的绑定名，不属于引用本身。
/// </summary>
public abstract record ActorRef
{
    /// <summary>地图上的一处摆放；全游戏唯一。</summary>
    public sealed record World(string Map, string EntityId) : ActorRef;

    /// <summary>队伍里的一名成员。</summary>
    public sealed record Party(string MemberId) : ActorRef;

    /// <summary>一次战斗/遭遇里的一只敌人。</summary>
    public sealed record Combat(string Map, string? EncounterId, string EnemyKey) : ActorRef;

    /// <summary>一次演出运行里创建的替身。</summary>
    public sealed record Story(string RunId, string InstanceId) : ActorRef;

    /// <summary>实例键（原版 <c>actorRefKey</c>）；字典与比对都用它。</summary>
    public static string Key(ActorRef reference) => reference switch
    {
        World world => $"world|{world.Map}|{world.EntityId}",
        Party party => $"party|{party.MemberId}",
        Combat combat => $"combat|{combat.Map}|{combat.EncounterId ?? string.Empty}|{combat.EnemyKey}",
        Story story => $"story|{story.RunId}|{story.InstanceId}",
        _ => throw new ArgumentOutOfRangeException(nameof(reference)),
    };
}

/// <summary>解析引用时所在的现场（原版 <c>ActorRefContext</c>）。</summary>
public sealed record ActorRefContext(string Map, string? RunId = null, string? EncounterId = null);

/// <summary>
/// 旧场景状态的兼容适配器（原版 <c>actorRefFromState</c>）：
/// 队员优先于敌人、敌人优先于地图摆放，都没有的按剧情替身处理。
/// 新的计划/提交层只持有 <see cref="ActorRef"/>。
/// </summary>
public static class ActorRefs
{
    public static ActorRef FromState(SceneActorSaved actor, ActorRefContext context)
    {
        if (!string.IsNullOrEmpty(actor.MemberId)) return new ActorRef.Party(actor.MemberId);
        if (!string.IsNullOrEmpty(actor.EnemyKey))
            return new ActorRef.Combat(context.Map, context.EncounterId, actor.EnemyKey);
        if (!string.IsNullOrEmpty(actor.WorldEntityId))
            return new ActorRef.World(context.Map, actor.WorldEntityId);
        return new ActorRef.Story(context.RunId ?? "scene", actor.Id);
    }
}
