using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private static Control? TopmostControlAt(Node root, Vector2 point)
    {
        for (var index = root.GetChildCount() - 1; index >= 0; index -= 1)
        {
            if (root.GetChild(index) is not Control control || !control.Visible) continue;

            if (TopmostControlAt(control, point) is { } inner) return inner;
            if (control.MouseFilter == Control.MouseFilterEnum.Ignore) continue;
            if (control.GetGlobalRect().HasPoint(point)) return control;
        }

        return null;
    }

    private async void BeginSettingsCheck()
    {
        var ok = true;

        ShowMenuPage(SystemPanel.PageSettings);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[settingscheck] 设置页 open={_systemPanel.IsOpen}");

        var rows = _systemPanel.GetNode<Control>("Canvas/Content/Settings");
        var names = new[] { "Music", "Effects", "Fps", "HighRefresh", "Weather", "Fullscreen",
            "Critical", "Haptics", "MoveStyle", "EditLayout", "AutoPickup", "AutoPotion" };
        var buttons = new List<Rect2>();
        foreach (var name in names)
        {
            var button = rows.GetNodeOrNull<Button>(name);
            if (button is null)
            {
                GD.Print($"[settingscheck] 缺少按钮 {name}");
                ok = false;
                continue;
            }
            var rect = button.GetGlobalRect();
            var reachable = rows.GetGlobalRect().Encloses(rect) && GetViewportRect().Encloses(rect) &&
                !buttons.Exists(other => other.Intersects(rect)) && TopmostControlAt(_hudLayer, rect.GetCenter()) == button;
            // 每行的图标和右侧开关都必须落在本行内，且不能挡住点击。
            var art = button.GetChildren().OfType<TextureRect>().ToArray();
            reachable &= art.Length == 2 && art.All(image => image.Texture is not null &&
                rect.Encloses(image.GetGlobalRect()) && TopmostControlAt(_hudLayer, image.GetGlobalRect().GetCenter()) == button);
            if (!reachable) GD.Print($"[settingscheck] 按钮或贴图缺失、越界或被遮挡 {name}");
            ok &= reachable;
            buttons.Add(rect);
        }
        GD.Print($"[settingscheck] 同屏按钮 {buttons.Count} 个，检查结果 {ok}");

        _displaySettings.SetFps(true);
        var fps = rows.GetNode<Button>("Fps");
        var indicator = fps.GetNode<TextureRect>("Switch");
        fps.EmitSignal(BaseButton.SignalName.Pressed);
        var offTexture = indicator.Texture;
        var display = new DisplaySettings(ReadUserText, WriteUserText);
        ok &= !display.Fps && display.CriticalDecorations;
        GD.Print($"[settingscheck] 画面设置重读 fps={display.Fps} 暴击光效={display.CriticalDecorations}");
        fps.EmitSignal(BaseButton.SignalName.Pressed);
        ok &= _displaySettings.Fps && indicator.Texture != offTexture;

        _displaySettings.SetHighRefresh(false);
        Inotia4.Application.Main.ApplyHighRefresh(false);
        var reloaded = new DisplaySettings(ReadUserText, WriteUserText);
        var capped = Engine.MaxFps == 60;
        ok &= !reloaded.HighRefresh && capped;
        GD.Print($"[settingscheck] 高帧率关闭：重读={reloaded.HighRefresh}（应为 False），上限={Engine.MaxFps}（应为 60）");
        _displaySettings.SetHighRefresh(true);
        Inotia4.Application.Main.ApplyHighRefresh(true);
        GD.Print($"[settingscheck] 高帧率恢复：上限={Engine.MaxFps}");

        _displaySettings.SetHaptics(false);
        var hapticReload = new DisplaySettings(ReadUserText, WriteUserText);
        ok &= !hapticReload.Haptics;
        GD.Print($"[settingscheck] 震动关闭：重读={hapticReload.Haptics}（应为 False）");
        _displaySettings.SetHaptics(true);

        _controlSettings.SetMoveStyle(MoveControlStyle.Dpad);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var controls = new ControlSettings(ReadUserText, WriteUserText);
        ok &= controls.MoveStyle == MoveControlStyle.Dpad && _stick.DpadActive;
        GD.Print($"[settingscheck] 移动方式重读 {controls.MoveStyle}，摇杆十字键={_stick.DpadActive}");

        _controlSettings.SetMoveStyle(MoveControlStyle.FourWay);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var fourway = new ControlSettings(ReadUserText, WriteUserText);
        var fourwayOk = fourway.MoveStyle == MoveControlStyle.FourWay && !_stick.DpadActive;
        ok &= fourwayOk;
        GD.Print($"[settingscheck] 四向移动重读 {fourway.MoveStyle}，摇杆十字键={_stick.DpadActive}（应为 False）");

        _stick.SetStickVisible(true);
        var stickCenter = _stick.Position;
        _stick._Input(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left, Pressed = true, Position = stickCenter,
        });
        _stick._Input(new InputEventMouseMotion { Position = stickCenter + new Vector2(46f, 12f) });
        var diagonal = _stick.Axis;
        _stick._Input(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left, Pressed = false, Position = stickCenter + new Vector2(46f, 12f),
        });
        var snapped = Math.Abs(diagonal.X) > 0.99f && Math.Abs(diagonal.Y) < 0.01f;
        ok &= snapped;
        GD.Print($"[settingscheck] 四向斜推 → 轴 {diagonal}（应只有一条轴）");

        _controlSettings.SetMoveStyle(MoveControlStyle.Stick);

        _stick.SetStickVisible(true);
        _stick._Input(new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = true });
        var up = _stick.Axis;
        _stick._Input(new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = false });
        ok &= up.Y < -0.99f && _stick.Axis == Vector2.Zero;
        GD.Print($"[settingscheck] 键盘 W → 轴 {up}，松手 {_stick.Axis}");

        var original = _controlLayout!.Snapshot.TryGetValue("attack", out var before)
            ? before
            : ((float, float)?)null;
        _controlLayout.Set("attack", 0.82f, 0.74f);
        var layout = new ControlLayoutPreferences(ReadUserText, WriteUserText);
        var restored = layout.Snapshot.TryGetValue("attack", out var point) &&
                       Math.Abs(point.X - 0.82f) < 0.001f && Math.Abs(point.Y - 0.74f) < 0.001f;
        ok &= restored;
        GD.Print($"[settingscheck] 键位重读普攻={restored}");

        rows.GetNode<Button>("EditLayout").EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var positions = _layoutEditor!.Positions;
        ok &= _layoutEditor.IsOpen && positions.Count == ControlIds.All.Length;
        GD.Print($"[settingscheck] 编辑器 open={_layoutEditor.IsOpen} 控件={positions.Count} " +
                 $"普攻落点={positions.GetValueOrDefault("attack")}");

        var attackAt = positions.GetValueOrDefault("attack");
        var dragged = _layoutEditor.DebugDrag("attack", attackAt, attackAt + new Vector2(-40f, -40f));
        var draggedPoint = _controlLayout.Snapshot.TryGetValue("attack", out var moved) ? moved : (0f, 0f);
        ok &= dragged && Math.Abs(draggedPoint.Item1 - 0.82f) > 0.01f;
        GD.Print($"[settingscheck] 拖动普攻={dragged} 新键位={draggedPoint.Item1:F3},{draggedPoint.Item2:F3}");

        _layoutEditor.Close();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[settingscheck] 关掉编辑器后回到设置页 open={_systemPanel.IsOpen}");

        ShowMenuPage(SystemPanel.PageSave);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var slots = _systemPanel.FindChild("Slots", true, false) as Control;
        var expected = _systemPanel.CanvasPointToViewport(
            new Vector2(SaveBoard.Origin(1024f).X, SaveBoard.ListTop));
        var placed = slots is not null &&
                     slots.GetGlobalTransformWithCanvas().Origin.DistanceTo(expected) < 0.5f;
        ok &= placed;
        GD.Print($"[settingscheck] 存档板位置={placed}（滚动区 " +
                 $"{slots?.GetGlobalTransformWithCanvas().Origin}，应为 {expected}）");

        ShowMenuPage(SystemPanel.PageSettings);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var tabPoint = _systemPanel.CanvasPointToViewport(new Vector2(
            Inotia4.Domain.Ui.MenuTabs.FirstX + 4 * Inotia4.Domain.Ui.MenuTabs.Stride +
            Inotia4.Domain.Ui.MenuTabs.Width / 2f,
            Inotia4.Domain.Ui.MenuTabs.Y + Inotia4.Domain.Ui.MenuTabs.Height / 2f));
        (TopmostControlAt(_systemPanel, tabPoint) as Button)?.EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var switched = !_systemPanel.IsOpen && _questPanel?.IsOpen == true;
        ok &= switched;
        GD.Print($"[settingscheck] 点「任务」切页={switched}（系统面板开 {_systemPanel.IsOpen}，" +
                 $"任务页开 {_questPanel?.IsOpen}）");

        if (original is { } previous) _controlLayout.Set("attack", previous.Item1, previous.Item2);
        else _controlLayout.Reset();

        QuitGame(ok ? 0 : 1);
    }

    private async void BeginBagPageCheck()
    {
        // 塞够两页：必须用**不可堆叠**的物品。可堆叠的药水不管塞多少瓶都只占一格，
        // 页数永远是一页——第一版自检就是这么假通过的。
        var sample = _loader.Items.Items
            .FirstOrDefault(pair => pair.Value.Category == "equipment" && !pair.Value.Stackable);
        if (sample.Key is null)
        {
            GD.Print("[bagpagecheck] 内容里找不到不可堆叠的物品，验不了翻页");
            QuitGame(1);
            return;
        }

        for (var index = 0; index < InventoryPaging.PageSize * 2 + 4; index += 1) _bag.Add(sample.Key, 1);
        ToggleBag();
        if (_bagPanel is null)
        {
            GD.Print("[bagpagecheck] 背包面板没建出来");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var problems = new List<string>();
        var count = _bagPanel.DebugSlotCount;
        var pages = InventoryPaging.PageCount(count);
        GD.Print($"[bagpagecheck] 全部页 {count} 格、{pages} 页，起始 {_bagPanel.DebugPageLabel}");
        if (pages < 2) problems.Add($"只塞出 {pages} 页，验不到翻页（格数 {count}）");
        if (_bagPanel.DebugPage != 0) problems.Add($"进来不在第一页（{_bagPanel.DebugPage}）");

        // 翻页条必须画出来。**一页时也要画**——旧版一页就整条隐藏，
        // 玩家的包里物品少，结果完全看不到这个功能（用户实测反馈「在哪，我怎么没看到」）。
        if (!_bagPanel.DebugPagerDrawn) problems.Add("翻页条没画出来");
        if (InventoryPaging.PageCount(1) != 1) problems.Add("一页的页数算错了");

        // 记下第一页第一格的物品，翻走再翻回来必须还是它（格号不能被翻页改掉）。
        var before = _bag.AllCells;
        _bagPanel.DebugTurnPage(1);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[bagpagecheck] 下一页：{_bagPanel.DebugPageLabel}（页号 {_bagPanel.DebugPage}）");
        if (_bagPanel.DebugPage != 1) problems.Add($"翻下一页后页号是 {_bagPanel.DebugPage}，应为 1");

        // 到底之后继续按不该越界。
        _bagPanel.DebugTurnPage(1);
        _bagPanel.DebugTurnPage(1);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_bagPanel.DebugPage != pages - 1)
            problems.Add($"连翻到底后页号 {_bagPanel.DebugPage}，应为 {pages - 1}");

        _bagPanel.DebugTurnPage(-1);
        _bagPanel.DebugTurnPage(-1);
        _bagPanel.DebugTurnPage(-1);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[bagpagecheck] 翻回：{_bagPanel.DebugPageLabel}（页号 {_bagPanel.DebugPage}）");
        if (_bagPanel.DebugPage != 0) problems.Add($"翻回第一页失败（页号 {_bagPanel.DebugPage}）");

        var after = _bag.AllCells;
        if (after.Count != before.Count || before.Where((cell, index) => cell?.Id != after[index]?.Id).Any())
            problems.Add("翻页之后背包格位变了（翻页不该改格号）");

        if (_bagPanel.DebugGridRect is not { } gridRect) problems.Add("网格区没记下来，手势翻页不会生效");
        else
        {
            GD.Print($"[bagpagecheck] 网格区 {gridRect}");
            if (gridRect.Position.Y < 150f)
                problems.Add($"网格区 y={gridRect.Position.Y:F0} 落到了屏幕上半部，换算用错层了");
            if (gridRect.Size.X < 200f) problems.Add($"网格区宽只有 {gridRect.Size.X:F0}，不像网格");
        }

        _bagPanel.DebugSwipe(20f);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_bagPanel.DebugPage != 0) problems.Add($"横滑 20 像素不该翻页（页号 {_bagPanel.DebugPage}）");

        _bagPanel.DebugSwipe(-120f);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[bagpagecheck] 左滑 → {_bagPanel.DebugPageLabel}");
        if (_bagPanel.DebugPage != 1) problems.Add($"左滑没翻到下一页（页号 {_bagPanel.DebugPage}）");

        _bagPanel.DebugSwipe(120f);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[bagpagecheck] 右滑 → {_bagPanel.DebugPageLabel}");
        if (_bagPanel.DebugPage != 0) problems.Add($"右滑没翻回上一页（页号 {_bagPanel.DebugPage}）");

        _bagPanel.PagerKey(Key.D);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_bagPanel.DebugPage != 1) problems.Add($"按 D 没翻到下一页（页号 {_bagPanel.DebugPage}）");
        _bagPanel.PagerKey(Key.Left);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[bagpagecheck] 键盘 D/← → {_bagPanel.DebugPageLabel}");
        if (_bagPanel.DebugPage != 0) problems.Add($"按 ← 没翻回上一页（页号 {_bagPanel.DebugPage}）");

        // 遗留手势：在格子上按下（被拖动逻辑收走）后，下一次点击的位移不能被
        // 结算成翻页——「点使用总是翻页」的根源。DebugPressGrid 走真实按下路径
        // （起一条手势再被拖动收尾作废）；DebugClick 扮演点说明面板上的「使用」
        // 按钮：网格外按下+松开，把遗留手势作废且不产生翻页。页号必须纹丝不动。
        _bagPanel.DebugPressGrid();
        _bagPanel.DebugClick(_bagPanel.DebugGridRect!.Value.Position - new Vector2(400f, 60f));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_bagPanel.DebugPage != 0) problems.Add($"遗留手势被结算成了翻页（页号 {_bagPanel.DebugPage}）");

        if (problems.Count == 0)
        {
            GD.Print("[bagpagecheck] 通过：翻页只换显示区间，格号与背包状态不变");
            QuitGame(0);
            return;
        }

        GD.Print($"[bagpagecheck] 未通过：{string.Join("；", problems)}");
        QuitGame(1);
    }

    /// <summary>
    /// 无头自检：技能页左栏的队员头像要能点。加入一位剧情伙伴、打开技能页，
    /// 切到「自动」分类后点伙伴头像：面板要换成伙伴的职业技能、分类停在原处；
    /// 再点回主角头像，面板重新显示主角技能。
    /// </summary>
    private async void BeginSkillMemberCheck()
    {
        var definitionId = _loader.Companions.Definitions
            .FirstOrDefault(pair => pair.Value.SourceOrDefault == "story").Key;
        if (definitionId is null)
        {
            GD.Print("[skillmembercheck] 内容里没有剧情伙伴定义");
            QuitGame(1);
            return;
        }

        try
        {
            _party?.JoinStory(definitionId);
        }
        catch (Exception error)
        {
            GD.Print($"[skillmembercheck] 伙伴入队失败：{error.Message}");
            QuitGame(1);
            return;
        }

        ToggleSkills();
        if (_skillPanel is not { IsOpen: true })
        {
            GD.Print("[skillmembercheck] 技能页没打开");
            QuitGame(1);
            return;
        }
        var panel = _skillPanel;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var problems = new List<string>();
        var companionId = $"story-{definitionId}";
        var companion = _party?.Get(companionId);
        if (companion is null) problems.Add($"名册里找不到伙伴 {companionId}");

        Button? ContentButtonAt(Vector2 contentPoint)
        {
            var viewportPoint = panel.ContentPointToViewport(contentPoint);
            return TopmostControlAt(panel, viewportPoint) as Button;
        }

        Button? AvatarAt(int index) => ContentButtonAt(new Vector2(
            PartyColumnLayout.FrameX + PartyColumnLayout.FrameWidth / 2f,
            PartyColumnLayout.FrameTop + index * PartyColumnLayout.Stride +
            PartyColumnLayout.HitHeight / 2f));

        Button? TabAt(int index)
        {
            var tab = SkillLayouts.Tab(index);
            return ContentButtonAt(new Vector2(tab.X + tab.Width / 2f, tab.Y + tab.Height / 2f));
        }

        void CheckSkillButtons(bool automatic)
        {
            var positions = _loader.MenuPanels.SkillPositions;
            for (var index = 0; index < positions.Length; index++)
            {
                var position = positions[index];
                if (automatic && position.Column >= SkillLayouts.ActiveColumns) continue;
                var cell = SkillLayouts.GridCell(position.Column, position.Row, automatic);
                var y = cell.Y + cell.Height / 2f;
                var x = cell.X + cell.Width * (automatic ? .25f : .5f);
                if (ContentButtonAt(new Vector2(x, y))?.Name != $"Skill{index}")
                    problems.Add($"{panel.DebugSection} 第 {index + 1} 个技能中心未命中自己的按钮");
                if (!automatic) continue;
                var frequency = panel.FindChild($"Frequency{index}", true, false) as Button;
                var right = ContentButtonAt(new Vector2(cell.X + cell.Width * .75f, y));
                if (frequency is null ? right?.Name != $"Skill{index}" : right != frequency)
                    problems.Add($"第 {index + 1} 个技能的频率或锁定图标点不到");
            }
        }

        CheckSkillButtons(false);
        var aiTab = TabAt(1);
        if (aiTab is null) problems.Add("「自动」页签点不到");
        else aiTab.EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (panel.DebugSection != "ai")
            problems.Add($"切到自动页后分类是 {panel.DebugSection}");

        CheckSkillButtons(true);
        if (panel.SelectedSkillId is { } first && _party is { } roster)
        {
            var initial = roster.HeroAiFrequency.GetValueOrDefault(first, 1);
            for (var step = 1; step <= 3; step++)
            {
                if (panel.FindChild("Frequency0", true, false) is not Button toggle)
                {
                    problems.Add("首个主动技能缺少频率按钮");
                    break;
                }
                toggle.EmitSignal(BaseButton.SignalName.Pressed);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (roster.HeroAiFrequency.GetValueOrDefault(first, 1) != (initial + step) % 3)
                    problems.Add($"第 {step} 次点按没有切换施放频率");
            }
        }
        for (var level = 0; level < 3; level++)
        {
            var bounds = SkillLayouts.CounterattackButton(level);
            var center = new Vector2(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
            if (ContentButtonAt(center)?.Name != $"Counterattack{level}")
                problems.Add($"自动页反击档位 {level} 点不到");
        }
        var companionAvatar = AvatarAt(1);
        if (companionAvatar is null) problems.Add("伙伴头像不是可点按钮");
        else companionAvatar.EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        GD.Print($"[skillmembercheck] 点伙伴头像后：显示 {panel.DebugMemberId}，" +
                 $"选中技能 {panel.SelectedSkillId ?? "无"}，分类 {panel.DebugSection}");
        if (panel.DebugMemberId != companionId)
            problems.Add($"点伙伴头像后仍显示 {panel.DebugMemberId}，应为 {companionId}");
        if (panel.DebugSection != "ai")
            problems.Add($"换队员后分类跳成了 {panel.DebugSection}，应留在 ai");
        if (companion is not null)
        {
            var companionSkills = _loader.Skills.Class(companion.ClassId)?.SkillIds ?? [];
            var selected = panel.SelectedSkillId;
            if (selected is null || !companionSkills.Contains(selected))
                problems.Add($"换到伙伴后选中的技能 {selected ?? "无"} 不属于其职业 {companion.ClassId}");
        }

        var playerAvatar = AvatarAt(0);
        if (playerAvatar is null) problems.Add("主角头像不是可点按钮");
        else playerAvatar.EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        GD.Print($"[skillmembercheck] 点回主角头像后：显示 {panel.DebugMemberId}，" +
                 $"选中技能 {panel.SelectedSkillId ?? "无"}，分类 {panel.DebugSection}");
        if (panel.DebugMemberId != "player")
            problems.Add($"点回主角头像后显示 {panel.DebugMemberId}，应为 player");
        if (panel.DebugSection != "ai")
            problems.Add($"点回主角后分类跳成了 {panel.DebugSection}，应留在 ai");

        if (problems.Count == 0)
        {
            GD.Print("[skillmembercheck] 通过：点队员头像换人，分类停在原处");
            QuitGame(0);
            return;
        }

        GD.Print($"[skillmembercheck] 未通过：{string.Join("；", problems)}");
        QuitGame(1);
    }

    private async void BeginPageCheck()
    {
        _hold = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        string sample = string.Concat(Enumerable.Repeat(
            "这是一句用来确认对话框会按宽高切页、而不是把后半段裁掉的测试台词，", 6));

        var (pages, width, lines) = await _dialogue.PaginateForCheck(sample);
        var pageLines = _dialogue.LastPageLines.ToList();

        var joined = string.Concat(pages.Select(page => DialoguePager.TypedIndex(page.Text).Text));
        var whole = DialoguePager.TypedIndex(sample).Text;
        var lossless = joined == whole;
        var withinLines = pageLines.All(count => count <= lines);

        GD.Print($"[pagecheck] 正文区宽 {width:0}、每页 {lines} 行；长句 {whole.Length} 字 → {pages.Count} 页，" +
                 $"各页行数 [{string.Join(",", pageLines)}]");
        GD.Print($"[pagecheck] 不丢字={lossless}，每页不超行={withinLines}");

        var (shortPages, _, _) = await _dialogue.PaginateForCheck("好。");
        GD.Print($"[pagecheck] 短句页数={shortPages.Count}（应为 1）");

        var (screenPages, screenWidth, screenLines) = await _dialogue.PaginateForCheck(sample, true);
        GD.Print($"[pagecheck] 全屏叙述：宽 {screenWidth:0}、每页 {screenLines} 行 → {screenPages.Count} 页");

        var ok = pages.Count >= 2 && lossless && withinLines && shortPages.Count == 1 && screenPages.Count >= 1;
        GD.Print($"[pagecheck] 通过={ok}");

        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") >= 0)
        {
            GD.Print("[pagecheck] 显示测试长句，等截图");
            _ = _dialogue.ShowAsync("测试", sample);
            return;
        }

        _dialogue.Close();
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginQuickCheck()
    {
        _hold = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (_saveButton is null || _statusHud is null || _mapButton is null || _hudLayer is null)
        {
            GD.Print("[quickcheck] 左侧按钮没建出来");
            QuitGame(1);
            return;
        }

        var problems = new List<string>();
        var size = GetViewportRect().Size;

        RefreshHudText();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var coordinates = $"({Mathf.RoundToInt(_position.X)}, {Mathf.RoundToInt(_position.Y)})";
        if (!_hud.IsVisibleInTree() || _hud.Size.Y < _hud.GetLineHeight() || !_hud.Text.Contains($"{_map.Name} v{_session.Visit}") ||
            !_hud.Text.Contains(FacingLabel(_player.Facing)) || !_hud.Text.Contains(coordinates) ||
            _fpsHud.Visible != _displaySettings.Fps ||
            (_fpsHud.Visible && _fpsHud.Text != $"FPS {_shownLocation?.Fps}"))
            problems.Add($"左上角地图信息不完整：{_hud.Text}");

        var locationText = _hud.Text;
        var rateText = _fpsHud.Text;
        var beforeQuest = _journal.Book.Checkpoint();
        _journal.Accept("grafton-mission", "script");
        RefreshHudText();
        SetLocationLine("营地 v1 朝东 (1, 2)", "FPS 144");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var gap = _fpsHud.GetGlobalRect().Position.X - _hud.GetGlobalRect().Position.X -
                  _hud.GetThemeFont("font").GetStringSize(_hud.Text, HorizontalAlignment.Left, -1,
                      _hud.GetThemeFontSize("font_size")).X;
        if (gap < 1 || gap > 6) problems.Add($"短地图名和帧率之间的间隔异常：{gap}");
        if (!_questHud.IsVisibleInTree() || _questHud.Text != "◆ 刺杀格里普顿伯爵 0/1" ||
            _questHud.Size.Y < _questHud.GetLineHeight() ||
            !Mathf.IsEqualApprox(_questHud.GetGlobalRect().Position.Y, _hud.GetGlobalRect().End.Y))
            problems.Add($"任务文字被裁切或没有紧跟位置行：{_questHud.GetGlobalRect()}");
        if (!_questPlaceHud.IsVisibleInTree() || _questPlaceHud.Text != "目标地点：沉默之洞2" ||
            _questPlaceHud.Size.Y < _questPlaceHud.GetLineHeight() ||
            !Mathf.IsEqualApprox(_questPlaceHud.GetGlobalRect().Position.Y, _questHud.GetGlobalRect().End.Y))
            problems.Add($"目标地点没有紧跟任务进度：{_questPlaceHud.Text} {_questPlaceHud.GetGlobalRect()}");
        if (OS.GetCmdlineUserArgs().Contains("--shot"))
        {
            SetLocationLine(locationText, rateText);
            return;
        }
        _tracker.ReportDefeat("enemy-earl-grafton-1");
        RefreshHudText();
        if (_questPlaceHud.Text != "交付地点：黑暗骑士团营地")
            problems.Add($"可交付时没有更新地点：{_questPlaceHud.Text}");
        _journal.Book.RollbackTo(beforeQuest);
        RefreshHudText();
        if (_questPlaceHud.Visible) problems.Add("没有可见任务时仍有地点提示");
        SetLocationLine(new string('长', 48) + locationText, "FPS 144");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var rate = _fpsHud.GetGlobalRect();
        var location = _hud.GetGlobalRect();
        if (_hud.GetLineCount() < 2 || _fpsHud.GetLineCount() != 1 ||
            !Mathf.IsEqualApprox(rate.Position.Y, location.Position.Y) || rate.Position.X < location.End.X ||
            rate.End.X > _hudColumn.GetGlobalRect().End.X || rate.Size.X < _fpsHud.GetMinimumSize().X)
            problems.Add($"长地图名时帧率未完整保留在首行：{location} / {rate}");
        SetLocationLine(locationText, rateText);

        Rect2 RectOf(Control button) =>
            new(button.Position, Vector2.One * SaveIconSize * button.Scale.X);

        var save = RectOf(_saveButton);
        var map = RectOf(_mapButton);
        GD.Print($"[quickcheck] 存档钮 {save}，地图钮 {map}（视口 {size}）");

        foreach (var (label, button, rect) in new[]
                 {
                     ("存档", _saveButton, save),
                     ("地图", _mapButton, map),
                 })
        {
            if (!button.Visible) problems.Add($"{label}钮不可见");
            if (rect.Position.X > size.X * 0.05f) problems.Add($"{label}钮没有贴着左缘");
            if (rect.Position.Y < size.Y * 0.1f || rect.End.Y > size.Y * 0.6f)
                problems.Add($"{label}钮纵向不在左侧那条空档里");

            // 中心点必须点得到按钮本身：这一条才说明它没被别的 HUD 压住。
            var center = rect.Position + rect.Size / 2f;
            var topmost = TopmostControlAt(_hudLayer, center);
            GD.Print($"[quickcheck] {label}钮中心 {center} 命中的是 {topmost?.Name ?? "（空）"}");
            if (topmost is not Button) problems.Add($"{label}钮中心点被别的东西挡住了");
        }

        if (map.Position.Y < save.End.Y || map.Position.X != save.Position.X)
            problems.Add("地图和存档按钮重叠或没有对齐");

        var attack = _actionControls.GetNode<Control>("Attack");
        Texture2D? AttackFace()
        {
            var faces = attack.GetChildren().OfType<TextureRect>().Where(face => face.Visible).ToArray();
            return faces.Length == 1 ? faces[0].Texture : null;
        }

        _actionControls.SetInteraction("");
        var sword = AttackFace();
        _actionControls.SetInteraction("交谈");
        var disc = AttackFace();
        if (disc is null || disc == sword ||
            !attack.GetChildren().OfType<Label>().Any(label => label.Visible && label.Text == "交谈"))
            problems.Add("交谈时普攻图标没有换成一枚空底圆章和交谈文字");
        _actionControls.SetInteraction("");
        if (sword is null || sword != AttackFace() || attack.GetChildren().OfType<Label>().Any(label => label.Visible))
            problems.Add("结束交谈后普攻图标未恢复");

        var swap = _actionControls.GetNode<Button>("ShortcutSwap/SwitchPage");
        if (_actionControls.GetNode("ShortcutSwap").GetChildren().Any(child => child is Label))
            problems.Add("换组图标上不应显示数字");
        if (TopmostControlAt(_hudLayer, swap.GetGlobalRect().GetCenter()) != swap)
            problems.Add("换组按键被遮挡");
        for (var expected = 2; expected >= 1; expected--)
        {
            using var tap = new InputEventScreenTouch { Index = 1, Pressed = true };
            swap.EmitSignal(Control.SignalName.GuiInput, tap);
            tap.Pressed = false;
            _actionControls._Input(tap);
            RefreshShortcutPage();
            if (_skills?.ShortcutPage(_classId) != expected - 1)
                problems.Add($"换组后应为第 {expected} 组");
        }

        var portrait = _statusHud.GetNode<Control>("ControlledMember");
        if (TopmostControlAt(_hudLayer, portrait.GetGlobalRect().GetCenter()) != portrait)
            problems.Add("右上角头像被遮挡");
        foreach (var pressed in new[] { true, false })
        {
            using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed };
            portrait.EmitSignal(Control.SignalName.GuiInput, click);
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_statusPanel is not { IsOpen: true })
            problems.Add("点头像未打开人物页");
        else
        {
            if (_statusPanel.FindChild("OpenSettings", recursive: true, owned: false) is not null)
                problems.Add("人物页仍有重复的设置入口");
            foreach (var tab in MenuTabs.All)
            {
                if (_statusPanel.FindChild($"Tab_{tab.Page}", recursive: true, owned: false) is not Button button ||
                    !button.GetChildren().OfType<TextureRect>().Any(icon => icon.Visible && icon.Texture is not null))
                    problems.Add($"{tab.Label}页签没有显示图标");
            }
            var gauges = _statusPanel.FindChildren("*", "ProgressBar", recursive: true, owned: false);
            if (gauges.Count != 3 || gauges.OfType<ProgressBar>().Any(bar => bar.Size.Y > StatusLayouts.GaugeFill.Height))
                problems.Add("人物页状态条数量或高度异常，可能遮住下一行读数");
            _statusPanel.FindChild($"Tab_{SystemPanel.PageSystem}", true, false)?.EmitSignal(BaseButton.SignalName.Pressed);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_statusPanel.IsOpen || !_systemPanel.IsOpen ||
                _systemPanel.FindChild("OpenSettings", true, false) is not Button settings ||
                TopmostControlAt(_hudLayer, settings.GetGlobalRect().GetCenter()) != settings)
                problems.Add("系统页没有可点击的设置入口");
            else
            {
                settings.EmitSignal(BaseButton.SignalName.Pressed);
                if (_systemPanel.FindChild("Settings", true, false) is null)
                    problems.Add("系统页未切换到设置");
                HandleBackRequest();
                if (MenuOpen()) problems.Add("退出设置后仍有菜单打开");
            }
        }

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[quickcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[quickcheck] 通过：存档与地图可点，双箭头无数字且能切换快捷栏，头像打开人物页，系统页可进入设置并返回");
        QuitGame(0);
    }

    /// <summary>
    /// 无头自检快速传送：核对左侧罗盘 → 区域地图 → 世界地图只画去过的地点 → 点一次直接传送到
    /// 上次离开的站位（没站位时回入口默认点），以及当前地点禁用、未去过地点不生成控件。
    /// 跑法：<c>--warpcheck</c>（默认从开局的黑暗骑士团营地去贝勒塞教团教会再传回来）。
    /// </summary>
    private async void BeginWarpCheck()
    {
        _hold = true;
        var problems = new List<string>();

        for (var frame = 0; frame < 120 && _loading is { Visible: true }; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (_map is null || _worldMapPanel is null || _mapButton is null ||
            _menuBackdrop is null || _menuClose is null || _grid is null)
        {
            GD.Print("[warpcheck] 世界地图面板或左侧按钮没建出来");
            QuitGame(1);
            return;
        }

        Task Click(Button button) => ClickAt(button.GetGlobalRect().GetCenter());

        // 用地图画布上的金边交点检查关闭钮，避免只点按钮自身的中心而漏掉布局偏移。
        Vector2 MapCorner() => _worldMapPanel.GetNode<Control>("Canvas/Content")
            .GetGlobalTransformWithCanvas() * new Vector2(996, 60);

        void CheckMapClose()
        {
            if (_worldMapPanel.GetNodeOrNull<Button>("Canvas/Content/MapMode") is not { } toggle)
            {
                problems.Add("缺少地图切换按钮，无法核对右上角的关闭位置");
                return;
            }
            var close = _menuClose.GetChild<Button>(0).GetGlobalRect();
            if (close.GetCenter().DistanceTo(MapCorner()) > 1 || close.Intersects(toggle.GetGlobalRect()) ||
                !GetViewportRect().Encloses(close))
                problems.Add($"地图关闭钮应对准右上角且不遮挡切换按钮：{close}");
        }

        async Task ClickAt(Vector2 point)
        {
            foreach (var pressed in new[] { true, false })
            {
                using var input = new InputEventMouseButton
                {
                    Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, Pressed = pressed,
                };
                GetViewport().PushInput(input, true);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        async Task OpenLocal()
        {
            await Click(_mapButton.GetChild<Button>(0));
            if (!_worldMapPanel.LocalVisible || _worldMapPanel.MapNodeIds.Count != 0 ||
                _worldMapPanel.ListRowIds.Count != 0 ||
                _worldMapPanel.GetNodeOrNull<TextureRect>("Canvas/Content/LocalMap") is not { Texture: ViewportTexture } preview ||
                Math.Abs(Math.Max(preview.Size.X, preview.Size.Y) - 436) > 0.1f ||
                _worldMapPanel.GetNodeOrNull<Node2D>("Terrain/Scenery") is not { } scenery ||
                scenery.GetNodeOrNull<Sprite2D>("Ground") is null || scenery.GetNodeOrNull<Sprite2D>("Canopy") is null ||
                scenery.FindChildren("*", "Sprite2D", owned: false).Count != _map.Features.Length + 2)
                problems.Add("点罗盘应先显示当前区域的地面、景物和树冠，隐藏传送控件");
        }

        async Task SwitchMap()
        {
            var local = _worldMapPanel.LocalVisible;
            var title = local ? "切换至世界地图" : "切换至区域地图";
            if (_worldMapPanel.GetNodeOrNull<Button>("Canvas/Content/MapMode") is not { } button ||
                !button.GetChildren().OfType<Label>().Any(label => label.Text == title))
            {
                problems.Add($"缺少{title}按钮");
                return;
            }
            await Click(button);
            if (_worldMapPanel.LocalVisible == local) problems.Add($"{title}没有生效");
        }

        async Task WaitTravelEnd()
        {
            for (var frame = 0; frame < 600 && _loadingWorld; frame += 1)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (_loadingWorld) problems.Add("转场没有收尾");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        const string firstId = "shadow-camp";
        const string secondId = "sanctus-church";
        var first = WorldTravelCatalog.Find(firstId);
        var second = WorldTravelCatalog.Find(secondId);
        if (first is null || second is null)
        {
            GD.Print("[warpcheck] 地点目录缺项");
            QuitGame(1);
            return;
        }

        _autoSaver.Suspend();
        var beforeGuide = _journal.Book.Checkpoint();
        if (_map.Id == first.EntryMapId) _journal.Accept("grafton-mission", "script");
        // 1. 开局：只有黑暗骑士团营地是去过的，其余地点一个控件都不该建出来。
        if (!_session.Travel.IsVisited(firstId)) problems.Add("开局没有把黑暗骑士团营地记为去过");
        if (!_mapButton.Visible) problems.Add("左侧地图钮开局不可见");

        await OpenLocal();
        CheckMapClose();
        if (OS.GetCmdlineUserArgs().Contains("--localshot") && OS.GetCmdlineUserArgs().Contains("--shot"))
        {
            _shotCountdown = 4;
            return;
        }
        // 点地、查看设施和出口只能改变面板上的选择，不启动移动或关闭面板。
        var beforeSelection = ControlPosition;
        await Click(_worldMapPanel.GetNode<Button>("Canvas/Content/CurrentDetails"));
        if (_worldMapPanel.GetNodeOrNull<Control>("Canvas/Content/PlaceDetails") is not { } details ||
            !details.FindChildren("*", "Label", owned: false).OfType<Label>().Any(l => l.Text.Contains("商店")))
            problems.Add("本地详情未显示商店与设施");
        _Notification((int)NotificationWMGoBackRequest);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!_worldMapPanel.LocalVisible || _worldMapPanel.HasNode("Canvas/Content/PlaceDetails"))
            problems.Add("返回应仅关闭地点详情");

        var terrain = _worldMapPanel.GetNode<TextureRect>("Canvas/Content/LocalMap");
        await ClickAt(terrain.GetGlobalRect().GetCenter());
        if (!_worldMapPanel.LocalVisible || _route is not null) problems.Add("点击地图地面触发了移动");
        if (_worldMapPanel.GetNodeOrNull<Button>("Canvas/Content/Service_0") is { } shop &&
            _worldMapPanel.GetNodeOrNull<Button>("Canvas/Content/ShowMarkers") is { } tab)
        {
            if (shop.GetNodeOrNull<Control>("Symbol") is null) problems.Add("商店缺少像素图标");
            await Click(shop);
            if (_worldMapPanel.GetNodeOrNull<Label>("Canvas/Content/MarkerDetail") is not { } detail ||
                !detail.Text.Contains("商店") || _route is not null) problems.Add("点击营地商店应只显示详情");
            await Click(tab);
            if (_worldMapPanel.GetNodeOrNull<ScrollContainer>("Canvas/Content/Services") is not { } services)
                problems.Add("人物与设施列表没有显示");
            else
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var serviceRow = services.GetChild(0).GetChild<Button>(0);
                var servicePin = _worldMapPanel.GetNode<Button>("Canvas/Content/Service_0");
                servicePin.EmitSignal(Control.SignalName.MouseEntered);
                if (serviceRow.GetNodeOrNull<Control>("Outline") is not { Visible: true })
                    problems.Add("悬停在商店标记上未高亮设施行");
                servicePin.EmitSignal(Control.SignalName.MouseExited);
                await Click(serviceRow);
                if (_worldMapPanel.GetNodeOrNull<Control>("Canvas/Content/Selection") is not { Visible: true })
                    problems.Add("设施列表未高亮图上位置");
            }
            if (_worldMapPanel.GetNodeOrNull<Button>("Canvas/Content/ShowExits") is { } exits) await Click(exits);
        }
        else problems.Add("营地缺商店标记");
        if (_worldMapPanel.GetNodeOrNull<Button>("Canvas/Content/Gate_0") is { } gate) await Click(gate);
        else problems.Add("营地东门缺少标记");
        if (!_worldMapPanel.LocalVisible || _route is not null || ControlPosition != beforeSelection)
            problems.Add("查看设施和出口时不应离开地图或移动角色");

        if (_worldMapPanel.DebugGateCount != 1 ||
            _worldMapPanel.DebugObjective?.Route?.First != "shadow-forest-west")
            problems.Add("区域地图应合并营地东出口，标出伯爵任务的下一站");
        if (_worldMapPanel.GetNodeOrNull<ScrollContainer>("Canvas/Content/Itinerary") is not { } routeList ||
            routeList.FindChildren("*", "Label", owned: false).OfType<Label>().Count(l => l.Text == "沉默之洞2") != 1)
            problems.Add("沿途地点应包括任务终点");
        await SwitchMap();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!_worldMapPanel.IsOpen) problems.Add("世界地图没有打开");
        if (_menuBackdrop.Visible != true) problems.Add("世界地图打开后遮罩没出现");
        if (_menuClose.Visible != true) problems.Add("世界地图打开后关闭钮没出现");
        CheckMapClose();
        if (_mapButton.Visible) problems.Add("世界地图打开后左侧按钮没收起来");
        if (!MenuOpen()) problems.Add("世界地图打开后菜单状态没识别");
        if (!IsAnyPanelOpen()) problems.Add("世界地图打开后操作没有锁住");
        if (!_worldMapPanel.DebugMapDrawn) problems.Add("世界地图底图没画出来");
        if (_worldMapPanel.DebugCurrentPlaceId != firstId)
            problems.Add($"当前位置写的是 {_worldMapPanel.DebugCurrentPlaceId ?? "空"}，应为黑暗骑士团营地");
        if (_worldMapPanel.MapNodeIds.Count != 1 || _worldMapPanel.MapNodeIds[0] != firstId)
            problems.Add($"开局地图标记应只有 1 个（{string.Join(",", _worldMapPanel.MapNodeIds)}）");
        if (_worldMapPanel.ListRowIds.Count != 1 || _worldMapPanel.ListRowIds[0] != firstId)
            problems.Add($"开局名单应只有 1 行（{string.Join(",", _worldMapPanel.ListRowIds)}）");
        foreach (var place in WorldTravelCatalog.Places)
        {
            if (place.Id == firstId) continue;
            if (_worldMapPanel.MapNodeIds.Contains(place.Id) ||
                _worldMapPanel.ListRowIds.Contains(place.Id))
                problems.Add($"没去过的 {place.Id} 也建了控件");
        }

        if (!_worldMapPanel.DebugMapNodeDisabled(firstId))
            problems.Add("当前所在地点的地图标记没有禁用");
        if (!_worldMapPanel.DebugListRowDisabled(firstId))
            problems.Add("当前所在地点的名单行没有禁用");
        if (_worldMapPanel.ClickMapNode(firstId)) problems.Add("当前所在地点的地图标记还能点");

        // 2. 标记和名单行都要真的能点到。
        if (_worldMapPanel.TryMapNodeCenter(firstId, out var mapPoint))
        {
            var hit = TopmostControlAt(_worldMapPanel, mapPoint);
            if (hit is not Button) problems.Add($"地图标记中心被 {(hit?.Name ?? "空")} 挡住了");
        }
        else
        {
            problems.Add("地图标记中心取不到");
        }

        if (_worldMapPanel.TryListRowCenter(firstId, out var rowPoint))
        {
            var hit = TopmostControlAt(_worldMapPanel, rowPoint);
            if (hit is not Button) problems.Add($"名单行中心被 {(hit?.Name ?? "空")} 挡住了");
        }
        else
        {
            problems.Add("名单行中心取不到");
        }

        await SwitchMap();
        if (_worldMapPanel.DebugObjective?.Route?.First != "shadow-forest-west")
            problems.Add("切回区域地图后丢失任务路线");
        await SwitchMap();
        if (!_worldMapPanel.DebugMapNodeDisabled(firstId)) problems.Add("切回世界地图后未恢复传送状态");
        _journal.Book.RollbackTo(beforeGuide);

        // 3. 返回键先收世界地图，不能越过它开系统页。
        _Notification((int)NotificationWMGoBackRequest);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_worldMapPanel.IsOpen) problems.Add("返回键没有关掉世界地图");
        if (_systemPanel is { IsOpen: true }) problems.Add("返回键越过世界地图开了系统页");
        if (_menuBackdrop.Visible) problems.Add("世界地图关掉后遮罩还在");
        if (_menuClose.Visible) problems.Add("世界地图关掉后关闭钮还在");
        if (CloseButtonRect().Position != new Vector2(MenuCloseX, MenuCloseY))
            problems.Add("关掉地图后共用关闭钮没有回到菜单原位");

        // 4. 在营地走一步（记录站定位置与朝向），再去第二个主要地点。
        _player.SetFacing("east");
        var departure = FindStandable(_grid, new Vec2(first.EntrySpawn.X + 24f, first.EntrySpawn.Y));
        PlacePlayer(departure);
        var savedPosition = _session.Position;
        var savedFacing = _session.Facing;
        if (savedFacing != "east") problems.Add($"离开前的朝向没记成 east，而是 {savedFacing}");

        LoadMapWithTransition(second.EntryMapId, second.EntrySpawn, second.EntryFacing);
        await WaitTravelEnd();
        if (_map.Id != second.EntryMapId)
            problems.Add($"进入第二个地点后地图是 {_map.Id}，应为 {second.EntryMapId}");
        if (!_session.Travel.IsVisited(secondId)) problems.Add("进入入口地图后没有记成去过");

        // 刚进图还没移动：落点应是目录默认出生点，而不是被默认点覆盖的站位。
        if (!_session.Travel.TryResolve(secondId, out var untouched) ||
            untouched.Position != second.EntrySpawn || untouched.Facing != second.EntryFacing)
            problems.Add("刚进图未移动时落点不是入口默认出生点");
        if (!_session.Travel.TryResolve(firstId, out var firstLanding) ||
            firstLanding.Position != savedPosition || firstLanding.Facing != savedFacing)
            problems.Add("第一个地点的落点不是上次离开时的站位与朝向");

        // 5. 再打开：显示两个地点，当前是第二个（禁用），第一个可点。
        await OpenLocal();
        await SwitchMap();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!_worldMapPanel.IsOpen) problems.Add("第二次打开世界地图失败");
        if (_worldMapPanel.DebugCurrentPlaceId != secondId)
            problems.Add($"当前位置应为 {secondId}，实际是 {_worldMapPanel.DebugCurrentPlaceId ?? "空"}");
        if (_worldMapPanel.MapNodeIds.Count != 2 || _worldMapPanel.ListRowIds.Count != 2)
            problems.Add($"去过两个地点后标记/名单应为 2（{_worldMapPanel.MapNodeIds.Count}/" +
                         $"{_worldMapPanel.ListRowIds.Count}）");
        if (!_worldMapPanel.DebugMapNodeDisabled(secondId) || !_worldMapPanel.DebugListRowDisabled(secondId))
            problems.Add("第二个地点是当前所在地，却没有禁用");
        if (_worldMapPanel.DebugMapNodeDisabled(firstId))
            problems.Add("第一个地点不该禁用");

        var unvisited = WorldTravelCatalog.Find("piolren-meadows");
        if (unvisited is not null)
        {
            if (_worldMapPanel.TryMapNodeCenter(unvisited.Id, out _) ||
                _worldMapPanel.MapNodeIds.Contains(unvisited.Id))
                problems.Add("没去过的地点不该有地图标记");
            if (_session.Travel.TryResolve(unvisited.Id, out _))
                problems.Add("没去过的地点不该能传送到");
        }

        // 6. 点名单行传送回第一个地点：落回上次离开时的站位与朝向。
        if (!_worldMapPanel.ClickListRow(firstId))
            problems.Add("点第一个地点的名单行没有反应");
        await WaitTravelEnd();
        if (_worldMapPanel.IsOpen) problems.Add("点了传送后世界地图没关掉");
        if (_map.Id != first.EntryMapId)
            problems.Add($"传送后地图是 {_map.Id}，应为 {first.EntryMapId}");
        if (_session.Position != savedPosition || _session.Facing != savedFacing)
            problems.Add($"传送落点是 ({_session.Position.X:F0},{_session.Position.Y:F0}) {_session.Facing}，" +
                         $"应为 ({savedPosition.X:F0},{savedPosition.Y:F0}) {savedFacing}");
        if (_player.Position != new Vector2(savedPosition.X, savedPosition.Y) ||
            _player.Facing != savedFacing)
            problems.Add("主角节点没跟着落到记录的位置与朝向");

        // 7. 再点地图标记传去第二个地点：没有站位记录，应落到入口默认点。
        await OpenLocal();
        await SwitchMap();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_worldMapPanel.TryMapNodeCenter(secondId, out var secondPoint))
            await ClickAt(secondPoint);
        else problems.Add("未找到第二个地点的地图标记");
        await WaitTravelEnd();
        if (_map.Id != second.EntryMapId) problems.Add("点地图标记传送后地图不对");
        if (_session.Position != second.EntrySpawn || _session.Facing != second.EntryFacing)
            problems.Add("没有站位记录时没有落到入口默认出生点与朝向");
        if (!_session.Travel.IsVisited(firstId)) problems.Add("已去过的第一个地点记录丢了");

        // 上次走出教会的最后一步：脚点还在门外，16×16 的脚底已经压进出口 1 像素。
        _session.Moved(new Vec2(136, 329), "south");
        LoadMap(first.EntryMapId, first.EntrySpawn, first.EntryFacing);
        TravelTo(secondId);
        await WaitTravelEnd();
        for (var tick = 0; tick < 3; tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (_loadingWorld || _map.Id != second.EntryMapId || !_grid.CanStand(ControlPosition) ||
            _map.Exits.Any(exit => exit.OverlapsFoot(ControlPosition)) || _session.Facing != "south")
        {
            GD.Print($"[warpcheck] 快速传送回教会落点异常：{_map.Id} {ControlPosition}，再次切图={_loadingWorld}");
            QuitGame(1);
            return;
        }

        // 8. 空访问记录：不崩、不建节点、只显示空名单提示。
        var savedTravel = _session.Travel.CaptureState();
        _session.Travel.RestoreState(new WorldTravelState());
        await OpenLocal();
        await SwitchMap();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!_worldMapPanel.IsOpen) problems.Add("访问记录为空时世界地图打不开");
        if (_worldMapPanel.MapNodeIds.Count != 0 || _worldMapPanel.ListRowIds.Count != 0)
            problems.Add("访问记录为空时还建了地点控件");
        await ClickAt(MapCorner());
        _session.Travel.RestoreState(savedTravel);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_worldMapPanel.IsOpen) problems.Add("关闭按钮没关掉世界地图");
        if (!_session.Travel.IsVisited(firstId) || !_session.Travel.IsVisited(secondId))
            problems.Add("恢复旅行记录失败");

        // 9. 只在隔离的自检中展开全部地点，核对真实布局与命中区。
        foreach (var place in WorldTravelCatalog.Places)
            _session.Travel.EnterMap(place.EntryMapId, place.EntrySpawn, place.EntryFacing);
        await OpenLocal();
        await SwitchMap();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_worldMapPanel.MapNodeIds.Count != WorldTravelCatalog.Places.Count)
            problems.Add("完整地图少了地点");
        problems.AddRange(_worldMapPanel.CheckMapMarkers());
        var view = _worldMapPanel.GetNode<Control>("Canvas/Content/MapView");
        if (_worldMapPanel.FindChildren("Zoom*", "Button", owned: false).Count > 0)
            problems.Add("完整世界图不应显示缩放或复位按钮");
        void Send(InputEvent input)
        {
            using (input) GetViewport().PushInput(input, true);
        }
        void Touch(int index, Vector2 at, bool pressed) =>
            Send(new InputEventScreenTouch { Index = index, Position = at, Pressed = pressed });
        void Mouse(Vector2 at, bool pressed, MouseButton key = MouseButton.Left) =>
            Send(new InputEventMouseButton { ButtonIndex = key, Position = at, GlobalPosition = at, Pressed = pressed });

        if (_worldMapPanel.TryMapNodeCenter(firstId, out var start))
        {
            var bounds = view.GetGlobalRect();
            void CheckFixedMap(string gesture)
            {
                if (!_worldMapPanel.IsOpen || _map.Id != second.EntryMapId ||
                    view.GetGlobalRect() != bounds || !_worldMapPanel.TryMapNodeCenter(firstId, out var after) ||
                    start.DistanceTo(after) > 1)
                    problems.Add($"{gesture}后世界图发生缩放、移动或误触传送");
            }
            foreach (var wheel in new[] { MouseButton.WheelUp, MouseButton.WheelDown })
            {
                Mouse(start, true, wheel);
                Mouse(start, false, wheel);
                CheckFixedMap("滚动鼠标滚轮");
            }
            var moved = start + (view.GetGlobalRect().GetCenter() - start).Normalized() * 12;
            Mouse(start, true);
            Send(new InputEventMouseMotion { Position = moved, GlobalPosition = moved, ButtonMask = MouseButtonMask.Left });
            Mouse(moved, false);
            CheckFixedMap("拖动标记");
            var step = (view.GetGlobalRect().GetCenter() - start).Normalized() * 40;
            Touch(0, start, true);
            Touch(1, start + step, true);
            Send(new InputEventScreenDrag { Index = 1, Position = start + step * 2 });
            Touch(1, start + step * 2, false);
            Touch(0, start, false);
            CheckFixedMap("双指滑动");
        }
        else problems.Add("缺少用于检查世界图手势的营地标记");
        var info = _worldMapPanel.GetNode<Button>("Canvas/Content/Places/Rows/Details_imperial-capital");
        var capital = view.GetNode<Button>("MapNode_imperial-capital");
        var capitalRow = info.GetParent().GetNode<Button>("PlaceRow_imperial-capital");
        var highlight = capital.GetNode<Control>("Focus");
        capital.EmitSignal(Control.SignalName.MouseEntered);
        if (capitalRow.GetNodeOrNull<Control>("Outline") is not { Visible: true })
            problems.Add("悬停在首都图标时右侧名单未高亮");
        capital.EmitSignal(Control.SignalName.MouseExited);
        info.EmitSignal(Control.SignalName.MouseEntered);
        if (!highlight.Visible || _map.Id != second.EntryMapId || _route is not null)
            problems.Add("悬停在首都详情时应仅框出图标");
        info.EmitSignal(Control.SignalName.MouseExited);
        if (highlight.Visible) problems.Add("鼠标离开后仍显示悬停框");
        await Click(info);
        if (_worldMapPanel.GetNodeOrNull<Control>("Canvas/Content/PlaceDetails") is not { } overview ||
            !overview.FindChildren("*", "Label", owned: false).OfType<Label>().Any(l => l.Text.Contains("装备商店")) ||
            _map.Id != second.EntryMapId)
            problems.Add("查看帝国首都详情应显示装备商店且不传送");
        if (OS.GetCmdlineUserArgs().Contains("--detailshot") && OS.GetCmdlineUserArgs().Contains("--shot"))
        {
            _shotCountdown = 4;
            return;
        }
        await ClickAt(MapCorner());
        if (!_worldMapPanel.IsOpen || _worldMapPanel.HasNode("Canvas/Content/PlaceDetails"))
            problems.Add("点地图右上角应先关掉地点详情");
        foreach (var category in Enum.GetValues<LandmarkKind>())
        {
            if (_worldMapPanel.GetNodeOrNull<Button>($"Canvas/Content/Filter_{category}") is not { } filter)
            {
                problems.Add($"缺少地点分类 {category}");
                continue;
            }
            await Click(filter);
            var expected = WorldTravelCatalog.Places.Where(p => p.Kind == category).Select(p => p.Id).ToHashSet();
            if (!expected.SetEquals(_worldMapPanel.ListRowIds) ||
                _worldMapPanel.MapNodeIds.Count != WorldTravelCatalog.Places.Count ||
                _map.Id != second.EntryMapId || _route is not null)
                problems.Add($"分类 {category} 应仅筛选右栏，图标和角色位置保持不变");
        }
        if (_worldMapPanel.GetNodeOrNull<Button>("Canvas/Content/Filter_All") is { } all) await Click(all);
        if (_worldMapPanel.ListRowIds.Count != WorldTravelCatalog.Places.Count)
            problems.Add("切回全部地点后名单缺项");
        foreach (var place in WorldTravelCatalog.Places)
            if (!_worldMapPanel.TryMapNodeCenter(place.Id, out var center) ||
                TopmostControlAt(_worldMapPanel, center)?.Name.ToString() != $"MapNode_{place.Id}")
                problems.Add($"标记中心未命中 {place.Name}");
        if (OS.GetCmdlineUserArgs().Contains("--shot"))
        {
            _shotCountdown = 4;
            return;
        }
        CloseOpenMenuPage();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        // 用全访问、无上次站位的记录逐个点标记，确认实际换图后没有被移到别处。
        _session.Travel.RestoreState(new WorldTravelState
        {
            Visited = WorldTravelCatalog.Places.Select(place => place.Id).ToList(),
        });
        foreach (var place in WorldTravelCatalog.Places)
        {
            await OpenLocal();
            await SwitchMap();
            if (!_worldMapPanel.TryMapNodeCenter(place.Id, out var pin))
            {
                problems.Add($"无法点击 {place.Name}");
                CloseOpenMenuPage();
                break;
            }
            Touch(0, pin, true);
            Touch(0, pin, false);
            await WaitTravelEnd();
            if (_map.Id != place.EntryMapId || _session.Position != place.EntrySpawn ||
                _session.Facing != place.EntryFacing)
                problems.Add($"{place.Name} 传送后实际落在 {_map.Id} {_session.Position} {_session.Facing}");
        }

        // 帝都北门外的站位本身安全，但队友若排在主角上方，脚底仍可能压住北门。
        var companion = _party?.JoinStory("mercenary-portia");
        SyncAllies();
        if (companion is null || !SwitchControl(companion.Id)) problems.Add("无法切换队友检查传送落点");
        else
        {
            _session.Travel.Remember("berkel-capital", new Vec2(488, 24), "north");
            TravelTo("imperial-capital");
            await WaitTravelEnd();
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (_loadingWorld || _map.Id != "berkel-capital" || ControlledId != companion.Id ||
                _map.Exits.Any(exit => exit.OverlapsFoot(ControlPosition)))
                problems.Add("操控队友传回帝都北门时被再次传送");
        }
        _session.Travel.RestoreState(savedTravel);
        foreach (var problem in problems) GD.Print($"[warpcheck] 问题：{problem}");
        GD.Print(problems.Count == 0
            ? "[warpcheck] 通过：区域图仅定位不移动、任务指引、详情、联动高亮、世界图固定全览与 38 个地点触控传送"
            : "[warpcheck] 失败");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    private async void BeginCloseCheck()
    {
        _hold = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        ToggleBag();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var shown = _menuClose?.Visible == true;
        var bagOpen = _bagPanel?.IsOpen == true;
        GD.Print($"[closecheck] 背包打开：关闭钮可见={shown}（应为 True），背包开着={bagOpen}");

        CloseOpenMenuPage();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var hidden = _menuClose?.Visible == false;
        var bagClosed = _bagPanel?.IsOpen != true;
        GD.Print($"[closecheck] 关闭后：关闭钮隐藏={hidden}（应为 True），背包关掉={bagClosed}");

        ToggleSystem(SystemPanel.PageSystem);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var systemShown = _menuClose?.Visible == true;
        var systemRect = _menuClose is null ? default : CloseButtonRect();
        GD.Print($"[closecheck] 系统页：共用钮可见={systemShown}（应为 True），落点={systemRect}");
        var sameSpot = systemRect.Position == new Vector2(MenuCloseX, MenuCloseY);

        CloseOpenMenuPage();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var systemClosed = _systemPanel is { IsOpen: false };
        var closeHidden = _menuClose?.Visible == false;
        GD.Print($"[closecheck] 点叉后：系统页关掉={systemClosed}（应为 True），关闭钮隐藏={closeHidden}（应为 True）");

        var ok = shown && bagOpen && hidden && bagClosed && systemShown && sameSpot &&
                 systemClosed && closeHidden;
        GD.Print($"[closecheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginBackCheck()
    {
        _hold = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var problems = new List<string>();

        var quitOnBack = ProjectSettings.GetSetting("application/config/quit_on_go_back", true).AsBool();
        GD.Print($"[backcheck] quit_on_go_back={quitOnBack}（应为 False）");
        if (quitOnBack) problems.Add("quit_on_go_back 还是 true：返回键会直接结束进程");

        ToggleBag();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var bagOpen = _bagPanel?.IsOpen == true;
        _Notification((int)NotificationWMGoBackRequest);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var bagClosed = _bagPanel?.IsOpen != true;
        var noSystem = _systemPanel?.IsOpen != true;
        GD.Print($"[backcheck] 背包开着={bagOpen} → 按返回后 背包关掉={bagClosed}（True）、系统页没冒出来={noSystem}（True）");
        if (!bagOpen) problems.Add("背包没打开，用例没成立");
        if (!bagClosed) problems.Add("返回键没关掉背包");
        if (!noSystem) problems.Add("返回键越过背包直接开了系统页");

        _Notification((int)NotificationWMGoBackRequest);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var systemOpen = _systemPanel?.IsOpen == true;
        GD.Print($"[backcheck] 全关着时按返回 → 系统页打开={systemOpen}（应为 True）");
        if (!systemOpen) problems.Add("什么都没有时按返回没开系统页");

        _Notification((int)NotificationWMGoBackRequest);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var systemClosed = _systemPanel?.IsOpen != true;
        GD.Print($"[backcheck] 系统页开着时再按返回 → 关掉={systemClosed}（应为 True）");
        if (!systemClosed) problems.Add("系统页没被返回键关掉");

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[backcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[backcheck] 通过：工程设定对、逐层退、退到底开系统页");
        QuitGame(0);
    }

    private void AddBulkScrollItems()
    {
        foreach (var itemId in new[] { "standard-weapon-scroll", "life-potion-s", "healing-potion-m", "elixir", "novice-weapon-scroll" })
            _bag.Add(itemId);
    }

    /// <summary>
    /// 无头自检：一键出售弹层里逐个点品质、卖一次再切档，
    /// 防止品质按钮回调拿到循环结束后的越界档位把整个界面画空。
    /// </summary>
    private async void BeginShopBulkCheck()
    {
        if (_shopPanel is not { IsOpen: true })
        {
            GD.Print("[shopbulkcheck] 商店面板没打开");
            QuitGame(1);
            return;
        }

        _bag.Add("dagger", 2);
        _bag.Add("healing-potion-s", 3);
        _shopPanel.DebugBulk();
        for (var frame = 0; frame < 120 && _loading is { Visible: true }; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var problems = new List<string>();
        foreach (var rating in new[] { 0, 2, 3, 1 })
        {
            if (!_shopPanel.DebugChooseBulkRating(rating))
            {
                problems.Add($"品质 {rating} 按钮点不到");
                continue;
            }

            if (_shopPanel.DebugBulkRating != rating)
                problems.Add($"点品质 {rating} 后选中档位是 {_shopPanel.DebugBulkRating}");
            if (!_shopPanel.DebugBulkChoiceDrawn)
                problems.Add($"点品质 {rating} 后品质页没有画出来");
        }

        // 用真实鼠标事件验证按钮命中区、弹窗遮挡、返回和成交后的空清单。
        var panel = _shopPanel;
        T? Find<T>(string name) where T : Control => panel.FindChild(name, true, false) as T;
        async Task ClickBulk(string name)
        {
            if (Find<Button>(name) is not { Disabled: false } button)
            {
                problems.Add($"未找到可点的 {name}");
                return;
            }
            var point = button.GetGlobalRect().GetCenter();
            foreach (var pressed in new[] { true, false })
            {
                using var input = new InputEventMouseButton
                {
                    Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, Pressed = pressed,
                };
                GetViewport().PushInput(input, true);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        var potions = _bag.Count("healing-potion-s");
        var cash = _session.Money;
        await ClickBulk("BulkRating0");
        if (Find<Button>("BulkSell") is not { } behind ||
            TopmostControlAt(panel, behind.GetGlobalRect().GetCenter())?.Name != "Shade")
            problems.Add("弹窗未挡住背后的商店操作");
        var potionName = _loader.Items.Get("healing-potion-s").Name;
        bool HasPotion() => panel.FindChildren("SaleItem*", "Label", owned: false)
            .OfType<Label>().Any(label => label.Text == potionName);
        if (!HasPotion()) problems.Add("混合出售缺少恢复药水明细");
        await ClickBulk("EquipmentOnly");
        if (HasPotion() || Find<Label>("SaleItem0") is null) problems.Add("仅装备未正确过滤清单");
        await ClickBulk("BulkOpenConfirm");
        await ClickBulk("BulkBack");
        if (!panel.DebugBulkChoiceDrawn || HasPotion() || _session.Money != cash || _bag.Count("dagger") < 2)
            problems.Add("返回修改时发生交易或丢失筛选");
        await ClickBulk("BulkOpenConfirm");
        await ClickBulk("BulkConfirm");
        if (_bag.Count("healing-potion-s") != potions || _bag.Count("dagger") != 0 || _session.Money <= cash)
            problems.Add("仅装备成交结果与清单不符");
        if (Find<Label>("EmptySale") is null || Find<Button>("BulkOpenConfirm") is not { Disabled: true } ||
            Find<Label>("BulkStatus")?.Text.StartsWith("已出售") != true)
            problems.Add("售后反馈、空原因或禁用状态有误");
        if (OS.GetCmdlineUserArgs().Contains("--shot"))
        {
            _shotCountdown = 4;
            return;
        }
        await ClickBulk("EquipmentOnly");
        if (!HasPotion()) problems.Add("恢复混合出售后未显示药水");

        if (!_shopPanel.DebugChooseBulkRating(3)) problems.Add("出售后切不到珍稀档");
        if (_shopPanel.DebugBulkRating != 3)
            problems.Add($"出售后切档停在 {_shopPanel.DebugBulkRating}，应为 3");
        if (!_shopPanel.DebugBulkChoiceDrawn)
            problems.Add("出售后切档品质页没画出来（界面空白）");

        AddBulkScrollItems();
        await ClickBulk("BulkRating0");
        if (Find<ScrollContainer>("SaleItems") is { } list)
        {
            list.ScrollVertical = 10000;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (list.ScrollVertical <= 0 || Find<Label>("SaleItem5") is not { } last ||
                !list.GetGlobalRect().Encloses(last.GetGlobalRect()))
                problems.Add("清单不能滚动到第六行");
        }
        else problems.Add("缺少明细滚动区");
        await ClickBulk("BulkBack");
        if (Find<Control>("BulkSale") is not null || !panel.IsOpen) problems.Add("取消后没有回到商店");
        GD.Print($"[shopbulkcheck] 品质、清单、滚动、仅装备、返回与成交：{(problems.Count == 0 ? "通过" : "失败")}");
        foreach (var problem in problems) GD.Print($"[shopbulkcheck] 问题：{problem}");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }
}
