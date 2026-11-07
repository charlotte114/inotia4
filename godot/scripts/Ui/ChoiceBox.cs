using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using InotiaStory.Domain.Story;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 选项面板。剧情里的 <c>choice</c> 演出项把提示语、一段描述与候选一起给出，
/// 玩家点一项或按方向键选中后回车，选中的值交给剧本去查落点。
///
/// 用真按钮而不是自绘列表：这样键盘焦点、鼠标悬停、按下反馈都由 Godot 处理，
/// 手柄与触屏也能直接用。选项多、描述长的时候不撑出屏幕——描述与列表各自带视口，
/// 超出的部分滚动（原版 <c>choice-layout.ts</c> 用同一套上限）。
/// </summary>
public partial class ChoiceBox : Control
{
    /// <summary>描述视口的最大高度（原版 <c>descriptionView=44</c>，按界面 1.2 倍取整）。</summary>
    private const float DescriptionMaxHeight = 53f;

    /// <summary>无头验证时直接取第一项。</summary>
    public bool AutoPick { get; set; }

    private PanelContainer _panel = null!;
    private VBoxContainer _options = null!;
    private ScrollContainer _optionsScroll = null!;
    private ScrollContainer _descriptionScroll = null!;
    private RichTextLabel _description = null!;
    private RichTextLabel _prompt = null!;
    private TaskCompletionSource<string>? _picked;

    public override void _Ready()
    {
        // 同 QuestPopup：只设锚点的话控件 rect 是 (0,0)+(0,0)，面板会被摆到屏幕外。
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        _panel = new PanelContainer { Name = "Panel" };
        _panel.AddThemeStyleboxOverride("panel", CreateStyle());
        AddChild(_panel);

        var margin = new MarginContainer();
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            margin.AddThemeConstantOverride(side, 20);
        _panel.AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 12);
        margin.AddChild(column);

        // 提示文字带 $A/$B 颜色码，用 RichTextLabel 才能解析；Label 会显示原始标记。
        _prompt = new RichTextLabel
        {
            Name = "Prompt",
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(420f, 0f),
        };
        _prompt.AddThemeFontSizeOverride("normal_font_size", 17);
        column.AddChild(_prompt);

        // 描述：原版在提示语下面单独一块，视口只有 44 高，超出滚动。
        _descriptionScroll = new ScrollContainer
        {
            Name = "DescriptionScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(420f, 0f),
        };
        _description = new RichTextLabel
        {
            Name = "Description",
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _description.AddThemeFontSizeOverride("normal_font_size", 15);
        _description.AddThemeColorOverride("default_color", new Color(0.78f, 0.78f, 0.76f));
        _descriptionScroll.AddChild(_description);
        column.AddChild(_descriptionScroll);

        _optionsScroll = new ScrollContainer
        {
            Name = "OptionScroll",
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(420f, 0f),
        };
        _options = new VBoxContainer { Name = "Options", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _options.AddThemeConstantOverride("separation", 8);
        _optionsScroll.AddChild(_options);
        column.AddChild(_optionsScroll);

        Visible = false;
    }

    /// <summary>
    /// 显示一组选项并等玩家选一个，返回选项的值。
    /// <paramref name="description"/> 是选项上方那段说明（原版 <c>choice(action.prompt, options, action.description)</c>）。
    /// </summary>
    public async Task<string> AskAsync(string prompt, IReadOnlyList<(string Label, string Value)> options,
        string description = "")
    {
        if (options.Count == 0) return string.Empty;

        if (AutoPick)
        {
            Visible = false;
            return options[0].Value;
        }

        Reset();
        _prompt.Text = StoryText.Bbcode(prompt);

        var hasDescription = !string.IsNullOrEmpty(description);
        _descriptionScroll.Visible = hasDescription;
        _description.Text = hasDescription ? StoryText.Bbcode(description) : string.Empty;

        foreach (var (label, value) in options)
        {
            var button = new Button
            {
                Text = StoryText.Plain(label),
                CustomMinimumSize = new Vector2(420f, 34f),
            };
            button.AddThemeFontSizeOverride("font_size", 16);

            var picked = value;
            // 原版选项按钮也是 v.button：按下先发 select，再交回选项（formal-ui-scene 的 choice 行）。
            button.Pressed += () =>
            {
                PanelGfx.Select();
                Settle(picked);
            };
            _options.AddChild(button);
        }

        // 面板跟着内容长，居中显示。
        Callable.From(FitViewport).CallDeferred();

        Visible = true;
        _picked = new TaskCompletionSource<string>();

        if (_options.GetChildCount() > 0 && _options.GetChild(0) is Button first) first.GrabFocus();

        return await _picked.Task;
    }

    /// <summary>
    /// 量完内容再把两个视口收紧，并把面板夹进画面的上下边界：
    /// 描述最多 53 高、选项列表按「面板最高 600（顶边 20、底边 620）」扣掉其余部分，
    /// 其余滚动（原版 <c>choice-layout.ts</c> 的 <c>topLimit</c>／<c>bottom</c>）。
    /// 必须在按钮与文字都进树之后再量，否则拿到的是 0。
    /// </summary>
    private void FitViewport()
    {
        if (_descriptionScroll.Visible)
        {
            // RichTextLabel 刚设完文本时可能还没排过版，get_content_height 会给出 0：
            // 这时按「每行约 28 字、行高 22」估一个高度，别把描述压成 0 高看不见。
            var textHeight = (float)_description.GetContentHeight();
            if (textHeight <= 0) textHeight = EstimateHeight(_description.Text);
            _descriptionScroll.CustomMinimumSize = new Vector2(420f, Mathf.Min(textHeight, DescriptionMaxHeight));
        }

        // 先按内容全放，量出面板的自然高度。
        var listHeight = _options.GetCombinedMinimumSize().Y;
        _optionsScroll.CustomMinimumSize = new Vector2(420f, listHeight);

        // 超界就把多出来的部分从选项列表里扣掉——面板整体不许越过底边与顶边，
        // 最少留一行，其余靠滚动看。原版是让面板顶到上限后在列表里扣同一笔。
        var overflow = _panel.GetCombinedMinimumSize().Y - ChoiceGeometry.MaxPanelHeight;
        if (overflow > 0f)
            _optionsScroll.CustomMinimumSize = new Vector2(420f,
                ChoiceGeometry.ListViewport(listHeight - overflow, listHeight, OptionHeight()));

        Recenter();
    }

    /// <summary>一行选项的高度：按第一颗按钮量，量不到就用构造时的最小值。</summary>
    private float OptionHeight() =>
        _options.GetChildCount() > 0 && _options.GetChild(0) is Control first
            ? first.GetCombinedMinimumSize().Y
            : 34f;

    /// <summary>
    /// 描述还量不出高度时的估值：420 宽、15 号字一行约 28 个汉字，行高按 22 算。
    /// 只是给视口一个不至于看不见的初始高度，下一帧量准了会自己改回来。
    /// </summary>
    private static float EstimateHeight(string text)
    {
        if (text.Length == 0) return 0f;
        var lines = 0;
        foreach (var paragraph in text.Split('\n'))
            lines += System.Math.Max(1, (paragraph.Length + 27) / 28);
        return lines * 22f;
    }

    private void Settle(string value)
    {
        Visible = false;
        var pending = _picked;
        _picked = null;
        pending?.TrySetResult(value);
    }

    private void Reset()
    {
        // 同帧打开下一组选项时，旧按钮必须先离树，焦点才能交给新列表第一项。
        PanelGfx.Clear(_options);
    }

    /// <summary>
    /// 按内容尺寸重新居中：选项数量不一，固定尺寸会留一大片空白。
    /// 顶边夹在 [20, 620-高] 之间，面板再长也不会跑出画面（原版 <c>topLimit</c>／<c>bottom</c>）。
    /// </summary>
    private void Recenter()
    {
        var screen = GetViewportRect().Size;
        var size = _panel.GetCombinedMinimumSize();
        _panel.Size = size;
        _panel.Position = new Vector2(
            (screen.X - size.X) / 2f,
            ChoiceGeometry.CenteredTop(size.Y, screen.Y));
    }

    private static StyleBoxFlat CreateStyle()
    {
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.11f, 0.95f),
            BorderColor = new Color(0.62f, 0.55f, 0.36f, 0.95f),
        };

        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(6);
        return style;
    }
}
