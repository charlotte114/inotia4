using System.Text.Json.Nodes;

namespace Inotia4.Domain.Tests;

internal static class SaveWriteTests
{
    public static void Register(Harness run)
    {
        run.Case("保存确认：手动空槽可直写，含旧版、新版、损坏内容的槽和自动槽都不能直写", () =>
        {
            var storage = new MemorySaveStorage();
            var slots = new SaveSlots(storage, "test");
            run.True(slots.CanSaveWithoutConfirmation(0));
            run.False(slots.CanSaveWithoutConfirmation(SaveSlotRef.Auto));
            slots.Write(0, Game(1));
            run.False(slots.CanSaveWithoutConfirmation(0));
            foreach (var data in new[] { "{\"format\":32}", "{\"format\":999}", "{", "" })
            {
                storage.Items["test.slot0"] = data;
                run.False(slots.CanSaveWithoutConfirmation(0));
            }
            slots.Erase(0);
            run.True(slots.CanSaveWithoutConfirmation(0));
        });

        run.Case("文件存档：写到一半磁盘已满时保留旧档，重启忽略未写完的临时文件", () =>
        {
            var directory = Directory.CreateTempSubdirectory("inotia-save-");
            try
            {
                var storage = new FileSaveStorage(directory.FullName);
                var slots = new SaveSlots(storage, "test");
                var path = Path.Combine(directory.FullName, "test.slot0.json");
                slots.Write(0, Game(1));
                slots.Write(0, Game(2));
                var previous = File.ReadAllText(path);
                run.Throws(() => storage.Write("test.slot0", file =>
                {
                    file.Write("{\"session\":"u8);
                    file.Flush();
                    throw new IOException("模拟磁盘已满");
                }), "模拟磁盘已满");
                run.False(File.Exists(path + ".tmp"));
                run.Equal(previous, File.ReadAllText(path));
                run.True(slots.Inspect(0) is SlotReading.Ok { Game.Summary.Level: 2 });

                File.WriteAllText(path + ".tmp", "{");
                var restarted = new SaveSlots(new FileSaveStorage(directory.FullName), "test");
                run.True(restarted.Inspect(0) is SlotReading.Ok { Game.Summary.Level: 2 });
                restarted.Write(0, Game(3));
                run.Equal(previous, File.ReadAllText(path + ".bak"));
                run.True(restarted.Inspect(0) is SlotReading.Ok { Game.Summary.Level: 3 });
                File.Delete(path);
                run.True(restarted.Inspect(0) is SlotReading.Ok { Game.Summary.Level: 2 });
                restarted.Erase(0);
                run.True(restarted.Inspect(0) is SlotReading.Empty);
                run.Equal(0, directory.GetFiles().Length);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });

        run.Case("自动存档：前台和切后台写入失败均延迟重试，写入最新的一份进度", () =>
        {
            foreach (var background in new[] { false, true })
            {
                var ports = new FailingWrites();
                var saver = new AutoSaver(ports, debounceMs: 5, minGapMs: 2000, retryMs: 10);
                saver.Request(AutoSaveReason.MapEntry, 0);
                var errors = Console.Error;
                using var log = new StringWriter();
                try
                {
                    Console.SetError(log);
                    if (background) saver.FlushForBackground(5);
                    else saver.Update(5);
                    saver.Request(AutoSaveReason.Quest, 6);
                    saver.Update(14);
                    run.Equal(1, ports.Attempts);
                    saver.Update(15);
                }
                finally
                {
                    Console.SetError(errors);
                }
                run.True(log.ToString().Contains("模拟磁盘已满"), "写入失败应留下诊断信息");
                run.Equal(2, ports.Attempts);
                ports.Level = 3;
                saver.Update(25);
                run.Equal(3, ports.SavedLevel);
                saver.Update(5000);
                run.Equal(3, ports.Attempts, "写入成功后不再重复重试");
            }
        });
    }

    private static SaveGame Game(int level) => new()
    {
        Format = SaveGameStore.SaveFormat,
        Summary = new SaveSummary { Level = level, ClassId = "dark-knight", MapId = "shadow-camp" },
        World = new JsonObject(),
    };

    private sealed class FailingWrites : IAutoSavePorts
    {
        public int Attempts { get; private set; }
        public int Level { get; set; } = 1;
        public int SavedLevel { get; private set; }
        public bool Enabled() => true;
        public SaveGame Capture() => Game(Level);

        public void Write(SaveGame game)
        {
            if (++Attempts <= 2) throw new IOException("模拟磁盘已满");
            SavedLevel = game.Summary.Level;
        }
    }
}
