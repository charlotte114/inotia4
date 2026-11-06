using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using InotiaStory.Domain.Story;

namespace InotiaStory.Ui;

/// <summary>
/// 任务弹窗：接任务／任务完成时把标题与正文拍在屏幕中间，按确定收下。
/// 正文用任务表里的 <c>description</c>，控制码照旧走 <see cref="StoryText"/>。
///
/// 尺寸由文字测量算出来，再交给 <see cref="PanelContainer"/> 摆位——不靠
/// <c>RichTextLabel</c> 自身的最小尺寸：它在隐藏状态下不重新排版，会把上一个
/// 弹窗的高度cache 下来，表现就是「有时候特别高、底下空一大片」。
/// 高度上限按原版 <c>questPopupLayout</c> 的 364（800×480 稿）折算，超出走滚动区。
/// </summary>
public partial class QuestPopup : Control
{
    /// <summary>原版弹窗宽 450，按 960×640 的视口折算（×1.2）。</summary>
    private const float PanelWidth = 540f;

    /// <summary>原版高度上限 364（×1.2）。超过就把正文放进滚动区。</summary>
    private const float MaxPanelHeight = 437f;

    /// <summary>内容再少也要容得下标题一行加按钮。</summary>
    private const float MinPanelHeight = 180f;

    private const float Padding = 22f;

    private const float Gap = 10f;

    private const float ButtonHeight = 34f;

    /// <summary>测量用的折行宽度：面板内宽 496，留出滚动条的余量。</summary>
    private const float MeasureWidth = 480f;

    private const int TitleSize = 19;

    private const int BodySize = 16;

    /// <summary>无头验证时不等按键。</summary>
    public bool AutoConfirm { get; set; }

    /// <summary>
    /// 物品 id → 显示名（原版 <c>questPopupContent</c> 的 <c>itemName</c> 参数）。
    /// 不给就用 id 原样显示——任务奖励里出现「life-potion-xl」就是漏了这一层。
    /// </summary>
    public Func<string, string>? ItemName { get; set; }

    /// <summary>界面音效（原版 <c>ui.onQuestPopup</c>：接取与完成各一声）。</summary>
    public Action<string>? UiSound { get; set; }

    private PanelContainer _panel = null!;
    private Control _titleBox = null!;
    private RichTextLabel _title = null!;
    private RichTextLabel _body = null!;
    private ScrollContainer _bodyScroll = null!;
    private string _titlePlain = string.Empty;
    private string _bodyPlain = string.Empty;
    private TaskCompletionSource<bool>? _confirm;

    /// <summary>自检用：读弹窗正文（奖励行断言要看渲染出来的文本）。</summary>
    public string BodyText => _body.Text;

    public override void _Ready()
    {
        // 铺满视口：面板按视口居中摆（见 Layout），鼠标在这里整片挡掉。
        // 只设锚点不落偏移的话控件 rect 是 (0,0)+(0,0)，面板会被摆到 (-size/2)，
        // 整个弹窗跑到屏幕左上角外面，只剩「确定」的角露出来。
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        _panel = new PanelContainer { Name = "Panel" };
        _panel.AddThemeStyleboxOverride("panel", CreateStyle());
        AddChild(_panel);

        var margin = new MarginContainer();
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            margin.AddThemeConstantOverride(side, (int)Padding);
        _panel.AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", (int)Gap);
        margin.AddChild(column);

        // 标题里有 $A/$B 颜色码，必须是会解析 BBCode 的控件；普通 Label 会把
        // 「[color=#bf0000]」原样显示出来。
        // FitContent 的 RichTextLabel 不能直接进 VBox：文本刚设置、控件还没拿到
        // 宽度时，它按「每字一行」算最小高度，会把整个面板撑到 500+，之后
        // 宽度正常了 Size 也不会自己缩回来。放进一个固定高度的盒子里隔离掉，
        // 盒子的高度由 Layout() 按测量值给。
        _titleBox = new Control
        {
            Name = "TitleBox",
            ClipContents = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        column.AddChild(_titleBox);

        _title = new RichTextLabel
        {
            Name = "Title",
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
        };
        _title.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _title.AddThemeFontSizeOverride("normal_font_size", TitleSize);
        _title.AddThemeColorOverride("default_color", new Color(1f, 0.84f, 0.45f));
        _titleBox.AddChild(_title);

        // 正文超出面板（原版的高度上限）时自己滚，不把整个窗撑出屏幕。
        _bodyScroll = new ScrollContainer
        {
            Name = "BodyScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _bodyScroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        HideScrollbar(_bodyScroll);
        column.AddChild(_bodyScroll);

        _body = new RichTextLabel
        {
            Name = "Body",
            BbcodeEnabled = true,
            ScrollActive = false,
            FitContent = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _body.AddThemeFontSizeOverride("normal_font_size", BodySize);
        _body.AddThemeColorOverride("default_color", new Color(0.95f, 0.94f, 0.9f));
        _bodyScroll.AddChild(_body);

        var confirm = new Button
        {
            Name = "Confirm",
            Text = "确定",
            CustomMinimumSize = new Vector2(120f, ButtonHeight),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        };
        confirm.AddThemeFontSizeOverride("font_size", 16);
        confirm.Pressed += Confirm;
        column.AddChild(confirm);

        Visible = false;
    }

    /// <summary>
    /// 原版 <c>quest-popup.key</c>：空格或回车等于按下「确认」。只用鼠标才能关掉的窗
    /// 对键盘玩家就是死路——剧情会一直停在这个弹窗上。
    /// </summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (_confirm is null || !Visible) return;

        // 只认键盘：鼠标走按钮自己那条路（与原文一致），否则「点一下翻台词」的同一个
        // 事件会连带把刚弹出来的窗一起收掉。
        if (@event is not InputEventKey { Pressed: true, Keycode: Key.Space or Key.Enter or Key.Z }) return;

        GetViewport().SetInputAsHandled();
        Confirm();
    }

    private void Confirm()
    {
        if (_confirm is null) return;

        // 原版确认按钮（v.button）与键盘确认两处都先 emit UI_EVENTS.select；这一个是唯一收口。
        PanelGfx.Select();

        Visible = false;
        var pending = _confirm;
        _confirm = null;
        pending.TrySetResult(true);
    }

    /// <summary>展示一个任务并等确定。<paramref name="kind"/> 是 start / complete。</summary>
    public Task ShowAsync(QuestDefinition quest, string kind) => ShowAsync(quest, kind, receipt: null);

    /// <summary>交付完成时的重载：把奖励回执列在正文下面。</summary>
    public async Task ShowAsync(QuestDefinition quest, string kind, RewardReceipt? receipt)
    {
        if (AutoConfirm) return;

        // 原版 `ui.onQuestPopup`：接取与完成用两个不同的提示音。
        UiSound?.Invoke(kind == "complete" ? "questComplete" : "questStart");

        // 原版 questPopupContent：标题是 `$A<任务名>$B 获得/完成`，正文接任务时是描述。
        // RichTextLabel 的对齐走 BBCode，标题居中。
        var heading = kind == "complete" ? $"$A<{quest.Title}>$B 完成" : $"$A<{quest.Title}>$B 获得";
        var body = kind == "start" ? quest.Description : string.Empty;

        if (receipt is not null)
        {
            // 原版 quest-popup-layout.ts：经验值带冒号，物品显示名字，数量只在 >1 时带 ×N。
            // 金币在原版是弹窗里单独一栏（带货币图标）；这里没有图标宿主，仍按文本行给出数值。
            var lines = new List<string>();
            if (receipt.Experience > 0) lines.Add($"经验值: {receipt.Experience}");
            if (receipt.Money > 0) lines.Add($"金币: {receipt.Money}");
            foreach (var item in receipt.Items)
            {
                var name = ItemName?.Invoke(item.Item) ?? item.Item;
                lines.Add(item.Quantity > 1 ? $"{name} ×{item.Quantity}" : name);
            }

            if (lines.Count > 0) body = string.Join("\n", lines);
        }

        _titlePlain = StoryText.Plain(heading);
        _bodyPlain = StoryText.Plain(body);
        _title.Text = $"[center]{StoryText.Bbcode(heading)}[/center]";
        _body.Text = StoryText.Bbcode(body);

        // 先亮出来再量：隐藏状态下的 RichTextLabel 不会重排，量到的是上一个窗的高度。
        Visible = true;
        Layout();
        // 容器这一帧才真正排完，按排完的结果再校一次位置与尺寸。
        Callable.From(Layout).CallDeferred();

        _confirm = new TaskCompletionSource<bool>();
        await _confirm.Task;
    }

    /// <summary>
    /// 按当前文字算出应该多高：标题行高 + 正文行高 + 边距与按钮，封顶到原版的高度上限。
    /// 正文超过封顶时由滚动区吃掉多余部分。
    /// </summary>
    private void Layout()
    {
        var titleHeight = Measure(_titlePlain, MeasureWidth, TitleSize);
        var bodyHeight = Measure(_bodyPlain, MeasureWidth, BodySize);
        var chrome = Padding * 2 + Gap * 2 + ButtonHeight;
        var height = Math.Clamp(chrome + titleHeight + bodyHeight, MinPanelHeight, MaxPanelHeight);
        var bodyBox = MathF.Max(1f, height - chrome - titleHeight);

        _titleBox.CustomMinimumSize = new Vector2(0f, titleHeight);
        _bodyScroll.CustomMinimumSize = new Vector2(0f, bodyBox);
        _panel.CustomMinimumSize = new Vector2(PanelWidth, height);
        _panel.Size = new Vector2(PanelWidth, height);
        _panel.Position = ((GetViewportRect().Size - _panel.Size) / 2f).Floor();
    }

    /// <summary>量一段纯文本按给定宽度折行后的高度。原版用的是 <c>measureQuestText</c>。</summary>
    private float Measure(string text, float width, int fontSize)
    {
        var probe = new Label { Text = string.Empty, MouseFilter = MouseFilterEnum.Ignore };
        probe.AddThemeFontSizeOverride("font_size", fontSize);
        AddChild(probe);
        var font = probe.GetThemeFont("font");
        var size = font.GetMultilineStringSize(text, HorizontalAlignment.Left, width, fontSize);
        probe.QueueFree();
        return MathF.Ceiling(size.Y);
    }

    private static void HideScrollbar(ScrollContainer scroll)
    {
        var bar = scroll.GetVScrollBar();
        foreach (var state in new[] { "scroll", "grabber", "grabber_highlight", "grabber_pressed" })
            bar.AddThemeStyleboxOverride(state, PanelGfx.EmptyStyle());
    }

    private static StyleBoxFlat CreateStyle()
    {
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.11f, 0.96f),
            BorderColor = new Color(0.62f, 0.55f, 0.36f, 0.95f),
        };

        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(6);
        return style;
    }
}
