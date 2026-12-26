using System;
using System.Text.Json;
using Inotia4.Domain.Character;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Domain.Tests;

internal static class SessionRestoreTests
{
    public static void Register(Harness run, Func<(BattleCharacter Hero, PartyRoster Party)> createParty)
    {
        run.Case("读档失败：任务数据无效时背包、等级、地图和任务保持原状", () =>
        {
            var (hero, party) = createParty();
            var session = new Session { Hero = hero, Bag = hero.Bag, Party = party, Journal = new QuestJournal() };
            session.EnterMap("shadow-camp", new Vec2(48, 80), "east");
            session.GainMoney(100);
            hero.Bag.Add("healing-potion-m", 2);
            var before = Snapshot(session);

            var (other, otherParty) = createParty();
            other.AddExperience(900);
            other.Bag.Add("healing-potion-m", 9);
            var source = new Session { Hero = other, Bag = other.Bag, Party = otherParty, Journal = new QuestJournal() };
            source.EnterMap("training-dungeon-two", new Vec2(96, 120), "north");
            var damaged = new SaveGame { Session = source.CapturePersistentState() };
            damaged.Session.QuestBook.RunningQuestIds.Add("unknown");

            run.Throws(() => SaveGameStore.RestoreSaveGame(session, damaged), "任务运行池引用无效");
            run.Equal(2, hero.Bag.Count("healing-potion-m"));
            run.Equal(1, hero.Level);
            run.Equal("shadow-camp", session.MapId);
            run.Equal(new Vec2(48, 80), session.Position);
            run.Equal("east", session.Facing);
            run.Equal(before, Snapshot(session), "读档后快照发生了变化");

            damaged.Session.QuestBook.RunningQuestIds.Clear();
            SaveGameStore.RestoreSaveGame(session, damaged);
            run.Equal(9, hero.Bag.Count("healing-potion-m"), "失败后应可重试");
            run.Equal(other.Level, hero.Level);
        });

        run.Case("读档失败：恢复末尾出现无效剧情时保留原运行表与待续播游标", () =>
        {
            var runs = new StoryRunTable();
            var session = new Session
            {
                Bag = new Bag(), Journal = new QuestJournal(),
                CaptureStoryRuns = runs.Capture, ApplyStoryRuns = runs.Restore,
            };
            var original = session.CaptureState();
            original.StoryCursor = new StoryCursorState { Script = "event-1", Node = "start" };
            original.Runtime = new StoryRunSnapshot { Sequence = 7 };
            session.RestoreState(original);
            session.GainMoney(350);
            session.Advance(500);
            var before = Snapshot(session);

            var failed = new Session { Bag = new Bag(), Journal = new QuestJournal() }.CaptureState();
            failed.Runtime = new StoryRunSnapshot { Sequence = -1 };
            run.Throws(() => session.RestoreState(failed), "剧情运行序号无效");
            run.Equal("event-1", session.ConsumePendingStoryCursor()?.Script);
            run.Equal(before, Snapshot(session), "剧情运行表或其他系统被部分覆盖");
        });
    }

    private static string Snapshot(Session session) =>
        JsonSerializer.Serialize(session.CaptureState(), SaveGameStore.JsonOptions);
}
