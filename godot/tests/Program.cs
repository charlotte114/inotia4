using Inotia4.Domain.Tests;
using static Inotia4.Domain.Tests.TestData;

var run = new Harness();

if (args.Contains("--mainline"))
{
    var contentRoot = FindContentRoot();
    if (contentRoot is null)
    {
        Console.WriteLine("没找到 public/content，无法走查主线");
        return 1;
    }

    var scope = args.SkipWhile(argument => argument != "--mainline").Skip(1).FirstOrDefault() ?? "main";
    return MainlineAudit.Run(contentRoot, scope);
}

SessionRestoreTests.Register(run, () => ReadParty(
    FindContentRoot() ?? throw new InvalidOperationException("找不到 public/content"), "dark-knight"));
NavigationTests.Register(run);
WorldAndStatsTests.Register(run);
StoryTests.Register(run);
BagTests.Register(run);
QuestJournalTests.Register(run);
CraftingTests.Register(run);
ShopTests.Register(run);
InventoryUiTests.Register(run);
CharacterTests.Register(run);
PartyTests.Register(run);
SkillsAndMenusTests.Register(run);
SaveGameTests.Register(run);
SaveWriteTests.Register(run);
SaveTransferTests.Register(run);
AutoSaveTests.Register(run);
DropsTests.Register(run);
AssistTests.Register(run);
ControlLayoutTests.Register(run);
WorldEnemiesTests.Register(run);
AttacksTests.Register(run);
EnemyAiTests.Register(run);
CombatResourcesTests.Register(run);
CombatConditionsTests.Register(run);
ReactionsTests.Register(run);
AudioAndEffectsTests.Register(run);
SummonsTests.Register(run);
CheckpointsAndMovementTests.Register(run);
SaveValidationTests.Register(run);
ContentValidationTests.Register(run);
PresentationTests.Register(run);
WorldTravelTests.Register(run);

return run.Report();
