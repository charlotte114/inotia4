namespace InotiaStory.Domain.World;

/// <summary>
/// 二维向量。领域层不引用引擎，所以这里自带一个最小实现，
/// 引擎层在边界处转换成 Godot 的 Vector2。
/// </summary>
public readonly record struct Vec2(float X, float Y)
{
    public static Vec2 Zero => new(0f, 0f);

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);

    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);

    public static Vec2 operator *(Vec2 a, float scale) => new(a.X * scale, a.Y * scale);

    public float Length => MathF.Sqrt(X * X + Y * Y);
}

/// <summary>
/// 轴对齐矩形，语义与内容文件里的 <c>{x, y, width, height}</c> 一致：左上角加宽高。
/// </summary>
public readonly record struct Rect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;

    /// <summary>以点为中心、边长为半径两倍的方形，用来表达「脚底占多大一块」。</summary>
    public static Rect AroundPoint(float x, float y, float radius) =>
        new(x - radius, y - radius, radius * 2f, radius * 2f);
}
