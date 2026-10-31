using InotiaStory.Domain.Character;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 物品名的颜色。对应 <c>src/ui/item-name-color.ts</c>：
/// 原版像素颜色按低字节 R、G、B 存储，稀有度 0（未标注）用控件基础色；
/// 混沌装备压过稀有度——混沌蓝、史诗混沌橙。
/// </summary>
public static class ItemNameColor
{
    private static readonly string[] RarityColors = ["#4eff00", "#00b4ff", "#ffe600", "#9c00ff"];

    /// <summary>返回颜色字符串；<c>null</c> 表示用控件基础色。</summary>
    public static string? Of(int? rarity, string? chaosTier = null)
    {
        if (chaosTier == EquipmentChaos.ChaosTier) return "#0000ff";
        if (chaosTier == EquipmentChaos.EpicChaosTier) return "#ff6c00";
        return rarity is null or < 1 or > 4 ? null : RarityColors[rarity.Value - 1];
    }
}
