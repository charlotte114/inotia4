using System.Globalization;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 人物菜单里那一列战斗数值，次序照搬原版：物攻／魔攻／暴击率／命中率／暴击伤害／
/// 防御／物理抵抗率／魔法抵抗率／回避率／武器格挡／盾牌格挡。
/// 千分比一律写成一位小数（<c>230</c> → <c>23.0%</c>），整数直接写数字。
/// 对应 <c>src/ui/character-values.ts</c>。
/// </summary>
public static class CharacterValues
{
    /// <summary>面板上的十一个值，顺序与人物菜单一致。</summary>
    public static string[] CombatValues(CharacterPanel panel) =>
    [
        Percentage(panel.PhysicalAttack, false),
        Percentage(panel.MagicAttack, false),
        Percentage(panel.CriticalRate),
        Percentage(panel.HitRate),
        Percentage(panel.CriticalDamage),
        Percentage(panel.Defense, false),
        Percentage(panel.PhysicalResistance),
        Percentage(panel.MagicResistance),
        Percentage(panel.EvasionRate),
        Percentage(panel.WeaponBlock),
        Percentage(panel.ShieldBlock),
    ];

    /// <summary>千分比转成一位小数的百分比，与原版 <c>(value / 10).toFixed(1)</c> 同口径。</summary>
    public static string Percentage(int thousandths) =>
        (thousandths / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string Percentage(int value, bool percent) =>
        percent ? Percentage(value) : value.ToString(CultureInfo.InvariantCulture);
}
