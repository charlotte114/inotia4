using System;
using Godot;
using InotiaStory.Domain.Content;

namespace InotiaStory.Ui;

/// <summary>
/// 剧情跳过按钮。原版 <c>formal-ui-scene</c> 在右上角摆一枚 136×62 的图钮
/// （<c>control-skin.json</c> 的 <c>skip</c>／<c>skip-pressed</c>，按下图走叠加混合），
/// 点一下让这段对白整段走完。
/// </summary>
public partial class SkipButton : Control
{
    /// <summary>
    /// 原版落在 800×480 逻辑稿的 (right-168, 16, 136, 62)。Godot 视口 960×640 是同一张稿的
    /// 1.2 倍，尺寸与边距一起放大，保持右上角的相对位置与视觉比例。
    /// </summary>
    private const float Art = 1.2f;
    private const float Width = 136f * Art;
    private const float Height = 62f * Art;
    private const float RightMargin = 32f * Art;
    private const float TopMargin = 16f * Art;

    public event Action? Pressed;

    private TextureRect? _highlight;
    private Button _hit = null!;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.TopRight);
        OffsetLeft = -(Width + RightMargin);
        OffsetRight = -RightMargin;
        OffsetTop = TopMargin;
        OffsetBottom = TopMargin + Height;
    }

    /// <summary>装素材并接好点击。图缺失时按钮仍然可点，命中区与位置照旧。</summary>
    public void Setup(ControlSkinCatalog? skin, Func<string, Texture2D?> texture)
    {
        PanelGfx.Image(texture, skin?.Asset("skip"), 0f, 0f, Width, Height, this);

        _highlight = PanelGfx.Image(texture, skin?.Asset("skip-pressed"), 0f, 0f, Width, Height, this);
        if (_highlight is not null)
        {
            _highlight.Visible = false;
            _highlight.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
            _highlight.MouseFilter = MouseFilterEnum.Ignore;
        }

        _hit = new Button
        {
            Name = "Hit",
            Flat = true,
            FocusMode = FocusModeEnum.None,
        };
        _hit.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _hit.ButtonDown += () => { if (_highlight is not null) _highlight.Visible = true; };
        _hit.ButtonUp += () => { if (_highlight is not null) _highlight.Visible = false; };
        _hit.MouseExited += () => { if (_highlight is not null) _highlight.Visible = false; };
        _hit.Pressed += () =>
        {
            // 原版跳过钮也是 v.button：按下先发 select，再交给导演跳过。
            PanelGfx.Select();
            Pressed?.Invoke();
        };
        AddChild(_hit);

        Visible = false;
    }
}
