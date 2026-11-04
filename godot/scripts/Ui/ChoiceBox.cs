using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using InotiaStory.Domain.Story;

namespace InotiaStory.Ui;

/// <summary>
/// 选项面板。剧情里的 <c>choice</c> 演出项把提示语与候选一起给出，
/// 玩家点一项或按方向键选中后回车，选中的值交给剧本去查落点。
///
/// 用真按钮而不是自绘列表：这样键盘焦点、鼠标悬停、按下反馈都由 Godot 处理，
/// 手柄与触屏也能直接用。
/// </summary>
public partial class ChoiceBox : Control
{
    /// <summary>无头验证时直接取第一项。</summary>
    public bool AutoPick { get; set; }

    private PanelContainer _panel = null!;
    private VBoxContainer _options = null!;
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

        _options = new VBoxContainer { Name = "Options" };
        _options.AddThemeConstantOverride("separation", 8);
        column.AddChild(_options);

        Visible = false;
    }

    /// <summary>显示一组选项并等玩家选一个，返回选项的值。</summary>
    public async Task<string> AskAsync(string prompt, IReadOnlyList<(string Label, string Value)> options)
    {
        if (options.Count == 0) return string.Empty;

        if (AutoPick)
        {
            Visible = false;
            return options[0].Value;
        }

        Reset();
        _prompt.Text = StoryText.Bbcode(prompt);

        foreach (var (label, value) in options)
        {
            var button = new Button
            {
                Text = StoryText.Plain(label),
                CustomMinimumSize = new Vector2(420f, 34f),
            };
            button.AddThemeFontSizeOverride("font_size", 16);

            var picked = value;
            button.Pressed += () => Settle(picked);
            _options.AddChild(button);
        }

        // 面板跟着内容长，居中显示。
        Callable.From(Recenter).CallDeferred();

        Visible = true;
        _picked = new TaskCompletionSource<string>();

        if (_options.GetChildCount() > 0 && _options.GetChild(0) is Button first) first.GrabFocus();

        return await _picked.Task;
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

    /// <summary>按内容尺寸重新居中：选项数量不一，固定尺寸会留一大片空白。</summary>
    private void Recenter()
    {
        var size = _panel.GetCombinedMinimumSize();
        _panel.Size = size;
        _panel.Position = (GetViewportRect().Size - size) / 2f;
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
