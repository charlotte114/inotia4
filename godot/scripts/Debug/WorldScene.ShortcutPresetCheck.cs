using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain.Character;
using Inotia4.Domain.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private async void BeginShortcutPresetCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var directory = Directory.CreateTempSubdirectory("inotia-presets-");
        try
        {
            static void Check(bool condition, string reason)
            {
                if (!condition) throw new InvalidOperationException(reason);
            }
            var panel = _skillPanel ?? throw new InvalidOperationException("没有技能界面");
            var skills = _skills ?? throw new InvalidOperationException("没有技能进度");
            var party = _party ?? throw new InvalidOperationException("没有队伍");
            var member = party.JoinStory("mercenary-portia");
            SyncAllies();
            EnsurePlayerCombat();
            var storage = new FileSaveStorage(directory.FullName);
            panel.Presets = new ShortcutPresets(storage);
            var bar = skills.Bar();
            var skill = bar.Row().First(entry => entry?.Kind == ShortcutEntry.SkillKind)
                ?? throw new InvalidOperationException("没有起始技能");
            bar.Assign(1, 4, skill);
            var saved = bar.Row();
            ToggleSkills();
            var content = panel.GetNode<Control>("Canvas/Content");
            var screen = panel.GetNode<Control>("Canvas/Screen");
            void Press(Button button)
            {
                var point = button.GetGlobalRect().GetCenter();
                Check(!button.Disabled && TopmostControlAt(panel, point) == button, $"按钮不可点击 {button.Name}");
                button.EmitSignal(BaseButton.SignalName.Pressed);
            }
            // 在不同帧操作，让 Godot 回收已排队移除的旧控件，按实际输入顺序检查新控件。
            async Task Click(string name)
            {
                Press(content.GetNode<Button>(name == "Tab-settings" ? name : $"Presets/{name}"));
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            async Task Confirm(bool accept)
            {
                var buttons = screen.GetChildren().OfType<Button>().OrderBy(button => button.Position.X).ToArray();
                Check(buttons.Length == 2, "缺少确认框");
                Press(buttons[accept ? 0 : 1]);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            await Click("Tab-settings");
            Check(content.GetNode<Control>("Presets").GetChildren().Count(child => child.Name.ToString().StartsWith("PresetCell")) == 12,
                "两页预览缺格");
            await Click("SavePreset");
            panel.Presets = new ShortcutPresets(storage);
            bar.Assign(0, 1, skill);
            var changed = bar.Row();
            await Click("Preset1");
            await Click("SavePreset");
            await Click("Preset0");
            await Click("SavePreset");
            await Confirm(false);
            await Click("ApplyPreset");
            Check(changed.SequenceEqual(bar.Row()), "未确认就覆盖了当前栏");
            await Confirm(false);
            Check(changed.SequenceEqual(bar.Row()), "取消应用未保留当前栏");
            skills.SetShortcutPage(_classId, 1);
            CooldownsFor(PlayerCombatId).Start(skill.Id, 120);
            RefreshShortcutPage();
            await Click("ApplyPreset");
            await Confirm(true);
            RefreshShortcutPage();
            Check(saved.SequenceEqual(bar.Row()), "未恢复原方案");
            Check(_actionControls.Slots[4].Entry == skill && _actionControls.DebugSlot(4) is { Disabled: true, FanActive: true },
                "切换后技能位或冷却错误");
            await Click("Preset1");
            await Click("ApplyPreset");
            await Confirm(true);
            Check(changed.SequenceEqual(bar.Row()), "第二套布局未生效");
            await Click("Preset0");
            await Click("SavePreset");
            await Confirm(true);
            panel.Presets = new ShortcutPresets(storage);
            var target = new ShortcutPresetTarget(PlayerCombatId, _classId, _bag, skills, _loader.Skills);
            Check(panel.Presets.Preview(target, 0)?.Saved.SequenceEqual(changed) == true, "覆盖后没有写回本机");
            OpenSkillPanel(member.Id);
            Check(content.GetNode<Button>("Presets/ApplyPreset").Disabled, "伙伴看到了主角方案");
            await Click("SavePreset");
            Check(bar.Row().SequenceEqual(changed), "保存伙伴方案改动了主角");
            CloseOpenMenuPage();
            GD.Print("[presetcheck] 预览、保存、覆盖确认、切换、冷却与队员隔离通过");
            QuitGame(0);
        }
        catch (Exception error)
        {
            GD.Print($"[presetcheck] {error}");
            QuitGame(1);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
