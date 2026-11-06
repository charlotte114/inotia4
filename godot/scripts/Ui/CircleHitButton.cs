using Godot;

namespace InotiaStory.Ui;

/// <summary>
/// 圆形命中的透明按钮：只认圆内，四角不响应。
///
/// 原版的按钮命中区是 <c>Phaser.Geom.Circle.Contains</c>（半径单独给，和贴图外框不一定相等），
/// Godot 的 Button 默认按矩形判定，四角会多出一圈可点区域。操作区那六格原版半径 40、
/// 外框却是 94×94（一半 47），差别肉眼可见：贴着圆边外侧点也会触发。
/// </summary>
public sealed partial class CircleHitButton : Button
{
    private readonly float _radius;

    public CircleHitButton(float radius) => _radius = radius;

    /// <summary>圆心取控件中心；<paramref name="point"/> 是控件本地坐标。</summary>
    public override bool _HasPoint(Vector2 point) => (point - Size / 2f).Length() <= _radius;
}
