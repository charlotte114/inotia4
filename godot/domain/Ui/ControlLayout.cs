namespace InotiaStory.Domain.Ui;

/// <summary>
/// 操作区的默认键位。对应 <c>src/ui/control-layout.ts</c> 的 <c>SHORTCUT_OFFSETS</c>／
/// <c>SWAP_OFFSET</c>／<c>PENDING_OFFSET</c> 与 <c>resolveControlLayout</c>。
///
/// 原版把键位中心点存成安全区里的 0–1 坐标，玩家可以拖着改；改过的位置存在
/// <c>localStorage</c> 里。这里只搬「默认布局」这一半——Godot 侧还没有操作区 HUD，
/// 也就没有拖动改键位那一层，所以永远按默认值算。等操作区搬过来再接覆盖项。
/// </summary>
public static class ControlLayouts
{
    /// <summary>六个快捷位的中心相对普攻按钮的偏移（按操作区缩放）。</summary>
    public static readonly (float X, float Y)[] ShortcutOffsets =
    [
        (-342f, 33f), (-242f, 33f), (-142f, 33f),
        (-129f, -57f), (-61f, -120f), (33f, -123f),
    ];

    public static readonly (float X, float Y) SwapOffset = (42f, -210f);

    /// <summary>登记屏里「待登记对象」相对普攻按钮中心的偏移。</summary>
    public static readonly (float X, float Y) PendingOffset = (-382f, -183f);

    /// <summary>普攻按钮的命中尺寸（缩放前）。</summary>
    public const float AttackWidth = 159f;

    public const float AttackHeight = 160f;

    /// <summary>操作区缩放：按 960×640 的安全区等比铺开。</summary>
    public static float ActionScale(float width, float height) =>
        Math.Min(width / 960f, height / 640f);

    /// <summary>普攻按钮中心：右下角内缩 104×80（按操作区缩放）。</summary>
    public static (float X, float Y) AttackPoint(float width, float height)
    {
        var scale = ActionScale(width, height);
        return (width - 104f * scale, height - 80f * scale);
    }

    public static (float X, float Y) ShortcutPoint(float width, float height, int slot)
    {
        var scale = ActionScale(width, height);
        var attack = AttackPoint(width, height);
        var offset = ShortcutOffsets[Math.Clamp(slot, 0, ShortcutOffsets.Length - 1)];
        return (attack.X + offset.X * scale, attack.Y + offset.Y * scale);
    }

    public static (float X, float Y) SwapPoint(float width, float height)
    {
        var scale = ActionScale(width, height);
        var attack = AttackPoint(width, height);
        return (attack.X + SwapOffset.X * scale, attack.Y + SwapOffset.Y * scale);
    }

    /// <summary>待登记对象的中心：普攻中心除以缩放后加偏移（原版 <c>controlPlacement</c> 的 anchor）。</summary>
    public static (float X, float Y) PendingPoint(float width, float height)
    {
        var scale = ActionScale(width, height);
        var attack = AttackPoint(width, height);
        return (attack.X / scale + PendingOffset.X, attack.Y / scale + PendingOffset.Y);
    }
}
