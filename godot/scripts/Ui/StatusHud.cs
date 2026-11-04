using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>一位成员的瞬时数值（原版 <c>MemberValues</c>：等级 + 三条槽）。</summary>
public sealed record StatusMemberValues(int Level, int Health, int MaxHealth, int Mana, int MaxMana,
    int Experience, int NextLevelExperience);

/// <summary>
/// 世界内状态 HUD（原版 <c>ui/phaser/status-hud.ts</c>）：右上主角大面板 + 其余成员的
/// 队友面板，以及顶部正中的目标窗（怪物名 + 血槽）。点队友面板切换操控者
/// （原版 onSelect → world-combat.switchControl）；大面板点击只找回焦点。
/// 状态图标（buffIcons）未迁，见 PORTING.md。
/// </summary>
public sealed partial class StatusHud : Control
{
    private StatusHudSkin _skin = null!;
    private Func<string, Texture2D?> _texture = null!;
    private Func<StatusMemberValues> _readControlled = null!;
    private Func<IReadOnlyList<(string Id, StatusMemberValues Values, bool Living, string? Portrait)>> _readMembers = null!;
    private Action<string> _onSelect = _ => { };

    private Gauge? _health;
    private Gauge? _mana;
    private Gauge? _experience;
    private Label? _level;

    private sealed class MemberPanel
    {
        public required Control Root;
        public required TextureRect Portrait;
        public required Label Level;
        public required Gauge Health;
        public required Gauge Mana;
        public required Gauge Experience;
        public string? Id;
    }

    private readonly List<MemberPanel> _panels = [];

    /// <summary>注入皮肤、贴图与数据源；必须在加入场景树之前调用。</summary>
    public StatusHud Skin(StatusHudSkin skin, Func<string, Texture2D?> texture)
    {
        _skin = skin;
        _texture = texture;
        return this;
    }

    public StatusHud Data(Func<StatusMemberValues> readControlled,
        Func<IReadOnlyList<(string Id, StatusMemberValues Values, bool Living, string? Portrait)>> readMembers,
        Action<string> onSelect)
    {
        _readControlled = readControlled;
        _readMembers = readMembers;
        _onSelect = onSelect;
        return this;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        BuildTargetPanel();
        BuildPlayerPanel();
        // 队友面板：槽位数就是上限（原版 member.slots），先建好、按需显隐。
        foreach (var _ in _skin.Member.Slots)
        {
            var panel = BuildMemberPanel();
            _panels.Add(panel);
            AddChild(panel.Root);
        }
        Layout();
    }

    // ── 布局（原版 status-hud.layout：右上角大面板 + 其下竖排队友面板）──────

    /// <summary>800×480 参考单位换算（原版 layout 的 size）。</summary>
    private float HudScale => MathF.Min(960f / 800f, 640f / 480f);

    private void Layout()
    {
        var size = HudScale;
        // 大面板右上角：右缘对齐以素材可见边框为准（inset.right）。
        var playerEdge = _skin.Player.Width - _skin.Player.Inset.Right;
        _playerRoot.Position = new Vector2(960f - playerEdge * size, 0f);
        _playerRoot.Scale = new Vector2(size, size);

        // 目标窗横向居中、贴屏幕顶边（原版 (width - target.width * size) / 2, top）。
        _targetRoot.Position = new Vector2((960f - _skin.Target.Width * size) / 2f, 0f);
        _targetRoot.Scale = new Vector2(size, size);

        // 队友列从大面板下缘往下排（原版 memberColumnLayout：行距先压缩、最后压缩面板）。
        var count = _panels.Count(panel => panel.Root.Visible);        var columnGap = 10f * size;
        var rowGap = 8f * size;
        var start = _skin.Player.Height * size + columnGap;
        var limit = 640f - 8f * size;
        var available = MathF.Max(0f, limit - start);
        var gap = count > 1 ? MathF.Min(rowGap, available / (count - 1)) : 0f;
        var scale = count == 0 ? 1f
            : MathF.Min(1f, MathF.Max(0f, (available - (count - 1) * gap) / (count * _skin.Member.Height * size)));
        var memberEdge = _skin.Member.Width - _skin.Member.Inset.Right;
        var row = _skin.Member.Height * size * scale;
        var columnScale = size * scale;
        var top = start;
        foreach (var panel in _panels)
        {
            if (!panel.Root.Visible) continue;
            panel.Root.Scale = new Vector2(columnScale, columnScale);
            panel.Root.Position = new Vector2(960f - memberEdge * columnScale, top);
            top += row + gap;
        }
    }

    // ── 顶部目标窗 ────────────────────────────────────────────────────────

    private Control _targetRoot = null!;
    private Label _targetName = null!;
    private Gauge _targetGauge = null!;
    private string _targetSignature = string.Empty;

    /// <summary>
    /// 顶部正中的目标窗（原版 <c>targetContainer</c>）：怪物名 + 一条血槽，
    /// 名字按「目标等级 - 主角等级」取色。没有目标时整块隐藏。
    /// </summary>
    private void BuildTargetPanel()
    {
        var layout = _skin.Target;
        _targetRoot = new Control
        {
            Name = "Target",
            Size = new Vector2(layout.Width, layout.Height),
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        AddChild(_targetRoot);

        // 原版：setOrigin(.5, 0) 摆在名字矩形中心点上；Godot 用居中对齐的等宽文本框代。
        var (anchorX, anchorY) = StatusTargetRules.NameAnchor(_skin);
        _targetName = HudText(18);
        _targetName.Position = new Vector2(anchorX - layout.Name.Width / 2f, anchorY);
        _targetName.Size = new Vector2(layout.Name.Width, layout.Name.Height);
        _targetName.VerticalAlignment = VerticalAlignment.Top;
        _targetName.AddThemeColorOverride("font_color", Colors.White);
        _targetRoot.AddChild(_targetName);

        _targetGauge = new Gauge(layout.Gauge, part => _skin.Assets.GetValueOrDefault($"target-{part}"), _texture);
        _targetRoot.AddChild(_targetGauge.Fill);
        _targetRoot.AddChild(_targetGauge.Start);
        _targetRoot.AddChild(_targetGauge.End);
    }

    /// <summary>自检用：目标窗现在有没有显示。</summary>
    public bool TargetVisible => _targetRoot.Visible;

    /// <summary>自检用：目标窗上的名字文本（应为「名字 (Lv.等级)」）。</summary>
    public string TargetText => _targetName.Text;

    /// <summary>自检用：目标血槽当前的填充宽度。</summary>
    public float TargetFillWidth => _targetGauge.Width;

    /// <summary>
    /// 写顶部目标窗（原版 <c>setTarget</c>）：签名没变就不重画——血条每帧都在调和。
    /// <c>null</c> 表示当前没有要显示的目标。
    /// </summary>
    public void SetTarget(TargetStatus? target)
    {
        var playerLevel = _readControlled?.Invoke().Level ?? 1;
        var signature = target is null
            ? string.Empty
            : $"{target.Id}|{target.Name}|{target.Level}|{target.Health}/{target.MaxHealth}|{target.SceneLevel}|{playerLevel}";
        if (signature == _targetSignature) return;
        _targetSignature = signature;

        _targetRoot.Visible = target is not null;
        if (target is null) return;

        _targetName.Text = $"{target.Name} (Lv.{target.Level})";
        var color = StatusTargetRules.NameColor(_skin, playerLevel, target);
        _targetName.AddThemeColorOverride("font_color", color is null ? Colors.White : new Color(color));
        _targetGauge.Update(target.Health, target.MaxHealth);
    }

    // ── 大面板 ────────────────────────────────────────────────────────────

    private Control _playerRoot = null!;

    private void BuildPlayerPanel()
    {
        var layout = _skin.Player;
        _playerRoot = new Control
        {
            Size = new Vector2(layout.Width, layout.Height),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_playerRoot);

        // 头像在框体之下：框体压住头像下缘（原版同一叠法）。
        var portrait = Picture(_skin.Assets.GetValueOrDefault("player-portrait"), layout.Portrait);
        _playerRoot.AddChild(portrait);
        var frame = Picture(_skin.Assets.GetValueOrDefault("player-frame"),
            new Domain.Content.StatusRectSkin { Width = layout.Width, Height = layout.Height });
        _playerRoot.AddChild(frame);

        _level = HudText(17);
        _playerRoot.AddChild(_level);
        PlaceLevel(_level, layout.Level);

        _health = BuildGauge(_playerRoot, "health", layout.Gauges);
        _mana = BuildGauge(_playerRoot, "mana", layout.Gauges);
        _experience = BuildGauge(_playerRoot, "experience", layout.Gauges);
    }

    // ── 队友面板 ──────────────────────────────────────────────────────────

    private MemberPanel BuildMemberPanel()
    {
        var layout = _skin.Member;
        var root = new Control
        {
            Size = new Vector2(layout.Width, layout.Height),
            MouseFilter = MouseFilterEnum.Stop,
        };

        var portrait = Picture(_skin.Assets.GetValueOrDefault("member-portrait"), layout.Portrait);
        root.AddChild(portrait);
        var frame = Picture(_skin.Assets.GetValueOrDefault("member-frame"),
            new Domain.Content.StatusRectSkin { Width = layout.Width, Height = layout.Height });
        root.AddChild(frame);

        var level = HudText(14);
        root.AddChild(level);
        PlaceLevel(level, layout.Level);

        var panel = new MemberPanel
        {
            Root = root,
            Portrait = portrait,
            Level = level,
            Health = BuildGauge(root, "health", layout.Gauges)!,
            Mana = BuildGauge(root, "mana", layout.Gauges)!,
            Experience = BuildGauge(root, "experience", layout.Gauges)!,
        };

        // 点面板切换操控（原版 memberPanel pointerup → onSelect）。
        root.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } &&
                panel.Id is { } id)
                _onSelect(id);
        };
        return panel;
    }

    // ── 每帧调和 ──────────────────────────────────────────────────────────

    /// <summary>写当前操控者的大面板与队友面板；数值没变的槽不重画（原版 Gauge 的 width 缓存）。</summary>
    public void Refresh()
    {
        if (_health is null) return;
        var controlled = _readControlled();
        _health.Update(controlled.Health, controlled.MaxHealth);
        _mana.Update(controlled.Mana, controlled.MaxMana);
        _experience.Update(controlled.Experience, controlled.NextLevelExperience);
        if (_level is not null)
        {
            var text = controlled.Level.ToString();
            if (_level.Text != text)
            {
                _level.Text = text;
                PlaceLevel(_level, _skin.Player.Level);
            }
        }

        var members = _readMembers();
        for (var index = 0; index < _panels.Count; index++)
        {
            var panel = _panels[index];
            // 大面板常驻当前操控者；竖排只列其余成员（原版 memberPanelIds）。
            if (index >= members.Count)
            {
                panel.Root.Visible = false;
                panel.Id = null;
                continue;
            }

            var (id, values, living, portrait) = members[index];
            panel.Root.Visible = true;
            panel.Id = id;
            var texture = _texture(living ? portrait ?? _skin.Assets.GetValueOrDefault("member-portrait")
                : _skin.Assets.GetValueOrDefault(id == "player" ? "player-portrait-down" : "member-portrait-down"));
            if (texture is not null) panel.Portrait.Texture = texture;
            var levelText = values.Level.ToString();
            if (panel.Level.Text != levelText)
            {
                panel.Level.Text = levelText;
                PlaceLevel(panel.Level, _skin.Member.Level);
            }
            panel.Health.Update(values.Health, values.MaxHealth);
            panel.Mana.Update(values.Mana, values.MaxMana);
            panel.Experience.Update(values.Experience, values.NextLevelExperience);
            panel.Root.Modulate = living ? Colors.White : new Color(1f, 1f, 1f, 0.55f);
        }
        Layout();
    }

    // ── 小部件 ────────────────────────────────────────────────────────────

    private TextureRect Picture(string? path, Domain.Content.StatusRectSkin layout)
    {
        var rect = new TextureRect
        {
            Position = new Vector2(layout.X, layout.Y),
            Size = new Vector2(layout.Width, layout.Height),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        var texture = path is null ? null : _texture(path);
        if (texture is not null) rect.Texture = texture;
        return rect;
    }

    private Gauge? BuildGauge(Control root, string kind, Dictionary<string, StatusGaugeSkin> gauges)
    {
        if (!gauges.TryGetValue(kind, out var layout)) return null;
        string? Asset(string part) => _skin.Assets.GetValueOrDefault($"{kind}-{part}");
        var gauge = new Gauge(layout, Asset, _texture);
        root.AddChild(gauge.Fill);
        root.AddChild(gauge.Start);
        root.AddChild(gauge.End);
        return gauge;
    }

    /// <summary>
    /// 等级数字摆到框心：原版是 <c>setOrigin(.5)</c> 居中，再按框内空余（宽高各留 4 像素）
    /// 等比缩小。Godot 的 Label 没有 setOrigin，就按实测文字尺寸反推左上角。
    /// </summary>
    private static void PlaceLevel(Label label, Domain.Content.StatusRectSkin rect)
    {
        var text = label.GetMinimumSize();
        var scale = Math.Min(1f, Math.Min(
            (rect.Width - 4f) / Math.Max(1f, text.X),
            (rect.Height - 4f) / Math.Max(1f, text.Y)));
        scale = Math.Max(0.1f, scale);
        label.Scale = new Vector2(scale, scale);
        label.Position = new Vector2(
            rect.X + (rect.Width - text.X * scale) / 2f,
            rect.Y + (rect.Height - text.Y * scale) / 2f);
    }

    private static Label HudText(int size) => new()
    {
        Text = string.Empty,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = MouseFilterEnum.Ignore,
    };

    /// <summary>三段贴图的进度条（原版 Gauge）：填充按比例裁宽，端帽跟着填充右缘走。</summary>
    private sealed class Gauge(StatusGaugeSkin layout, Func<string, string?> assetPath,
        Func<string, Texture2D?> texture)
    {
        public readonly TextureRect Fill = Part(layout, assetPath, texture, "fill",
            layout.X + layout.FillOffset, layout.FillWidth);
        public readonly TextureRect Start = Part(layout, assetPath, texture, "start", layout.X, layout.StartWidth);
        public readonly TextureRect End = Part(layout, assetPath, texture, "end",
            layout.X + layout.FillOffset + layout.FillWidth, layout.EndWidth);

        private float _width = -1f;

        /// <summary>当前填充宽度；自检用它核对血槽比例。</summary>
        public float Width => _width;

        private static TextureRect Part(StatusGaugeSkin layout, Func<string, string?> assetPath,
            Func<string, Texture2D?> texture, string part, float x, float width)
        {
            var rect = new TextureRect
            {
                Position = new Vector2(x, layout.Y),
                Size = new Vector2(width, layout.Height),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            var path = assetPath(part);
            var image = path is null ? null : texture(path);
            if (image is not null) rect.Texture = image;
            return rect;
        }

        public void Update(int value, int max)
        {
            // 原版 gaugeFillWidth：floor 取整、空槽整条隐藏。不取整的话 fill 与
            // end 段的交界落在小数位置，光栅化后会出现 1px 的缝。
            var width = max <= 0 ? 0f : MathF.Floor(layout.FillWidth * Math.Clamp((float)value / max, 0f, 1f));
            if (MathF.Abs(width - _width) < 0.5f) return;
            _width = width;
            Fill.Size = new Vector2(width, layout.Height);
            Fill.Position = new Vector2(layout.X + layout.FillOffset, layout.Y);
            End.Position = new Vector2(layout.X + layout.FillOffset + width, layout.Y);
            var visible = width > 0.5f;
            Fill.Visible = visible;
            Start.Visible = visible;
            End.Visible = visible;
        }
    }
}
