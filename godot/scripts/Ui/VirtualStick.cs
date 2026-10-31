using System;
using Godot;

namespace InotiaStory.Ui;

/// <summary>
/// 屏幕左下角的虚拟摇杆。手指落在底盘附近才开始拖，避免误触。
/// 输入归一化交给领域层的 <c>MovementSolver.NormalizeAxis</c>，
/// 这里只负责把手指位置换算成一个长度不超过 1 的方向。
/// </summary>
public partial class VirtualStick : Control
{
    private const float BaseRadius = 72f;
    private const float KnobRadius = 34f;
    private const float GrabRadius = 150f;
    private const float DeadZone = 14f;

    private Vector2 _base = Vector2.Zero;
    private Vector2 _knob = Vector2.Zero;
    private int _touchIndex = -1;

    /// <summary>长度 0..1 的方向；没按住时是零向量。</summary>
    public Vector2 Direction { get; private set; } = Vector2.Zero;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _base = new Vector2(140f, GetViewportRect().Size.Y - 140f);
        _knob = _base;
    }

    public override void _Input(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventScreenTouch touch when touch.Pressed:
                if ((touch.Position - _base).Length() <= GrabRadius)
                {
                    _touchIndex = touch.Index;
                    _knob = touch.Position;
                    UpdateDirection();
                }

                break;

            case InputEventScreenTouch touch when !touch.Pressed && touch.Index == _touchIndex:
                Release();
                break;

            case InputEventScreenDrag drag when drag.Index == _touchIndex:
                _knob = drag.Position;
                UpdateDirection();
                break;
        }
    }

    private void UpdateDirection()
    {
        var offset = _knob - _base;
        if (offset.Length() > BaseRadius) offset = offset.Normalized() * BaseRadius;
        _knob = _base + offset;

        Direction = offset.Length() < DeadZone ? Vector2.Zero : offset / BaseRadius;
        QueueRedraw();
    }

    private void Release()
    {
        _touchIndex = -1;
        Direction = Vector2.Zero;
        _knob = _base;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawCircle(_base, BaseRadius, new Color(0f, 0f, 0f, 0.18f));
        DrawArc(_base, BaseRadius, 0f, Mathf.Tau, 48, new Color(1f, 1f, 1f, 0.35f), 2f);
        DrawCircle(_knob, KnobRadius, new Color(1f, 1f, 1f, 0.28f));
    }
}
