using System;
using System.Linq;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    // 这些检查需要特定事件或活着的敌人。指定 --map 时仍以指定地图为准。
    private static string? StartupCheckMap(string[] arguments)
    {
        if (arguments.Contains("--controlcheck")) return "leap-gate-district-a474941a";
        if (arguments.Any(arg => arg is "--memberbarcheck" or "--attackanimcheck" or "--attackcyclecheck" or "--frenzycheck"))
            return "training-dungeon-two";
        return null;
    }

    // 自检用例里有些只安排后续的动作，有些要直接接管本次启动。
    private bool RunStartupChecks(string[] arguments)
    {
        if (arguments.Contains("--playthroughcheck")) BeginPlaythroughCheck();
        if (Array.IndexOf(arguments, "--audiocheck") >= 0 && GetParent() is Main main)
        {
            _autoSaver.Suspend();
            main.CheckAudio();
            return true;
        }
        if (arguments.Contains("--landingcheck"))
        {
            BeginLandingCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--exitcheck") >= 0) BeginExitCheck();
        if (Array.IndexOf(arguments, "--interactcheck") >= 0) BeginInteractCheck();
        if (arguments.Contains("--choicecheck"))
        {
            BeginChoiceCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--questcheck") >= 0)
        {
            BeginQuestCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--npccheck") >= 0) BeginNpcFunctionCheck();
        if (Array.IndexOf(arguments, "--allycheck") >= 0) BeginAllyCheck();
        if (Array.IndexOf(arguments, "--allyspacecheck") >= 0) BeginAllySpaceCheck();
        if (Array.IndexOf(arguments, "--settlecheck") >= 0) BeginSettleCheck();
        if (Array.IndexOf(arguments, "--overheadcheck") >= 0)
        {
            BeginOverheadCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--soundcheck") >= 0) BeginSoundCheck();
        if (Array.IndexOf(arguments, "--defercheck") >= 0) BeginDeferCheck();
        if (Array.IndexOf(arguments, "--portraitcheck") >= 0) BeginPortraitCheck();
        if (Array.IndexOf(arguments, "--cinematiccheck") >= 0) BeginCinematicCheck();
        if (Array.IndexOf(arguments, "--buffcheck") >= 0) BeginBuffCheck();
        if (Array.IndexOf(arguments, "--placementcheck") >= 0) BeginPlacementCheck();
        if (Array.IndexOf(arguments, "--savecheck") >= 0) BeginSaveCheck();
        if (Array.IndexOf(arguments, "--restorecheck") >= 0) BeginRestoreCheck();
        if (Array.IndexOf(arguments, "--titleloadcheck") >= 0 && TitleResume is null && TitleNewSlot is null)
            BeginTitleLoadCheck();
        if (Array.IndexOf(arguments, "--switchcheck") >= 0) BeginSwitchCheck();
        if (Array.IndexOf(arguments, "--storyblockcheck") >= 0) BeginStoryBlockCheck();
        if (Array.IndexOf(arguments, "--popupcheck") >= 0) BeginPopupCheck();
        if (Array.IndexOf(arguments, "--popupshot") >= 0) BeginPopupShot();
        if (Array.IndexOf(arguments, "--controlcheck") >= 0) BeginControlCheck();
        if (Array.IndexOf(arguments, "--memberbarcheck") >= 0) BeginMemberBarCheck();
        if (Array.IndexOf(arguments, "--recoverycheck") >= 0) BeginRecoveryCheck();
        if (Array.IndexOf(arguments, "--nearcheck") >= 0) BeginNearCheck();
        if (Array.IndexOf(arguments, "--speedcheck") >= 0) BeginSpeedCheck();
        if (Array.IndexOf(arguments, "--sprintcheck") >= 0) BeginSprintCheck();
        if (Array.IndexOf(arguments, "--closecheck") >= 0) BeginCloseCheck();
        if (Array.IndexOf(arguments, "--backcheck") >= 0) BeginBackCheck();
        if (Array.IndexOf(arguments, "--unpackcheck") >= 0) BeginUnpackCheck();
        var texCheck = Array.IndexOf(arguments, "--texcheck");
        if (texCheck >= 0)
        {
            var frames = 0;
            if (texCheck + 1 < arguments.Length) int.TryParse(arguments[texCheck + 1], out frames);
            BeginTexCheck(frames);
        }
        var effectShot = Array.IndexOf(arguments, "--effectshot");
        if (effectShot >= 0)
            BeginEffectShot(effectShot + 1 < arguments.Length ? arguments[effectShot + 1] : "hellsword-swing");
        if (Array.IndexOf(arguments, "--quickcheck") >= 0) BeginQuickCheck();
        if (Array.IndexOf(arguments, "--quicksavecheck") >= 0) BeginQuickSaveCheck();
        if (Array.IndexOf(arguments, "--transfercheck") >= 0) BeginSaveTransferCheck();
        if (Array.IndexOf(arguments, "--warpcheck") >= 0) BeginWarpCheck();
        if (Array.IndexOf(arguments, "--pagecheck") >= 0) BeginPageCheck();
        if (Array.IndexOf(arguments, "--resumecheck") >= 0) BeginResumeCheck();
        if (Array.IndexOf(arguments, "--triggercheck") >= 0) BeginTriggerCheck();
        if (Array.IndexOf(arguments, "--storyflowcheck") >= 0) BeginStoryFlowCheck();
        if (Array.IndexOf(arguments, "--exitdiagnose") >= 0) BeginExitDiagnose();
        if (Array.IndexOf(arguments, "--loadingshot") >= 0)
            _loading?.Show("正在前往新的地方…");
        if (Array.IndexOf(arguments, "--transitionshot") >= 0)
        {
            var transitionShot = Array.IndexOf(arguments, "--transitionshot");
            var shotTitle = transitionShot + 1 < arguments.Length && !arguments[transitionShot + 1].StartsWith("--")
                ? arguments[transitionShot + 1]
                : _map?.Name ?? string.Empty;
            _transition?.Preview(shotTitle, arguments.Contains("--wings"));
        }
        if (Array.IndexOf(arguments, "--transitioncheck") >= 0) BeginTransitionCheck();
        if (Array.IndexOf(arguments, "--craftcheck") >= 0) BeginCraftCheck();
        if (Array.IndexOf(arguments, "--chestcheck") >= 0) BeginChestCheck();
        if (Array.IndexOf(arguments, "--storycheck") >= 0) BeginStoryCheck();
        if (Array.IndexOf(arguments, "--encountercheck") >= 0) BeginEncounterCheck();
        if (Array.IndexOf(arguments, "--encounterrecover") >= 0) BeginEncounterRecover();
        if (Array.IndexOf(arguments, "--actorremovecheck") >= 0) BeginActorRemoveCheck();
        if (Array.IndexOf(arguments, "--flighteffectcheck") >= 0) RunFlightEffectCheck();
        if (Array.IndexOf(arguments, "--basicvariantcheck") >= 0) RunBasicVariantCheck();
        var encounterPlay = Array.IndexOf(arguments, "--encounterplay");
        if (encounterPlay >= 0 && encounterPlay + 1 < arguments.Length)
            BeginEncounterPlay(arguments[encounterPlay + 1]);
        if (Array.IndexOf(arguments, "--enemycheck") >= 0) BeginEnemyCheck();
        if (Array.IndexOf(arguments, "--bagpagecheck") >= 0) BeginBagPageCheck();
        if (Array.IndexOf(arguments, "--gearcheck") >= 0) BeginGearCheck();
        if (Array.IndexOf(arguments, "--targetcheck") >= 0) BeginTargetCheck();
        if (Array.IndexOf(arguments, "--menucostcheck") >= 0)
        {
            BeginMenuCostCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--guidecheck") >= 0)
        {
            BeginGuideCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--weathercheck") >= 0)
        {
            BeginWeatherCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--settingscheck") >= 0) BeginSettingsCheck();
        if (Array.IndexOf(arguments, "--assistcheck") >= 0)
        {
            BeginAssistCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--skillcheck") >= 0) RunSkillCheck();
        if (Array.IndexOf(arguments, "--skillmembercheck") >= 0) BeginSkillMemberCheck();
        if (Array.IndexOf(arguments, "--presetcheck") >= 0) BeginShortcutPresetCheck();
        if (Array.IndexOf(arguments, "--skillplaycheck") >= 0)
        {
            BeginSkillPlayCheck();
            return true;
        }
        if (Array.IndexOf(arguments, "--enemycastcheck") >= 0) BeginEnemyCastCheck();
        if (Array.IndexOf(arguments, "--conditioncheck") >= 0) RunConditionCheck();
        if (Array.IndexOf(arguments, "--reactioncheck") >= 0) RunReactionCheck();
        if (Array.IndexOf(arguments, "--layercheck") >= 0) RunLayerCheck();
        if (Array.IndexOf(arguments, "--turncheck") >= 0) RunTurnCheck();
        if (Array.IndexOf(arguments, "--pickupcheck") >= 0) RunPickupCheck();
        if (Array.IndexOf(arguments, "--flightcheck") >= 0) RunFlightCheck();
        if (Array.IndexOf(arguments, "--noticecheck") >= 0) RunNoticeCheck();
        if (Array.IndexOf(arguments, "--colorcheck") >= 0) RunColorCheck();
        if (Array.IndexOf(arguments, "--wardrobecheck") >= 0) RunWardrobeCheck();
        if (Array.IndexOf(arguments, "--stageoutfit") >= 0) RunStageOutfitCheck();
        if (Array.IndexOf(arguments, "--objectcheck") >= 0) RunWorldObjectCheck();
        if (Array.IndexOf(arguments, "--attackcheck") >= 0) BeginPlayerAttackCheck();
        var soak = Array.IndexOf(arguments, "--combatsoak");
        if (soak >= 0)
        {
            BeginCombatSoak(soak + 1 < arguments.Length && int.TryParse(arguments[soak + 1], out var duration)
                ? duration : 600);
            return true;
        }
        if (Array.IndexOf(arguments, "--attackrepeatcheck") >= 0) BeginAttackRepeatCheck();
        if (Array.IndexOf(arguments, "--attackanimcheck") >= 0) BeginAttackAnimCheck();
        if (Array.IndexOf(arguments, "--attackcyclecheck") >= 0) BeginAttackCycleCheck();
        if (Array.IndexOf(arguments, "--frenzycheck") >= 0) BeginFrenzyCheck();
        if (Array.IndexOf(arguments, "--attackshot") >= 0) BeginAttackShot();
        if (Array.IndexOf(arguments, "--dualcheck") >= 0) BeginDualCheck();
        if (Array.IndexOf(arguments, "--bannercheck") >= 0) BeginNameBannerCheck();
        if (Array.IndexOf(arguments, "--receiptcheck") >= 0) BeginReceiptCheck();
        if (Array.IndexOf(arguments, "--interpcheck") >= 0) BeginInterpCheck();
        if (Array.IndexOf(arguments, "--cooldowncheck") >= 0) BeginCooldownCheck();
        if (Array.IndexOf(arguments, "--cooldownshot") >= 0) BeginCooldownShot();
        if (Array.IndexOf(arguments, "--defeatcheck") >= 0) BeginDefeatCheck();
        if (Array.IndexOf(arguments, "--lampcheck") >= 0) BeginLampCheck();
        if (Array.IndexOf(arguments, "--scrollcheck") >= 0) BeginScrollCheck();

        if (Array.IndexOf(arguments, "--bag") >= 0)
        {
            ToggleBag();
            if (Array.IndexOf(arguments, "--bagselect") >= 0 && _bag.Entries.Count > 0)
                _bagPanel?.SelectById(_bag.Entries[0].Id);

            // --bagpage <n>：塞够三页物品后翻到第 n 页（0 起），配 --shot 核对翻页条版面。
            // 必须用**不可堆叠**的物品：可堆叠的 36 瓶药水会全堆进同一格，页数仍是一页。
            var pageIndex = Array.IndexOf(arguments, "--bagpage");
            if (pageIndex >= 0 && pageIndex + 1 < arguments.Length &&
                int.TryParse(arguments[pageIndex + 1], out var wantedPage))
            {
                var sample = _loader.Items.Items
                    .FirstOrDefault(pair => pair.Value.Category == "equipment" && !pair.Value.Stackable);
                if (sample.Key is null) GD.PushWarning("[bagpage] 内容里找不到不可堆叠的物品");
                else
                    for (var index = 0; index < InventoryPaging.PageSize * 3; index += 1)
                        _bag.Add(sample.Key, 1);

                for (var turn = 0; turn < wantedPage; turn += 1) _bagPanel?.DebugTurnPage(1);
                GD.Print($"[bagpage] {_bagPanel?.DebugPageLabel}（页号 {_bagPanel?.DebugPage}，" +
                         $"格数 {_bagPanel?.DebugSlotCount}）");
            }
            if (Array.IndexOf(arguments, "--baggear") >= 0 && _bag.WornInstances.Count > 0)
                _bagPanel?.SelectById(_bag.WornInstances.Values.First().Id, "right");

            // --baglock：锁住背包第一件物品，配 --shot 核对锁定角标与「解锁」菜单。
            if (Array.IndexOf(arguments, "--baglock") >= 0 && _bag.Entries.Count > 0)
            {
                var target = _bag.Entries[0];
                _bag.SetLocked(target.Id, true);
                _bagPanel?.SelectById(target.Id);
                GD.Print($"[baglock] 已锁住 {target.ItemId}（{target.Id}）");
            }

            if (Array.IndexOf(arguments, "--bagstep") >= 0)
            {
                var target = _bag.Entries.FirstOrDefault(entry => entry.Quantity > 1) ?? _bag.Entries.FirstOrDefault();
                if (target is not null) _bagPanel?.BeginDiscard(target.Id);
            }

            // --baguse [物品]：直接使用一件物品（默认卓越灵药）。原版这处的结果明细为空，
            // 不能因此把左侧角色与装备槽整块省掉——东西用完之后左栏必须照常画出来。
            if (Array.IndexOf(arguments, "--baguse") >= 0)
            {
                var useIndex = Array.IndexOf(arguments, "--baguse");
                var useId = useIndex + 1 < arguments.Length && !arguments[useIndex + 1].StartsWith("--")
                    ? arguments[useIndex + 1]
                    : "supreme-elixir";
                var result = _bagPanel?.DebugUse(useId, addIfMissing: true);
                var drawn = _bagPanel?.LeftColumnDrawn == true;
                var usedUp = _bagPanel?.DebugUsedUp == true;
                // 用光了左栏必须照常画；还剩几件时说明面板盖住左栏是原版行为。
                var ok = result is not null && (!usedUp || drawn);
                GD.Print($"[baguse] {useId}：使用{(result is null ? "未执行" : "成功")}，" +
                         $"{(usedUp ? "已用光" : "还有剩余")}，左栏{(drawn ? "在" : "被说明面板盖住")}，" +
                         $"{(ok ? "符合原版" : "异常：左栏不该消失")}");
            }

            if (Array.IndexOf(arguments, "--bagdrag") >= 0 && _bag.Entries.Count > 0)
            {
                var moving = _bag.Entries[0].Id;
                var moved = _bagPanel?.DebugDrag(moving, InventoryViewKind.All, 12) ?? false;
                GD.Print($"[bagdrag] {moving} → 第 12 格：{(moved ? "到位" : "没动")}");
            }

            if (Array.IndexOf(arguments, "--bagshortcut") >= 0 && _bag.Entries.Count > 0)
            {
                _bagPanel?.DebugShortcut(_bag.Entries[0].Id);
                var assignIndex = Array.IndexOf(arguments, "--bagassign");
                if (assignIndex >= 0 && assignIndex + 1 < arguments.Length &&
                    int.TryParse(arguments[assignIndex + 1], out var slot))
                    _bagPanel?.DebugAssign(slot);
            }
        }

        if (Array.IndexOf(arguments, "--skills") >= 0)
        {
            // 先给一点技能点，否则「学习」永远是禁用态，截图看不出可用态。
            for (var index = 0; index < 5; index += 1) _hero?.GrantSkillPoint();
            ToggleSkills();

            var selectIndex = Array.IndexOf(arguments, "--skillsel");
            if (selectIndex >= 0 && selectIndex + 1 < arguments.Length)
                _skillPanel?.SelectById(arguments[selectIndex + 1]);

            if (Array.IndexOf(arguments, "--skilllearn") >= 0)
                GD.Print($"[skill] 学习：{(_skillPanel?.LearnSelected() == true ? "成功" : "被拒")}");

            if (Array.IndexOf(arguments, "--skillshortcut") >= 0)
            {
                var target = Array.IndexOf(arguments, "--skillsel") is var at && at >= 0 && at + 1 < arguments.Length
                    ? arguments[at + 1]
                    : _skillPanel?.SelectedSkillId;
                if (target is not null) _skillPanel?.OpenShortcutScreen(target);
            }

            var assignIndex = Array.IndexOf(arguments, "--skillassign");
            if (assignIndex >= 0 && assignIndex + 1 < arguments.Length &&
                int.TryParse(arguments[assignIndex + 1], out var slot))
                _skillPanel?.DebugAssign(slot);

            var scrollIndex = Array.IndexOf(arguments, "--skillscroll");
            if (scrollIndex >= 0 && scrollIndex + 1 < arguments.Length &&
                int.TryParse(arguments[scrollIndex + 1], out var offset))
                _skillPanel?.ScrollDescription(offset);
        }

        var menuIndex = Array.IndexOf(arguments, "--menupage");
        if (menuIndex >= 0 && menuIndex + 1 < arguments.Length) ShowMenuPage(arguments[menuIndex + 1]);

        for (var dropIndex = Array.IndexOf(arguments, "--drop");
             dropIndex >= 0 && dropIndex + 1 < arguments.Length;
             dropIndex = Array.IndexOf(arguments, "--drop", dropIndex + 1))
        {
            if (_map is null) break;
            var spec = arguments[dropIndex + 1].Split(':');
            var count = spec.Length > 1 && int.TryParse(spec[1], out var amount) ? Math.Max(1, amount) : 1;
            if (spec[0] == "money")
                SpawnLootOnMap(_map.Id, _position.X, _position.Y, [new Drops.DropReward.MoneyDrop(count)]);
            else
                SpawnLootOnMap(_map.Id, _position.X, _position.Y,
                    Enumerable.Repeat<Drops.DropReward>(new Drops.DropReward.ItemDrop(spec[0]), count).ToList());
        }

        var styleIndex = Array.IndexOf(arguments, "--movestyle");
        if (styleIndex >= 0 && styleIndex + 1 < arguments.Length)
            _controlSettings.SetMoveStyle(arguments[styleIndex + 1] switch
            {
                "dpad" => MoveControlStyle.Dpad,
                "fourway" => MoveControlStyle.FourWay,
                _ => MoveControlStyle.Stick,
            });

        if (Array.IndexOf(arguments, "--layouteditor") >= 0) OpenControlEditor();

        if (Array.IndexOf(arguments, "--sizescheck") >= 0) BeginSizeCheck();

        var partyTabIndex = Array.IndexOf(arguments, "--partytab");
        if (partyTabIndex >= 0 && partyTabIndex + 1 < arguments.Length)
            _partyPanel?.DebugTab(arguments[partyTabIndex + 1]);
        if (Array.IndexOf(arguments, "--partydismiss") >= 0) _partyPanel?.DebugDismiss();

        if (Array.IndexOf(arguments, "--status") >= 0)
        {
            ToggleStatus();
            if (Array.IndexOf(arguments, "--statusadjust") >= 0)
                GD.Print($"[status] 进加点：{(_statusPanel?.DebugAdjust() == true ? "成功" : "被拒")}");

            var addIndex = Array.IndexOf(arguments, "--statusadd");
            if (addIndex >= 0 && addIndex + 1 < arguments.Length)
            {
                var parts = arguments[addIndex + 1].Split(':');
                var times = parts.Length > 1 && int.TryParse(parts[1], out var count) ? count : 1;
                for (var index = 0; index < times; index += 1) _statusPanel?.DebugChange(parts[0], 1);
                GD.Print($"[status] {parts[0]} +{times} → {_statusPanel?.DescribeAllocation()}");
            }

            if (Array.IndexOf(arguments, "--statuscommit") >= 0)
                GD.Print($"[status] 确认：{(_statusPanel?.DebugCommit() == true ? "写回" : "没东西可确认")} → {_statusPanel?.DescribeAllocation()}");
        }

        if (Array.IndexOf(arguments, "--quests") >= 0)
        {
            var acceptIndex = Array.IndexOf(arguments, "--questaccept");
            if (acceptIndex >= 0 && acceptIndex + 1 < arguments.Length)
                GD.Print($"[quests] 接取 {arguments[acceptIndex + 1]}：{_journal.Accept(arguments[acceptIndex + 1])}");
            ToggleQuests();
        }

        var shopIndex = Array.IndexOf(arguments, "--shop");
        var bulkCheck = Array.IndexOf(arguments, "--shopbulkcheck") >= 0;
        if (shopIndex >= 0 || bulkCheck)
        {
            var id = shopIndex >= 0 && shopIndex + 1 < arguments.Length &&
                     !arguments[shopIndex + 1].StartsWith("--")
                ? arguments[shopIndex + 1]
                : _loader.Shops.LampShop;
            OpenShop(id);

            var stepIndex = Array.IndexOf(arguments, "--shopstep");
            var bulkPreview = Array.IndexOf(arguments, "--shopbulk") >= 0;
            if (!bulkPreview && stepIndex >= 0 && stepIndex + 1 < arguments.Length)
            {
                var step = arguments[stepIndex + 1] switch
                {
                    "description" => TradeStep.Description,
                    "quantity" => TradeStep.Quantity,
                    "confirm" => TradeStep.Confirm,
                    "notice" => TradeStep.Notice,
                    _ => TradeStep.Description,
                };
                var kind = Array.IndexOf(arguments, "--shopsell") >= 0 ? TradeKind.Sell : TradeKind.Buy;
                _shopPanel?.DebugTrade(step, kind);
            }

            // --shopbulk：摆出一键出售弹层（品质页），配 --shot 核对版面。
            if (bulkPreview)
            {
                // 先塞几件装备与消耗品，弹层里的账单才有东西可数。
                _bag.Add("dagger", 2);
                _bag.Add("healing-potion-s", 3);
                if (Array.IndexOf(arguments, "--shopbulklong") >= 0)
                    AddBulkScrollItems();
                _shopPanel?.DebugBulk();
                if (stepIndex >= 0 && stepIndex + 1 < arguments.Length && arguments[stepIndex + 1] == "confirm")
                    _shopPanel?.DebugOpenBulkConfirm();
            }

            if (bulkCheck) BeginShopBulkCheck();
        }

        if (Array.IndexOf(arguments, "--craft") >= 0)
        {
            if (Array.IndexOf(arguments, "--craftgear") >= 0)
            {
                _bag.Add("dagger", 1);
                foreach (var material in _loader.Crafting.Operations[CraftingCatalog.ChaosTier].Materials)
                    _bag.Add(material.Item, material.Quantity * 3);
                _bag.Add("leaf-of-life", 30);
                _bag.Add("novice-jewel", 12);
                _session.GainMoney(200000);
            }

            var machine = _loader.World.Actors.Values.FirstOrDefault(actor => actor.Service == "fusion-machine");
            if (machine is null) GD.PushWarning("内容里没有融合器");
            else OpenCrafting(machine.Id);

            var tabIndex = Array.IndexOf(arguments, "--crafttab");
            if (tabIndex >= 0 && tabIndex + 1 < arguments.Length)
                _craftPanel?.Choose(arguments[tabIndex + 1]);

            var pickIndex = Array.IndexOf(arguments, "--craftpick");
            if (pickIndex >= 0 && pickIndex + 1 < arguments.Length)
                _craftPanel?.DebugPickFirst(arguments[pickIndex + 1]);

            var batchIndex = Array.IndexOf(arguments, "--craftbatch");
            if (batchIndex >= 0 && batchIndex + 1 < arguments.Length &&
                int.TryParse(arguments[batchIndex + 1], out var wantedBatch))
            {
                var ok = _craftPanel?.DebugBatch(wantedBatch) == true;
                GD.Print($"[craftbatch] 摆到 ×{wantedBatch}：{(ok ? "成功" : "失败（配方不支持批量或材料不足）")}");
            }

            if (Array.IndexOf(arguments, "--craftquote") >= 0) _craftPanel?.Begin();

            // 下面这几步都是拿一件装备去混沌，所以先站到「装备 → 混沌合成」那一页上。
            void ToChaos(string tier)
            {
                _craftPanel?.Choose(FusionCatalog.ChaosMenu);
                _craftPanel?.PickTier(tier);
            }

            var stepIndex = Array.IndexOf(arguments, "--craftstep");
            if (stepIndex >= 0 && stepIndex + 1 < arguments.Length)
            {
                switch (arguments[stepIndex + 1])
                {
                    case "select":
                        ToChaos(CraftingCatalog.ChaosTier);
                        _craftPanel?.DebugSelect();
                        break;
                    case "cycle":
                        _bag.Add("dagger", 2);
                        ToChaos(CraftingCatalog.ChaosTier);
                        _craftPanel?.DebugSelect();
                        var firstTarget = _craftPanel?.DebugTarget;
                        var moved = _craftPanel?.DebugCycleTarget(1) == true;
                        var secondTarget = _craftPanel?.DebugTarget;
                        _craftPanel?.DebugCycleTarget(-1);
                        GD.Print($"[craftstep] 目标循环 候选 {_craftPanel?.DebugTargetCount()} 件，" +
                                 $"{firstTarget} → {secondTarget}（切动={moved}）→ 回 {_craftPanel?.DebugTarget}");
                        break;
                    case "confirm":
                        ToChaos(CraftingCatalog.ChaosTier);
                        _craftPanel?.DebugQuote();
                        break;
                    case "epic":
                        ToChaos(CraftingCatalog.EpicChaosTier);
                        var gear = _bag.Entries.FirstOrDefault(entry =>
                            _loader.Items.Get(entry.ItemId).Equipment is not null);
                        if (gear is not null) _craftPanel?.Select(gear.Id);
                        break;
                    case "drag":
                        ToChaos(CraftingCatalog.ChaosTier);
                        var moving = _bag.Entries.FirstOrDefault(entry =>
                            _loader.Items.Get(entry.ItemId).Equipment is not null);
                        var dropped = moving is not null && _craftPanel?.DebugDrag(moving.Id) == true;
                        GD.Print($"[craftdrag] {moving?.ItemId ?? "无"} → 合成格：{(dropped ? "到位" : "没动")}");
                        break;
                    case "commit":
                        ToChaos(CraftingCatalog.ChaosTier);
                        if (_craftPanel?.DebugQuote() == true) _craftPanel.Confirm();
                        var crafted = _bag.Entries.FirstOrDefault(entry => entry.Numbers?.Chaos is not null);
                        GD.Print($"[craftcommit] 金币 {_session.Money}，" +
                                 $"目标混沌 {crafted?.Numbers?.Chaos?.ValuePercent.ToString() ?? "无"}%，" +
                                 $"秘银 {_bag.Count("mithril")}");
                        break;
                    // 选一件背包里没有的装备：走的是同一条「不能合成」通路，只为截下提示横带。
                    case "message":
                        ToChaos(CraftingCatalog.ChaosTier);
                        _craftPanel?.Select("missing-item");
                        break;
                }
            }
        }

        var auditIndex = Array.IndexOf(arguments, "--texaudit");
        if (auditIndex >= 0)
        {
            var count = auditIndex + 1 < arguments.Length && int.TryParse(arguments[auditIndex + 1], out var parsed)
                ? parsed
                : 6;
            RunTextureAudit(count);
            return true;
        }

        var auditStoryIndex = Array.IndexOf(arguments, "--storyaudit");
        if (auditStoryIndex >= 0)
        {
            var count = auditStoryIndex + 1 < arguments.Length &&
                        int.TryParse(arguments[auditStoryIndex + 1], out var scripts)
                ? scripts
                : 60;
            RunStoryAudit(count);
            return true;
        }

        var storyIndex = Array.IndexOf(arguments, "--story");
        if (storyIndex >= 0)
        {
            var next = storyIndex + 1 < arguments.Length ? arguments[storyIndex + 1] : null;
            var scriptId = next is not null && !next.StartsWith("--")
                ? next
                : _loader.Campaign.Start.Script ?? "event-0";

            _placementCheck = Array.IndexOf(arguments, "--placementcheck") >= 0;
            PlayStory(scriptId);
            return true;
        }

        return false;
    }

    private void SaveShot()
    {
        var directory = ProjectSettings.GlobalizePath("res://.shots");
        DirAccess.MakeDirRecursiveAbsolute(directory);

        var path = System.IO.Path.Combine(directory, "world.png");
        if (DisplayServer.GetName() == "headless")
        {
            GD.Print("[shot] 无头模式下拿不到视口画面，跳过截图");
            QuitGame();
            return;
        }

        var image = GetViewport().GetTexture().GetImage();

        var arguments = OS.GetCmdlineUserArgs();
        var cropIndex = Array.IndexOf(arguments, "--shotrect");
        var parts = cropIndex >= 0 && cropIndex + 1 < arguments.Length
            ? arguments[cropIndex + 1].Split(',')
            : [];
        if (parts.Length == 4 &&
            int.TryParse(parts[0], out var cx) && int.TryParse(parts[1], out var cy) &&
            int.TryParse(parts[2], out var cw) && int.TryParse(parts[3], out var ch))
        {
            var region = new Rect2I(cx, cy, cw, ch).Intersection(new Rect2I(0, 0, image.GetWidth(), image.GetHeight()));
            path = System.IO.Path.Combine(directory, "crop.png");
            image.GetRegion(region).SavePng(path);
        }
        else image.SavePng(path);
        GD.Print($"[shot] {path} fps={Engine.GetFramesPerSecond()}");
        QuitGame();
    }
}
