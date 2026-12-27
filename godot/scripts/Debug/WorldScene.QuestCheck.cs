using System;
using System.Linq;
using Godot;
using Inotia4.Domain;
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
            var list = panel.GetNode<ScrollContainer>("Canvas/Content/QuestList");
            var detail = panel.GetNode<ScrollContainer>("Canvas/Content/QuestDetail");
            // 单条任务不会真正溢出，直接触发滚动值变化，核对说明和对应操作仍在。
            list.GetVScrollBar().EmitSignal(Godot.Range.SignalName.ValueChanged, 12d);
            Check(detail.Visible && panel.GetNode<Button>("Canvas/Content/Abandon").Visible,
                "滚动任务列表后详情或操作消失");
            Press("Abandon");
            Confirm(false);
            Check(_journal.Accepted(quest.Id), "取消后仍放弃");
            Press("Abandon");
            Confirm(true);
            Check(_journal.StatusOf(quest.Id) == QuestStatus.Available, "放弃后不能重新接取");
            Check(_journal.Accept(quest.Id), "重接失败");
            panel.Close();
            var bag = _bag ?? throw new InvalidOperationException("背包未就绪");
            Check(_journal.Accept("quest-373", "script"), "无法接取灵界任务");
            bag.Add(ItemUseRules.AbsoluteRune);
            ToggleQuests();
            var count = bag.Count(ItemUseRules.AbsoluteRune);
            Press("UseRune");
            Confirm(false);
            Check(bag.Count(ItemUseRules.AbsoluteRune) == count, "取消后扣除了符文");
            Press("UseRune");
            Confirm(true);
            Check(bag.Count(ItemUseRules.AbsoluteRune) == count - 1 &&
                _journal.StatusOf("quest-373") == QuestStatus.Ready &&
                _journal.StatusOf("quest-374") == QuestStatus.Ready,
                "符文未正确扣除或地下城目标未可交付");
            panel.Close();
            GD.Print("[questcheck] 放弃、重接、消费符文和取消确认均通过");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.Print($"[questcheck] 失败，{error}");
            QuitGame(1);
        }
    }
}
