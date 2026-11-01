using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;
using InotiaStory.Scenes;

namespace InotiaStory.Rendering;

/// <summary>
/// 命中反馈的画面部分。对应 <c>src/rendering/combat-feedback.ts</c> 的 <c>CombatFeedback</c>：
/// 把选好的素材（数字、冲击、暴击光环与爆闪）画出来，并按需震屏。
///
/// 分工与原版一致——「打中一下该画什么」由域层 <see cref="CombatFeedback"/> 判定，
/// 这里只管建节点、推进帧、收尾。反馈由地图持有：动作结束或被打断都不会提前销毁已经出现的数字。
/// </summary>
public sealed class CombatFeedbackView(
    Node2D root,
    Func<BattleContent> catalog,
    TextureLease textures,
    Camera2D camera)
{
    /// <summary>数字槽位数（原版 <c>Array(32)</c>）：同屏最多 32 位数字，满了复用进度最大的。</summary>
    private const int DigitSlots = 32;

    private readonly EffectSprite?[] _digits = new EffectSprite?[DigitSlots];
    private readonly List<EffectSprite> _effects = [];

    private Tween? _shake;
    private Vector2 _shakeBase;

    /// <summary>已经画出的伤害数字位数（自检用：证明反馈真的落到了画面上）。</summary>
    public int DrawnDigits { get; private set; }

    /// <summary>画一下命中：冲击、数字、震屏，次序照原版 <c>show</c>。</summary>
    public void Show(CombatHitFeedback feedback, ActorNode target, CombatFeedbackSelection selection,
        FeedbackPlan plan)
    {
        foreach (var impact in selection.Impacts) DrawImpact(impact, target);
        if (selection.DigitEffect is { } effect) DrawDigits(feedback.Hit, effect, target);
        if (plan.Shake) StartShake();
    }

    /// <summary>
    /// 一处冲击。跟随受击者的挂在它身上（锚点取角色的 <c>effectAnchor</c>），
    /// 不跟随的按世界坐标压在最上层（原版 <c>attached</c> 的两种落法）。
    /// </summary>
    private void DrawImpact(FeedbackImpact impact, ActorNode target)
    {
        var clip = catalog().EffectClip(impact.Name, "default");
        if (clip is null)
        {
            GD.PushWarning($"[effect] 命中反馈素材缺失：{impact.Name}");
            return;
        }

        if (impact.Attached)
        {
            var anchor = target.Definition.EffectAnchor;
            var attached = EffectSprite.Create(clip, textures, anchor?.X ?? 0f, anchor?.Y ?? 0f);
            if (attached is null) return;
            attached.ZIndex = 1;   // 压在角色自己那几层之上
            target.AddChild(attached);
            Track(attached);
            return;
        }

        var sprite = EffectSprite.Create(clip, textures, target.Position.X, target.Position.Y);
        if (sprite is null) return;
        sprite.ZIndex = AboveCharactersZIndex;
        root.AddChild(sprite);
        Track(sprite);
    }

    /// <summary>
    /// 伤害数字：逐位建一个特效节点，按 <see cref="CombatFeedback.DamageDigits"/> 给的落点偏移排布、
    /// 按 <see cref="CombatFeedback.DigitSequence"/> 展开帧序列。素材按「数字字符」取片段
    /// （数字素材的片段键是 <c>0</c>…<c>9</c>，不是朝向）。
    /// </summary>
    private void DrawDigits(HitResult hit, string effect, ActorNode target)
    {
        foreach (var spec in CombatFeedback.DamageDigits(hit.Damage, hit.Kind == HitKind.Miss))
        {
            var slot = Array.IndexOf(_digits, null);
            if (slot < 0) slot = CombatFeedback.ReusableDigit(Progress());
            if (slot < 0) return;   // 32 位都在起步阶段，这一下不画

            var clip = catalog().EffectClip(effect, spec.Digit.ToString());
            if (clip is null)
            {
                GD.PushWarning($"[effect] 伤害数字片段缺失：{effect}[{spec.Digit}]");
                return;
            }

            _digits[slot]?.QueueFree();
            _digits[slot] = null;

            var sequence = CombatFeedback.DigitSequence(clip.Frames, spec.HoldFrames);
            var sprite = EffectSprite.CreateSequenced(clip, textures,
                target.Position.X + spec.X, target.Position.Y + spec.Y, sequence, spec.DelayMs);
            if (sprite is null) return;

            sprite.ZIndex = AboveCharactersZIndex;
            root.AddChild(sprite);
            _digits[slot] = sprite;
            var digitSlot = slot;
            sprite.TreeExited += () =>
            {
                if (ReferenceEquals(_digits[digitSlot], sprite)) _digits[digitSlot] = null;
            };
            DrawnDigits += 1;
            Track(sprite);
        }
    }

    /// <summary>
    /// 每个数字槽的进度，交给 <see cref="CombatFeedback.ReusableDigit"/> 挑复用对象：
    /// 空槽与「还没过延迟」的都记 -1（原版也不允许替换尚未开始的项）。
    /// </summary>
    private int[] Progress()
    {
        var progress = new int[DigitSlots];
        for (var index = 0; index < DigitSlots; index += 1)
            progress[index] = _digits[index] is { SequenceStarted: true } digit ? digit.SequenceIndex : -1;

        return progress;
    }

    /// <summary>
    /// 暴击震屏：按 <c>shakeOffsets</c> 逐段（每段 60 毫秒）把镜头偏移推一遍，收尾还原。
    /// 原版动的是相机跟随偏移，这里动 <see cref="Camera2D.Offset"/>，效果等价。
    /// </summary>
    public void StartShake()
    {
        var offsets = catalog().Feedback?.ShakeOffsets;
        if (offsets is null || offsets.Length == 0) return;

        CancelShake();
        _shakeBase = camera.Offset;

        _shake = camera.CreateTween();
        _shake.TweenMethod(Callable.From((float step) =>
        {
            var offset = offsets[Math.Min(offsets.Length - 1, (int)MathF.Floor(step))];
            camera.Offset = _shakeBase - new Vector2(offset.X, offset.Y);
        }), 0f, offsets.Length, offsets.Length * 0.06);

        _shake.TweenCallback(Callable.From(CancelShake));
    }

    private bool _paused;

    /// <summary>世界被菜单遮住时保留震屏进度，恢复操作后继续。</summary>
    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        if (_shake is not { } shake) return;
        if (paused) shake.Pause();
        else shake.Play();
    }

    /// <summary>停掉震屏并还原镜头偏移；切图与销毁时调用。</summary>
    public void CancelShake()
    {
        // 先摘引用再 Kill：收尾回调本身也会走到这里，避免对自己的 tween 重入。
        if (_shake is { } shake)
        {
            _shake = null;
            shake.Kill();
        }

        camera.Offset = _shakeBase;
    }

    /// <summary>撤掉全部反馈节点（切图、回标题）。</summary>
    public void Clear()
    {
        CancelShake();

        foreach (var effect in _effects)
            if (GodotObject.IsInstanceValid(effect)) effect.QueueFree();
        _effects.Clear();

        Array.Clear(_digits);
        DrawnDigits = 0;
    }

    private void Track(EffectSprite effect)
    {
        _effects.Add(effect);
        effect.TreeExited += () => _effects.Remove(effect);
    }

    /// <summary>
    /// 「压在人物之上」的层号。与场景特效同一套口径：地图三档里取比树冠高一档。
    /// Godot 的 CanvasItem 层号上限是 4096，不能随手写个大数。
    /// </summary>
    private const int AboveCharactersZIndex = 1001;
}
