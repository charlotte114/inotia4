using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;

namespace Inotia4.Ui;

/// <summary>
/// 屏幕左下角的移动控制器，逐条对照原版：
/// 经典虚拟摇杆（自由 360°）与符文四向十字按键（严格四向互斥 + 发光反馈）两套视图
/// 预挂在同一容器里，切换移动方式时只切显隐与热区半径。
///
/// 键盘（WASD／方向键）也由这里处理：原版 <c>MoveStick</c> 自己记方向键历史，
/// 世界场景只读它的 <c>axis</c>，所以按下方向键时摇杆的中位与十字箭头同样跟着亮。
/// </summary>
public partial class VirtualStick : Control
{
    // 经典虚拟摇杆参数（原版同名常量）
    private const float StickBaseRadius = 105f;
    private const float StickKnobRadius = 35f;
    private const float StickKnobLimit = StickBaseRadius * 0.6f;
    private const float StickDeadZone = 8.75f;

    // 符文十字按键参数（放大 30%）
    private const float DpadBaseRadius = 137f;
    private const float DpadRuneScale = 1.08f;
    private const float DpadRuneAlpha = 0.75f;
    private const float DpadArrowOffset = 73f;
    private const float DpadArrowScaleNorm = 1.14f;
    private const float DpadArrowScaleGlow = 1.25f;
    private const float DpadDeadZone = 12f;

    /// <summary>鼠标指针用的假 id（触摸用引擎给的 index，原版统一用 pointer.id）。</summary>
    private const int MousePointer = -2;
    private const int NoPointer = -1;

    private enum Cardinal
    {
        Up,
        Down,
        Left,
        Right,
    }

    private ControlSkinCatalog _skin = null!;
    private Func<string, Texture2D?> _texture = null!;
    private ControlLayoutPreferences? _preferences;
    private ControlSettings? _settings;
    private IDisposable? _settingsSubscription;
    private IDisposable? _preferencesSubscription;

    private TextureRect _stickBase = null!;
    private TextureRect _stickKnob = null!;
    private TextureRect _dpadBase = null!;
    private readonly TextureRect[] _arrows = new TextureRect[4];

    /// <summary>四个箭头的中心相对容器原点的位置（原版 ±DPAD_ARROW_OFFSET）。</summary>
    private static readonly Vector2[] ArrowCenters =
    [
        new(0f, -DpadArrowOffset), new(0f, DpadArrowOffset),
        new(-DpadArrowOffset, 0f), new(DpadArrowOffset, 0f),
    ];

    /// <summary>每个箭头当前用的贴图键；同 key 只改缩放，不重复设纹理（原版 arrowKeys）。</summary>
    private readonly string[] _arrowKeys = ["", "", "", ""];

    private readonly List<Cardinal> _keyHistory = [];

    private Vector2 _axis = Vector2.Zero;
    private int _pointerId = NoPointer;
    private float _hitRadius = StickBaseRadius;

    /// <summary>长度 0..1 的方向；没按住也没按方向键时是零向量（原版 <c>axis</c>）。</summary>
    public Vector2 Axis => _axis;

    /// <summary>没给方向时就叠零向量，世界场景拿它算下一步落点。</summary>
    public Vector2 Direction => _axis;

    /// <summary>当前显示的是不是十字键（自检与调试用）。</summary>
    public bool DpadActive => _dpadBase is not null && _dpadBase.Visible;

    public VirtualStick Skin(ControlSkinCatalog skin)
    {
        _skin = skin;
        return this;
    }

    public VirtualStick TextureOf(Func<string, Texture2D?> texture)
    {
        _texture = texture;
        return this;
    }

    /// <summary>键位偏好：玩家拖过的键位在布局时生效（原版 <c>preferences</c>）。</summary>
    public VirtualStick Preferences(ControlLayoutPreferences? preferences)
    {
        _preferences = preferences;
        return this;
    }

    /// <summary>移动方式偏好：切换摇杆／十字键（原版 <c>controlSettings.subscribe</c>）。</summary>
    public VirtualStick Settings(ControlSettings? settings)
    {
        _settings = settings;
        return this;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Size = new Vector2(1f, 1f);

        // 1. 经典虚拟摇杆图层：底盘 210×210、摇杆头 70×70（原版按显示尺寸铺）。
        _stickBase = Image(_skin.Asset("stick-base"), StickBaseRadius * 2f, StickBaseRadius * 2f);
        _stickKnob = Image(_skin.Asset("button"), StickKnobRadius * 2f, StickKnobRadius * 2f);

        // 2. 符文四向十字按键图层：底盘放大 1.08、半透明，四个箭头按原尺寸放大 1.14。
        _dpadBase = Image(_skin.Asset("stick-base"), null, null);
        _dpadBase.Scale = new Vector2(DpadRuneScale, DpadRuneScale);
        _dpadBase.Modulate = new Color(1f, 1f, 1f, DpadRuneAlpha);
        _arrows[0] = Image(_skin.Asset("arrow-up"), null, null);
        _arrows[1] = Image(_skin.Asset("arrow-down"), null, null);
        _arrows[2] = Image(_skin.Asset("arrow-left"), null, null);
        _arrows[3] = Image(_skin.Asset("arrow-right"), null, null);
        CenterAt(_arrows[0], new Vector2(0f, -DpadArrowOffset));
        CenterAt(_arrows[1], new Vector2(0f, DpadArrowOffset));
        CenterAt(_arrows[2], new Vector2(-DpadArrowOffset, 0f));
        CenterAt(_arrows[3], new Vector2(DpadArrowOffset, 0f));

        ApplyStyle(_settings?.MoveStyle ?? MoveControlStyle.Stick);

        _preferencesSubscription = _preferences?.Subscribe(Layout);
        _settingsSubscription = _settings?.Subscribe(ApplyStyle);
        Resized += Layout;
        Layout();
    }

    public override void _ExitTree()
    {
        _preferencesSubscription?.Dispose();
        _preferencesSubscription = null;
        _settingsSubscription?.Dispose();
        _settingsSubscription = null;
    }

    /// <summary>
    /// 窗口失焦时清空方向键历史（原版 <c>gameout</c>）：焦点走丢时收不到 keyup，
    /// 不清就会一直朝一个方向走。
    /// </summary>
    public override void _Notification(int what)
    {
        if (what != (int)NotificationApplicationFocusOut) return;
        _keyHistory.Clear();
        if (_pointerId == NoPointer) SyncKeyAxis();
    }

    /// <summary>一张居中摆放的操作区贴图；给宽高时按给定尺寸铺，否则用原图尺寸。</summary>
    private TextureRect Image(string? path, float? width, float? height)
    {
        var rect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(rect);
        if (path is null || _texture(path) is not { } source) return rect;

        rect.Texture = source;
        var (w, h) = (width ?? source.GetWidth(), height ?? source.GetHeight());
        rect.Size = new Vector2(w, h);
        // 原版所有贴图的原点都在中心：Godot 的 TextureRect 以左上角为原点，
        // 所以摆位要减去半宽半高，缩放要绕中心（PivotOffset）。
        rect.PivotOffset = new Vector2(w / 2f, h / 2f);
        CenterAt(rect, Vector2.Zero);
        return rect;
    }

    /// <summary>把一张贴图的中心摆到相对容器原点的某个位置。</summary>
    private static void CenterAt(TextureRect rect, Vector2 center) =>
        rect.Position = center - rect.Size / 2f;

    /// <summary>换移动方式：回中位、切图层、改热区半径（原版 <c>applyStyle</c>）。</summary>
    private void ApplyStyle(MoveControlStyle style)
    {
        Reset();
        var isDpad = style == MoveControlStyle.Dpad;
        _hitRadius = isDpad ? DpadBaseRadius : StickBaseRadius;

        _stickBase.Visible = !isDpad;
        _stickKnob.Visible = !isDpad;
        _dpadBase.Visible = isDpad;
        foreach (var arrow in _arrows) arrow.Visible = isDpad;
    }

    /// <summary>按当前视口与键位偏好摆位（原版 <c>layout(height)</c>）。</summary>
    public void Layout()
    {
        if (!IsInsideTree()) return;
        var viewport = ControlViewports.Current(this);
        var placement = ControlLayoutResolver.Resolve(viewport, _preferences?.Snapshot,
            _preferences?.SizeScale ?? 1f)["move"];
        Size = new Vector2(viewport.Width, viewport.Height);
        Position = new Vector2(placement.X, placement.Y);
        Scale = new Vector2(placement.Scale, placement.Scale);
        Reset();
    }

    /// <summary>收起时回中位（原版 <c>setVisible(false)</c> 顺带 <c>reset()</c>）。</summary>
    public void SetStickVisible(bool visible)
    {
        if (Visible == visible) return;
        Visible = visible;
        if (!visible) Reset();
    }

    // ------------------------------------------------------------------ input

    public override void _Input(InputEvent @event)
    {
        if (!Visible) return;

        switch (@event)
        {
            case InputEventScreenTouch touch when touch.Pressed:
                if (InRange(touch.Position)) StartPointer(touch.Index, touch.Position);
                break;

            case InputEventScreenTouch touch when !touch.Pressed && touch.Index == _pointerId:
                Reset();
                break;

            case InputEventScreenDrag drag when drag.Index == _pointerId:
                Track(drag.Position);
                break;

            case InputEventMouseButton mouse when mouse.ButtonIndex == MouseButton.Left:
                if (mouse.Pressed)
                {
                    if (InRange(mouse.Position)) StartPointer(MousePointer, mouse.Position);
                }
                else if (_pointerId == MousePointer)
                {
                    Reset();
                }

                break;

            case InputEventMouseMotion motion when _pointerId == MousePointer:
                Track(motion.Position);
                break;

            case InputEventKey key:
                OnKey(key);
                break;
        }
    }

    private bool InRange(Vector2 point) => point.DistanceTo(Position) <= _hitRadius * Scale.X;

    private void StartPointer(int id, Vector2 point)
    {
        // 摇杆模式一次只认一根手指；十字键允许换指重按（原版同一处判断）。
        if (_pointerId != NoPointer && _settings?.MoveStyle != MoveControlStyle.Dpad) return;
        _pointerId = id;
        Track(point);
        GetViewport().SetInputAsHandled();
    }

    private void OnKey(InputEventKey key)
    {
        var direction = CardinalOf(key);
        if (direction is not { } card) return;

        var index = _keyHistory.IndexOf(card);
        if (key.Pressed)
        {
            if (key.Echo) return;
            if (index >= 0) _keyHistory.RemoveAt(index);
            _keyHistory.Add(card);
        }
        else
        {
            if (index < 0) return;
            _keyHistory.RemoveAt(index);
        }

        if (_pointerId == NoPointer) SyncKeyAxis();
    }

    private static Cardinal? CardinalOf(InputEventKey key)
    {
        switch (key.Keycode)
        {
            case Key.Up: return Cardinal.Up;
            case Key.Down: return Cardinal.Down;
            case Key.Left: return Cardinal.Left;
            case Key.Right: return Cardinal.Right;
        }

        return key.PhysicalKeycode switch
        {
            Key.W => Cardinal.Up,
            Key.S => Cardinal.Down,
            Key.A => Cardinal.Left,
            Key.D => Cardinal.Right,
            _ => null,
        };
    }

    private static Vector2 VectorOf(Cardinal direction) => direction switch
    {
        Cardinal.Up => new Vector2(0f, -1f),
        Cardinal.Down => new Vector2(0f, 1f),
        Cardinal.Left => new Vector2(-1f, 0f),
        _ => new Vector2(1f, 0f),
    };

    /// <summary>没有手指按着时，方向键决定轴（取最后按下的那个）。</summary>
    private void SyncKeyAxis()
    {
        if (_keyHistory.Count > 0 && Visible)
        {
            var vector = VectorOf(_keyHistory[^1]);
            _axis = vector;
        }
        else
        {
            _axis = Vector2.Zero;
        }

        _stickKnob.Position = _axis * StickKnobLimit - _stickKnob.Size / 2f;
        UpdateArrows();
    }

    private void Track(Vector2 point)
    {
        var local = (point - Position) / Scale.X;
        var distance = local.Length();

        var style = _settings?.MoveStyle ?? MoveControlStyle.Stick;

        if (style == MoveControlStyle.Dpad)
        {
            _axis = distance < DpadDeadZone ? Vector2.Zero : SnapCardinal(local);
            UpdateArrows();
        }
        else if (style == MoveControlStyle.FourWay)
        {
            // 四向移动：摇杆的皮不变，但方向压到上下左右——斜推只走一条轴，
            // 摇杆头也跟着停在那个正方向上。
            _axis = distance >= StickDeadZone ? SnapCardinal(local) : Vector2.Zero;
            _stickKnob.Position = _axis * StickKnobLimit - _stickKnob.Size / 2f;
        }
        else
        {
            var ratio = Mathf.Min(1f, StickKnobLimit / (distance == 0f ? 1f : distance));
            var pushed = distance >= StickDeadZone;
            _axis = pushed ? local * ratio / StickKnobLimit : Vector2.Zero;
            _stickKnob.Position = (pushed ? local * ratio : Vector2.Zero) - _stickKnob.Size / 2f;
        }
    }

    /// <summary>
    /// 把摇杆的原始方向压成四个正方向之一（<see cref="MoveDirection.Snap"/> 在领域层，
    /// 这里只做 Vector2 ↔ Vec2 的搬运）。十字键与四向移动共用同一套判定。
    /// </summary>
    private static Vector2 SnapCardinal(Vector2 local)
    {
        var snapped = MoveDirection.Snap(new Vec2(local.X, local.Y));
        return new Vector2(snapped.X, snapped.Y);
    }

    /// <summary>换箭头贴图与缩放；同 key 只改缩放（原版 <c>setArrow</c>）。</summary>
    private void SetArrow(int index, string key, float scale)
    {
        var arrow = _arrows[index];
        if (_arrowKeys[index] != key)
        {
            _arrowKeys[index] = key;
            if (_texture(key) is { } source)
            {
                // 发光图比常图大一圈：换图后尺寸、缩放中心与摆位都要跟着改。
                arrow.Texture = source;
                arrow.Size = new Vector2(source.GetWidth(), source.GetHeight());
                arrow.PivotOffset = arrow.Size / 2f;
                CenterAt(arrow, ArrowCenters[index]);
            }
        }

        arrow.Scale = new Vector2(scale, scale);
    }

    private void UpdateArrows()
    {
        var up = _axis.Y < -0.3f;
        var down = _axis.Y > 0.3f;
        var left = _axis.X < -0.3f;
        var right = _axis.X > 0.3f;
        SetArrow(0, _skin.Asset(up ? "arrow-up-glow" : "arrow-up") ?? string.Empty,
            up ? DpadArrowScaleGlow : DpadArrowScaleNorm);
        SetArrow(1, _skin.Asset(down ? "arrow-down-glow" : "arrow-down") ?? string.Empty,
            down ? DpadArrowScaleGlow : DpadArrowScaleNorm);
        SetArrow(2, _skin.Asset(left ? "arrow-left-glow" : "arrow-left") ?? string.Empty,
            left ? DpadArrowScaleGlow : DpadArrowScaleNorm);
        SetArrow(3, _skin.Asset(right ? "arrow-right-glow" : "arrow-right") ?? string.Empty,
            right ? DpadArrowScaleGlow : DpadArrowScaleNorm);
    }

    /// <summary>松手或流程接管输入时回到中位。</summary>
    public void Reset()
    {
        _pointerId = NoPointer;
        _keyHistory.Clear();
        _axis = Vector2.Zero;

        // 摆位与缩放是节点自身的，子图标的局部坐标恒以原点为中心，所以直接归零。
        if (_stickKnob is not null) _stickKnob.Position = -_stickKnob.Size / 2f;
        if (_arrows[0] is not null) UpdateArrows();
    }
}
