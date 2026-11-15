using System;
using Godot;

namespace Inotia4.Ui;

/// <summary>
/// 快捷位的冷却扇形：剩余时间画成一块深色扇形，随时间顺时针收掉，剩 0 时整块消失。
///
/// 半径跟图标走（技能 75／物品 64 的一半，由调用方给），所以技能格与物品格的扇形
/// 不会一样大。几何：起始角从 12 点方向（-π/2）随进度顺时针转过整圈，收尾角固定
/// 在 1.5π 也是 12 点方向，所以扇形一直贴住 12 点、从另一侧往里收。
///
/// 绘制坐标以控件原点为中心：父节点（槽位根）的原点本身就是圆心，所以这里直接绕 (0,0) 画。
/// </summary>
public sealed partial class CooldownFan : Control
{
    /// <summary>扇形底色：纯黑、不透明度 55%。</summary>
    private static readonly Color Fill = new(0f, 0f, 0f, 0.55f);

    /// <summary>前沿线与圆环的暖白色（0xffe6a3）。</summary>
    private static readonly Color Edge = new(0xff / 255f, 0xe6 / 255f, 0xa3 / 255f);

    private const int ArcSegments = 48;

    private bool _active;
    private float _progress;
    private float _radius;

    public CooldownFan()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        // 画在图标之上、数量角标之下（角标要压着扇形，否则冷却时看不清数量）。
        ZIndex = 1;
    }

    /// <summary>
    /// 摆一次扇形状态。传 <c>null</c> 或时长非正即「不在冷却」。
    /// 值没变就不重画——进度与半径的变动都在半个像素以内时跳过，每帧调用不心疼。
    /// </summary>
    public void Set(float? progress, float radius)
    {
        var active = progress is not null;
        var value = active ? Math.Clamp(progress!.Value, 0f, 1f) : 0f;
        if (active == _active && Math.Abs(value - _progress) < 0.001f && Math.Abs(radius - _radius) < 0.01f)
            return;

        _active = active;
        _progress = value;
        _radius = radius;
        QueueRedraw();
    }

    /// <summary>清除冷却（等价于 <see cref="Set"/> 传 null）。</summary>
    public void Clear() => Set(null, _radius);

    /// <summary>扇形是否正在走；自检用来核对「冷却结束就收起」。</summary>
    public bool Active => _active;

    /// <summary>当前进度（已过去多少）；自检用来核对起点与推进方向。</summary>
    public float Progress => _progress;

    public override void _Draw()
    {
        if (!_active || _radius <= 0f) return;

        var start = -Mathf.Pi / 2f + _progress * Mathf.Pi * 2f;
        const float end = Mathf.Pi * 1.5f;

        // 剩余比例还满（进度 0）时是整圆；有一点点进度就退化成扇形。
        if (_progress <= 0f)
        {
            DrawCircle(Vector2.Zero, _radius, Fill);
        }
        else if (start < end)
        {
            var points = new Vector2[ArcSegments + 2];
            points[0] = Vector2.Zero;
            for (var index = 0; index <= ArcSegments; index += 1)
            {
                var angle = Mathf.Lerp(start, end, index / (float)ArcSegments);
                points[index + 1] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * _radius;
            }

            DrawColoredPolygon(points, Fill);
        }

        // 亮色前沿：只在「正在走」的时候画（进度 0 与 1 两端都省掉）。
        if (_progress > 0f && _progress < 1f)
        {
            DrawLine(Vector2.Zero, new Vector2(Mathf.Cos(start), Mathf.Sin(start)) * _radius,
                new Color(Edge, 0.9f), 2f, true);
        }

        // 细圆环：让移动端的小图标也能看出还剩多少。
        DrawArc(Vector2.Zero, _radius - 1f, 0f, Mathf.Pi * 2f, ArcSegments,
            new Color(Edge, 0.45f), 1f, true);
    }
}
