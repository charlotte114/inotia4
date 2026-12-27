using System;
using Godot;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

/// <summary>
/// 头顶的双条跟随角色的头部锚点。生命、魔法的可见长度或当前操控角色变化才重画。
/// </summary>
public sealed partial class OverheadStatus : Node2D
{
    private StatusOverheadSkin _skin = new();

    private Texture2D? _frame;
    private Texture2D? _marker;
    private bool _controlled;

    public bool Marked => _controlled && _marker is not null;

    private Func<(int Health, int MaxHealth, int Mana, int MaxMana)?> _read = () => null;

    private bool _hasValues;

    private Vector2? _anchor;

    private bool _shown = true;

    private float _healthWidth = -1f;

    private float _manaWidth = -1f;

    public float HealthFillWidth => _healthWidth;

    public float ManaFillWidth => _manaWidth;

    public bool Shown => Visible;

    public Vector2? Anchor => _anchor;

    public OverheadStatus Build(StatusHudSkin hud, Func<string, Texture2D?> texture)
    {
        _skin = hud.Overhead;
        _frame = texture(hud.Assets["overhead-frame"]);
        _marker = texture(hud.Assets["overhead-leader"]);
        TextureFilter = TextureFilterEnum.Linear;
        return this;
    }

    public OverheadStatus Data(Func<(int Health, int MaxHealth, int Mana, int MaxMana)?> read)
    {
        _read = read;
        return this;
    }

    private static Rect2 Bounds(StatusRectSkin rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    public override void _Draw()
    {
        if (_frame is not null) DrawTextureRect(_frame, Bounds(_skin.Frame), false);
        Fill(_skin.Health, _healthWidth, lowerEdge: .25f);
        Fill(_skin.Mana, _manaWidth);
        if (_controlled && _marker is not null) DrawTextureRect(_marker, Bounds(_skin.Leader), false);
    }

    private void Fill(StatusBarSkin bar, float width, float lowerEdge = 0f)
    {
        if (width <= 0f) return;
        var color = new Color(bar.Color);
        DrawRect(new Rect2(bar.X, bar.Y, width, bar.Height), color);
        if (lowerEdge > 0)
            DrawRect(new Rect2(bar.X, bar.Y + bar.Height, width, lowerEdge), color.Darkened(.28f));
        DrawRect(new Rect2(bar.X, bar.Y, width, bar.Height * .3f), color.Lightened(.45f));
    }

    public void Refresh()
    {
        var values = _read();
        _hasValues = values is not null;
        var health = values is { } h ? GaugeRules.Width(h.Health, h.MaxHealth, _skin.Health.Width) : 0f;
        var mana = values is { } m ? GaugeRules.Width(m.Mana, m.MaxMana, _skin.Mana.Width) : 0f;
        if (health == _healthWidth && mana == _manaWidth) return;
        _healthWidth = health;
        _manaWidth = mana;
        QueueRedraw();
    }

    /// <summary>
    /// 每帧统一对一次显隐与锚点：换装会换掉 <c>headAnchor</c>，所以锚点不是只在建节点时取一次。
    /// </summary>
    public void Sync(bool shown, AnchorPoint? anchor, bool controlled)
    {
        if (_controlled != controlled)
        {
            _controlled = controlled;
            QueueRedraw();
        }
        _shown = shown;
        _anchor = anchor is null ? null : new Vector2(anchor.X, anchor.Y);
        if (_anchor is { } point) Position = point;
        Visible = shown && _hasValues && _anchor is not null;
    }

    public bool ShownRequested => _shown;
}
