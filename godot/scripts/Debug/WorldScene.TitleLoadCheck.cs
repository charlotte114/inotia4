using System;
using System.Linq;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>标题页加载失败后须回到选槽页且可重试。测试的所有写入都落在内存中。</summary>
    private async void BeginTitleLoadCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        var main = (Main)GetParent();
        var tree = GetTree();
        try
        {
            static void Check(bool valid, string message)
            {
                if (!valid) throw new InvalidOperationException(message);
            }

            var memory = new RestoreCheckStorage();
            var slots = new SaveSlots(memory);
            var game = CaptureSaveGame() ?? throw new InvalidOperationException("无法捕获开局");
            slots.Write(2, game);
            game.Session.QuestBook.RunningQuestIds.Add("unknown");
            slots.Write(SaveSlotRef.Auto, game);
            var autoKey = SaveSlots.DefaultPrefix + ".auto";
            var before = memory.GetItem(autoKey);

            WorldScene Start(TitleScene title, SaveSlotRef slot)
            {
                title.StartRequested?.Invoke(slot, null);
                var next = main.GetChildren().OfType<WorldScene>().Single(scene => !scene.IsQueuedForDeletion());
                // SetUpWorld 先交还一帧，读槽前替换成隔离的存档。
                next._saveSlots = slots;
                return next;
            }

            TitleRequest?.Invoke();
            await main.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var failed = Start(main.GetChildren().OfType<TitleScene>().Single(), SaveSlotRef.Auto);
            for (var tick = 0; tick < 60 && IsInstanceValid(failed) && !failed._worldReady; tick++)
                await main.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            if (IsInstanceValid(failed))
            {
                // 旧逻辑会悄悄开新局，在下一次保存或切到后台时覆盖自动槽。
                failed.Notification((int)NotificationApplicationPaused);
                failed._autoSaver?.Update((long)Time.GetTicksMsec() + 5000);
            }
            Check(before is not null && memory.GetItem(autoKey) == before, "错误读档覆盖了原自动档");
            Check(!IsInstanceValid(failed), "错误读档没有退出失败场景");

            var retry = main.GetChildren().OfType<TitleScene>().Single();
            var notice = retry.FindChildren("*", "Label", owned: false).OfType<Label>()
                .Single(label => label.Text.Contains("读取自动存档失败"));
            Check(notice.Text.Contains("任务") && retry.FindChild("Slots", true, false) is not null,
                "存档页未显示失败原因");
            notice.GetParent().GetChildren().OfType<Button>().Single().EmitSignal(BaseButton.SignalName.Pressed);
            var loaded = Start(retry, 2);
            for (var tick = 0; tick < 60 && IsInstanceValid(loaded) && !loaded._worldReady; tick++)
            {
                loaded.Notification((int)NotificationApplicationPaused);
                loaded.Notification((int)NotificationApplicationResumed);
                await main.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
            Check(IsInstanceValid(loaded) && loaded._worldReady && loaded._loadedFromSave &&
                  loaded._currentSaveSlot == new SaveSlotRef(2), "重试手动档未成功");
            Check(memory.GetItem(autoKey) == before, "加载尚未完成就覆盖了自动档");
            loaded._autoSaver.Suspend();
            loaded.TitleRequest?.Invoke();
            await main.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Check(!IsInstanceValid(loaded) && main.GetChildren().OfType<TitleScene>().Any(), "重试后无法回到标题页");
            // 真实点击走视口输入分派。直接发 Pressed 信号无法检查回调结束时目标是否还在树里。
            var home = main.GetChildren().OfType<TitleScene>().Single();
            var viewport = home.GetViewport();
            async System.Threading.Tasks.Task Click(Control button)
            {
                var center = button.GetGlobalRect().GetCenter();
                foreach (var pressed in new[] { true, false })
                {
                    using var input = new InputEventMouseButton
                    {
                        Position = center, GlobalPosition = center,
                        ButtonIndex = MouseButton.Left, Pressed = pressed,
                    };
                    viewport.PushInput(input, true);
                }
                Check(button.IsInsideTree(), "标题按钮在输入处理结束前被移出场景");
                await main.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
            var dawn = home.FindChild("Dawn", true, false);
            Check(dawn is TextureRect { Visible: true }, "标题页未加载王城");
            async System.Threading.Tasks.Task CheckSlotsAndReturn()
            {
                // 开始后先淡出标题，选档列表滑入并恢复点击后才能测试返回。
                for (var frame = 0; frame < 180; frame++)
                {
                    if (home.FindChild("Slots", true, false) is ScrollContainer &&
                        !home.HasNode("Canvas/OpeningSlots")) break;
                    await main.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                }
                Check(home.FindChild("Slots", true, false) is ScrollContainer && !home.HasNode("Canvas/OpeningSlots"),
                    "开始游戏后选档页没有恢复操作");
                Check(home.FindChild("Dawn", true, false) == dawn, "选档时重建了标题背景");
                await Click(home.FindChildren("*", "Button", owned: false).OfType<Button>().First());
                Check(home.FindChild("Slots", true, false) is null && home.FindChild("Start", true, false) is Button,
                    "选槽页未返回标题");
            }
            var start = home.FindChildren("*", "Button", owned: false).OfType<Button>().Single();
            var logo = (Control)home.FindChild("Logo", true, false);
            Check(home.GetGlobalRect().Encloses(start.GetGlobalRect()) &&
                  Mathf.Abs(logo.GetGlobalRect().GetCenter().X - start.GetGlobalRect().GetCenter().X) < 1,
                "启动按钮超出界面或未与标题居中对齐");
            await Click(start);
            await CheckSlotsAndReturn();
            Arrow(Key.Enter);
            await CheckSlotsAndReturn();
            home.StartRequested?.Invoke(null, 0);
            await main.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var selection = main.GetChildren().OfType<ClassSelectScene>().Single();
            var classes = new ContentLoader().StoryClasses.Classes;
            string SelectedName() => ((Label)selection.FindChild("ClassTitle", true, false)).Text;
            foreach (var entry in classes)
            {
                var choice = (Button)selection.FindChild($"Class-{entry.Id}", true, false);
                var caption = choice.GetChildren().OfType<Label>().Single();
                Check(caption.Text == entry.Name, "职业图标下的名字有误");
                await Click(caption);
                Check(SelectedName() == entry.Name, $"点击职业名没有切换到{entry.Name}");
                var layers = choice.GetChildren().OfType<TextureRect>().ToArray();
                Check(layers.Length == 2 && layers[1].Visible && layers[0].GetRect() == layers[1].GetRect(),
                    "选中框未对齐职业图标");
            }

            void Arrow(Key key)
            {
                using var input = new InputEventKey { Keycode = key, Pressed = true };
                viewport.PushInput(input, true);
            }
            Arrow(Key.Right);
            Check(SelectedName() == classes[0].Name, "向右未循环到首个职业");
            Arrow(Key.Left);
            Check(SelectedName() == classes[^1].Name, "向左未循环到末尾职业");
            string? chosen = null;
            selection.ClassChosen = id => chosen = id;
            await Click((Button)selection.FindChild("ClassStart", true, false));
            Check(chosen == classes[^1].Id, "开局职业与当前选项不同");
            GD.Print("[titleloadcheck] 通过，坏档保留且可重试，点击与回车选档、返回标题、切换和确认职业均正常");
            main.QuitGame();
        }
        catch (Exception error)
        {
            GD.PrintErr($"[titleloadcheck] 失败，{error}");
            main.QuitGame(1);
        }
    }
}
