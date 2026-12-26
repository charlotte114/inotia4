namespace Inotia4.Domain.Tests;

using static TestData;

internal static class AutoSaveTests
{
    public static void Register(Harness run)
    {
        run.Case("地图禁存：核对 63 个受限区域，营地可写，神殿旧址禁写", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var world = JsonSerializer.Deserialize<WorldIndex>(File.ReadAllText(Path.Combine(root, "content", "world.json")))
                        ?? throw new InvalidDataException();
            var restricted = world.Maps.Where(entry =>
                JsonSerializer.Deserialize<MapDefinition>(File.ReadAllText(Path.Combine(root, entry.File)))?.NoSave == true)
                .Select(entry => entry.Id).ToHashSet();
            run.Equal(63, restricted.Count);
            run.False(restricted.Contains("shadow-camp"));
            run.True(restricted.Contains("old-sanctuary-54cffd62"));
        });

        run.Case("自动存档：去抖窗口内的重复触发合并成一份", () =>
        {
            var ports = new FakeAutoSavePorts();
            var saver = new AutoSaver(ports, debounceMs: 1200, minGapMs: 2000, retryMs: 2000);

            saver.Request(AutoSaveReason.MapEntry, 0);
            saver.Request(AutoSaveReason.StoryEvent, 300);
            saver.Request(AutoSaveReason.Quest, 900);
            saver.Update(500);
            run.Equal(0, ports.Writes, "去抖窗口还没过，不写");
            saver.Update(1199);
            run.Equal(0, ports.Writes);
            saver.Update(1200);
            run.Equal(1, ports.Writes, "窗口到期写一份，三次触发合并");
        });

        run.Case("自动存档：两次写入至少隔 2000ms，写不出去就安排重试", () =>
        {
            var ports = new FakeAutoSavePorts();
            var saver = new AutoSaver(ports, debounceMs: 1200, minGapMs: 2000, retryMs: 2000);

            saver.Request(AutoSaveReason.MapEntry, 0);
            saver.Update(1200);
            run.Equal(1, ports.Writes);

            saver.Request(AutoSaveReason.Quest, 2000);
            saver.Update(3100);
            run.Equal(1, ports.Writes, "距上次写入不足 2000ms，先不写");
            saver.Update(5100);
            run.Equal(2, ports.Writes, "重试到期补写");

            ports.LockedOn = true;
            saver.Request(AutoSaveReason.StoryEvent, 9000);
            saver.Update(10200);
            run.Equal(2, ports.Writes, "演出锁着不抢写");
            ports.LockedOn = false;
            saver.Update(12200);
            run.Equal(3, ports.Writes, "解锁后补写");
        });

        run.Case("自动存档：停用与空世界都不写，任务接取触发、进度推进不触发", () =>
        {
            var ports = new FakeAutoSavePorts { EnabledOn = false };
            var saver = new AutoSaver(ports, debounceMs: 10, minGapMs: 0, retryMs: 10);
            saver.Request(AutoSaveReason.Timer, 0);
            saver.Update(100);
            run.Equal(0, ports.Writes, "停用时触发被忽略");

            ports.EnabledOn = true;
            ports.CaptureResult = null;
            saver.Request(AutoSaveReason.MapEntry, 200);
            saver.Update(400);
            run.Equal(0, ports.Writes, "世界没就绪不写");
            saver.Update(10000);
            run.Equal(0, ports.Writes, "也没把坏状态写出去");

            var journal = new QuestJournal();
            var questSaver = new AutoSaver(new FakeAutoSavePorts(), journal.Book, debounceMs: 10, minGapMs: 0, retryMs: 10);
            questSaver.Update(0);
            journal.Accept("grafton-mission", "script");
            questSaver.Update(100);
            questSaver.Update(200);
            run.True(questSaver.IsSuspended == false);
        });

        run.Case("自动存档：后台直写跳过去抖与最小间隔", () =>
        {
            var ports = new FakeAutoSavePorts();
            var saver = new AutoSaver(ports, debounceMs: 1200, minGapMs: 2000, retryMs: 2000);
            saver.Request(AutoSaveReason.MapEntry, 0);
            saver.Update(1200);
            run.Equal(1, ports.Writes);
            ports.LockedOn = false;
            saver.FlushForBackground(1300);
            run.Equal(2, ports.Writes, "进程可能被回收，不等间隔直接写");
        });
    }
}
