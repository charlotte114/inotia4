using System;

namespace InotiaStory.Domain.Ui;

/// <summary>槽的取值规则（原版 <c>domain/status-hud.ts</c>）。</summary>
public static class GaugeRules
{
    /// <summary>
    /// 按当前值算填充宽度（原版 <c>gaugeFillWidth</c>）：上限非正时整条为空，
    /// 其余情况把值夹到 <c>[0, max]</c> 再按比例缩放并向下取整。
    ///
    /// 取整不是凑数：状态条的填充段与收尾段是两张贴图首尾相接，
    /// 宽度落在小数上时两段交界会被光栅化到相邻两像素，露出一条缝。
    /// </summary>
    public static float Width(int value, int max, float width)
    {
        if (max <= 0) return 0f;
        var ratio = (float)value / max;
        return MathF.Floor(width * Math.Clamp(ratio, 0f, 1f));
    }
}
