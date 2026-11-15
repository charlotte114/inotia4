using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Application;
using Inotia4.Domain.Content;
using Inotia4.Domain.Effects;

namespace Inotia4.Rendering;

/// <summary>
/// 特效渲染器：把一个 <see cref="EffectClip"/> 播成一串动画层，播完自己销毁。
/// 对应原版的 <c>createEffect</c>／<c>setEffectClip</c>。
///
/// 与原版（原版 图集 + 动画管理器）的差别只在画法：这里的素材是横向片带，
/// 每帧切一张 <see cref="AtlasTexture"/>，按 <c>frameRate</c> 推进；
/// 层与层的混合方式照 <see cref="EffectColors.LayerDrawOf"/> 的判断，
/// <c>backdrop</c> 层按最接近的相加／正片叠底画（与 TS 同口径，findings/56）。
/// 试过用读屏着色器把滤镜链算准，但画在频繁增删的特效精灵上会拖出错乱的
/// 背景拷贝（暴击冲击实测复现），已撤回（历史台账 #77，文件已删、结论查 git 历史）。
/// </summary>
public partial class EffectSprite : Node2D
{
    private readonly List<AnimatedSprite2D> _layers = [];

    /// <summary>
    /// 特效条带的采样比例覆盖（0＝自动分档，默认）。
    ///
    /// 自动分档只看条带多大：帧宽 ≥ 256 或整条 ≥ 4096 像素的才缩一半——那些才是显存大头
    /// （hellsword-swing 一条 9280×467，占 99 MB），缩一半看起来几乎无差；而巨力一击
    /// （帧 160×169，8 MB）这种尖刺白光缩了会钝，不值那几兆。
    /// 显式给 <c>--texscale</c> 就用给的值，方便对比。
    ///
    /// 缩放时帧宽与锚点同步缩、节点反向放大，屏幕尺寸不变。全局值，改了要重建特效节点才生效。
    /// </summary>
    public static float TextureScale { get; set; }

    /// <summary>这一份片段实际用哪个采样比例（0 表示调用方没指定，由条带大小决定）。</summary>
    public static float ScaleFor(EffectClip clip)
    {
        if (TextureScale > 0f) return TextureScale;

        var sheetWidth = clip.Frames * clip.FrameWidth;
        return clip.FrameWidth >= 256 || sheetWidth >= 4096 ? 0.5f : 1f;
    }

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
            var animated = BuildLayer(clip, layer, textures, blend, loop);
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
    private static AnimatedSprite2D? BuildLayer(EffectClip clip, EffectLayer layer, TextureLease textures, string blend, bool loop)
    {
        if (string.IsNullOrEmpty(layer.File)) return null;

        // 条带整体缩放（--texscale）：贴图按 scale 缩小，帧矩形跟着缩，节点再放大 1/scale，
        // 于是屏幕上的大小一像素不差，只有采样密度降下来——显存与带宽省的是 scale²。
        // 帧宽必须一起缩：区域是按 content 里的 frameWidth 切的，只缩图会切错。
        var scale = ScaleFor(clip);
        var frameWidth = Mathf.Max(1, Mathf.RoundToInt(clip.FrameWidth * scale));
        var frameHeight = Mathf.Max(1, Mathf.RoundToInt(clip.FrameHeight * scale));
        var stretch = (float)clip.FrameWidth / frameWidth;

        Texture2D sheet;
        try
        {
            sheet = textures.Texture(layer.File, scale);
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
        frames.SetAnimationLoop("default", loop);

        for (var index = 0; index < clip.Frames; index++)
        {
            frames.AddFrame("default", new AtlasTexture
            {
                Atlas = sheet,
                Region = new Rect2(index * frameWidth, 0, frameWidth, frameHeight),
            });
        }

        // 锚点是比例：乘帧尺寸得到「节点原点在帧里的位置」，与角色片带同一套口径。
        // FlipH 只在帧矩形里翻图：镜像时脚点/锚点会从 OriginX 跳到 1-OriginX，特效整体
        // 横移 (1-2*OriginX)*帧宽（dagger-swing east 的锚点在 0.86，能偏出 30px）。
        // 翻转时按「镜像后的锚点」重算偏移，与原版绕锚点镜像等价（见 CharacterVisual.ApplyClip）。
        var offset = new Vector2(-clip.OriginX * frameWidth, -clip.OriginY * frameHeight);
        if (clip.MirrorX) offset = new Vector2(-(1f - clip.OriginX) * frameWidth, offset.Y);

        var sprite = new AnimatedSprite2D
        {
            SpriteFrames = frames,
            Animation = "default",
            Centered = false,
            Offset = offset,
            Scale = new Vector2(stretch, stretch),
            FlipH = clip.MirrorX,
            Material = MaterialFor(blend),
        };

        sprite.Play("default");
        return sprite;
    }

    /// <summary>
    /// 混合方式到 Godot 材质的映射，与人物图层共用一张表
    /// （原版也是人物、景物与特效共用）。
    ///
    /// 特效精灵一律按「一次性」取材质：<c>screen</c> 层退回加法近似而不读屏。
    /// 读屏着色器的屏幕拷贝在频繁增删的精灵上不稳（#61／#77 两次实测），
    /// 错乱的那一份会把精灵整块矩形盖在画面上，表现为身边的人物与物体缺一块。
    /// </summary>
    private static Material? MaterialFor(string blend) => BlendMaterials.For(blend, transient: true);

    public override void _Process(double delta)
    {
        // 速度 0 就是冻帧：暂停时特效停在当前画面，不要继续吃掉时长。
        if (_speed <= 0f) return;
        if (_looping) return;

        if (_sequence is not null) StepSequence(delta);

        _elapsedMs += (float)delta * 1000f;
        if (_elapsedMs < _lifetimeMs) return;

        if (DestroyOnFinish) QueueFree();
        else foreach (var layer in _layers) layer.Pause();
    }

    private float _speed = 1f;

    /// <summary>
    /// 播放速度（1 = 正常，0 = 冻在当前帧）。暂停期间用 0 而不是 <c>Pause()</c>：
    /// 一次性特效暂停后再 <c>Play()</c> 会从首帧重放。
    /// </summary>
    public float SpeedScale
    {
        get => _speed;
        set
        {
            if (MathF.Abs(_speed - value) < 0.0001f) return;
            _speed = value;
            foreach (var layer in _layers) layer.SpeedScale = value;
        }
    }

    /// <summary>
    /// 当前是否还在播（一次性特效播完就停）。
    /// </summary>
    public bool Playing => !_looping && _elapsedMs < _lifetimeMs;

    /// <summary>层数，自检与测试用。</summary>
    public int LayerCount => _layers.Count;

    /// <summary>
    /// 从某一帧起播（飞行掉落中途入画时按已飞时长对帧，原版 <c>play({startFrame})</c>）。
    /// </summary>
    public EffectSprite StartAt(int frame)
    {
        foreach (var layer in _layers)
        {
            var count = layer.SpriteFrames.GetFrameCount("default");
            if (count > 0) layer.Frame = Math.Clamp(frame, 0, count - 1);
        }
        return this;
    }

    // ── 按给定帧序列手动播放（伤害数字）──────────────────────────────────

    private IReadOnlyList<int>? _sequence;
    private int _sequenceStep;
    private float _sequenceAccumMs;
    private float _delayRemainingMs;
    private float _frameDurationMs;

    /// <summary>序列已经推进到第几步（延迟期间为 0）。数字池满时按它挑进度最大的复用。</summary>
    public int SequenceIndex => _sequenceStep;

    /// <summary>延迟过完了没有（还没出现的数字不参与复用判定）。</summary>
    public bool SequenceStarted => _sequence is not null && _delayRemainingMs <= 0f;

    /// <summary>
    /// 按「逻辑帧 → 素材帧」的序列播放。原版给每一位伤害数字建一条动画
    /// （<c>frames: sequence.map(frame =&gt; ({key, frame}))</c>），按片段帧率推进，
    /// 起步还有一段 <paramref name="delayMs"/> 的延迟。
    ///
    /// 这里不用引擎的动画表：序列里有重复帧（第 4 帧按停留帧数重复），
    /// 逐帧步进比换算成动画索引更直白，也更好核对。
    /// </summary>
    public static EffectSprite? CreateSequenced(EffectClip clip, TextureLease textures, float x, float y,
        IReadOnlyList<int> sequence, int delayMs)
    {
        if (sequence.Count == 0) return null;

        // 先按普通方式建层（循环模式起步，下面立刻改成手动步进）。
        var sprite = Create(clip, textures, x, y, loop: true);
        if (sprite is null) return null;

        sprite._looping = false;
        sprite._sequence = sequence;
        sprite._sequenceStep = 0;
        sprite._sequenceAccumMs = 0f;
        sprite._delayRemainingMs = delayMs;
        sprite._frameDurationMs = 1000f / MathF.Max(1f, clip.FrameRate);
        sprite._lifetimeMs = delayMs + sequence.Count * sprite._frameDurationMs;

        foreach (var layer in sprite._layers)
        {
            layer.Pause();
            layer.Frame = sequence[0];
            layer.Visible = delayMs <= 0;
        }

        return sprite;
    }

    private void StepSequence(double delta)
    {
        var milliseconds = (float)delta * 1000f;

        if (_delayRemainingMs > 0f)
        {
            _delayRemainingMs -= milliseconds;
            if (_delayRemainingMs > 0f) return;
            milliseconds = -_delayRemainingMs;
            _delayRemainingMs = 0f;
            foreach (var layer in _layers) layer.Visible = true;
        }

        _sequenceAccumMs += milliseconds;
        while (_sequenceAccumMs >= _frameDurationMs && _sequenceStep < _sequence!.Count - 1)
        {
            _sequenceAccumMs -= _frameDurationMs;
            _sequenceStep += 1;
            foreach (var layer in _layers) layer.Frame = _sequence[_sequenceStep];
        }
    }
}
