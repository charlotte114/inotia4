using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginChoiceCheck()
    {
        _autoSaver.Suspend();
        _choice.AutoPick = false;
        var viewport = GetViewport();
        void Tap(Key key, bool echo = false)
        {
            foreach (var pressed in new[] { true, false })
            {
                using var input = new InputEventKey { Keycode = key, Pressed = pressed, Echo = pressed && echo };
                viewport.PushInput(input, true);
            }
        }
        static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }

        try
        {
            var panel = _choice.GetNode<PanelContainer>("Panel");
            var scroll = (ScrollContainer)panel.FindChild("OptionScroll", true, false);
            var options = scroll.GetNode<VBoxContainer>("Options");
            Task<string> AskTopics() => _choice.AskAsync("你想先了解哪一项？",
                [("升级和经验值", "level"), ("能力分配", "stats"), ("技能学习", "skills"), ("结束对话", "leave")]);
            var first = AskTopics();
            if (_shotCountdown > 0) return;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(Math.Abs(panel.GetGlobalRect().GetCenter().X - _choice.Size.X / 2) <= 1 &&
                  Math.Abs(panel.Position.Y - ChoiceGeometry.CenteredTop(panel.Size.Y, _choice.Size.Y)) <= 1 &&
                  scroll.Size.Y == options.Size.Y, "选项框位置或列表高度不对");
            Check(options.GetChildren().Cast<Button>().All(b => b.CustomMinimumSize == new Vector2(420, 34) &&
                scroll.GetGlobalRect().Encloses(b.GetGlobalRect())), "选项尺寸改变或被裁切");
            Check(options.GetChild<Button>(0).HasFocus(), "首项没有焦点");
            Tap(Key.Up);
            Check(options.GetChild<Button>(3).HasFocus(), "向上未循环到末项");
            Tap(Key.Down);
            Check(options.GetChild<Button>(0).HasFocus(), "向下未循环到首项");
            Tap(Key.Key9);
            Tap(Key.Key2, echo: true);
            Check(!first.IsCompleted, "越界数字或长按重复提交");
            Tap(Key.Key3);
            Check(first.IsCompletedSuccessfully && first.Result == "skills" && !_choice.Visible, "数字键选错");
            var repeat = AskTopics();
            Tap(Key.Key3, echo: true);
            Check(!repeat.IsCompleted, "按住上一题的数字键误选了下一题");
            Tap(Key.Kp2);
            Check(repeat.IsCompletedSuccessfully && repeat.Result == "stats", "小键盘选错");

            var many = _choice.AskAsync("请选择目的地", Enumerable.Range(1, 14)
                .Select(i => ($"第 {i} 层", i.ToString())).ToArray(), "上下移动可查看其他楼层。");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(panel.Size.Y <= ChoiceGeometry.MaxPanelHeight && options.Size.Y > scroll.Size.Y, "长列表未限高");
            Tap(Key.Up);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(scroll.ScrollVertical > 0 && scroll.GetGlobalRect().Encloses(options.GetChild<Button>(13).GetGlobalRect()),
                "焦点移至末项时没有滚动到位");
            Tap(Key.Enter);
            Check(many.IsCompletedSuccessfully && many.Result == "14", "回车没有选中末项");

            var next = _choice.AskAsync("前往下一片区域后，当前尚未交付的任务将会结束。是否继续？",
                [("继续", "go"), ("给我点时间，我还得准备准备。", "wait")]);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var prompt = (RichTextLabel)panel.FindChild("Prompt", true, false);
            Check(scroll.ScrollVertical == 0 && options.GetChild<Button>(0).HasFocus(), "下一题未回到首项");
            Check(prompt.GetLineCount() > 1 && prompt.Size.Y >= prompt.GetContentHeight() && panel.Size.Y < 300,
                "长题目未完整换行或沿用了上一题的高度");
            var center = options.GetChild<Button>(1).GetGlobalRect().GetCenter();
            foreach (var pressed in new[] { true, false })
            {
                using var input = new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center, ButtonIndex = MouseButton.Left, Pressed = pressed,
                };
                viewport.PushInput(input, true);
            }
            Check(next.IsCompletedSuccessfully && next.Result == "wait", "点击未选中对应行");
            GD.Print("[choicecheck] 通过，方向键循环、数字直选、长列表滚动、连续提问与点击均正常");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.PrintErr($"[choicecheck] 失败，{error}");
            QuitGame(1);
        }
    }

    private async void BeginInteractCheck()
    {
        var merchant = _npcs.FirstOrDefault(npc => npc.ActorId == "merchandise-dealer-b09d9585");
        if (merchant is null)
        {
            GD.Print("[interactcheck] 营地里没有商人");
            QuitGame(1);
            return;
        }

        var eastOfMerchant = new Vec2(merchant.Node.Position.X + 16f, merchant.Node.Position.Y);
        var spot = _grid.CanStandOnTerrain(eastOfMerchant.X, eastOfMerchant.Y)
            ? eastOfMerchant
            : new Vec2(merchant.Node.Position.X, merchant.Node.Position.Y);
        _session.Moved(spot, "west");
        _player.Position = new Vector2(_position.X, _position.Y);
        UpdateInteraction();

        if (_nearNpc is null)
        {
            GD.Print("[interactcheck] 没选中交互目标");
            QuitGame(1);
            return;
        }

        GD.Print($"[interactcheck] 选中 {_nearNpc.ActorId}（{_nearNpc.CharacterId}）");

        _dialogue.AutoAdvance = true;
        TryInteract();

        await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        GD.Print("[interactcheck] 完成");
        QuitGame();
    }

    private async void BeginNpcFunctionCheck()
    {
        var catalog = _loader.NpcFunctions;
        GD.Print($"[npccheck] 功能表 {catalog.Functions.Length} 条，绑定了 {catalog.Npcs.Count} 个 NPC");

        var arguments = OS.GetCmdlineUserArgs();
        _choice.AutoPick = false;
        var funcIndex = Array.IndexOf(arguments, "--npcfunc");
        if (funcIndex >= 0 && funcIndex + 1 < arguments.Length && int.TryParse(arguments[funcIndex + 1], out var wanted))
        {
            await RunSingleNpcFunctionCheck(wanted);
            return;
        }

        var swordFunction = catalog.ActionOf("npc-39");
        var rewards = swordFunction?.Behavior?.Rewards.Select(range => range.Item).Distinct().ToArray() ?? [];
        var before = rewards.ToDictionary(item => item, item => _bag?.Count(item) ?? 0);
        int Granted() => rewards.Sum(item => (_bag?.Count(item) ?? 0) - before[item]);

        var sword = _npcs.FirstOrDefault(npc =>
            catalog.ActionOf(npc.CharacterId)?.Behavior?.Kind == NpcFunctionBehavior.PullSword);
        if (sword is null)
        {
            GD.Print($"[npccheck] {_map.Id} 里没有可拔的剑，换 --map delos-cave-9172c82a");
            QuitGame(1);
            return;
        }

        var east = new Vec2(sword.Node.Position.X + 16f, sword.Node.Position.Y);
        var spot = _grid.CanStandOnTerrain(east.X, east.Y)
            ? east
            : new Vec2(sword.Node.Position.X, sword.Node.Position.Y);
        _session.Moved(spot, "west");
        _player.Position = new Vector2(_position.X, _position.Y);
        UpdateInteraction();

        if (_nearNpc is null)
        {
            GD.Print("[npccheck] 没选中剑");
            QuitGame(1);
            return;
        }

        GD.Print($"[npccheck] 选中 {_nearNpc.ActorId}（{_nearNpc.CharacterId}）");
        _dialogue.AutoAdvance = true;
        TryInteract();

        await ToSignal(GetTree().CreateTimer(0.9), SceneTreeTimer.SignalName.Timeout);

        var consumed = _session.Props.IsConsumed(_map.Id, sword.EntityId);
        var count = Granted();
        var visible = GodotObject.IsInstanceValid(sword.Node) && sword.Node.Visible;
        GD.Print($"[npccheck] 已消耗={consumed} 新增奖励={count} 剑还看得见={visible}");

        _dialogue.AutoAdvance = true;
        TryInteract();
        await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
        var again = Granted();
        GD.Print($"[npccheck] 再交互一次后累计新增奖励={again}");

        var ok = consumed && count == 1 && !visible && again == 1;
        GD.Print($"[npccheck] {(ok ? "通过" : "失败")}");
        QuitGame(ok ? 0 : 1);
    }

    /// <summary>
    /// 只验一条功能（<c>--npcfunc &lt;编号&gt;</c>）：找到本图挂了它的 NPC，站过去按一次，
    /// 打印交互前后的队伍状态。休息前会先把主角打残，否则看不出变化。
    /// </summary>
    private async Task RunSingleNpcFunctionCheck(int wanted)
    {
        var catalog = _loader.NpcFunctions;
        var function = catalog.Of(wanted);
        var npc = _npcs.FirstOrDefault(candidate =>
            catalog.FunctionsOf(candidate.CharacterId).Any(entry => entry.Index == wanted));
        GD.Print($"[npccheck] 功能 {wanted}（{function?.Name ?? "?"}，" +
                 $"{function?.Behavior?.Kind ?? "未实现"}）");
        if (npc is null)
        {
            GD.Print($"[npccheck] {_map.Id} 上没有挂这个功能的 NPC");
            QuitGame(1);
            return;
        }

        if (wanted == 0 && _party is not null && _hero is not null)
        {
            _autoSaver.Suspend();
            _session.SpendMoney(_session.Money);
            _session.GainMoney(Inn.Price);
            var quarter = Math.Max(1, _hero.Player.MaxHealth / 4);
            _hero.SetHealth(quarter);
            GD.Print($"[npccheck] 先扣血：{quarter}/{_hero.Player.MaxHealth}");
        }

        CompanionMember? fallen = null;
        if (wanted == 39 && _party is not null)
        {
            _autoSaver.Suspend();
            fallen = _party.JoinStory("mercenary-portia");
            SyncAllies();
            fallen.SetHealth(0);
            MarkAlreadyFallen(fallen.Id);
            _session.SpendMoney(_session.Money);
            _session.GainMoney(PartyRevival.Quote(_session).Cost);
            GD.Print($"[npccheck] 上阵 {string.Join(',', _party.ActiveIds)}，{fallen.Id} 血量={fallen.Player.Health}，余额={_session.Money}");
        }

        var east = new Vec2(npc.Node.Position.X + 16f, npc.Node.Position.Y);
        var spot = _grid.CanStandOnTerrain(east.X, east.Y)
            ? east
            : new Vec2(npc.Node.Position.X, npc.Node.Position.Y);
        _session.Moved(spot, "west");
        _player.Position = new Vector2(_position.X, _position.Y);
        UpdateInteraction();
        if (_nearNpc is null)
        {
            GD.Print("[npccheck] 没选中 NPC");
            QuitGame(1);
            return;
        }

        GD.Print($"[npccheck] 选中 {_nearNpc.ActorId}（{_nearNpc.CharacterId}）");
        _dialogue.AutoAdvance = true;
        TryInteract();
        if (wanted == 0 && _hero is not null && Inn.Routes.TryGetValue(_map.Id, out var route))
        {
            var start = _map.Id;
            var cancelled = ChooseNpcAnswer("取消") && _session.Money == Inn.Price &&
                            _hero.Player.Health < _hero.Player.MaxHealth;
            TryInteract();
            var rested = ChooseNpcAnswer("原地休息") && _session.Money == 0 &&
                         _hero.Player.Health == _hero.Player.MaxHealth && _map.Id == start;
            _session.GainMoney(Inn.Price);
            TryInteract();
            var travel = ChooseNpcAnswer($"休息并前往{_loader.LoadMap(route.MapId).Name}");
            for (var i = 0; i < 240 && _loadingWorld; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            travel = travel && _session.Money == 0 && _map.Id == route.MapId && !_loadingWorld;
            GD.Print($"[npccheck] 旅店取消={cancelled}，原地休息={rested}，换图={travel}");
            QuitGame(cancelled && rested && travel ? 0 : 1);
            return;
        }

        if (fallen is not null)
        {
            var fee = _session.Money;
            var cancelled = ChooseNpcAnswer("取消") && _session.Money == fee && fallen.Player.Health == 0;
            TryInteract();
            var confirmed = ChooseNpcAnswer("复活") && _session.Money == 0 && fallen.Player.Health > 0 &&
                            !_fallen.Contains(fallen.Id) && SwitchControl(fallen.Id);
            var ok = cancelled && confirmed;
            GD.Print($"[npccheck] 复活报价 {fee}，取消保留余额={cancelled}，确认扣费并切控={confirmed}");
            QuitGame(ok ? 0 : 1);
            return;
        }
        await ToSignal(GetTree().CreateTimer(0.6), SceneTreeTimer.SignalName.Timeout);

        if (_hero is not null)
            GD.Print($"[npccheck] 交互后主角 血 {_hero.Player.Health}/{_hero.Player.MaxHealth} " +
                     $"魔 {_hero.Player.Mana}/{_hero.Player.MaxMana}");

        var implemented = function?.Behavior is not null;
        GD.Print($"[npccheck] {(implemented ? "通过" : "失败")}");
        QuitGame(implemented ? 0 : 1);
    }

    private bool ChooseNpcAnswer(string text)
    {
        if (!_choice.Visible) return false;
        var button = _choice.FindChildren("*", "Button", owned: false).OfType<Button>()
            .FirstOrDefault(option => option.Text == text);
        if (button is null) return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    private async void BeginCraftCheck()
    {
        var machine = _npcs.FirstOrDefault(npc => IsFusionMachine(npc.ActorId));
        if (machine is null)
        {
            GD.Print($"[craftcheck] {_map.Id} 里没有融合器");
            QuitGame(1);
            return;
        }

        var east = new Vec2(machine.Node.Position.X + 16f, machine.Node.Position.Y);
        var spot = _grid.CanStandOnTerrain(east.X, east.Y)
            ? east
            : new Vec2(machine.Node.Position.X, machine.Node.Position.Y);
        _session.Moved(spot, "west");
        _player.Position = new Vector2(_position.X, _position.Y);
        UpdateInteraction();

        if (_nearNpc is null)
        {
            GD.Print("[craftcheck] 没选中交互目标");
            QuitGame(1);
            return;
        }

        GD.Print($"[craftcheck] 选中 {_nearNpc.ActorId}（{_nearNpc.CharacterId}）");

        // 原版先看任务槽：这个融合器手上刚好有可接的任务，那一下会走对话而不是开合成台。
        // 但融合器挂的是可重复任务，任务一完成就又变回「可接」——只走对话的话合成台永远开不起来，
        // 所以现在说完话会接着把合成页打开。这一条先按真实交互验一遍。
        if (TakesQuestSlot(_nearNpc) && _journal.SlotFor(_nearNpc.ActorId, _nearNpc.CharacterId) is { } offered)
        {
            var autoConfirm = _questPopup?.AutoConfirm ?? false;
            if (_questPopup is not null) _questPopup.AutoConfirm = true; // 无头没人点那颗确认
            TryInteract();
            await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
            if (_questPopup is not null) _questPopup.AutoConfirm = autoConfirm;

            var accepted = _journal.StatusOf(offered.Id) == QuestStatus.Active;
            var openedAfterTalk = _craftPanel is { IsOpen: true };
            GD.Print($"[craftcheck] 可接任务 {offered.Id}：接下={accepted}，说完话就开合成台={openedAfterTalk}");
            if (!accepted) GD.Print("[craftcheck] 问题：点了融合器却没接下任务");
            if (!openedAfterTalk) GD.Print("[craftcheck] 问题：接下任务后合成台没跟着开");

            _craftPanel?.Close();
            UpdateInteraction();
        }

        TryInteract();

        await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
        var opened = _craftPanel is { IsOpen: true };
        GD.Print($"[craftcheck] 合成台{(opened ? "已打开" : "没打开")}");

        if (opened && _craftPanel is { } panel)
        {
            bool Press(string name)
            {
                if (panel.FindChild(name, true, false) is not Button button || button.Disabled ||
                    TopmostControlAt(panel, button.GetGlobalRect().GetCenter()) != button)
                {
                    GD.Print($"[craftcheck] 无法点按 {name}");
                    return false;
                }
                button.EmitSignal(BaseButton.SignalName.Pressed);
                return true;
            }

            var tabs = panel.DebugTabs();
            var usable = tabs.Count == 5 && panel.DebugRecipeList;
            foreach (var (key, label) in tabs)
            {
                usable &= Press($"Category-{key}");
                GD.Print($"[craftcheck] 页签 {key}（{label}）：{panel.DebugRecipeCount(key)} 条");
            }

            // 只有再生药水（小）备齐了材料，原本排第五，应该移到最前。
            _bag.Add("fruit-of-cause", 2);
            usable &= Press("Category-potion");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var recipes = panel.FindChild("Recipes", true, false) as ScrollContainer;
            var potions = _loader.Fusion.OfMenu(FusionCatalog.PotionMenu);
            if (recipes is null || !recipes.GetVScrollBar().Visible) usable = false;
            else
            {
                var readyRecipe = potions.First(recipe => recipe.Materials.Any(m => m.Item == "fruit-of-cause"));
                usable &= panel.FindChild($"Recipe-{readyRecipe.Id}", true, false) is Button first &&
                    first.GetIndex() == 0 && first.FindChildren("*", "Label", true, false).OfType<Label>()
                        .Any(label => label.Text == "可合成 1 份");
                recipes.ScrollVertical = (int)recipes.GetVScrollBar().MaxValue;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var offset = recipes.ScrollVertical;
                usable &= offset > 0 && Press($"Recipe-{potions.Last().Id}") &&
                    !panel.DebugRecipeList && Press("BackToRecipes") && panel.DebugRecipeList;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (panel.FindChild("Recipes", true, false) is ScrollContainer restored)
                {
                    usable &= restored.ScrollVertical == offset;
                    restored.ScrollVertical = 0;
                }
                else usable = false;
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            usable &= Press($"Recipe-{potions.First().Id}");
            usable &= panel.FindChildren("*", "Label", true, false).OfType<Label>()
                .Any(label => label.Text.Contains("还差 3 个"));
            usable &= Press("Material-leaf-of-life") && panel.ModalOpen &&
                panel.FindChildren("*", "Label", true, false).OfType<Label>()
                    .Any(label => label.Text.StartsWith("怪物掉落") && label.Text.Contains(" · ")) &&
                Press("InfoBack") && !panel.ModalOpen;
            if (!usable)
            {
                GD.Print("[craftcheck] 分类、配方滚动或返回按钮检查失败");
                QuitGame(1);
                return;
            }
            GD.Print("[craftcheck] 五类页签、配方列表滚动条与返回按钮通过");
            usable &= panel.FindChild("Craft", true, false) is Button dim && dim.Modulate.A < 1 && Press("Craft");
            GD.Print($"[craftcheck] 合成按钮：{(panel.DebugMessage is { } text ? "提示「" + text.Replace("\n", "") + "」" : "直接出了确认框")}");

            _bag.Add("leaf-of-life", 3);
            panel.DebugPickFirst(FusionCatalog.PotionMenu);
            panel.Begin();
            GD.Print($"[craftcheck] 材料补足后：{(panel.DebugMessage is { } again ? "仍被拒「" + again.Replace("\n", "") + "」" : "出了确认框")}");
            panel.Confirm();
            GD.Print($"[craftcheck] 确认后：生命之叶 {_bag.Count("leaf-of-life")} 份、" +
                     $"恢复药水（小）{_bag.Count("healing-potion-s")} 瓶");

            _bag.Add("leaf-of-life", 6);
            panel.DebugPickFirst(FusionCatalog.PotionMenu);
            var beforeBatch = _bag.Count("healing-potion-s");
            usable &= Press("BatchPlus") && Press("BatchMinus") && Press("BatchMax") &&
                panel.FindChild("BatchMax", true, false) is Button { Disabled: true };
            GD.Print($"[craftcheck] 批量 ×2 按钮={usable}");
            usable &= panel.FindChild("ProductStock", true, false) is Label preview &&
                preview.Text == $"持有 {beforeBatch}    合成后 {beforeBatch + 2}" &&
                panel.FindChild("CraftCount", true, false) is Label { Text: "合成 ×2" } &&
                panel.FindChild("Craft", true, false) is Button ready && ready.Modulate.A == 1 && Press("Craft");
            GD.Print($"[craftcheck] 批量合成：{(panel.DebugMessage is { } limit ? "被拒「" + limit.Replace("\n", "") + "」" : "出了确认框")}");
            panel.Confirm();
            GD.Print($"[craftcheck] 批量后：生命之叶 {_bag.Count("leaf-of-life")} 份、" +
                     $"恢复药水（小）{_bag.Count("healing-potion-s")} 瓶");

            usable &= _bag.Count("healing-potion-s") == beforeBatch + 2 &&
                panel.FindChild("StockChange", true, false) is Label stock &&
                stock.Text == $"持有  {beforeBatch} → {beforeBatch + 2}" && !panel.ModalOpen;
            _bag.Add("dagger", 2);
            var originalOrder = _bag.AllCells.Select(entry => entry?.Id).ToArray();
            usable &= Press("Category-chaos");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            usable &= Press("Material-magic-branch") && panel.ModalOpen;
            panel.Escape();
            usable &= panel.DebugChaosList && !panel.ModalOpen &&
                Press($"Recipe-{CraftingCatalog.ChaosTier}") && Press("NextTarget");
            usable &= panel.FindChild($"BagEntry-{panel.DebugTarget}", true, false) is Button firstGear &&
                firstGear.Position == Vector2.Zero && originalOrder.SequenceEqual(_bag.AllCells.Select(entry => entry?.Id));
            var beforeCycle = panel.DebugTarget;
            var moved = Press("NextTarget") && beforeCycle is not null && beforeCycle != panel.DebugTarget;
            if (!usable || !moved)
            {
                GD.Print("[craftcheck] 批量或切换装备失败");
                QuitGame(1);
                return;
            }
            GD.Print($"[craftcheck] 目标切换：候选 {panel.DebugTargetCount()} 件，" +
                     $"切一次={moved}，{beforeCycle} → {panel.DebugTarget}");

            foreach (var material in _loader.Crafting.Operations[CraftingCatalog.ChaosTier].Materials)
                _bag.Add(material.Item, material.Quantity);
            var equipmentId = panel.DebugTarget;
            panel.Begin();
            panel.Confirm();
            var percent = equipmentId is null ? null : _bag.Get(equipmentId)?.Numbers?.Chaos?.ValuePercent;
            var compared = percent is not null && panel.ModalOpen &&
                panel.FindChild("EquipmentResult", true, false) is Control result &&
                result.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text == $"{percent}%") &&
                result.FindChild("Change-属性倍率", true, false) is Label change &&
                change.Text == (percent == 100 ? "—" : $"{percent - 100:+0;-0} 个百分点") &&
                Press("InfoBack") && !panel.ModalOpen;
            GD.Print($"[craftcheck] 混沌改造结果与装备实际倍率一致，返回可用={compared}");
            if (!compared)
            {
                QuitGame(1);
                return;
            }

            var socket = _loader.Fusion.OfMenu(FusionCatalog.SocketMenu).Single();
            foreach (var material in socket.Materials) _bag.Add(material.Item, material.Quantity);
            var blank = _bag.PrepareDrop("dagger");
            if (blank.Numbers is { } numbers) numbers.Sockets = 0;
            _bag.ReceiveDrop(blank);
            panel.Choose(FusionCatalog.SocketMenu);
            var quoted = panel.DebugQuote();
            var socketId = panel.DebugTarget;
            panel.Confirm();
            var holes = socketId is null ? null : _bag.Get(socketId)?.Numbers?.Sockets;
            var socketShown = quoted && holes is > 0 &&
                panel.FindChild("EquipmentResult", true, false) is Control socketResult &&
                socketResult.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text == holes.ToString()) &&
                socketResult.FindChild("Change-宝石孔", true, false) is Label added && added.Text == $"+{holes}";
            panel.Escape();
            GD.Print($"[craftcheck] 宝石孔结果显示与实际孔数一致={socketShown}");
            if (!socketShown || panel.ModalOpen || !panel.IsOpen)
            {
                QuitGame(1);
                return;
            }

            // 右上角那个叉：走的是菜单页共用的关闭入口，融合器也必须被关掉。
            CloseOpenMenuPage();
            GD.Print($"[craftcheck] 点关闭钮后合成台{(_craftPanel is { IsOpen: true } ? "仍开着（错）" : "已关掉")}");
        }

        var closed = _craftPanel is not { IsOpen: true };
        QuitGame(opened && closed ? 0 : 1);
    }
}
