using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginPlayerAttackCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var target = _enemies.FirstOrDefault(enemy => !enemy.Dead);
        if (target is null)
        {
            GD.Print($"[attackcheck] {_map.Id} 场上没有敌人，换一张有怪的地图（例如 training-dungeon-two）");
            QuitGame(1);
            return;
        }

        var home = target.Position;
        target.Position = new Vector2(_position.X + 14f, _position.Y);

        EnsurePlayerCombat();
        var controller = _playerCombat;
        var rule = controller is null ? "无" : "有";
        var healthBefore = target.Health;

        GD.Print($"[attackcheck] 目标 {target.EnemyInfo.Id}，普攻规则 {rule}，" +
                 $"生命 {healthBefore}，动作开始前状态 {PlayerActionState}");

        // 单次普攻可能落空（命中掷骰不过），所以最多试四次，见到掉血就停。
        var started = CombatState.Idle;
        var dispatched = 0;
        var contacts = 0;
        var swings = 0;
        var frames = 0;
        var digitsBefore = _feedbackView?.DrawnDigits ?? 0;
        while (swings < 4 && healthBefore - target.Health == 0)
        {
            _playerDispatchedFrames = 0;
            _playerContacts = 0;
            PlayerAttack();
            if (swings == 0) started = PlayerActionState;
            if (PlayerActionState == CombatState.Idle) break;

            for (var guard = 0; guard < 60 && PlayerActionState != CombatState.Idle; guard += 1)
            {
                UpdateCombat(60);
                frames += 1;
            }

            dispatched += _playerDispatchedFrames;
            contacts += _playerContacts;
            swings += 1;
        }

        var dealt = healthBefore - target.Health;
        var finished = PlayerActionState;
        var digits = (_feedbackView?.DrawnDigits ?? 0) - digitsBefore;
        target.Position = home;

        var ok = started != CombatState.Idle && dealt > 0 && dispatched > 0 && contacts > 0 &&
                 digits > 0 && finished == CombatState.Idle;
        GD.Print($"[attackcheck] 请求后状态 {started}，{swings} 次普攻／{frames} 帧后 {finished}，" +
                 $"派发 {dispatched} 帧、接触 {contacts} 次、画出数字 {digits} 位，" +
                 $"目标生命 {healthBefore} → {target.Health}（-{dealt}）");

        var attackSpeed = Conditions.Attribute(PlayerCombatId, "attackSpeedRate", 1000, PassivesOf(PlayerCombatId));
        var rangeBonus = AttributeOf(PlayerCombatId, "attackRangeBonusUnits");
        var maxHealth = ResourceCapacityOf(PlayerCombatId, "maxHealth");
        var procs = EquipmentAttributes.AttackProcs(EquippedInstances(PlayerCombatId));
        GD.Print($"[attackcheck] 属性链：攻速 {attackSpeed}（基础 1000），射程加成 {rangeBonus} 格，" +
                 $"生命上限 {maxHealth}，攻击附率 火 {procs.FireSplashChance}／风 {procs.WindStrikeChance}／" +
                 $"冰 {procs.FrostStrikeChance}／圣 {procs.DivineStrikeChance}／暗 {procs.DarknessStrikeChance}／" +
                 $"毒 {procs.PoisonStrikeChance}");
        ok &= attackSpeed >= 1000 && maxHealth > 0;

        if (_playerCombat is { } swingController)
        {
            target.Position = new Vector2(_position.X + 14f, _position.Y);
            PlayerAttack();
            for (var guard = 0; guard < 30 && !CombatRuntime.HasPendingBasicStrike(PlayerCombatId); guard += 1)
                UpdateCombat(60);
            if (CombatRuntime.HasPendingBasicStrike(PlayerCombatId))
            {
                var before = _position;
                for (var step = 0; step < 12; step += 1) StepPlayerMotion(new Vec2(0.6f, 0.8f), 1f / 60f);
                var stayed = (before - _position).Length < 0.001f;
                var stillAttacking = PlayerActionState == CombatState.Attacking;
                ok &= stayed && stillAttacking;
                GD.Print($"[attackcheck] 攻击中推杆：位置不动={stayed}，动作保持 {PlayerActionState}（出手未落完时摇杆打断无效）");
            }
            for (var guard = 0; guard < 60 && PlayerActionState != CombatState.Idle; guard += 1) UpdateCombat(60);
        }

        if (_playerCombat is { } attackController)
        {
            var selectedBefore = attackController.SelectedTargetId;
            var second = _enemies.FirstOrDefault(enemy => !enemy.Dead && enemy != target);
            if (selectedBefore is not null && second is not null)
            {
                for (var step = 0; step < 12; step += 1) StepPlayerMotion(new Vec2(0.6f, 0.8f), 1f / 60f);
                var cleared = attackController.SelectedTargetId is null;
                ok &= cleared;

                target.Position = new Vector2(_position.X + 600f, _position.Y);   // 把旧目标拉远
                PlacePlayer(new Vec2(second.Position.X + 14f, second.Position.Y));
                PlayerAttack();
                var reselected = attackController.SelectedTargetId;
                ok &= reselected == second.CombatId;
                GD.Print($"[attackcheck] 移动清目标：打 {selectedBefore} 后走开 → 目标清空={cleared}，" +
                         $"再点普攻选中 {reselected}（应为 {second.CombatId}）");
            }
            else
            {
                GD.Print("[attackcheck] 移动清目标：没有第二只活怪或没有选中目标，跳过");
            }
        }

        QuitGame(ok ? 0 : 1);
    }

    private void RunReactionCheck()
    {
        var ok = true;
        var catalog = _loader.Skills;
        var loadout = new SkillLoadout();
        foreach (var id in catalog.Class(_classId)?.SkillIds ?? []) loadout.Levels[id] = 1;

        var learned = SkillReactions.LearnedReactions(catalog, _classId, loadout);
        GD.Print($"[reactioncheck] 已学反应 {learned.Count} 条（职业 {_classId}）：" +
                 $"{string.Join(",", learned.Select(reaction => reaction.Kind).Distinct())}");
        ok &= learned.Count > 0;

        var withReactions = catalog.Skills.Values.Count(skill => skill.ReactionsByRank is not null);
        var effectCount = catalog.Skills.Values.Sum(skill => SkillReactions.Effects(skill).Count);
        GD.Print($"[reactioncheck] 带反应的技能 {withReactions} 门，反应特效名共 {effectCount} 个");
        ok &= withReactions == 22;

        var sample = catalog.Skills.Values.FirstOrDefault(skill =>
            skill.ReactionsByRank?.Any(rank => rank?.Any(reaction => reaction is SoulSwordReaction) == true) == true);
        if (sample?.ReactionsByRank is { } ranks)
        {
            var reactions = ranks.First(rank => rank?.Any(reaction => reaction is SoulSwordReaction) == true)!;
            var commands = SkillReactions.Resolve(reactions, new AttackSuccessEvent
            {
                OwnerId = PlayerCombatId,
                OpponentId = "dummy",
                DamageKind = "physical",
                Outcome = "hit",
                HitDamage = 100,
            }, new FixedReactionPorts());
            GD.Print($"[reactioncheck] {sample.Id} 物理命中：{commands.Count} 条命令（" +
                     $"{string.Join(",", commands.Select(command => command.Kind))}）");
            ok &= commands.Count > 0;
        }
        else
        {
            GD.PrintErr("[reactioncheck] 找不到带 soul-sword 的技能");
            ok = false;
        }

        var recorder = new RecordingReactionPort(new CombatConditions());
        CombatReactionPipeline.Resolve(
            new AttackContact(PlayerCombatId, "dummy", Hand: "main-hand"), new HitResult(HitKind.Hit, 40),
            "physical", "basic-attack", recorder);
        GD.Print($"[reactioncheck] 命中反应链 {recorder.Steps.Count} 步：" +
                 $"{string.Join("→", recorder.Steps)}");
        ok &= recorder.Steps.Count >= 5 && recorder.Steps[0] == "buff:physical-avoidance";
        foreach (var (damage, kind, mana, reset) in new[]
                 {
                     ("physical", HitKind.Hit, true, true),
                     ("magic", HitKind.Hit, true, false),
                     ("physical", HitKind.Miss, false, false),
                 })
        {
            recorder.Steps.Clear();
            CombatReactionPipeline.Resolve(new AttackContact("summon", "dummy"), new HitResult(kind, 10),
                damage, "basic-attack", recorder);
            ok &= recorder.Steps.Contains("summon-attack-success") == mana &&
                  recorder.Steps.Contains("summon-physical-success") == reset;
        }

        // 战斗运行时：延迟两帧的活必须在第二帧才跑。
        long frame = 0;
        var runtime = new CombatRuntime(() => frame);
        var ran = 0;
        runtime.Schedule(PlayerCombatId, 2, () => ran += 1);
        frame += 1;
        runtime.Step(frame);
        var afterFirst = ran;
        frame += 1;
        runtime.Step(frame);
        GD.Print($"[reactioncheck] 运行时定时任务：第 1 帧跑 {afterFirst} 次，第 2 帧跑 {ran} 次");
        ok &= afterFirst == 0 && ran == 1;

        _combatRuntime = null;
        _conditions = null;
        var live = CombatRuntime;
        live.Schedule(PlayerCombatId, 1, () => { });
        var conditions = Conditions;
        SetInvincible(PlayerCombatId, true);
        var invincible = conditions.IsInvincible(PlayerCombatId);
        SetInvincible(PlayerCombatId, false);
        var vitals = VitalsOf(PlayerCombatId);
        GD.Print($"[reactioncheck] 常驻运行时与状态容器：无敌读写={invincible}，" +
                 $"主角上限 血 {vitals?.MaxHealth}／魔 {vitals?.MaxMana}");
        ok &= invincible && !conditions.IsInvincible(PlayerCombatId) && vitals is { MaxHealth: > 0 };

        ok &= CheckHolySacrifice();
        ok &= CheckBestNormalDamage();
        ok &= CheckCompanionAttackProc();
        ok &= CheckCompanionFollowUp();
        ok &= CheckPartyControlEffects();
        ok &= CheckThreatRates();
        ok &= CheckCompanionDisturbance();
        GD.Print($"[reactioncheck] 反应系统可用={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private bool CheckThreatRates()
    {
        SpawnArena();
        var enemy = _enemies.Last();
        Conditions.SetTemporaryAttribute(PlayerCombatId, "threatGenerationRate", 1500);
        Conditions.SetTemporaryAttribute(PlayerCombatId, "threatReductionRate", 200);
        ThreatSystem.Damage(PlayerCombatId, enemy.CombatId, 100);
        Conditions.ClearTemporaryAttribute(PlayerCombatId, "threatGenerationRate");
        Conditions.ClearTemporaryAttribute(PlayerCombatId, "threatReductionRate");
        var score = ThreatSystem.CaptureState().Entries.FirstOrDefault(entry =>
            entry.OwnerId == enemy.CombatId && entry.SourceId == PlayerCombatId)?.Score;
        ThreatSystem.Taunt(PlayerCombatId, enemy.CombatId);
        var taunted = Conditions.StateSource(enemy.CombatId, "taunted") == PlayerCombatId;
        GD.Print($"[reactioncheck] 100 点伤害 × 150% × 80% 产生仇恨 {score}，嘲讽生效={taunted}");
        return score == 120 && taunted;
    }

    private bool CheckCompanionDisturbance()
    {
        if (_party is null) return false;
        const string badge = "hero-s-emblem-ranger";
        _bag.Add(badge);
        var ranger = _party.Recruit(_bag.Entries.First(entry => entry.ItemId == badge).Id, () => 0.75).Member;
        _party.DeployFirstAvailable(ranger.Id);
        SyncAllies();
        if (FindCombatant(ranger.Id) is not { } defender) return false;
        ranger.Skills.UpdateLevel(30);
        Conditions.SetTemporaryAttribute(PlayerCombatId, "defense", 10000);
        var fallback = DisturbanceTarget(ranger.Id, () => 0);
        var beast = SummonCreature(ranger.Id, "enemy-beast-companion-1", defender.Position);
        var preferred = DisturbanceTarget(ranger.Id, () => 0);
        var blocked = DisturbanceTarget(ranger.Id, () => 109.5 / 999) is null;
        Conditions.ClearTemporaryAttribute(PlayerCombatId, "defense");
        ranger.Skills.UpdateLevel(ranger.Level);
        GD.Print($"[reactioncheck] 伙伴扰乱优先自己的驯兽={preferred == beast}，无驯兽转高防队友={fallback}，" +
                 $"一级伙伴掷出 110 不触发={blocked}");
        return beast is not null && preferred == beast && fallback == PlayerCombatId && blocked;
    }

    private bool CheckBestNormalDamage()
    {
        if (_party is null) return false;
        var ok = true;
        foreach (var id in new[] { PlayerCombatId, _party.JoinStory("mercenary-portia").Id })
        {
            Conditions.SetTemporaryAttribute(id, "physicalAttack", 100);
            Conditions.SetTemporaryAttribute(id, "physicalDamageRate", 200);
            Conditions.SetTemporaryAttribute(id, "magicAttack", 110);
            Conditions.SetTemporaryAttribute(id, "magicDamageRate", 0);
            Conditions.SetTemporaryAttribute(id, "stealthAttackEnabled", 0);
            Conditions.SetTemporaryAttribute(id, "stealthDamageRate", 600);
            Conditions.SetTemporaryAttribute(id, "skillDamageBonus", 210);
            Conditions.SetTemporaryAttribute(id, "conditionalMagicDamageRate", 500);
            var physical = AttributeOf(id, "bestNormalDamage");
            Conditions.SetTemporaryAttribute(id, "magicDamageRate", 500);
            var magic = AttributeOf(id, "bestNormalDamage");
            Conditions.SetTemporaryAttribute(id, "stealthAttackEnabled", 1);
            var stealth = AttributeOf(id, "bestNormalDamage");
            Conditions.ClearTemporary(id);
            GD.Print($"[reactioncheck] {id} 技能基数：物攻占优 {physical}，魔攻占优 {magic}，隐身 {stealth}");
            ok &= physical == 120 && magic == 165 && stealth == 180;
        }

        return ok;
    }

    private bool CheckPartyControlEffects()
    {
        if (_party is null) return false;
        var member = _party.JoinStory("mercenary-portia");
        SyncAllies();
        if (FindPartyAlly(member.Id) is not { } ally) return false;
        SpawnArena();
        var enemy = _enemies.Last();
        enemy.TeleportTo(ally.Node.Position + new Vector2(14, 0));
        var skill = _loader.Skills.SkillForGrowth("hammer-of-wrath", true);
        if (skill.Action is not { CombatUnits: { } units } action) return false;
        var stun = units.FindIndex(unit => unit is StateCombatUnit { State: "stun" });
        if (stun < 0) return false;
        // 单独执行天罚之锤的眩晕，排除前一个伤害单元的命中掷骰。
        bool Stun(string caster, string target) => SkillUnit(new SkillUnitHit
        {
            CasterId = caster, TargetId = target, CueIndex = stun, Skill = new SkillPlayback(skill.Id, action, 1),
        }) == SkillUnitOutcome.Success;

        var applied = Stun(member.Id, enemy.CombatId) && Conditions.HasState(enemy.CombatId, "stun");
        Conditions.RemoveState(enemy.CombatId, "stun");
        var summon = SummonCreature(member.Id, "enemy-hell-s-pawn-1", _position);
        if (summon is null) return false;
        Conditions.SetTemporaryAttribute(enemy.CombatId, "stateResistance", 1000);
        var resisted = !Stun(summon, enemy.CombatId);
        Conditions.ClearTemporaryAttribute(enemy.CombatId, "stateResistance");
        var summoned = Stun(summon, enemy.CombatId);
        Conditions.RemoveState(enemy.CombatId, "stun");
        var controller = ally.Ai.CombatController;
        var started = controller.RequestTarget(enemy.CombatId) == "started" && controller.State == CombatState.Attacking;
        var interrupted = Stun(enemy.CombatId, member.Id) && controller.State == CombatState.Idle;
        GD.Print($"[reactioncheck] 伙伴眩晕={applied} 召唤物眩晕={summoned} 抵抗={resisted} " +
                 $"伙伴起手={started} 被眩晕立即中断={interrupted}");
        return applied && summoned && resisted && started && interrupted;
    }

    private bool CheckCompanionFollowUp()
    {
        if (_party is null) return false;
        var member = _party.JoinStory("mercenary-portia");
        var port = new WorldFollowUpPort(this);
        member.Skills.UpdateLevel(99);
        var learned = port.Loadout(member.Id);
        member.Skills.UpdateLevel(member.Level);
        var rank = learned?.Skills.LevelOf("lightning-of-hell") ?? 0;
        GD.Print($"[reactioncheck] 伙伴追击读取 {learned?.ClassId} 的地狱之落雷等级 {rank}");
        return learned?.ClassId == "warlock" && rank > 0 && port.Loadout("dummy") is null;
    }

    private bool CheckCompanionAttackProc()
    {
        if (_party is null) return false;
        var caster = _party.JoinStory("mercenary-portia").Id;
        Conditions.SetTemporaryAttribute(caster, "physicalAttack", 20);
        Conditions.SetTemporaryAttribute(caster, "magicAttack", 25);
        Conditions.SetTemporaryAttribute(caster, "magicDamageRate", 200);
        Conditions.SetTemporaryAttribute(caster, "darknessStrikeChance", 1000);
        var before = _playerHealth;
        AttackProc(new AttackContact(caster, PlayerCombatId), new HitResult(HitKind.Hit, 1));
        Conditions.ClearTemporary(caster);
        var damage = before - _playerHealth;
        GD.Print($"[reactioncheck] 黑魔导伙伴暗击伤害 {damage}，预期 25 × 1.2 × 3 = 90");
        return damage == 90;
    }

    private bool CheckHolySacrifice()
    {
        if (_party is null) return false;
        _autoSaver.Suspend();
        var member = _party.JoinStory("mercenary-portia");
        // 双方互相保护。只允许祭司承担的部分再算一次抗性，不能往回分摊。
        foreach (var (caster, target) in new[] { (member.Id, PlayerCombatId), (PlayerCombatId, member.Id) })
        {
            var skill = _loader.Skills.SkillForGrowth("holy-sacrifice", caster != PlayerCombatId);
            var buff = skill.Action?.CombatUnits?.OfType<BuffCombatUnit>().Single();
            if (buff is null) return false;
            var rank = buff.Ranks[0];
            if (!ApplyActorBuff(target, buff.Buff, rank.Strength, rank.Effect, caster)) return false;
        }

        var before = member.Player.Health;
        var heroBefore = _playerHealth;
        var remaining = ResolveHitReactions(new AttackContact("dummy", PlayerCombatId),
            new HitResult(HitKind.Hit, 100), "physical", "basic-attack", null);
        var absorbed = before - member.Player.Health;
        GD.Print($"[reactioncheck] 圣徒之牺牲：队友应承受 {remaining.Damage}，保护者减伤后承受 {absorbed}");
        return remaining.Damage == 76 && absorbed is > 0 and <= 24 && heroBefore == _playerHealth;
    }

    private void RunNoticeCheck()
    {
        var problems = new List<string>();
        var size = GetViewportRect().Size;
        var (x, y) = InstantMessages.Point(size.X, size.Y);

        ShowHudNotice("法力不足");
        var position = _hudNotice.Position;
        if (MathF.Abs(position.Y - y) > 1f) problems.Add($"纵向 {position.Y:F0}，应为 {y:F0}（三成屏高）");
        if (MathF.Abs(position.X + 280f - x) > 1f) problems.Add($"横向中心 {position.X + 280f:F0}，应为 {x:F0}");

        _choice.Visible = true;
        TickHudNotice(60f);
        var hiddenByChoice = !_hudNotice.Visible;
        _choice.Visible = false;
        if (!hiddenByChoice) problems.Add("选项面板在前面时仍然在画");

        ShowHudNotice("法力不足");

        var alphas = new List<float>();
        for (var step = 0; step < 32 && _hudNotice.Visible; step += 1)
        {
            TickHudNotice(60f);
            alphas.Add(_hudNotice.Visible ? _hudNotice.Modulate.A : 0f);
        }

        var expected = new[] { 1f, 0.75f, 0.5f, 0.25f, 0f };
        var tail = alphas.Skip(Math.Max(0, alphas.Count - expected.Length)).ToArray();
        if (tail.Length != expected.Length || !tail.SequenceEqual(expected))
            problems.Add($"末段透明度 {string.Join("／", tail.Select(value => value.ToString("F2")))}，" +
                         $"应为 {string.Join("／", expected.Select(value => value.ToString("F2")))}");
        if (_hudNotice.Visible) problems.Add("时间到了还在画");

        GD.Print($"[noticecheck] 落点 ({position.X + 280f:F0},{position.Y:F0}) 应 ({x:F0},{y:F0})；" +
                 $"选项在前面时收起={hiddenByChoice}；末段透明度 " +
                 $"{string.Join("／", tail.Select(value => value.ToString("F2")))}；共 {alphas.Count} 帧 → " +
                 $"{(problems.Count == 0 ? "通过" : "失败")}");
        foreach (var problem in problems) GD.Print($"[noticecheck] {problem}");

        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    private void RunPickupCheck()
    {
        var problems = new List<string>();
        var head = _player.Definition.HeadAnchor;
        var expectedY = _player.Position.Y + (head?.Y ?? 0f) + PickupMessageRules.BaseOffsetY;

        _pickupMessages.Enqueue(new Drops.DropReward[] { new Drops.DropReward.MoneyDrop(15_000) }, PlayerCombatId);
        _pickupMessages.Enqueue(new Drops.DropReward[] { new Drops.DropReward.ItemDrop(PlainItemId()) }, PlayerCombatId);

        var now = 1_000L;
        _pickupMessages.Tick(now, 60);
        if (_pickupMessages.ActiveCount != 1) problems.Add($"首条没出现（在演 {_pickupMessages.ActiveCount}）");
        var roots = _pickupMessages.GetChildren().OfType<Node2D>().ToList();
        if (roots.Count > 0 && MathF.Abs(roots[^1].Position.Y - expectedY) > 1f)
            problems.Add($"首条纵距 {roots[^1].Position.Y:F1}，应 {expectedY:F1}（头顶锚点 −37）");

        now += 60;
        _pickupMessages.Tick(now, 60);
        now += 60;
        _pickupMessages.Tick(now, 60);
        if (_pickupMessages.ActiveCount != 2) problems.Add($"120ms 后第二条没出现（在演 {_pickupMessages.ActiveCount}）");
        roots = _pickupMessages.GetChildren().OfType<Node2D>().ToList();
        if (roots.Count > 1 && MathF.Abs(roots[^1].Position.Y - (expectedY + PickupMessageRules.RowSpacing)) > 1f)
            problems.Add($"第二行纵距 {roots[^1].Position.Y:F1}，应 {expectedY + PickupMessageRules.RowSpacing:F1}（行距 12）");

        for (var step = 0; step < 24; step += 1)
        {
            now += 60;
            _pickupMessages.Tick(now, 60);
        }

        roots = _pickupMessages.GetChildren().OfType<Node2D>().ToList();
        if (roots.Count > 1 && roots[^1].Position.Y >= expectedY + PickupMessageRules.RowSpacing)
            problems.Add("停留期结束后没有上飘");

        var more = new List<Drops.DropReward>();
        for (var i = 0; i < 40; i += 1) more.Add(new Drops.DropReward.MoneyDrop(100));
        _pickupMessages.Enqueue(more, PlayerCombatId);
        if (_pickupMessages.PendingCount + _pickupMessages.ActiveCount > PickupMessageRules.Limit)
            problems.Add($"总量 {_pickupMessages.PendingCount + _pickupMessages.ActiveCount}，超上限 32");
        if (_pickupMessages.PendingCount != PickupMessageRules.Limit - 2)
            problems.Add($"入队 {_pickupMessages.PendingCount}，应为 {PickupMessageRules.Limit - 2}（2 条在演）");

        for (var step = 0; step < 170; step += 1)
        {
            now += 60;
            _pickupMessages.Tick(now, 60);
        }

        if (_pickupMessages.ActiveCount != 0) problems.Add($"到寿没收摊（剩 {_pickupMessages.ActiveCount}）");

        GD.Print($"[pickupcheck] 首条/次条落点与行距、上飘、上限 {PickupMessageRules.Limit}、2.4s 收摊 → " +
                 $"{(problems.Count == 0 ? "通过" : "失败")}");
        foreach (var problem in problems) GD.Print($"[pickupcheck] {problem}");

        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    private async void RunFlightCheck()
    {
        var problems = new List<string>();
        var pickup = _loader.Items.Items.GetValueOrDefault("mana-gem")?.Pickup.AsManaPickup();
        if (pickup is null || _map is null)
        {
            GD.Print("[flightcheck] 内容里没有 mana-gem");
            QuitGame(1);
            return;
        }

        _session.GroundLoot.AddFlying(_map.Id, (_position.X, _position.Y),
            (_position.X + 60f, _position.Y, 0), "mana-gem", 600);
        SyncGroundLoot();

        EffectSprite? effect = null;
        foreach (var child in _groundLootView.GetChildren())
            if (child is EffectSprite found) effect = found;
        if (effect is null) problems.Add("飞行段没有特效节点");
        else if (effect.SpeedScale != 1f) problems.Add($"特效速度 {effect.SpeedScale}，应为 1");

        _groundLootView.SetPaused(true);
        if (effect is not null && effect.SpeedScale != 0f) problems.Add("冻结后特效还在播");
        _groundLootView.SetPaused(false);

        for (var frame = 0; frame < 120 && _session.GroundLoot.ForMap(_map.Id).Count > 0 &&
                 _session.GroundLoot.ForMap(_map.Id)[0].Flight is not null; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var after = _session.GroundLoot.ForMap(_map.Id);
        SyncGroundLoot();

        var hasGround = false;
        foreach (var child in _groundLootView.GetChildren())
            if (child is Sprite2D) hasGround = true;
        if (!hasGround) problems.Add($"落地后没有地面小图（剩余掉落 {after.Count}，" +
                                     $"飞行 {(after.Count > 0 ? after[0].Flight is null ? "已结束" : "仍在飞" : "—")}，" +
                                     $"可操控={CanControl()}）");

        GD.Print($"[flightcheck] 飞行特效={(effect is not null ? "有" : "无")}（起始帧对齐、冻结生效），" +
                 $"落地换小图={hasGround} → {(problems.Count == 0 ? "通过" : "失败")}");
        foreach (var problem in problems) GD.Print($"[flightcheck] {problem}");

        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    private string PlainItemId() =>
        _loader.Items.Items.First(pair => pair.Value.Pickup is null && pair.Value.Name is not null).Key;

    private void RunTurnCheck()
    {
        if (_player is not { } player)
        {
            GD.Print("[turncheck] 主角还没建出来");
            QuitGame(1);
            return;
        }

        var ok = true;
        var visual = player.Visual;

        if (!visual.HasAnimation("walk-south") || !visual.HasAnimation("walk-east"))
        {
            GD.Print("[turncheck] 主角缺少行走片段（walk-south／walk-east）");
            QuitGame(1);
            return;
        }

        const int startFrame = 3;
        const float startProgress = 0.6f;
        var eastFrames = visual.GetFrameCount("walk-east");

        visual.Play("walk-south");
        foreach (var layer in visual.Layers) layer.SetFrameAndProgress(startFrame, startProgress);
        visual.Play("walk-east");

        var carriedFrame = visual.Frame;
        var layerFrame = visual.Layers.Count > 0 ? visual.Layers[0].Frame : -1;
        var carriedProgress = visual.Layers.Count > 0 ? visual.Layers[0].FrameProgress : -1f;
        var expectedFrame = startFrame % Math.Max(1, eastFrames);

        var frameOk = carriedFrame == expectedFrame && layerFrame == expectedFrame;
        var progressOk = MathF.Abs(carriedProgress - startProgress) < 0.05f;
        ok &= frameOk && progressOk;

        GD.Print($"[turncheck] 走南第 {startFrame} 帧（帧内 {startProgress:F2}）→ 走东：" +
                 $"帧号 {carriedFrame}（层 {layerFrame}，应为 {expectedFrame}），" +
                 $"帧内 {carriedProgress:F2} → {(frameOk && progressOk ? "接上了" : "丢了进度")}");

        visual.Play("walk-south");
        foreach (var layer in visual.Layers) layer.SetFrameAndProgress(startFrame, startProgress);
        visual.Play("idle-south");
        var idleFrame = visual.Frame;
        var idleOk = idleFrame == 0;
        ok &= idleOk;
        GD.Print($"[turncheck] 走南第 {startFrame} 帧 → 待机：帧号 {idleFrame}（应为 0）");

        visual.Play("idle-south");
        GD.Print($"[turncheck] 通过={(ok ? "是" : "否")}");
        QuitGame(ok ? 0 : 1);
    }

    private sealed class RecordingReactionPort(CombatConditions conditions) : IHitReactionPort
    {
        public List<string> Steps { get; } = [];

        public CombatConditions Conditions => conditions;

        public int ActorAttribute(string id, string key) => 0;

        public void React(SkillReactionEvent action) => Steps.Add(action.Kind);

        public void ReactToBuff(BuffReactionEvent action) => Steps.Add($"buff:{action.Kind}");

        public void LightningOfHellReaction(string casterId, string targetId) => Steps.Add("lightning");

        public void GodOfJusticeReaction(string casterId, string targetId) => Steps.Add("justice");

        public string? SummonerOf(string actorId) => actorId == "summon" ? PlayerCombatId : null;

        public void DisturbanceReaction(string casterId, string targetId) => Steps.Add("disturbance");

        public bool PartySide(string id) => false;

        public IReadOnlyList<string> ActivePartySlots() => [PlayerCombatId];

        public void PartyRevengeReactions(string casterId, string damageKind, string outcome)
        {
        }

        public int EquipmentLifeDrainPerThousand(string id) => 0;

        public bool IsTwoHanded(string id) => false;

        public void MoltenReflection(AttackContact contact, int rate)
        {
        }

        public HitResult HolySacrificeTransfer(AttackContact contact, HitResult hit, string damageKind) => hit;

        public void AttackProc(AttackContact contact, HitResult hit, Vec2? position = null) => Steps.Add("proc");
    }

    private async void BeginTargetCheck()
    {
        var enemy = _enemies.FirstOrDefault(node => !node.Dead && node.Fighter.MaxHealth > 1);
        if (enemy is null)
        {
            GD.Print($"[targetcheck] {_map.Id} 场上没有敌人，换一张有怪的地图（例如 training-dungeon-two）");
            QuitGame(1);
            return;
        }

        PlacePlayer(new Vec2(enemy.Position.X + 14f, enemy.Position.Y));
        PlayerAttack();
        for (var guard = 0; guard < 40 && !_statusHud!.TargetVisible; guard += 1)
        {
            UpdateCombat(60);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        var target = FindEnemy(CombatRuntime.SelectedTargetId(ControlledId) ?? string.Empty) ?? enemy;
        var expected = $"{target.EnemyInfo.Name} (Lv.{target.Fighter.Level})";
        var text = _statusHud!.TargetText;
        var fill = _statusHud.TargetFillWidth;
        var slot = _loader.StatusHud.Target.Gauge.FillWidth;
        float ExpectedFill() => slot * Math.Clamp((float)target.Health / Math.Max(1, target.Fighter.MaxHealth), 0f, 1f);

        var ok = _statusHud.TargetVisible && text == expected && fill > 0f;
        ok &= Mathf.Abs(fill - ExpectedFill()) < 1.5f;
        GD.Print($"[targetcheck] 目标窗显示={_statusHud.TargetVisible}，名字='{text}'（应为 '{expected}'），" +
                 $"血槽填充 {fill:F0}/{slot:F0}（血量 {target.Health}/{target.Fighter.MaxHealth}）");

        if (ok)
        {
            target.ApplyDamage(Math.Max(1, target.Health / 2));
            for (var frame = 0; frame < 3; frame += 1)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var after = _statusHud.TargetFillWidth;
            var shrank = after < fill - 1f && Mathf.Abs(after - ExpectedFill()) < 1.5f;
            ok &= shrank;
            GD.Print($"[targetcheck] 掉血后填充 {after:F0}（血量 {target.Health}/{target.Fighter.MaxHealth}，应约 {ExpectedFill():F0}）");
        }

        if (DisplayServer.GetName() != "headless")
        {
            var directory = ProjectSettings.GlobalizePath("res://.shots");
            DirAccess.MakeDirRecursiveAbsolute(directory);
            var path = System.IO.Path.Combine(directory, "target.png");
            GetViewport().GetTexture().GetImage().SavePng(path);
            GD.Print($"[targetcheck] 截图 → {path}");
        }

        GD.Print($"[targetcheck] 通过：{ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginEnemyCheck()
    {
        if (_map.EnemySpawns.Length == 0 || _mapRoster is null)
        {
            GD.Print($"[enemycheck] {_map.Id} 没有刷怪点，换一张有怪的地图（例如 training-dungeon-two）");
            QuitGame(1);
            return;
        }

        var ok = _enemies.Count > 0 && _enemies.Count == _mapRoster.Spawns.Count;
        GD.Print($"[enemycheck] {_map.Id}：刷怪点 {_map.EnemySpawns.Length}，" +
                 $"档位选中 {_mapRoster.Spawns.Count}，上场 {_enemies.Count}");

        // 每只都要有贴图，否则场上只剩个看不见的碰撞体（原版遇到缺外观会直接抛错）。
        var blank = _enemies.Where(enemy => !enemy.Visual.HasArtwork)
            .Select(enemy => enemy.EnemyInfo.Id).ToArray();
        ok &= blank.Length == 0;
        GD.Print($"[enemycheck] 缺贴图的敌人 {blank.Length} 只{(blank.Length > 0 ? "：" + string.Join(",", blank) : string.Empty)}");

        // 静止怪（aggression none：树丛、罐子、箱子）离得再近也不该挪窝。
        var still = _enemies.FirstOrDefault(enemy => enemy.EnemyInfo.Behavior.Aggression == "none");
        if (still is not null)
        {
            var home = still.Position;
            // 把怪挪到玩家身边（20 像素，攻击距离内），再跑 60 帧 AI：静止怪不该挪窝。
            still.Position = new Vector2(_position.X + 20f, _position.Y);
            var placed = still.Position;
            for (var frame = 0; frame < 60; frame += 1) StepEnemyOnce(still);
            var moved = still.Position.DistanceTo(placed);
            ok &= moved < 0.01f;
            GD.Print($"[enemycheck] 静止怪 {still.EnemyInfo.Id} 位移 {moved:F2} 像素");
            still.Position = home;
        }

        var active = _enemies.FirstOrDefault(enemy =>
            enemy.EnemyInfo.Behavior.Aggression == "active" && enemy.EnemyInfo.Behavior.CanMove);
        if (active is not null)
        {
            var home = active.Position;
            active.Position = new Vector2(_position.X + 60f, _position.Y);
            var start = active.Position;
            var startGap = start.DistanceTo(new Vector2(_position.X, _position.Y));
            for (var frame = 0; frame < 30; frame += 1) StepEnemyOnce(active);
            var gap = active.Position.DistanceTo(new Vector2(_position.X, _position.Y));
            ok &= gap < startGap - 1f;
            GD.Print($"[enemycheck] 主动怪 {active.EnemyInfo.Id} 距离 {startGap:F1} → {gap:F1}");
            active.Position = home;
        }

        // 普攻节奏：把一只主动怪贴到玩家身边，
        // 推进 90 个战斗逻辑帧（约 5.4 秒），玩家必须挨至少一次带数值的命中。
        // 命中派发在 strikeFrame 上、动作周期结束回 idle，都由域层的控制器保证。
        var striker = _enemies.FirstOrDefault(enemy =>
            enemy.EnemyInfo.Behavior.Aggression == "active" && enemy.Attack is not null);
        if (striker is not null)
        {
            var strikerHome = striker.Position;
            striker.Position = new Vector2(_position.X + 12f, _position.Y);

            var healthBefore = _playerHealth;
            // 敌人的动作也走常驻运行时，所以这里按真实的逻辑帧推进（一步 60 毫秒），
            // 而不是单独去推进某个播放器。
            for (var frame = 0; frame < 90; frame += 1) UpdateCombat(60);

            var dealt = healthBefore - _playerHealth;
            ok &= dealt > 0;
            GD.Print($"[enemycheck] 普攻结算：贴身 90 帧，玩家生命 {healthBefore} → {_playerHealth}" +
                     $"（周期 {striker.Attack!.EffectiveCycleFrames} 帧、命中帧 {striker.Attack.StrikeFrame}）");
            striker.Position = strikerHome;
        }

        // 资源恢复脉冲：把战斗时钟推过两个脉冲，主角生命必须回升（成员档每脉冲
        // trunc((960+36×等级)÷10) 点）。受伤之后在营地里也会慢慢回血就靠这一条。
        // 一次补帧最多 4 个逻辑帧，所以要按帧推够两个脉冲（31 × 2 帧）再收工。
        var healthBeforePulse = _playerHealth;
        for (var frame = 0; frame < 64; frame += 1) UpdateCombat(60);
        var recovered = _playerHealth - healthBeforePulse;
        ok &= recovered > 0;
        GD.Print($"[enemycheck] 资源脉冲：{healthBeforePulse} → {_playerHealth}（+{recovered}）");

        var passive = _enemies.FirstOrDefault(enemy =>
            enemy.EnemyInfo.Behavior.Aggression == "passive" && enemy.Attack is not null && enemy.Ai is not null);
        if (passive is not null)
        {
            var passiveHome = passive.Position;
            passive.Position = new Vector2(_position.X + 24f, _position.Y);
            for (var frame = 0; frame < 30; frame += 1) StepEnemyOnce(passive);
            var before = passive.Ai!.CurrentTargetId();
            ThreatSystem.Damage(PlayerCombatId, passive.CombatId, 10);
            for (var frame = 0; frame < 30; frame += 1) StepEnemyOnce(passive);
            var after = passive.Ai.CurrentTargetId();
            ok &= before is null && after == PlayerCombatId;
            GD.Print($"[enemycheck] 仇恨接战：挨打前目标 {before ?? "无"}，挨打后 {after ?? "无"}");
            passive.Position = passiveHome;
        }
        else GD.Print("[enemycheck] 场上没有被动的带普攻敌人，跳过仇恨接战");

        var victim = _enemies.FirstOrDefault(enemy =>
            enemy.SpawnKey is not null && Drops.BreakableKindOf(enemy.EnemyInfo.Id) is null);
        if (victim?.SpawnKey is not { } key)
        {
            GD.Print("[enemycheck] 场上没有带生成点 id 的敌人，无法验证击败");
            QuitGame(1);
            return;
        }

        var spawnBefore = _mapRoster.Source(key);
        var expBefore = _hero?.Player.Experience ?? 0;
        var levelBefore = _hero?.Level ?? 1;
        victim.ApplyDamage(victim.Health);
        KillEnemy(victim, PlayerCombatId);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var gone = spawnBefore is not null &&
                   !_session.CanSpawnEnemy(WorldEnemyRoster.ToEnemySpawn(spawnBefore));
        GD.Print($"[enemycheck] 击败 {key}：名册剩 {_mapRoster.Enemies.Count}，" +
                 $"会话判定可生成={!gone}");

        // 经验：玩家打死普通怪要发经验（升级时经验会清零，所以按「经验变了或升级了」判）。
        var expAfter = _hero?.Player.Experience ?? 0;
        var levelAfter = _hero?.Level ?? 1;
        var earned = expAfter != expBefore || levelAfter > levelBefore;
        ok &= earned;
        GD.Print($"[enemycheck] 击杀经验：{levelBefore} 级 {expBefore} → {levelAfter} 级 {expAfter}");

        var vanishEffects = _outcomes?.ActiveEffects ?? 0;
        var fading = _outcomes?.PendingDeaths ?? 0;
        ok &= vanishEffects > 0 && fading > 0;
        GD.Print($"[enemycheck] 倒下表现：消失特效 {vanishEffects} 个，淡出中 {fading} 只");

        LoadMap(_map.Id, new Vec2(_position.X, _position.Y), _player.Facing);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var rebuilt = _enemies.All(enemy => enemy.SpawnKey != key);
        GD.Print($"[enemycheck] 同图重建后仍在场={!rebuilt}，上场 {_enemies.Count}");

        QuitGame(ok && gone && rebuilt ? 0 : 1);
    }

    private void RunFlightEffectCheck()
    {
        var problems = new List<string>();
        foreach (var combatClass in _loader.Battle.Classes)
        {
            var profile = combatClass.BasicAttack?.ProfileId;
            if (profile is null || !_loader.Battle.BasicAttacks.TryGetValue(profile, out var rule))
            {
                problems.Add($"{combatClass.Id}：普攻规则缺失（{profile}）");
                continue;
            }

            if (rule.Projectile is not { } projectile)
            {
                var swing = rule.Swings.FirstOrDefault();
                var clip = swing is null ? null : BattleContent.EffectClip(swing, "south");
                GD.Print($"[flighteffectcheck] {combatClass.Id}（{profile}）：近战挥击 {swing ?? "无"} → " +
                         $"{(clip is null ? "取不到（错）" : "有片段")}");
                if (clip is null) problems.Add($"{combatClass.Id} 挥击 {swing}");
                continue;
            }

            var node = SpawnFlightVisual(projectile.Effect, _position, 45, directional: true,
                aboveCharacters: true);
            GD.Print($"[flighteffectcheck] {combatClass.Id}（{profile}）：弹道 {projectile.Effect} " +
                     $"heading-45 → {(node is null ? "取不到（错）" : "已生成")}");
            if (node is null) problems.Add($"{combatClass.Id} 弹道 {projectile.Effect}");
            else node.QueueFree();
        }

        var ok = problems.Count == 0;
        GD.Print($"[flighteffectcheck] 通过：{ok}" +
                 (ok ? "（六个职业都有特效）" : $"（{string.Join("，", problems)}）"));
        QuitGame(ok ? 0 : 1);
    }

    private void RunBasicVariantCheck()
    {
        var problems = new List<string>();
        var wardrobe = _loader.Wardrobe;
        var items = _loader.Items;
        var classId = _classId;

        string? ItemOf(string kind, string slot)
        {
            foreach (var (id, item) in items.Items)
            {
                if (item.Kind != kind || item.Equipment is not { } equipment) continue;
                if (equipment.Slot == slot) return id;
            }
            return null;
        }

        ActorDefinition SyntheticActor(CostumeRecipe recipe)
        {
            var clips = new Dictionary<string, ActorClip>();
            foreach (var (name, poseId) in recipe.Poses)
            {
                if (poseId is null || !wardrobe.Poses.TryGetValue(poseId, out var pose)) continue;
                clips[name] = new ActorClip
                {
                    Frames = Math.Max(1, pose.Frames.Count), FrameWidth = 1, FrameHeight = 1,
                };
            }
            return new ActorDefinition { Id = "variant-check", Name = "variant-check", Clips = clips };
        }

        ResolvedBasicAttack Resolve(BasicAttackDefinition rule, ActorDefinition actor, string profileId,
            Dictionary<string, string>? clips = null)
        {
            var binding = new BasicAttackBinding
            {
                ProfileId = profileId,
                Clips = clips ?? new Dictionary<string, string>
                {
                    ["north"] = "attack-north",
                    ["south"] = "attack-south",
                    ["east"] = "attack-east",
                    ["west"] = "attack-west",
                },
            };
            return BasicAttackRules.Resolve(
                new Dictionary<string, BasicAttackDefinition> { [profileId] = rule }, actor, binding);
        }

        bool HasEffect(string name) =>
            BattleContent.AttackEffects.TryGetValue(name, out var directions) && directions.Clips.Count > 0;

        var stances = wardrobe.Stances.Keys.OrderBy(key => key, StringComparer.Ordinal).ToList();
        GD.Print($"[basicvariantcheck] 职业 {classId}：{stances.Count} 组武器姿态、" +
                 $"{wardrobe.DualWieldAttacks?.Count ?? 0} 组双持动作、{wardrobe.FrenzyAttacks?.Count ?? 0} 组狂气动作");

        var checkedStances = 0;
        var dualStances = 0;
        var frenzyStances = 0;
        var skipped = new List<string>();
        foreach (var stanceKey in stances)
        {
            var split = stanceKey.Split(':');
            var mainKind = split[0];
            var offKind = split.Length > 1 ? split[1] : "empty";

            var equipment = new Dictionary<string, string>();
            if (mainKind != "unarmed")
            {
                if (ItemOf(mainKind, "main-hand") is not { } mainId)
                {
                    skipped.Add(stanceKey);
                    continue;
                }
                equipment["main-hand"] = mainId;
            }
            if (offKind != "empty")
            {
                var offSlot = offKind == "shield" ? "off-hand" : "main-hand";
                if (ItemOf(offKind, offSlot) is not { } offId)
                {
                    skipped.Add(stanceKey);
                    continue;
                }
                equipment["off-hand"] = offId;
            }

            CostumeRecipe recipe;
            try
            {
                recipe = WardrobeRules.CostumeRecipe(wardrobe, items, equipment, classId);
            }
            catch (Exception error)
            {
                problems.Add($"{stanceKey} 配方失败（{error.Message}）");
                continue;
            }

            if (recipe.Attack is not { } attack)
            {
                problems.Add($"{stanceKey} 没有普攻规则");
                continue;
            }

            var actor = SyntheticActor(recipe);
            ResolvedBasicAttack resolved;
            try
            {
                resolved = Resolve(attack, actor, "equipped");
            }
            catch (Exception error)
            {
                problems.Add($"{stanceKey} 普攻解析失败（{error.Message}）");
                continue;
            }

            checkedStances += 1;
            var frames = actor.Clips.TryGetValue("attack-south", out var south) ? south.Frames : 0;
            var moves = attack.Swings.Length > 0 ? string.Join("+", attack.Swings)
                : attack.Projectile is { } projectile ? $"{projectile.Effect}（弹道）" : "无挥击（空手）";
            var effectBroken = attack.Swings.Any(name => !HasEffect(name)) ||
                               (attack.Projectile is { } flight && !HasEffect(flight.Effect));
            if (effectBroken) problems.Add($"{stanceKey} 特效缺失（{moves}）");

            var dualNote = "-";
            if (recipe.DualWieldAttack is { } dualAttack)
            {
                dualStances += 1;
                var strikes = dualAttack.Strikes ?? [];
                var hands = strikes.Select(strike => strike.Hand).Distinct().OrderBy(hand => hand, StringComparer.Ordinal);
                if (strikes.Length != 2) problems.Add($"{stanceKey} 双持应两击，实际 {strikes.Length} 击");
                if (string.Join("/", hands) != "main-hand/offhand")
                    problems.Add($"{stanceKey} 双持两手不全（{string.Join("/", hands)}）");
                var missing = dualAttack.Clips.Values.Where(name => !actor.HasClip(name)).ToList();
                if (missing.Count > 0) problems.Add($"{stanceKey} 双持动作缺失（{string.Join("/", missing)}）");
                if (dualAttack.Swings.Any(name => !HasEffect(name)))
                    problems.Add($"{stanceKey} 双持挥击缺失（{string.Join("+", dualAttack.Swings)}）");

                try
                {
                    var dualResolved = Resolve(dualAttack, actor, "dual-wield", dualAttack.Clips);
                    var framesWithStrike = strikes.Select(strike => strike.Frame).Distinct()
                        .Count(frame => BasicAttackRules.StrikesAtFrame(dualResolved, frame).Count > 0);
                    if (framesWithStrike != strikes.Select(strike => strike.Frame).Distinct().Count())
                        problems.Add($"{stanceKey} 双持出手帧取不到击打");
                }
                catch (Exception error)
                {
                    problems.Add($"{stanceKey} 双持解析失败（{error.Message}）");
                }

                dualNote = $"{dualAttack.Clips.GetValueOrDefault("south")}×{strikes.Length}击";
            }

            var frenzyNote = "-";
            if (recipe.FrenzyAttack is { } frenzyAttack)
            {
                frenzyStances += 1;
                var missing = frenzyAttack.Clips.Values.Where(name => !actor.HasClip(name)).ToList();
                if (missing.Count > 0) problems.Add($"{stanceKey} 狂气动作缺失（{string.Join("/", missing)}）");
                if (!frenzyAttack.SwingAfterStrike)
                    problems.Add($"{stanceKey} 狂气应 swingOrder=after-strike");
                if (frenzyAttack.Swings.Any(name => !HasEffect(name)))
                    problems.Add($"{stanceKey} 狂气挥击缺失（{string.Join("+", frenzyAttack.Swings)}）");

                try
                {
                    var resolvedFrenzy = Resolve(frenzyAttack, actor, "frenzy", frenzyAttack.Clips);
                    var (_, strike) = BasicAttackRules.Events(resolvedFrenzy, frenzyAttack.StrikeFrame);
                    if (!strike) problems.Add($"{stanceKey} 狂气出手帧取不到击打");
                    // 挥击与出手可以同帧（短剑狂气就是第 2 帧两件事一起），次序由 swingOrder 决定，
                    // 所以只校「有挥击帧」这一条。
                    if (frenzyAttack.SwingFrame is { } swingFrame && swingFrame >= resolvedFrenzy.EffectiveCycleFrames)
                        problems.Add($"{stanceKey} 狂气挥击帧越出周期（{swingFrame}）");
                }
                catch (Exception error)
                {
                    problems.Add($"{stanceKey} 狂气解析失败（{error.Message}）");
                }

                frenzyNote = $"{frenzyAttack.Clips.GetValueOrDefault("south")}";
            }

            GD.Print($"[basicvariantcheck] {stanceKey}：动作 {frames} 帧／周期 {resolved.EffectiveCycleFrames}，" +
                     $"招式 {moves}，双持 {dualNote}，狂气 {frenzyNote}");
        }

        // 主角自己那份也要按装备解析，不能还停在职业绑定上。
        if (_playerAttack is null && _player is not null) _playerAttack = ResolvePlayerAttack();
        if (_playerAttack is not { } current) problems.Add("主角没有普攻规则");
        else if (current.Definition != (_loader.Wardrobe.Attacks.GetValueOrDefault(
                     CurrentStanceKey()) ?? current.Definition))
            problems.Add("主角普攻不是按当前装备取的");

        var ok = problems.Count == 0;
        GD.Print($"[basicvariantcheck] 覆盖 {checkedStances} 组姿态（双持 {dualStances}、狂气 {frenzyStances}），" +
                 $"跳过 {skipped.Count} 组（内容里没有这种武器：{string.Join("/", skipped)}）");
        GD.Print($"[basicvariantcheck] 通过：{ok}" +
                 (ok ? "（每组武器都有动作与特效）" : $"（{string.Join("，", problems)}）"));
        QuitGame(ok ? 0 : 1);
    }
}
