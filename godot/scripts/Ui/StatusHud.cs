using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

/// <summary>一位成员的瞬时数值（原版 <c>MemberValues</c>：等级 + 三条槽）。</summary>
public sealed record StatusMemberValues(int Level, int Health, int MaxHealth, int Mana, int MaxMana,
    int Experience, int NextLevelExperience);

/// <summary>
/// 世界内状态 HUD（原版）：右上主角大面板 + 其余成员的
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
    private Func<string, IReadOnlyList<ActiveCondition>>? _readConditions;
    private Func<string>? _readControlledId;

    /// <summary>
    /// 当前操控者的大头像（原版 <c>world-scene.ts:383</c> 传给 StatusHud 的 <c>portraitFor</c>）：
    /// 主角是皮肤里的 <c>player-portrait</c>，伙伴换成自己的队员小图。没接就一直是皮肤那张。
    /// </summary>
    private Func<string?>? _readControlledPortrait;

    private Func<long>? _tick;
    private Action<string> _onSelect = _ => { };

    /// <summary>
    /// 主角面板被点（原版 <c>world-scene.ts:388</c> 状态面板的 onFocus → <c>combat.focusSelected()</c>）：
    /// 有选中目标就锁定他，否则回到跟随被控者。没接时是空操作、面板也不吃点击。
    /// </summary>
    private static readonly Action NoFocus = () => { };

    private Action _onFocus = NoFocus;

    /// <summary>
    /// 短按头像的动作。手机上没有键盘，[C] 人物／[I] 背包／[K] 技能／[Q] 任务这四个入口
    /// 在触屏上完全够不到；这里把头像当作菜单入口（点开人物页，顶部页签能切到其余五页）。
    /// 为空时不区分长短按，点一下仍走 <c>onFocus</c>，与桌面原有的「锁定目标」一致。
    /// </summary>
    private Action? _onTap;

    /// <summary>短按／长按的分界（毫秒）。长按留给原版的 focusSelected。</summary>
    private const ulong LongPressMs = 400;

    private ulong _portraitPressedAt;

    /// <summary>大面板左下角那排状态图标（原版 <c>playerIcons</c>）：按需增删，槽位顺序即条件顺序。</summary>
    private readonly List<TextureRect> _playerIcons = [];

    /// <summary>大面板图标的当前组合（原版 <c>playerIconSignature</c>）：没变就只更新剩余时长。</summary>
    private string _playerIconSignature = string.Empty;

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

        /// <summary>这块队友面板左下角的状态图标（原版 <c>paintIcons</c>）。</summary>
        public readonly List<TextureRect> Icons = [];

        /// <summary>这块队友面板图标的当前组合；没变就只更新剩余时长。</summary>
        public string IconSignature = string.Empty;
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
        Action<string> onSelect,
        Func<string, IReadOnlyList<ActiveCondition>>? readConditions = null,
        Func<string>? controlledId = null,
        Func<long>? tick = null,
        Action? onFocus = null,
        Func<string?>? controlledPortrait = null,
        Action? onTap = null)
    {
        _readControlled = readControlled;
        _readMembers = readMembers;
        _onSelect = onSelect;
        _readConditions = readConditions;
        _readControlledId = controlledId;
        _tick = tick;
        _onFocus = onFocus ?? NoFocus;
        _readControlledPortrait = controlledPortrait;
        _onTap = onTap;
        // 面板在 _Ready 里才建（Data() 早于 AddChild），这里不能直接改 _playerRoot 的
        // MouseFilter——由 _Ready 建面板时按「有没有给 onFocus」决定。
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
        // 窗口／屏幕比例变了（桌面拖窗口、手机旋转）要重新贴边。
        GetViewport().SizeChanged += Layout;
    }

    public override void _ExitTree() => GetViewport().SizeChanged -= Layout;

    // ── 布局（原版 status-hud.layout：右上角大面板 + 其下竖排队友面板）──────

    /// <summary>
    /// 当前视口尺寸。canvas_items 拉伸下控件坐标就是视口坐标：桌面是 960×640，
    /// 手机横向比这更宽（stretch/aspect=expand），所以布局一律按实际视口算——
    /// 写死 960／640 的话，右上角面板会停在屏幕中间偏左。
    /// </summary>
    private Vector2 Viewport => GetViewportRect().Size;

    /// <summary>800×480 参考单位换算（原版 layout 的 size）。</summary>
    private float HudScale => MathF.Min(Viewport.X / 800f, Viewport.Y / 480f);

    private void Layout()
    {
        var size = HudScale;
        var width = Viewport.X;
        var height = Viewport.Y;
        // 大面板右上角：右缘对齐以素材可见边框为准（inset.right）。
        var playerEdge = _skin.Player.Width - _skin.Player.Inset.Right;
        _playerRoot.Position = new Vector2(width - playerEdge * size, 0f);
        _playerRoot.Scale = new Vector2(size, size);

        // 目标窗横向居中、贴屏幕顶边（原版 (width - target.width * size) / 2, top）。
        _targetRoot.Position = new Vector2((width - _skin.Target.Width * size) / 2f, 0f);
        _targetRoot.Scale = new Vector2(size, size);

        // 队友列从大面板下缘往下排（原版 memberColumnLayout：行距先压缩、最后压缩面板）。
        var count = _panels.Count(panel => panel.Root.Visible);        var columnGap = 10f * size;
        var rowGap = 8f * size;
        var start = _skin.Player.Height * size + columnGap;
        var limit = height - 8f * size;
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
            panel.Root.Position = new Vector2(width - memberEdge * columnScale, top);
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

    /// <summary>大面板头像：跟着当前操控者换图（原版 StatusHud 的 <c>portrait</c>／<c>portraitKey</c>）。</summary>
    private TextureRect _playerPortrait = null!;

    /// <summary>大面板头像当前用的图路径；没变就不重设纹理。</summary>
    private string? _playerPortraitPath;

    private void BuildPlayerPanel()
    {
        var layout = _skin.Player;
        _playerRoot = new Control
        {
            Size = new Vector2(layout.Width, layout.Height),
            // 接了 onFocus／onTap 才吃点击；都没接就保持穿透，不挡下面的操作。
            MouseFilter = ReferenceEquals(_onFocus, NoFocus) && _onTap is null
                ? MouseFilterEnum.Ignore
                : MouseFilterEnum.Stop,
        };
        _playerRoot.GuiInput += @event =>
        {
            if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;

            // 没给 onTap：保持原样，按下即锁定目标。
            if (_onTap is null)
            {
                if (click.Pressed) _onFocus();
                return;
            }

            // 给了 onTap：短按开菜单、长按才锁定目标。
            if (click.Pressed)
            {
                _portraitPressedAt = Time.GetTicksMsec();
                return;
            }

            if (_portraitPressedAt == 0) return;
            var held = Time.GetTicksMsec() - _portraitPressedAt;
            _portraitPressedAt = 0;
            if (held >= LongPressMs) _onFocus();
            else _onTap();
        };
        AddChild(_playerRoot);

        // 头像在框体之下：框体压住头像下缘（原版同一叠法）。
        _playerPortraitPath = _skin.Assets.GetValueOrDefault("player-portrait");
        _playerPortrait = Picture(_playerPortraitPath, layout.Portrait);
        _playerRoot.AddChild(_playerPortrait);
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
        _mana?.Update(controlled.Mana, controlled.MaxMana);
        _experience?.Update(controlled.Experience, controlled.NextLevelExperience);
        if (_level is not null)
        {
            var text = controlled.Level.ToString();
            if (_level.Text != text)
            {
                _level.Text = text;
                PlaceLevel(_level, _skin.Player.Level);
            }
        }

        // 大面板头像跟着操控者走：切到哪位伙伴，就把皮肤那张主角头像换成他的队员小图
        // （原版 refresh 里的 portraitFor(controlled) → setTexture，路径没变就不重设）。
        if (_readControlledPortrait?.Invoke() is { Length: > 0 } portraitFile &&
            portraitFile != _playerPortraitPath && _texture(portraitFile) is { } portraitTexture)
        {
            _playerPortraitPath = portraitFile;
            _playerPortrait.Texture = portraitTexture;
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
            var portraitPath = living
                ? portrait ?? _skin.Assets.GetValueOrDefault("member-portrait")
                : _skin.Assets.GetValueOrDefault(id == "player" ? "player-portrait-down" : "member-portrait-down");
            var texture = portraitPath is null ? null : _texture(portraitPath);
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

        RefreshIcons();
        Layout();
    }

    // ── 状态图标（原版 buffIcons）──────────────────────────────────────────

    /// <summary>
    /// 面板左下角那排状态图标：左下第一枚，之后往左排（原版 <c>buffIconPosition</c>）。
    /// 只有皮肤表里有图的才画；大面板只收增益，队友面板不过滤——原版两块的口径本来就不一样。
    /// 图标挂在面板节点下，面板缩放时跟着缩，坐标用面板局部值。
    /// </summary>
    private void PaintIcons(List<TextureRect> icons, ref string signature, Control root,
        IReadOnlyList<ActiveCondition> conditions, float panelHeight, bool buffsOnly)
    {
        var skin = _skin.BuffIcons;
        if (skin.Size <= 0f || skin.Step <= 0f) return;

        var entries = conditions
            .Where(condition => (!buffsOnly || condition.Kind == "buff") && skin.Catalog.ContainsKey(condition.Id))
            .ToList();

        while (icons.Count < entries.Count)
        {
            var icon = new TextureRect
            {
                Size = new Vector2(skin.Size, skin.Size),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            root.AddChild(icon);
            icons.Add(icon);
        }

        // 贴图与位置只在组合变化时重设；剩余时长每帧都在变，所以那一段照旧每帧写。
        var current = string.Join("|", entries.Select(entry => entry.Id));
        var rebuild = current != signature;
        if (rebuild) signature = current;

        for (var index = 0; index < icons.Count; index++)
        {
            var icon = icons[index];
            if (index >= entries.Count)
            {
                icon.Visible = false;
                icon.RemoveMeta("remainingMs");
                continue;
            }

            var entry = entries[index];
            if (rebuild)
            {
                var (x, y) = BuffIconRules.Position(skin.Size, skin.Step, panelHeight, index);
                var texture = _texture(skin.Catalog[entry.Id]);
                if (texture is not null) icon.Texture = texture;
                icon.Position = new Vector2(x, y);
            }

            icon.Visible = true;
            // 闪烁要按每帧的剩余时长算，所以把这一帧的读数挂在节点上，交给 BlinkIcons 统一处理。
            icon.SetMeta("remainingMs", entry.RemainingMs);
        }
    }

    /// <summary>
    /// 按逻辑帧切换闪烁（原版 <c>tick</c>）：只剩最后 30 帧时每 4 帧暗一次，暗的时候只是不画、槽位保留。
    /// </summary>
    private void BlinkIcons(List<TextureRect> icons, long tick)
    {
        foreach (var icon in icons)
        {
            if (!icon.HasMeta("remainingMs")) continue;

            var frames = BuffIconRules.RemainingFrames((double)icon.GetMeta("remainingMs"), CombatClock.LogicFrameMs);
            icon.Visible = !BuffIconRules.Blinking(frames, tick);
        }
    }

    /// <summary>把大面板与各队友面板的图标都刷一遍，再统一按当前逻辑帧定明暗。</summary>
    private void RefreshIcons()
    {
        if (_readConditions is null) return;

        var tick = _tick?.Invoke() ?? 0L;

        if (_readControlledId?.Invoke() is { Length: > 0 } controlled)
            PaintIcons(_playerIcons, ref _playerIconSignature, _playerRoot, _readConditions(controlled),
                _skin.Player.Height, buffsOnly: true);
        BlinkIcons(_playerIcons, tick);

        foreach (var panel in _panels)
        {
            if (!panel.Root.Visible || panel.Id is not { } id)
            {
                foreach (var icon in panel.Icons) icon.Visible = false;
                continue;
            }

            PaintIcons(panel.Icons, ref panel.IconSignature, panel.Root, _readConditions(id),
                _skin.Member.Height, buffsOnly: false);
            BlinkIcons(panel.Icons, tick);
        }
    }

    /// <summary>自检用：大面板上的状态图标（原位节点，位置是面板局部坐标）。</summary>
    internal IReadOnlyList<TextureRect> PlayerIconsDebug => _playerIcons;

    /// <summary>自检用：大面板头像当前用的图路径（切操控后应当跟着换）。</summary>
    internal string? PlayerPortraitDebug => _playerPortraitPath;

    /// <summary>自检用：第 <paramref name="panel"/> 块队友面板上的状态图标。</summary>
    internal IReadOnlyList<TextureRect> MemberIconsDebug(int panel) =>
        panel >= 0 && panel < _panels.Count ? _panels[panel].Icons : [];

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
            var width = GaugeRules.Width(value, max, layout.FillWidth);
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
