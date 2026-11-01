using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;
using InotiaStory.Rendering;

namespace InotiaStory.Scenes;

/// <summary>
/// 世界场景作为动作派发的落点。对应原版 <c>world-combat.dispatcherFor</c> 传给
/// <c>CombatActionDispatcher</c> 的那个 port：派发器只决定「这一帧放什么、结算什么」，
/// 画特效、播动作、找召唤落点这些都在这里落地。
///
/// 派发器不持有时钟：投射物与过渡由 <see cref="CombatRuntime"/> 推进，
/// 这里只把进度事件翻译成场景里的飞行特效。
/// </summary>
public sealed class SceneActionPort(WorldScene scene) : ICombatActionPort
{
    public CombatRuntime Runtime => scene.CombatRuntime;

    public BattleContent Catalog => scene.BattleContent;

    public Combatant? Actor(string id) => scene.FindCombatant(id);

    public IReadOnlyList<Combatant> Candidates() => scene.AllCombatants();

    public Func<double> Random => scene.RandomSource;

    public (int Width, int Height) Viewport()
    {
        var size = scene.GetViewportRect().Size;
        return ((int)size.X, (int)size.Y);
    }

    /// <summary>
    /// 把动作推到第几帧。原版 <c>pose</c> 就是 <c>presenter.projectFrame</c>：按逻辑帧号
    /// 选素材帧（不是让引擎按素材帧率自己播）。普攻取四向攻击片段，技能取
    /// <c>skill-&lt;id&gt;-&lt;朝向&gt;</c>；片段不存在就保持当前画面。
    /// </summary>
    public void Pose(CombatAction action, int index) => scene.PoseCombatFrame(action, index);

    public void Effect(string name, string variant, Vec2 position, string? placement = null, string? recipientId = null) =>
        scene.SpawnAttackEffect(name, variant, position, placement, recipientId);

    public void Flight(FlightEvent flight) => scene.ApplyFlightEvent(flight);

    public void Screen(float transparency) => scene.FlashScreen(transparency);

    public void Notify(string name, IReadOnlyDictionary<string, object?> data) => scene.NotifyCombat(name, data);

    public bool CanSummonAt(Vec2 position, CollisionBox bounds) => scene.CanSummonAt(position, bounds);

    public Vec2? NearestSummonSpot(Vec2 position, CollisionBox bounds, Vec2? preferred = null) =>
        scene.NearestSummonSpot(position, bounds, preferred);

    public void BeginSummons(string ownerId) => scene.BeginSummons(ownerId);

    public string? Summon(string ownerId, string enemyId, Vec2 position) =>
        scene.SummonCreature(ownerId, enemyId, position);
}
