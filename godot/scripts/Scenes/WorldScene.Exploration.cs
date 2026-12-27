using Inotia4.Domain;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private TutorialCard? _tutorial;

    private void RefreshTutorial()
    {
        var menu = MenuOpen();
        if (_storyPlaying || _loadingWorld || _defeated || _layoutEditor is { IsOpen: true } ||
            _worldMapPanel is { IsOpen: true } || _craftPanel is { IsOpen: true } ||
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
}
