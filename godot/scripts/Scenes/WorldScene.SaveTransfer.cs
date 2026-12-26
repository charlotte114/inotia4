using System;
using System.Linq;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    // 外部存档先走和读档相同的升级、世界与角色恢复，所有变化都留在一次性的会话里。
    private void ValidateTransfer(SaveGame file)
    {
        var game = SavedGameUpgrades.PrepareSavedGame(file, _loader.StoryClasses, _loader.World).Game;
        _ = ReadWorldSnapshot(game);
        if (game.Summary.Level < 1 || game.Summary.Level > _loader.Stats.MaxLevel ||
            game.Summary.Level != game.Session.Hero?.Level)
            throw new InvalidOperationException("存档等级与角色不一致");
        if (game.Summary.ClassName is null or { Length: > 64 } ||
            game.Summary.MapName is null or { Length: > 128 } ||
            game.Summary.Name is { Length: > SaveGameStore.SaveNameMaxLength })
            throw new InvalidOperationException("存档摘要无效");
        var hero = new BattleCharacter(game.Summary.ClassId, _loader.Stats, _loader.Items);
        var runs = new StoryRunTable();
        var session = new Session
        {
            Hero = hero,
            Bag = hero.Bag,
            Skills = new StorySkillProgression(hero, _loader.Skills),
            Party = new PartyRoster(hero, _loader.Stats, _loader.Items, _loader.Companions, () => { }),
            Journal = new QuestJournal(_loader.Campaign),
            CaptureStoryRuns = runs.Capture,
            ApplyStoryRuns = runs.Restore,
        };
        SaveGameStore.RestoreSaveGame(session, game);
        _ = hero.Panel;

        // 列表直接用摘要绘制立绘，外部文本不能指定任意本机路径。
        if (game.Summary.Portrait is { Length: > 0 } portrait &&
            !_loader.MenuPanels.Character.Portraits.Values.Any(entry => entry.Image == portrait))
            throw new InvalidOperationException("存档立绘不在游戏素材中");
    }
}
