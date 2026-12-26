using System;
using System.IO;
using System.Linq;
using Godot;
using Inotia4.Domain;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>在独立的临时目录里实际点击选槽和覆盖弹窗，避免污染玩家的存档。</summary>
    private async void BeginQuickSaveCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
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
            int? Level(int slot) => (_saveSlots.Peek(slot) as SlotSummaryReading.Ok)?.Summary.Level;
            void ClickRow(int index)
            {
                var center = _systemPanel.CanvasPointToViewport(new Vector2(512f,
                    SaveBoard.ListTop + SaveBoard.RowStep * index + SaveBoard.FrameHeight / 2f));
                if (TopmostControlAt(_systemPanel, center) is not Button row)
                    throw new InvalidOperationException($"没有命中第 {index + 1} 行");
                row.EmitSignal(BaseButton.SignalName.Pressed);
            }

            _currentSaveSlot = new SaveSlotRef(2);
            QuickSave();
            Check(!_systemPanel.IsOpen && Level(2) == level, "标题页绑定的手动空槽没有直接保存");
            _saveSlots.Erase(2);
            _currentSaveSlot = null;
            QuickSave();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(_systemPanel.IsOpen && Buttons().Length == 0 && Level(0) == level + 1, "未绑定时未先选槽");
            ClickRow(0);
            Check(Buttons().Length == 2 && Level(0) == level + 1, "选择已有存档未先确认");
            Buttons()[1].EmitSignal(BaseButton.SignalName.Pressed);
            Check(_currentSaveSlot is null && Level(0) == level + 1, "取消后仍绑定或写入");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ClickRow(1);
            Check(_currentSaveSlot == new SaveSlotRef(1) && Level(1) == level, "手动选择空槽未保存并绑定");
            _systemPanel.Close();

            _saveSlots.Write(1, game);
            QuickSave();
            Check(_systemPanel.IsOpen && Buttons().Length == 2 && Level(1) == level + 1, "快捷保存未先确认");
            Buttons()[1].EmitSignal(BaseButton.SignalName.Pressed);
            Check(!_systemPanel.IsOpen && Level(1) == level + 1, "取消快捷保存仍写入");
            QuickSave();
            Buttons()[0].EmitSignal(BaseButton.SignalName.Pressed);
            Check(!_systemPanel.IsOpen && Level(1) == level && Level(0) == level + 1, "快捷保存覆盖了错误的槽");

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
