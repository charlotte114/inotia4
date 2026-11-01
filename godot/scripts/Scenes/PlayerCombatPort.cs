using System;
using System.Collections.Generic;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.World;

namespace InotiaStory.Scenes;

/// <summary>
/// 主角看到的战斗世界。对应原版 <c>world-combat.createPartyController</c> 里给
/// <c>new CombatController(id, attack, port)</c> 的那份端口——它把「控制器要问的事」
/// 翻译成场景里的走位、地形与表现，控制器本身只管节奏与目标选取。
///
/// 这一轮只接普攻：技能相关成员（法力、冷却、单元结算）保持缺省，
/// 因为技能栏与法力系统还没接到世界，先用错的数跑起来不如先不接。
/// </summary>
public sealed class PlayerCombatPort(WorldScene scene) : ICombatPort
{
    public Combatant? Actor(string id) => scene.FindCombatant(id);

    public IReadOnlyList<Combatant> Candidates() => scene.AllCombatants();

    /// <summary>剧情演出期间世界冻结，动作也不推进（原版 <c>runtime.paused</c>）。</summary>
    public bool IsPaused() => scene.StoryPlaying;

    /// <summary>即时生命仍为正；已经倒下（或正在等死亡收尾）的不算活。</summary>
    public bool IsAlive(string id) => scene.IsCombatantAlive(id);

    /// <summary>狙击这类被动的射程加成（原版 <c>actorAttribute(id,'attackRangeBonusUnits')</c>）。</summary>
    public int RangeBonusUnits(string id) => scene.AttributeOf(id, "attackRangeBonusUnits");

    public string Facing() => scene.PlayerFacing;

    /// <summary>追近：原版是 <c>movement.toward</c>——每帧朝目标直线走一步，不寻路。</summary>
    public void MoveToward(Vec2 position) => scene.ApproachCombatTarget(position);

    public void Stop() => scene.StopCombatApproach();

    /// <summary>整盒能否站住；原版用当前角色的碰撞盒去问通行表。</summary>
    public bool CanStand(Vec2 position, string? clearanceActorId = null) =>
        scene.CanPlayerStandAt(position);

    /// <summary>可达性：走位用同一套 A* 搜索，能搜到路就算可达。</summary>
    public bool? CanReach(Vec2 position) => scene.CanPlayerReach(position);

    public Rect? NavigationBounds() => scene.MapBounds;

    public void Face(string direction) => scene.FacePlayer(direction);

    public void Relocate(Vec2 position, string? clearanceActorId = null) => scene.PlacePlayer(position);

    /// <summary>
    /// 开始播一个动作。原版在这一层顺手把攻速塞进动作（<c>getAttackSpeedRate</c>），
    /// 并由 <c>runtime.play</c> 按逻辑帧推进。这里同样交给运行时排期。
    /// </summary>
    public Action Play(CombatAction action, Action<int> frame, Action complete) =>
        scene.PlayCombatAction(action, frame, complete);

    /// <summary>
    /// 一帧的动作内容派发：交给 <c>CombatActionDispatcher</c>（挥击、投射物、命中、
    /// 屏幕特效、召唤都在里面）。原版同样包在一层命中结算作用域里。
    /// </summary>
    public void Frame(
        CombatAction action,
        int index,
        Action<string, string?> contact,
        SkillUnitsReady unitsReady,
        Action? areaContact = null) =>
        scene.DispatchCombatFrame(action, index, contact, unitsReady, areaContact);

    /// <summary>一次命中：谁打谁、用哪只手。结算与表现都在场景里。</summary>
    public void Contact(AttackContact contact) => scene.SettlePlayerContact(contact.TargetId, contact.Hand);

    /// <summary>停止动作时撤掉表现层残留（原版 <c>clearEffects</c>）。</summary>
    public void ClearEffects() => scene.ClearPlayerActionVisuals();
}
