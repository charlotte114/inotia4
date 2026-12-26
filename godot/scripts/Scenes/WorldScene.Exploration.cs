using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private TutorialCard? _tutorial;

    private void RefreshTutorial()
    {
        var menu = MenuOpen();
        if (_storyPlaying || _loadingWorld || _defeated || _layoutEditor is { IsOpen: true } ||
            !menu && !CanControl())
        {
            _tutorial?.Dismiss();
            return;
        }
        if (_tutorial is null)
        {
            _tutorial = new TutorialCard { Name = "Tutorial" };
            _hudLayer.AddChild(_tutorial);
        }
        if (_tutorial.Visible && menu != (_tutorial.Step == TutorialHint.Menu)) _tutorial.Dismiss();
        if (!_tutorial.Visible && _session.SeenHints != TutorialHint.All)
        {
            var nearPerson = _nearNpc is { ChestKind: null, Spring: false };
            var hint = _session.TakeTutorialHint(menu, nearPerson);
            if (hint != TutorialHint.None) _tutorial.ShowStep(hint);
        }
        if (_tutorial.Visible) _tutorial.Place(_stick.GlobalPosition, _actionControls.AttackCenter);
    }

    private Minimap? _minimap;
    private Control? _hudText;
    private MapDefinition? _chartedMap;
    private (int Visit, int Quests, int Story) _guideStamp;
    private double _minimapDelay;

    private void RefreshMinimap(double elapsed)
    {
        if (_map is null) return;
        if (_minimap is null)
        {
            _minimap = new Minimap { Name = "Minimap", MouseFilter = Control.MouseFilterEnum.Ignore };
            _hudLayer.AddChild(_minimap);
            _hudText = _hudLayer.GetNode<Control>("HudText");
        }

        var visible = CanControl();
        var size = GetViewportRect().Size;
        var side = Mathf.Clamp(Mathf.Min(size.X * .14f, size.Y * .205f), 64, 150);
        _minimap.Visible = visible;
        if (_hudText is not null) _hudText.OffsetLeft = visible ? side + 18 : 16;
        if (!visible) return;

        _minimap.Position = new Vector2(8, 8);
        _minimap.Size = Vector2.One * side;
        var stamp = (_session.Visit, _journal.Book.Version, _session.StoryWorld.Revision);
        var changed = _chartedMap != _map;
        if (changed) _minimap.Terrain(_map);
        if (changed || _guideStamp != stamp)
        {
            var guide = new MapGuide(_map, ControlPosition, _loader.World, _loader.Links,
                exit => _session.StoryWorld.ExitEnabled(_map.Id, exit));
            foreach (var id in _journal.RunningQuestIds)
                if (_journal.StatusOf(id) == QuestStatus.Ready && _loader.Campaign.FindQuest(id) is { } quest)
                    guide.Track(quest, QuestStatus.Ready, _journal);
            _minimap.Guide(guide);
            _chartedMap = _map;
            _guideStamp = stamp;
            _minimapDelay = 0;
        }

        _minimapDelay -= elapsed;
        if (_minimapDelay > 0) return;
        _minimapDelay = .06;
        _minimap.Refresh(ControlPosition, _mapRoot.GetGlobalTransformWithCanvas());
        foreach (var npc in _npcs)
        {
            if (!npc.Node.Visible || npc.ChestKind is not null || npc.Spring) continue;
            var quest = _journal.SlotFor(npc.ActorId, npc.CharacterId);
            _minimap.MarkPerson(npc.Node.Position, quest is null ? null : _journal.StatusOf(quest.Id));
        }
    }
}
