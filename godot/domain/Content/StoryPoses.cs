namespace InotiaStory.Domain.Content;

/// <summary>
/// 剧情姿态名（原版 <c>STORY_POSE_NAMES</c>，见 <c>src/domain/content.ts</c>）。
///
/// 名字取自原版 <c>0x17</c> 命令指定的 ACTDATABASE 行号：哭号／巡视／拾取／给予……
/// 没有名字的按画面形态取。
///
/// 这份名单有两个用处：剧情的 <c>pose</c> 命令只认这些名字；
/// 人物动画的「播一次还是循环」也按它判断（原版 <c>setCharacterClip</c> 的 <c>single</c>）。
/// </summary>
public static class StoryPoses
{
    /// <summary>原版名单，顺序照抄。</summary>
    public static readonly string[] Names =
    [
        "stand", "fall-down", "heavy-blow", "recovery", "lie-down", "lie-side",
        "sway", "cry", "look-around", "pick-up", "give", "demon-lord-attack",
        "demon-lord-skill", "skill-2",
    ];

    /// <summary>
    /// 这个动作名是不是某个姿态的定向片段（形如 <c>cry-west</c>）。
    /// 原版按前缀判断：<c>name.startsWith(`${pose}-`)</c>。
    /// </summary>
    public static bool IsPose(string clipName)
    {
        foreach (var pose in Names)
            if (clipName.StartsWith(pose + "-", StringComparison.Ordinal)) return true;
        return false;
    }
}
