using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 顶部目标窗的数据（原版 <c>TargetStatus</c>）：要显示的是哪只怪、叫什么、几级、多少血。
/// <paramref name="SceneLevel"/> 指它的等级是按关卡带出来的（不含内容里写死的等级）。
/// </summary>
public sealed record TargetStatus(string Id, string Name, int Level, int Health, int MaxHealth, bool SceneLevel);

/// <summary>目标名与血槽的取值规则（原版 <c>domain/status-hud.ts</c> 的同名函数）。</summary>
public static class StatusTargetRules
{
    /// <summary>
    /// 名字颜色：按关卡带出等级的一律白色；否则从高到低找第一条
    /// 「目标等级 - 主角等级 &gt;= 阈值」的颜色，找不到就用白色。
    /// 原版最低档的灰色（<c>lowestLevelColor</c>）在明暗不一的地图上读不清，这里同样回退白色。
    /// <c>null</c> 表示白色。
    /// </summary>
    public static string? NameColor(StatusHudSkin skin, int playerLevel, TargetStatus target)
    {
        if (target.SceneLevel) return null;
        foreach (var entry in skin.LevelColors)
            if (target.Level - playerLevel >= entry.MinDifference)
                return entry.Color;
        return null;
    }

    /// <summary>
    /// 名字锚点：横向取名字矩形中心、纵向取矩形顶边；文字按此点居中、顶端对齐
    /// （原版 <c>setOrigin(.5, 0)</c>）。
    /// </summary>
    public static (float X, float Y) NameAnchor(StatusHudSkin skin) =>
        (skin.Target.Name.X + skin.Target.Name.Width / 2f, skin.Target.Name.Y);
}
