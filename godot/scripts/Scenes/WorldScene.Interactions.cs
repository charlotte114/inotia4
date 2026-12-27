using System;
using System.Collections.Generic;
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
    private void UpdateInteraction()
    {
        _nearNpc = null;
        if (_storyPlaying) return;

        var controlled = ControlPosition;
        MapNpc? best = null;
        var bestDistance = float.MaxValue;
        var bestRank = 2;

        foreach (var npc in _npcs)
        {
            var target = new Vec2(npc.Node.Position.X, npc.Node.Position.Y);
            var reachable = npc.ChestKind is not null
                ? ChestReach.NearInteractable(controlled, target)
                : ChestReach.NearInteractive(controlled, target, npc.Definition.Collision);
            if (!reachable) continue;
            if (!npc.Node.Visible) continue;
            if (npc.ChestKind is not null &&
                _session.Chests.IsOpened(_map.Id, npc.EntityId, npc.OneTime)) continue;
            if (npc.Spring && _session.Springs.IsEmpty(_map.Id, npc.EntityId)) continue;
            if (_session.Props.IsConsumed(_map.Id, npc.EntityId)) continue;

            var distance = MathF.Abs(target.X - controlled.X) + MathF.Abs(target.Y - controlled.Y);
            var slot = _journal.SlotFor(npc.ActorId, npc.CharacterId);
            // 既没有任务可谈、也没有任何交互理由的物件直接跳过：火把、尸体、柴堆、
            // 门板这类装饰物以前也会顶掉真正的目标，交互还只回一句「一路小心。」，
            // 战斗中这一下误触直接把攻击键吃掉。
            if (slot is null && !HasInteractionContent(npc)) continue;

            var rank = slot is null ? 1 : 0;
            if (rank > 0 && npc.Objective is not null) rank = 0;
            if (distance >= bestDistance && (distance != bestDistance || rank >= bestRank)) continue;

            best = npc;
            bestDistance = distance;
            bestRank = rank;
        }

        _nearNpc = best;
    }

    private async void TryInteract()
    {
        if (_storyPlaying || _nearNpc is not { } npc) return;

        // 宝箱：原版走的是攻击键那条 <c>interact()</c>——必须正面朝着目标才开得开，
        // 没朝着就是一下普攻（这里没有普攻，所以直接不开）。
        if (npc.ChestKind is { } chestKind)
        {
            var facing = ControlledNode().Facing;
            if (!ChestReach.FacesTarget(ControlPosition, facing,
                    new Vec2(npc.Node.Position.X, npc.Node.Position.Y)))
                return;
            OpenChest(npc, chestKind);
            return;
        }

        if (npc.Spring)
        {
            var facing = ControlledNode().Facing;
            if (!ChestReach.FacesTarget(ControlPosition, facing,
                    new Vec2(npc.Node.Position.X, npc.Node.Position.Y)))
                return;
            DrinkSpring(npc);
            return;
        }

        if (IsFusionMachine(npc.ActorId) && !TakesQuestSlot(npc))
        {
            OpenCrafting(npc.ActorId);
            return;
        }

        if (_loader.Shops.Shops.ContainsKey(npc.ActorId) && npc.Objective is null && !TakesQuestSlot(npc))
        {
            OpenShop(npc.ActorId);
            return;
        }

        await InteractNpcAsync(npc);

        if (IsFusionMachine(npc.ActorId) && _craftPanel is not { IsOpen: true })
            OpenCrafting(npc.ActorId);
    }

    private async Task InteractNpcAsync(MapNpc npc)
    {
        var readyBefore = _journal.Entries
            .Where(pair => pair.Value == QuestStatus.Ready).Select(pair => pair.Key).ToHashSet();
        if (_session.Interact(npc.ActorId, npc.EntityId, npc.CharacterId))
        {
            // 捕捉计数后规则层已移除这个实例，同步清掉地图上的节点和交互焦点。
            if (_session.StoryWorld.Entity(npc.EntityId)?.Removed == true)
                ToggleStoryEntity(new ToggleEntityCommand("remove", npc.EntityId));

            foreach (var questId in _journal.Entries
                         .Where(pair => pair.Value == QuestStatus.Ready && !readyBefore.Contains(pair.Key))
                         .Select(pair => pair.Key))
                GD.Print($"[quest] {questId} 目标达成，可以回去了");
        }

        var actor = _loader.World.Actors.TryGetValue(npc.ActorId, out var definition) ? definition : null;

        if (!TakesQuestSlot(npc) && _loader.NpcFunctions.ActionOf(npc.CharacterId) is { } function)
        {
            await RunNpcFunction(npc, function, actor?.Name ?? npc.ActorId);
            return;
        }

        var plan = NpcInteraction.Interact(
            _loader.Campaign, _journal, npc.ActorId, npc.CharacterId,
            hint: npc.Hint, description: actor?.Description);

        var speaker = actor?.Name is { Length: > 0 } name ? name : npc.ActorId;
        GD.Print($"[interact] {speaker}：{plan.Kind}{(plan.QuestId.Length > 0 ? $"（{plan.QuestId}）" : string.Empty)}");

        switch (plan.Kind)
        {
            case InteractionPlan.PlanKind.Idle:
                await _dialogue.ShowAsync(speaker, plan.Text!, screen: false);
                _dialogue.Close();
                return;

            case InteractionPlan.PlanKind.PlayScript:
                PlayStory(plan.ScriptId!);
                return;

            case InteractionPlan.PlanKind.Accept:
            {
                var quest = _loader.Campaign.FindQuest(plan.QuestId)!;
                if (!QuestRules.Accept(_loader.Campaign, _journal, _bag, plan.QuestId))
                {
                    ShowHudNotice(_journal.LastRejection ?? "当前无法接取这个任务。");
                    return;
                }
                _audio?.Ui("questStart");
                if (quest.OnAcceptItems.Length > 0)
                    GD.Print($"[quest] 发放任务物品：{string.Join("，", quest.OnAcceptItems.Select(i => $"{i.Item}×{i.Quantity}"))}");
                await _questPopup.ShowAsync(quest, "start");
                return;
            }

            case InteractionPlan.PlanKind.Complete:
            {
                var quest = _loader.Campaign.FindQuest(plan.QuestId)!;
                var receipt = NpcInteraction.Settle(_loader.Campaign, _journal, plan.QuestId);
                if (receipt is null)
                {
                    // 目标集齐但交付物品不足——理论上不该发生，兜底说一句进度话。
                    await _dialogue.ShowAsync(speaker, quest.ProgressText ?? "东西没带齐吧？", screen: false);
                    _dialogue.Close();
                    return;
                }

                _audio?.Ui("questComplete");
                await _questPopup.ShowAsync(quest, "complete", receipt);
                return;
            }

            case InteractionPlan.PlanKind.Progress:
                await _dialogue.ShowAsync(speaker, plan.Text ?? "加油。", screen: false);
                _dialogue.Close();
                return;
        }
    }

    /// <summary>
    /// 按功能编号跑一次交互。原版在 <c>NPCSYSTEM_MakeFunctionList</c> 排出功能列表后逐条分派；
    /// 这里只认内容里配了 behavior 的那几条——没配的行为在加载时就已经被拦下，
    /// 所以走到这里的 <see cref="NpcFunction.Behavior"/> 一定不为空。
    /// </summary>
    private Task RunNpcFunction(MapNpc npc, NpcFunction function, string speaker) =>
        function.Behavior?.Kind switch
        {
            NpcFunctionBehavior.PullSword => PullSwordAsync(npc, function, speaker),
            NpcFunctionBehavior.Rest => RestAtInnAsync(speaker),
            NpcFunctionBehavior.Revive => ReviveCompanionsAsync(speaker),
            _ => Task.CompletedTask,
        };

    private async Task PullSwordAsync(MapNpc npc, NpcFunction function, string speaker)
    {
        if (!CanControl() || !npc.Node.Visible) return;
        if (_session.Props.IsConsumed(_map.Id, npc.EntityId)) return;

        var position = new Vec2(npc.Node.Position.X, npc.Node.Position.Y);
        if (!ChestReach.CanReach(ControlPosition, position)) return;

        await _dialogue.ShowAsync(speaker, function.Name, screen: false);
        _dialogue.Close();

        if (!GodotObject.IsInstanceValid(npc.Node) || !npc.Node.Visible) return;
        string? item;
        try
        {
            item = PropVisits.PullSword(_session, npc.EntityId, function,
                () => _random.Next(1, NpcFunctionCatalog.SwordRollMax + 1));
        }
        catch (InvalidOperationException error)
        {
            ShowHudNotice(error.Message);
            return;
        }
        if (item is null) return;

        var itemName = _loader.Items.Items.TryGetValue(item, out var definition) ? definition.Name : item;
        _audio?.Ui("chestOpen");
        ShowHudNotice($"拔剑获得{itemName}");

        _npcs.Remove(npc);
        _nearNpc = null;
        var tween = CreateTween();
        tween.TweenProperty(npc.Node, "modulate:a", 0f, ChestVisits.OpenMs / 1000f);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(npc.Node)) npc.Node.Visible = false;
        }));

        GD.Print($"[npc] {npc.EntityId}（{function.Name}）：获得 {itemName}（{item}）");
    }

    private async Task RestAtInnAsync(string speaker)
    {
        if (!CanControl() || _party is null) return;
        if (_session.Money < Inn.Price)
        {
            ShowHudNotice($"住宿需要 {Inn.Price} 铜，金币不足。");
            return;
        }

        var origin = _map.Id;
        var options = new List<(string Label, string Value)> { ("原地休息", "rest") };
        var destination = Inn.Routes.GetValueOrDefault(origin);
        if (destination is not null)
            options.Add(($"休息并前往{_loader.LoadMap(destination.MapId).Name}", "travel"));
        options.Add(("取消", "cancel"));
        var choice = await _choice.AskAsync($"{speaker}　住宿 {Inn.Price} 铜，恢复全队体力和魔力。", options);
        if (choice is not ("rest" or "travel") || !CanControl() || _map.Id != origin) return;

        var travel = choice == "travel" && destination is not null;
        var fallen = PartyRevival.Quote(_session).MemberIds;
        try
        {
            if (Inn.Rest(_session, travel) == 0 && !travel)
            {
                ShowHudNotice("队伍状态已满，未收取费用。");
                return;
            }
        }
        catch (InvalidOperationException error)
        {
            ShowHudNotice(error.Message);
            return;
        }

        foreach (var id in fallen) ReviveMember(id);
        SyncControlled();
        _audio?.Ui("heal");
        if (travel && destination is not null)
            LoadMapWithTransition(destination.MapId, destination.Position, destination.Facing, "休息后前往");
        else
            ShowHudNotice($"全队体力与魔力恢复，花费 {Inn.Price} 铜。");
    }

    private async Task ReviveCompanionsAsync(string speaker)
    {
        if (!CanControl() || _party is null || _party.LivingIds.Count == 0) return;

        var quote = PartyRevival.Quote(_session);
        if (quote.MemberIds.Count == 0)
        {
            await _dialogue.ShowAsync(speaker, "队伍里没有倒下的同伴。", screen: false);
            _dialogue.Close();
            return;
        }

        if (_session.Money < quote.Cost)
        {
            ShowHudNotice($"复活需要 {quote.Cost} 铜，金币不足。");
            return;
        }

        var answer = await _choice.AskAsync(
            $"花费 {quote.Cost} 铜复活 {quote.MemberIds.Count} 名倒下的队员？",
            [("复活", "yes"), ("取消", "no")]);
        if (answer != "yes" || !CanControl()) return;
        var current = PartyRevival.Quote(_session);
        if (quote.Cost != current.Cost || !quote.MemberIds.SequenceEqual(current.MemberIds))
        {
            ShowHudNotice("队伍状态已变化，请重新确认。");
            return;
        }

        try
        {
            RevivePartyAtHealer();
            ShowHudNotice($"{quote.MemberIds.Count} 名队员复活，花费 {quote.Cost} 铜。");
        }
        catch (InvalidOperationException error)
        {
            ShowHudNotice(error.Message);
        }
    }

    private void OpenChest(MapNpc chest, string kind)
    {
        if (!CanControl() || !chest.Node.Visible) return;

        var position = new Vec2(chest.Node.Position.X, chest.Node.Position.Y);
        if (!ChestReach.CanReach(ControlPosition, position)) return;

        var map = _map;
        var level = map.ChestLevel ?? (map.LootLevel > 0 ? map.LootLevel : 1);
        var pity = _loader.Drops.Pity;
        var equipmentBonus = pity is null ? 0 : _session.LootPity.ChestEquipmentBonus(kind, pity);

        var result = _session.Chests.Open(map.Id, chest.EntityId, position, () =>
        {
            var rolled = Drops.RollChestLoot(_loader.Drops, _loader.Stats, kind, level, _hero?.Level ?? 1,
                _random.NextDouble, GroupDropModifiers(), equipmentBonus);
            _session.LootPity.RecordChest(kind,
                rolled.Rewards.Any(reward => reward is Drops.DropReward.ItemDrop { Roll: not null }));
            return rolled;
        }, chest.OneTime);
        if (result is null) return;

        _audio?.Ui("chestOpen");

        _npcs.Remove(chest);
        _nearNpc = null;

        SpawnLoot(position.X, position.Y, result.Rewards);
        SyncMapEnemies("宝箱怪");

        var tween = CreateTween();
        tween.TweenProperty(chest.Node, "modulate:a", 0f, ChestVisits.OpenMs / 1000f);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(chest.Node)) chest.Node.Visible = false;
        }));

        GD.Print($"[chest] {chest.EntityId}（{kind}，{level} 级）：{result.Rewards.Count} 份奖励，" +
                 $"{result.Enemies.Count} 只宝箱怪");
    }

    private MapEntity RollSpringActor(MapEntity entity)
    {
        if (!entity.Spring) return entity;
        var level = _session.Hero?.Level ?? 1;
        var spring = SpringRoll.Roll(_loader.Springs, level, _random.NextDouble);
        return entity.WithActor(spring.Id);
    }

    private void DrinkSpring(MapNpc spring)
    {
        if (!spring.Node.Visible) return;
        var position = new Vec2(spring.Node.Position.X, spring.Node.Position.Y);
        if (!ChestReach.CanReach(ControlPosition, position)) return;

        var effect = SpringRoll.RollEffect(_loader.Springs, spring.ActorId, _random.NextDouble);
        var hero = _session.Hero;

        switch (effect.Kind)
        {
            case "buff":
                // 原版效果类型 4 直接建 buff，不经过技能或命中，所以作用在当前操控成员身上。
                if (effect.Buff is { } buff) ApplySpringBuff(buff);
                break;
            case "heal":
                if (hero is not null)
                {
                    var player = hero.Player;
                    hero.SetHealth(player.Health +
                                   (int)Math.Floor(player.MaxHealth * (effect.Percent ?? 0) / 100.0 + 0.5));
                }
                break;
            case "heal-mana":
                if (hero is not null)
                {
                    var player = hero.Player;
                    hero.SetMana(player.Mana +
                                 (int)Math.Floor(player.MaxMana * (effect.Percent ?? 0) / 100.0 + 0.5));
                }
                break;
            case "skill-point":
                hero?.GrantSkillPoint();
                break;
            case "spawn":
                if (effect.Enemy is { } enemy)
                    _session.Chests.SpawnEnemy(_map.Id, spring.EntityId, enemy, position);
                break;
        }

        _audio?.Ui("heal");
        ShowHudNotice(effect.Text);

        _session.Springs.Drain(_map.Id, spring.EntityId);
        DrainSpringActor(spring);
        if (_nearNpc == spring) _nearNpc = null;
        SyncMapEnemies("泉水");
        GD.Print($"[spring] {spring.EntityId}（{spring.ActorId}）：{effect.Kind} {effect.Text}");
    }

    /// <summary>
    /// 泉水喝过就空了。公共尾把泉水对象改写成水井（npc 38）再重算外观：
    /// 水井用的是没有液体的那张图，而且它没有 NPC 功能，所以再交互不会有效果也不提示。
    /// </summary>
    private void DrainSpringActor(MapNpc spring)
    {
        var empty = _loader.Springs.Empty;
        if (!_loader.World.Actors.TryGetValue(empty, out var definition))
            throw new InvalidOperationException($"泉水缺少喝空后的外观：{empty}");
        spring.Node.Setup(definition, _mapLease!, "south", false);
    }

    private bool ApplySpringBuff(string key)
    {
        var effect = BattleContent.StatusAttackBuffs?.GetValueOrDefault(key);
        if (effect is null) return false;
        return ApplyActorBuff(PlayerCombatId, key, 0, effect, PlayerCombatId);
    }
}
