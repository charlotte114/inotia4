using System;
using Godot;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

/// <summary>
/// 屏幕顶部中间的地名／交互对象名横幅（原版 整文件）。
///
/// 进图先报一次地图名：淡入 150 毫秒、停 2 秒、淡出 400 毫秒；
/// 贴到可交互对象（商人、宝箱、泉水、任务目标）时换成对象名，走开立刻收起；
/// 输入被流程接管（菜单开着、剧情演出中）时整条暂停，恢复后接着往下走。
///
/// 位置与尺寸照原版：宽 <c>min(480, 视口宽 × 0.6)</c>、高 34、水平居中、顶边 24。
/// 居中靠锚点（<see cref="LayoutPreset.CenterTop"/>）跟着视口走，不用原版那个按画布尺寸重排的 <c>layout()</c>。
///
/// 唯一的偏差是底衬（那层黑色影子）：原版恒为 480×34 铺满名条，短名字也压掉半屏，
/// 会和左上角的 HUD 文字叠在一起；这里按文字宽度收窄（见 <see cref="NameBannerRules"/>），
/// 名条自己的位置与宽度不动，文字仍然居中。
/// </summary>
public sealed partial class NameBanner : Control
{
    /// <summary>淡入（原版 tween 150 毫秒）。</summary>
    public const float FadeInSeconds = 0.15f;

    /// <summary>停留（原版 delayedCall 2000 毫秒）。</summary>
    public const float HoldSeconds = 2f;

    /// <summary>淡出（原版 tween 400 毫秒）。</summary>
    public const float FadeOutSeconds = 0.4f;

    /// <summary>文字两侧的留白：量「文字有没有超出条宽」时要扣掉。</summary>
    private const float TextPadding = 32f;

    /// <summary>横幅顶边与尺寸（原版 960×640 稿：居中 480、顶边 24）。</summary>
    private const float BannerTop = 24f;
    private static readonly Vector2 BannerSize = new(480f, 34f);

    private enum Phase
    {
        Hidden,
        FadeIn,
        Hold,
        FadeOut,
    }

    private ColorRect _background = null!;
    private Label _label = null!;
    private bool _built;
    private string _mapName = string.Empty;
    /// <summary>还没报过地名；报过或被对象名顶掉之后为假（原版 <c>mapPending</c>）。</summary>
    private bool _mapPending = true;
    /// <summary>现在显示的是哪种：<c>"map"</c>、<c>"target"</c>，或空。</summary>
    private string? _kind;
    private bool _enabled;
    private Phase _phase = Phase.Hidden;
    private float _elapsed;

    public NameBanner()
    {
        Name = "NameBanner";
        // 水平居中、顶边 24。原版是 960×640 画布里的绝对坐标 (240, 24)；
        // 但手机横向比 3:2 宽（stretch/aspect=expand，视口会变成 1422×640 之类），
        // 写死 240 会让名条停在屏幕偏左的位置——实测在 2400×1080 的手机上
        // 名条中心落在画面 34% 处而不是正中。改用锚点，视口多宽都自己居中。
        SetAnchorsPreset(LayoutPreset.CenterTop);
        OffsetLeft = -BannerSize.X * 0.5f;
        OffsetRight = BannerSize.X * 0.5f;
        OffsetTop = BannerTop;
        OffsetBottom = BannerTop + BannerSize.Y;
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    /// <summary>横幅上的文字；没显示时是空串。</summary>
    public string Text => _built ? _label.Text : string.Empty;

    /// <summary>这一帧是否真的画在屏幕上（原版 <c>hud.setVisible(container, enabled &amp;&amp; kind !== null)</c>）。</summary>
    public bool Showing => Visible && _kind is not null;

    /// <summary>当前不透明度；自检里用来核对淡入淡出确实在走。</summary>
    public float Alpha => Modulate.A;

    /// <summary>文字现在的横向缩放；名字过长时按条宽等比缩小（自检用）。</summary>
    public float TextScale => _built ? _label.Scale.X : 1f;

    /// <summary>底衬的左上角与大小（名条局部坐标）。自检用来核对它确实贴着文字收窄。</summary>
    public (Vector2 Position, Vector2 Size) Backdrop => (_background.Position, _background.Size);

    public override void _Ready() => EnsureBuilt();

    /// <summary>
    /// 换图时调：记住新地图名，让「进图报一次」重新挂上。
    /// 原版每张图新建一份名条，这里共用一份，所以状态要在这里复位。
    /// </summary>
    public NameBanner Setup(string mapName)
    {
        EnsureBuilt();
        _mapName = mapName ?? string.Empty;
        _mapPending = true;
        _kind = null;
        _phase = Phase.Hidden;
        _elapsed = 0f;
        Visible = false;
        SetAlpha(1f);
        SetText(string.Empty);
        return this;
    }

    /// <summary>
    /// 每帧同步（原版 <c>nameBanner.sync(backgroundVisible, name)</c>）：
    /// 有对象名就显示对象名，走开收起；都没有才去报地名，且只报一次。
    /// </summary>
    public void Sync(bool enabled, string? targetName)
    {
        EnsureBuilt();
        _enabled = enabled;
        if (!enabled)
        {
            // 原版这里是暂停计时与补间，恢复后由下一帧重新判断显示什么。
            Visible = false;
            return;
        }

        if (targetName is not null)
        {
            if (_kind == "target" && _label.Text == targetName)
            {
                Visible = true;
                return;
            }

            CancelAnimation();
            _mapPending = false;
            _kind = "target";
            SetText(targetName);
            SetAlpha(1f);
            Visible = true;
            return;
        }

        if (_kind == "target")
        {
            _kind = null;
            Visible = false;
            return;
        }

        if (_mapPending)
        {
            _mapPending = false;
            _kind = "map";
            SetText(_mapName);
            SetAlpha(0f);
            _phase = Phase.FadeIn;
            _elapsed = 0f;
            Visible = true;
            return;
        }

        Visible = _kind is not null && _phase != Phase.Hidden;
    }

    public override void _Process(double delta) => Advance((float)delta);

    /// <summary>
    /// 推进淡入／停留／淡出。自检里直接调它，不必等真实帧；
    /// 暂停时（<see cref="Sync"/> 收到 <c>enabled=false</c>）不让时间前进，恢复后接着走。
    /// </summary>
    public void Advance(float delta)
    {
        EnsureBuilt();
        if (!_enabled || _phase == Phase.Hidden) return;

        _elapsed += delta;
        switch (_phase)
        {
            case Phase.FadeIn:
                SetAlpha(Mathf.Clamp(_elapsed / FadeInSeconds, 0f, 1f));
                if (_elapsed >= FadeInSeconds)
                {
                    _phase = Phase.Hold;
                    _elapsed = 0f;
                    SetAlpha(1f);
                }

                break;
            case Phase.Hold:
                if (_elapsed >= HoldSeconds)
                {
                    _phase = Phase.FadeOut;
                    _elapsed = 0f;
                }

                break;
            case Phase.FadeOut:
                SetAlpha(Mathf.Clamp(1f - _elapsed / FadeOutSeconds, 0f, 1f));
                if (_elapsed >= FadeOutSeconds)
                {
                    _phase = Phase.Hidden;
                    _kind = null;
                    SetAlpha(1f);
                    Visible = false;
                }

                break;
        }
    }

    private void EnsureBuilt()
    {
        if (_built) return;
        _built = true;

        _background = new ColorRect
        {
            Name = "Backdrop",
            Color = new Color(0f, 0f, 0f, 0.55f),
            MouseFilter = MouseFilterEnum.Ignore,
            Position = Vector2.Zero,
            Size = new Vector2(NameBannerRules.MinWidth, NameBannerRules.Height),
        };
        AddChild(_background);

        _label = new Label
        {
            Name = "Label",
            Text = string.Empty,
            Position = Vector2.Zero,
            Size = BannerSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _label.AddThemeFontSizeOverride("font_size", 18);
        _label.AddThemeColorOverride("font_color", new Color("fff4dc"));
        // 等比缩小是以文字中心为原点缩的，否则会往左上角缩。
        _label.PivotOffset = BannerSize / 2f;
        AddChild(_label);
    }

    private void CancelAnimation()
    {
        _phase = Phase.Hidden;
        _elapsed = 0f;
    }

    private void SetText(string text)
    {
        _label.Text = text;
        LayoutBackdrop(FitText());
    }

    /// <summary>名字太长按宽度等比缩小（原版 <c>fitText</c>）：不换行、不裁字。返回缩放后的文字宽度。</summary>
    private float FitText()
    {
        _label.Scale = Vector2.One;
        if (_label.Text.Length == 0) return 0f;

        var font = _label.GetThemeFont("font");
        if (font is null) return 0f;

        var width = font.GetStringSize(_label.Text, HorizontalAlignment.Left, -1, 18).X;
        var limit = MathF.Max(1f, BannerSize.X - TextPadding);
        if (width <= limit) return width;

        var scale = limit / width;
        _label.Scale = new Vector2(scale, scale);
        return width * scale;
    }

    /// <summary>
    /// 底衬贴着文字收窄（原版恒为 480 宽，会压住左上角的 HUD）：只动这一层，
    /// 名条自己的位置与宽度不动，文字还是居中落在同一根竖轴上。
    /// </summary>
    private void LayoutBackdrop(float textWidth)
    {
        var width = NameBannerRules.BackdropWidth(textWidth);
        _background.Size = new Vector2(width, NameBannerRules.Height);
        _background.Position = new Vector2(NameBannerRules.BackdropLeft(textWidth, BannerSize.X),
            NameBannerRules.BackdropTop(BannerSize.Y));
    }

    private void SetAlpha(float alpha) =>
        Modulate = new Color(Modulate.R, Modulate.G, Modulate.B, alpha);
}
