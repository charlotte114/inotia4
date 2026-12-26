using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void SetUpPlayerCombat()
    {
        _playerFighter = _panel.ToFighter();
        SetPlayerHealth(_playerHealth);

        GD.Print($"[arena] 主角 {_playerFighter.Level} 级：血 {_playerFighter.MaxHealth}，" +
                 $"攻 {_playerFighter.PhysicalAttack}，减伤 {_playerFighter.PhysicalResistance}‰，" +
                 $"命中 {_playerFighter.HitBase}+{_playerFighter.HitBonus}，暴击 {_playerFighter.CriticalRate}‰");
    }

    private void SpawnArena()
    {
        if (_battle is null) return;

        var definition = _battle.Enemies.FirstOrDefault(enemy => enemy.Id == "enemy-bat-1")
                         ?? _battle.Enemies.First(enemy => enemy.MaxHealth > 1);

        var position = new Vec2(_position.X + 48f, _position.Y);
        if (!_grid.CanStandOnTerrain(position.X, position.Y)) position = _position;

        var enemy = new EnemyNode { Name = $"Enemy-{definition.Id}" };
        _entities.AddChild(enemy);
        enemy.SetupEnemy(definition, _textures);
        enemy.TeleportTo(new Vector2(position.X, position.Y));
        enemy.Home = position;
        AttachEnemyCombat(enemy);
        _enemies.Add(enemy);

        GD.Print($"[arena] 放了 {_enemies.Count} 只 {definition.Name}，空格或 J 攻击");
    }

    private void UpdateCombat(float seconds)
    {
        _pathBudget.Reset();

        var held = Input.IsKeyPressed(Key.Space) || Input.IsKeyPressed(Key.J);
        if (held && !_attackHeld)
        {
            _autoAttack.Engage();
            PlayerAttack();
        }
        _attackHeld = held;

        // 战斗逻辑按 60 毫秒一帧推进（原版世界战斗同一个拍子）：
        // 敌人的出手决策、动作帧、命中派发都排在逻辑帧上，和渲染帧率解耦。
        // 卡顿时最多补 4 帧，避免一次掉帧把伤害结算叠成一串；注意时钟本身也只走
        // 这 4 帧——运行时要求「帧号逐个加一」，时钟跳远了两边的拍子就对不上。
        // 时钟、任务物品生成与冷却都在会话里。
        var deltaMs = Math.Min((long)(seconds * 1000f), 4L * CombatClock.LogicFrameMs);
        _session.AdvanceCombatFrames(deltaMs, frame =>
        {
            Conditions.Update(CombatClock.LogicFrameMs, ApplyPeriodicTick);
            // 锁定的目标不可瞄准（隐身等）就撒手。
            if (_focusTargetId is { } focus && !Conditions.CanTarget(focus)) _focusTargetId = null;
            foreach (var id in ActivePartySlots())
            {
                ResourceCapacityOf(id, "maxHealth");
                ResourceCapacityOf(id, "maxMana");
            }
            // 原版在同一个共有帧里依次调用所有角色的 step()，各自推进自己的决策时钟。
            // 召唤物的决策要用别的动作做完之后的观察，所以拆成两批：
            // 先普通敌人，再记录一轮交战观察，最后才轮到召唤物。
            // 伙伴更早： 里先跑成员生死账，再跑 party AI 的 step。
            foreach (var ally in _allies.ToList())
            {
                var alive = _party?.Alive(ally.MemberId) ?? true;
                if (alive && ally.Fallen) ReviveMember(ally.MemberId);
                else if (!alive && !ally.Fallen) MemberDefeated(ally.MemberId);
            }
            if (_playerHealth > 0 && _fallen.Contains(PlayerCombatId)) ReviveMember(PlayerCombatId);
            else if (_playerHealth <= 0 && !_fallen.Contains(PlayerCombatId) && !_hits.IsAwaitingDefeat(PlayerCombatId))
                MemberDefeated(PlayerCombatId);
            if (ControlledId == PlayerCombatId) _playerCombat?.Update();
            else _allies.FirstOrDefault(ally => ally.MemberId == ControlledId)?.Ai.CombatController.Update();
            foreach (var ally in _allies)
            {
                if (ally.MemberId == ControlledId) continue;
                if (_party?.Alive(ally.MemberId) ?? true) ally.Ai.Step();
            }
            if (ControlledId != PlayerCombatId && _playerHealth > 0) _heroAi?.Step();
            foreach (var enemy in _enemies.ToList())
            {
                if (enemy.Dead) continue;
                if (enemy.SummonAi is null) enemy.Ai?.Step();
            }

            if (PartyFullyEngaged()) _damageCount = 0;

            ObserveSummonCombat();

            foreach (var enemy in _enemies.ToList())
            {
                if (enemy.Dead) continue;
                enemy.SummonAi?.Step();
            }

            foreach (var enemy in _enemies.ToList())
            {
                if (enemy.Dead || enemy.SummonRemainingMs is not { } remaining) continue;
                remaining -= CombatClock.LogicFrameMs;
                if (remaining > 0)
                {
                    enemy.SummonRemainingMs = remaining;
                    continue;
                }

                enemy.SummonRemainingMs = null;
                if (_summonsByOwner.TryGetValue(enemy.SummonedBy ?? "", out var list)) list.Remove(enemy.CombatId);
                CancelEnemyAction(enemy);
                _enemies.Remove(enemy);
                ForgetFocusedEnemy(enemy.CombatId);
                enemy.QueueFree();
            }

            _combatRuntime?.Step(frame);
            // 这一帧跑完还该不该继续补帧：原版在这里读「倒下 / 关闭 / 操控权被拿走」，
            // 返回 false 就停下，剩下的毫秒也不计入时钟余数。Godot 版的这两个条件
            // 由外层（只在可操控时调用）保证，这里如实返回「继续」。
            return true;
        });

        RecoverResources();

        if (_arena && _playerHealth <= 0) ResetArena();
    }

    private void ResetCombatRuntimeForRestore()
    {
        _combatRuntime?.Dispose();
        _combatRuntime = null;

        // 主角控制器与托管 AI 都登记在**旧的那份**运行时上（原版整体重建 world-combat 时
        // 连 heroAi 一起重建）。运行时 Dispose 会清空控制器表，而 EnsurePlayerCombat 见到
        // _playerCombat 非空就早退——不在这里一并作废的话，新运行时里根本没有主角，
        // 按攻击键只会拿到 "no-target"，表现就是读档/回检查点复活后不能普攻。
        // 攻击规则也一并丢掉：回退到检查点后手里的武器可能不是死前那一把。
        _playerCombat = null;
        _playerAttack = null;
        _heroAi = null;
    }

    /// <summary>
    /// 撤掉一只怪身上正在播放的动作。怪被击杀、被剧情撤下或名册离场时都要清，
    /// 否则控制器会停在 attacking，下一次决策也接不上。
    /// </summary>
    private void CancelEnemyAction(EnemyNode enemy)
    {
        enemy.Ai?.Cancel();
        enemy.SummonAi?.Cancel();
        CombatRuntime.Cancel(enemy.CombatId);
        if (GodotObject.IsInstanceValid(enemy)) enemy.EndAttack();
    }

    private void ClearPlaybacks()
    {
        foreach (var enemy in _enemies)
        {
            enemy.Ai?.Cancel();
            enemy.SummonAi?.Cancel();
            CombatRuntime.Cancel(enemy.CombatId);
        }

        _playerCombat?.Cancel();
        _player.EndAttack();
    }

    private void UpdateStoryEncounter()
    {
        if (_waitingEncounter is not { Length: > 0 } id) return;

        var encounter = _session.StoryWorld.Encounter(id);
        if (encounter is null || encounter.Status != "active") return;
        if (encounter.Map != _map.Id) return;

        if (_playerHealth <= 0)
        {
            ResolveStoryEncounter(false);
            return;
        }

        if (_mapRoster?.CompletedEncounters.Any(completed => completed.Id == id) == true)
            ResolveStoryEncounter(true);
    }

    private void ResolveStoryEncounter(bool won)
    {
        var id = _waitingEncounter;
        if (id is null) return;
        _waitingEncounter = null;

        GD.Print($"[encounter] {id} {(won ? "胜利" : "败北")}");

        if (!_story.ResolveEncounter(won))
        {
            // 导演那边已经不在这场遭遇上了：等待期间被别的剧本 Start 顶掉（Start 会清掉
            // pending），或者读档没把等待游标续上。结果照样要落进剧情世界——否则这场
            // 遭遇永远停在 active，名册每次进图都把它算成「在场」，而它那几只怪早已
            // 永久死亡，玩家只会看到一场空，剧情也再没有机会往下走。
            if (_session.StoryWorld.Encounter(id) is { Status: "active" })
            {
                _session.StoryWorld.Apply(new EncounterResultCommand(id, won ? "won" : "lost"));
                GD.Print($"[encounter] {id} 的结果没有剧本可接，直接落进剧情世界");
            }

            GD.Print($"[story] 遭遇 {id} 没有 {(won ? "won" : "lost")} 分支，剧本结束");
            FinishStory(_storyOwnerScript);
            _storyOwnerScript = null;
            return;
        }

        _storyResumeQueued = true;
        Callable.From(ContinueStory).CallDeferred();
    }

    /// <summary>
    /// 一次普攻输入。对应无参分支：
    /// 交给控制器判断能不能出手、打谁、要不要先追近，再由运行时按逻辑帧推进动作。
    /// 冷却不再是场景里的固定毫秒数——节奏由普攻规则的有效周期帧数与攻速决定。
    /// </summary>
    /// <summary>
    /// 站定就接下一击（原版的 <c>autoAttack.next(...)</c> 一段）。
    ///
    /// 原版是「摇杆为空 且 动作回到 idle 且 还选着目标」就再发起一次默认攻击；
    /// 这版多了三条自动走位通道（点地寻路、战斗追近、托管跟随），正在走的时候
    /// 不该被一次普攻打断，所以先确认它们都空着，才是真的「站着」。
    /// </summary>
    private bool StandingAutoAttack()
    {
        if (_route is not null || _combatApproach is not null || _heroFollow is not null) return false;
        if (!_autoAttack.Next(CombatRuntime.SelectedTargetId(ControlledId), CombatRuntime.ActionState(ControlledId)))
            return false;
        PlayerAttack();
        return true;
    }

    private void PlayerAttack()
    {
        if (!CanControl()) return;
        EnsurePlayerCombat();
        CombatRuntime.Request(ControlledId);
    }

    private void MoveEnemies(float seconds)
    {
        foreach (var enemy in _enemies)
        {
            if (enemy.Dead) continue;
            MoveEnemy(enemy, seconds);
        }
    }

    private void MoveEnemy(EnemyNode enemy, float seconds)
    {
        if (!Conditions.CanMove(enemy.CombatId)) return;
        var target = enemy.NextMotionTarget();
        if (target is null)
        {
            enemy.StepMotion(Vec2.Zero, false, enemy.EnemyInfo.Behavior.CanTurn);
            return;
        }

        var from = new Vec2(enemy.Position.X, enemy.Position.Y);
        var delta = target.Value - from;
        var distance = delta.Length;
        if (distance <= 0.001f)
        {
            enemy.StepMotion(Vec2.Zero, false, enemy.EnemyInfo.Behavior.CanTurn);
            return;
        }

        var direction = new Vec2(delta.X / distance, delta.Y / distance);
        var speed = MovementSpeed(enemy.CombatId, enemy.EnemyInfo.Behavior.MoveSpeedPxPerSecond);
        var stepDistance = MathF.Min(distance, speed * seconds);
        var step = MovementSolver.Step(_grid, from, direction * stepDistance, 4f);

        if (step.X != 0f || step.Y != 0f)
        {
            enemy.Position = new Vector2(from.X + step.X, from.Y + step.Y);
            enemy.StepMotion(direction, true, enemy.EnemyInfo.Behavior.CanTurn);
            return;
        }

        enemy.StepMotion(direction, false, enemy.EnemyInfo.Behavior.CanTurn);
    }

    private void StepEnemyOnce(EnemyNode enemy)
    {
        enemy.Ai?.Step();
        MoveEnemy(enemy, 1f / 60f);
    }

    private static string HitKindName(HitKind kind) => kind switch
    {
        HitKind.Miss => "miss",
        HitKind.Critical => "critical",
        HitKind.Hit => "hit",
        HitKind.ShieldBlock => "shield-block",
        HitKind.WeaponBlock => "weapon-block",
        _ => "hit",
    };

    private void FocusEnemy(string? key)
    {
        if (key is not null && _pendingDefeats.Contains(key)) return;
        _focusTargetId = key;
        foreach (var ally in _allies)
            if (ally.MemberId != ControlledId) ally.Ai.Cancel();
        if (ControlledId != PlayerCombatId) _heroAi?.Cancel();
    }

    /// <summary>
    /// 状态栏大面板的点击（锁定目标或回到跟随被控者），挂在
    /// 状态面板 onFocus 上，**不是攻击键**）：有选中目标就锁他，否则回到跟随被控者——
    /// 解除锁定并撤掉被控者的当前动作（<c>cancel(false)</c>：收动作、留特效、清目标）。
    /// </summary>
    private void FocusSelected()
    {
        if (CombatRuntime.SelectedTargetId(ControlledId) is { Length: > 0 } target)
        {
            FocusEnemy(target);
            return;
        }

        FocusEnemy(null);
        CombatRuntime.CancelAndClearTarget(ControlledId);
    }

    /// <summary>
    /// 队员被敌对单位接战就累加连续受击计数。
    /// 普攻与技能两条接触路径共用它，保证只有一处口径。
    ///
    /// 这一行在四个早退门之后（：全灭／已关闭／
    /// 任一方已倒下／任一方待结算阵亡），所以这里同口径先过门再计数——
    /// 给已经倒下的人补刀不该再算「被打第 N 下」。
    /// </summary>
    private void CountPartyHit(string casterId, string targetId)
    {
        if (_defeated) return;
        if (_fallen.Contains(casterId) || _fallen.Contains(targetId)) return;
        if (_pendingDefeats.Contains(casterId) || _pendingDefeats.Contains(targetId)) return;
        if (IsPartyMember(targetId) && !IsPartyMember(casterId)) _damageCount++;
    }

    private void ForgetFocusedEnemy(string key)
    {
        if (_focusTargetId == key) _focusTargetId = null;
    }

    private bool IsPartyMember(string id) => id == PlayerCombatId || _party?.Get(id) is not null;

    private bool IsPartyMemberAlive(string id) =>
        id == PlayerCombatId ? _playerHealth > 0 : _party?.Alive(id) ?? true;

    private bool PartyFullyEngaged()
    {
        var alive = ActivePartySlots().Where(IsPartyMemberAlive).ToList();
        return alive.Count > 0 && alive.All(id => _dealtDamage.Contains(id));
    }

    public Combatant? FindCombatant(string id)
    {
        if (id == PlayerCombatId) return PlayerCombatant();
        // 队伍成员：零生命的成员不给出去——敌人不能把
        // 已经倒下的伙伴当目标（治疗选人走 partyBuffSlots，不看这里）。
        if (FindAllyNode(id) is { } ally)
            return _party is not null && _party.Alive(id) ? AllyCombatant(ally) : null;
        var enemy = FindEnemy(id);
        return enemy is null || enemy.Dead ? null : EnemyCombatant(enemy);
    }

    private PartyAlly? FindPartyAlly(string memberId)
    {
        foreach (var ally in _allies)
            if (ally.MemberId == memberId)
                return GodotObject.IsInstanceValid(ally.Node) ? ally : null;
        return null;
    }

    private PartyAllyNode? FindAllyNode(string memberId) => FindPartyAlly(memberId)?.Node;

    public IReadOnlyList<Combatant> AllCombatants()
    {
        var list = new List<Combatant> { PlayerCombatant() };
        foreach (var ally in _allies) list.Add(AllyCombatant(ally.Node));
        foreach (var enemy in _enemies)
            if (!enemy.Dead) list.Add(EnemyCombatant(enemy));

        return list;
    }

    private void ResetArena()
    {
        SetPlayerHealth(_playerFighter.MaxHealth);
        PlayFadeIn();

        _session.Moved(StartPosition, "south");
        _player.TeleportTo(new Vector2(StartPosition.X, StartPosition.Y));
        ClearPlaybacks();
        _enemies.Clear();
        _threat?.Clear();
        _focusTargetId = null;
        _damageCount = 0;
        SpawnArena();
        GD.Print("[arena] 主角倒下，已重置");
    }

    private void ShowHitFeedback(HitResult hit, string targetId, bool casterControlled,
        string style = "weapon", bool periodic = false)
    {
        var node = ResolveActorNode(targetId);
        if (node is null) return;
        ShowHitFeedback(hit, node, casterControlled, style, periodic);
    }

    /// <summary>
    /// 一次命中的画面反馈。
    ///
    /// 「该画什么」由域层的 <see cref="CombatFeedback"/> 判：可见性、数字分组、冲击类型、是否震屏；
    /// 这里只把结果交给 <see cref="CombatFeedbackView"/> 画出来。
    /// 队伍成员与召唤物在世界里还没有独立实体，所以「我方」目前就等于主角。
    /// </summary>
    private void ShowHitFeedback(HitResult hit, ActorNode target, bool casterControlled,
        string style = "weapon", bool periodic = false)
    {
        if (_feedbackView is null || BattleContent.Feedback is not { } definition) return;

        var isPlayer = ReferenceEquals(target, _player);
        var feedback = new CombatHitFeedback(
            hit,
            style,
            periodic,
            CasterControlled: casterControlled,
            TargetFriendly: isPlayer,
            TargetParty: isPlayer,
            InvolvesControlled: casterControlled || isPlayer);

        var plan = CombatFeedback.Plan(feedback);
        _feedbackView.Show(feedback, target,
            CombatFeedback.Select(feedback, definition, _random.NextDouble,
                _displaySettings?.CriticalDecorations ?? true),
            plan);

        if (plan.Flash) target.Visual.FlashStatus();
    }

    private void SpawnDamageText(Vector2 worldPosition, string text, Color color, bool big = false)
    {
        var label = new Label
        {
            Text = text,
            Position = worldPosition + new Vector2(-8f, -58f),
        };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeConstantOverride("font_size", big ? 22 : 16);
        label.AddThemeConstantOverride("outline_size", 4);
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));

        _entities.AddChild(label);

        var move = CreateTween();
        move.TweenProperty(label, "position", label.Position + new Vector2(0f, -26f), 0.7f);

        var fade = CreateTween();
        fade.TweenProperty(label, "modulate:a", 0f, 0.7f);
        fade.TweenCallback(Callable.From(label.QueueFree));
    }
}
