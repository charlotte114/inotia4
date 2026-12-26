using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Inotia4.Domain;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>点击存档页与确认框，向文件选择器发送选择结果。存档槽、备份和外部文件均使用临时目录。</summary>
    private async void BeginSaveTransferCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var directory = Directory.CreateTempSubdirectory("inotia-transfer-");
        var original = _saveSlots;
        var backupDirectory = _systemPanel.BackupDirectory;
        try
        {
            static void Check(bool valid, string problem)
            {
                if (!valid) throw new InvalidOperationException(problem);
            }

            void Click(string text) => _systemPanel.GetNode<Button>("Canvas/Content/SavePage/" + text)
                .EmitSignal(BaseButton.SignalName.Pressed);
            void Row(float top)
            {
                var center = _systemPanel.CanvasPointToViewport(new Vector2(512f, top + SaveBoard.FrameHeight / 2f));
                if (TopmostControlAt(_systemPanel, center) is not Button row)
                    throw new InvalidOperationException("未命中存档行");
                row.EmitSignal(BaseButton.SignalName.Pressed);
            }
            var modal = _systemPanel.GetNode("Canvas/Modal");
            Button[] Choices() => modal.GetChildren().OfType<Button>().ToArray();
            void Notice(string text)
            {
                var actual = modal.GetChildren().OfType<Label>().LastOrDefault()?.Text;
                Check(actual?.Contains(text) == true, $"期望提示「{text}」，实际「{actual}」");
                Choices().Single().EmitSignal(BaseButton.SignalName.Pressed);
            }
            FileDialog Picker() => _systemPanel.GetChildren().OfType<FileDialog>().Single(p => !p.IsQueuedForDeletion());
            void Select(string path) => Picker().EmitSignal(FileDialog.SignalName.FileSelected, path);

            _saveSlots = new SaveSlots(new FileSaveStorage(Path.Combine(directory.FullName, "slots")));
            _currentSaveSlot = 3;
            _systemPanel.BackupDirectory = Path.Combine(directory.FullName, "backups");
            var game = CaptureSaveGame() ?? throw new InvalidOperationException("无法捕获开局");
            game.Summary.Name = "测试";
            _saveSlots.Write(SaveSlotRef.Auto, game);
            _saveSlots.Write(3, game);
            var raw = JsonSerializer.Serialize(game, SaveGameStore.JsonOptions);
            ToggleSystem(SystemPanel.PageLoad);
            // 第一次打开菜单会记录已经看过的新手提示。等开页完成后再取完整基线，
            // 导入期间包括提示状态在内的所有字段都不应变化。
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var before = JsonSerializer.Serialize(_session.CaptureState(), SaveGameStore.JsonOptions);
            var path = Path.Combine(directory.FullName, "我的进度.json");

            Click("导出存档");
            Row(SaveBoard.AutoTop);
            Select(path);
            Notice("已导出");
            Check(File.ReadAllText(path) == raw, "导出内容发生变化");
            Click("导出存档");
            Row(SaveBoard.AutoTop);
            Select(path);
            Notice("已存在");
            Click("导入存档");
            Picker().EmitSignal(AcceptDialog.SignalName.Canceled);
            Check(_saveSlots.CanSaveWithoutConfirmation(0), "取消文件选择仍写入");

            Click("本机备份");
            Row(SaveBoard.AutoTop);
            Notice("已在本机备份");
            var backup = Directory.GetFiles(_systemPanel.BackupDirectory).Single();
            Check(File.ReadAllText(backup) == raw, "本机备份内容发生变化");
            Click("恢复备份");
            Check(Path.GetFullPath(Picker().CurrentDir) == _systemPanel.BackupDirectory,
                $"备份列表目录错误 {Picker().CurrentDir}");
            Select(backup);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Row(SaveBoard.ListTop + SaveBoard.RowStep);
            Check(Choices().Length == 2 && _saveSlots.CanSaveWithoutConfirmation(0), "导入前未确认");
            Choices()[1].EmitSignal(BaseButton.SignalName.Pressed);
            Check(_saveSlots.CanSaveWithoutConfirmation(0), "取消导入仍写入");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Row(SaveBoard.ListTop + SaveBoard.RowStep);
            Choices()[0].EmitSignal(BaseButton.SignalName.Pressed);
            Notice("已导入存档槽 1");
            Check(_saveSlots.Export(0, ValidateTransfer).Json == raw, "恢复备份不完整");

            _saveSlots.Erase(0);
            Click("导入存档");
            Select(path);
            File.WriteAllText(path, "{");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Row(SaveBoard.ListTop + SaveBoard.RowStep);
            Choices()[0].EmitSignal(BaseButton.SignalName.Pressed);
            Notice("已导入存档槽 1");
            Check(_saveSlots.Export(0, ValidateTransfer).Json == raw, "确认期间外部文件变化影响了导入");
            Click("导入存档");
            Select(path);
            Notice("JSON");
            game.Session.QuestBook.RunningQuestIds.Add("unknown");
            File.WriteAllText(path, JsonSerializer.Serialize(game, SaveGameStore.JsonOptions));
            Click("导入存档");
            Select(path);
            Notice("任务");
            Check(_saveSlots.CanSaveWithoutConfirmation(1), "导入占用了未选择的空槽");
            Check(_currentSaveSlot == new SaveSlotRef(3), "导入改变了快捷存档绑定");
            Check(_saveSlots.Export(SaveSlotRef.Auto, ValidateTransfer).Json == raw, "导入改写了自动档");
            Check(_saveSlots.Export(3, ValidateTransfer).Json == raw, "导入改写了原手动档");
            Check(JsonSerializer.Serialize(_session.CaptureState(), SaveGameStore.JsonOptions) == before,
                "导入影响当前游戏进度");
            GD.Print("[transfercheck] 通过，文件选择、导入确认、独立备份、恢复、防覆盖和坏档拒绝均正常");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.Print($"[transfercheck] 失败，{error}");
            QuitGame(1);
        }
        finally
        {
            _saveSlots = original;
            _systemPanel.BackupDirectory = backupDirectory;
            directory.Delete(recursive: true);
        }
    }
}
