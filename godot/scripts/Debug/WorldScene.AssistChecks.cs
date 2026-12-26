using System;
using System.IO;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginAssistCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        var directory = Directory.CreateTempSubdirectory("inotia-assist-");
        try
        {
            static void Check(bool ok, string reason)
            {
                if (!ok) throw new InvalidOperationException(reason);
            }

            AssistSettings Load() => new(
                key => File.Exists(Path.Combine(directory.FullName, key))
                    ? File.ReadAllText(Path.Combine(directory.FullName, key)) : null,
                (key, text) => File.WriteAllText(Path.Combine(directory.FullName, key), text));
            _assists = Load();
            ShowMenuPage(SystemPanel.PageSettings);
            _systemPanel.DebugScrollSettings(540);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            void Click(float y)
            {
                var scroll = _systemPanel.GetNode<ScrollContainer>("Canvas/Content/Settings");
                var row = y + 33f - scroll.ScrollVertical;
                Check(row >= 0 && row < scroll.Size.Y, "辅助设置按钮不在可视区");
                var point = _systemPanel.ContentPointToViewport(new Vector2(595f, row));
                if (TopmostControlAt(_systemPanel, point) is not Button button)
                    throw new InvalidOperationException("辅助设置按钮无法点击");
                button.EmitSignal(BaseButton.SignalName.Pressed);
            }

            var point = ControlPosition;
            var offset = new Vec2(24, 0);
            foreach (var direction in new[] { offset, new Vec2(-24, 0), new Vec2(0, 24), new Vec2(0, -24) })
                if (Pathfinding.CanTraverse(point, point + direction, _grid.CanStand))
                {
                    offset = direction;
                    break;
                }
            var before = _session.Money;
            _session.GroundLoot.Add(_map.Id, point.X + offset.X, point.Y + offset.Y, [new Drops.DropReward.MoneyDrop(3)]);
            CollectGroundLoot();
            Check(_session.Money == before, "关闭时远处金币仍被收取");
            Click(890);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(Load().PickupMinRarity == 0, "开启后没有保存设置");
            Click(890);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(Load().PickupMinRarity == 1, "再次点击没有切换装备品质");
            Check(_session.Money == before, "打开菜单时仍在拾取");
            _systemPanel.Close();
            CollectGroundLoot();
            Check(_session.Money == before + 3, "开启后附近金币未入账");
            GD.Print("[assistcheck] 通过，自动拾取、设置按钮与持久化正常");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.Print($"[assistcheck] 失败，{error}");
            QuitGame(1);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
