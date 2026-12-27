using System;
using System.Linq;
using Godot;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>切换操控时，同名技能的等级、耗蓝、起手资格和冷却都要跟着施法者。</summary>
    private async void BeginMemberBarCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        try
        {
            const string skillId = "touch-of-agony";
            const int cost = 40;
            if (_party is null || _hero is null || _skills is null)
                throw new InvalidOperationException("队伍尚未就绪");
            var member = _party.JoinStory("mercenary-portia");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            SyncAllies();
            EnsurePlayerCombat();
            RefreshShortcutPage();
            var original = _actionControls.Slots.Select(slot => slot.Entry).ToArray();
            var heroSlot = Array.FindIndex(original, entry => entry?.Kind == ShortcutEntry.SkillKind);
            if (heroSlot < 0 || original[heroSlot] is not { } heroSkill)
                throw new InvalidOperationException("主角快捷栏缺少起始技能");
            var ally = _allies.Single(entry => entry.MemberId == member.Id);
            if (!SwitchControl(member.Id)) throw new InvalidOperationException("切换伙伴失败");
            _heroAi?.Disable();
            if (!_enemies.Any(enemy => !enemy.Dead)) SpawnArena();
            var feedback = CheckControlledFeedback(member.Id);
            foreach (var enemy in _enemies.Where(enemy => !enemy.Dead))
            {
                enemy.TeleportTo(ally.Node.Position + new Vector2(14f, 0f));
                enemy.HaltMotion();
            }

            var heroCooldowns = CooldownsFor(PlayerCombatId);
            var memberCooldowns = CooldownsFor(member.Id);
            heroCooldowns.Start(skillId, 120);
            _hero.SetMana(0);
            member.SetMana(cost);
            RefreshShortcutPage();
            var slot = Array.FindIndex(_actionControls.Slots.ToArray(), item => item.Entry?.Id == skillId);
            if (slot < 0) throw new InvalidOperationException("伙伴快捷栏缺少起始技能");
            var level = _shortcutActions[slot]?.Level;
            var ready = _actionControls.DebugSlot(slot) is { Disabled: false, FanActive: false } &&
                        ReferenceEquals(_shortcutActions[slot]?.Action, _loader.Skills.Skills[skillId].Companion?.Action);
            var cast = PlayerCastSkill(skillId);
            var spent = cost - member.Player.Mana;
            var isolated = _hero.Player.Mana == 0 && !heroCooldowns.IsReady(skillId);
            RefreshShortcutPage();
            var cooling = _actionControls.DebugSlot(slot) is { Disabled: true, FanActive: true };
            var active = ally.Ai.CombatController.ActiveAction();
            var reset = active?.Skill?.Id == skillId;
            foreach (var reaction in new SkillReactionEvent[]
                     {
                         new PhysicalInstinctEvent { OwnerId = member.Id, ChanceThreshold = 1000 },
                         new PhysicalDefenseInstinctEvent { OwnerId = member.Id, Outcome = "weapon-block", ChanceThreshold = 1000 },
                         new SummonPhysicalSuccessEvent { OwnerId = member.Id },
                         new PhysicalInstinctEvent { OwnerId = member.Id, ChanceThreshold = 0 },
                     })
            {
                memberCooldowns.Start(skillId, 120);
                memberCooldowns.Start(heroSkill.Id, 120);
                if (reaction is SummonPhysicalSuccessEvent)
                {
                    var commands = SkillReactions.Resolve([new CleverFellowReaction { ChanceThreshold = 1000 }],
                        reaction, new FixedReactionPorts());
                    foreach (var command in commands) ApplyReactionCommand(command);
                }
                else React(reaction);
                RefreshShortcutPage();
                var triggered = reaction is not PhysicalInstinctEvent { ChanceThreshold: 0 };
                reset &= memberCooldowns.IsReady(skillId) == triggered && memberCooldowns.IsReady(heroSkill.Id) == triggered &&
                         !heroCooldowns.IsReady(skillId) && _actionControls.DebugSlot(slot).FanActive != triggered &&
                         active == ally.Ai.CombatController.ActiveAction();
            }
            // 施放成功和扣蓝都早于伤害结算。推进到痛苦之击出手，确认伙伴自己能打掉目标的血。
            var victim = active?.TargetId is { } targetId ? FindEnemy(targetId) : null;
            var before = victim?.Health ?? 0;
            var impacts = 0;
            void CountImpact(string name, string variant)
            {
                if (name == "agony-whip") impacts++;
            }
            EffectSpawnedHook += CountImpact;
            Conditions.SetTemporaryAttribute(member.Id, "hitBonus", 2000);
            FinishMemberCast(member.Id);
            Conditions.ClearTemporaryAttribute(member.Id, "hitBonus");
            EffectSpawnedHook -= CountImpact;
            var damage = before - (victim?.Health ?? 0);
            heroCooldowns.Reset();
            ally.Ai.CombatController.Cancel();
            memberCooldowns.Reset();
            member.SetMana(cost - 1);
            _hero.SetMana(_hero.Player.MaxMana);
            RefreshShortcutPage();
            var disabled = _actionControls.DebugSlot(slot) is { Disabled: true, FanActive: false };
            var denied = PlayerCastSkill(skillId);
            var unspent = member.Player.Mana == cost - 1 && memberCooldowns.IsReady(skillId);
            member.SetMana(cost);
            RefreshShortcutPage();
            var recovered = !_actionControls.DebugSlot(slot).Disabled;
            var summon = CheckMemberSummon(member.Id, ally.Ai.CombatController);
            memberCooldowns.Start(heroSkill.Id, 120);
            if (!SwitchControl(PlayerCombatId)) throw new InvalidOperationException("切回主角失败");
            RefreshShortcutPage();
            var restored = original.SequenceEqual(_actionControls.Slots.Select(item => item.Entry)) &&
                           _actionControls.DebugSlot(heroSlot) is { Disabled: false, FanActive: false } &&
                           _shortcutActions[heroSlot]?.Level == _skills.Draft(_loader.Skills, _classId).LevelOf(heroSkill.Id);
            var ok = level == 1 && ready && cast is null && spent == cost && damage > 0 && impacts > 0 &&
                     isolated && cooling && reset && feedback &&
                     disabled && denied == "no-mana" && unspent && recovered && summon && restored;
            GD.Print($"[memberbarcheck] 等级={level} 可用={ready} 施放={cast ?? "成功"} 耗蓝={spent} 扣血={damage} " +
                     $"独立={isolated} 冷却={cooling} 缺蓝禁用={disabled} 拒绝={denied} 未扣费={unspent} " +
                     $"受击特效={impacts} 命中反馈={feedback} 被动清冷却={reset} 恢复={recovered} " +
                     $"伙伴召唤和号令={summon} 切回主角={restored} 通过={ok}");
            QuitGame(ok ? 0 : 1);
        }
        catch (Exception error)
        {
            GD.Print($"[memberbarcheck] {error}");
            QuitGame(1);
        }
    }

    // 只推进已起手的动作，避免主角自动普攻也算进伙伴的伤害。
    private void FinishMemberCast(string memberId)
    {
        for (var i = 0; i < 48 && CombatRuntime.IsCastingSkill(memberId); i++)
            _session.AdvanceCombatFrames(CombatClock.LogicFrameMs, frame =>
            {
                CombatRuntime.Step(frame);
                return true;
            });
    }

    private bool CheckMemberSummon(string memberId, CombatController controller)
    {
        SkillPlayback Playback(string id) => new(id,
            _loader.Skills.SkillForGrowth(id, true).Action ?? throw new InvalidOperationException(id), 1);
        var command = Playback("monster-s-scream");
        if (controller.RequestManualSkill(command) != "unavailable" ||
            controller.RequestManualSkill(Playback("hell-s-pawn")) != "started") return false;
        FinishMemberCast(memberId);
        var summon = _enemies.FirstOrDefault(enemy => enemy.SummonedBy == memberId && !enemy.Dead);
        if (summon is null || !ActiveSummonsOf(memberId) || ActiveSummonsOf(PlayerCombatId)) return false;
        var target = _enemies.First(enemy => !enemy.Dead && !PartySideOf(enemy.CombatId));
        summon.TeleportTo(target.Position + new Vector2(12, 0));
        Conditions.SetTemporaryAttribute(summon.CombatId, "hitBonus", 2000);
        var before = target.Health;
        if (controller.RequestManualSkill(command) != "started" ||
            summon.Combat?.ActiveAction()?.Skill?.Id != "monster-hell-scream") return false;
        FinishMemberCast(memberId);
        return target.Health < before;
    }

    private bool CheckControlledFeedback(string memberId)
    {
        if (_feedbackView is not { } view) return false;
        if (_enemies.Count(enemy => !enemy.Dead) < 2) SpawnArena();
        var actors = _enemies.Where(enemy => !enemy.Dead).Take(2).ToArray();
        if (actors.Length < 2) throw new InvalidOperationException("命中反馈检查需要两个敌人，请用 --map training-dungeon-two");
        var enemyId = actors[0].CombatId;
        var summon = actors[1];
        var original = summon.SummonedBy;
        bool Check(string caster, string target, int digits, bool shake)
        {
            view.CancelShake();
            var before = view.DrawnDigits;
            ShowHitFeedback(new HitResult(HitKind.Critical, 42), target, caster);
            return view.DrawnDigits - before == digits && view.Shaking == shake;
        }
        try
        {
            summon.SummonedBy = memberId;
            return Check(memberId, enemyId, 2, _displaySettings?.CriticalDecorations != false)
                   && Check(summon.CombatId, enemyId, 2, false)
                   && Check(PlayerCombatId, enemyId, 0, false)
                   && Check(enemyId, PlayerCombatId, 2, false)
                   && Check(enemyId, summon.CombatId, 2, false);
        }
        finally
        {
            view.CancelShake();
            summon.SummonedBy = original;
        }
    }
}
