using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Story;

/// <summary>
/// 舞台快照里的一个演员（原版 <c>SceneActorState</c> 里提交规则用到的部分）。
///
/// <see cref="Id"/> 以 <c>entity:</c> 开头表示这个演员顶替了某个世界实体的旧身份，
/// 后半段就是那个实体的 id——收尾时要把旧 id 撤掉，否则同一张图上会留下两份。
/// </summary>
public sealed record StoryCommitActor(
    string Id,
    string? WorldEntityId,
    float X,
    float Y,
    string Facing,
    bool Visible,
    bool Unpositioned = false,
    bool Removed = false);

/// <summary>舞台点名的演员（原版 <c>StoryStage.cast</c> 的成员）。</summary>
public sealed record StoryCommitCastMember(string? MemberId, string? CharacterId);

/// <summary>
/// 舞台快照（原版 <c>StoryStageSnapshot</c> 里收尾提交要用到的那部分）。
/// 场景快照的其余字段（镜头、帘幕、音轨、随机物件）不参与命令合成。
/// </summary>
public sealed record StoryCommitStage(
    string Map,
    float X,
    float Y,
    string Facing,
    bool RetainPlayerPosition,
    IReadOnlyList<StoryCommitActor> Actors,
    IReadOnlyList<StoryCommitCastMember> Cast);

/// <summary>
/// 收尾产物。<see cref="Commands"/> 是原版的完整命令序列；<see cref="Incremental"/>
/// 只含「收尾阶段才产生」的那些（隐式落位、投影改写、重绑定、副本移除、travel），
/// 供已经边演边执行过节点命令的移植实现使用，避免把给物品、接任务这类命令执行第二遍。
/// <see cref="CompletionFlag"/> 是原版末尾那条剧本级 <c>flag</c>（它不属于世界命令，由任务簿写）。
/// </summary>
public sealed record StoryCommitResult(
    IReadOnlyList<StoryWorldCommand> Commands,
    IReadOnlyList<StoryWorldCommand> Incremental,
    string? CompletionFlag);

/// <summary>
/// 收尾提交规则（原版 <c>src/domain/story-commit.ts</c> 的 <c>storyCommitCommands</c>）。
///
/// 节点命令里已经有一条 <c>place</c> 的对象，演出期间可能被挪动过。收尾要做四件事：
/// <list type="number">
/// <item>把舞台上同图最后一次落位的最终姿态投影回那条 <c>place</c>；</item>
/// <item>演员顶着旧世界实体身份时，先撤掉旧 id 再落新 id；</item>
/// <item>舞台点名的队伍成员，收尾时撤掉同图的地图副本，免得回图看到两份；</item>
/// <item>把演出期产生／移动过的实体作为隐式落位插到最前面，最后补 travel 与事件完成旗标。</item>
/// </list>
/// 这些都不是「演出额外做了什么」，而是原版本来就在收尾阶段补的命令；缺了它们，
/// 剧情结束后的世界会停在演出开始时的位置。
/// </summary>
public static class StoryCommit
{
    /// <summary>
    /// 合成一次收尾提交。参数与原版一一对应：
    /// <paramref name="commands"/> 是节点全部命令（world 命令已在演出前执行过，这里只做投影），
    /// <paramref name="changes"/> 是演出期产生／移动过的世界实体，
    /// <paramref name="runStatus"/> 取 <c>completed</c>／<c>waiting</c>／其它。
    /// </summary>
    public static StoryCommitResult Commands(
        IReadOnlyList<StoryWorldCommand> commands,
        StoryWorldState world,
        IReadOnlyList<StoryEntityState> changes,
        StoryCommitStage? stage,
        string? runStatus,
        string? eventId = null,
        Func<string, bool>? hasPartyMember = null)
    {
        hasPartyMember ??= _ => true;

        // 原版的 `commands` 在 flatMap 回调里读到的仍是未展开的原数组，
        // 所以「后面还有没有同图落位」要在原始顺序上判断。
        var source = commands as IReadOnlyList<StoryWorldCommand> ?? commands.ToList();
        var explicitTravel = source.Any(command => command is TravelCommand);
        var result = new List<StoryWorldCommand>(source.Count + changes.Count + 2);
        // 收尾阶段才出生、需要真正执行的命令；顺序与它们在 result 里的出现顺序一致。
        var incremental = new List<StoryWorldCommand>();

        for (var index = 0; index < source.Count; index++)
        {
            if (source[index] is not PlaceCommand place || stage is null)
            {
                result.Add(source[index]);
                continue;
            }

            var map = place.MapFromStage ? stage.Map : place.Entity.Map ?? string.Empty;
            if (map != stage.Map)
            {
                result.Add(place);
                continue;
            }

            var actor = stage.Actors.FirstOrDefault(candidate => candidate.WorldEntityId == place.Entity.Id);
            var dirty = changes.Any(entity => entity.Id == place.Entity.Id && entity.Map == map);
            var laterPlacement = false;
            for (var later = index + 1; later < source.Count; later++)
            {
                if (source[later] is not PlaceCommand next || next.Entity.Id != place.Entity.Id) continue;
                var laterMap = next.MapFromStage ? stage.Map : next.Entity.Map ?? string.Empty;
                if (laterMap != map) continue;
                laterPlacement = true;
                break;
            }

            // 同图最后一次落位承接演出的最终姿态；生命周期与后续删除、迁移仍由节点命令决定。
            var projected = dirty && actor is not null && !actor.Unpositioned && !actor.Removed && !laterPlacement
                ? place with
                {
                    Entity = place.Entity with
                    {
                        X = actor.X, Y = actor.Y, Facing = actor.Facing, Visible = actor.Visible,
                    },
                }
                : place;

            if (actor?.Id.StartsWith("entity:", StringComparison.Ordinal) != true)
            {
                result.Add(projected);
                if (projected != place) incremental.Add(projected);
                continue;
            }

            var previousId = actor.Id["entity:".Length..];
            if (previousId == place.Entity.Id)
            {
                result.Add(projected);
                if (projected != place) incremental.Add(projected);
                continue;
            }

            // 旧身份已经搬到别的图上了，说明这次不是「同一张图换名」，不要撤。
            var existing = world.Entity(previousId);
            if (existing?.Map is not null && existing.Map != map)
            {
                result.Add(projected);
                if (projected != place) incremental.Add(projected);
                continue;
            }

            result.Add(new ToggleEntityCommand("remove", previousId));
            result.Add(projected);
            incremental.Add(new ToggleEntityCommand("remove", previousId));
            incremental.Add(projected);
        }

        // 舞台同时点名了队伍成员和人物编号，说明这个 NPC 已经由队伍系统接管。
        // 收尾时把同图的地图副本隐藏，否则回到正式地图会看到队伍成员和旧 NPC 两份。
        if (stage is not null)
        {
            foreach (var member in stage.Cast)
            {
                if (string.IsNullOrEmpty(member.MemberId) || string.IsNullOrEmpty(member.CharacterId)) continue;
                if (!hasPartyMember(member.MemberId)) continue;
                var removal = new RemoveCharacterCommand(member.CharacterId, stage.Map, true);
                result.Add(removal);
                incremental.Add(removal);
            }
        }

        var bindings = new List<StoryWorldCommand>();
        foreach (var entity in changes)
        {
            if (string.IsNullOrEmpty(entity.Map) || string.IsNullOrEmpty(entity.Actor) ||
                entity.X is null || entity.Y is null)
                throw new InvalidOperationException("绑定剧情角色缺少地图与位置");

            var existing = world.Entity(entity.Id);
            // 隐式走位只更新仍在本图的实例；复活或迁移由显式命令决定。
            if (existing?.Removed == true) continue;
            if (existing?.Map is not null && existing.Map != entity.Map) continue;

            var persistent = existing?.Map is not null && existing.Actor is not null && existing.MapVisit is null;
            bindings.Add(new PlaceCommand(
                entity with { Authority = entity.Authority ?? PlacementAuthority.Of(entity) },
                VisitScope: !persistent));
        }

        result.InsertRange(0, bindings);

        // `retainPlayerPosition` 只说明这一幕从主角真实站位起步，不意味着整段都没动过他：
        // 演出里出现过 `walk`／`face` 时，最终帧已经和入场位置不同，收尾仍要把这个位置写回。
        var current = world.CurrentLocation;
        var moved = stage is not null &&
                    (current is null || stage.Map != current.Map || stage.X != current.X ||
                     stage.Y != current.Y || stage.Facing != current.Facing);

        if (runStatus is "completed" or "waiting" && stage is not null && !explicitTravel &&
            (!stage.RetainPlayerPosition || moved))
        {
            var travel = new TravelCommand(new StoryLocation
            {
                Map = stage.Map, X = stage.X, Y = stage.Y, Facing = stage.Facing,
            });
            result.Add(travel);
            incremental.Add(travel);
        }

        var completionFlag = eventId is not null && runStatus == "completed" ? eventId : null;

        // 隐式落位在原版里插到最前面；增量序列保持同一相对顺序。
        var ordered = new List<StoryWorldCommand>(bindings.Count + incremental.Count);
        ordered.AddRange(bindings);
        ordered.AddRange(incremental);

        return new StoryCommitResult(result, ordered, completionFlag);
    }
}
