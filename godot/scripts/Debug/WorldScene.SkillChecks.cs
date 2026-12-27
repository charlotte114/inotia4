using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void RunSkillCheck()
    {
        var catalog = _loader.Skills;
        var actions = 0;
        var events = 0;
        var units = 0;
        var needsTarget = 0;
        var repeats = 0;
        var effectNames = 0;
        var failed = false;

        foreach (var (id, skill) in catalog.Skills)
        {
            if (skill.Action is not { } action) continue;
            actions += 1;
            events += action.Events.Count;
            units += action.CombatUnits?.Count ?? 0;
            if (action.RequiresTarget == true) needsTarget += 1;
            if (action.Repeat is not null) repeats += 1;

            if (action.EffectNames is null)
            {
                GD.PrintErr($"[skillcheck] {id} 没有编译特效清单");
                failed = true;
                continue;
            }

            effectNames += action.EffectNames.Length;
        }

        GD.Print($"[skillcheck] 技能 {catalog.Skills.Count}，主动动作 {actions}，事件 {events}，" +
                 $"结算单元 {units}，需要站位 {needsTarget}，连续施放 {repeats}，特效名 {effectNames}");

        if (catalog.Skills.GetValueOrDefault("dark-strike")?.Action is { } sample &&
            catalog.Class("dark-knight") is { } knight)
            GD.Print($"[skillcheck] dark-strike 冷却 {sample.CooldownFrames} 帧，" +
                     $"动作 {new SkillPlayback("dark-strike", sample).SourceFrames(knight.Actor, "south")} 帧，" +
                     $"第 8 帧事件 {SkillActionRules.SkillEvents(sample, 8).Count}，" +
                     $"站位 {SkillActionRules.NeedsTarget(sample)}");

        if (!CheckRearTeleport()) failed = true;
        QuitGame(failed ? 1 : 0);
    }

    private bool CheckRearTeleport()
    {
        var originalGrid = _grid;
        var originalNavigation = _navigation;
        var originalPosition = _position;
        try
        {
            var port = new PlayerCombatPort(this);
            var start = new Vec2(128, 224);
            PlacePlayer(start);
            var caster = new Combatant(PlayerCombatId, "party", start, _player.Definition.Collision);
            var target = new Combatant("dummy", "hostile", new Vec2(128, 128),
                new CollisionBox { Y = -32, Height = 64 }, "south");
            Vec2? Landing(int wall)
            {
                var blocked = new bool[32 * 32];
                if (wall >= 0) Array.Fill(blocked, true, wall * 32, 32);
                _grid = new CollisionGrid(new MapDefinition
                {
                    TileSize = 8, Columns = 32, Rows = 32, Blocked = blocked,
                });
                _navigation = new NavigationWorld("raid", _grid, () => []);
                return RearTeleportRules.Plan(caster, target,
                    point => port.CanPlaceBody(point) == true, point => port.CanReach(point) == true, _grid.Bounds);
            }
            var rear = Landing(-1);
            var side = Landing(13);
            var separated = rear is { } spot && port.CanPlaceBody(spot) == true && port.CanReach(spot) == false;
            var none = Landing(25);
            GD.Print($"[skillcheck] 黑暗奇袭 背后={rear} 隔墙={separated} 侧面={side} 四面封闭={none is null}");
            return separated && side is { Y: 128 } && none is null;
        }
        finally
        {
            _grid = originalGrid;
            _navigation = originalNavigation;
            PlacePlayer(originalPosition);
        }
    }

    private Dictionary<string, int>? _skillDamageForCheck;

    /// <summary>
    /// 按职业逐个实放主动技能。直接攻击要扣血，黑暗之击还要获得剑之灵魂。
    /// <c>--skillplaycheck --map training-dungeon-two --class dark-knight</c>。
    /// </summary>
    private async void BeginSkillPlayCheck()
    {
        _autoSaver.Suspend();
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        EnsurePlayerCombat();
        // 自检期间免疫：站着让每门技能跑完，不能中途被怪打死。
        SetInvincible(PlayerCombatId, true);
        var damageBySkill = new Dictionary<string, int>();
        _skillDamageForCheck = damageBySkill;

        void StageTarget(SkillAction action)
        {
            bool Hostile(EnemyNode enemy) => !enemy.Dead && !PartySideOf(enemy.CombatId);
            if (!_enemies.Any(Hostile)) SpawnArena();
            // 奇袭要有可通行的落点，不能把靶子叠在施法者身上。
            var distance = action.RearTeleport is null ? 14f : 40f;
            var targets = _enemies.Where(Hostile).ToList();
            foreach (var enemy in targets)
            {
                enemy.TeleportTo(new Vector2(_position.X + distance, _position.Y));
                RestoreEnemyHealth(enemy, enemy.Fighter.MaxHealth);
                enemy.HaltMotion();
            }
            // 优先选能承受多段攻击的怪，避免只打到 1 点血的箱子。
            if (SkillActionRules.NeedsTarget(action) && targets.MaxBy(enemy => enemy.Health) is { } target)
                _playerCombat?.SelectTarget(target.CombatId);
        }

        var catalog = _loader.Skills;
        var characterClass = catalog.Class(_classId);
        if (characterClass is null)
        {
            GD.Print($"[skillplaycheck] 职业 {_classId} 不在内容里");
            QuitGame(1);
            return;
        }

        // 该职业的主动技能；把该职业的每一门都记为已学（冒烟验「能不能放」，不是「学没学」）。
        var skillIds = characterClass.SkillIds
            .Where(id => catalog.Skills.GetValueOrDefault(id)?.Action is not null)
            .Distinct()
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        var started = 0;
        var rejected = new List<string>();
        var failures = new List<string>();

        foreach (var skillId in skillIds)
        {
            var action = catalog.Skills[skillId].Action ?? throw new InvalidOperationException(skillId);
            PrepareSkillsForCheck();
            CombatRuntime.CancelAttack(ControlledId);
            StageTarget(action);
            // 排除随机闪避，仍走实际的命中、伤害和扣血流程。
            Conditions.SetTemporaryAttribute(PlayerCombatId, "hitBonus", 2000);
            _playerDispatchedFrames = 0;

            string? failure;
            try
            {
                failure = PlayerCastSkill(skillId);
            }
            catch (Exception error)
            {
                failures.Add($"{skillId} 起手抛异常：{error.GetType().Name}: {error.Message}");
                continue;
            }

            if (failure is not null)
            {
                rejected.Add($"{skillId}:{failure}");
                continue;
            }

            started += 1;

            var settled = false;
            for (var frame = 0; frame < 240; frame += 1)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                if (CombatRuntime.ActionState(ControlledId) == CombatState.Idle)
                {
                    settled = true;
                    break;
                }
            }

            if (!settled)
                failures.Add($"{skillId} 起手后 240 帧仍停在 {CombatRuntime.ActionState(ControlledId)}");
            var clip = characterClass.Actor.Clips[SkillActionRules.SkillClipName(skillId, "south")];
            if (action.Repeat is null && _playerDispatchedFrames != clip.Frames)
                failures.Add($"{skillId} 实际派发 {_playerDispatchedFrames} 帧，技能动作 {clip.Frames} 帧");
            if (skillId == "dark-strike")
            {
                var damage = damageBySkill.GetValueOrDefault(skillId);
                var bonus = Conditions.Attribute(PlayerCombatId, "skillDamageBonus", 0);
                GD.Print($"[skillplaycheck] 黑暗之击 {_playerDispatchedFrames} 帧，扣血 {damage}，剑之灵魂加伤 {bonus}‰");
                if (bonus <= 0) failures.Add("黑暗之击缺少剑之灵魂增益");
            }
            if (MemberHealth(ControlledId) <= 0)
                failures.Add($"{skillId} 施放过程中自己倒下了");
        }

        _skillDamageForCheck = null;
        foreach (var id in skillIds)
        {
            if (catalog.Skills[id].Action?.CombatUnits?.Any(u => u.Effect is "physical" or "magic") != true)
                continue;
            if (damageBySkill.GetValueOrDefault(id) <= 0) failures.Add($"{id} 未造成直接伤害");
        }
        GD.Print($"[skillplaycheck] 直接扣血 {string.Join("，", damageBySkill.Select(pair => $"{pair.Key}={pair.Value}"))}");

        var totalActive = catalog.Skills.Count(pair => pair.Value.Action is not null);
        GD.Print($"[skillplaycheck] 职业 {_classId}：主动技能 {skillIds.Count}/{totalActive}，" +
                 $"受理并跑完 {started}，拒绝 {rejected.Count}，失败 {failures.Count}");
        foreach (var entry in rejected) GD.PrintErr($"[skillplaycheck]   未实放 {entry}");
        foreach (var entry in failures) GD.PrintErr($"[skillplaycheck]   失败 {entry}");
        if (skillIds.Count < totalActive)
            GD.Print($"[skillplaycheck] 其余 {totalActive - skillIds.Count} 门属于别的职业，换 --class 再冒烟一次");

        // 「每技能实放一次」是票面的验收原话：**每一门都必须真的被受理并跑完**。
        // 被拒（哪怕是 no-target 这种正常理由）也说明这一门没验到，算失败——
        // 否则「9 门全被拒」也会打印通过，冒烟就白跑了。
        var ok = failures.Count == 0 && rejected.Count == 0 && started == skillIds.Count;
        GD.Print(ok ? "[skillplaycheck] 通过" : "[skillplaycheck] 失败");
        QuitGame(ok ? 0 : 1);
    }

    private void PrepareSkillsForCheck()
    {
        if (_hero is { } hero) SetPlayerHealth(hero.Player.MaxHealth);
        SetManaAbsolute(PlayerCombatId, ResourceCapacityOf(PlayerCombatId, "maxMana"));
        _session.Cooldowns.ForActor(PlayerCombatId).Reset();

        var catalog = _loader.Skills;
        if (_skills is null || catalog.Class(_classId) is not { } characterClass) return;

        var active = characterClass.SkillIds
            .Where(id => catalog.Skills.GetValueOrDefault(id)?.Action is not null)
            .Distinct()
            .ToList();

        var state = _skills.CaptureState();
        var levels = state.Loadouts.FirstOrDefault(pair => pair.Key == _classId).Value?.Clone() ?? new SkillLoadout();
        foreach (var skillId in active)
            if (levels.LevelOf(skillId) < 1) levels.Levels[skillId] = 1;
        var loadouts = state.Loadouts.Where(pair => pair.Key != _classId).ToList();
        loadouts.Add(new KeyValuePair<string, SkillLoadout>(_classId, levels));
        _skills.RestoreState(new SkillConfigurationState { Loadouts = loadouts, Pages = state.Pages });

        var bar = _skills.Bar();
        foreach (var skillId in active)
        {
            if (bar.Assigned(ShortcutEntry.SkillKind, skillId)) continue;
            var placed = false;
            for (var page = 0; page < ShortcutLayout.PageCount && !placed; page += 1)
            for (var slot = 0; slot < ShortcutLayout.SkillSlots && !placed; slot += 1)
            {
                if (bar.Page(page)[slot] is not null) continue;
                bar.Assign(page, slot, new ShortcutEntry(ShortcutEntry.SkillKind, skillId));
                placed = true;
            }
            if (!placed) break;
        }
    }

    private async void BeginEnemyCastCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        EnsurePlayerCombat();
        SetInvincible(PlayerCombatId, true);

        var withSkills = _loader.Battle.Enemies
            .Where(definition => definition.Skills is { Count: > 0 })
            .OrderBy(definition => definition.Id, StringComparer.Ordinal)
            .Take(12)
            .ToList();
        if (withSkills.Count == 0)
        {
            GD.Print("[enemycastcheck] 内容里没有带技能的敌人");
            QuitGame(1);
            return;
        }

        var cast = 0;
        var idle = new List<string>();
        var failures = new List<string>();

        foreach (var definition in withSkills)
        {
            foreach (var existing in _enemies.ToList()) KillEnemy(existing, null);
            SetPlayerHealth(_hero?.Player.MaxHealth ?? 100);

            EnemyNode? foe = null;
            try
            {
                foe = SpawnEnemyForCheck(definition, _position);
            }
            catch (Exception error)
            {
                failures.Add($"{definition.Id} 召出失败：{error.GetType().Name}: {error.Message}");
                continue;
            }

            if (foe is null)
            {
                failures.Add($"{definition.Id} 召出返回空引用");
                continue;
            }

            var lowest = (definition.Skills ?? [])
                .Select(skill => skill.ReleaseCondition)
                .Where(condition => condition is { Length: > 0 })
                .DefaultIfEmpty(null)
                .FirstOrDefault();
            if (lowest is not null && foe.Health > 1)
                foe.RestoreHealth(Math.Max(1, foe.Fighter.MaxHealth * 20 / 100));

            var played = false;
            try
            {
                for (var frame = 0; frame < 600 && !played; frame += 1)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                    var state = foe.Ai?.CombatController?.ActionState() ?? CombatState.Idle;
                    var casting = foe.Ai?.CombatController?.IsCastingSkill == true;
                    played = casting && (state == CombatState.Attacking || state == CombatState.Approaching);
                }
            }
            catch (Exception error)
            {
                failures.Add($"{definition.Id} 施放中抛异常：{error.GetType().Name}: {error.Message}");
                continue;
            }

            if (played) cast += 1;
            else
            {
                var health = foe?.Health ?? 0;
                var maxHealth = foe?.Fighter.MaxHealth ?? 1;
                var gap = foe is null
                    ? -1f
                    : new Vec2(foe.Position.X - _position.X, foe.Position.Y - _position.Y).Length;
                // 这里的 foe 已经过上面的空引用闸门；用 ?. 是因为 await 之后编译器不再保留这个判定。
                var controller = foe?.Ai?.CombatController;
                var combatText = controller is null ? "none" : controller.State.ToString();
                idle.Add($"{definition.Id} [combat={combatText} " +
                         $"hp={health}/{maxHealth} dist={(int)MathF.Round(gap)}]");
            }
        }

        GD.Print($"[enemycastcheck] 带技能敌人 {withSkills.Count}，放出技能 {cast}，" +
                 $"没放 {idle.Count}，失败 {failures.Count}");
        if (idle.Count > 0) GD.Print($"[enemycastcheck]   没放：{string.Join("、", idle)}");
        foreach (var entry in failures) GD.PrintErr($"[enemycastcheck]   失败 {entry}");

        var ok = failures.Count == 0;
        GD.Print(ok ? "[enemycastcheck] 通过" : "[enemycastcheck] 失败");
        QuitGame(ok ? 0 : 1);
    }

    private EnemyNode? SpawnEnemyForCheck(Inotia4.Domain.Content.EnemyDefinition definition, Vec2 position)
    {
        var node = new EnemyNode { Name = definition.Id };
        _entities.AddChild(node);
        node.SetupEnemy(definition, _textures);
        node.TeleportTo(new Vector2(position.X, position.Y));
        node.Home = position;
        _enemies.Add(node);
        AttachEnemyCombat(node);
        return node;
    }

    private void RunConditionCheck()
    {
        var ok = true;
        var catalog = _loader.Skills;
        var loadout = new SkillLoadout();
        foreach (var id in catalog.Class(_classId)?.SkillIds ?? []) loadout.Levels[id] = 1;
        var passives = PassiveSkills.PassiveModifiers(catalog, _classId, loadout, _panel.WeaponKind);

        var conditions = new CombatConditions();
        var view = conditions.FighterView(PlayerCombatId, _playerFighter, passives);
        GD.Print($"[conditioncheck] 被动 {passives.Count} 条（武器 {_panel.WeaponKind}）：" +
                 $"防御 {_playerFighter.Defense}→{view.Defense}，减伤 {_playerFighter.PhysicalResistance}→" +
                 $"{view.PhysicalResistance}，盾挡 {view.ShieldBlock}，物攻 {_playerFighter.PhysicalAttack}→{view.PhysicalAttack}");

        if (catalog.Skills.GetValueOrDefault("dark-strike")?.Action?.CombatUnits is { } units &&
            units.OfType<BuffCombatUnit>().FirstOrDefault() is { Ranks.Count: > 0 } buffUnit)
        {
            var rank = buffUnit.Ranks[0];
            conditions.ApplyBuff(PlayerCombatId, buffUnit.Buff, rank.Strength, rank.Effect);
            var bonus = conditions.Attribute(PlayerCombatId, "skillDamageBonus", 0);
            var remaining = conditions.Snapshot(PlayerCombatId).FirstOrDefault(entry => entry.Kind == "buff");
            GD.Print($"[conditioncheck] 挂上 {buffUnit.Buff}（强度 {rank.Strength}）：" +
                     $"skillDamageBonus={bonus}，寿命 {conditions.BuffLifetimeFrames(PlayerCombatId, buffUnit.Buff)} 帧，" +
                     $"剩余 {remaining?.RemainingMs:F0} 毫秒");
            ok &= bonus == 210;

            // 推两帧：持续特效的第一帧年龄是 1，所以这时应该已经该播了。
            conditions.Update(120);
            var loops = conditions.BuffLoopFrames(PlayerCombatId);
            GD.Print($"[conditioncheck] 推进 2 帧后持续特效 {loops.Count} 条" +
                     (loops.Count > 0 ? $"（{string.Join(",", loops.Select(loop => loop.Effect))}）" : string.Empty));
            ok &= loops.Count > 0;

            conditions.RemoveBuff(PlayerCombatId, buffUnit.Buff);
            ok &= conditions.Attribute(PlayerCombatId, "skillDamageBonus", 0) == 0;
        }
        else
        {
            GD.PrintErr("[conditioncheck] 找不到 dark-strike 的增益单元");
            ok = false;
        }

        conditions.ApplyState(PlayerCombatId, "stun", 1000);
        ok &= conditions.CannotAct(PlayerCombatId) && !conditions.CanMove(PlayerCombatId);
        conditions.RemoveState(PlayerCombatId, "stun");
        ok &= conditions.CanAct(PlayerCombatId);
        conditions.ApplyState(PlayerCombatId, "stealthed", 1000);
        ok &= !conditions.CanTarget(PlayerCombatId) && conditions.CanTarget(PlayerCombatId, hostile: false);
        conditions.Remove(PlayerCombatId);

        GD.Print($"[conditioncheck] 状态门：眩晕禁行动、隐身只挡敌对选取={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginScrollCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            for (var wait = 0; wait < 600 && !CanControl(); wait++)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (!CanControl()) throw new InvalidOperationException("无法操作角色");
            var health = ResourceCapacityOf(PlayerCombatId, "maxHealth");
            var attack = AttributeOf(PlayerCombatId, "physicalAttack");
            ToggleBag();
            var result = _bagPanel?.DebugUse(PartyScrolls.Potential, addIfMissing: true);
            if (result is null || _bag.Count(PartyScrolls.Potential) != 0 ||
                _hero?.Player.MaxHealth != health * 13 / 10 || AttributeOf(PlayerCombatId, "physicalAttack") != attack * 13 / 10)
                throw new InvalidOperationException("背包使用后消耗、生命上限或攻击力异常");
            var age = Conditions.Snapshot(PlayerCombatId).Single(buff => buff.Id == PartyScrolls.Potential).RemainingMs;
            await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
            if (Conditions.Snapshot(PlayerCombatId).Single(buff => buff.Id == PartyScrolls.Potential).RemainingMs != age)
                throw new InvalidOperationException("菜单暂停期间卷轴计时仍在推进");
            _bagPanel?.Close();
            Notification((int)NotificationApplicationPaused);
            await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
            Notification((int)NotificationApplicationResumed);
            if (Conditions.Snapshot(PlayerCombatId).Single(buff => buff.Id == PartyScrolls.Potential).RemainingMs != age)
                throw new InvalidOperationException("后台期间卷轴计时仍在推进");
            var home = (_map.Id, Position: _position, _player.Facing);
            LoadMap("dwarf-village-f9a49628", new Vec2(128, 192), "south");
            if (!Conditions.HasBuff(PlayerCombatId, PartyScrolls.Potential))
                throw new InvalidOperationException("跨地图后卷轴消失");
            LoadMap(home.Id, home.Position, home.Facing);
            if (!Conditions.HasBuff(PlayerCombatId, PartyScrolls.Potential))
                throw new InvalidOperationException("重新进入地图后卷轴消失");
            var game = CaptureSaveGame() ?? throw new InvalidOperationException("存档捕获失败");
            if (game.World?["conditions"]?.ToJsonString().Contains(PartyScrolls.Potential) != false ||
                game.Session.Hero?.ResourceLimits?.MaxHealth != health ||
                !Conditions.HasBuff(PlayerCombatId, PartyScrolls.Potential))
                throw new InvalidOperationException("存档残留卷轴或误清当前增益");
            if (_party is null || _hero is null) throw new InvalidOperationException("缺少队伍");
            for (var i = 0; i < 2; i++)
            {
                const string badge = "mercenary-emblem-black-knight";
                _bag.Add(badge);
                var member = _party.Recruit(_bag.Entries.First(entry => entry.ItemId == badge).Id, () => 0).Member;
                _party.DeployFirstAvailable(member.Id);
            }
            _session.Recovery.Advance(16 * CombatClock.LogicFrameMs);
            SpawnArena();
            var target = _enemies.Last();
            var before = _hero.Player.Experience;
            GrantDefeatExperience(target, PlayerCombatId);
            var ordinary = _hero.Player.Experience - before;
            _bag.Add(PartyScrolls.Experience);
            UseShortcutItem(PartyScrolls.Experience);
            if (_bag.Count(PartyScrolls.Experience) != 0 ||
                _party.ActiveIds.Count(id => AttributeOf(id, "battleExperienceBonusPercent") == 100) != 3)
                throw new InvalidOperationException("快捷键没有给三名出战队员加成");
            before = _hero.Player.Experience;
            GrantDefeatExperience(target, PlayerCombatId);
            var boosted = _hero.Player.Experience - before;
            if (ordinary <= 0 || boosted / 2 != ordinary)
                throw new InvalidOperationException($"击杀经验未翻倍 {ordinary} → {boosted}");
            before = _hero.Player.Experience;
            _session.GrantReward(200, 0);
            if (_hero.Player.Experience - before != 100) throw new InvalidOperationException("固定经验也被翻倍");
            var prepared = SavedGameUpgrades.PrepareSavedGame(game, _loader.StoryClasses, _loader.World);
            _story.Reset();
            SaveGameStore.RestoreSaveGame(_session, prepared.Game);
            ResetCombatRuntimeForRestore();
            _pendingWorldRestore = ReadWorldSnapshot(prepared.Game);
            EnterSavedMap(prepared);
            if (Conditions.HasBuff(PlayerCombatId, PartyScrolls.Potential) ||
                AttributeOf(PlayerCombatId, "battleExperienceBonusPercent") != 0 || _hero.Player.MaxHealth != health)
                throw new InvalidOperationException("重新读档后卷轴增益仍存在");
            GD.Print($"[scrollcheck] 通过，背包、快捷键、菜单与后台暂停、切图、读档清除，三人击杀经验 {ordinary} → {boosted}，固定任务经验不变");
            QuitGame(0);
        }
        catch (Exception error)
        {
            GD.Print($"[scrollcheck] 失败 {error}");
            QuitGame(1);
        }
    }

    private async void BeginLampCheck()
    {
        _autoStory = true;   // 对白自动翻页
        _hold = true;        // 剧本播完别退出，这里要自己判

        // 开场会重建地图，在最后一次布置完成后再使用神灯，否则新出现的商人会被清走。
        _autoSaver.Suspend();
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        for (var wait = 0; wait < 3600 && !CanControl(); wait += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var lampShop = _loader.Shops.LampShop;
        _bag.Add("lamp");
        var lampsBefore = _bag.Count("lamp");

        ToggleBag();
        var result = _bagPanel?.DebugUse("lamp");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var consumed = _bag.Count("lamp") == lampsBefore - 1;
        var summoned = _npcs.FirstOrDefault(npc => npc.CharacterId == "npc-7");
        var bagClosed = _bagPanel is not { IsOpen: true };

        var shopOpen = false;
        if (summoned is not null)
        {
            _session.Moved(new Vec2(summoned.Node.Position.X + 16f, summoned.Node.Position.Y), "west");
            _player.Position = new Vector2(_position.X, _position.Y);
            UpdateInteraction();
            if (_nearNpc is { } near && near.CharacterId == "npc-7")
            {
                TryInteract();
                shopOpen = _shopPanel is { IsOpen: true } && _shopPanel.DebugShopName == "神灯商人";
            }
        }

        var ok = result is not null && consumed && bagClosed && summoned is not null && shopOpen;
        GD.Print($"[lampcheck] 使用{(result is null ? "未执行" : "成功")}，神灯 {lampsBefore}→{_bag.Count("lamp")}，" +
                 $"商人{(summoned is null ? "没出现" : $"已现身 ({summoned.Node.Position.X:F0},{summoned.Node.Position.Y:F0})")}，" +
                 $"背包{(bagClosed ? "已关" : "还开着")}，交互开店{(shopOpen ? $"成功（{lampShop}）" : "失败")}，" +
                 $"{(ok ? "通过" : "失败")}");
        QuitGame(ok ? 0 : 1);
    }
}
