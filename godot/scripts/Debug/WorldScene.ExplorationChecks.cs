using System;
using Godot;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void BeginWeatherCheck()
    {
        _autoSaver.Suspend();
        var original = _displaySettings.Weather;
        try
        {
            var spawn = new Vec2(120, 312);
            _displaySettings.SetWeather(true);
            LoadMap("shadow-camp", spawn, "south");
            var layer = _mapRoot?.GetNodeOrNull<Node2D>("Weather");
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
            ok &= _mapRoot?.GetNodeOrNull<Node>("Weather") is null;
            GD.Print($"[weathercheck] 营地、演出、开关、房间清场 {(ok ? "通过" : "失败")}");
            GetTree().Quit(ok ? 0 : 1);
        }
        finally { _displaySettings.SetWeather(original); }
    }
}
