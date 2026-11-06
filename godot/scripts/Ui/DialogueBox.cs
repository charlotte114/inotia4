using System.Threading.Tasks;
using Godot;
using InotiaStory.Domain.Story;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 对话框。两种呈现方式对应内容里的两种 <c>presentation</c>：
/// <list type="bullet">
/// <item><c>screen</c>：全屏叙述，黑底居中，用于开场、旁白；</item>
/// <item>其它（默认）：底部对话框，带说话人名字。</item>
/// </list>
/// 点击或空格继续——原版是「按一下出一句」，不做自动播放，免得还没读完就跳走。
/// </summary>
public partial class DialogueBox : Control
{
    private const int BoxTextSize = 18;
    private const int ScreenTextSize = 28;
    private const int SpeakerSize = 15;

    /// <summary>无头验证时自动翻页：不等输入，也不等动画。</summary>
    public bool AutoAdvance { get; set; }

    private Panel _panel = null!;
    private VBoxContainer _column = null!;
    private Label _speaker = null!;
    private RichTextLabel _text = null!;
    private Label _hint = null!;
    private TaskCompletionSource<bool>? _advance;
    private Tween? _blink;

    /// <summary>这一句已经打出来的可见字数；控制码零宽，不计入。</summary>
    private readonly TypeProgress _typed = new();

    /// <summary>还在逐字显示：这时按键是「补全这一页」，不是翻页。</summary>
    private bool _typing;

    public override void _Ready()
    {
        // 原版是「点画面任意处翻页」。这里整块都不吃鼠标（Panel/RichTextLabel 默认是
        // MouseFilter.Stop，点在框上事件就到不了 _UnhandledInput，翻不了页），
        // 所以框本身只负责画，翻页统一由 _UnhandledInput 收。
        MouseFilter = MouseFilterEnum.Ignore;

        _panel = new Panel { Name = "Panel", MouseFilter = MouseFilterEnum.Ignore };
        _panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _panel.AddThemeStyleboxOverride("panel", CreateStyle());
        AddChild(_panel);

        var margin = new MarginContainer { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            margin.AddThemeConstantOverride(side, 18);
        AddChild(margin);

        _column = new VBoxContainer { Name = "Column", MouseFilter = MouseFilterEnum.Ignore };
        _column.AddThemeConstantOverride("separation", 6);
        margin.AddChild(_column);

        _speaker = new Label
        {
            Name = "Speaker", Visible = false, Text = string.Empty, MouseFilter = MouseFilterEnum.Ignore,
        };
        _speaker.AddThemeFontSizeOverride("font_size", SpeakerSize);
        _speaker.AddThemeColorOverride("font_color", new Color(1f, 0.84f, 0.45f));
        _column.AddChild(_speaker);

        _text = new RichTextLabel
        {
            Name = "Text",
            BbcodeEnabled = true,
            ScrollActive = false,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Text = string.Empty,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _text.AddThemeColorOverride("default_color", new Color(0.96f, 0.95f, 0.92f));
        _column.AddChild(_text);

        _hint = new Label
        {
            Name = "Hint",
            Text = "▼",
            HorizontalAlignment = HorizontalAlignment.Right,
            SizeFlagsVertical = SizeFlags.ShrinkEnd,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _hint.AddThemeFontSizeOverride("font_size", 14);
        _hint.AddThemeColorOverride("font_color", new Color(0.8f, 0.8f, 0.8f));
        _column.AddChild(_hint);

        ApplyLayout(false);
        Visible = false;
    }

    /// <summary>显示一句台词并等玩家翻页。</summary>
    public async Task ShowAsync(string speaker, string text, bool screen = false)
    {
        ApplyLayout(screen);

        Visible = true;
        _speaker.Visible = !screen && speaker.Length > 0;
        _speaker.Text = speaker;

        var body = StoryText.Bbcode(text);
        _text.Text = screen ? $"[center]{body}[/center]" : body;

        // 逐字从头开始。可见字数由 RichTextLabel 自己数（控制码零宽，正好对上原版
        // typedLength 的口径），这里只负责按节奏推进。
        _typed.Reset();
        _typing = !AutoAdvance && _text.Text.Length > 0;
        _text.VisibleCharacters = _typing ? 0 : -1;

        StartBlink();

        if (AutoAdvance) return;

        _advance = new TaskCompletionSource<bool>();
        await _advance.Task;
    }

    /// <summary>
    /// 逐字显示（原版 <c>GameUI.tick</c>）：每 24 毫秒出 2 个字，余数留到下一次。
    /// 控制码和显式换行不占进度，所以数的是 RichTextLabel 的可见字数。
    /// </summary>
    public override void _Process(double delta)
    {
        if (!_typing || !Visible) return;

        var total = _text.GetTotalCharacterCount();
        // 刚设完文本的那一帧可能还没解析出字数：先不退化成「整句直接出现」。
        if (total <= 0) return;
        if (_typed.Revealed >= total)
        {
            _typing = false;
            _text.VisibleCharacters = -1;
            return;
        }

        if (_typed.Advance(delta * 1000.0, total) <= 0) return;

        _text.VisibleCharacters = _typed.Revealed;
        if (_typed.Revealed >= total) _typing = false;
    }

    /// <summary>把这一句一次性补全；返回 true 表示刚才还在打字（这次输入被吃掉了）。</summary>
    private bool CompleteTyping()
    {
        if (!_typing) return false;
        _typing = false;
        _typed.Complete(_text.GetTotalCharacterCount());
        _text.VisibleCharacters = -1;
        return true;
    }

    public void Close()
    {
        Visible = false;
        _typing = false;
        StopBlink();
    }

    /// <summary>
    /// 跳过：当前这一句立刻翻过去。原版 <c>GameUI.skipDialogue()</c> 把 pending 一次
    /// resolve，对白的分页循环因此直接跳出；后续对白显不显示由导演的跳过状态决定。
    /// </summary>
    public void Skip()
    {
        CompleteTyping();
        if (_advance is null) return;
        var pending = _advance;
        _advance = null;
        pending.TrySetResult(true);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_advance is null || !Visible) return;

        var advance = @event switch
        {
            InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } => true,
            InputEventKey { Pressed: true, Keycode: Key.Space or Key.Enter or Key.Z } => true,
            _ => false,
        };

        if (!advance) return;

        GetViewport().SetInputAsHandled();
        // 还在逐字显示：这一下只把整句补全（原版 advance 的第一次按键）。
        if (CompleteTyping()) return;
        var pending = _advance;
        _advance = null;
        pending.TrySetResult(true);
    }

    /// <summary>全屏叙述与底部对话框只差锚点和一点字号，切换时统一在这里改。</summary>
    private void ApplyLayout(bool screen)
    {
        _panel.Visible = !screen;
        _hint.Visible = !screen;
        _column.Alignment = screen ? BoxContainer.AlignmentMode.Center : BoxContainer.AlignmentMode.Begin;
        _text.AddThemeFontSizeOverride("normal_font_size", screen ? ScreenTextSize : BoxTextSize);

        // 全屏叙述：正文按内容收缩、由 VBox 在整屏里居中（原版把这几行画在 y=320 上下居中）。
        // 底部对话框则让正文撑满剩余高度，从框顶往下排。
        _text.FitContent = screen;
        _text.SizeFlagsVertical = screen ? SizeFlags.ShrinkCenter : SizeFlags.ExpandFill;

        if (screen)
        {
            // 原版 textBox：x = 安全边 + 60、宽 = 可用宽 - 120。
            SetAnchorsPreset(LayoutPreset.FullRect);
            OffsetLeft = 60f;
            OffsetRight = -60f;
            OffsetTop = 0f;
            OffsetBottom = 0f;
            return;
        }

        SetAnchorsPreset(LayoutPreset.BottomWide);
        OffsetLeft = 56f;
        OffsetRight = -56f;
        OffsetTop = -176f;
        OffsetBottom = -32f;
    }

    private void StartBlink()
    {
        StopBlink();
        _hint.Modulate = new Color(1f, 1f, 1f, 1f);
        _blink = CreateTween().SetLoops();
        _blink.TweenProperty(_hint, "modulate:a", 0.25f, 0.6f);
        _blink.TweenProperty(_hint, "modulate:a", 1f, 0.6f);
    }

    private void StopBlink()
    {
        _blink?.Kill();
        _blink = null;
    }

    private static StyleBoxFlat CreateStyle()
    {
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.07f, 0.10f, 0.88f),
            BorderColor = new Color(0.62f, 0.55f, 0.36f, 0.9f),
            ContentMarginLeft = 0f,
            ContentMarginTop = 0f,
            ContentMarginRight = 0f,
            ContentMarginBottom = 0f,
        };

        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(6);
        return style;
    }
}
