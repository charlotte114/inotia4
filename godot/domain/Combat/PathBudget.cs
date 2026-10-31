namespace InotiaStory.Domain.Combat;

/// <summary>
/// 每渲染帧共享的寻路扩展预算（对应 <c>src/domain/path-budget.ts</c>，整文件）。
///
/// 一次 A* 扩展要查地形和人物占位；几十个敌人各自同步跑完会叠成尖峰。
/// 所有 AI 从这里领预算，领完就等下一渲染帧，成本跟「这一帧能算多少」走，
/// 而不是跟「这一帧有多少个 AI 想算路」走。
/// </summary>
public sealed class PathBudget
{
    private int _remaining;

    public PathBudget(int perFrame)
    {
        PerFrame = perFrame;
        _remaining = perFrame;
    }

    public int PerFrame { get; }

    /// <summary>这一帧还剩多少扩展额度。</summary>
    public int Left => _remaining;

    public void Reset() => _remaining = PerFrame;

    /// <summary>领取最多 <paramref name="limit"/> 个扩展；返回 0 表示这一帧不再开始／推进搜索。</summary>
    public int Take(int limit)
    {
        var granted = System.Math.Max(0, System.Math.Min(limit, _remaining));
        _remaining -= granted;
        return granted;
    }
}
