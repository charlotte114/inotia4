using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginNearCheck()
    {
        _hold = true;

        StoryEventTrigger? target = null;
        MapNpc? beside = null;
        foreach (var trigger in _loader.Campaign.EventTable.Triggers)
        {
            if (trigger.Source != "near" || trigger.Near.Length == 0) continue;
            if (trigger.Condition.ValueKind == JsonValueKind.Object && !_story.MeetsTriggerCondition(trigger)) continue;

            var npc = _npcs.FirstOrDefault(candidate =>
                candidate.ActorId == trigger.Near &&
                (trigger.NearCharacterId is not { Length: > 0 } wanted || candidate.CharacterId == wanted) &&
                candidate.Node is not null && IsInstanceValid(candidate.Node) && candidate.Node.Visible);
            if (npc is null) continue;

            target = trigger;
            beside = npc;
            break;
        }

        if (target is null || beside is null)
        {
            GD.Print("[nearcheck] 本图没有可测的近身事件，跳过");
            QuitGame(0);
            return;
        }

        var spot = new Vec2(beside.Node.Position.X, beside.Node.Position.Y);
        GD.Print($"[nearcheck] 样本 {target.Id}：靠近 {target.Near}（{beside.CharacterId}）@({spot.X:F0},{spot.Y:F0})");

        void StandAt(float x, float y)
        {
            _session.Moved(new Vec2(x, y), "south");
            _player.Position = new Vector2(x, y);
            _route = null;
            _combatApproach = null;
        }

        StandAt(spot.X + 90f, spot.Y);
        var matchedFar = TriggerPlaceMatches(target);
        GD.Print($"[nearcheck] 90 像素外命中={matchedFar}（应为 False）");

        StandAt(spot.X + 20f, spot.Y);
        var matchedNear = TriggerPlaceMatches(target);
        var fired = false;
        for (var frame = 0; frame < 300 && !fired; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            fired = _debugTriggerFires >= 1;
        }

        GD.Print($"[nearcheck] 身边 20 像素命中={matchedNear}，起演={fired}");
        var ok = !matchedFar && matchedNear && fired;
        GD.Print($"[nearcheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private void BeginSpeedCheck()
    {
        _hold = true;

        if (_map is null)
        {
            GD.Print("[speedcheck] 地图还没建好");
            QuitGame(1);
            return;
        }

        var cells = _map.Water;
        if (cells is not { Length: > 0 })
        {
            GD.Print("[speedcheck] 本图没有水格，跳过");
            QuitGame(0);
            return;
        }

        // ① 水格：取第一格的中心（水格在内容里都是可站的，能不能站由 blocked 决定）。
        var water = CellCentre(cells[0]);
        if (water is null)
        {
            GD.Print("[speedcheck] 水格索引越界");
            QuitGame(1);
            return;
        }

        Vec2? land = null;
        for (var index = 0; index < _map.Columns * _map.Rows && land is null; index++)
        {
            if (_grid.IsBlocked(index % _map.Columns, index / _map.Columns)) continue;
            var point = CellCentre(index);
            if (point is { } candidate && !_grid.IsWater(candidate)) land = candidate;
        }

        if (land is null)
        {
            GD.Print("[speedcheck] 找不到可站的干燥格");
            QuitGame(1);
            return;
        }

        void StandAt(Vec2 point)
        {
            _session.Moved(point, "south");
            _player.Position = new Vector2(point.X, point.Y);
        }

        StandAt(land.Value);
        var landSpeed = MovementSpeed(PlayerCombatId, PlayerSpeed);

        StandAt(water.Value);
        var waterSpeed = MovementSpeed(PlayerCombatId, PlayerSpeed);

        var attribute = AttributeOf(PlayerCombatId, "moveSpeed");
        var immune = _loader.Battle.Enemies.Count(enemy => enemy.WaterImmune == true);

        GD.Print($"[speedcheck] 岸上 {landSpeed}（期望 {MathF.Truncate(PlayerSpeed)}）、" +
                 $"水里 {waterSpeed}（期望 {MathF.Truncate(MovementSpeedRule.Apply(PlayerSpeed, 1, 1000, true))}）");
        GD.Print($"[speedcheck] moveSpeed 属性 {attribute}（期望 1000）、涉水豁免敌人 {immune} 只");

        var ok = landSpeed == MathF.Truncate(PlayerSpeed) &&
                 waterSpeed == MathF.Truncate(MovementSpeedRule.Apply(PlayerSpeed, 1, 1000, true)) &&
                 attribute == MovementSpeedRule.NeutralMoveSpeed &&
                 immune > 0;
        GD.Print($"[speedcheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }

    /// <summary>
    /// <c>--sprintcheck</c>：按住普攻键疾跑的链路自检。
    ///
    /// 直接驱动那条移动路径与普攻键的按下，核对五件事：正常走位量出基准位移、
    /// 安全状态下按住会按 1.5 倍走且走路动作随之放快、松开回落到正常、
    /// 中途敌人进入察觉范围会当场停且按住不放不跑也不自动出手、
    /// 必须松开再按才会走正常普攻。
    /// </summary>
    private async void BeginSprintCheck()
    {
        _hold = true;
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);
        foreach (var existing in _enemies.ToList()) KillEnemy(existing, null);

        var spot = FindSprintRunSpot();
        if (spot is null)
        {
            GD.Print("[sprintcheck] 找不到一段够长的空地，换一张开阔地图跑");
            QuitGame(1);
            return;
        }

        var problems = new List<string>();
        var pointer = 9100;
        const int frames = 30;
        var seconds = 1f / 60f;

        void Release() =>
            _actionControls._Input(new InputEventScreenTouch { Pressed = false, Index = pointer });

        void Teleport(Vec2 point)
        {
            _session.Moved(point, "south");
            _player.Position = new Vector2(point.X, point.Y);
        }

        // ① 先量一段正常走位，作为后面对比的基准。
        Release();
        UpdateSprintInput(true);
        if (_sprintGate.Sprinting) problems.Add("没按住普攻键却起跑");

        var start = _position;
        for (var frame = 0; frame < frames; frame += 1) StepPlayerMotion(new Vec2(1f, 0f), seconds);
        var normal = _position.X - start.X;
        var expectedNormal = MovementSpeed(PlayerCombatId, PlayerSpeed) * frames * seconds;

        // 埋伏在静止时保留，接受方向输入的第一步就应使用减速后的速度。
        Teleport(spot.Value);
        var ambush = BattleContent.Skills["ambush"].Action?.CombatUnits?.OfType<BuffCombatUnit>().Single().Ranks[0]
            ?? throw new InvalidOperationException("缺少埋伏增益");
        ApplyActorBuff(PlayerCombatId, "ambush", ambush.Strength, ambush.Effect, PlayerCombatId);
        StepPlayerMotion(Vec2.Zero, seconds);
        if (!Conditions.HasState(PlayerCombatId, "ambush")) problems.Add("原地不动时埋伏提前解除");
        start = _position;
        StepPlayerMotion(new Vec2(1f, 0f), seconds);
        var firstStep = _position.X - start.X;
        if (Conditions.HasState(PlayerCombatId, "ambush") ||
            Math.Abs(firstStep - MovementSpeedRule.Apply(PlayerSpeed, 1, 250, false) * seconds) > 0.01f)
            problems.Add($"手动走位未解除埋伏或首步未减速，位移 {firstStep:F2}");
        Conditions.RemoveBuff(PlayerCombatId, "ambush-recovery");
        Teleport(spot.Value);

        // ② 安全状态下按住普攻键：位移按 1.5 倍，走路动作随之放快。
        if (!_actionControls.DebugPressAttack(pointer)) problems.Add("普攻键按下没被受理");
        UpdateSprintInput(true);
        if (!_sprintGate.Sprinting) problems.Add("安全状态下按住普攻键没有进入疾跑");

        start = _position;
        for (var frame = 0; frame < frames; frame += 1) StepPlayerMotion(new Vec2(1f, 0f), seconds);
        var sprint = _position.X - start.X;
        var expectedSprint = MovementSpeed(PlayerCombatId, PlayerSpeed, SprintRule.SpeedMultiplier)
                            * frames * seconds;

        if (Math.Abs(sprint - expectedSprint) > 0.5f)
            problems.Add($"疾跑位移 {sprint:F2}，期望 {expectedSprint:F2}");
        SyncSprintPlayback();
        if (Math.Abs(_player.Visual.SpeedScale - (float)SprintRule.SpeedMultiplier) > 0.001f)
            problems.Add($"疾跑时动作倍速 {_player.Visual.SpeedScale:F3}，期望 {(float)SprintRule.SpeedMultiplier:F3}");

        // ③ 松开：立刻回到正常速度，走路动作也放回原速。
        Release();
        UpdateSprintInput(true);
        if (_sprintGate.Sprinting) problems.Add("松开后仍在疾跑");
        _sprintApplied = false;   // 等价于下一个物理步开头的清零，动作同步只看这一帧有没有走

        StepPlayerMotion(Vec2.Zero, seconds);
        SyncSprintPlayback();
        if (Math.Abs(_player.Visual.SpeedScale - 1f) > 0.001f)
            problems.Add($"松开后动作倍速 {_player.Visual.SpeedScale:F3}，期望 1");

        // ④ 跑到中途敌人进入察觉范围：当场停；按住不放不跑、也不自动出手。
        Teleport(spot.Value);
        if (!_actionControls.DebugPressAttack(pointer)) problems.Add("普攻键再次按下没被受理");
        UpdateSprintInput(true);
        if (!_sprintGate.Sprinting) problems.Add("打断用例起跑失败");

        for (var frame = 0; frame < 5; frame += 1) StepPlayerMotion(new Vec2(1f, 0f), seconds);

        var active = _loader.Battle.Enemies.FirstOrDefault(enemy => enemy.Behavior.Aggression == "active");
        if (active is null)
        {
            problems.Add("内容里没有主动怪定义，无法测被察觉范围打断");
        }
        else
        {
            if (SpawnEnemyForCheck(active, ControlPosition) is null) problems.Add("主动怪召不出来");
            UpdateSprintInput(true);
            if (_sprintGate.Sprinting) problems.Add("敌人进入察觉范围后仍在疾跑");
            if (SprintAllowed()) problems.Add("敌人进入察觉范围后仍判定可以疾跑");

            start = _position;
            for (var frame = 0; frame < 10; frame += 1) StepPlayerMotion(new Vec2(1f, 0f), seconds);
            var held = _position.X - start.X;
            var expected = MovementSpeed(PlayerCombatId, PlayerSpeed) * 10f * seconds;
            if (Math.Abs(held - expected) > 0.5f)
                problems.Add($"被打断后按住不放仍走了 {held:F2}（期望 {expected:F2}，即普通速度）");
            if (CombatRuntime.SelectedTargetId(ControlledId) is not null ||
                CombatRuntime.ActionState(ControlledId) != CombatState.Idle)
                problems.Add("被打断后按住不放却自动出手了");

            // ⑤ 松开再按：这次才会走正常普攻。
            Release();
            UpdateSprintInput(true);
            if (!_actionControls.DebugPressAttack(pointer)) problems.Add("松开重按的普攻键没被受理");
            else
            {
                UpdateSprintInput(true);
                if (CombatRuntime.ActionState(ControlledId) == CombatState.Idle ||
                    CombatRuntime.SelectedTargetId(ControlledId) is null)
                    problems.Add("松开重按后没有正常出手");
            }
        }

        Release();
        GD.Print($"[sprintcheck] 正常 {normal:F2}（期望 {expectedNormal:F2}）、疾跑 {sprint:F2}（期望 {expectedSprint:F2}），" +
                 $"问题 {problems.Count} 条");
        foreach (var problem in problems) GD.Print($"[sprintcheck] {problem}");
        GD.Print(problems.Count == 0 ? "[sprintcheck] 通过" : "[sprintcheck] 失败");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    /// <summary>找一段向右足够长的空地，而且脚边没有可交互对象，保证疾跑测试不被别的机制带走。</summary>
    private Vec2? FindSprintRunSpot()
    {
        if (_map is null || _player is null) return null;
        var box = _player.Definition.Collision;

        for (var index = 0; index < _map.Columns * _map.Rows; index += 1)
        {
            var centre = CellCentre(index);
            if (centre is null) continue;

            var point = centre.Value;
            if (!_grid.CanStandOnTerrain(point.X, point.Y) || _grid.IsWater(point)) continue;
            if (!ClearSprintRun(point, box)) continue;

            TeleportHero(point);
            UpdateInteraction();
            if (_nearNpc is null) return point;
        }

        return null;
    }

    private bool ClearSprintRun(Vec2 point, CollisionBox box)
    {
        for (var probe = 12f; probe < 96f; probe += 12f)
        {
            var applied = MovementSolver.Step(_grid, point, new Vec2(probe, 0f),
                body: new Rect(box.X, box.Y, box.Width, box.Height));
            if (applied.X != probe) return false;
        }

        return true;
    }

    private void TeleportHero(Vec2 point)
    {
        _session.Moved(point, "south");
        _player.Position = new Vector2(point.X, point.Y);
    }

    private Vec2? CellCentre(int index)
    {
        if (_map is null || index < 0 || index >= _map.Columns * _map.Rows) return null;
        var size = _map.TileSize;
        return new Vec2(index % _map.Columns * size + size / 2f, index / _map.Columns * size + size / 2f);
    }

    private async void BeginSwitchCheck()
    {
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            GD.Print("[switchcheck] 内容里没有伙伴定义");
            QuitGame(1);
            return;
        }

        try
        {
            _party?.JoinStory(definitionId);
        }
        catch (Exception error)
        {
            GD.Print($"[switchcheck] 伙伴入队失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SyncAllies();
        var ally = _allies.FirstOrDefault();
        if (ally is null)
        {
            GD.Print("[switchcheck] 伙伴实体没有上场");
            QuitGame(1);
            return;
        }

        if (!SwitchControl(ally.MemberId) || ControlledId != ally.MemberId)
        {
            GD.Print("[switchcheck] 切换操控失败");
            QuitGame(1);
            return;
        }
        GD.Print($"[switchcheck] 操控切给 {ally.MemberId}，主角 ({_position.X:F0},{_position.Y:F0})");

        // 大面板头像必须跟着操控者换：切到伙伴后
        // 还挂着主角那张，玩家看到的就是「头像跟当前操控的角色不匹配」。
        _statusHud?.Refresh();
        var expectedPortrait = HudPortraitFor(ControlledId);
        if (expectedPortrait is not null && _statusHud?.PlayerPortraitDebug != expectedPortrait)
        {
            GD.Print($"[switchcheck] 大面板头像没跟着换：{_statusHud?.PlayerPortraitDebug ?? "无"}（应为 {expectedPortrait}）");
            QuitGame(1);
            return;
        }
        GD.Print($"[switchcheck] 大面板头像 {_statusHud?.PlayerPortraitDebug ?? "无"}，与操控者一致");

        var moved = false;
        for (var offset = 120f; offset <= 240f; offset += 8f)
        {
            var candidate = new Vec2(_position.X + offset, _position.Y);
            var snapped = NearestSummonSpot(candidate, ally.Node.Definition.Collision);
            if (snapped is not { } spot || GoalQuery.Distance(spot, _position) < 100f) continue;
            ally.Ai.Cancel();
            ally.Node.Position = new Vector2(spot.X, spot.Y);
            moved = true;
            break;
        }
        if (!moved)
        {
            GD.Print("[switchcheck] 找不到 100px 外的合法落点");
            QuitGame(1);
            return;
        }
        ally.Node.HaltMotion();
        var heroPosBefore = new Vec2(_position.X, _position.Y);
        var allyPos = new Vec2(ally.Node.Position.X, ally.Node.Position.Y);

        for (var frame = 0; frame < 240; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var heroDrift = GoalQuery.Distance(new Vec2(_position.X, _position.Y), heroPosBefore);
        var heroToAlly = GoalQuery.Distance(new Vec2(_position.X, _position.Y), allyPos);
        // 被控的伙伴这 240 帧里没有输入，位置就该一动不动。托管 AI 曾经会把它拖着走
        // （主角 AI 的跟随／追近走的是「挪被控者」那条路），所以这里把它一起钉住。
        var allyDrift = GoalQuery.Distance(new Vec2(ally.Node.Position.X, ally.Node.Position.Y), allyPos);
        GD.Print($"[switchcheck] 主角移动 {heroDrift:F0}px，距伙伴 {heroToAlly:F0}px，" +
                 $"被控伙伴自己移了 {allyDrift:F0}px，主角 AI {_heroAi?.ActionState().ToString() ?? "无"}");
        if (allyDrift > 8f)
        {
            GD.Print("[switchcheck] 被控伙伴被托管 AI 拖着自己走了");
            QuitGame(1);
            return;
        }
        if (heroDrift < 40f || heroToAlly > 72f)
        {
            GD.Print("[switchcheck] 主角没有跟上来（托管 AI 未生效）");
            QuitGame(1);
            return;
        }

        // —— 普攻打给被控的伙伴 ——
        // 挑离伙伴最近的活怪，落点必须真的贴上（搜索半径 64px 内），否则普攻请求会 no-target。
        var target = _enemies.Where(enemy => !enemy.Dead)
            .OrderBy(enemy => GoalQuery.Distance(new Vec2(ally.Node.Position.X, ally.Node.Position.Y),
                new Vec2(enemy.Position.X, enemy.Position.Y)))
            .FirstOrDefault();
        if (target is not null)
        {
            var enemyHealthBefore = VitalsOf(target.CombatId)?.Health ?? 0;
            var landed = false;
            for (var attempt = 0; attempt < 3 && !landed; attempt++)
            {
                var nearEnemy = NearestSummonSpot(new Vec2(target.Position.X, target.Position.Y),
                    ally.Node.Definition.Collision) ?? new Vec2(target.Position.X, target.Position.Y);
                if (GoalQuery.Distance(nearEnemy,
                        new Vec2(target.Position.X, target.Position.Y)) > 48f)
                    continue;
                ally.Node.Position = new Vector2(nearEnemy.X, nearEnemy.Y);
                ally.Ai.Cancel();
                for (var frame = 0; frame < 60; frame++)
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var request = CombatRuntime.Request(ControlledId);
                PlayerAttack();
                var distance = GoalQuery.Distance(new Vec2(ally.Node.Position.X, ally.Node.Position.Y),
                    new Vec2(target.Position.X, target.Position.Y));
                GD.Print($"[switchcheck] 第 {attempt + 1} 次请求：{request.Reason ?? "started"}，" +
                         $"距怪 {distance:F0}px，落点合法 {nearEnemy}");
                for (var frame = 0; frame < 300; frame++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (_dealtDamage.Contains(ally.MemberId)) break;
                }

                landed = _dealtDamage.Contains(ally.MemberId);
            }

            var enemyHealthAfter = VitalsOf(target.CombatId)?.Health ?? 0;
            GD.Print($"[switchcheck] 伙伴普攻：怪生命 {enemyHealthBefore}→{enemyHealthAfter}，" +
                     $"伙伴 AI {ally.Ai.ActionState()}");
            if (!landed)
            {
                GD.Print("[switchcheck] 被控伙伴的普攻没有落到怪身上");
                QuitGame(1);
                return;
            }
        }

        if (!SwitchControl(PlayerCombatId) || ControlledId != PlayerCombatId)
        {
            GD.Print("[switchcheck] 切回主角失败");
            QuitGame(1);
            return;
        }
        _statusHud?.Refresh();
        if (_party?.Get(ally.MemberId) is not { } companion ||
            _statusHud?.MemberPortraitDebug(ally.MemberId)?.Texture is not { } original)
        {
            GD.Print("[switchcheck] 伙伴小头像缺失");
            QuitGame(1);
            return;
        }
        companion.SetHealth(0);
        _statusHud.Refresh();
        var keptPortrait = _statusHud.MemberPortraitDebug(ally.MemberId)?.Texture == original;
        var revived = _party.ReviveFallen(100);
        _statusHud.Refresh();
        if (!keptPortrait || revived != 1 || _statusHud.MemberPortraitDebug(ally.MemberId)?.Texture != original)
        {
            GD.Print("[switchcheck] 伙伴阵亡或复活时头像被替换，或复活失败");
            QuitGame(1);
            return;
        }
        GD.Print("[switchcheck] 通过，伙伴阵亡和复活均保留本人头像");
        if (!_hold) QuitGame();
    }
}
