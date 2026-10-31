using System;
using InotiaStory.Domain.Combat;

namespace InotiaStory.Scenes;

/// <summary>
/// 一次正在按逻辑帧推进的普攻动作。
///
/// 原版把所有动作挂在 <c>CombatController</c> 的 <c>play(action, frame, complete)</c> 上，
/// 由场景的时钟每 60 毫秒调一次 <c>frame(index)</c>。这里保留同样的分工：
/// 域层的控制器给回调，场景只负责按帧号推进、取素材帧、播完收尾。
/// </summary>
public sealed class MeleePlayback
{
    public required ActorNode Node { get; init; }

    public required ResolvedBasicAttack Attack { get; init; }

    public required string Facing { get; init; }

    /// <summary>域层每逻辑帧的结算回调（命中派发在里面）。</summary>
    public required Action<int> Frame { get; init; }

    /// <summary>动作播完的回调（控制器据此回到 idle）。</summary>
    public Action? Complete { get; init; }

    /// <summary>下一个要推进的逻辑帧。第 0 帧在动作开始时已经画过、结算过。</summary>
    public int Index { get; set; } = 1;

    public bool Finished { get; set; }
}
