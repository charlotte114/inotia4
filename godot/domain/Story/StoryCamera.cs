namespace InotiaStory.Domain.Story;

/// <summary>
/// 剧情镜头滚动的时长（原版 <c>story-performance.ts</c> 的 <c>cameraDuration</c>）。
///
/// 原版按「一次滚动要走几帧」算：近距离每逻辑帧挪 12 像素，超过 120 像素改按距离的十分之一，
/// 每帧 60 毫秒。所以镜头是**匀速直线滚过去**，不是缓动也不是瞬移；
/// 距离不足 0.01 视为不用滚（瞬间到位）。
/// </summary>
public static class StoryCamera
{
    /// <summary>单帧的时长（原版 Phaser 逻辑帧 60 毫秒）。</summary>
    public const int FrameMs = 60;

    /// <summary>短距离的每帧步长（像素）。</summary>
    public const double ShortStep = 12;

    /// <summary>超过这个距离改用「距离的十分之一」当步长。</summary>
    public const double LongDistance = 120;

    /// <summary>滚完这段距离要多少毫秒；0 表示原地不动、直接落位。</summary>
    public static int DurationMs(double distance)
    {
        if (distance < 0.01) return 0;

        var step = distance > LongDistance ? Math.Floor(distance / 10) : ShortStep;
        return (int)(Math.Ceiling(distance / step) * FrameMs);
    }
}
