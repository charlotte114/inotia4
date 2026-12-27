using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    // 使用实际物理步推进，重复攻击一只会补血的训练目标，不手动推进战斗时钟。
    private async void BeginCombatSoak(int seconds)
    {
        _hold = true;
        _autoSaver.Suspend();
        var tree = GetTree();
        try
        {
            await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            if (seconds is < 5 or > 3600) throw new ArgumentException("持续秒数应在 5–3600 之间");
            var target = _enemies.FirstOrDefault(e => !e.Dead && e.Fighter.MaxHealth > 500)
                ?? throw new InvalidOperationException("需要可持续战斗的目标，使用 --map training-dungeon-two");
            EnsurePlayerCombat();
            SetInvincible(PlayerCombatId, true);
            target.TeleportTo(_player.Position + new Vector2(14, 0));
            target.HaltMotion();
            var tickRate = Engine.PhysicsTicksPerSecond;
            long CombatMs() => _session.CombatTick * CombatClock.LogicFrameMs + _session.CombatClock.FractionalMs;
            var startCombat = CombatMs();
            var startWorld = _session.GameTimeMs;
            var startContacts = _playerContacts;
            var lastContacts = _playerContacts;
            _autoAttack.Engage();
            PlayerAttack();
            for (var i = 1; i <= seconds * tickRate; i++)
            {
                await ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
                if (!CanControl() || target.Dead) throw new InvalidOperationException($"第 {i} 步中断");
                if (target.Health < target.Fighter.MaxHealth) target.RestoreHealth(target.Fighter.MaxHealth);
                if (i % (tickRate * 30) != 0 && i != seconds * tickRate) continue;
                var elapsed = i / tickRate;
                var world = _session.GameTimeMs - startWorld;
                var combat = CombatMs() - startCombat;
                GD.Print($"[combatsoak] {elapsed} 秒，游戏 {world} ms，战斗 {combat} ms，" +
                         $"普攻触发 {_playerContacts - startContacts} 次，场景节点 {tree.GetNodeCount()} 个");
                if (world != elapsed * 1000L || combat != world)
                    throw new InvalidOperationException($"每秒 {tickRate} 步时，游戏或战斗计时偏离物理步");
                if (_playerContacts <= lastContacts && elapsed % 30 == 0)
                    throw new InvalidOperationException("30 秒内没有普攻触发");
                lastContacts = _playerContacts;
            }
            if (_playerContacts <= startContacts) throw new InvalidOperationException("没有触发普攻");
            GD.Print("[combatsoak] 通过");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.PrintErr($"[combatsoak] 失败 {error}");
            QuitGame(1);
        }
    }

    private async void BeginDefeatCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var ok = true;
        if (!_checkpoint.Available)
        {
            GD.Print("[defeatcheck] 没有检查点，无法验证回退");
            QuitGame(1);
            return;
        }

        _defeatPanel!.AutoConfirm = false;

        _bag!.Add("resurrection-prayer");
        var prayersBefore = PrayerCountInBag();

        void StepFrames(int count)
        {
            for (var frame = 0; frame < count; frame += 1) UpdateCombat(60);
        }

        // 起一次普攻看请求结果，然后立刻收掉：只验「能不能出招」，不推进动作。
        // 面前没有活靶子时请求会以「找不到目标」拒绝，和「控制器没登记」分不出来，
        // 所以先摆一只（竞技场那只蝙蝠）在脚边。
        string AttackProbe()
        {
            EnsurePlayerCombat();
            if (!_enemies.Any(enemy => !enemy.Dead)) SpawnArena();
            foreach (var enemy in _enemies.Where(enemy => !enemy.Dead))
            {
                enemy.TeleportTo(_player.Position + new Vector2(14f, 0f));
                enemy.RestoreHealth(enemy.Fighter.MaxHealth);
                enemy.HaltMotion();
            }

            var result = CombatRuntime.Request(ControlledId);
            CombatRuntime.CancelAttack(ControlledId);
            foreach (var enemy in _enemies.ToList())
            {
                CancelEnemyAction(enemy);
                _enemies.Remove(enemy);
                if (GodotObject.IsInstanceValid(enemy)) enemy.QueueFree();
            }
            GD.Print($"[defeatcheck]   探针：被控者 {ControlledId}，靶子 {_enemies.Count(enemy => !enemy.Dead)}，" +
                     $"暂停 {CombatRuntime.Paused}");
            return result switch
            {
                CombatRequestStarted => "started",
                CombatRequestRejected rejected => rejected.Reason ?? "rejected",
                _ => result.GetType().Name,
            };
        }

        SetPlayerHealth(0);
        for (var guard = 0; guard < 40 && !_defeated; guard += 1) StepFrames(1);

        ok &= _defeated;
        ok &= _fallen.Contains(PlayerCombatId);
        ok &= _defeatPanel is { IsOpen: true };
        GD.Print($"[defeatcheck] 倒下：阵亡标记 {_defeated}，倒下名单 {string.Join(",", _fallen)}，" +
                 $"面板 {(_defeatPanel?.IsOpen == true ? "已弹" : "没弹")}");

        await _defeatPanel!.ConfirmForCheck(prayer: true);
        CombatRuntime.SetPaused("control", false);
        ok &= _playerHealth > 0;
        ok &= !_defeated;
        ok &= _defeatPanel.IsOpen == false;
        ok &= PrayerCountInBag() == prayersBefore - 1;
        ok &= (_outcomes?.ActiveEffects ?? 0) > 0;
        GD.Print($"[defeatcheck] 复活圣文：生命 {_playerHealth}，剩余 {PrayerCountInBag()} 张（原 {prayersBefore}），" +
                 $"恢复特效 {_outcomes?.ActiveEffects ?? 0} 个");

        // 复活之后必须还能出招：控制器在运行时里，请求要能真的开起来。
        var prayerAttack = AttackProbe();
        ok &= prayerAttack == "started";
        GD.Print($"[defeatcheck] 复活后普攻：{prayerAttack}");

        SetPlayerHealth(0);
        for (var guard = 0; guard < 40 && !_defeated; guard += 1) StepFrames(1);
        ok &= _defeated;

        _player.Modulate = new Color(1f, 1f, 1f, 0f);   // 实机淡出后的残留
        await _defeatPanel.ConfirmForCheck(prayer: false);
        ok &= !_defeated && _defeatPanel.IsOpen == false;
        ok &= PrayerCountInBag() == 0;   // 检查点记在塞圣文之前
        ok &= _playerHealth > 0;
        // 倒下淡出的收尾会把跨图复用的主角节点藏起来；回退到检查点后必须重新摆亮，
        // 否则人物模型在复活点直接消失（这一条守住那个回归）。
        ok &= _player.Visible;
        ok &= _player.Modulate.A > 0.99f;
        GD.Print($"[defeatcheck] 返回检查点：地图 {_map.Id}，生命 {_playerHealth}，圣文 {PrayerCountInBag()} 张，" +
                 $"模型可见 {_player.Visible}，透明度 {_player.Modulate.A:F2}");

        // 回检查点等于整份战斗世界重建：主角的控制器要重新登记进新的运行时，
        // 否则按攻击键只会拿到 "no-target"（表现就是「重生之后不能普攻」）。
        // 正式流程里这一句由 _PhysicsProcess 每帧写（面板收起后 enabled 恢复 true）。
        CombatRuntime.SetPaused("control", false);
        var restoreAttack = AttackProbe();
        ok &= restoreAttack == "started";
        GD.Print($"[defeatcheck] 回检查点后普攻：{restoreAttack}");

        GD.Print(ok ? "[defeatcheck] 通过" : "[defeatcheck] 失败");
        QuitGame(ok ? 0 : 1);
    }

    // 连击取样需要一个能挨多次普攻的目标。随机刷出的箱子可能排在第一位，一击就碎。
    private EnemyNode? AttackCheckTarget() => _enemies
        .Where(enemy => !enemy.Dead && enemy.EnemyInfo.Behavior.Aggression != "none")
        .MaxBy(enemy => enemy.Fighter.MaxHealth);

    private async void BeginAttackRepeatCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var target = AttackCheckTarget();
        if (target is null)
        {
            GD.Print($"[attackrepeatcheck] {_map?.Id} 没有可供连击的敌人，换一张有怪的地图（例如 training-dungeon-two）");
            QuitGame(1);
            return;
        }

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);
        var home = target.Position;
        target.Position = new Vector2(_position.X + 14f, _position.Y);
        target.RestoreHealth(target.Fighter.MaxHealth);

        _autoAttack.Engage();
        PlayerAttack();
        var engaged = _autoAttack.Active;
        var firstStarted = PlayerActionState != CombatState.Idle;

        _playerContacts = 0;
        _playerDispatchedFrames = 0;
        var frames = 0;
        for (; frames < 120 && !target.Dead; frames += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);
        }

        var swings = _playerContacts;

        // 摇杆一动：连打立即解除；等手上那一击落完再取基线，之后站着也不该再出手。
        StepPlayerMotion(new Vec2(0.6f, 0.8f), 1f / 60f);
        var released = !_autoAttack.Active;
        for (var frame = 0; frame < 20 && !target.Dead; frame += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);
        }

        var afterMoveBaseline = _playerContacts;
        for (var frame = 0; frame < 60 && !target.Dead; frame += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);
        }

        var afterMoveSwings = _playerContacts - afterMoveBaseline;

        var killed = target.Dead;
        target.Position = home;
        SetInvincible(PlayerCombatId, false);
        var ok = engaged && firstStarted && swings >= 2 && released && afterMoveSwings == 0;
        GD.Print($"[attackrepeatcheck] 按下后开门={engaged}、首击={firstStarted}，" +
                 $"站 {frames} 帧自动接上 {swings} 击（目标{(killed ? "被打死" : "还活着")}）；" +
                 $"推杆后解除={released}，再站 60 帧自动出手 {afterMoveSwings} 次");
        GD.Print(ok ? "[attackrepeatcheck] 通过" : "[attackrepeatcheck] 失败");
        QuitGame(ok ? 0 : 1);
    }

    /// <summary>
    /// <c>--attackanimcheck</c>：连续普攻（站定连打）时人物到底在播什么。
    ///
    /// 验证每一击的人物片段按该武器的连击顺序循环，同一击内帧号逐帧推进。
    /// </summary>
    private async void BeginAttackAnimCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var target = AttackCheckTarget();
        if (target is null)
        {
            GD.Print($"[attackanimcheck] {_map?.Id} 没有可供连击的敌人，换一张有怪的地图");
            QuitGame(1);
            return;
        }

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);
        var home = target.Position;
        target.Position = new Vector2(_position.X + 14f, _position.Y);
        target.RestoreHealth(target.Fighter.MaxHealth);

        var recipeProbe = CostumeRecipeFor(PlayerCombatId, _classId);
        GD.Print($"[attackanimcheck] 换动作入口：狂气 {AttributeOf(PlayerCombatId, "frenzyAttackChance")}‰、" +
                 $"副手 {AttributeOf(PlayerCombatId, "offhandAttackChance")}‰、姿态 {CurrentStanceKey()}、" +
                 $"狂气动作 {(recipeProbe?.FrenzyAttack is null ? "无" : "有")}、" +
                 $"双持动作 {(recipeProbe?.DualWieldAttack is null ? "无" : "有")}、" +
                 $"战栗的狂气 {SkillRankOrZero("insanity-thrills")} 级");

        _autoAttack.Engage();
        PlayerAttack();

        var swingCount = _playerContacts;
        var hits = new List<List<(string Anim, int Frame)>>();
        List<(string Anim, int Frame)>? current = null;
        var lastFrame = -1;
        for (var frame = 0; frame < 200 && !target.Dead; frame += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);

            var anim = _player.Visual.Animation ?? string.Empty;
            var index = _player.Visual.Frame;
            if (current is null || (anim.StartsWith("attack-", StringComparison.Ordinal) &&
                                   (index < lastFrame || current[^1].Anim != anim)))
            {
                current = [];
                hits.Add(current);
            }
            current.Add((anim, index));
            lastFrame = index;
            swingCount = _playerContacts;
        }

        // 取样是逐逻辑帧的：一击的画面由两段组成——动作片段本身，以及素材播完之后按原版口径
        // 改画的待机取模帧（idlePoseFrame），所以尾帧可能来自 idle-<朝向>。
        // 采样点在手上一帧派发之后，所以每击看到的第一个动作帧可能是 1（第 0 帧在两次采样之间）。
        var lines = new List<string>();
        var problems = new List<string>();
        var cycle = AttackCycle();
        var idle = "idle-" + _player.Facing;
        foreach (var (index, samples) in hits.Select((value, index) => (index, value)))
        {
            if (samples.Count < 3) continue; // 连打收尾那一小段不是完整一击
            var expected = cycle[index % cycle.Length].Clips.GetValueOrDefault(_player.Facing);
            var names = samples.Select(sample => sample.Anim).Distinct().ToArray();
            var attackFrames = samples.Where(sample => sample.Anim == expected).Select(sample => sample.Frame)
                .ToArray();
            lines.Add($"第 {index + 1} 击：{string.Join("/", names)}，帧 {string.Join(",", attackFrames)}");

            if (expected is not null && names.Any(name => name != expected && name != idle))
                problems.Add($"第 {index + 1} 击播了 {string.Join("/", names)}，应为 {expected}（尾帧可为 {idle}）");
            if (attackFrames.Distinct().Count() < 3)
                problems.Add($"第 {index + 1} 击只画了 {attackFrames.Distinct().Count()} 个动作帧，人物没动");
            for (var i = 1; i < attackFrames.Length; i += 1)
            {
                if (attackFrames[i] < attackFrames[i - 1])
                {
                    problems.Add($"第 {index + 1} 击的帧号回退（{attackFrames[i - 1]}→{attackFrames[i]}）");
                    break;
                }
            }
        }

        target.Position = home;
        SetInvincible(PlayerCombatId, false);

        foreach (var line in lines) GD.Print($"[attackanimcheck] {line}");
        var clipName = _playerAttack?.Clips.GetValueOrDefault(_player.Facing);
        var clipFrames = clipName is not null && _player.Definition.Clips.TryGetValue(clipName, out var clip)
            ? clip.Frames : 0;
        GD.Print($"[attackanimcheck] 人物素材 {_player.Definition.Id}，{clipName} {clipFrames} 帧，" +
                 $"有效周期 {_playerAttack?.EffectiveCycleFrames ?? 0}，当前姿态 {CurrentStanceKey()}");
        if (lines.Count < cycle.Length + 1)
            problems.Add($"完整取样需要至少 {cycle.Length + 1} 击，目标 {target.EnemyInfo.Id}，已倒下={target.Dead}");
        var ok = problems.Count == 0;
        GD.Print($"[attackanimcheck] 连打 {swingCount} 击，完整取样 {lines.Count} 击，人物动作每 {cycle.Length} 击循环");
        GD.Print($"[attackanimcheck] 通过：{ok}" +
                 (ok ? string.Empty : $"（{string.Join("，", problems)}）"));
        QuitGame(ok ? 0 : 1);
    }

    private ResolvedBasicAttack[] AttackCycle() => _playerAttack is { } first
        ? [first, .. first.FollowUps]
        : throw new InvalidOperationException("角色缺少普攻动作");

    private async void BeginAttackCycleCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var target = AttackCheckTarget();
        if (target is null)
        {
            GD.Print($"[attackcyclecheck] {_map?.Id} 没有可供连击的敌人，换一张有怪的地图");
            QuitGame(1);
            return;
        }

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);
        var home = target.Position;
        target.Position = new Vector2(_position.X + 14f, _position.Y);
        target.RestoreHealth(target.Fighter.MaxHealth);

        var cycle = AttackCycle();
        var sequence = cycle.SelectMany(attack => attack.Definition.Swings).ToArray();
        var recorded = new List<(string Name, string Variant)>();
        EffectSpawnedHook = (name, variant) =>
        {
            if (sequence.Contains(name)) recorded.Add((name, variant));
        };

        _autoAttack.Engage();
        PlayerAttack();

        for (var frame = 0; frame < 480 && recorded.Count < 7 && !target.Dead; frame += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);
        }

        EffectSpawnedHook = null;
        target.Position = home;
        SetInvincible(PlayerCombatId, false);

        foreach (var (index, swing) in recorded.Select((value, index) => (index, value)))
            GD.Print($"[attackcyclecheck] 第 {index + 1} 击 {swing.Name} 刀光方向：{swing.Variant}");

        // 目标放在正右方，角色出手前会转过去，所以每一击都该是同一个方向。
        var facing = _player?.Facing ?? "?";
        var same = recorded.All(swing => swing.Variant == facing);
        var order = recorded.Select((swing, index) => swing.Name == sequence[index % sequence.Length]).All(pass => pass);
        var ok = recorded.Count >= 4 && same && order;
        GD.Print($"[attackcyclecheck] {recorded.Count} 击刀光，角色朝向 {facing}，同向={same}，顺序={order}");
        GD.Print($"[attackcyclecheck] 通过：{ok}" +
                 (ok ? string.Empty : "（连打时刀光方向应当始终等于出手朝向）"));
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginFrenzyCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        if (_skills is null || _classId is null || SkillCatalog.Class(_classId) is not { } character)
        {
            GD.Print("[frenzycheck] 没有主角技能配置，先 --classselect warrior --classstart");
            QuitGame(1);
            return;
        }

        var target = AttackCheckTarget();
        if (target is null)
        {
            GD.Print($"[frenzycheck] {_map?.Id} 没有可供连击的敌人，换一张有怪的地图");
            QuitGame(1);
            return;
        }

        var levels = new Dictionary<string, int>();
        foreach (var id in character.SkillIds) levels[id] = SkillRankOrZero(id);
        levels["insanity-thrills"] = 5;
        _skills.DebugInstallLevels(_classId, levels);

        var chance = AttributeOf(PlayerCombatId, "frenzyAttackChance");
        GD.Print($"[frenzycheck] 战栗的狂气 5 级，狂气概率 {chance}‰，姿态 {CurrentStanceKey()}");

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);
        var home = target.Position;
        target.Position = new Vector2(_position.X + 14f, _position.Y);
        target.RestoreHealth(target.Fighter.MaxHealth);

        _autoAttack.Engage();
        PlayerAttack();

        var swings = new List<HashSet<string>>();
        HashSet<string>? current = null;
        var lastFrame = -1;
        for (var frame = 0; frame < 1500; frame += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);
            if (target.Dead)
            {
                target.RestoreHealth(target.Fighter.MaxHealth);
                target.Position = new Vector2(_position.X + 14f, _position.Y);
            }

            var anim = _player.Visual.Animation ?? string.Empty;
            var index = _player.Visual.Frame;
            if (current is null || index == 0 && lastFrame > 0)
            {
                current = [];
                swings.Add(current);
            }
            current.Add(anim);
            lastFrame = index;
        }

        target.Position = home;
        SetInvincible(PlayerCombatId, false);

        var complete = swings.Where(set => set.Count > 0).ToList();
        var frenzyHits = complete.Count(set => set.Any(name => name.StartsWith("frenzy-", StringComparison.Ordinal)));
        var normalHits = complete.Count(set => set.Any(name => name.StartsWith("attack-", StringComparison.Ordinal)));
        var ratio = complete.Count == 0 ? 0 : frenzyHits * 100 / complete.Count;
        GD.Print($"[frenzycheck] {complete.Count} 击里 {frenzyHits} 击换成狂气动作、{normalHits} 击是普通动作，" +
                 $"狂气占比 {ratio}%（配置 {chance}‰）");

        var expectedFrenzy = CostumeRecipeFor(PlayerCombatId, _classId)?.FrenzyAttack?.Clips
            .GetValueOrDefault(_player.Facing);
        var problems = new List<string>();
        if (frenzyHits == 0) problems.Add("一次狂气都没出，换动作这条路没接上");
        if (expectedFrenzy is not null && complete.Any(set =>
                set.Any(name => name.StartsWith("frenzy-", StringComparison.Ordinal) && name != expectedFrenzy)))
            problems.Add($"换了别的狂气片段，应为 {expectedFrenzy}");

        CheckCompanionFrenzy(problems);
        var ok = chance > 0 && problems.Count == 0;
        GD.Print($"[frenzycheck] 通过：{ok}" +
                 (ok ? $"（狂气动作 {expectedFrenzy}）" : $"（{string.Join("，", problems)}）"));
        QuitGame(ok ? 0 : 1);
    }

    private void CheckCompanionFrenzy(List<string> problems)
    {
        if (_party is null) { problems.Add("缺少队伍"); return; }

        const string badge = "mercenary-emblem-warrior";
        _bag.Add(badge);
        var member = _party.Recruit(_bag.Entries.First(entry => entry.ItemId == badge).Id, () => 0).Member;
        _party.DeployFirstAvailable(member.Id);
        SyncAllies();
        if (FindPartyAlly(member.Id) is not { } ally || MemberAttackOf(member.Id) is not { } normal)
        {
            problems.Add("狂战士伙伴没有上场或缺少普攻");
            return;
        }

        // 只固定触发和命中，仍由伙伴的普攻选择与范围命中入口完成结算。
        Conditions.SetTemporaryAttribute(member.Id, "frenzyAttackChance", 1000);
        Conditions.SetTemporaryAttribute(member.Id, "hitBonus", 2000);
        ICombatPort port = ally.Port;
        if (port.SelectBasicAttack(normal).Attack is not { Definition.Targeting.Target: "area" } frenzy)
        {
            problems.Add("伙伴未选中狂气的范围普攻");
            return;
        }

        SpawnArena();
        SpawnArena();
        var targets = _enemies.TakeLast(2).ToArray();
        targets[0].TeleportTo(ally.Node.Position + new Vector2(16, 0));
        targets[1].TeleportTo(ally.Node.Position - new Vector2(16, 0));
        var before = targets.Select(enemy => enemy.Health).ToArray();
        port.AreaContact(new BasicAreaContact(member.Id, frenzy));
        var damage = targets.Select((enemy, i) => before[i] - enemy.Health).ToArray();
        GD.Print($"[frenzycheck] 伙伴狂气对两只近敌分别造成 {string.Join("、", damage)} 点伤害");
        if (damage.Any(value => value <= 0)) problems.Add("伙伴狂气没有击中两侧近敌");
    }

    private async void BeginDualCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        if (_bag is null)
        {
            GD.Print("[dualcheck] 背包还没建出来");
            QuitGame(1);
            return;
        }

        var target = AttackCheckTarget();
        if (target is null)
        {
            GD.Print($"[dualcheck] {_map?.Id} 没有可供连击的敌人，换一张有怪的地图");
            QuitGame(1);
            return;
        }

        string mainEntry;
        string offEntry;
        try
        {
            _bag.Add("basic-longsword");
            mainEntry = _bag.Entries.First(entry => entry.ItemId == "basic-longsword").Id;
            _bag.Equip(mainEntry, "main-hand", "player", _classId, _hero?.Level ?? 1);
            _bag.Add("basic-dagger");
            offEntry = _bag.Entries.First(entry => entry.ItemId == "basic-dagger").Id;
            _bag.Equip(offEntry, "off-hand", "player", _classId, _hero?.Level ?? 1);
        }
        catch (Exception error)
        {
            GD.Print($"[dualcheck] 换装备失败：{error.Message}；职业 {_classId}，" +
                     $"双持职业表 [{string.Join(",", _loader.Items.DualWieldClasses)}]，" +
                     $"槽位 主={string.Join("/", _bag.SlotsFor(_bag.Entries[^1].Id, _classId))}");
            QuitGame(1);
            return;
        }

        ApplyPlayerOutfit();
        UpdateEquipment();

        var chance = AttributeOf(PlayerCombatId, "offhandAttackChance");
        GD.Print($"[dualcheck] 姿态 {CurrentStanceKey()}，副手出手率 {chance}‰");

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);
        var home = target.Position;
        target.Position = new Vector2(_position.X + 14f, _position.Y);
        target.RestoreHealth(target.Fighter.MaxHealth);

        _autoAttack.Engage();
        PlayerAttack();

        var swings = new List<HashSet<string>>();
        HashSet<string>? current = null;
        var lastFrame = -1;
        for (var frame = 0; frame < 1500; frame += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);
            if (target.Dead)
            {
                target.RestoreHealth(target.Fighter.MaxHealth);
                target.Position = new Vector2(_position.X + 14f, _position.Y);
            }

            var anim = _player.Visual.Animation ?? string.Empty;
            var index = _player.Visual.Frame;
            if (current is null || index == 0 && lastFrame > 0)
            {
                current = [];
                swings.Add(current);
            }
            current.Add(anim);
            lastFrame = index;
        }

        target.Position = home;
        SetInvincible(PlayerCombatId, false);

        var complete = swings.Where(set => set.Count > 0).ToList();
        var dualHits = complete.Count(set => set.Any(name =>
            name.StartsWith("dual-attack-", StringComparison.Ordinal) ||
            name.StartsWith("dual-quick-attack-", StringComparison.Ordinal)));
        var normalHits = complete.Count(set => set.Any(name => name.StartsWith("attack-", StringComparison.Ordinal)));
        var ratio = complete.Count == 0 ? 0 : dualHits * 100 / complete.Count;
        GD.Print($"[dualcheck] {complete.Count} 击里 {dualHits} 击是左手一击、{normalHits} 击是普通攻击，" +
                 $"占比 {ratio}%（配置 {chance}‰）");

        var expected = CostumeRecipeFor(PlayerCombatId, _classId)?.DualWieldAttack?.Clips
            .GetValueOrDefault(_player.Facing);
        var problems = new List<string>();
        if (dualHits == 0) problems.Add("一次左手一击都没出，双持这条路没接上");
        if (expected is not null && complete.Any(set =>
                set.Any(name => (name.StartsWith("dual-attack-", StringComparison.Ordinal) ||
                                 name.StartsWith("dual-quick-attack-", StringComparison.Ordinal)) && name != expected)))
            problems.Add($"换了别的双持片段，应为 {expected}");

        var ok = chance > 0 && problems.Count == 0;
        GD.Print($"[dualcheck] 通过：{ok}" +
                 (ok ? $"（双持动作 {expected}）" : $"（{string.Join("，", problems)}）"));

        _bag.Unequip("main-hand", "player");
        _bag.Remove(mainEntry, 1);
        _bag.Remove(offEntry, 1);
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginAttackShot()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var arguments = OS.GetCmdlineUserArgs();
        var index = Array.IndexOf(arguments, "--attackshot");
        var targetFrame = index + 1 < arguments.Length && int.TryParse(arguments[index + 1], out var parsed)
            ? parsed
            : 3;
        var direction = index + 2 < arguments.Length ? arguments[index + 2] : "east";
        var targetOffset = direction switch
        {
            "west" => new Vec2(-14f, 0f),
            "south" => new Vec2(0f, 14f),
            "north" => new Vec2(0f, -14f),
            _ => new Vec2(14f, 0f),
        };

        var target = _enemies.FirstOrDefault(enemy => !enemy.Dead);
        if (target is null)
        {
            GD.Print($"[attackshot] {_map?.Id} 场上没有敌人，换一张有怪的地图");
            QuitGame(1);
            return;
        }

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);
        target.Position = new Vector2(_position.X + targetOffset.X, _position.Y + targetOffset.Y);
        target.RestoreHealth(target.Fighter.MaxHealth);

        _autoAttack.Engage();
        PlayerAttack();

        for (var frame = 0; frame < 240; frame += 1)
        {
            StepPlayerMotion(Vec2.Zero, 1f / 60f);
            UpdateCombat(60);
            if (_player.Visual.Frame >= targetFrame) break;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var swings = _playerAttack?.Definition.Swings ?? [];
        GD.Print($"[attackshot] 靶位 {direction}，动作 {_player.Visual.Animation} 第 {_player.Visual.Frame} 帧，" +
                 $"这套普攻的挥击 {string.Join("+", swings)}（{_playerAttack?.Definition.SwingPlacement ?? "world"}），" +
                 $"已命中 {_playerContacts} 次");
        SaveShot();
    }
}
