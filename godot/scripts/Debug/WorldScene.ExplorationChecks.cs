using System;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginGuideCheck()
    {
        _autoSaver.Suspend();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        RefreshMinimap(1);
        RefreshTutorial();
        if (_tutorial is not { } card || _minimap is not { } minimap)
        {
            GD.PushError("未创建引导或小地图");
            QuitGame(1);
            return;
        }
        var ok = minimap.Visible && card.Step == TutorialHint.Movement &&
                 card.MouseFilter == Control.MouseFilterEnum.Ignore && minimap.MouseFilter == Control.MouseFilterEnum.Ignore;
        var size = GetViewportRect().Size;
        card.Place(new Vector2(size.X * .15f, size.Y * .8f), _actionControls.AttackCenter);
        var x = card.Position.X;
        card.Place(new Vector2(size.X * .75f, size.Y * .8f), _actionControls.AttackCenter);
        ok &= card.Position.X > x;
        card.Dismiss();
        _nearNpc = _npcs.First(npc => npc.Node.Visible && !npc.Spring && npc.ChestKind is null);
        RefreshTutorial();
        ok &= card.Step == TutorialHint.Talk;
        card.Dismiss();
        _hero?.AddExperience(12802);
        RefreshTutorial();
        ok &= card.Step == TutorialHint.LevelUp;
        ShowMenuPage(SystemPanel.PageSystem);
        RefreshTutorial();
        RefreshMinimap(1);
        ok &= card.Step == TutorialHint.Menu && !minimap.Visible;
        var helpButton = _systemPanel.FindChild("OpenHelp", true, false) as Button;
        helpButton?.EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var scroll = _systemPanel.FindChild("HelpScroll", true, false) as ScrollContainer;
        _systemPanel.HelpKey(Key.Pagedown);
        ok &= scroll is { ScrollVertical: > 0 };
        _systemPanel.HelpKey(Key.Home);
        ok &= scroll is { ScrollVertical: 0 };
        HandleBackRequest();
        ok &= _systemPanel.IsOpen && _systemPanel.FindChild("OpenHelp", true, false) is Button;
        _systemPanel.HelpKey(Key.F1);
        ok &= _systemPanel.FindChild("HelpScroll", true, false) is ScrollContainer;
        _systemPanel.Back();
        CloseOpenMenuPage();
        RefreshTutorial();
        ok &= !card.Visible && _session.SeenHints == TutorialHint.All;
        GD.Print($"[guidecheck] 小地图、按键位置、交谈、升级、菜单、帮助翻页和返回、去重 {(ok ? "通过" : "失败")}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginWeatherCheck()
    {
        _autoSaver.Suspend();
        StopAudio();
        var original = _displaySettings.Weather;
        try
        {
            var spawn = new Vec2(120, 312);
            _displaySettings.SetWeather(true);
            LoadMap("shadow-camp", spawn, "south");
            var layer = _mapRoot.GetNodeOrNull<Node2D>("Weather");
            var ok = layer is { Visible: true } && layer.GetChildCount() == 4 &&
                layer.GetChild<Sprite2D>(1).Position == new Vector2(176, 144) &&
                layer.GetChild<Sprite2D>(2).Position.IsEqualApprox(new Vector2(352, 240)) &&
                layer.GetChild<Sprite2D>(3).Position.IsEqualApprox(new Vector2(160, 336));
            _stage.ShowStageMap("shadow-camp", spawn, "south");
            var stage = _stage.GetNodeOrNull<Node2D>("StageMap/Weather");
            ok &= stage is { Visible: true };
            _displaySettings.SetWeather(false);
            ok &= layer is { Visible: false } && stage is { Visible: false };
            _displaySettings.SetWeather(true);
            ok &= layer is { Visible: true } && stage is { Visible: true };
            _stage.Release();
            LoadMap("kiyan-s-room-3b44ed56", new Vec2(120, 152), "south");
            ok &= _mapRoot.GetNodeOrNull<Node>("Weather") is null;
            LoadMap("cardinal-study", new Vec2(200, 200), "south");
            ok &= _mapRoot.GetChildren().OfType<Sprite2D>().Any(s => s.ZIndex == 999 && s.Texture.GetWidth() == 80);
            LoadMap("land-of-exile-4-dffe6d0c", new Vec2(120, 152), "south");
            ok &= _mapRoot.GetChildren().OfType<Sprite2D>().Count(s => s.ZIndex == -999) == 4;
            LoadMap("kiyan-s-room-3b44ed56", new Vec2(120, 152), "south");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"[weathercheck] 书房吊灯、放逐之地底层阴影、营地、演出、开关、房间清场 {(ok ? "通过" : "失败")}");
            QuitGame(ok ? 0 : 1);
        }
        finally { _displaySettings.SetWeather(original); }
    }
}
