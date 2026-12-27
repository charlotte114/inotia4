using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Inotia4.Ui;

public partial class WorldMapPanel
{
    private static readonly Vector2 MapExtent = new(MapWidth, MapHeight);
    private const float ZoomStep = 1.25f;
    private const float DragThreshold = 6f;
    private const int MousePointer = -1;
    private Control? _mapView;
    private Control? _mapLayer;
    private Label? _scaleLabel;
    private float _zoom = 1;
    private Vector2 _offset;
    private readonly Dictionary<int, Vector2> _pointers = [];
    private Vector2 _pressPoint;
    private string? _pressedPlace;
    private bool _dragged;

    private Control CreateMapView()
    {
        _mapView = new Control
        {
            Name = "MapView", Position = new Vector2(MapX, MapY), Size = MapExtent,
            ClipContents = true, MouseFilter = MouseFilterEnum.Stop,
        };
        _content.AddChild(_mapView);
        _mapLayer = new Control { Name = "Layer", Size = MapExtent, MouseFilter = MouseFilterEnum.Ignore };
        _mapView.AddChild(_mapLayer);

        void ZoomButton(string name, string caption, int y, System.Action action)
        {
            var button = PanelGfx.Hit(31, y, 36, 43, action, _content);
            button.Name = name;
            RowSurface(button);
            PanelGfx.CenteredAt(caption, 18, 21, 36, caption.Length == 1 ? 23 : 14, GameTheme.PrimaryText, button);
        }
        var center = MapExtent / 2;
        ZoomButton("ZoomIn", "+", 252, () => ZoomAt(_zoom * ZoomStep, center));
        _scaleLabel = PanelGfx.CenteredAt("", 49, 312, 40, 13, BodyColor, _content);
        ZoomButton("ZoomOut", "−", 328, () => ZoomAt(_zoom / ZoomStep, center));
        ZoomButton("ZoomReset", "复位", 384, () => ZoomAt(1, center));
        ApplyView();
        return _mapLayer;
    }

    private void ClearMapView()
    {
        CancelGesture();
        _mapView = _mapLayer = null;
        _scaleLabel = null;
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

    private void ZoomAt(float scale, Vector2 anchor)
    {
        var next = Mathf.Clamp(scale, 1, 3);
        _offset = anchor - (anchor - _offset) * (next / _zoom);
        _zoom = next;
        ApplyView();
    }

    private void ApplyView()
    {
        if (_mapLayer is null) return;
        _offset = _offset.Clamp(MapExtent * (1 - _zoom), Vector2.Zero);
        _mapLayer.Scale = Vector2.One * _zoom;
        _mapLayer.Position = _offset;
        if (_scaleLabel is not null) _scaleLabel.Text = $"{Mathf.RoundToInt(_zoom * 100)}%";
    }

    private string? PlaceAt(Vector2 point)
    {
        var local = (point - _offset) / _zoom;
        foreach (var (id, button) in _mapButtons)
            if (!button.Disabled && local.DistanceTo(button.GetRect().GetCenter()) <= MapHitSize / 2)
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
        if (input is InputEventMouse && (input.Device == -1 || _pointers.Count > 0 && !_pointers.ContainsKey(MousePointer)))
        {
            if (inside || _pointers.Count > 0) GetViewport().SetInputAsHandled();
            return;
        }
        switch (input)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel when inside:
                GetViewport().SetInputAsHandled();
                if (wheel.Pressed && _pointers.Count == 0)
                    ZoomAt(wheel.ButtonIndex == MouseButton.WheelUp ? _zoom * ZoomStep : _zoom / ZoomStep, point);
                break;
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
            _pointers[id] = point;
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
        if (!_pointers.TryGetValue(id, out var previous)) return;
        GetViewport().SetInputAsHandled();
        if (!_dragged && point.DistanceTo(_pressPoint) < DragThreshold) return;
        _dragged = true;
        _pointers[id] = point;
        if (_pointers.Count == 2)
        {
            var other = _pointers.First(p => p.Key != id).Value;
            var distance = previous.DistanceTo(other);
            var scale = distance < 1 ? _zoom : _zoom * point.DistanceTo(other) / distance;
            _offset += (point - previous) / 2;
            ZoomAt(scale, (point + other) / 2);
        }
        else if (_pointers.Count == 1)
        {
            _offset += point - previous;
            ApplyView();
        }
    }
}
