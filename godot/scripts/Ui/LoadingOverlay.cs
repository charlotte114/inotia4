using Godot;

namespace InotiaStory.Ui;

/// <summary>
/// 加载页（原版 formal-ui-scene 里 <c>ui.loadingState</c> 的那块模态层）：
/// 全屏黑幕 + 一行说明文字 + 560×5 的进度条，可选的「重新加载」与「返回主菜单」按钮。
/// 坐标按原版 960×640 设计稿：文字 (480,476) 居中，进度条 (200,531)，
/// 轨道色 <c>0xeee2cc</c> 30%，填充色 <c>0xe2c88d</c>。
/// </summary>
public sealed partial class LoadingOverlay : Control
{
    private readonly Label _label;
    private readonly ColorRect _track;
    private readonly ColorRect _fill;

    public LoadingOverlay()
    {
        Name = "Loading";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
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
        _label.Text = label;
        SetProgress(progress);
        Visible = true;
    }

    public void SetProgress(float progress)
    {
        var clamped = Mathf.Clamp(progress, 0f, 1f);
        // 原版 v.rect(200,531,560*progress,5,…)：填充宽度按进度走，位置不动。
        _fill.Size = new Vector2(560f * clamped, 5f);
    }

    /// <summary>当前说明文字；自检用它核对「写进去的那句」确实落到了界面上。</summary>
    public string Label => _label.Text;

    /// <summary>当前进度（由填充宽度反推）；自检用它核对进度只向前。</summary>
    public float Progress => _fill.Size.X / 560f;

    public void HideOverlay() => Visible = false;
}
