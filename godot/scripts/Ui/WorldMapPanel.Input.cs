using System.Collections.Generic;
using Godot;

namespace Inotia4.Ui;

public partial class WorldMapPanel
{
    private static readonly Vector2 MapExtent = new(MapWidth, MapHeight);
    private const float DragThreshold = 6f;
    private const int MousePointer = -1;
    private Control? _mapView;
    private readonly HashSet<int> _pointers = [];
    private Vector2 _pressPoint;
    private string? _pressedPlace;
    private bool _dragged;

    private Control CreateMapView()
    {
        _mapView = new Control
        {
            Name = "MapView", Position = new Vector2(MapX, MapY), Size = MapExtent,
            ClipContents = true, MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false,
        };
        _content.AddChild(_mapView);
        return _mapView;
    }

    private void ClearMapView()
    {
        CancelGesture();
        _mapView = null;
    }

    private void CancelGesture()
    {
        _pointers.Clear();
        _pressedPlace = null;
        _dragged = false;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut)
            CancelGesture();
    }

    private string? PlaceAt(Vector2 point)
    {
        foreach (var (id, button) in _mapButtons)
            if (!button.Disabled && point.DistanceTo(button.GetRect().GetCenter()) <= MapHitSize / 2)
                return id;
        return null;
    }

    // 在按钮处理按下事件前接管地图内的手势，只有未拖动且在同一个标记松手才传送。
    public override void _Input(InputEvent input)
    {
        if (!IsOpen || _local || _mapView is null || _content.HasNode("PlaceDetails")) return;
        if (input is not (InputEventMouse or InputEventScreenTouch or InputEventScreenDrag)) return;
        var point = _mapView.GetGlobalTransformWithCanvas().AffineInverse() * (input switch
        {
            InputEventMouse mouse => mouse.Position,
            InputEventScreenTouch touch => touch.Position,
            InputEventScreenDrag drag => drag.Position,
            _ => Vector2.Zero,
        });
        var inside = new Rect2(Vector2.Zero, MapExtent).HasPoint(point);
        // 触屏会额外生成鼠标事件，不能让第二次按下落到地图按钮上。
        if (input is InputEventMouse && (input.Device == -1 || _pointers.Count > 0 && !_pointers.Contains(MousePointer)))
        {
            if (inside || _pointers.Count > 0) GetViewport().SetInputAsHandled();
            return;
        }
        switch (input)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } click:
                PointerButton(MousePointer, point, inside, click.Pressed, click.Canceled);
                break;
            case InputEventMouseMotion:
                MovePointer(MousePointer, point);
                break;
            case InputEventScreenTouch touch:
                PointerButton(touch.Index, point, inside, touch.Pressed, touch.Canceled);
                break;
            case InputEventScreenDrag drag:
                MovePointer(drag.Index, point);
                break;
        }
    }

    private void PointerButton(int id, Vector2 point, bool inside, bool pressed, bool canceled)
    {
        if (pressed && !canceled)
        {
            if (!inside && _pointers.Count == 0) return;
            GetViewport().SetInputAsHandled();
            if (_pointers.Count == 0)
            {
                _pressPoint = point;
                _pressedPlace = PlaceAt(point);
                _dragged = false;
            }
            else _dragged = true;
            _pointers.Add(id);
            return;
        }
        if (!_pointers.Remove(id)) return;
        GetViewport().SetInputAsHandled();
        if (_pointers.Count != 0) return;
        var destination = _pressedPlace;
        var tap = !canceled && !_dragged && inside && point.DistanceTo(_pressPoint) < DragThreshold;
        CancelGesture();
        if (tap && destination is not null && PlaceAt(point) == destination) ClickMapNode(destination);
    }

    private void MovePointer(int id, Vector2 point)
    {
        if (!_pointers.Contains(id)) return;
        GetViewport().SetInputAsHandled();
        if (point.DistanceTo(_pressPoint) >= DragThreshold) _dragged = true;
    }
}
