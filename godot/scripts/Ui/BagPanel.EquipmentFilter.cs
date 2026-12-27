using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain.Character;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public partial class BagPanel
{
    private EquipmentFilter? _equipmentFilter;
    private EquipmentFilter? _filterDraft;

    private static List<InventorySlot<ItemInstance>> FilteredGear(BagPanelContext context, EquipmentFilter filter) =>
        filter.Select(context.Bag, context.Stats, context.Owner, context.ClassId, context.Level);

    private void DrawFilterButton(BagPanelContext context, BagLayout layout)
    {
        var active = _equipmentFilter is not null;
        var button = FooterButton(context, layout.Filter, "bag-filter", () =>
        {
            _swipe = null;
            CancelDrag();
            DrawFilterDialog(context, _equipmentFilter ?? new EquipmentFilter());
        });
        button.Name = "GearFilter";
        if (active) button.Modulate = new Color(1.5f, 1.2f, .55f);
        button.TooltipText = active ? "已启用装备筛选，点击修改或清除" : "按部位、品质、能否穿戴和收藏状态筛选装备";
    }

    private void ApplyFilter(EquipmentFilter? filter)
    {
        _equipmentFilter = filter;
        _filterDraft = null;
        _filter = InventoryViewKind.All;
        _itemResult = null;
        _selectedItem = null;
        _compareSlot = null;
        _page = 0;
        _gridScroll = 0;
        Render();
    }

    private void DrawFilterDialog(BagPanelContext context, EquipmentFilter draft)
    {
        ReleaseModal();
        _filterDraft = draft;
        const float width = 640f, height = 490f;
        var modal = NewModal(width, height);
        modal.Size = new Vector2(width, height);
        modal.AddChild(new ColorRect
        {
            Position = -modal.Position,
            Size = new Vector2(DesignWidth, DesignHeight),
            Color = new Color(0, 0, 0, .55f),
            MouseFilter = MouseFilterEnum.Stop,
        });
        PanelGfx.PopupPanel(context.Texture, context.Asset, width, height, modal);
        Text("装备筛选", 35f, 27f, 26, GameTheme.PrimaryText, modal);
        var count = FilteredGear(context, draft).Count;
        PanelGfx.CenteredAt($"匹配 {count} 件", 507f, 45f, 186f, 21, White, modal);

        void Choice(string name, string caption, float x, float y, float w, bool selected, Action click)
        {
            var button = Hit(x, y, w, 49f, click, modal);
            button.Name = name;
            PanelGfx.MenuButton(context.Texture, button, selected);
            PanelGfx.MenuCaption(caption, w / 2f, 24.5f, w - 8f, 21, selected ? White : GameTheme.SecondaryText, button);
            if (selected) Fill(12f, 43f, w - 24f, 3f, new Color("#ffda78"), button);
        }

        Text("部位", 35f, 74f, 21, GameTheme.PrimaryText, modal);
        Text("再次点击已选部位可取消", 115f, 76f, 18, White, modal);
        for (var index = 0; index < BagLayouts.EquipmentSlotOrder.Length; index++)
        {
            var slot = BagLayouts.EquipmentSlotOrder[index];
            var selected = draft.Slot == slot;
            Choice($"Slot-{slot}", context.Panels.SlotName(slot), 35f + index % 5 * 115f,
                106f + index / 5 * 54f, 110f, selected,
                () => DrawFilterDialog(context, draft with { Slot = selected ? null : slot }));
        }

        Text("最低品质", 35f, 219f, 21, GameTheme.PrimaryText, modal);
        for (var rating = 0; rating <= ItemRating.MaxRating; rating++)
        {
            var value = rating;
            Choice($"Quality{value}", value == 0 ? "不限" : ItemRating.LabelOf(value),
                35f + value * 144f, 250f, 138f, draft.MinimumRating == value,
                () => DrawFilterDialog(context, draft with { MinimumRating = value }));
        }
        Choice("Wearable", "当前队员可穿戴", 35f, 312f, 282f, draft.WearableOnly,
            () => DrawFilterDialog(context, draft with { WearableOnly = !draft.WearableOnly }));
        Choice("Favorites", "★ 只看收藏", 323f, 312f, 282f, draft.FavoritesOnly,
            () => DrawFilterDialog(context, draft with { FavoritesOnly = !draft.FavoritesOnly }));
        PanelGfx.CenteredAt("收藏的装备已锁定，无法出售或丢弃", width / 2f, 383f, width - 70f, 19, GameTheme.PrimaryText, modal);
        Choice("Reset", "清除筛选", 35f, 408f, 180f, false, () => ApplyFilter(null));
        Choice("Cancel", "取消", 230f, 408f, 180f, false, () => Escape());
        Choice("Apply", "查看装备", 425f, 408f, 180f, false, () => ApplyFilter(draft));
    }
}
