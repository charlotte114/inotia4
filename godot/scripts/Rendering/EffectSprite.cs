using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Effects;

namespace InotiaStory.Rendering;

/// <summary>
/// 特效渲染器：把一个 <see cref="EffectClip"/> 播成一串动画层，播完自己销毁。
/// 对应 <c>src/rendering/effects.ts</c> 的 <c>createEffect</c>／<c>setEffectClip</c>。
///
/// 与原版（Phaser 图集 + 动画管理器）的差别只在画法：这里的素材是横向片带，
/// 每帧切一张 <see cref="AtlasTexture"/>，按 <c>frameRate</c> 推进；
/// 层与层的混合方式照 <see cref="EffectColors.LayerDrawOf"/> 的判断，
/// <c>backdrop</c> 层按最接近的相加／正片叠底画（原版读背景的合成路径还没接）。
/// </summary>
public partial class EffectSprite : Node2D
{
    private readonly List<AnimatedSprite2D> _layers = [];

    private float _lifetimeMs;

    private float _elapsedMs;

    private bool _looping;

    /// <summary>播完是否自动销毁。剧情 <c>location-effect</c> 用一次性播放。</summary>
    public bool DestroyOnFinish { get; init; } = true;

    /// <summary>
    /// 按片段建一个特效节点。<paramref name="x"/>/<paramref name="y"/> 是地图像素坐标，
    /// 深度按 <c>y + 1</c> 排（原版 <c>setDepth(y + 1)</c>）。
    /// </summary>
    public static EffectSprite? Create(EffectClip clip, TextureLease textures, float x, float y,
        bool loop = false, bool destroyOnFinish = true)
    {
        if (clip.Layers.Length == 0 || clip.Frames <= 0 || clip.FrameWidth <= 0 || clip.FrameHeight <= 0)
            return null;

        var sprite = new EffectSprite { Position = new Vector2(x, y), ZIndex = (int)y + 1, _looping = loop,
            DestroyOnFinish = destroyOnFinish };

        foreach (var layer in clip.Layers)
        {
            var draw = EffectColors.LayerDrawOf(layer);
            var blend = draw.IsBackdrop ? EffectColors.BackdropApproximation(draw.Operations) : draw.Blend!;
            var animated = BuildLayer(clip, layer, textures, blend);
            if (animated is null) continue;
            sprite.AddChild(animated);
            sprite._layers.Add(animated);
        }

        if (sprite._layers.Count == 0)
        {
            sprite.QueueFree();
            return null;
        }

        // 一次性特效按帧数与帧率算出总时长；循环特效不设上限。
        sprite._lifetimeMs = loop ? 0f : clip.Frames / MathF.Max(1f, clip.FrameRate) * 1000f;
        sprite._looping = loop;
        return sprite;
    }

    /// <summary>
    /// 把一层建成 <see cref="AnimatedSprite2D"/>：横向片带切帧、按片段锚点定偏移、
    /// 按混合方式定材质。混合方式只认得出三种，其余按普通画。
    /// </summary>
    private static AnimatedSprite2D? BuildLayer(EffectClip clip, EffectLayer layer, TextureLease textures, string blend)
    {
        if (string.IsNullOrEmpty(layer.File)) return null;

        Texture2D sheet;
        try
        {
            sheet = textures.Texture(layer.File);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[effect] 贴图缺失：{layer.Key} — {error.Message}");
            return null;
        }

        var frames = new SpriteFrames();
        if (frames.HasAnimation("default")) frames.RemoveAnimation("default");
        frames.AddAnimation("default");
        frames.SetAnimationSpeed("default", clip.FrameRate);

        for (var index = 0; index < clip.Frames; index++)
        {
            frames.AddFrame("default", new AtlasTexture
            {
                Atlas = sheet,
                Region = new Rect2(index * clip.FrameWidth, 0, clip.FrameWidth, clip.FrameHeight),
            });
        }

        var sprite = new AnimatedSprite2D
        {
            SpriteFrames = frames,
            Animation = "default",
            Centered = false,
            // 锚点是比例：乘帧尺寸得到「节点原点在帧里的位置」，与角色片带同一套口径。
            Offset = new Vector2(-clip.OriginX * clip.FrameWidth, -clip.OriginY * clip.FrameHeight),
            FlipH = clip.MirrorX,
            Material = MaterialFor(blend),
        };

        sprite.Play("default");
        return sprite;
    }

    /// <summary>
    /// 混合方式到 Godot 材质的映射。<c>add</c> 与 <c>screen</c> 用叠加混合，
    /// <c>multiply</c> 用正片叠底；普通方式不给材质（走默认）。
    /// </summary>
    private static CanvasItemMaterial? MaterialFor(string blend) => blend switch
    {
        EffectBlends.Add or EffectBlends.Screen => new CanvasItemMaterial
        {
            BlendMode = CanvasItemMaterial.BlendModeEnum.Add,
        },
        EffectBlends.Multiply => new CanvasItemMaterial
        {
            BlendMode = CanvasItemMaterial.BlendModeEnum.Mul,
        },
        _ => null,
    };

    public override void _Process(double delta)
    {
        if (_looping) return;

        _elapsedMs += (float)delta * 1000f;
        if (_elapsedMs < _lifetimeMs) return;

        if (DestroyOnFinish) QueueFree();
        else foreach (var layer in _layers) layer.Stop();
    }

    /// <summary>当前是否还在播（一次性特效播完就停）。</summary>
    public bool Playing => !_looping && _elapsedMs < _lifetimeMs;

    /// <summary>层数，自检与测试用。</summary>
    public int LayerCount => _layers.Count;
}
