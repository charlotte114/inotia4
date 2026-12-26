using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>
    /// 一名成员倒下：
    /// 记倒、收动作、清状态、从所有目标表里摘掉、撤掉他召唤的东西，播死亡淡出；
    /// 淡出结束（<c>party-defeat:&lt;id&gt;</c> 定时任务）时若全队都没了就叫 <see cref="PlayerDefeated"/>，
    /// 否则把操控权交给还站着的人。主角与伙伴共用这一条管线。
    /// </summary>
    private void MemberDefeated(string id)
    {
        if (_fallen.Contains(id)) return;
        if (ActorNodeOf(id) is not { } node) return;

        _fallen.Add(id);

        if (!ActivePartySlots().Any(member => (VitalsOf(member)?.Health ?? 0) > 0))
            _wipeoutPosition = new Vec2(node.Position.X, node.Position.Y);

        ClearMemberLimits(id);
        Conditions.Remove(id);

        if (id == PlayerCombatId)
        {
            _heroAi?.Disable();
            CombatRuntime.Cancel(PlayerCombatId);
            _player.EndAttack();
            _combatApproach = null;
            _route = null;
        }
        else if (_allies.FirstOrDefault(ally => ally.MemberId == id) is { } ally)
        {
            ally.Fallen = true;
            ally.Ai.Disable();
            CombatRuntime.Cancel(id);
            ally.Node.EndAttack();
            ally.Node.HaltMotion();
        }

        // 所有控制器都不该再盯着这个 id。
        foreach (var member in ActivePartySlots())
            ControlOf(member)?.TargetRemoved(id);

        foreach (var enemy in _enemies.ToList())
        {
            enemy.Ai?.TargetRemoved(id, "inactive");
            if (enemy.SummonedBy == id) RemoveSummon(enemy);
        }

        HaltActor(node);
        var clip = StartDeathFade(id, node);
        var frames = clip is null ? 0 : (int)Math.Ceiling(clip.Frames * 1000.0 / clip.FrameRate / CombatClock.LogicFrameMs);

        void Finish()
        {
            _partyDefeatWork.Remove(id);
            CombatRuntime.Cancel($"party-defeat:{id}");
            if (_deathTweens.Remove(id, out var tween)) tween.Kill();
            if (_defeated || MemberHealth(id) > 0) return;

            if (GodotObject.IsInstanceValid(node)) node.Visible = false;
            var wipe = _party is { } party ? party.OnDefeat(id) : _playerHealth <= 0;
            if (wipe)
            {
                if (_deathTweens.Count == 0) PlayerDefeated();
            }
            else
            {
                SyncControlled();
            }
        }

        _partyDefeatWork[id] = Finish;
        CombatRuntime.Schedule($"party-defeat:{id}", 10 + frames, Finish);
    }

    private void PlayerDefeated()
    {
        if (_defeated) return;

        _defeated = true;
        _feedbackView?.SetPaused(true);
        _outcomes?.SetPaused(true);
        CombatRuntime.SetPaused("control", true);

        foreach (var ally in _allies) ally.Ai.Cancel();
        _heroAi?.Cancel();
        StopEnemies();
        HaltActor(ControlledNode());

        HandleCombatDefeat();
    }

    /// <summary>
    /// 死亡淡出跟着战斗一起冻：暂停期间新倒下的人
    /// 也要立刻停在首帧，不能等下一次暂停状态切换。
    /// </summary>
    private void SyncDeathVisualPause(bool paused)
    {
        if (paused == _deathVisualsPaused) return;
        _deathVisualsPaused = paused;

        foreach (var (id, tween) in _deathTweens)
        {
            if (paused) tween.Pause();
            else tween.Play();

            if (ActorNodeOf(id) is { } node) node.Visual.SpeedScale = paused ? 0f : 1f;
        }
    }

    private void SyncStealthVisuals()
    {
        if (Conditions is null) return;
        // 隐身只影响队员的外观。直接使用当前节点，不按编号重新搜索队伍。
        _player.Visual.SetStealth(Conditions.HasState(PlayerCombatId, "stealthed"));
        foreach (var ally in _allies)
            if (GodotObject.IsInstanceValid(ally.Node))
                ally.Node.Visual.SetStealth(Conditions.HasState(ally.MemberId, "stealthed"));
    }

    private void SyncStatusColors()
    {
        if (Conditions is null) return;
        var frame = (int)_session.CombatTick;
        _player.Visual.PaintStatus(Conditions.AppearanceColors(PlayerCombatId), frame);
        foreach (var ally in _allies)
            if (GodotObject.IsInstanceValid(ally.Node))
                ally.Node.Visual.PaintStatus(Conditions.AppearanceColors(ally.MemberId), frame);
        foreach (var enemy in _enemies)
            enemy.Visual.PaintStatus(Conditions.AppearanceColors(enemy.CombatId), frame);
    }

    private void StopEnemies()
    {
        foreach (var enemy in _enemies)
        {
            Conditions.ClearTemporary(enemy.CombatId);
            enemy.Ai?.Cancel();
            enemy.SummonAi?.Cancel();
            enemy.HaltMotion();
        }
    }

    private ActorClip? StartDeathFade(string id, ActorNode node)
    {
        ActorClip? clip = null;
        if (id != PlayerCombatId)
        {
            var death = "die-" + node.Facing;
            if (node.Definition.Clips.TryGetValue(death, out var found) && node.Definition.HasClip(death))
            {
                clip = found;
                node.Visual.Play(death);
            }
            else
            {
                node.Visual.Pause();
            }
        }
        else
        {
            node.Visual.Pause();
        }

        var delay = clip is null ? 0f : (float)(clip.Frames * 1000.0 / clip.FrameRate / 1000.0);
        var tween = CreateTween();
        if (delay > 0f) tween.TweenInterval(delay);
        tween.TweenProperty(node, "modulate:a", 0f, 10 * CombatClock.LogicFrameMs / 1000f);
        _deathTweens[id] = tween;
        if (_deathVisualsPaused)
        {
            tween.Pause();
            node.Visual.SpeedScale = 0f;
        }

        return clip;
    }

    /// <summary>
    /// 倒下的人被扶起来：撤掉死亡收尾、清状态、
    /// 落到 <paramref name="origin"/> 附近最近的合法位置，恢复可见并回到待机。
    /// 生命必须已经由会话补上；已经为 0 的角色在这里直接返回。
    /// </summary>
    private void ReviveMember(string id, Vec2? origin = null)
    {
        if (MemberHealth(id) <= 0) return;

        CombatRuntime.Cancel($"party-defeat:{id}");
        _partyDefeatWork.Remove(id);
        if (ActorNodeOf(id) is not { } node) return;

        if (_deathTweens.Remove(id, out var tween)) tween.Kill();
        _fallen.Remove(id);
        _dealtDamage.Remove(id);
        Conditions.Remove(id);
        ClearMemberLimits(id);
        ControlOf(id)?.Reset();
        if (id == PlayerCombatId) _heroAi?.Reset();
        else if (_allies.FirstOrDefault(ally => ally.MemberId == id) is { } ally) ally.Fallen = false;

        var from = origin ?? _position;
        var shape = NavigationShape.Of(node.Definition.Collision);
        var ignore = new NavigationIgnore(node);
        var landing = Navigation.NearestBody(shape, from, ignore) ?? Navigation.Nearest(shape, from, ignore);
        node.TeleportTo(new Vector2(landing.X, landing.Y));
        node.Modulate = new Color(1f, 1f, 1f, 1f);
        node.Visual.SpeedScale = 1f;
        node.Visible = true;
        node.SetFacing("south");
        node.EndAttack();

        _outcomes?.Recover(node);
    }

    private ItemResult RevivePartyMember(string id, string item)
    {
        if (_defeated && _party is null) throw new InvalidOperationException("当前无法复活");
        var party = _party ?? throw new InvalidOperationException("队伍不可用");

        var dead = party.ActiveIds.Where(member => !party.Alive(member)).ToList();
        var origin = _wipeoutPosition ?? new Vec2(_player.Position.X, _player.Position.Y);
        var result = party.Revive(id, item);

        foreach (var member in dead)
            if (party.Alive(member)) ReviveMember(member, origin);

        _wipeoutPosition = null;
        _defeated = false;
        _focusTargetId = null;
        if (!party.Alive(party.ControlledId) && party.LivingIds.Count > 0)
            party.SwitchControl(party.LivingIds[0]);
        SyncControlled();
        _audio?.Ui("heal");
        return result;
    }

    public void ReviveForDebug(string id)
    {
        if (_party is null) return;

        var origin = _wipeoutPosition ?? new Vec2(_player.Position.X, _player.Position.Y);
        ReviveMember(id, origin);
        _wipeoutPosition = null;
        _defeated = false;
        _focusTargetId = null;
        if (!_party.Alive(_party.ControlledId) && _party.LivingIds.Count > 0)
            _party.SwitchControl(_party.LivingIds[0]);
        SyncControlled();
        _audio?.Ui("heal");
    }

    public void RevivePartyAtHealer()
    {
        var origin = new Vec2(_player.Position.X, _player.Position.Y);
        var result = PartyRevival.ReviveAtHealer(_session);
        foreach (var id in result.MemberIds) ReviveMember(id, origin);
        SyncControlled();
        _audio?.Ui("heal");
    }

    private void HandleCombatDefeat()
    {
        if (_storyPlaying || _storyResumeQueued || _waitingEncounter is { Length: > 0 })
        {
            _defeatPending = true;
            return;
        }

        ShowCombatDefeat();
    }

    private void SettlePendingDefeat()
    {
        if (!_defeatPending) return;
        _defeatPending = false;

        if (_party is { } party ? party.LivingIds.Count == 0 : _playerHealth <= 0)
        {
            ShowCombatDefeat();
            return;
        }

        _defeated = false;
        _focusTargetId = null;
        foreach (var id in _fallen.ToList())
            if (MemberHealth(id) > 0) ReviveMember(id);
        SyncControlled();
    }

    private void ShowCombatDefeat()
    {
        if (_defeatPanel is null) return;
        _defeatPanel.Open();
    }

    private int PrayerCountInBag() =>
        _bag?.Entries.Where(entry => entry.ItemId == "resurrection-prayer").Sum(entry => entry.Quantity) ?? 0;

    private bool ReviveByPrayer()
    {
        var entry = _bag?.Entries.FirstOrDefault(value => value.ItemId == "resurrection-prayer");
        if (entry is null) return false;

        RevivePartyMember("player", entry.Id);
        return true;
    }

    private async Task RestoreCheckpointAsync()
    {
        var snapshot = _checkpoint.Peek() ?? throw new InvalidOperationException("没有可恢复的检查点");
        GD.Print($"[checkpoint] 回退到 {snapshot.Location.Map} ({snapshot.Location.X:F0},{snapshot.Location.Y:F0})");

        _session.RestoreState(snapshot.Session);
        ResetCombatRuntimeForRestore();

        _pendingWorldRestore = snapshot.World is { HasWorld: true } ? snapshot.World : null;
        _defeated = false;
        _defeatPending = false;
        _fallen.Clear();
        _focusTargetId = null;
        foreach (var tween in _deathTweens.Values) tween.Kill();
        _deathTweens.Clear();
        _partyDefeatWork.Clear();
        _wipeoutPosition = null;

        var facing = snapshot.World.Location.Facing is { Length: > 0 } value ? value : "south";
        LoadMap(snapshot.Location.Map, new Vec2((float)snapshot.Location.X, (float)snapshot.Location.Y), facing);
        SyncControlled();

        RevealWorld();
        RestoreActorPresence(_player);
        foreach (var ally in _allies) RestoreActorPresence(ally.Node);

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void SyncControlled()
    {
        _feedbackView?.CancelShake();
        foreach (var ally in _allies) ally.Ai.Cancel();
        _heroAi?.Cancel();
        _combatApproach = null;
        _route = null;
    }

    private void RestoreActorPresence(ActorNode node)
    {
        node.Modulate = new Color(1f, 1f, 1f, 1f);
        node.Visual.SpeedScale = 1f;
        node.Visible = true;
        node.EndAttack();
        node.Visual.Play("idle-" + node.Facing);
    }

    private void MarkAlreadyFallen(string id)
    {
        if (ActorNodeOf(id) is not { } node) return;
        _fallen.Add(id);
        HaltActor(node);
        node.Visible = false;
    }
}
