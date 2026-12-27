using System;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginMenuCostCheck()
    {
        _autoSaver.Suspend();
        try
        {
            static void Click(Node parent, string name)
            {
                var button = parent.FindChild(name, true, false) as Button ?? throw new Exception($"没有按钮 {name}");
                button.EmitSignal(BaseButton.SignalName.Pressed);
            }
            static void Answer(Node parent, string dialog, int index)
            {
                var modal = parent.FindChild(dialog, true, false) as Control ?? throw new Exception($"没有确认页 {dialog}");
                var button = modal.GetChildren().OfType<Button>().ElementAt(index);
                if (!parent.GetViewport().GetVisibleRect().HasPoint(button.GetGlobalRect().GetCenter()))
                    throw new Exception($"{dialog} 按钮超出画面");
                button.EmitSignal(BaseButton.SignalName.Pressed);
            }
            if (_party is null || _hero is null || _skills is null) throw new Exception("缺少初始队伍");
            if (_partyPanel is null || _statusPanel is null || _skillPanel is null)
                throw new Exception("缺少队伍、能力或技能页面");
            _session.SpendMoney(_session.Money);
            _session.GainMoney(19999);
            ToggleParty();
            _partyPanel.DebugTab("skills");
            for (var index = 0; index < _loader.MenuPanels.SkillPositions.Length; index++)
            {
                var button = _partyPanel.FindChild($"PartySkill{index}", true, false) as Button;
                if (button is null || TopmostControlAt(_partyPanel, button.GetGlobalRect().GetCenter()) != button)
                    throw new Exception($"队伍第 {index + 1} 个技能无法直接点按");
            }
            Click(_partyPanel, $"PartySkill{_loader.MenuPanels.SkillPositions.Length - 1}");
            if (!_partyPanel.Escape()) throw new Exception("队伍末排技能说明未打开");
            _partyPanel.DebugTab("info");
            Click(_partyPanel, "RosterSlot6");
            Answer(_partyPanel, "Modal", 1);
            var ok = !_party.IsSlotOpen(6) && _session.Money == 19999;
            Answer(_partyPanel, "Modal", 0);
            _session.GainMoney(40001);
            Click(_partyPanel, "RosterSlot6");
            Answer(_partyPanel, "Modal", 1);
            ok &= _party.IsSlotOpen(6) && _session.Money == 40000;
            Click(_partyPanel, "RosterNext");
            ok &= _partyPanel.FindChild("RosterSlot17", true, false) is Button { Disabled: false };
            Click(_partyPanel, "RosterPrevious");
            ok &= _partyPanel.FindChild("RosterSlot6", true, false) is Button { Disabled: true };

            const string badge = "mercenary-emblem-ranger";
            _bag.Add(badge);
            var recruit = _party.Recruit(_bag.Entries.First(entry => entry.ItemId == badge).Id, () => 0).Member;
            _partyPanel.Render();
            Click(_partyPanel, "RosterSlot0");
            void CheckMember(string expected)
            {
                var tile = _partyPanel.FindChild("RosterSlot0", true, false);
                if (tile?.FindChild("State", true, false) is not Label state || state.Text != expected ||
                    _partyPanel.FindChild("MemberState", true, false) is not Label detail || detail.Text != expected)
                    throw new Exception($"佣兵格与详情未同步显示「{expected}」");
            }
            CheckMember("待命");
            Click(_partyPanel, "Deployment");
            CheckMember("出战");
            recruit.SetHealth(0);
            _partyPanel.Render();
            CheckMember("阵亡");
            ok &= _partyPanel.FindChild("Deployment", true, false) is Button { Disabled: true };
            recruit.SetHealth(recruit.Player.MaxHealth);
            _partyPanel.Render();
            Click(_partyPanel, "Deployment");
            CheckMember("待命");
            Click(_partyPanel, "Dismiss");
            Answer(_partyPanel, "Modal", 0);
            ok &= _party.Get(recruit.Id) is not null;
            var partner = _party.JoinStory("mercenary-portia");
            _partyPanel.Select(partner.Id);
            Texture2D? PartyIcon(int index) => _partyPanel.FindChild($"StoryMember{index}", true, false)?
                .GetChildren().OfType<TextureRect>().FirstOrDefault()?.Texture;
            var icon = PartyIcon(1);
            if (icon is null || icon == PartyIcon(0)) throw new Exception("剧情伙伴头像缺失或借用了主角头像");
            partner.SetHealth(0);
            _partyPanel.Render();
            if (icon != PartyIcon(1) || _partyPanel.FindChild("MemberState", true, false) is not Label { Text: "阵亡" })
                throw new Exception("剧情伙伴阵亡后头像或状态显示错误");
            partner.SetHealth(partner.Player.MaxHealth);
            GD.Print($"[menucostcheck] 名册翻页、开格、出战、阵亡、待命与取消放逐 {(ok ? "通过" : "失败")}");
            CloseOpenMenuPage();
            _hero.AddExperience(40000);
            _hero.Allocate("strength", 1);
            ToggleStatus();
            ok &= _statusPanel.DebugAdjust();
            Click(_statusPanel, "ResetAttributes");
            Answer(_statusPanel, "AttributeConfirm", 1);
            ok &= _session.Money == 40000 && _hero.Allocated.Strength == 1;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Click(_statusPanel, "ResetAttributes");
            Answer(_statusPanel, "AttributeConfirm", 0);
            ok &= _session.Money == 20000 && _hero.Allocated.Strength == 0;
            CloseOpenMenuPage();
            _skills.Learn(_loader.Skills.SkillsOf(_hero.ClassId)[0]);
            ToggleSkills();
            Click(_skillPanel, "Tab-settings");
            ok &= _skillPanel.FindChild("ResetSkills", true, false) is null &&
                _skillPanel.FindChild("Counterattack0", true, false) is null;
            Click(_skillPanel, "Tab-directory");
            Click(_skillPanel, "ResetSkills");
            Answer(_skillPanel, "Screen", 1);
            ok &= _session.Money == 20000 && _skills.HasLearnedSkills;
            Click(_skillPanel, "ResetSkills");
            Answer(_skillPanel, "Screen", 0);
            ok &= _session.Money == 0 && !_skills.HasLearnedSkills;
            GD.Print($"[menucostcheck] 开格、能力与技能的拒绝、取消、确认 {(ok ? "通过" : "失败")}");
            QuitGame(ok ? 0 : 1);
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            QuitGame(1);
        }
    }

    private async void BeginGuideCheck()
    {
        _autoSaver.Suspend();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        RefreshTutorial();
        if (_tutorial is not { } card)
        {
            GD.PushError("未创建引导");
            QuitGame(1);
            return;
        }
        var ok = card.Step == TutorialHint.Movement && card.MouseFilter == Control.MouseFilterEnum.Ignore;
        var size = GetViewportRect().Size;
        card.Place(new Vector2(size.X * .15f, size.Y * .8f), _actionControls.AttackCenter);
        var x = card.Position.X;
        card.Place(new Vector2(size.X * .75f, size.Y * .8f), _actionControls.AttackCenter);
        ok &= card.Position.X > x;
        card.Dismiss();
        _nearNpc = _npcs.First(npc => npc.Node.Visible && !npc.Spring && npc.ChestKind is null);
        RefreshTutorial();
        ok &= card.Step == TutorialHint.Talk;
        ok &= !_actionControls.OverlapsButton(card.GetGlobalRect());
        card.Dismiss();
        _hero?.AddExperience(12802);
        RefreshTutorial();
        ok &= card.Step == TutorialHint.LevelUp;
        ShowMenuPage(SystemPanel.PageSystem);
        RefreshTutorial();
        ok &= card.Step == TutorialHint.Menu;
        var helpButton = _systemPanel.FindChild("OpenHelp", true, false) as Button;
        helpButton?.EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var scroll = _systemPanel.FindChild("HelpScroll", true, false) as ScrollContainer;
        _systemPanel.HelpKey(Key.Pagedown);
        ok &= scroll is { ScrollVertical: > 0 };
        _systemPanel.HelpKey(Key.Home);
        ok &= scroll is { ScrollVertical: 0 };
        HandleBackRequest();
        ok &= _systemPanel.IsOpen && _systemPanel.FindChild("OpenHelp", true, false) is Button;
        _systemPanel.HelpKey(Key.F1);
        ok &= _systemPanel.FindChild("HelpScroll", true, false) is ScrollContainer;
        _systemPanel.Back();
        CloseOpenMenuPage();
        RefreshTutorial();
        ok &= !card.Visible && _session.SeenHints == TutorialHint.All;
        GD.Print($"[guidecheck] 按键位置、交谈、升级、菜单、帮助翻页和返回、去重 {(ok ? "通过" : "失败")}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginWeatherCheck()
    {
        _autoSaver.Suspend();
        StopAudio();
        var original = _displaySettings.Weather;
        try
        {
            var spawn = new Vec2(120, 312);
            _displaySettings.SetWeather(true);
            LoadMap("shadow-camp", spawn, "south");
            var layer = _mapRoot.GetNodeOrNull<Node2D>("Weather");
            var ok = layer is { Visible: true } && layer.GetChildCount() == 4 &&
                layer.GetChild<Sprite2D>(1).Position == new Vector2(176, 144) &&
                layer.GetChild<Sprite2D>(2).Position.IsEqualApprox(new Vector2(352, 240)) &&
                layer.GetChild<Sprite2D>(3).Position.IsEqualApprox(new Vector2(160, 336));
            _stage.ShowStageMap("shadow-camp", spawn, "south");
            var stage = _stage.GetNodeOrNull<Node2D>("StageMap/Weather");
            ok &= stage is { Visible: true };
            _displaySettings.SetWeather(false);
            ok &= layer is { Visible: false } && stage is { Visible: false };
            _displaySettings.SetWeather(true);
            ok &= layer is { Visible: true } && stage is { Visible: true };
            _stage.Release();
            LoadMap("kiyan-s-room-3b44ed56", new Vec2(120, 152), "south");
            ok &= _mapRoot.GetNodeOrNull<Node>("Weather") is null;
            LoadMap("cardinal-study", new Vec2(200, 200), "south");
            ok &= _mapRoot.GetChildren().OfType<Sprite2D>().Any(s => s.ZIndex == 999 && s.Texture.GetWidth() == 80);
            LoadMap("land-of-exile-4-dffe6d0c", new Vec2(120, 152), "south");
            ok &= _mapRoot.GetChildren().OfType<Sprite2D>().Count(s => s.ZIndex == -999) == 4;
            LoadMap("kiyan-s-room-3b44ed56", new Vec2(120, 152), "south");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"[weathercheck] 书房吊灯、放逐之地底层阴影、营地、演出、开关、房间清场 {(ok ? "通过" : "失败")}");
            QuitGame(ok ? 0 : 1);
        }
        finally { _displaySettings.SetWeather(original); }
    }
}
