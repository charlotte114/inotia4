using System;

namespace Inotia4.Domain.Ui;

/// <summary>槽的取值规则：值、上限与像素宽度怎么换成一根状态条的填充量。</summary>
public static class GaugeRules
{
    /// <summary>
    /// 按当前值算填充宽度：上限非正时整条为空，其余情况把值夹到
    /// <c>[0, max]</c> 再按比例缩放并向下取整。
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
