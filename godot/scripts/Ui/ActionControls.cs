using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>一格快捷位上要画什么、能不能点。对应原版 <c>ShortcutSlot</c>：
/// 技能与物品共用同一套格子，由世界场景按类型算好。</summary>
public sealed record HudShortcutSlot(ShortcutEntry? Entry, string? Icon, int Quantity, bool Enabled)
{
    public static readonly HudShortcutSlot Empty = new(null, null, 0, false);
}

/// <summary>操作区三个动作的回调。对应原版 <c>ActionControlsHandlers</c>：
/// attack 是普攻，item 是快捷物品，swap 是换快捷页（原版 <c>nextShortcutPage</c>）。</summary>
public sealed record ActionControlsHandlers(Action Attack, Action<string> Item, Action Swap)
{
    /// <summary>点技能格起手（原版 <c>skill: key =&gt; combat?.attack(key)</c>）；缺省表示施法系统未接。</summary>
    public Action<string>? Skill { get; init; }
}

/// <summary>
/// 操作区 HUD：右下角普攻大钮、六格快捷位与换组钮。对应原版
/// <c>src/ui/phaser/action-controls.ts</c>（皮肤与几何数值逐项照搬）。
///
/// 键位（默认位置与玩家拖过的覆盖项）走域层 <see cref="ControlLayoutResolver"/>，
/// 偏好存档在 <see cref="ControlLayoutPreferences"/>。
///
/// 与原版的差异：战斗施法系统还没迁，技能格照原版「无战斗系统时」的样子恒禁用；
/// 物品冷却（恢复药的 <c>session.recovery.cooldown</c>）要等恢复域迁完才有数据，
/// 冷却扇形届时一并补。
/// </summary>
public partial class ActionControls : Control
{
    private const float SlotIconSize = 75f;
    private const float ItemIconSize = 64f;
    private const float SlotSize = 94f;
    private const float SlotHitSize = 80f;

    private ControlSkinCatalog _skin = null!;
    private Func<string, Texture2D?> _texture = null!;
    private ActionControlsHandlers _handlers = null!;
    private ControlLayoutPreferences? _preferences;
    private IDisposable? _preferencesSubscription;
    private readonly ActionPressGate _pressGate = new();

    private readonly List<HudControl> _controls = [];
    private HudControl _attack = null!;
    private HudControl _swap = null!;
    private HudShortcutSlot[] _slots = [HudShortcutSlot.Empty, HudShortcutSlot.Empty, HudShortcutSlot.Empty,
        HudShortcutSlot.Empty, HudShortcutSlot.Empty, HudShortcutSlot.Empty];

    public ActionControls Skin(ControlSkinCatalog skin) { _skin = skin; return this; }

    public ActionControls TextureOf(Func<string, Texture2D?> texture) { _texture = texture; return this; }

    public ActionControls With(ActionControlsHandlers handlers) { _handlers = handlers; return this; }

    public ActionControls Preferences(ControlLayoutPreferences? preferences)
    {
        _preferences = preferences;
        return this;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _attack = BuildControl(ControlLayouts.AttackWidth, ControlLayouts.AttackHeight,
            ["button"], "button-pressed", () => _handlers.Attack(), badge: false);
        for (var index = 0; index < ShortcutLayout.SlotCount; index += 1)
        {
            var slotIndex = index;
            var slot = BuildControl(SlotSize, SlotSize,
                ["slot-shadow", "slot-ring"], "slot-pressed", () => Activate(slotIndex), badge: true);
            _controls.Add(slot);
        }

        _swap = BuildControl(75f, 75f, ["swap"], "swap-pressed", () => _handlers.Swap(), badge: false);
        _controls.Insert(0, _attack);
        _controls.Add(_swap);

        // 键位变化（玩家在设置里拖过、或换分辨率）立即重摆。
        Resized += Layout;
        _preferencesSubscription = _preferences?.Subscribe(Layout);
        VisibilityChanged += () => { if (!IsVisibleInTree()) ResetInput(); };
        Layout();
    }

    public override void _ExitTree()
    {
        _preferencesSubscription?.Dispose();
        _preferencesSubscription = null;
        ResetInput();
    }

    /// <summary>一枚圆钮：底图若干、按下叠层（叠加混合）、透明命中区；快捷位再带一枚数量角标。</summary>
    private HudControl BuildControl(float size, float height, string[] images, string pressed, Action action,
        bool badge)
    {
        var root = new Control { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(root);
        foreach (var key in images)
            PanelGfx.Image(_texture, _skin.Asset(key), -size / 2f, -height / 2f, size, height, root);

        // 按下态：与原版 pressedAdd 一样走叠加混合，隐藏着等按下。
        var pressedPath = _skin.Asset(pressed);
        var highlight = new TextureRect
        {
            Texture = pressedPath is null ? null : _texture(pressedPath),
            Position = new Vector2(-size / 2f, -height / 2f),
            Size = new Vector2(size, height),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
        };
        root.AddChild(highlight);

        // 数量角标：38×40 的徽章底图，中心在 (32,23)；数量数字白色居中（原版 18 号字）。
        Control? badgeRoot = null;
        Label? quantity = null;
        if (badge)
        {
            badgeRoot = new Control
            {
                Position = new Vector2(32f - 19f, 23f - 20f),
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            root.AddChild(badgeRoot);
            PanelGfx.Image(_texture, _skin.Asset("quantity-badge"), 0f, 0f, 38f, 40f, badgeRoot);
            quantity = new Label
            {
                Text = string.Empty,
                Position = new Vector2(0f, 8f),
                Size = new Vector2(38f, 24f),
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            quantity.AddThemeFontSizeOverride("font_size", 15);
            quantity.AddThemeColorOverride("font_color", Colors.White);
            badgeRoot.AddChild(quantity);
        }

        var half = Math.Min(size, height) / 2f;
        var button = PanelGfx.Hit(-half, -half, half * 2f, half * 2f, () => { }, root);
        var control = new HudControl(root, button, highlight, height)
        {
            Badge = badgeRoot,
            QuantityLabel = quantity,
        };
        button.GuiInput += input =>
        {
            var pointer = input switch
            {
                InputEventScreenTouch { Pressed: true } touch => touch.Index,
                InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } => -1,
                _ => (int?)null,
            };
            if (pointer is not { } id || button.Disabled || !_pressGate.Press(id)) return;
            control.Pointer = id;
            highlight.Visible = true;
            button.AcceptEvent();
            action();
        };
        return control;
    }

    public override void _Input(InputEvent input)
    {
        var pointer = input switch
        {
            InputEventScreenTouch { Pressed: false } touch => touch.Index,
            InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } => -1,
            _ => (int?)null,
        };
        if (pointer is not { } id) return;
        _pressGate.Release(id);
        foreach (var control in _controls)
        {
            if (control.Pointer != id) continue;
            control.Pointer = null;
            control.Highlight.Visible = false;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut) ResetInput();
    }

    public void ResetInput()
    {
        _pressGate.Reset();
        foreach (var control in _controls)
        {
            control.Pointer = null;
            control.Highlight.Visible = false;
        }
    }

    /// <summary>点一格快捷位：技能起手、物品使用，分派给世界场景给的两个回调。</summary>
    private void Activate(int index)
    {
        var entry = index < _slots.Length ? _slots[index].Entry : null;
        if (entry is null) return;
        if (entry.Kind == ShortcutEntry.SkillKind)
        {
            _handlers.Skill?.Invoke(entry.Id);
            return;
        }

        _handlers.Item(entry.Id);
    }

    /// <summary>当前这一组的六格（键位编辑器预览与点击判定都读它）。</summary>
    public IReadOnlyList<HudShortcutSlot> Slots => _slots;

    /// <summary>画当前这一组的六格。每帧都会被调，所以内部按内容差量重画。</summary>
    public void SetShortcutPage(IReadOnlyList<HudShortcutSlot> slots)
    {
        for (var index = 0; index < _slots.Length; index += 1)
        {
            _slots[index] = index < slots.Count ? slots[index] : HudShortcutSlot.Empty;
            // _controls 的顺序是「普攻、六格、换组」，格子在数组里从 1 号开始。
            PaintSlot(_controls[index + 1], _slots[index]);
        }
    }

    private void PaintSlot(HudControl control, HudShortcutSlot slot)
    {
        var entry = slot.Entry;
        var isItem = entry?.Kind == ShortcutEntry.ItemKind;

        // 图标只在内容或尺寸真变了才重建（原版 icon(control,file,size) 的口径）。
        var iconSize = isItem ? ItemIconSize : SlotIconSize;
        var file = entry is null ? null : slot.Icon;
        if (control.IconKey != file || control.IconSize != iconSize)
        {
            control.IconKey = file;
            control.IconSize = iconSize;
            if (control.Icon is { } old)
            {
                old.QueueFree();
                control.Icon = null;
            }

            if (file is not null)
                // 根的原点在圆槽中心：图标居中就是 -图标边长/2（与外框左上角的内缩同一条口径）。
                control.Icon = PanelGfx.Image(_texture, file,
                    -iconSize / 2f, -iconSize / 2f, iconSize, iconSize, control.Root);
        }

        // 数量角标只有物品格有。
        var showBadge = entry is not null && isItem;
        if (control.Badge is not null) control.Badge.Visible = showBadge;
        var quantity = showBadge ? slot.Quantity.ToString() : string.Empty;
        if (control.QuantityLabel is not null && control.QuantityLabel.Text != quantity)
            control.QuantityLabel.Text = quantity;

        // 未就绪的格子压暗图标并停掉点击：技能看起手条件（施法未迁，恒不就绪），
        // 物品看数量。冷却期间不叠加压暗（恢复冷却域未迁，暂无冷却数据）。
        var usable = entry is not null && (isItem ? slot.Quantity > 0 : slot.Enabled);
        if (control.Icon is not null) control.Icon.Modulate = new Color(1f, 1f, 1f, usable ? 1f : 0.4f);
        if (control.Badge is not null) control.Badge.Modulate = new Color(1f, 1f, 1f, usable ? 1f : 0.4f);
        control.Button.Disabled = !usable;
    }

    /// <summary>按视口重摆键位：默认布局加玩家覆盖项（域层 resolver 同一条口径）。</summary>
    private void Layout()
    {
        var size = GetViewportRect().Size;
        var placements = ControlLayoutResolver.Resolve(
            new ControlViewport(size.X, size.Y, 0f, 0f, 0f, 0f), _preferences?.Snapshot);

        void Place(HudControl control, string id)
        {
            if (!placements.TryGetValue(id, out var point)) return;
            control.Root.Position = new Vector2(point.X, point.Y);
            control.Root.Scale = new Vector2(point.Scale, point.Scale);
        }

        Place(_attack, "attack");
        for (var index = 0; index < ShortcutLayout.SlotCount; index += 1)
            Place(_controls[index + 1], $"slot-{index}");
        Place(_swap, "swap");
    }

    /// <summary>一枚控件的运行时引用集合。</summary>
    private sealed class HudControl(
        Control root, Button button, TextureRect highlight, float iconSize)
    {
        public Control Root { get; } = root;
        public Button Button { get; } = button;
        public TextureRect Highlight { get; } = highlight;
        public int? Pointer { get; set; }
        public TextureRect? Icon { get; set; }
        public string? IconKey { get; set; }
        public float IconSize { get; set; } = iconSize;
        public Control? Badge { get; set; }
        public Label? QuantityLabel { get; set; }
    }
}
