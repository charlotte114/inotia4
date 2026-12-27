using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
    /// <summary>
    /// 无头验证界面音效的派发：原版所有按钮都经 <c>v.button</c> 先 emit <c>UI_EVENTS.select</c>，
    /// 由 的总线统一出声；这里按存档行（主行＝存档、行内「删除」）核对
    /// 那一声真的发出去了，顺带确认内容里确实有这个音效。
    /// </summary>
    private async void BeginSoundCheck()
    {
        var problems = new List<string>();
        if (_audio is null)
        {
            GD.Print("[soundcheck] 音频层没建出来");
            QuitGame(1);
            return;
        }

        // ① 目录里得有 select，否则下面即使调到了也是静默。
        var select = _loader.Audio.Ui.Of("select");
        GD.Print($"[soundcheck] ui.select = '{(select.Length > 0 ? select : "<缺失>")}'");
        if (select.Length == 0) problems.Add("audio.json 的 ui.select 没解析出来");

        var host = new Control { Name = "SoundCheckHost" };
        AddChild(host);
        var fired = new List<string>();
        SaveRowView.Draw(
            path => _heroLease.Texture(path), null, null, 0f, 0f,
            new SaveRowView.Row(new SlotSummaryReading.Empty(), () => fired.Add("save"), "存档槽 1", false,
                () => fired.Add("delete")), host);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var buttons = host.FindChildren("*", "Button", true, false).OfType<Button>().ToList();
        GD.Print($"[soundcheck] 存档行按钮 {buttons.Count} 个（主行 + 行内控件）");
        if (buttons.Count < 2) problems.Add($"存档行只画出 {buttons.Count} 个按钮，至少该有主行与删除");

        for (var index = 0; index < buttons.Count; index += 1)
        {
            var before = _audio.UiCount;
            var actionsBefore = fired.Count;
            buttons[index].EmitSignal(BaseButton.SignalName.Pressed);
            var sound = _audio.LastUi;
            GD.Print($"[soundcheck] 按下按钮 {index}：音效 '{sound}'，累计 {_audio.UiCount}（按下前 {before}）");
            if (_audio.UiCount != before + 1 || sound != "select")
                problems.Add($"按钮 {index} 该发一次 select，实为 '{sound}'（{before}→{_audio.UiCount}）");
            if (fired.Count != actionsBefore + 1)
                problems.Add($"按钮 {index} 的动作没执行");
        }

        host.QueueFree();

        ToggleBag();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var drinks = _bag.PouchCells[InventoryPouch.Consumable];
        var source = drinks.FirstOrDefault(entry => entry is not null);
        if (source is null)
        {
            problems.Add("背包里没有可移动的物品");
        }
        else
        {
            var target = drinks.Count;
            var before = _audio.UiCount;
            var moved = _bagPanel?.DebugMoveToCell(InventoryViewKind.Consumable, target, source.Id) == true;
            var sound = _audio.LastUi;
            GD.Print($"[soundcheck] 背包落格：移动={moved}，音效 '{sound}'，累计 {_audio.UiCount}（按下前 {before}）");
            if (!moved) problems.Add("落格没有成功");
            if (sound != "itemMove" || _audio.UiCount != before + 1)
                problems.Add($"落格该发一次 itemMove，实为 '{sound}'（{before}→{_audio.UiCount}）");
        }

        ToggleBag();

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[soundcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[soundcheck] 通过：存档行主钮与删除钮都先发 select，背包落格发 itemMove");
        QuitGame(0);
    }

    private async void BeginOverheadCheck()
    {
        var problems = new List<string>();
        var skin = _loader.StatusHud.Overhead;

        async Task Settle(int frames = 3)
        {
            for (var index = 0; index < frames; index++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        if (_overhead is null || _hero is null)
        {
            GD.Print("[overheadcheck] 主角头顶条或角色卡没建出来");
            QuitGame(1);
            return;
        }

        var initialMana = _hero.Player.Mana;
        var maxMana = _hero.Player.MaxMana;
        var heroMax = _hero.Player.MaxHealth;
        _hero.SetMana(maxMana);
        _hero.SetHealth(heroMax);
        await Settle();
        var anchor = _player.Definition.HeadAnchor;
        GD.Print($"[overheadcheck] 主角条锚点 {anchor?.X ?? float.NaN:F0},{anchor?.Y ?? float.NaN:F0}，" +
                 $"落点 ({_overhead.Position.X:F0},{_overhead.Position.Y:F0})，可见 {_overhead.Shown}，" +
                 $"满血宽 {_overhead.HealthFillWidth:F0}/{skin.Health.Width:F0}");
        if (anchor is null) problems.Add("主角没有 headAnchor");
        else if (MathF.Abs(_overhead.Position.X - anchor.X) > 0.01f ||
                 MathF.Abs(_overhead.Position.Y - anchor.Y) > 0.01f)
            problems.Add($"条没落在锚点上（{_overhead.Position.X:F0},{_overhead.Position.Y:F0}）");
        if (!_overhead.Shown) problems.Add("世界可操控时主角条没显示");
        if (MathF.Abs(_overhead.HealthFillWidth - skin.Health.Width) > 0.01f)
            problems.Add($"满血宽应为 {skin.Health.Width}，实为 {_overhead.HealthFillWidth}");

        if (!_overhead.Marked) problems.Add("主角缺少操控标记");
        if (_overhead.ManaFillWidth != skin.Mana.Width) problems.Add("满蓝宽度不对");
        _hero.SetMana(maxMana / 2);
        _hero.SetHealth(heroMax / 2);
        await Settle();
        if (_overhead.ManaFillWidth != GaugeRules.Width(maxMana / 2, maxMana, skin.Mana.Width))
            problems.Add("耗蓝后蓝条宽度不对");
        _hero.SetMana(0);
        var halfExpected = MathF.Floor(skin.Health.Width / 2f);
        GD.Print($"[overheadcheck] 半血宽 {_overhead.HealthFillWidth:F0}（应为 {halfExpected:F0}）");
        if (MathF.Abs(_overhead.HealthFillWidth - halfExpected) > 0.01f)
            problems.Add($"半血宽应为 {halfExpected:F0}，实为 {_overhead.HealthFillWidth:F0}");

        _hero.SetHealth(0);
        await Settle();
        GD.Print($"[overheadcheck] 零血宽 {_overhead.HealthFillWidth:F0}");
        if (_overhead.ManaFillWidth > 0f) problems.Add("空蓝时蓝条没有清空");
        _hero.SetMana(initialMana);
        if (_overhead.HealthFillWidth > 0.01f) problems.Add("零血时血条该是空的");
        _hero.SetHealth(heroMax);
        await Settle();

        ToggleBag();
        await Settle();
        if (_overhead.Shown) problems.Add("菜单打开时主角条没收起");
        ToggleBag();
        await Settle();
        if (!_overhead.Shown) problems.Add("关掉菜单后主角条没回来");

        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            problems.Add("内容里没有剧情伙伴，队友条没法验");
        }
        else
        {
            try
            {
                _party?.JoinStory(definitionId);
            }
            catch (Exception error)
            {
                problems.Add($"伙伴入队失败：{error.Message}");
            }

            await Settle();
            SyncAllies();
            await Settle();
            if (_allies.FirstOrDefault() is not { } ally)
            {
                problems.Add("伙伴实体没上场");
            }
            else
            {
                var member = _party?.Get(ally.MemberId);
                var expected = member is null
                    ? 0f
                    : GaugeRules.Width(member.Player.Health, member.Player.MaxHealth, skin.Health.Width);
                GD.Print($"[overheadcheck] 队友条 {ally.MemberId} 锚点 " +
                         $"{ally.Node.Definition.HeadAnchor?.X ?? float.NaN:F0}," +
                         $"{ally.Node.Definition.HeadAnchor?.Y ?? float.NaN:F0}，" +
                         $"落点 ({ally.Overhead.Position.X:F0},{ally.Overhead.Position.Y:F0})，" +
                         $"可见 {ally.Overhead.Shown}，宽 {ally.Overhead.HealthFillWidth:F0}（应为 {expected:F0}）");
                if (ally.Node.Definition.HeadAnchor is null) problems.Add("队友没有 headAnchor");
                else if (MathF.Abs(ally.Overhead.Position.X - ally.Node.Definition.HeadAnchor.X) > 0.01f ||
                         MathF.Abs(ally.Overhead.Position.Y - ally.Node.Definition.HeadAnchor.Y) > 0.01f)
                    problems.Add("队友条没落在锚点上");
                if (MathF.Abs(ally.Overhead.HealthFillWidth - expected) > 0.01f)
                    problems.Add($"队友血条宽应为 {expected:F0}，实为 {ally.Overhead.HealthFillWidth:F0}");
                if (!ally.Overhead.Shown) problems.Add("非演出状态下队友条没显示");
                if (ally.Overhead.Marked || !SwitchControl(ally.MemberId)) problems.Add("切换伙伴前的操控标记异常");
                await Settle();
                if (_overhead.Marked || !ally.Overhead.Marked) problems.Add("操控标记没跟随到伙伴身上");
                ToggleBag();
                await Settle();
                if (_overhead.Shown || ally.Overhead.Shown) problems.Add("打开背包时队伍头顶条仍显示");
                ToggleBag();
                SwitchControl(PlayerCombatId);
                await Settle();
                if (!_overhead.Marked || ally.Overhead.Marked) problems.Add("操控标记没切回主角");
            }
        }

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[overheadcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[overheadcheck] 通过：血蓝双条跟随锚点、消耗和菜单显隐，操控标记跟随队员切换");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") >= 0) return;
        QuitGame(0);
    }

    private async void BeginSettleCheck()
    {
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            GD.Print("[settlecheck] 内容里没有伙伴定义");
            QuitGame(1);
            return;
        }

        _party?.JoinStory(definitionId);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SyncAllies();

        var ally = _allies.FirstOrDefault();
        if (ally is null)
        {
            GD.Print("[settlecheck] 伙伴实体没有上场");
            QuitGame(1);
            return;
        }

        Vec2? far = null;
        var directions = new[] { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) };
        foreach (var (dx, dy) in directions)
        {
            for (var offset = 160f; offset <= 520f && far is null; offset += 8f)
            {
                var candidate = new Vec2(_position.X + dx * offset, _position.Y + dy * offset);
                var snapped = NearestSummonSpot(candidate, ally.Node.Definition.Collision);
                if (snapped is null || GoalQuery.Distance(snapped.Value, _position) < 160f) continue;
                far = snapped;
            }
            if (far is not null) break;
        }

        if (far is not { } spot)
        {
            GD.Print("[settlecheck] 主角周围找不到 160px 外的合法落点");
            QuitGame(1);
            return;
        }

        // AI 不能处在追击／出手里，否则收拢按原版规则会让开。
        ally.Ai.Cancel();
        ally.Node.Position = new Vector2(spot.X, spot.Y);
        var before = DistanceToPlayer(ally);

        SettleFriendlyUnitsAroundHero();
        var after = DistanceToPlayer(ally);

        // 第二遍：已经站好的不该再被挪动。
        var settledPosition = ally.Node.Position;
        SettleFriendlyUnitsAroundHero();
        var stillThere = ally.Node.Position.DistanceTo(settledPosition) < 0.5f;

        var ok = before > 64f && after <= 64f && stillThere;
        GD.Print($"[settlecheck] 伙伴在 {before:F0}px 外 → 收拢后 {after:F0}px（应 ≤64）；" +
                 $"第二遍不再挪动={stillThere} → {(ok ? "通过" : "失败")}");
        QuitGame(ok ? 0 : 1);

        float DistanceToPlayer(PartyAlly target) =>
            GoalQuery.Distance(new Vec2(target.Node.Position.X, target.Node.Position.Y), _position);
    }

    /// <summary>
    /// 无头验证伙伴跟随：把内容里第一个剧情伙伴拉进名册，验证实体上场、
    /// 落点贴着主角，主角挪远之后若干帧内跟到身边。
    /// </summary>
    /// <summary>
    /// <c>--allyspacecheck</c>：两个伙伴被摞到同一点之后，轻推分离必须把他们分开。
    /// 这是「伙伴重叠」这一票的回归用例——删掉 <see cref="SeparatePartyAllies"/> 就会失败。
    /// </summary>
    private async void BeginAllySpaceCheck()
    {
        var story = _loader.Companions.Definitions
            .Where(pair => pair.Value.SourceOrDefault == "story")
            .Select(pair => pair.Key)
            .Take(2)
            .ToList();
        if (story.Count < 2)
        {
            GD.Print("[allyspacecheck] 内容里不足两个剧情伙伴");
            QuitGame(1);
            return;
        }

        try
        {
            foreach (var id in story) _party?.JoinStory(id);
        }
        catch (Exception error)
        {
            GD.Print($"[allyspacecheck] 伙伴入队失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SyncAllies();

        var allies = _allies.ToList();
        if (allies.Count < 2)
        {
            GD.Print($"[allyspacecheck] 只上场了 {allies.Count} 个伙伴，没法验证重叠");
            QuitGame(1);
            return;
        }

        var spot = allies[0].Node.Position;
        foreach (var ally in allies) ally.Node.Position = spot;
        var before = (allies[0].Node.Position - allies[1].Node.Position).Length();

        for (var frame = 0; frame < 90; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var after = (allies[0].Node.Position - allies[1].Node.Position).Length();
        GD.Print($"[allyspacecheck] 起点间距 {before:F1}px → 90 帧后 {after:F1}px" +
                 $"（要求 ≥ {AllyMinSpacing - 2f:F0}），主角在 ({_position.X:F0},{_position.Y:F0})");
        if (after >= AllyMinSpacing - 2f)
        {
            GD.Print("[allyspacecheck] 通过");
            if (!_hold) QuitGame();
            return;
        }

        GD.Print("[allyspacecheck] 两个伙伴仍然叠在一起");
        QuitGame(1);
    }

    private async void BeginAllyCheck()
    {
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            GD.Print("[allycheck] 内容里没有伙伴定义");
            QuitGame(1);
            return;
        }

        try
        {
            _party?.JoinStory(definitionId);
        }
        catch (Exception error)
        {
            GD.Print($"[allycheck] 伙伴入队失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SyncAllies();
        var ally = _allies.FirstOrDefault();
        if (ally is null)
        {
            GD.Print("[allycheck] 伙伴实体没有上场");
            QuitGame(1);
            return;
        }

        var startPos = new Vec2(ally.Node.Position.X, ally.Node.Position.Y);
        GD.Print($"[allycheck] 伙伴 {ally.MemberId} 上场于 ({startPos.X:F0}, {startPos.Y:F0})，" +
                 $"主角 ({_position.X:F0}, {_position.Y:F0})，上阵 {_party?.ActiveIds.Count}");

        var moved = false;
        for (var offset = 104f; offset <= 240f; offset += 8f)
        {
            var candidate = new Vec2(_position.X + offset, _position.Y);
            var snapped = NearestSummonSpot(candidate, ally.Node.Definition.Collision);
            if (snapped is not { } spot ||
                GoalQuery.Distance(spot, _position) < 100f) continue;
            ally.Node.Position = new Vector2(spot.X, spot.Y);
            moved = true;
            break;
        }

        if (!moved)
        {
            GD.Print("[allycheck] 主角周围找不到 100px 外的合法落点");
            QuitGame(1);
            return;
        }

        var walkFrames = new HashSet<int>();
        var walkSamples = 0;
        var engaged = false;
        for (var frame = 0; frame < 150; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            // 连击间隙状态会回到 Idle。整段都没有接敌时才要求伙伴跟回主角身旁。
            engaged |= ally.Ai.ActionState() is CombatState.Attacking or CombatState.Approaching;
            var layers = ally.Node.Visual.Layers;
            if (layers.Count == 0 || !ally.Node.Visual.Animation.StartsWith("walk-", StringComparison.Ordinal))
                continue;
            walkSamples++;
            walkFrames.Add(layers[0].Frame);
        }

        var endPos = new Vec2(ally.Node.Position.X, ally.Node.Position.Y);
        var after = MathF.Sqrt((endPos.X - _position.X) * (endPos.X - _position.X) +
                               (endPos.Y - _position.Y) * (endPos.Y - _position.Y));
        var state = ally.Ai.CaptureState();
        GD.Print($"[allycheck] 挪远后跟随到 {after:F0}px；AI 状态 {ally.Ai.ActionState()}，" +
                 $"Followed {ally.Port.Followed}，Stops {ally.Port.Stops}，路径 {state.Path.Count} 段，" +
                 $"目的地 {state.Destination?.X ?? -1f:F0},{state.Destination?.Y ?? -1f:F0}，" +
                 $"clock {state.Clock}，nextPathAt {state.NextPathAt}");
        if (after >= 60f && !engaged)
        {
            GD.Print("[allycheck] 伙伴没有跟上来");
            QuitGame(1);
            return;
        }
        if (engaged) GD.Print("[allycheck] 伙伴被战斗吸住（跟随段按战斗态放行）");

        GD.Print($"[allycheck] 行走采样 {walkSamples} 帧，出现过 {walkFrames.Count} 个不同帧号");
        // 有 bug 时照样能摸到第 1 帧（81 帧采样只出现 2 个帧号），所以门槛要 4 个。
        if (walkSamples >= 12 && walkFrames.Count < 4)
        {
            GD.Print("[allycheck] 行走片段没有推进：走路时脚不会动");
            QuitGame(1);
            return;
        }

        var target = _enemies.FirstOrDefault(enemy => !enemy.Dead);
        if (target is null)
        {
            GD.Print("[allycheck] 通过（本图没有活怪，战斗段跳过）");
            if (!_hold) QuitGame();
            return;
        }

        var allyMember = _party?.Get(ally.MemberId);
        var allyHealthBefore = allyMember?.Player.Health ?? 0;
        var enemyHealthBefore = _enemies.Where(enemy => !enemy.Dead)
            .Sum(enemy => VitalsOf(enemy.CombatId)?.Health ?? 0);
        var nearEnemy = NearestSummonSpot(new Vec2(target.Position.X, target.Position.Y),
            ally.Node.Definition.Collision) ?? new Vec2(target.Position.X, target.Position.Y);
        ally.Node.Position = new Vector2(nearEnemy.X, nearEnemy.Y);
        GD.Print($"[allycheck] 战斗段：把伙伴放到 {target.EnemyInfo.Id} 旁边，" +
                 $"伙伴生命 {allyHealthBefore}，全场怪生命 {enemyHealthBefore}");

        // 只看接下来的攻击，不能把跟随阶段的伤害算作这一段反击。
        _dealtDamage.Remove(ally.MemberId);
        var allyHurt = false;
        var enemyHurt = false;
        for (var frame = 0; frame < 1500 && !(allyHurt && enemyHurt); frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (frame % 30 != 0) continue;
            var health = allyMember?.Player.Health ?? 0;
            var enemyHealth = _enemies.Where(enemy => !enemy.Dead)
                .Sum(enemy => VitalsOf(enemy.CombatId)?.Health ?? 0);
            if (health < allyHealthBefore) allyHurt = true;
            if (_dealtDamage.Contains(ally.MemberId)) enemyHurt = true;
            if (frame % 300 == 0)
            {
                var allyPos = new Vec2(ally.Node.Position.X, ally.Node.Position.Y);
                var distance = GoalQuery.Distance(allyPos, new Vec2(target.Position.X, target.Position.Y));
                GD.Print($"[allycheck] frame {frame}：AI {ally.Ai.ActionState()}，目标 {ally.Ai.SelectedTargetId() ?? "无"}，" +
                         $"距怪 {distance:F0}px，伙伴生命 {health}，全场怪生命 {enemyHealth}");
            }
        }

        var allyHealthAfter = allyMember?.Player.Health ?? 0;
        GD.Print($"[allycheck] 战斗段结果：伙伴生命 {allyHealthBefore}→{allyHealthAfter}，" +
                 $"全场怪生命 {enemyHealthBefore}→{_enemies.Where(enemy => !enemy.Dead).Sum(enemy => VitalsOf(enemy.CombatId)?.Health ?? 0)}，" +
                 $"伙伴 AI {ally.Ai.ActionState()}，反击目标 {ally.Ai.SelectedTargetId() ?? "无"}");
        if (allyHurt && enemyHurt)
        {
            GD.Print("[allycheck] 通过（敌人打到了伙伴，伙伴反击打到了怪）");
            if (!_hold) QuitGame();
        }
        else
        {
            GD.Print($"[allycheck] 1500 帧内战斗链没有跑通，伙伴受伤={allyHurt}，伙伴反击={enemyHurt}");
            QuitGame(1);
        }
    }

    private async void BeginSizeCheck()
    {
        _hold = true;
        if (_layoutEditor is null || _controlLayout is null)
        {
            GD.Print("[sizescheck] 键位编辑器没建好");
            QuitGame(1);
            return;
        }

        var problems = new List<string>();
        var original = _controlLayout.SizeScale;
        // 从 100% 起跑：本机可能已经挑过档位，自检不该吃上一次的现场。
        _controlLayout.Reset();
        OpenControlEditor();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var (left, top, safeWidth, safeHeight) = ControlViewports.Current(_layoutEditor).Safe;

        float Gap(IReadOnlyDictionary<string, Vector2> points) =>
            points["slot-1"].X - points["slot-0"].X;

        var basePositions = _layoutEditor.Positions;
        var baseSize = _layoutEditor.DebugSize("attack");
        if (Mathf.Abs(_layoutEditor.DebugScale("attack") - 1f) > 0.01f)
            problems.Add($"100% 时普攻缩放是 {_layoutEditor.DebugScale("attack"):F2}，应为 1");

        for (var step = 0; step < 3; step += 1)
            if (!_layoutEditor.DebugPressSize(1)) problems.Add($"第 {step + 1} 次按 + 没反应");

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var bigger = _layoutEditor.Positions;
        var bigSize = _layoutEditor.DebugSize("attack");
        GD.Print($"[sizescheck] 130%：普攻 {baseSize.X:F0}×{baseSize.Y:F0} → {bigSize.X:F0}×{bigSize.Y:F0}，" +
                 $"六格间距 {Gap(basePositions):F0} → {Gap(bigger):F0}");

        if (Mathf.Abs(_controlLayout.SizeScale - 1.3f) > 0.001f)
            problems.Add($"档位是 {_controlLayout.SizeScale:F2}，应为 1.3");
        if (_layoutEditor.DebugSizeText != "130%")
            problems.Add($"按钮旁写的是「{_layoutEditor.DebugSizeText}」，应为「130%」");
        if (Mathf.Abs(bigSize.X - baseSize.X * 1.3f) > 0.6f)
            problems.Add("普攻没有按 130% 放大");
        if (Gap(bigger) < Gap(basePositions) * 1.29f)
            problems.Add("格子间距没有跟着尺寸一起放大");
        // 间距必须大于一格的边长，否则放大后底影和环会互相压住。
        var bigSlot = _layoutEditor.DebugSize("slot-0").X;
        if (Gap(bigger) < bigSlot - 0.5f)
            problems.Add($"间距 {Gap(bigger):F0} 小于格子边长 {bigSlot:F0}，六格会叠在一起");

        foreach (var (id, center) in bigger)
        {
            var half = _layoutEditor.DebugSize(id) / 2f;
            if (center.X - half.X < left - 0.5f || center.X + half.X > left + safeWidth + 0.5f ||
                center.Y - half.Y < top - 0.5f || center.Y + half.Y > top + safeHeight + 0.5f)
                problems.Add($"{id} 放大后出了安全区（中心 {center.X:F0},{center.Y:F0}，尺寸 {half.X * 2f:F0}）");
        }

        for (var step = 0; step < 6; step += 1) _layoutEditor.DebugPressSize(-1);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_layoutEditor.DebugSizeText != "70%")
            problems.Add($"连按 6 次 − 后是「{_layoutEditor.DebugSizeText}」，应为「70%」");
        if (_layoutEditor.DebugPressSize(-1)) problems.Add("已经到 70% 还能继续缩小");

        _controlLayout.Reset();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (Mathf.Abs(_layoutEditor.DebugScale("attack") - 1f) > 0.01f)
            problems.Add("恢复默认没把按键大小调回 100%");
        foreach (var (id, center) in basePositions)
            if (_layoutEditor.Positions[id].DistanceTo(center) > 0.5f)
                problems.Add($"{id} 恢复默认后没回到原位");

        _controlLayout.SetSizeScale(original);
        _layoutEditor.Close();

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[sizescheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[sizescheck] 通过：档位缩放、间距联动、贴边内收、上下限与恢复默认");
        QuitGame(0);
    }

    private async void BeginControlCheck()
    {
        _hold = true;
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            GD.Print("[controlcheck] 内容里没有伙伴定义");
            QuitGame(1);
            return;
        }

        try
        {
            _party?.JoinStory(definitionId);
        }
        catch (Exception error)
        {
            GD.Print($"[controlcheck] 伙伴入队失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SyncAllies();
        var ally = _allies.FirstOrDefault();
        if (ally is null)
        {
            GD.Print("[controlcheck] 伙伴实体没有上场");
            QuitGame(1);
            return;
        }

        if (!SwitchControl(ally.MemberId) || ControlledId != ally.MemberId)
        {
            GD.Print("[controlcheck] 切换操控失败");
            QuitGame(1);
            return;
        }

        // 主角托管 AI 关掉、挪到地图角落：他不该替伙伴触发/捡起任何东西。
        _heroAi?.Disable();
        _session.Moved(new Vec2(40f, 40f), "south");
        _player.Position = new Vector2(40f, 40f);

        _journal.Apply(QuestCommand.Accept("quest-57", source: "debug"));

        // 注意：剧情收尾会触发 SyncAllies 的每帧签名轮询重建伙伴实体
        //，所以每个用例前都重新解析节点，
        // 并且把不经过剧情的拾取用例放在触发用例之前。
        // ① 金币掉在伙伴脚边：拾取判定必须读伙伴的位置（主角在角落捡不到）。
        var allyNode = FindAllyNode(ControlledId);
        if (allyNode is null)
        {
            GD.Print("[controlcheck] 伙伴节点丢失");
            QuitGame(1);
            return;
        }

        var moneyBefore = _session.Money;
        var allyPosition = new Vec2(allyNode.Position.X, allyNode.Position.Y);
        SpawnLootOnMap(_map.Id, allyPosition.X, allyPosition.Y, [new Drops.DropReward.MoneyDrop(10)]);
        var picked = false;
        for (var frame = 0; frame < 300 && !picked; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            picked = _session.Money > moneyBefore;
        }

        // 拾取窗口里会话位置（主角）必须一直钉在角落：伙伴移动不落账。
        var heroPinned = _position.X == 40f && _position.Y == 40f;
        GD.Print($"[controlcheck] 伙伴脚边拾取={picked}（金币 {moneyBefore} → {_session.Money}），" +
                 $"主角位置未被动过={heroPinned}");

        // ② 伙伴瞬移进 event-74 的区域：region 判定同样必须读伙伴的位置。
        allyNode = FindAllyNode(ControlledId);
        if (allyNode is null)
        {
            GD.Print("[controlcheck] 伙伴节点丢失（触发用例）");
            QuitGame(1);
            return;
        }

        allyNode.Position = new Vector2(240f, 376f);
        var fired = false;
        for (var frame = 0; frame < 600 && !fired; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            fired = _debugTriggerFires >= 1;
        }

        for (var frame = 0; frame < 600 && _storyPlaying; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var done = _journal.EventDone("event-74");
        GD.Print($"[controlcheck] 伙伴进区触发={fired}，播完={done}");

        var ok = picked && heroPinned && fired && done;
        GD.Print($"[controlcheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }

    /// <summary>
    /// 读档续播自检：剧情停在遭遇战时存档，读回来必须还停在那场遭遇上。
    /// 存档里带的是「脚本 + 节点 + 遭遇实例」三样，读档时靠它们把等待现场接回来。
    /// </summary>
    private async void BeginResumeCheck()
    {
        _autoStory = true;
        _hold = true;
        _suppressEncounterAutoWin = true;

        PlayStory("event-13");

        var guard = 0;
        while (_waitingEncounter is null && _storyPlaying && guard++ < 3600)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var live = _waitingEncounter;
        if (live is null)
        {
            GD.Print("[resumecheck] 没停在遭遇战，无法验证续播");
            QuitGame(1);
            return;
        }

        var captured = CaptureSaveGame();
        var cursor = captured?.Session.StoryCursor;
        GD.Print($"[resumecheck] 存档游标：{cursor?.Script}:{cursor?.Node}，遭遇 {cursor?.EncounterId}");
        if (captured is null || cursor?.EncounterId is not { Length: > 0 } savedEncounter)
        {
            GD.Print("[resumecheck] 存档没带上遭遇游标");
            QuitGame(1);
            return;
        }

        _waitingEncounter = null;
        try
        {
            var prepared = SavedGameUpgrades.PrepareSavedGame(captured, _loader.StoryClasses, _loader.World);
            _story.Reset();
            SaveGameStore.RestoreSaveGame(_session, prepared.Game);
            ResetCombatRuntimeForRestore();
            _pendingWorldRestore = ReadWorldSnapshot(prepared.Game);
            LoadMap(prepared.MapId, new Vec2((float)prepared.X, (float)prepared.Y), prepared.Facing);
        }
        catch (Exception error)
        {
            GD.Print($"[resumecheck] 读档失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var waiting = _waitingEncounter;
        var status = _story.Runs.Current is { } run ? StoryRunTable.StatusName(run.Status) : "none";
        GD.Print($"[resumecheck] 读档后停在 {waiting}，运行状态 {status}（存档里是 {savedEncounter}）");

        var ok = waiting == savedEncounter && status == "waiting";
        GD.Print($"[resumecheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginRecoveryCheck()
    {
        _hold = true;
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            GD.Print("[recoverycheck] 内容里没有伙伴定义");
            QuitGame(1);
            return;
        }

        try
        {
            _party?.JoinStory(definitionId);
        }
        catch (Exception error)
        {
            GD.Print($"[recoverycheck] 伙伴入队失败：{error.Message}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SyncAllies();
        var memberId = _allies.FirstOrDefault()?.MemberId;
        var member = memberId is null ? null : _party?.Get(memberId);
        if (member is null)
        {
            GD.Print("[recoverycheck] 伙伴没有上阵");
            QuitGame(1);
            return;
        }

        // 两边都压到低血、空蓝：脉冲之后必须都能看到数字往上走。
        SetPlayerHealth(Math.Min(50, _hero?.Player.MaxHealth ?? 50));
        _hero?.SetMana(0);
        member.SetHealth(Math.Min(50, member.Player.MaxHealth));
        member.SetMana(0);

        var heroBefore = MemberHealth(PlayerCombatId);
        var allyBefore = member.Player.Health;
        var allyManaBefore = member.Player.Mana;

        _session.AdvanceCombatFrames(3000, _ => true);
        GD.Print($"[recoverycheck] 上阵 {string.Join(',', ActivePartySlots())}，帧 {_combatClock.Frame}，" +
                 $"脉冲到期={_recovery.PulseDueAtFrame(_combatClock.Frame)}");
        RecoverResources();

        var heroAfter = MemberHealth(PlayerCombatId);
        var allyAfter = member.Player.Health;
        var allyManaAfter = member.Player.Mana;
        GD.Print($"[recoverycheck] 主角 {heroBefore} → {heroAfter}，伙伴 {allyBefore} → {allyAfter}" +
                 $"（魔力 {allyManaBefore} → {allyManaAfter}）");

        // 倒下的成员不该被脉冲救活。
        member.SetHealth(0);
        _session.Advance(3000);
        RecoverResources();
        var stayedDown = member.Player.Health == 0;
        GD.Print($"[recoverycheck] 倒下的伙伴保持 0 血={stayedDown}");

        var ok = heroAfter > heroBefore && allyAfter > allyBefore &&
                 allyManaAfter > allyManaBefore && stayedDown;
        GD.Print($"[recoverycheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }
}
