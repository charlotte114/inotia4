using System;
using System.IO;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>在独立的临时目录里实际点击选槽和覆盖弹窗，避免污染玩家的存档。</summary>
    private async void BeginQuickSaveCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        for (var frame = 0; frame < 120 && _loading is { Visible: true }; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var directory = Directory.CreateTempSubdirectory("inotia-quicksave-");
        var original = _saveSlots;
        try
        {
            _saveSlots = new SaveSlots(new FileSaveStorage(directory.FullName));
            var game = CaptureSaveGame() ?? throw new InvalidOperationException("无法捕获开局");
            _saveSlots.Write(SaveSlotRef.Auto, game);
            var level = game.Summary.Level;
            game.Summary.Level++;
            _saveSlots.Write(0, game);

            static void Check(bool valid, string message)
            {
                if (!valid) throw new InvalidOperationException(message);
            }

            Button[] Buttons() => _systemPanel.GetNode("Canvas/Modal").GetChildren().OfType<Button>().ToArray();
            void ClickButton(Button button)
            {
                var center = button.GetGlobalRect().GetCenter();
                Check(TopmostControlAt(_hudLayer, center) == button, $"无法点击{button.GetParent().Name}/{button.Name}");
                foreach (var pressed in new[] { true, false })
                {
                    using var input = new InputEventMouseButton
                    {
                        Position = center, GlobalPosition = center, ButtonIndex = MouseButton.Left, Pressed = pressed,
                    };
                    GetViewport().PushInput(input, true);
                }
            }
            int? Level(int slot) => (_saveSlots.Peek(slot) as SlotSummaryReading.Ok)?.Summary.Level;
            void ClickRow(int index)
            {
                var center = _systemPanel.CanvasPointToViewport(new Vector2(512f,
                    SaveBoard.ListTop + SaveBoard.RowStep * index + SaveBoard.FrameHeight / 2f));
                if (TopmostControlAt(_systemPanel, center) is not Button row)
                    throw new InvalidOperationException($"没有命中第 {index + 1} 行");
                row.EmitSignal(BaseButton.SignalName.Pressed);
            }

            var start = _map;
            var sanctuary = _loader.LoadMap("old-sanctuary-54cffd62");
            LoadMap(sanctuary.Id, FindStandable(new CollisionGrid(sanctuary), new Vec2(128, 128)), "south");
            Check(CaptureSaveGame() is null && _hudNotice.Visible, "禁存区未拦截手动捕获或没有进图提示");
            _currentSaveSlot = new SaveSlotRef(2);
            QuickSave();
            Check(!_systemPanel.IsOpen && Level(2) is null, "禁存区快捷键仍然写入");
            var ports = new AutoSavePorts(this);
            Check(!ports.Enabled(), "禁存区仍允许自动存档");
            var auto = new AutoSaver(ports, debounceMs: 0);
            auto.Request(AutoSaveReason.MapEntry, 0);
            auto.Update(0);
            auto.FlushForBackground(10);
            Check((_saveSlots.Peek(SaveSlotRef.Auto) as SlotSummaryReading.Ok)?.Summary.MapId == start.Id,
                "禁存区覆盖了上一次自动存档");
            LoadMap(start.Id, StartPosition, "south");
            Check(ports.Enabled(), "离开禁存区后未恢复自动保存");

            QuickSave();
            Check(!_systemPanel.IsOpen && Level(2) == level, "标题页绑定的手动空槽没有直接保存");
            _saveSlots.Erase(2);
            _currentSaveSlot = null;
            var shortcut = _hudLayer.GetNode<Control>("QuickSave").GetChild<Button>(0);
            ClickButton(shortcut);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(_systemPanel.IsOpen && Buttons().Length == 0 && Level(0) == level + 1, "未绑定时未先选槽");
            Check(_menuClose?.Visible == false, "左侧快捷存档选槽时不应显示右上角关闭钮");
            ClickRow(0);
            Check(Buttons().Length == 2 && Level(0) == level + 1, "选择已有存档未先确认");
            Buttons()[1].EmitSignal(BaseButton.SignalName.Pressed);
            Check(_currentSaveSlot is null && Level(0) == level + 1, "取消后仍绑定或写入");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ClickRow(1);
            Check(_currentSaveSlot == new SaveSlotRef(1) && Level(1) == level, "手动选择空槽未保存并绑定");
            Buttons().Single().EmitSignal(BaseButton.SignalName.Pressed);
            ClickButton(_systemPanel.GetNode<Button>("Canvas/Content/SavePage/返回游戏"));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(!_systemPanel.IsOpen, "选槽后无法返回游戏");

            _saveSlots.Write(1, game);
            ClickButton(shortcut);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(_systemPanel.IsOpen && Buttons().Length == 2 && Level(1) == level + 1, "快捷保存未先确认");
            Check(_menuClose?.Visible == false, "快捷保存确认框不应显示右上角关闭钮");
            var modal = _systemPanel.GetNode<Control>("Canvas/Modal");
            var prompt = modal.GetChildren().OfType<Label>().Last(label => label.Text.Length > 0);
            Check(prompt.Text == $"确定覆盖存档槽 2 吗？\n{game.Summary.ClassName}  Lv.{game.Summary.Level}" &&
                  prompt.GetLineCount() == 2, "覆盖提示应分行显示目标槽和原存档的职业等级");
            var band = modal.GetNode<Control>("MessageBand");
            var viewport = GetViewportRect();
            bool FullWidth(Control part) => Math.Abs(part.GetGlobalRect().Position.X - viewport.Position.X) < 1 &&
                                            Math.Abs(part.GetGlobalRect().End.X - viewport.End.X) < 1;
            var edges = band.GetChildren().OfType<TextureRect>().ToArray();
            Check(FullWidth(band) && edges.Length == 2 && edges.All(FullWidth) &&
                  modal.GetNode<Control>("Shield").GetGlobalRect().IsEqualApprox(viewport),
                $"确认框底色、金边或遮罩未铺满视口：{band.GetGlobalRect()} / {viewport}");
            var choices = Buttons();
            var midpoint = (choices[0].GetGlobalRect().GetCenter() + choices[1].GetGlobalRect().GetCenter()) / 2;
            Check(Math.Abs(midpoint.X - viewport.GetCenter().X) < 1, "确认和取消按钮没有居中");
            if (OS.GetCmdlineUserArgs().Contains("--shot"))
            {
                // 等前一次保存成功的提示淡出，再截取本次覆盖确认。
                for (var frame = 0; frame < 180 && _hudNotice.Visible; frame++)
                    await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                _shotCountdown = 4;
                return;
            }
            ClickButton(choices[1]);
            Check(!_systemPanel.IsOpen && Level(1) == level + 1, "取消快捷保存仍写入");
            QuickSave();
            ClickButton(Buttons()[0]);
            Check(!_systemPanel.IsOpen && Level(1) == level && Level(0) == level + 1, "快捷保存覆盖了错误的槽");

            ShowMenuPage(SystemPanel.PageSave);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(_menuClose?.Visible == true && !_systemPanel.HasNode("Canvas/Content/SavePage/返回游戏"),
                "系统菜单的保存游戏页应保留原有关闭钮");
            _systemPanel.Close();

            var error = LoadFromSlot(SaveSlotRef.Auto);
            Check(error is null && _currentSaveSlot is null, error ?? "读自动档后仍沿用手动槽");
            QuickSave();
            Check(_systemPanel.IsOpen && Buttons().Length == 0, "读自动档后没有重新选槽");
            GD.Print("[quicksavecheck] 通过，选槽、取消、确认覆盖和读取自动档后解绑均正常");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.Print($"[quicksavecheck] 失败，{error.Message}");
            QuitGame(1);
        }
        finally
        {
            _saveSlots = original;
            directory.Delete(recursive: true);
        }
    }
}
