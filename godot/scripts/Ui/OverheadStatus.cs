using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 人物头顶的血蓝双条（原版 <c>rendering/overhead-status.ts</c>）。
///
/// 原版把这块挂在角色的 Phaser 容器里，所以它天然跟着人物走、跟着镜头缩放；
/// Godot 这边同样挂成角色节点的子节点，位置取内容里的 <c>headAnchor</c>
/// （相对脚点、y 为负），整块不再需要每帧对世界坐标。
///
/// 绘制顺序与皮肤一致：队长标记在最下、底框压住它、两条进度色块在最上。
/// 宽度一律走 <see cref="GaugeRules.Width"/>（原版 <c>gaugeFillWidth</c>）：
/// 向下取整、空槽整条隐藏。
/// </summary>
public sealed partial class OverheadStatus : Node2D
{
    private StatusOverheadSkin _skin = new();

    /// <summary>整张皮肤的资源表（原版 <c>skin.assets</c>：两张头顶图都从这儿取路径）。</summary>
    private IReadOnlyDictionary<string, string> _assets = new Dictionary<string, string>();

    private Sprite2D? _frame;

    private Sprite2D? _leader;

    private ColorRect? _health;

    private ColorRect? _mana;

    /// <summary>数据源：返回 <c>null</c> 表示这个人现在没有可显示的血蓝（原版 <c>hasPlayer</c>）。</summary>
    private Func<(int Health, int MaxHealth, int Mana, int MaxMana)?> _read = () => null;

    private bool _hasValues;

    private Vector2? _anchor;

    private bool _shown = true;

    private float _healthWidth = -1f;

    private float _manaWidth = -1f;

    /// <summary>当前血条填充宽度（世界单位）；空槽为 0。自检读它核对比例。</summary>
    public float HealthFillWidth => _healthWidth;

    /// <summary>当前蓝条填充宽度。</summary>
    public float ManaFillWidth => _manaWidth;

    /// <summary>整块是否真的画出来了（可见且有血蓝、有锚点）。</summary>
    public bool Shown => Visible;

    /// <summary>头顶锚点（相对脚点）；<c>null</c> 表示这个人物没有锚点，整块不显示。</summary>
    public Vector2? Anchor => _anchor;

    /// <summary>注入皮肤与贴图；加入场景树之前调用。</summary>
    public OverheadStatus Build(StatusHudSkin hud, Func<string, Texture2D?> texture)
    {
        _skin = hud.Overhead;
        _assets = hud.Assets;
        // 顺序照原版 container 的添加顺序：leader 先加（最下），frame 盖住它，两条色块最上。
        _leader = Part(texture, "overhead-leader", _skin.Leader);
        _frame = Part(texture, "overhead-frame", _skin.Frame);
        _health = Bar("health", _skin.Health);
        _mana = Bar("mana", _skin.Mana);
        return this;
    }

    /// <summary>注入数据源（每帧 <see cref="Refresh"/> 时来取一次）。</summary>
    public OverheadStatus Data(Func<(int Health, int MaxHealth, int Mana, int MaxMana)?> read)
    {
        _read = read;
        return this;
    }

    /// <summary>底框／队长标记：一张贴图，坐标就是皮肤里的 x/y（图幅与矩形同尺寸）。</summary>
    private Sprite2D Part(Func<string, Texture2D?> texture, string key, StatusRectSkin rect)
    {
        var sprite = new Sprite2D
        {
            Name = key,
            Centered = false,
            Position = new Vector2(rect.X, rect.Y),
        };
        var path = _assets.GetValueOrDefault(key);
        var image = path is null ? null : texture(path);
        if (image is not null) sprite.Texture = image;
        AddChild(sprite);
        return sprite;
    }

    /// <summary>纯色进度条：原版用 <c>scene.add.rectangle</c>，这里用等价的 ColorRect。</summary>
    private ColorRect Bar(string name, StatusBarSkin rect)
    {
        var bar = new ColorRect
        {
            Name = name,
            Position = new Vector2(rect.X, rect.Y),
            // 初始零宽：第一次 Refresh 时按真实血蓝设宽。
            Size = new Vector2(0f, rect.Height),
            Color = new Color(rect.Color),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        AddChild(bar);
        return bar;
    }

    /// <summary>按当前血蓝重算两条的宽度；数值没变不重画（原版 refresh 也是只在订阅回调里跑）。</summary>
    public void Refresh()
    {
        var values = _read();
        _hasValues = values is not null;
        var health = values is { } h ? GaugeRules.Width(h.Health, h.MaxHealth, _skin.Health.Width) : 0f;
        var mana = values is { } m ? GaugeRules.Width(m.Mana, m.MaxMana, _skin.Mana.Width) : 0f;
        if (MathF.Abs(health - _healthWidth) >= 0.5f) Apply(_health, _skin.Health, health, ref _healthWidth);
        if (MathF.Abs(mana - _manaWidth) >= 0.5f) Apply(_mana, _skin.Mana, mana, ref _manaWidth);
    }

    /// <summary>把一条色块的宽度落下去；空槽整条隐藏（原版 <c>setVisible(width &gt; 0)</c>）。</summary>
    private static void Apply(ColorRect? bar, StatusBarSkin rect, float width, ref float cached)
    {
        if (bar is null) return;
        cached = width;
        bar.Size = new Vector2(width, rect.Height);
        bar.Visible = width > 0.5f;
    }

    /// <summary>
    /// 每帧统一对一次显隐与锚点。原版 <c>setVisible</c> 顺带把容器挪到头顶锚点，
    /// 因为换装会换掉 <c>headAnchor</c>，这里同样每帧跟着锚点走。
    /// </summary>
    public void Sync(bool shown, AnchorPoint? anchor)
    {
        _shown = shown;
        _anchor = anchor is null ? null : new Vector2(anchor.X, anchor.Y);
        if (_anchor is { } point) Position = point;
        // 原版：visible && anchor && hasPlayer，三者缺一不画。
        Visible = shown && _hasValues && _anchor is not null;
    }

    /// <summary>给自检用：直接读「本帧本该显示的标记」。</summary>
    public bool ShownRequested => _shown;
}
