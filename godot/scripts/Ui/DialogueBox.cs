using System;
using System.Collections.Generic;
using System.Linq;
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

    /// <summary>立绘高度（原版 <c>v.image(file, x, 606, undefined, 516)</c>：只给高，宽按原图比例）。</summary>
    private const float PortraitHeight = 516f;

    /// <summary>立绘底边（原版 606）：压在对话框下缘之上一点。</summary>
    private const float PortraitBottom = 606f;

    /// <summary>左右安全边（原版 <c>dialogueSafeEdges()</c> 的那条边）。</summary>
    private const float SideEdge = 56f;

    /// <summary>有立绘时正文让出的宽度：原版 <c>usable - 482</c> 与 <c>usable - 60</c> 之差。</summary>
    private const float PortraitGutter = 422f;

    /// <summary>无头验证时自动翻页：不等输入，也不等动画。</summary>
    public bool AutoAdvance { get; set; }

    private Panel _panel = null!;

    /// <summary>对白立绘。主人的画在左边、其他人的画在右边（原版 <c>actor === playerActor</c>）。</summary>
    private TextureRect _portrait = null!;

    private Func<string, Texture2D?>? _texture;

    /// <summary>这一句有没有立绘；有的话正文要让出 482 宽的一侧。</summary>
    private bool _hasPortrait;

    /// <summary>立绘在左（主角自己说话）还是在右。</summary>
    private bool _portraitLeft;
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

    /// <summary>当前这句的原文与呈现方式——切页要用到（控制码与全屏标记都在原文里）。</summary>
    private string _currentText = string.Empty;

    private bool _currentScreen;

    /// <summary>当前这句切出来的页（原版 <c>dialoguePages</c>）。</summary>
    private List<DialoguePage> _pages = [];

    private int _pageIndex;

    /// <summary>本页可打字的字符数；换行不算（原版 typedLength）。</summary>
    private int _pageTypedLength;

    /// <summary>「已打出多少字」→「控件该显示多少个字符」的对照，换行占控件一格。</summary>
    private int[] _typedToVisible = [0];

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

        // 立绘压在背景板之上、正文之下（原版先画黑条与边框，再画立绘，最后画正文）。
        _portrait = new TextureRect
        {
            Name = "Portrait",
            Visible = false,
            // 对话框本体只有屏幕底部那一条（BottomWide + 176 高），立绘却是按整屏排的
            // （底边 606、高 516）。TopLevel 让它不吃父节点的变换，坐标直接按视口算。
            TopLevel = true,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_portrait);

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

    /// <summary>自检用：按给定路径摆一次立绘（走真实那条路，含取图失败的回退）。</summary>
    internal void DebugPortrait(string? path, bool left) => SetPortrait(path, left);

    /// <summary>自检用：立绘画出来没有。</summary>
    internal bool PortraitVisible => _portrait is { Visible: true };

    /// <summary>自检用：立绘落在屏幕上的矩形（TopLevel，所以是视口坐标）。</summary>
    internal Rect2 PortraitBounds => _portrait.GetGlobalRect();

    /// <summary>注入贴图取值函数（立绘按路径取图；取不到就不画，原版也是 <c>portraits[key] ?? undefined</c>）。</summary>
    public DialogueBox Texture(Func<string, Texture2D?> texture)
    {
        _texture = texture;
        return this;
    }

    /// <summary>
    /// 显示一句台词并等玩家翻页。长句按对话框的实际宽高切页（原版 <c>dialoguePages</c>）：
    /// 按键先把当前页打完，再按翻到下一页，翻完最后一页这一句才结束。
    /// </summary>
    public async Task ShowAsync(string speaker, string text, bool screen = false,
        string? portraitPath = null, bool portraitLeft = false)
    {
        // 全屏叙述不画立绘（原版只在 <c>presentation !== 'screen'</c> 的那条分支里画）。
        SetPortrait(screen ? null : portraitPath, portraitLeft);
        ApplyLayout(screen);

        Visible = true;
        _speaker.Visible = !screen && speaker.Length > 0;
        _speaker.Text = speaker;
        _currentText = text;
        _currentScreen = screen;

        // 无头流程不分页：整句一次画完，免得每句都要按好几次。
        if (AutoAdvance)
        {
            var full = StoryText.Bbcode(text);
            _text.Text = screen ? $"[center]{full}[/center]" : full;
            _text.VisibleCharacters = -1;
            _pages = [];
            _typing = false;
            StartBlink();
            return;
        }

        // 版面要先排出来才知道正文有多大：等一帧让 VBox 分配完，再量宽度与行数。
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Paginate(screen);
        ShowPage(0);

        StartBlink();

        _advance = new TaskCompletionSource<bool>();
        await _advance.Task;
    }

    /// <summary>
    /// 自检用：按当前版面把一句话切页，并把手里的宽度与行数一并交出来。
    /// 与真实流程走同一个 <see cref="Paginate"/>，不另写一套。
    /// </summary>
    public async Task<(List<DialoguePage> Pages, float Width, int Lines)> PaginateForCheck(
        string text, bool screen = false)
    {
        // 自检只看分页，不带立绘：上一句留下的让位不能影响这里量到的宽度。
        _hasPortrait = false;
        _portraitLeft = false;
        if (_portrait is not null) _portrait.Visible = false;
        ApplyLayout(screen);
        Visible = true;
        _currentText = text;
        _currentScreen = screen;
        // 与真实流程一样先让 VBox 排完，否则量到的是 0×0 的旧尺寸。
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Paginate(screen);
        return (_pages, _checkWidth, _checkLines);
    }

    /// <summary>上一次切页用的宽度与行数（自检读）。</summary>
    private float _checkWidth;

    private int _checkLines;

    /// <summary>自检读：每一页在控件里实际排出来的行数。</summary>
    public IReadOnlyList<int> LastPageLines => _lastPageLines;

    private List<int> _lastPageLines = [];

    /// <summary>把这一句按当前正文区的宽高切页。</summary>
    private void Paginate(bool screen)
    {
        var size = screen ? ScreenTextSize : BoxTextSize;
        var font = _text.GetThemeFont("normal_font") ?? ThemeDB.FallbackFont;
        var lineHeight = Mathf.Max(1f, font.GetHeight(size));

        // 正文区可能还没分配好（首帧极少数情况）：退回按版面常量估的值。
        var width = _text.Size.X > 8f ? _text.Size.X - 4f : (screen ? 836f : 808f);
        // 全屏叙述用的是 FitContent，高度随文字变化，不能拿来算行数——原版固定 4 行。
        var lines = screen
            ? 4
            : Mathf.Max(1, Mathf.FloorToInt(_text.Size.Y / lineHeight));

        _checkWidth = Mathf.Max(1f, width);
        _checkLines = lines;
        float Measure(string value) => font.GetStringSize(value, HorizontalAlignment.Left, -1, size).X;
        _pages = DialoguePager.Pages(_currentText, _checkWidth, lines, Measure);
        if (_pages.Count == 0) _pages = [new DialoguePage(_currentText, _currentText.Length)];

        // 每页按同一个字宽量一遍行数：超过可用行数就会被裁掉，自检据此判定。
        _lastPageLines = _pages
            .Select(page => DialoguePager.WrapText(DialoguePager.VisibleIndex(page.Text).Text, _checkWidth, Measure).Count)
            .ToList();
    }

    /// <summary>显示第 <paramref name="index"/> 页，逐字重新开始。</summary>
    private void ShowPage(int index)
    {
        _pageIndex = index;
        var page = _pages[index];

        var body = StoryText.Bbcode(page.Text);
        _text.Text = _currentScreen ? $"[center]{body}[/center]" : body;

        _typedToVisible = DialoguePager.TypedToVisibleMap(page.Text);
        _pageTypedLength = _typedToVisible.Length - 1;

        _typed.Reset();
        _typing = _pageTypedLength > 0;
        _text.VisibleCharacters = _typing ? 0 : -1;
    }

    /// <summary>
    /// 逐字显示（原版 <c>GameUI.tick</c>）：每 24 毫秒出 2 个字，余数留到下一次。
    /// 控制码和显式换行不占进度，所以数的是 RichTextLabel 的可见字数。
    /// </summary>
    public override void _Process(double delta)
    {
        if (!_typing || !Visible) return;

        var total = _pageTypedLength;
        if (total <= 0)
        {
            _typing = false;
            _text.VisibleCharacters = -1;
            return;
        }

        if (_typed.Advance(delta * 1000.0, total) <= 0) return;

        _text.VisibleCharacters = _typedToVisible[Math.Min(_typed.Revealed, total)];
        if (_typed.Revealed >= total) _typing = false;
    }

    /// <summary>把这一句一次性补全；返回 true 表示刚才还在打字（这次输入被吃掉了）。</summary>
    private bool CompleteTyping()
    {
        if (!_typing) return false;
        _typing = false;
        _typed.Complete(_pageTypedLength);
        _text.VisibleCharacters = -1;
        return true;
    }

    public void Close()
    {
        Visible = false;
        _typing = false;
        StopBlink();
        if (_portrait is not null) _portrait.Visible = false;
        _hasPortrait = false;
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
        // 还在逐字显示：这一下只把本页补全（原版 advance 的第一次按键）。
        if (CompleteTyping()) return;

        // 还有下一页：翻过去重新逐字，不结束这一句。
        if (_pageIndex + 1 < _pages.Count)
        {
            ShowPage(_pageIndex + 1);
            return;
        }

        var pending = _advance;
        _advance = null;
        pending.TrySetResult(true);
    }

    /// <summary>全屏叙述与底部对话框只差锚点和一点字号，切换时统一在这里改。</summary>
    /// <summary>
    /// 摆立绘：高度固定 516、宽度按原图比例，底边压在 606，主人放左边左对齐、其他人放右边右对齐。
    /// 取不到图就当没有立绘（正文回到整宽），不抛错——旧档引用的立绘没了不该让整句对白演不下去。
    /// </summary>
    private void SetPortrait(string? path, bool left)
    {
        _portraitLeft = left;
        _hasPortrait = false;
        if (_portrait is null) return;

        Texture2D? image = null;
        if (path is not null && _texture is not null)
        {
            // 贴图缺失时 TextureCache 可能直接抛；立绘没有就没有，不该让整句对白演不下去。
            try { image = _texture(path); }
            catch { image = null; }
        }

        if (image is null || image.GetHeight() <= 0)
        {
            _portrait.Visible = false;
            return;
        }

        var width = PortraitHeight * image.GetWidth() / image.GetHeight();
        var screenWidth = GetViewportRect().Size.X;
        _portrait.Texture = image;
        _portrait.Size = new Vector2(width, PortraitHeight);
        _portrait.Position = new Vector2(
            left ? SideEdge : screenWidth - SideEdge - width,
            PortraitBottom - PortraitHeight);
        _portrait.Visible = true;
        _hasPortrait = true;
    }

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

        // 有立绘时正文让开它占的那一侧（原版 textBox：有立绘时宽度少 482、主角在左时再右移 452）。
        var gutter = _hasPortrait ? PortraitGutter : 0f;
        SetAnchorsPreset(LayoutPreset.BottomWide);
        OffsetLeft = SideEdge + (_portraitLeft ? gutter : 0f);
        OffsetRight = -(SideEdge + (_portraitLeft ? 0f : gutter));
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
