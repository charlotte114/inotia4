namespace InotiaStory.Domain.Combat;

/// <summary>
/// 普攻连打的输入门控（原版 <c>src/domain/basic-attack-repeat.ts</c> 整文件）。
///
/// 原版攻击键只在角色站立时发起一次默认攻击，触摸层按住会持续重复按键事件，
/// 所以出手一结束、人还站着就接下一击。这里按同一门控做成「开始攻击之后站定自动连打」：
/// 摇杆一动会清当前目标，连打随之停止，要再按一次攻击键才会重新开始。
/// </summary>
public sealed class BasicAttackRepeat
{
    private bool _engaged;

    /// <summary>连打是否还开着；只用于调试与自检。</summary>
    public bool Active => _engaged;

    /// <summary>玩家发起一次普攻时调用；按交互键不算（原版 <c>engage</c>）。</summary>
    public void Engage() => _engaged = true;

    /// <summary>停手：摇杆一动（目标被清掉）时调用（原版 <c>release</c>）。</summary>
    public void Release() => _engaged = false;

    /// <summary>
    /// 每帧问一次：这一帧要不要自动接下一击。
    /// 目标没了就自己解除，直到下次按攻击键（原版 <c>next</c>）。
    /// </summary>
    /// <param name="targetId">当前选中的目标；空表示连打结束。</param>
    /// <param name="attackState">当前动作阶段，只有站定（idle）才接下一击。</param>
    public bool Next(string? targetId, CombatState attackState)
    {
        if (!_engaged) return false;
        if (string.IsNullOrEmpty(targetId))
        {
            Release();
            return false;
        }

        return attackState == CombatState.Idle;
    }
}
