using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>用真实面板按钮检查背包装备操作。使用默认黑暗骑士开局。</summary>
    private async void BeginGearCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        try
        {
            static void Check(bool condition, string failure)
            {
                if (!condition) throw new InvalidOperationException(failure);
            }

            var worn = _bag.EquipmentFor().GetValueOrDefault("main-hand");
            if (worn is null) throw new InvalidOperationException("缺少起始主手武器");
            _bag.Add("basic-longsword");
            var sword = _bag.Entries.Last(item => item.ItemId == "basic-longsword");
            ToggleBag();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var panel = _bagPanel ?? throw new InvalidOperationException("背包未打开");
            Check(panel.SelectById(sword.Id), "候选装备无法选中");
            var overlay = panel.GetNode<Control>("Canvas/Overlay");
            void Click(string name)
            {
                var button = overlay.GetNodeOrNull<Button>(name);
                if (button is null || button.Disabled) throw new InvalidOperationException($"无法点击 {name}");
                button.EmitSignal(BaseButton.SignalName.Pressed);
            }
            string Body() => overlay.GetChildren().OfType<RichTextLabel>().Single().GetParsedText();

            Click("Compare-main-hand");
            var text = Body();
            Check(text.Contains("将卸下") && text.Contains("物理攻击") && text.Contains("→"), "没有显示替换前后数值");
            Check(_bag.EquipmentFor()["main-hand"] == worn, "预览改动了穿戴状态");
            Click("GearDetails");
            Check(Body().Contains("等级") && !Body().Contains("将卸下"), "详情页无法切回");
            GD.Print("[gearcheck] 装备对比、切回详情及只读预览通过");
            QuitGame(0);
        }
        catch (Exception error)
        {
            GD.Print($"[gearcheck] {error}");
            QuitGame(1);
        }
    }
}
