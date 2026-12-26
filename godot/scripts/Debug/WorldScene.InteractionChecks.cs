using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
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
            GD.Print($"[craftcheck] 进来时菜单列表{(panel.DebugMenuOpen ? "开着" : "没开")}");
            foreach (var (key, label) in panel.DebugTabs())
                GD.Print($"[craftcheck] 页签 {key}（{label}）：{panel.DebugRecipeCount(key)} 条");

            var picked = panel.DebugPickFirst(FusionCatalog.PotionMenu);
            GD.Print($"[craftcheck] 药水页选中 {picked ?? "（没有配方）"}，菜单列表{(panel.DebugMenuOpen ? "仍开着" : "已收起")}");
            panel.Begin();
            GD.Print($"[craftcheck] 组合按钮：{(panel.DebugMessage is { } text ? "提示「" + text.Replace("\n", "") + "」" : "直接出了确认框")}");

            _bag.Add("leaf-of-life", 3);
            panel.DebugPickFirst(FusionCatalog.PotionMenu);
            panel.Begin();
            GD.Print($"[craftcheck] 材料补足后：{(panel.DebugMessage is { } again ? "仍被拒「" + again.Replace("\n", "") + "」" : "出了确认框")}");
            panel.Confirm();
            GD.Print($"[craftcheck] 确认后：生命之叶 {_bag.Count("leaf-of-life")} 份、" +
                     $"恢复药水（小）{_bag.Count("healing-potion-s")} 瓶");

            _bag.Add("leaf-of-life", 6);
            panel.DebugPickFirst(FusionCatalog.PotionMenu);
            GD.Print($"[craftcheck] 批量 ×2 摆位={panel.DebugBatch(2)}");
            panel.Begin();
            GD.Print($"[craftcheck] 批量组合：{(panel.DebugMessage is { } limit ? "被拒「" + limit.Replace("\n", "") + "」" : "出了确认框")}");
            panel.Confirm();
            GD.Print($"[craftcheck] 批量后：生命之叶 {_bag.Count("leaf-of-life")} 份、" +
                     $"恢复药水（小）{_bag.Count("healing-potion-s")} 瓶");

            _bag.Add("dagger", 2);
            panel.Choose(FusionCatalog.ChaosMenu);
            panel.PickTier(CraftingCatalog.ChaosTier);
            panel.DebugSelect();
            var beforeCycle = panel.DebugTarget;
            var moved = panel.DebugCycleTarget(1);
            GD.Print($"[craftcheck] 目标切换：候选 {panel.DebugTargetCount()} 件，" +
                     $"切一次={moved}，{beforeCycle} → {panel.DebugTarget}");

            // 右上角那个叉：走的是菜单页共用的关闭入口，融合器也必须被关掉。
            CloseOpenMenuPage();
            GD.Print($"[craftcheck] 点关闭钮后合成台{(_craftPanel is { IsOpen: true } ? "仍开着（错）" : "已关掉")}");
        }

        var closed = _craftPanel is not { IsOpen: true };
        QuitGame(opened && closed ? 0 : 1);
    }
}
