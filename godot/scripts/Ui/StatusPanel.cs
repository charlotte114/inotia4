using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 人物页要用的外部依赖。<see cref="Member"/> 是当前选中的队员（原版 <c>selectedMemberId</c>
/// 决定面板读谁，主角与伙伴同样处理）；<see cref="PanelFor"/> 只服务主角——按「已分配的五维」
/// 现算人物面板，加点时要用预览值算合计。非主角传 <c>_ =&gt; member.Panel</c>。
/// </summary>
public sealed record StatusPanelContext(
    PartyMemberView Member,
    CharacterStatsCatalog Stats,
    ItemCatalog Items,
    StoryClassCatalog Classes,
    MenuPanelsCatalog Panels,
    IReadOnlyDictionary<string, string> StoryAssets,
    Func<PrimaryAttributes, CharacterPanel> PanelFor,
    Func<string, Texture2D?> Texture,
    IReadOnlyList<string> MemberIds,
    Func<string, string?> MemberIconOf,
    Action<string>? SelectMember = null,
    Action? Changed = null,
    Action<string>? ShowPage = null,
    /// <summary>按成员 id 取常驻修正（职业被动＋佣兵团技能）；null 就不叠加。</summary>
    Func<string, IReadOnlyList<AttributeModifier>?>? CombatModifiers = null)
{
    public string? Asset(string key) => Panels.Asset(key);

    /// <summary>当前是否主角：能力点账本与加点只有主角有（原版 <c>hero</c> 为 undefined 的那一路）。</summary>
    public bool IsPlayer => Member.IsPlayer;

    /// <summary>能力点账本；非主角是 null，加点圆钮按原版 <c>disabled:!hero</c> 压掉。</summary>
    public IAllocationOwner? HeroAttributes => Member.Attributes;

    /// <summary>下一级所需经验；表走完（满级）是 0，原版据此显示「已满级」。</summary>
    public int NextLevelExperience => Stats.ExperienceToNext(Member.Level) ?? 0;
}

/// <summary>
/// 人物页。版面照 <c>src/ui/story-ui.ts</c> 的 <c>renderStatus</c>：
/// 左框是立绘与队员栏，右上属性栏（总览 224 宽／加点 409 宽）列五行，
/// 右下是战斗数值栏，底部左侧一行「能力点: n」。
///
/// 两种视图：总览显示战斗数值栏，加点显示加减按钮与「能力初始化」。
/// 加点只改这一轮的增量，点「确认属性加点」才写回角色（原版 <c>AttributeAllocation</c>）。
/// </summary>
public partial class StatusPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private static readonly Color Gold = new("#f3deb0");

    /// <summary>等级／职业／姓名与能力点这几行用原版的米色。</summary>
    private static readonly Color AreaText = new("#e2cb9e");

    /// <summary>加点视图右侧那串「+N」的橙色。</summary>
    private static readonly Color Added = new("#e1823b");

    private StatusPanelContext? _context;

    private Control _canvas = null!;
    private Control _content = null!;

    /// <summary>顶部页签栏（原版画在 surface 上、内容块之外），单独一层便于每次重画清掉。</summary>
    private Control _tabs = null!;

    private Control? _modal;

    /// <summary>是否停在加点视图（原版 <c>this.adjusting</c>）。</summary>
    private bool _adjusting;

    /// <summary>这一轮加点（原版 <c>this.allocation</c>）。</summary>
    private AttributeAllocation? _allocation;

    /// <summary>退出加点的后续动作；非空即「确认框开着」（原版 <c>allocationExit</c>）。</summary>
    private Action? _allocationExit;

    private string _allocationError = string.Empty;

    /// <summary>长按加点：按住 400 毫秒开始，之后每 90 毫秒一点。</summary>
    private HoldState? _hold;

    private sealed class HoldState
    {
        public string Stat = string.Empty;
        public int Delta;
        public double Remaining;
        public bool Started;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);

        _tabs = new Control
        {
            Name = "Tabs",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_tabs);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

        Resized += LayoutCanvas;
        LayoutCanvas();
    }

    private void LayoutCanvas()
    {
        var viewport = GetViewportRect().Size;
        if (viewport.X <= 0f || viewport.Y <= 0f) return;

        var scale = Math.Min(viewport.X / DesignWidth, viewport.Y / DesignHeight);
        _canvas.Scale = new Vector2(scale, scale);
        _canvas.Position = new Vector2(
            (viewport.X - DesignWidth * scale) / 2f,
            (viewport.Y - DesignHeight * scale) / 2f);
    }

    public bool IsOpen => Visible;

    /// <summary>本页在菜单里的页名（原版 <c>this.page==='status'</c>）。</summary>
    public const string Page = "status";

    public void Open(StatusPanelContext context)
    {
        _context = context;
        DiscardAllocation();
        Visible = true;
        LayoutCanvas();
        Render();
    }

    public void Close()
    {
        Visible = false;
        DiscardAllocation();
    }

    /// <summary>
    /// Esc 的次序照原版：确认框开着先关它（等于「取消」，不写回），
    /// 否则整页收起（<see cref="Close"/> 会一并丢掉这一轮的增量）。
    /// </summary>
    public bool Escape()
    {
        if (_allocationExit is not null)
        {
            FinishAllocation(false);
            return true;
        }

        return false;
    }

    public void Render()
    {
        if (_context is not { } context) return;

        ReleaseModal();
        PanelGfx.Clear(_content);
        PanelGfx.Clear(_tabs);

        MenuTabBar.Draw(_tabs, context.StoryAssets, context.Texture, Page, context.ShowPage);

        DrawPortrait(context);
        DrawHeader(context);
        DrawGauges(context);
        DrawAttributes(context);
        DrawCombat(context);
        DrawPoints(context);

        if (_allocationExit is not null) DrawConfirm(context);
    }

    // ── 左栏：立绘、队员列、等级与三条槽 ──────────────────────────────────

    private void DrawPortrait(StatusPanelContext context)
    {
        var frame = StatusLayouts.LeftFrame;
        PanelGfx.Border(context.Texture, context.Asset, frame.X, frame.Y, frame.Width, frame.Height, _content);

        // 四角 41×41 画在框外 2 像素处（原版 Scene_Draw_POPUP_SC_CHARACTER_INFO）。
        foreach (var (key, x, y) in StatusLayouts.Corners)
            PanelGfx.Image(context.Texture, context.Asset(key), x, y,
                StatusLayouts.PortraitSize, StatusLayouts.PortraitSize, _content);

        PanelGfx.Image(context.Texture, context.Member.PortraitImage,
            StatusLayouts.Portrait.X, StatusLayouts.Portrait.Y,
            StatusLayouts.Portrait.Width, StatusLayouts.Portrait.Height, _content);

        // 队员栏：点哪一格就切到那位成员身上，页面不变（原版 selectMember）；
        // 加点视图里有未确认增量时先出确认框（原版 selectMember 的 requestAllocationExit）。
        MenuMemberColumn.Draw(_content, context.Texture, context.Asset, context.MemberIds,
            context.MemberIconOf, context.Member.Id,
            id => RequestMember(context, id));
    }

    /// <summary>队员栏的切人入口：加点视图先退（原版 requestAllocationExit 的保护）。</summary>
    private void RequestMember(StatusPanelContext context, string id)
    {
        if (context.SelectMember is null) return;
        if (RequestAllocationExit(() => RequestMember(context, id))) return;
        context.SelectMember(id);
    }

    private void DrawHeader(StatusPanelContext context)
    {
        PanelGfx.Right($"等级 {context.Member.Level}", StatusLayouts.TextRight, StatusLayouts.LevelY,
            StatusLayouts.TextSize, AreaText, _content);
        PanelGfx.Right(context.Member.ClassName, StatusLayouts.TextRight, StatusLayouts.ClassY,
            StatusLayouts.TextSize, AreaText, _content);
        PanelGfx.Right(context.Member.ActorName, StatusLayouts.TextRight, StatusLayouts.NameY,
            StatusLayouts.NameSize, AreaText, _content);
    }

    /// <summary>生命／魔法／经验三条槽。填充是「按比例裁切」而不是拉伸，所以套一层裁剪容器。</summary>
    private void DrawGauges(StatusPanelContext context)
    {
        var labels = context.Panels.Character.Labels;
        var player = context.Member.Player;

        var rows = new (string Key, string Label, int Value, int Max)[]
        {
            ("health", labels.Health, player.Health, player.MaxHealth),
            ("mana", labels.Mana, player.Mana, player.MaxMana),
            ("experience", labels.Experience, player.Experience, context.NextLevelExperience),
        };

        for (var index = 0; index < rows.Length; index += 1)
        {
            var (key, label, value, max) = rows[index];
            var top = StatusLayouts.GaugeTop + index * StatusLayouts.GaugeStride;
            var ratio = key == "experience" && max == 0
                ? 1f
                : max > 0 ? Math.Clamp(value / (float)max, 0f, 1f) : 0f;

            PanelGfx.Image(context.Texture, context.Asset("character-gauge"),
                StatusLayouts.GaugePlate.X, top + StatusLayouts.GaugePlate.Y,
                StatusLayouts.GaugePlate.Width, StatusLayouts.GaugePlate.Height, _content);

            PanelGfx.Text(label, StatusLayouts.GaugeLabelX, top + StatusLayouts.GaugeLabelY,
                StatusLayouts.GaugeLabelSize, Gold, _content);

            PanelGfx.Centered(max == 0 ? "已满级" : $"{value} / {max}",
                StatusLayouts.GaugeValueCenterX - StatusLayouts.GaugeValueWidth / 2f, top,
                StatusLayouts.GaugeValueWidth, StatusLayouts.GaugeValueSize, Gold, _content);

            PanelGfx.Right($"{(int)Math.Floor(ratio * 100)}%", StatusLayouts.GaugePercentRight,
                top + StatusLayouts.GaugeLabelY, StatusLayouts.GaugeValueSize, Gold, _content, 60f);

            var width = StatusLayouts.GaugeFill.Width * ratio;
            if (width <= 0f) continue;

            // 原版 setCrop 只露左边 width 那一截；这里用裁剪容器得到同样的效果（不拉伸）。
            var clip = new Control
            {
                Position = new Vector2(StatusLayouts.GaugeFill.X, top + StatusLayouts.GaugeFill.Y),
                Size = new Vector2(width, StatusLayouts.GaugeFill.Height),
                ClipContents = true,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            _content.AddChild(clip);
            PanelGfx.Image(context.Texture, context.Asset($"character-{key}-fill"),
                0f, 0f, StatusLayouts.GaugeFill.Width, StatusLayouts.GaugeFill.Height, clip);

            PanelGfx.Image(context.Texture, context.Asset($"character-{key}-start"),
                StatusLayouts.GaugeFill.X, top + StatusLayouts.GaugeFill.Y,
                StatusLayouts.GaugeCapWidth, StatusLayouts.GaugeFill.Height, _content);
            PanelGfx.Image(context.Texture, context.Asset($"character-{key}-end"),
                StatusLayouts.GaugeFill.X + Math.Max(0f, width - StatusLayouts.GaugeCapWidth),
                top + StatusLayouts.GaugeFill.Y,
                StatusLayouts.GaugeCapWidth, StatusLayouts.GaugeFill.Height, _content);
        }
    }

    // ── 右上：五行属性（总览／加点两档）──────────────────────────────────

    private void DrawAttributes(StatusPanelContext context)
    {
        var adjusting = _adjusting && _allocation is not null;
        var width = adjusting ? StatusLayouts.AttributeWideWidth : StatusLayouts.AttributeNarrowWidth;

        PanelGfx.SolidBorder(context.Texture, context.Asset, StatusLayouts.AttributeX, 0f,
            width, StatusLayouts.AttributeHeaderHeight, _content);
        PanelGfx.Border(context.Texture, context.Asset, StatusLayouts.AttributeX,
            StatusLayouts.AttributeBodyY, width, StatusLayouts.AttributeBodyHeight, _content);

        var rows = context.Classes.Class(context.Member.ClassId)?.Attributes ?? [];
        var values = adjusting ? _allocation!.Attributes : context.Member.Panel.Attributes;
        var allocated = context.HeroAttributes?.Allocated;
        var stride = adjusting ? StatusLayouts.AttributeAdjustStride : StatusLayouts.AttributeStride;
        var band = adjusting ? StatusLayouts.AttributeAdjustBand : StatusLayouts.AttributeBand;

        for (var index = 0; index < PrimaryStats.All.Length; index += 1)
        {
            var stat = PrimaryStats.All[index];
            var top = index * stride;

            PanelGfx.RoundBand(context.Texture, context.Asset, band.X, top + band.Y, band.Width, band.Height,
                StatusLayouts.AttributeBandStrength, _content);

            var nameX = adjusting ? StatusLayouts.AttributeAdjustNameX : StatusLayouts.AttributeNameX;
            var name = index < rows.Length ? rows[index].Name : stat;
            PanelGfx.Text(name, nameX, top + StatusLayouts.AttributeRowTextOffset,
                StatusLayouts.AttributeTextSize, Gold, _content);

            var valueRight = adjusting ? StatusLayouts.AttributeAdjustValueRight : StatusLayouts.AttributeValueRight;
            PanelGfx.Right(PrimaryAttributeMath.Get(values, stat).ToString(), valueRight,
                top + StatusLayouts.AttributeRowValueOffset, StatusLayouts.AttributeTextSize, Gold, _content, 160f);

            if (!adjusting) continue;

            // 右侧那串橙色的累计投入：已确认的分配加上本轮还没确认的增量。
            var added = (allocated is null ? 0 : PrimaryAttributeMath.Get(allocated, stat))
                        + _allocation!.PendingOf(stat);
            if (added >= 1)
                PanelGfx.Text($"+{added}", StatusLayouts.AttributeAddedX,
                    top + StatusLayouts.AttributeRowValueOffset, StatusLayouts.AttributeTextSize, Added, _content);

            DrawStepper(context, stat, -1, index);
            DrawStepper(context, stat, 1, index);
        }

        // 右上那枚圆钮：加点视图是「确认」（846），总览是「查看属性加点」（661）。
        // 原版 disabled:!hero：只有主角能进加点视图。
        var buttonX = adjusting ? StatusLayouts.AdjustButtonWideX : StatusLayouts.AdjustButtonNarrowX;
        var image = adjusting ? "confirm" : "character-adjust";
        var toggle = PanelGfx.Hit(buttonX, 0f, StatusLayouts.AdjustButtonSize, StatusLayouts.AdjustButtonSize,
            ToggleAllocation, _content, disabled: !context.IsPlayer);
        PanelGfx.Image(context.Texture, context.Asset(image),
            0f, 0f, StatusLayouts.AdjustButtonSize, StatusLayouts.AdjustButtonSize, toggle);
    }

    /// <summary>加减按钮：51×58，加号那枚把同图左右翻转（原版 <c>setFlipX(true)</c>）。</summary>
    private void DrawStepper(StatusPanelContext context, string stat, int delta, int index)
    {
        var x = delta < 0 ? StatusLayouts.StepMinusX : StatusLayouts.StepPlusX;
        var top = index * StatusLayouts.AttributeAdjustStride + StatusLayouts.StepOffsetY;
        var enabled = delta > 0
            ? _allocation!.RemainingPoints >= 1
            : _allocation!.PendingOf(stat) >= 1;

        var button = PanelGfx.Hit(x, top, StatusLayouts.StepWidth, StatusLayouts.StepHeight,
            () => Change(stat, delta), _content, !enabled);

        PanelGfx.Image(context.Texture, context.Asset("character-step"),
            0f, 0f, StatusLayouts.StepWidth, StatusLayouts.StepHeight, button, flipH: delta > 0);
        var pressed = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
        };
        button.AddChild(pressed);
        PanelGfx.Image(context.Texture, context.Asset("character-step-pressed"),
            0f, 0f, StatusLayouts.StepWidth, StatusLayouts.StepHeight, pressed, flipH: delta > 0);
        button.ButtonDown += () =>
        {
            pressed.Visible = true;
            StartHold(stat, delta);
        };
        button.ButtonUp += () =>
        {
            pressed.Visible = false;
            _hold = null;
        };
        button.MouseExited += () =>
        {
            pressed.Visible = false;
            _hold = null;
        };

        if (!enabled) button.Modulate = new Color(1f, 1f, 1f, .4f);
    }

    // ── 右下：战斗数值栏／能力初始化 ─────────────────────────────────────

    private void DrawCombat(StatusPanelContext context)
    {
        if (_adjusting && _allocation is not null)
        {
            var reset = StatusLayouts.ResetButton;
            var button = PanelGfx.Hit(reset.X, reset.Y, reset.Width, reset.Height, ResetAttributes, _content);
            TextButton(context, button, "能力初始化", reset.Width, reset.Height);
            return;
        }

        var frame = StatusLayouts.CombatFrame;
        PanelGfx.Border(context.Texture, context.Asset, frame.X, frame.Y, frame.Width, frame.Height, _content);

        // 主角总览按「已分配五维」现算；伙伴直接读它自己的面板（缓存含装备与成长）。
        // 再叠 memberCombatModifiers（技能被动与佣兵团加成）——只改显示派生字段，
        // 战斗仍从基础值重新叠加（原版 effectiveCharacterPanel 的口径）。
        var panel = context.IsPlayer
            ? context.PanelFor(context.HeroAttributes!.Allocated)
            : context.Member.Panel;
        var modifiers = context.CombatModifiers?.Invoke(context.Member.Id);
        if (modifiers is { Count: > 0 }) panel = panel.WithPassives(context.Member.Level, modifiers);
        var values = CharacterValues.CombatValues(panel);
        var labels = context.Panels.Character.CombatLabels;

        for (var index = 0; index < labels.Length && index < values.Length; index += 1)
        {
            var y = StatusLayouts.CombatTop + index * StatusLayouts.CombatStride;
            PanelGfx.Text(labels[index], StatusLayouts.CombatLabelX, y, StatusLayouts.CombatSize, Gold, _content);
            PanelGfx.Right(values[index], StatusLayouts.CombatValueRight, y,
                StatusLayouts.CombatSize, Gold, _content, 120f);
        }
    }

    private void DrawPoints(StatusPanelContext context)
    {
        // 原版 statPoints 读 hero（非主角是 0），「能力点: 0」照画。
        var points = _allocation?.RemainingPoints ?? context.Member.StatPoints;
        var x = _adjusting ? StatusLayouts.PointsAdjustX : StatusLayouts.PointsX;
        PanelGfx.Text($"{context.Panels.Character.Labels.StatPoints} {points}", x, StatusLayouts.PointsY,
            StatusLayouts.PointsSize, AreaText, _content);
    }

    // ── 加点：确认弹层 ────────────────────────────────────────────────────

    private void DrawConfirm(StatusPanelContext context)
    {
        var box = StatusLayouts.ConfirmModal;
        var modal = NewModal(box.Width, box.Height);

        // 弹层开着时整页按钮不该还能点（原版 `surface.enabled` 里排除 allocationExit）。
        var shield = new Control
        {
            Name = "Shield",
            Position = -new Vector2((DesignWidth - box.Width) / 2f, (DesignHeight - box.Height) / 2f),
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Stop,
        };
        modal.AddChild(shield);

        PanelGfx.Fill(0f, 0f, box.Width, box.Height, new Color(0x15 / 255f, 0x10 / 255f, 0x0b / 255f, .96f), modal);
        PanelGfx.Border(context.Texture, context.Asset, 0f, 0f, box.Width, box.Height, modal);

        PanelGfx.Text(StatusLayouts.ConfirmTitle, 35f, 30f, 26, Gold, modal);

        var rows = context.Classes.Class(context.Member.ClassId)?.Attributes ?? [];
        var pending = _allocation!.Pending;
        for (var index = 0; index < PrimaryStats.All.Length; index += 1)
        {
            var stat = PrimaryStats.All[index];
            var name = index < rows.Length ? rows[index].Name : stat;
            PanelGfx.Text($"{name}　＋{PrimaryAttributeMath.Get(pending, stat)}", 65f, 91f + index * 38f, 22,
                Gold, modal);
        }

        if (_allocationError.Length > 0)
            PanelGfx.Text(_allocationError, 35f, 292f, 20, Gold, modal);

        var cancel = StatusLayouts.ConfirmCancel;
        TextButton(context, PanelGfx.Hit(cancel.X, cancel.Y, cancel.Width, cancel.Height,
            () => FinishAllocation(false), modal), "取消", cancel.Width, cancel.Height);

        var ok = StatusLayouts.ConfirmOk;
        TextButton(context, PanelGfx.Hit(ok.X, ok.Y, ok.Width, ok.Height,
            () => FinishAllocation(true), modal), "确定", ok.Width, ok.Height);
    }

    // ── 交互 ──────────────────────────────────────────────────────────────

    /// <summary>原版 <c>toggleAllocation</c>：进加点视图；出去时若还有未确认的点就先问。</summary>
    private void ToggleAllocation()
    {
        if (_adjusting)
        {
            if (RequestAllocationExit(Render)) return;
        }
        else
        {
            if (_context is not { } context) return;
            // 原版 selectedMemberId!=='player' 直接 return（按钮本身也已禁用）。
            if (!context.IsPlayer || context.HeroAttributes is null) return;
            _allocation = new AttributeAllocation(context.HeroAttributes);
            _allocationError = string.Empty;
            _adjusting = true;
        }

        Render();
    }

    /// <summary>
    /// 加点视图要在没有未确认增量时才直接退出；有增量就出确认框（原版 <c>requestAllocationExit</c>）。
    /// 返回 true 表示这一下被确认框吃掉了。
    /// </summary>
    private bool RequestAllocationExit(Action next)
    {
        if (_allocationExit is not null) return true;
        if (_allocation is null || !_allocation.HasChanges)
        {
            DiscardAllocation();
            return false;
        }

        _allocationExit = next;
        Render();
        return true;
    }

    /// <summary>确认框的两个出口：确定＝写回角色，取消＝丢掉这一轮增量。</summary>
    private void FinishAllocation(bool commit)
    {
        var next = _allocationExit;
        if (next is null) return;

        try
        {
            if (commit) _allocation!.Commit();
        }
        catch (Exception error)
        {
            _allocationError = error.Message;
            Render();
            return;
        }

        _allocationExit = null;
        DiscardAllocation();
        next();
    }

    /// <summary>丢掉这一轮的增量并回到总览（原版 <c>discardAllocation</c>）。</summary>
    private void DiscardAllocation()
    {
        _hold = null;
        _allocation?.Cancel();
        _allocation = null;
        _allocationExit = null;
        _allocationError = string.Empty;
        _adjusting = false;
    }

    /// <summary>能力初始化：免费返还全部已分配点数，本轮未确认的增量一起作废。</summary>
    private void ResetAttributes()
    {
        if (_context is not { } context) return;
        if (!context.IsPlayer || context.HeroAttributes is null) return;   // 原版对非主角直接 return
        context.HeroAttributes.ResetAttributes();
        _allocation = new AttributeAllocation(context.HeroAttributes);
        _allocationError = string.Empty;
        context.Changed?.Invoke();
        Render();
    }

    private void Change(string stat, int delta)
    {
        if (_allocation is null) return;

        try
        {
            _allocation.Change(stat, delta);
        }
        catch (Exception error)
        {
            _allocationError = error.Message;
            Render();
            return;
        }

        _allocationError = string.Empty;
        _context?.Changed?.Invoke();
        Render();
    }

    private void StartHold(string stat, int delta)
    {
        _hold = new HoldState { Stat = stat, Delta = delta, Remaining = StatusLayouts.HoldDelaySeconds };
    }

    /// <summary>长按加点：400 毫秒的等待之后每 90 毫秒一点，松开或到上下限就停。</summary>
    public override void _Process(double delta)
    {
        if (_hold is not { } hold) return;

        if (!_adjusting || _allocation is null || !Input.IsMouseButtonPressed(MouseButton.Left))
        {
            _hold = null;
            return;
        }

        var canChange = hold.Delta > 0 ? _allocation.RemainingPoints >= 1 : _allocation.PendingOf(hold.Stat) >= 1;
        if (!canChange)
        {
            _hold = null;
            return;
        }

        hold.Remaining -= delta;
        if (hold.Remaining > 0) return;

        Change(hold.Stat, hold.Delta);
        // 每一步都会重画并换掉按钮，所以这里只改计时器，不去碰已经释放的控件。
        if (_hold is null) return;
        _hold.Remaining += StatusLayouts.HoldRepeatSeconds;
        _hold.Started = true;
    }

    // ── 小工具 ────────────────────────────────────────────────────────────

    private Control NewModal(float width, float height)
    {
        var modal = new Control
        {
            Name = "Modal",
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2((DesignWidth - width) / 2f, (DesignHeight - height) / 2f),
        };
        _canvas.AddChild(modal);
        _modal = modal;
        return modal;
    }

    private void ReleaseModal()
    {
        if (_modal is null) return;
        if (GodotObject.IsInstanceValid(_modal))
        {
            _canvas.RemoveChild(_modal);
            _modal.QueueFree();
        }

        _modal = null;
    }

    /// <summary>文字按钮：三段式按钮皮 + 居中金色字。</summary>
    private static void TextButton(StatusPanelContext context, Button button, string label, float width, float height)
    {
        PanelGfx.ButtonSkin(context.Texture, width, height, button);
        PanelGfx.CenteredAt(label, width / 2f, height / 2f, width - 12f,
            (int)Math.Min(22f, height * .42f), Gold, button);
    }

    /// <summary>调试用：进加点视图（与点那枚圆钮同一条路径）。</summary>
    public bool DebugAdjust()
    {
        if (_context is null) return false;
        if (!_adjusting) ToggleAllocation();
        return _adjusting;
    }

    /// <summary>调试用：在加点视图里给某一行加／减一点（与点按钮同一条路径）。</summary>
    public bool DebugChange(string stat, int delta)
    {
        if (!_adjusting || _allocation is null) return false;
        Change(stat, delta);
        return true;
    }

    /// <summary>调试用：模拟点确认框里的「确定」（原版 <see cref="FinishAllocation"/>(true) 同一条路）。</summary>
    public bool DebugCommit()
    {
        if (!_adjusting || _allocation is null || !_allocation.HasChanges) return false;
        _allocationExit = () => { };
        FinishAllocation(true);
        return true;
    }

    /// <summary>调试用：当前剩余能力点。</summary>
    public int RemainingPoints => _allocation?.RemainingPoints ?? _context?.Member.StatPoints ?? 0;

    /// <summary>
    /// 调试用：打印一行加点状态。已分配＝确认写回的；暂存＝这一轮还没按「确认」的；
    /// 剩余与 <see cref="RemainingPoints"/> 同口径（扣掉暂存），跟界面右上角的数字一致。
    /// </summary>
    public string DescribeAllocation()
    {
        if (_context is not { } context) return string.Empty;
        var allocated = context.HeroAttributes?.Allocated;
        var pending = _allocation is null
            ? null
            : string.Join(" ", PrimaryStats.All
                .Where(stat => _allocation.PendingOf(stat) != 0)
                .Select(stat => $"{stat}+{_allocation.PendingOf(stat)}"));
        return string.Join(" ", PrimaryStats.All.Select(stat =>
            $"{stat}={(allocated is null ? 0 : PrimaryAttributeMath.Get(allocated, stat))}"))
            + (pending is { Length: > 0 } ? $"（暂存 {pending}）" : string.Empty)
            + $" 剩余={RemainingPoints}";
    }
}
