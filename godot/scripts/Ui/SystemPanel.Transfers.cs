using System;
using System.IO;
using System.Linq;
using Godot;
using Inotia4.Domain;

namespace Inotia4.Ui;

public partial class SystemPanel
{
    private enum TransferMode { None, Import, Export, Backup }

    internal Action<SaveGame>? ValidateTransfer { get; init; }
    internal string BackupDirectory { get; set; } = ProjectSettings.GlobalizePath("user://save-backups");

    private TransferMode _transfer;
    private SaveTransfer? _pendingImport;
    private FileDialog? _picker;

    // Android 的文档选择器可能返回系统授权的 URI，System.IO 不能当作普通路径写入。
    // 跨应用时只在玩家点按后读写剪贴板，本机备份仍用应用私有目录。
    private static bool UseClipboard => OS.HasFeature("android");

    private void ResetTransfer()
    {
        _transfer = TransferMode.None;
        _pendingImport = null;
        if (_picker is not null)
        {
            var picker = _picker;
            _picker = null;
            picker.Hide();
            picker.QueueFree();
        }
    }

    private string TransferTitle(bool loading) => _transfer switch
    {
        TransferMode.Import => "请选择要导入的空手动槽",
        TransferMode.Export => UseClipboard ? "请选择要复制的存档" : "请选择要导出的存档",
        TransferMode.Backup => "请选择要备份的存档",
        _ => loading ? "读取存档" : "存档槽",
    };

    private void DrawTransferButtons(SystemPanelContext context, Control page)
    {
        void Button(string text, int index, Action action)
        {
            var hit = PanelGfx.Hit(12f, 154f + 80f * index, 154f, 60f, () => TryTransfer(action), page);
            hit.Name = text;
            PanelGfx.ButtonSkin(context.Texture, 154f, 60f, hit);
            PanelGfx.CenteredAt(text, 77f, 30f, 148f, 22, Gold, hit);
        }

        if (_transfer != TransferMode.None)
        {
            Button("取消", 0, () => { ResetTransfer(); Render(); });
            return;
        }

        Button(UseClipboard ? "粘贴存档" : "导入存档", 0, () => BeginImport(context, backup: false));
        Button(UseClipboard ? "复制存档" : "导出存档", 1, () => SelectSource(TransferMode.Export));
        Button("本机备份", 2, () => SelectSource(TransferMode.Backup));
        Button("恢复备份", 3, () => BeginImport(context, backup: true));
    }

    private void SelectSource(TransferMode mode)
    {
        _transfer = mode;
        Render();
    }

    private Action? TransferAction(SystemPanelContext context, SaveSlotRef slot, SlotSummaryReading reading)
    {
        if (_transfer == TransferMode.Import)
            return reading is SlotSummaryReading.Empty && context.Slots.CanSaveWithoutConfirmation(slot)
                ? () => ConfirmImport(context, slot) : null;

        return reading is SlotSummaryReading.Ok ? () => TryTransfer(() => Export(context, slot)) : null;
    }

    private void Export(SystemPanelContext context, SaveSlotRef slot)
    {
        var transfer = context.Slots.Export(slot, ValidateTransfer ?? throw new InvalidOperationException());
        var id = slot.Slot is { } n ? $"slot{n + 1}" : "auto";
        var fileName = $"inotia4-{id}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json";
        if (_transfer == TransferMode.Backup)
        {
            Directory.CreateDirectory(BackupDirectory);
            FileSaveStorage.ExportFile(Path.Combine(BackupDirectory, fileName), transfer);
            FinishTransfer("已在本机备份。可通过“恢复备份”导入。");
        }
        else if (UseClipboard)
        {
            // 剪贴板容量由系统限制。读回不完整时不能提示玩家备份成功。
            if (transfer.Json.Length > 400_000)
                throw new InvalidOperationException("存档太大，无法复制。请使用本机备份。");
            DisplayServer.ClipboardSet(transfer.Json);
            if (DisplayServer.ClipboardGet() != transfer.Json)
                throw new InvalidOperationException("复制失败，请使用本机备份。");
            FinishTransfer("存档已复制。请粘贴到可信的位置保管。");
        }
        else
        {
            PickFile("导出存档", fileName, false, path =>
            {
                FileSaveStorage.ExportFile(path, transfer);
                FinishTransfer("已导出存档");
            });
        }
    }

    private void BeginImport(SystemPanelContext context, bool backup)
    {
        void Preview(string json)
        {
            _pendingImport = SaveTransfer.Read(json, ValidateTransfer ?? throw new InvalidOperationException());
            _transfer = TransferMode.Import;
            _slotsScroll = 0;
            Render();
        }

        if (!Enumerable.Range(0, SaveGameStore.ManualSaveSlotCount)
                .Any(i => context.Slots.CanSaveWithoutConfirmation(i)))
            throw new InvalidOperationException("没有可用的空手动槽。请先备份并腾出一个槽。");
        if (backup && (!Directory.Exists(BackupDirectory) ||
                       !Directory.EnumerateFiles(BackupDirectory, "*.json").Any()))
            throw new InvalidOperationException("还没有本机备份");
        if (!backup && UseClipboard) Preview(DisplayServer.ClipboardGet());
        else PickFile(backup ? "恢复本机备份" : "导入存档", null, backup,
            path => Preview(FileSaveStorage.ReadTransferFile(path)));
    }

    private void ConfirmImport(SystemPanelContext context, SaveSlotRef slot)
    {
        if (_pendingImport is not { } file) return;
        var summary = file.Summary;
        var label = SaveGameStore.SaveSlotLabel(slot);
        BeginModal();
        PanelGfx.NativeMessage(context.Texture, context.Asset,
            $"将 {summary.ClassName} Lv.{summary.Level}（{summary.MapName}）导入{label}？",
            accept: () => TryTransfer(() =>
            {
                context.Slots.Import(slot, file);
                // 当前游戏仍对应原先的手动槽。只有玩家主动读入后才切换角色。
                FinishTransfer($"已导入{label}。请从“读取存档”进入。");
            }),
            cancel: Render, parent: _modal);
    }

    private void PickFile(string title, string? name, bool backup, Action<string> selected)
    {
        var picker = new FileDialog
        {
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = name is null ? FileDialog.FileModeEnum.OpenFile : FileDialog.FileModeEnum.SaveFile,
            ModeOverridesTitle = false,
            Title = title,
            UseNativeDialog = !backup && DisplayServer.HasFeature(DisplayServer.Feature.NativeDialogFile),
            Filters = ["*.json ; JSON"],
            Exclusive = true,
        };
        _picker = picker;
        AddChild(picker);
        if (backup) picker.RootSubfolder = BackupDirectory;
        picker.CurrentDir = backup ? BackupDirectory : OS.GetSystemDir(OS.SystemDir.Documents);
        if (name is not null) picker.CurrentFile = name;
        picker.FileSelected += path =>
        {
            if (picker != _picker) return;
            _picker = null;
            picker.Hide();
            picker.QueueFree();
            TryTransfer(() => selected(path));
        };
        picker.Canceled += () =>
        {
            if (picker != _picker) return;
            ResetTransfer();
            Render();
        };
        picker.PopupCenteredRatio(.9f);
    }

    private void TryTransfer(Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            if (error is InvalidOperationException && error.Message.Length <= 100)
                FinishTransfer(error.Message);
            else
            {
                GD.PushWarning("存档传输失败：", error.GetType().Name);
                FinishTransfer("存档传输失败，请检查文件内容与读写权限。");
            }
        }
    }

    private void FinishTransfer(string message)
    {
        ResetTransfer();
        _notice = message;
        Render();
    }
}
