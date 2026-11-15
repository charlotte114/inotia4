namespace Inotia4.Domain.Content;

/// <summary>
/// 剧情姿态名。
///
/// 名字取自原版 <c>0x17</c> 命令指定的 ACTDATABASE 行号：哭号／巡视／拾取／给予……
/// 没有名字的按画面形态取。
///
/// 这份名单有两个用处：剧情的 <c>pose</c> 命令只认这些名字；
/// 人物动画的「播一次还是循环」也按它判断。
/// </summary>
public static class StoryPoses
{
    /// <summary>名单与次序。</summary>
    public static readonly string[] Names =
    [
        "stand", "fall-down", "heavy-blow", "recovery", "lie-down", "lie-side",
        "sway", "cry", "look-around", "pick-up", "give", "demon-lord-attack",
        "demon-lord-skill", "skill-2",
    ];

    /// <summary>
    /// 这个动作名是不是某个姿态的定向片段（形如 <c>cry-west</c>）。
    /// 判据是「以某个姿态名加连字符开头」，所以光有姿态名、没有朝向的不算。
    /// </summary>
    public static bool IsPose(string clipName)
    {
        foreach (var pose in Names)
            if (clipName.StartsWith(pose + "-", StringComparison.Ordinal)) return true;
        return false;
    }
}
