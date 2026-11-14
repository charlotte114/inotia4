using Godot;

namespace Inotia4.Ui;

/// <summary>
/// 加载页（原版 formal-ui-scene 里 <c>ui.loadingState</c> 的那块模态层）：
/// 全屏黑幕 + 一行说明文字 + 560×5 的进度条，可选的「重新加载」与「返回主菜单」按钮。
/// 坐标按原版 960×640 设计稿：文字 (480,476) 居中，进度条 (200,531)，
/// 轨道色 <c>0xeee2cc</c> 30%，填充色 <c>0xe2c88d</c>。
/// </summary>
public sealed partial class LoadingOverlay : Control
{
    /// <summary>填充宽度按 960×640 设计稿：轨道 560 像素宽。</summary>
    private const float TrackWidth = 560f;

    /// <summary>进度缓动的跟随速度：越大越跟手（每帧向目标靠拢 1-e^{-k·dt}）。</summary>
    private const float ProgressEaseSharpness = 10f;

    /// <summary>差值小到这个程度就直接落到目标值，免得尾巴上一直算不完。</summary>
    private const float ProgressSnapThreshold = 0.002f;

    /// <summary>收尾淡出时长。原版没有淡出（黑幕直接消失），这里是表现层自己的主意。</summary>
    private const float FadeOutSeconds = 0.2f;

    private readonly Label _label;
    private readonly ColorRect _track;
    private readonly ColorRect _fill;

    /// <summary>收尾淡出用的补间；重复收起时先掐掉上一段，免得两个补间抢同一个 alpha。</summary>
    private Tween? _fade;

    /// <summary>写进去的进度（阶段给的档位，例如 0.66）。</summary>
    private float _target;

    /// <summary>真正画出来的进度（缓动后的值）。</summary>
    private float _displayed;

    public LoadingOverlay()
    {
        Name = "Loading";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        // 只在进度还在追目标值时逐帧计算，停下就关掉，免得常驻一个空转的 _Process。
        SetProcess(false);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var background = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 1f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);

        _label = new Label
        {
            Position = new Vector2(480f - 410f, 476f),
            Size = new Vector2(820f, 30f),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = string.Empty,
        };
        _label.AddThemeFontSizeOverride("font_size", 22);
        _label.AddThemeColorOverride("font_color", new Color("f3deb0"));
        AddChild(_label);

        // 原版文字按 setOrigin(.5,0) 摆在 x=480；进度条是同一个 y 基准下的两条矩形。
        _track = new ColorRect
        {
            Position = new Vector2(200f, 531f),
            Size = new Vector2(560f, 5f),
            Color = new Color(0xee / 255f, 0xe2 / 255f, 0xcc / 255f, 0.3f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_track);

        _fill = new ColorRect
        {
            Position = new Vector2(200f, 531f),
            Size = new Vector2(0f, 5f),
            Color = new Color(0xe2 / 255f, 0xc8 / 255f, 0x8d / 255f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_fill);
    }

    /// <summary>显示加载页；<paramref name="progress"/> 是 0..1 的进度（原版 loadingState.progress）。</summary>
    public void Show(string label, float progress = 0f)
    {
        // 还在淡出时又被叫出来（切图、--loadingshot）：先把上一段淡出掐掉，否则刚亮出来又被它藏回去。
        _fade?.Kill();
        _fade = null;
        _label.Text = label;

        if (!Visible)
        {
            // 刚亮出来时直接落到目标值：开局本来就该是 0.5（原版从半条起），
            // 不该先画一条空轨道再从 0 爬上来。
            _displayed = Mathf.Clamp(progress, 0f, 1f);
            _target = _displayed;
            ApplyFillWidth();
            Modulate = Colors.White;
            Visible = true;
            return;
        }

        SetProgress(progress);
    }

    /// <summary>
    /// 把进度定到 <paramref name="progress"/>。这里只写目标值，实际填充宽度由 <see cref="_Process"/>
    /// 逐帧靠拢——原版是每次拿到新档位就直接改矩形宽度，一档一跳。
    /// </summary>
    public void SetProgress(float progress)
    {
        _target = Mathf.Clamp(progress, 0f, 1f);
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        var factor = 1f - Mathf.Exp(-(float)delta * ProgressEaseSharpness);
        _displayed = Mathf.Lerp(_displayed, _target, factor);
        if (Mathf.Abs(_target - _displayed) <= ProgressSnapThreshold) _displayed = _target;

        ApplyFillWidth();
        if (Mathf.IsEqualApprox(_displayed, _target)) SetProcess(false);
    }

    /// <summary>画出来的值还没追上目标：加载那边据此决定要不要多让几帧给它滑完。</summary>
    public bool Settling => !Mathf.IsEqualApprox(_displayed, _target);

    /// <summary>收起指令已下（淡出中，或已经不可见）；自检用它核对「加载结束后确实收了」。</summary>
    public bool Dismissing => _fade is not null || !Visible;

    /// <summary>原版 v.rect(200,531,560*progress,5,…)：填充宽度按进度走，位置不动。</summary>
    private void ApplyFillWidth() => _fill.Size = new Vector2(TrackWidth * _displayed, 5f);

    /// <summary>当前说明文字；自检用它核对「写进去的那句」确实落到了界面上。</summary>
    public string Label => _label.Text;

    /// <summary>当前进度（由填充宽度反推，是画出来的值）；自检用它核对进度只向前。</summary>
    public float Progress => _fill.Size.X / TrackWidth;

    /// <summary>
    /// 收起加载页：0.2 秒淡出，淡完才真正不可见。
    ///
    /// 淡出期间进度条还在往 1 滑（<see cref="_Process"/> 没停），所以最后那 3% 是画完再消失的，
    /// 不是像以前那样停在 97% 直接闪没。这一层全程 忽略鼠标（<see cref="MouseFilterEnum.Ignore"/>），
    /// 淡出时玩家已经能操作角色，不用担心吃输入。
    /// </summary>
    public void HideOverlay()
    {
        _fade?.Kill();
        Modulate = Colors.White;
        _fade = CreateTween();
        _fade.TweenProperty(this, "modulate:a", 0f, FadeOutSeconds);
        _fade.TweenCallback(Callable.From(CompleteFade));
    }

    /// <summary>跳过淡出、立刻收起。<c>--loadcheck</c> 在同一帧里核对「加载页已收起」，用它结算淡出。</summary>
    public void CompleteFade()
    {
        _fade?.Kill();
        _fade = null;
        Visible = false;
        Modulate = Colors.White;
    }
}
