using System;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;
using InotiaStory.Rendering;

namespace InotiaStory.Scenes;

/// <summary>
/// 地图上的一个人物：位置代表脚点，含一张可播动画的贴图。
/// 世界里的玩家、NPC、商人都用同一种节点，差别只在内容定义。
/// </summary>
public partial class ActorNode : Node2D
{
    public ActorDefinition Definition { get; private set; } = new();

    /// <summary>
    /// 人物画面：一个动作片段有多层贴图时逐层画（原版 <c>CharacterVisual</c> 的容器与图层）。
    /// </summary>
    public CharacterVisual Visual { get; private set; } = null!;

    /// <summary>四向之一：south / west / north / east。</summary>
    public string Facing { get; private set; } = "south";

    /// <summary>自己租来的贴图；节点释放时归还。借用外部租约时为 <c>null</c>。</summary>
    private TextureLease? _ownedLease;

    /// <summary>当前用的租约（换外观时继续用它）。</summary>
    private TextureLease? _lease;

    /// <summary>摆放点的左右翻转（换外观时沿用）。</summary>
    private bool _placementFlip;

    /// <summary>自建租约：适合「建了就会被释放」的地图人物。</summary>
    public void Setup(
        ActorDefinition definition, TextureCache textures, string facing = "south", bool placementFlip = false)
    {
        _ownedLease = textures.Lease();
        Build(definition, _ownedLease, facing, placementFlip);
    }

    /// <summary>
    /// 借用外部租约：适合会被 reparent 的节点（比如主角）。节点离开场景树时不要动租约，
    /// 否则重新挂回去会拿着已经释放的贴图。
    /// </summary>
    public void Setup(
        ActorDefinition definition, TextureLease lease, string facing = "south", bool placementFlip = false) =>
        Build(definition, lease, facing, placementFlip);

    private void Build(ActorDefinition definition, TextureLease lease, string facing, bool placementFlip)
    {
        Definition = definition;
        Facing = facing;
        _lease = lease;
        _placementFlip = placementFlip;
        Visual = new CharacterVisual();
        Visual.Build(definition, lease, "idle-" + facing, placementFlip);
        AddChild(Visual);
    }

    /// <summary>
    /// 换外观（原版 <c>updateMemberAppearance</c>）：重建人物画面，位置与朝向不动。
    /// 换装后主角的动作来自合成外观，这里把旧的画面换掉。
    /// </summary>
    public void SetAppearance(ActorDefinition definition)
    {
        if (_lease is null) return;

        Definition = definition;
        var previous = Visual;
        Visual = new CharacterVisual();
        Visual.Build(definition, _lease, "idle-" + Facing, _placementFlip);
        AddChild(Visual);
        previous?.QueueFree();
    }

    public override void _ExitTree()
    {
        _ownedLease?.Dispose();
        _ownedLease = null;
    }

    /// <summary>切图落位时按出口方向摆朝向，并立刻换成对应方向的待机。</summary>
    public void SetFacing(string facing)
    {
        Facing = facing;
        var wanted = "idle-" + facing;
        if (Definition.HasClip(wanted) && Visual.Animation != wanted) Visual.Play(wanted);
    }

    /// <summary>挥击动作播放期间不接受移动动画覆盖，否则出招会被走路瞬间打断。</summary>
    private ulong _busyUntilMs;

    /// <summary>
    /// 开始一次按逻辑帧驱动的普攻（原版 `CHAR_Draw` 的取帧方式）。
    ///
    /// 引擎自己的动画播放器按素材帧率走，与战斗的逻辑帧（60 毫秒）不同步；
    /// 出手帧、命中帧都按逻辑帧号判定，所以动作期间要接过取帧权：先暂停自动播放，
    /// 之后每一逻辑帧由 <see cref="DrawAttackFrame"/> 指定画哪一张素材。
    /// </summary>
    public bool BeginAttack(ResolvedBasicAttack attack, string facing)
    {
        if (!attack.Clips.TryGetValue(facing, out var clip) || !Definition.HasClip(clip)) return false;

        Facing = facing;
        Visual.Play(clip);
        Visual.Pause();
        Visual.Frame = 0;
        _busyUntilMs = Time.GetTicksMsec() + (ulong)Math.Max(120, attack.DurationMs);
        return true;
    }

    /// <summary>
    /// 画动作的第 <paramref name="index"/> 个逻辑帧。
    /// 素材比逻辑周期短时，超出部分按原版规则改画待机的取模帧（`idlePoseFrame`）。
    /// </summary>
    public void DrawAttackFrame(ResolvedBasicAttack attack, string facing, int index)
    {
        if (!attack.Clips.TryGetValue(facing, out var clip)) return;
        if (!attack.Sequence.TryGetValue(facing, out var sequence) || sequence.Length == 0) return;
        if (!Definition.Clips.TryGetValue(clip, out var source)) return;

        var idleClip = "idle-" + facing;
        var idleFrames = Definition.Clips.TryGetValue(idleClip, out var idle) ? idle.Frames : 0;
        var pose = BasicAttackRules.IdlePoseFrame(index, source.Frames, idleFrames);

        var wanted = pose is null ? clip : idleClip;
        if (Visual.Animation != wanted) Visual.SetAnimation(wanted);
        Visual.Frame = pose ?? sequence[Math.Min(index, sequence.Length - 1)];
    }

    /// <summary>动作结束：交还取帧权，回到待机。</summary>
    public void EndAttack()
    {
        _busyUntilMs = 0;

        var wanted = "idle-" + Facing;
        if (!Definition.HasClip(wanted)) return;

        Visual.Play(wanted);
        Visual.Frame = 0;
    }

    /// <summary>
    /// 每物理帧调用一次。只有真正走得动时才播行走，撞墙时应该停在原地而不是原地踏步。
    /// </summary>
    public void UpdateMotion(Vec2 axis, bool moving)
    {
        if (Time.GetTicksMsec() < _busyUntilMs) return;   // 出招中，把镜头让给攻击动作

        if (moving) Facing = FacingFor(axis);

        var wanted = (moving ? "walk-" : "idle-") + Facing;
        if (!Definition.HasClip(wanted)) wanted = "idle-" + Facing;   // 没有行走片段就退回待机
        if (!Definition.HasClip(wanted)) return;

        if (Visual.Animation != wanted) Visual.Play(wanted);
    }

    /// <summary>纵向优先，避免斜着走时脚步在两个方向之间来回跳。</summary>
    private static string FacingFor(Vec2 axis)
    {
        if (MathF.Abs(axis.Y) >= MathF.Abs(axis.X)) return axis.Y < 0f ? "north" : "south";
        return axis.X < 0f ? "west" : "east";
    }
}
