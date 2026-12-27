using System.Linq;
using Godot;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    public void ApplyStoryCommand(StoryWorldCommand command)
    {
        _session.StoryWorld.Apply(command);

        switch (command)
        {
            case PlaceCommand place:
                PlaceStoryActor(place);
                break;

            case RemoveCharacterCommand remove:
                RemoveStoryActor(remove.CharacterId, remove.All);
                break;

            case ActorVisibilityCommand visibility:
                SetStoryActorVisibility(visibility.Actor, visibility.CharacterId, visibility.Visible);
                break;

            case TravelCommand travel:
                TravelWorld(travel.Destination.Map, travel.Destination.X, travel.Destination.Y,
                    travel.Destination.Facing);
                break;

            case ToggleEntityCommand toggle:
                ToggleStoryEntity(toggle);
                break;

        }
    }

    private void PlaceStoryActor(PlaceCommand command)
    {
        var entity = command.Entity;
        var appearance = _session.StoryWorld.ActorAppearance(entity.Actor!);
        if (!_loader.World.Actors.TryGetValue(appearance, out var definition))
        {
            GD.PushWarning($"[world] place 找不到角色 {appearance}（{entity.Id}）");
            return;
        }

        _stage.PlaceFromWorld(new WorldPlace(
            entity.Id, entity.Map!, entity.Actor!, entity.CharacterId,
            entity.X ?? 0f, entity.Y ?? 0f, entity.Facing, entity.Visible != false,
            command.VisitScope ? "visit" : null));

        if (!_stage.Active && entity.Map == _map.Id)
        {
            var target = new Vec2(entity.X ?? 0f, entity.Y ?? 0f);
            ActorNode node;

            var existing = _npcs.FirstOrDefault(npc => npc.EntityId == entity.Id);
            if (existing is not null)
            {
                node = existing.Node;
                node.TeleportTo(new Vector2(target.X, target.Y));
                if (entity.Facing is { Length: > 0 } facing) node.SetFacing(facing);
                node.Visible = entity.Visible != false;
            }
            else
            {
                // 正式登记副本要顶掉同一个人物的静态副本，否则同图会站两个同名 NPC
                // （原版投影里的 located 集合做的就是这件事）。
                if (PlacementAuthority.Of(entity) == PlacementAuthority.Registered &&
                    !string.IsNullOrEmpty(entity.CharacterId))
                {
                    var duplicate = _npcs.FirstOrDefault(npc =>
                        npc.CharacterId == entity.CharacterId &&
                        PlacementAuthority.Of(npc.EntityId, null) != PlacementAuthority.Registered);
                    if (duplicate is not null)
                    {
                        _npcs.Remove(duplicate);
                        ForgetMapActor(duplicate);
                        duplicate.Node.QueueFree();
                    }
                }

                var actor = new ActorNode { Name = entity.Id };
                _entities.AddChild(actor);
                actor.Setup(definition, _mapLease!, entity.Facing ?? "south");
                actor.TeleportTo(new Vector2(target.X, target.Y));
                _npcs.Add(new MapNpc(actor, entity.Id, entity.Actor!, entity.CharacterId, definition,
                    _session.StoryWorld.IsPlaced(entity.Id), Hint: entity.Hint));
                node = actor;
            }

            EvictPlayerFrom(target, definition.Collision, definition.Id);

            var settled = SettleLanding(NavigationShape.Of(definition.Collision), target,
                new NavigationIgnore(node, Party: false));
            if (settled.X != target.X || settled.Y != target.Y)
            {
                node.TeleportTo(new Vector2(settled.X, settled.Y));
                EvictPlayerFrom(settled, definition.Collision, definition.Id);
            }
        }

        GD.Print($"[world] place {entity.Id}（{definition.Name}）→ {entity.Map} ({entity.X:F0}, {entity.Y:F0})");
    }

    public void RemoveStoryActor(string? characterId, bool all = true)
    {
        if (characterId is null) return;

        _stage.RemoveByCharacterId(characterId);

        foreach (var npc in _npcs.Where(candidate => candidate.CharacterId == characterId).ToArray())
        {
            _npcs.Remove(npc);
            ForgetMapActor(npc);
            npc.Node.QueueFree();
            if (!all) break;
        }
    }

    public void SetStoryActorVisibility(string actor, string? characterId, bool visible)
    {
        _stage.SetVisibilityByActor(actor, characterId, visible);

        foreach (var npc in _npcs)
        {
            if (npc.ActorId != actor) continue;
            if (characterId is not null && npc.CharacterId != characterId) continue;
            npc.Node.Visible = visible;
            npc.Node.Modulate = new Color(1f, 1f, 1f, visible ? 1f : 0f);
        }
    }

    private void ToggleStoryEntity(ToggleEntityCommand toggle)
    {
        var npc = _npcs.FirstOrDefault(candidate => candidate.EntityId == toggle.Id);
        if (npc is null) return;

        if (toggle.Kind == "remove")
        {
            _npcs.Remove(npc);
            ForgetMapActor(npc);
            npc.Node.QueueFree();
            return;
        }

        npc.Node.Visible = toggle.Kind == "show";
    }

    private void ForgetMapActor(MapNpc npc)
    {
        if (ReferenceEquals(_nearNpc, npc)) _nearNpc = null;
        _mapActors.RemoveAll(record => ReferenceEquals(record.Node, npc.Node));
    }

    /// <summary>剧本 travel：舞台开着就切舞台幕布；否则切正式世界。</summary>
    public void ShowStageForTravel(string mapId, float x, float y, string facing)
    {
        _stage.ShowStageMap(mapId, new Vec2(x, y), facing);
        HideWorld();
        UpdateCameraLimits();
    }

    public void TravelWorld(string mapId, float x, float y, string facing)
    {
        if (_loadingWorld) return;
        if (_stage.Active)
        {
            ShowStageForTravel(mapId, x, y, facing);
            return;
        }

        var target = _loader.LoadMap(mapId);
        var spawn = FindStandable(new CollisionGrid(target), new Vec2(x, y));
        LoadMapWithTransition(mapId, spawn, facing);
        TeleportPlayer(new Vec2(x, y), facing);
    }
}
