using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;
using InotiaStory.Scenes;

namespace InotiaStory.Rendering;

/// <summary>
/// 场景自己持有的「恢复、消失、升级」表现，与攻击取消无关。
/// 对应 <c>src/rendering/combat-outcomes.ts</c> 的 <c>CombatOutcomes</c>：
/// 一套「按名取 attackEffects 片段、挂在角色锚点上、随暂停冻结」的东西，
/// 敌人消失、成员升级、复活与喝药共用。
///
/// 与战斗反馈（<see cref="CombatFeedbackView"/>）分开：那一份管「打中一下画什么」，
/// 这一份管角色状态变化本身，动作被打断也不会把这些表现提前收掉。
/// </summary>
public sealed class CombatOutcomeView(
    Node2D root,
    Func<BattleContent> catalog,
    TextureLease textures)
{
    /// <summary>原版 <c>ENEMY_DEFEAT_HOLD_MS</c>：尸体先停一下再开始淡出。</summary>
    public const int EnemyDefeatHoldMs = 60;

    /// <summary>原版 <c>ENEMY_DEFEAT_FADE_MS</c>：淡出总时长。</summary>
    public const int EnemyDefeatFadeMs = 600;

    /// <summary>不跟随角色的特效压在所有人物之上（原版 <c>setDepth(Number.MAX_SAFE_INTEGER)</c>）。</summary>
    private const int AboveCharactersZIndex = 1001;

    /// <summary>原版 <c>COMBAT_OUTCOME_EFFECTS</c>：这一层只会用到这五个名字。</summary>
    public static readonly string[] EffectNames =
        ["energy-column", "enemy-vanish", "level-up-aura", "level-up-light", "level-up-burst"];

    private readonly List<EffectSprite> _effects = [];

    private readonly Dictionary<string, Tween> _deaths = [];

    private bool _paused;

    private bool _visible = true;

    /// <summary>当前活着的表现节点数（自检用：证明表现真的画出来了）。</summary>
    public int ActiveEffects => _effects.Count;

    /// <summary>还在淡出中的尸体数（自检用）。</summary>
    public int PendingDeaths => _deaths.Count;

    /// <summary>
    /// 敌人消失（原版 <c>vanish</c>）：停住当前帧 → 在尸体位置播 <c>enemy-vanish</c> →
    /// 停顿 <see cref="EnemyDefeatHoldMs"/> 毫秒 → <see cref="EnemyDefeatFadeMs"/> 毫秒里
    /// 按 0.1 一档阶梯淡到 0 → 收尾回调。阶梯而不是连续淡出是原版的观感，别换成线性补间。
    /// </summary>
    public void Vanish(string key, ActorNode character, Action? complete = null)
    {
        StopCharacterAnimation(character);
        Spawn("enemy-vanish", new Vec2(character.Position.X, character.Position.Y), attached: null, aboveAll: true);

        var tween = root.CreateTween();
        if (EnemyDefeatHoldMs > 0) tween.TweenInterval(EnemyDefeatHoldMs / 1000f);
        tween.TweenMethod(Callable.From<float>(value =>
        {
            if (!GodotObject.IsInstanceValid(character)) return;
            character.Modulate = new Color(1f, 1f, 1f, MathF.Floor(value * 10f) / 10f);
        }), 1f, 0f, EnemyDefeatFadeMs / 1000f);
        tween.TweenCallback(Callable.From(() =>
        {
            _deaths.Remove(key);
            if (GodotObject.IsInstanceValid(character)) character.Visible = false;
            complete?.Invoke();
        }));

        if (_paused) tween.Pause();
        _deaths[key] = tween;
    }

    /// <summary>撤掉一次消失（原版 <c>cancelDeath</c>）：读档、复活或重建时用。</summary>
    public void CancelDeath(string key)
    {
        if (_deaths.Remove(key, out var tween)) tween.Kill();
    }

    /// <summary>
    /// 升级（原版 <c>levelUp</c>）：两道挂在角色锚点上的光环，加一发在脚下的爆闪。
    /// 三段都取自 <c>attackEffects</c>，缺锚点或素材就跳过——原版在这里抛错，
    /// 那属于内容缺项，场景里喊一嗓子比把主循环打断好。
    /// </summary>
    public void LevelUp(ActorNode character)
    {
        if (character.Definition.EffectAnchor is not { } anchor)
        {
            GD.PushWarning($"[outcome] 人物缺少升级特效锚点：{character.Definition.Id}");
            return;
        }

        var position = new Vec2(character.Position.X, character.Position.Y);
        Spawn("level-up-aura", new Vec2(anchor.X, anchor.Y), character, aboveAll: false);
        Spawn("level-up-light", new Vec2(anchor.X, anchor.Y), character, aboveAll: false);
        Spawn("level-up-burst", position, attached: null, aboveAll: true);
    }

    /// <summary>恢复（原版 <c>recover</c>）：角色脚下一道能量柱，挂在锚点上方一层。</summary>
    public void Recover(ActorNode character)
    {
        if (character.Definition.EffectAnchor is not { } anchor)
        {
            GD.PushWarning($"[outcome] 人物缺少恢复特效锚点：{character.Definition.Id}");
            return;
        }

        Spawn("energy-column", new Vec2(anchor.X, anchor.Y), character, aboveAll: false);
    }

    /// <summary>跟着战斗一起冻住（原版 <c>setPaused</c>）：补间与特效一起停。</summary>
    public void SetPaused(bool paused)
    {
        if (paused == _paused) return;
        _paused = paused;

        foreach (var tween in _deaths.Values)
        {
            if (paused) tween.Pause();
            else tween.Play();
        }

        // 特效用速度 0 冻帧，Pause()+Play() 会把一次性片段从首帧重放。
        foreach (var effect in _effects)
            if (GodotObject.IsInstanceValid(effect)) effect.SpeedScale = paused ? 0f : 1f;
    }

    /// <summary>演出期间连这些表现一起藏（原版 <c>setVisible</c>）。</summary>
    public void SetVisible(bool visible)
    {
        if (visible == _visible) return;
        _visible = visible;

        foreach (var effect in _effects)
            if (GodotObject.IsInstanceValid(effect)) effect.Visible = visible;
    }

    /// <summary>清空（换图、读档）：补间杀掉，特效节点直接释放。</summary>
    public void Clear()
    {
        foreach (var tween in _deaths.Values) tween.Kill();
        _deaths.Clear();

        foreach (var effect in _effects)
            if (GodotObject.IsInstanceValid(effect)) effect.QueueFree();
        _effects.Clear();
    }

    private void Spawn(string name, Vec2 position, ActorNode? attached, bool aboveAll)
    {
        var clip = catalog().EffectClip(name, "default");
        if (clip is null)
        {
            GD.PushWarning($"[outcome] 表现素材缺失：{name}");
            return;
        }

        var sprite = EffectSprite.Create(clip, textures, position.X, position.Y);
        if (sprite is null) return;

        if (attached is not null)
        {
            // 挂在角色身上：坐标系换成角色本地，压在它自己那几层之上。
            sprite.ZIndex = 1;
            sprite.Position = new Vector2(position.X, position.Y);
            attached.AddChild(sprite);
        }
        else
        {
            if (aboveAll) sprite.ZIndex = AboveCharactersZIndex;
            root.AddChild(sprite);
        }

        sprite.Visible = _visible;
        sprite.SpeedScale = _paused ? 0f : 1f;
        sprite.TreeExited += () => _effects.Remove(sprite);
        _effects.Add(sprite);
    }

    /// <summary>停住死亡这一帧（原版对每层 <c>anims.stop()</c>）。</summary>
    private static void StopCharacterAnimation(ActorNode character)
    {
        if (GodotObject.IsInstanceValid(character) && character.Visual is not null)
            character.Visual.Pause();
    }
}
