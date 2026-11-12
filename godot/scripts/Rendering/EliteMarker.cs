using System;
using Godot;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Rendering;

/// <summary>
/// 精英怪（与 Boss）头顶那枚金色警示标记（用户要求：精英怪要有额外的警示）。
///
/// 原版没有专门的「精英」图标，界面上能借的只有队伍领袖那枚 8×7 的金色菱形
/// （<c>assets/ui/status/overhead-leader.png</c>）。这里把它放大到 18×16、染成金色，
/// 挂在敌人头顶血条上方一点，并让不透明度缓慢起伏——静止的图容易被人当成装饰，
/// 呼吸感才让人一眼看出「这只不一样」。
///
/// 判定与位置都在域层（<see cref="EliteWarning"/>），这里只负责画。
/// </summary>
public sealed partial class EliteMarker : Node2D
{
    /// <summary>一次呼吸的周期（秒）。1.4 秒不快不慢，与场景里的火把、烟雾不打架。</summary>
    private const float PulseSeconds = 1.4f;

    /// <summary>不透明度的起伏范围。</summary>
    private const float MinAlpha = .55f;

    private const float MaxAlpha = 1f;

    private Sprite2D? _sprite;

    private float _elapsed;

    /// <summary>当前不透明度（自检读它核对呼吸确实在走）。</summary>
    public float PulseAlpha => Mathf.Lerp(MinAlpha, MaxAlpha, Pulse01());

    /// <summary>标记是不是真的画出来了（贴图缺失时为假）。</summary>
    public bool Drawn => _sprite?.Texture is not null;

    /// <summary>
    /// 建出标记。<paramref name="texture"/> 是素材读取口（走场景的租约，标记自己不持图）。
    /// 返回值就是本节点，方便链式接在 <c>AddChild</c> 前。
    /// </summary>
    public EliteMarker Build(Func<string, Texture2D?> texture)
    {
        Name = "EliteMarker";
        var source = texture(EliteWarning.MarkerAsset);
        _sprite = new Sprite2D
        {
            Name = "Marker",
            Centered = true,
            Texture = source,
        };
        if (source is not null)
        {
            // 原图 8×7，按目标尺寸缩放（不是整数倍，所以用 Scale 而不是重切图）。
            _sprite.Scale = new Vector2(EliteWarning.MarkerWidth / source.GetWidth(),
                EliteWarning.MarkerHeight / source.GetHeight());
            _sprite.Modulate = new Color(EliteWarning.MarkerHex);
        }

        AddChild(_sprite);
        ZIndex = 1;
        return this;
    }

    /// <summary>对准头顶：位置由域层按待机片段算，换朝向或换外观后由场景重调。</summary>
    public void PlaceAt(ActorDefinition actor, string facing)
    {
        var (x, y) = EliteWarning.MarkerAnchor(actor, facing);
        Position = new Vector2(x, y);
    }

    public override void _Process(double delta)
    {
        if (_sprite is null) return;
        _elapsed += (float)delta;
        var alpha = PulseAlpha;
        _sprite.Modulate = new Color(EliteWarning.MarkerHex, alpha);
    }

    private float Pulse01()
    {
        // 0..1 的往返：sin 的 −1..1 折成 0..1。
        var phase = Mathf.Sin(_elapsed / PulseSeconds * Mathf.Tau - Mathf.Pi / 2f);
        return (phase + 1f) / 2f;
    }
}
