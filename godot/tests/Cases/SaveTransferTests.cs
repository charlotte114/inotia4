using System.Text.Json;
using System.Text.Json.Nodes;

namespace Inotia4.Domain.Tests;

internal static class SaveTransferTests
{
    private static string Json(int version) => JsonSerializer.Serialize(new SaveGame
    {
        Format = version,
        Summary = new SaveSummary
        {
            Name = "我的备份", ClassId = "assassin", MapId = "shadow-camp", Level = 3, SavedAt = 123,
        },
        Session = new SessionState { ClassId = "assassin" },
        World = new JsonObject(),
    }, SaveGameStore.JsonOptions);

    public static void Register(Harness run)
    {
        run.Case("存档导入：旧版文本和槽名原样保留，不能占用自动槽、坏档、其他版本或确认前刚写入的槽", () =>
        {
            var storage = new MemorySaveStorage();
            var slots = new SaveSlots(storage, "test");
            var raw = Json(SaveGameStore.LegacySaveFormats[0]);
            storage.Items["test.auto"] = raw;
            var transfer = slots.Export(SaveSlotRef.Auto, game => run.Equal(3, game.Summary.Level));
            slots.Import(0, transfer);
            run.Equal(raw, storage.Items["test.slot0"]);
            run.True(slots.Inspect(0) is SlotReading.Ok { Game.Summary.Name: "我的备份" });
            run.Throws(() => slots.Import(SaveSlotRef.Auto, transfer), "空的手动");
            run.Equal(raw, storage.Items["test.auto"]);
            run.True(slots.CanSaveWithoutConfirmation(1));
            foreach (var occupied in new[] { "{", Json(SaveGameStore.SaveFormat + 1), Json(SaveGameStore.SaveFormat) })
            {
                storage.Items["test.slot1"] = occupied;
                run.Throws(() => slots.Import(1, transfer), "空的手动");
                run.Equal(occupied, storage.Items["test.slot1"]);
            }
        });

        run.Case("存档导入：拦截损坏数据、不支持的版本和未通过角色校验的存档", () =>
        {
            var slots = new SaveSlots(new MemorySaveStorage());
            void Import(string json) => slots.Import(0, SaveTransfer.Read(json,
                _ => throw new InvalidOperationException("角色校验失败")));
            run.Throws(() => Import("{"), "JSON");
            run.Throws(() => Import(Json(SaveGameStore.SaveFormat + 1)), "版本");
            run.Throws(() => Import(Json(SaveGameStore.SaveFormat)), "角色校验失败");
            run.True(slots.CanSaveWithoutConfirmation(0));
        });

        run.Case("存档文件：新文件往返，不覆盖同名文件或临时文件，拒绝槽文件名和超大文件", () =>
        {
            var directory = Directory.CreateTempSubdirectory("inotia-transfer-");
            try
            {
                var transfer = SaveTransfer.Read(Json(SaveGameStore.SaveFormat), _ => { });
                var path = Path.Combine(directory.FullName, "存档.json");
                var slot = Path.Combine(directory.FullName, $"{SaveSlots.DefaultPrefix}.slot0.json");
                File.WriteAllText(path + ".tmp", "保留");
                FileSaveStorage.ExportFile(path, transfer);
                run.Equal(transfer.Json, FileSaveStorage.ReadTransferFile(path));
                File.WriteAllText(path, "原文件");
                run.Throws(() => FileSaveStorage.ExportFile(path, transfer), "已存在");
                run.Throws(() => FileSaveStorage.ExportFile(slot, transfer), "槽");
                run.False(File.Exists(slot));
                run.Equal("原文件", File.ReadAllText(path));
                run.Equal("保留", File.ReadAllText(path + ".tmp"));
                using (var large = File.Create(path)) large.SetLength(SaveTransfer.MaxBytes + 1L);
                run.Throws(() => FileSaveStorage.ReadTransferFile(path), "16 MB");

                var storage = new FileSaveStorage(directory.FullName);
                var slots = new SaveSlots(storage);
                File.WriteAllText(slot + ".bak", "旧档");
                run.Throws(() => slots.Import(0, transfer), "空的手动");
                run.Equal("旧档", storage.GetItem($"{SaveSlots.DefaultPrefix}.slot0"));
                slots.Import(1, transfer);
                var key = $"{SaveSlots.DefaultPrefix}.slot1";
                try { storage.CreateItem(key, "其他进度"); }
                catch (IOException) { }
                run.Equal(transfer.Json, storage.GetItem(key));
                run.Equal(4, directory.GetFiles().Length);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });
    }
}
