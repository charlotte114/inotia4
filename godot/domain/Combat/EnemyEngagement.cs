using System;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 察觉范围（对应 <c>src/domain/enemy-engagement.ts</c>，整文件）。
///
/// 发现使用脚点距离，仇恨衰减使用矩形距离；全图范围同时覆盖两种口径。
/// 单位是「单位」，1 单位 = 8 像素。
/// </summary>
public static class EnemyEngagement
{
    public static int AwarenessRangeUnits(EnemyBehavior behavior, Rect? bounds, int sightBonusUnits = 0)
    {
        var ordinary = Math.Max(0, behavior.AwarenessRangeUnits) + sightBonusUnits;
        if (behavior.Engagement != "map-wide") return ordinary;

        if (bounds is null) throw new InvalidOperationException("全图参战的敌人缺少地图边界");

        var area = (int)Math.Ceiling((bounds.Value.Width + bounds.Value.Height) / 8.0) + 2;
        return Math.Max(ordinary, area);
    }
}
