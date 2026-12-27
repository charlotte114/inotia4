using System;
using System.Collections.Generic;
using System.Linq;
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
            void Click(string name, string root = "Overlay")
            {
                var button = panel.GetNodeOrNull<Button>($"Canvas/{root}/{name}");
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
            Click("BagLock");
            Check(_bag.IsLocked(sword.Id), "收藏未锁定当前装备");
            Check(overlay.GetNodeOrNull<Button>("BagDiscard") is null, "收藏装备仍能丢弃");
            var count = panel.DebugSlotCount;
            Click("GearFilter", "Content");
            Click("Favorites", "Modal");
            Click("Slot-main-hand", "Modal");
            Click("Wearable", "Modal");
            Click("Apply", "Modal");
            Check(panel.DebugSlotCount == 1 && panel.DebugPage == 0, "收藏筛选或页码错误");
            var activeTint = panel.GetNode<Button>("Canvas/Content/GearFilter").Modulate;
            Check(panel.SelectById(sword.Id), "筛选后无法选中装备");
            Click("Compare-main-hand");
            Click("BagEquipmain-hand");
            Check(_bag.EquipmentFor()["main-hand"] == sword.Id && _bag.IsLocked(sword.Id), "换装丢失收藏");
            Check(panel.DebugSlotCount == 0, "穿戴中的装备仍列在背包");
            Check(panel.SelectById(sword.Id, "right"), "已穿戴的装备无法选中");
            Click("BagUnequipmain-hand");
            Check(panel.DebugSlotCount == 1 && _bag.IsLocked(sword.Id), "卸下后筛选未恢复");
            panel.SelectById(sword.Id);
            Click("BagUnlock");
            Check(panel.DebugSlotCount == 0 && !_bag.IsLocked(sword.Id), "取消收藏后没有移出结果");
            Click("GearFilter", "Content");
            Click("Cancel", "Modal");
            Check(panel.DebugSlotCount == 0, "取消筛选弹窗不应重置条件");
            Click("GearFilter", "Content");
            Click("Reset", "Modal");
            Check(panel.DebugSlotCount == count + 1, "清除条件后没有恢复全部物品");
            var filter = panel.GetNode<Button>("Canvas/Content/GearFilter");
            var organize = panel.GetNode<Button>("Canvas/Content/BagOrganize");
            Check(activeTint != filter.Modulate, "筛选启用和清除后图标没有区别");
            foreach (var action in new[] { filter, organize })
            {
                Check(action.Text.Length == 0 && action.GetChildCount() == 1 &&
                      action.GetChild(0) is TextureRect { Texture: not null, Visible: true },
                    $"{action.Name} 应只显示一个图标");
                var rect = action.GetGlobalRect();
                Check(TopmostControlAt(panel, rect.GetCenter()) == action, $"按钮被遮挡 {action.Name}");
                foreach (var arrow in new[] { "PreviousPage", "NextPage" })
                    Check(!rect.Intersects(panel.GetNode<Button>($"Canvas/Content/{arrow}").GetGlobalRect()),
                        $"{action.Name} 与翻页键重叠");
            }
            Click("BagOrganize", "Content");
            Check(_bag.Get(sword.Id) is not null, "整理后装备丢失");
            GD.Print("[gearcheck] 装备对比、筛选、收藏、穿脱及整理通过");
            QuitGame(0);
        }
        catch (Exception error)
        {
            GD.Print($"[gearcheck] {error}");
            QuitGame(1);
        }
    }
}
