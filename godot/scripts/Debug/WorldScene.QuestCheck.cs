using System;
using System.Linq;
using Godot;
using Inotia4.Domain.Story;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void BeginQuestCheck()
    {
        _autoSaver.Suspend();
        try
        {
            static void Check(bool ok, string error)
            {
                if (!ok) throw new InvalidOperationException(error);
            }

            var panel = _questPanel ?? throw new InvalidOperationException("任务面板未就绪");
            void Press(string action) => panel.GetNode<Button>($"Canvas/Content/{action}")
                .EmitSignal(BaseButton.SignalName.Pressed);
            void Confirm(bool yes) => panel.GetNode("Canvas/Modal").GetChildren().OfType<Button>()
                .ElementAt(yes ? 0 : 1).EmitSignal(BaseButton.SignalName.Pressed);

            var quest = _loader.Campaign.Quests.First(q => _loader.Campaign.SideQuestIds.Contains(q.Id) &&
                !q.Hidden && q.Giver is not null && q.Completion == "all" &&
                _journal.StatusOf(q.Id) == QuestStatus.Available);
            Check(_journal.Accept(quest.Id), "无法接取支线");
            ToggleQuests();
            Press("Abandon");
            Confirm(false);
            Check(_journal.Accepted(quest.Id), "取消后仍放弃");
            Press("Abandon");
            Confirm(true);
            Check(_journal.StatusOf(quest.Id) == QuestStatus.Available, "放弃后不能重新接取");
            Check(_journal.Accept(quest.Id), "重接失败");
            panel.Close();
            GD.Print("[questcheck] 取消、确认放弃和重新接取通过");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.Print($"[questcheck] 失败，{error}");
            QuitGame(1);
        }
    }
}
