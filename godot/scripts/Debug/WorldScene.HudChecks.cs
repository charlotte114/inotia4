using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Story;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginNameBannerCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (_nameBanner is not { } banner || _map is null)
        {
            GD.Print("[bannercheck] 名条没建出来，或地图还没载入");
            QuitGame(1);
            return;
        }

        var mapName = _map.Name;
        var problems = new List<string>();

        var viewportWidth = GetViewportRect().Size.X;
        var bannerCenter = banner.Position.X + banner.Size.X * 0.5f;
        if (banner.Size != new Vector2(480f, 34f) ||
            MathF.Abs(bannerCenter - viewportWidth * 0.5f) > 0.5f ||
            MathF.Abs(banner.Position.Y - 24f) > 0.5f)
            problems.Add($"落点 {banner.Position}/{banner.Size}，应在 {viewportWidth:F0} 宽的视口里居中、顶边 24");

        banner.Setup(mapName).Sync(true, null);
        var started = (banner.Text, banner.Alpha);
        banner.Advance(NameBanner.FadeInSeconds * 0.5f);
        var midIn = banner.Alpha;
        banner.Advance(NameBanner.FadeInSeconds);
        var full = banner.Alpha;
        banner.Advance(NameBanner.HoldSeconds * 0.5f);
        var halfHold = banner.Alpha;
        banner.Advance(NameBanner.HoldSeconds);
        banner.Advance(NameBanner.FadeOutSeconds * 0.5f);
        var midOut = banner.Alpha;
        banner.Advance(NameBanner.FadeOutSeconds);
        var stillShown = banner.Showing;

        if (started.Text != mapName) problems.Add($"首帧文字「{started.Text}」，应为地图名「{mapName}」");
        if (started.Alpha > 0.25f) problems.Add($"起步透明度 {started.Alpha:F2}，应从 0 淡入");
        if (midIn is < 0.3f or > 0.85f) problems.Add($"半程透明度 {midIn:F2}，应在淡入中段");
        if (full < 0.99f) problems.Add($"淡入结束透明度 {full:F2}，应为 1");
        if (halfHold < 0.99f) problems.Add($"停留期间透明度 {halfHold:F2}，应保持 1");
        if (midOut is < 0.3f or > 0.85f) problems.Add($"淡出半程透明度 {midOut:F2}，应在淡出中段");
        if (stillShown) problems.Add("淡出结束还在显示");

        // ②′ 底衬跟着文字收窄：地名一般就四五个字，不该铺满 480 压到左上角的 HUD 上。
        var (shortBackdropPos, shortBackdropSize) = banner.Backdrop;
        if (shortBackdropSize.X >= 480f)
            problems.Add($"地名「{mapName}」的底衬还是满宽 480，没有收窄");
        if (shortBackdropPos.X <= 0f)
            problems.Add($"底衬左边缘在 {shortBackdropPos.X:F0}，应收窄后右移");
        if (MathF.Abs(shortBackdropSize.Y - NameBannerRules.Height) > 0.01f)
            problems.Add($"底衬高 {shortBackdropSize.Y:F0}，应为 {NameBannerRules.Height:F0}");
        if (MathF.Abs(shortBackdropPos.Y - NameBannerRules.BackdropTop(banner.Size.Y)) > 0.01f)
            problems.Add($"底衬顶边 {shortBackdropPos.Y:F0}，应在名条里居中");
        if (MathF.Abs(shortBackdropPos.X * 2f + shortBackdropSize.X - banner.Size.X) > 0.01f)
            problems.Add("底衬没有水平居中");

        banner.Sync(true, "一二三四五六七八九十一二三四五六七八九十一二三四五六七八九十");
        var longScale = banner.TextScale;
        var (longBackdropPos, longBackdropSize) = banner.Backdrop;
        if (longScale >= 1f) problems.Add($"30 字的名字没有缩小（scale {longScale:F2}）");
        if (MathF.Abs(longBackdropSize.X - NameBannerRules.MaxWidth) > 0.01f)
            problems.Add($"长名字的底衬宽 {longBackdropSize.X:F0}，应顶到上限 {NameBannerRules.MaxWidth:F0}");
        if (MathF.Abs(longBackdropPos.X) > 0.01f)
            problems.Add($"长名字的底衬左边缘在 {longBackdropPos.X:F0}，应贴齐名条左缘");

        var npc = _npcs.Where(n => n.Definition.Name.Length > 0 && n.ChestKind is null && !n.Spring)
            .OrderByDescending(n => _loader.Shops.Shops.ContainsKey(n.ActorId) ||
                                    _journal.SlotFor(n.ActorId, n.CharacterId) is not null)
            .FirstOrDefault();
        string? npcName = npc?.Definition.Name;
        var targetShown = false;
        var targetAlpha = 0f;
        var leftHidden = false;
        if (npc is not null)
        {
            var beside = new Vec2(npc.Node.Position.X + 16f, npc.Node.Position.Y);
            _session.Moved(beside, "west");
            _player.Position = new Vector2(beside.X, beside.Y);
            UpdateInteraction();
            SyncNameBanner();
            targetShown = banner.Showing && banner.Text == npcName;
            targetAlpha = banner.Alpha;

            Vec2? empty = null;
            foreach (var offset in new[]
                     {
                         new Vec2(320f, 0f), new Vec2(-320f, 0f),
                         new Vec2(0f, 320f), new Vec2(0f, -320f),
                     })
            {
                var candidate = beside + offset;
                _session.Moved(candidate, "west");
                _player.Position = new Vector2(candidate.X, candidate.Y);
                UpdateInteraction();
                if (_nearNpc is not null) continue;
                empty = candidate;
                break;
            }

            SyncNameBanner();
            leftHidden = empty is not null && !banner.Showing;
            if (empty is null) problems.Add("四个方向 320 像素内都有可交互对象，找不到「身边没人」的位置");
        }
        else
        {
            problems.Add("这张图上没有可交互的 NPC，换一张有人的图");
        }

        if (!targetShown) problems.Add($"贴到 {npcName ?? "对象"} 旁边没显示它的名字（现为「{banner.Text}」）");
        if (targetAlpha < 0.99f) problems.Add($"对象名透明度 {targetAlpha:F2}，应为 1");
        if (!leftHidden) problems.Add("走开之后名条还挂着");

        // ⑤ 输入被接管时冻结计时：暂停一秒也不该往下淡。
        banner.Setup(mapName).Sync(true, null);
        banner.Advance(0.05f);
        banner.Sync(false, null);
        var pausedAt = banner.Alpha;
        banner.Advance(1f);
        var stillPaused = banner.Alpha;
        banner.Sync(true, null);
        if (MathF.Abs(pausedAt - stillPaused) > 0.001f)
            problems.Add($"暂停期间透明度从 {pausedAt:F2} 变成了 {stillPaused:F2}");

        foreach (var problem in problems) GD.Print($"[bannercheck] 问题：{problem}");
        GD.Print($"[bannercheck] 地名「{mapName}」：半程 {midIn:F2} → 满 {full:F2} → 停留 {halfHold:F2} → " +
                 $"淡出 {midOut:F2} → 收起={!stillShown}；长名缩放 {longScale:F2}；" +
                 $"底衬 {shortBackdropSize.X:F0}×{shortBackdropSize.Y:F0} @({shortBackdropPos.X:F0},{shortBackdropPos.Y:F0})" +
                 $"（长名时 {longBackdropSize.X:F0}）；" +
                 $"对象名「{npcName}」显示={targetShown}，走开收起={leftHidden}");
        GD.Print(problems.Count == 0 ? "[bannercheck] 通过" : "[bannercheck] 失败");

        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") >= 0 && npc is not null)
        {
            var beside = new Vec2(npc.Node.Position.X + 16f, npc.Node.Position.Y);
            _session.Moved(beside, "west");
            _player.Position = new Vector2(beside.X, beside.Y);
            UpdateInteraction();
            SyncNameBanner();
            return;
        }

        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    private async void BeginReceiptCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var problems = new List<string>();

        var quest = _loader.Campaign.Quests.FirstOrDefault(candidate =>
            candidate.Completion != "all" && candidate.Completion != "internal" &&
            candidate.Rewards is { } reward &&
            (reward.Experience > 0 || reward.Money > 0 || reward.Items.Length > 0) &&
            _journal.StatusOf(candidate.Id) is QuestStatus.Locked or QuestStatus.Available);
        if (quest is null)
        {
            GD.Print("[receiptcheck] 找不到可以结算的任务，换一张图或换个存档");
            QuitGame(1);
            return;
        }

        _journal.Accept(quest.Id, "script");
        _journal.Ready(quest.Id);
        var receipt = NpcInteraction.Settle(_loader.Campaign, _journal, quest.Id);
        if (receipt is null)
        {
            GD.Print($"[receiptcheck] 任务「{quest.Id}」结算失败：{_journal.LastRejection ?? "交付物不足"}");
            QuitGame(1);
            return;
        }

        var cycle = _journal.Book.CompletedCycles(quest.Id) - 1;
        if (!_journal.HasReceipt(quest.Id, cycle))
            problems.Add($"结算完没记账（{quest.Id} 第 {cycle} 轮）");

        var json = JsonSerializer.Serialize(_session.CaptureState(), SaveGameStore.JsonOptions);
        var snapshot = JsonSerializer.Deserialize<SessionState>(json, SaveGameStore.JsonOptions)!;
        if (snapshot.Receipts.Count == 0) problems.Add("存档 JSON 里没有回执");
        _session.RestoreState(snapshot);

        var restored = _journal.RewardReceiptFor(quest.Id);
        if (restored is null) problems.Add("读档后取不到这个任务的回执");
        else
        {
            if (restored.Experience != receipt.Experience)
                problems.Add($"读档后经验 {restored.Experience}，应为 {receipt.Experience}");
            if (restored.Money != receipt.Money)
                problems.Add($"读档后金币 {restored.Money}，应为 {receipt.Money}");
            if (restored.Items.Count != receipt.Items.Count)
                problems.Add($"读档后奖励物品 {restored.Items.Count} 项，应为 {receipt.Items.Count}");
        }

        // ② 同一轮再结算一次：任务簿会拒，回执账不能多出一条。
        var before = _journal.Receipts.Count;
        var duplicateRejected = false;
        try
        {
            _journal.Apply(QuestCommand.Complete(quest.Id));
        }
        catch (InvalidOperationException error)
        {
            duplicateRejected = error.Message.Contains("已结算");
        }

        if (!duplicateRejected && _journal.Receipts.Count != before)
            problems.Add("同一轮结算了两次，回执账多记账");

        _questPopup.AutoConfirm = false;
        _ = _questPopup.ShowAsync(quest, "complete", _journal.RewardReceiptFor(quest.Id));
        for (var frame = 0; frame < 4; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var body = _questPopup.BodyText;
        var experience = _journal.RewardReceiptFor(quest.Id)?.Experience ?? 0;
        if (experience > 0 && !body.Contains("经验值")) problems.Add($"完成弹窗没有奖励行（正文「{body}」）");

        foreach (var problem in problems) GD.Print($"[receiptcheck] 问题：{problem}");
        GD.Print($"[receiptcheck] 任务「{quest.Id}」第 {cycle} 轮：经验 {receipt.Experience}、金币 {receipt.Money}、" +
                 $"物品 {receipt.Items.Count} 项；读档后取回={(restored is not null)}；" +
                 $"重复结算被拒={duplicateRejected}；弹窗正文 {body.Length} 字");
        GD.Print(problems.Count == 0 ? "[receiptcheck] 通过" : "[receiptcheck] 失败");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    /// <summary>
    /// 插帧自检（<c>--interpcheck</c>）：确认工程开了物理插帧、镜头不参与、主角没被关掉，
    /// 并且落位与逐帧移动的逻辑位置照旧准确——插帧只借给画面，不参与任何判定。
    ///
    /// 为什么不断言「画面落后了多少」：2D 这边 C# 与 GDScript 都没有读取插帧后坐标的接口
    /// （插值发生在渲染服务器内部，取到的是这一帧该画的位置）。
    /// 所以这里只守「配置别被改回去」和「逻辑位置没被影响」，平滑本身靠人眼看一次。
    /// </summary>
    private async void BeginInterpCheck()
    {
        var problems = new List<string>();
        var enabled = ProjectSettings.GetSetting("physics/common/physics_interpolation", false).AsBool();
        if (!enabled) problems.Add("工程没有打开 physics/common/physics_interpolation");
        if (_camera.PhysicsInterpolationMode == Node.PhysicsInterpolationModeEnum.Off)
            problems.Add("镜头被关掉了插帧：世界会跟着镜头一起按时钟跳");
        if (_player.PhysicsInterpolationMode == Node.PhysicsInterpolationModeEnum.Off)
            problems.Add("主角节点被单独关掉了插帧");

        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var home = new Vec2(_position.X, _position.Y);
        var target = FindStandable(_grid, new Vec2(home.X + 240f, home.Y));
        TeleportPlayer(target, "south");
        var landed = _player.Position;
        var landingError = new Vec2(landed.X - _position.X, landed.Y - _position.Y).Length;
        var requestedOffset = new Vec2(landed.X - target.X, landed.Y - target.Y).Length;
        if (landingError > 1f) problems.Add($"瞬移后画面与会话位置差了 {landingError:F1} 像素");
        if (_player.PhysicsInterpolationMode == Node.PhysicsInterpolationModeEnum.Off)
            problems.Add("瞬移之后主角节点丢了插帧模式");

        // ② 逐帧移动：走 10 步，节点位置与会话位置必须一致——插帧只在画面上补中间帧，
        // 不能让逻辑读到「画到一半」的坐标。
        for (var step = 0; step < 10; step += 1) StepPlayerMotion(new Vec2(1f, 0f), 1f / 60f);
        var nodePosition = _player.Position;
        var drift = new Vec2(nodePosition.X - _position.X, nodePosition.Y - _position.Y).Length;
        if (drift > 0.5f) problems.Add($"走位后节点与会话位置差了 {drift:F2} 像素");

        TeleportPlayer(home, "south");
        foreach (var problem in problems) GD.Print($"[interpcheck] 问题：{problem}");
        GD.Print($"[interpcheck] 物理插帧={(enabled ? "开" : "关")}、镜头={_camera.PhysicsInterpolationMode}、" +
                 $"主角={_player.PhysicsInterpolationMode}；瞬移后画面与会话差 {landingError:F2} 像素" +
                 $"（落点被就地让开 {requestedOffset:F2} 像素），" +
                 $"走 10 步后位置漂移 {drift:F2} 像素");
        GD.Print(problems.Count == 0 ? "[interpcheck] 通过" : "[interpcheck] 失败");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    /// <summary>
    /// 冷却扇形自检（<c>--cooldowncheck</c>）：
    /// ① 真实链路——给被控者挂一条技能冷却，看界面是否画出扇形、起点是不是满的、
    /// 冷却期间图标是否**没有**被压暗（原版口径）、格子是否点不动，冷却走完是否收起；
    /// ② 合成一组格子，核对「不可用且不在冷却」才压到 0.4。
    /// </summary>
    /// <summary>把快捷栏第一格技能的冷却摆到一半，留给 <c>--shot</c> 截图核对扇形形状。</summary>
    private async void BeginCooldownShot()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var slots = _actionControls.Slots;
        var index = -1;
        for (var i = 0; i < slots.Count; i += 1)
            if (slots[i].Entry is { Kind: ShortcutEntry.SkillKind }) { index = i; break; }
        if (index < 0)
        {
            GD.Print("[cooldownshot] 快捷栏上没有技能，跳过");
            return;
        }

        var port = _session.Cooldowns.ForActor(ControlledId);
        port.Start(slots[index].Entry!.Id, 600);
        _combatClock.Advance(300 * CombatClock.LogicFrameMs);
        RefreshShortcutPage();
        GD.Print($"[cooldownshot] 第 {index} 格摆到半程：{_actionControls.DebugSlot(index)}，" +
                 $"屏幕中心 {_actionControls.DebugSlotCenter(index)}");
    }

    private async void BeginCooldownCheck()
    {
        var problems = new List<string>();
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var notes = new List<string>();
        var slots = _actionControls.Slots.ToArray();

        var index = Array.FindIndex(slots, slot => slot.Entry is { Kind: ShortcutEntry.SkillKind });
        var skillId = index >= 0 ? slots[index].Entry!.Id : null;
        if (index < 0)
        {
            notes.Add("快捷栏上没有技能，跳过真实链路");
        }
        else
        {
            var port = _session.Cooldowns.ForActor(ControlledId);
            port.Start(skillId!, 120);
            var duration = port.Snapshot().GetValueOrDefault(skillId!)?.DurationMs ?? 0;
            RefreshShortcutPage();
            var start = _actionControls.DebugSlot(index);
            if (!start.FanActive) problems.Add("技能进冷却后快捷位没有画扇形");
            if (start.FanProgress > 0.05f) problems.Add($"扇形起点不是满的：{start.FanProgress:F2}");
            if (start.IconAlpha < 0.99f) problems.Add($"冷却期间图标被压暗了：alpha={start.IconAlpha:F2}");
            if (!start.Disabled) problems.Add("冷却期间格子还能点");

            _combatClock.Advance(duration / 2);
            RefreshShortcutPage();
            var middle = _actionControls.DebugSlot(index);
            if (middle.FanProgress is < 0.35f or > 0.65f)
                problems.Add($"冷却走到一半，扇形进度是 {middle.FanProgress:F2}");
            if (middle.IconAlpha < 0.99f) problems.Add($"冷却途中图标被压暗了：alpha={middle.IconAlpha:F2}");
            if (!middle.Disabled) problems.Add("冷却途中格子还能点");

            _combatClock.Advance(duration);
            RefreshShortcutPage();
            var done = _actionControls.DebugSlot(index);
            notes.Add($"技能 {skillId}：起点 {start.FanProgress:F2} → 一半 {middle.FanProgress:F2} → 结束 " +
                      $"{(done.FanActive ? "还在" : "收起")}");
            if (done.FanActive) problems.Add("冷却结束后扇形还在");
        }

        if (_skills is { } skills && ControlledId == PlayerCombatId)
        {
            // 词条随装备变化。快捷栏和实际施法都要计入它，且不应改写原装备。
            var equippedItem = _bag.WornInstances.Values.FirstOrDefault();
            if (equippedItem is null)
                problems.Add("起始装备为空，无法检查技能耗蓝减免");
            else
            {
                var numbers = equippedItem.Numbers;
                var before = AttributeOf(PlayerCombatId, "manaCostReductionRate");
                try
                {
                    equippedItem.Numbers = numbers?.Clone() ?? new ItemNumbers();
                    equippedItem.Numbers.Modifiers.Add(new Modifier { Stat = "spellExpert", Value = 40 });
                    if (AttributeOf(PlayerCombatId, "manaCostReductionRate") != before + 40)
                        problems.Add("装备的技能耗蓝减免未生效");
                }
                finally
                {
                    equippedItem.Numbers = numbers;
                }
            }

            var page = skills.ShortcutPage(_classId);
            var bar = skills.Bar();
            var original = bar.Row();
            try
            {
                skills.NextShortcutPage(_classId);
                RefreshShortcutPage();
                if (!_actionControls.Slots.Select(slot => slot.Entry).SequenceEqual(bar.Page(skills.ShortcutPage(_classId))))
                    problems.Add("翻页后没有更新快捷栏");
                skills.SetShortcutPage(_classId, page);
                RefreshShortcutPage();
                if (index >= 0)
                {
                    bar.Assign(page, index, null);
                    RefreshShortcutPage();
                    if (_actionControls.Slots[index].Entry is not null || !_actionControls.DebugSlot(index).Disabled)
                        problems.Add("清空快捷位后仍有旧技能或仍然可点");
                }
            }
            finally
            {
                skills.SetShortcutPage(_classId, page);
                _bag.SetShortcuts(PlayerCombatId, original);
                RefreshShortcutPage();
            }
            if (!_actionControls.Slots.Select(slot => slot.Entry).SequenceEqual(slots.Select(slot => slot.Entry)))
                problems.Add("恢复快捷栏后内容不一致");
        }

        // ② 合成两种状态，直接核对绘制口径：冷却中不压暗、不可用才压暗。
        // 图标沿用真实页面上的那一张——没有图标节点就量不到透明度。
        var iconPath = Array.Find(slots, slot => slot.Icon is not null).Icon;
        var probe = new HudShortcutSlot(new ShortcutEntry(ShortcutEntry.SkillKind, "cooldown-probe"), iconPath, 0, true)
        {
            Cooldown = new Cooldown(3000, 4000),
        };
        _actionControls.SetShortcutPage([probe, .. slots.Skip(1)]);
        var cooling = _actionControls.DebugSlot(0);
        if (!cooling.FanActive) problems.Add("合成冷却格没有画扇形");
        if (Math.Abs(cooling.FanProgress - 0.25f) > 0.06f)
            problems.Add($"合成冷却格进度应为 0.25，实际 {cooling.FanProgress:F2}");
        if (cooling.IconAlpha < 0.99f) problems.Add($"合成冷却格被压暗了：alpha={cooling.IconAlpha:F2}");
        if (!cooling.Disabled) problems.Add("合成冷却格还能点");

        var blocked = new HudShortcutSlot(new ShortcutEntry(ShortcutEntry.SkillKind, "blocked-probe"), iconPath, 0, false);
        _actionControls.SetShortcutPage([blocked, .. slots.Skip(1)]);
        var dimmed = _actionControls.DebugSlot(0);
        if (dimmed.FanActive) problems.Add("没有冷却的格子却画了扇形");
        if (Math.Abs(dimmed.IconAlpha - 0.4f) > 0.02f)
            problems.Add($"不可用又不在冷却的格子该压到 0.4，实际 {dimmed.IconAlpha:F2}");
        if (!dimmed.Disabled) problems.Add("不可用的格子还能点");

        var potion = new HudShortcutSlot(new ShortcutEntry(ShortcutEntry.ItemKind, "potion-probe"), iconPath, 3, true)
        {
            Cooldown = new Cooldown(1000, 1000),
        };
        _actionControls.SetShortcutPage([potion, .. slots.Skip(1)]);
        var item = _actionControls.DebugSlot(0);
        notes.Add($"物品格（1 秒冷却）：扇形={item.FanActive}、进度 {item.FanProgress:F2}");
        if (!item.FanActive) problems.Add("物品格没有画扇形");

        RefreshShortcutPage();

        foreach (var problem in problems) GD.Print($"[cooldowncheck] 问题：{problem}");
        foreach (var note in notes) GD.Print($"[cooldowncheck] {note}");
        GD.Print(problems.Count == 0 ? "[cooldowncheck] 通过" : "[cooldowncheck] 失败");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }
}
