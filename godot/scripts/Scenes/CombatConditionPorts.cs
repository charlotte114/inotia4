using System;
using Godot;
using Inotia4.Domain.Combat;

namespace Inotia4.Scenes;

/// <summary>
/// 状态容器要的资源端口：状态层能问角色上限、也能立刻改动当前的生命与魔力。
/// 容量从角色卡读，<c>OnApply</c> 按增益的 <c>onApply</c> 立刻调整生命与魔力。
/// </summary>
public sealed class SceneBuffResourcePort(WorldScene scene) : IBuffResourcePort
{
    /// <summary>
    /// 读该角色当前的生命／魔力上限。上限要先把被动与增益叠上去，
    /// 再把结果写回角色的战斗上限——走 <see cref="WorldScene.ResourceCapacityOf"/>。
    /// </summary>
    public ResourceCapacities CaptureResourceCapacities(string actorId) =>
        new(scene.ResourceCapacityOf(actorId, "maxHealth"), scene.ResourceCapacityOf(actorId, "maxMana"));

    /// <summary>
    /// 增益挂上时的一次性调整，两种：按上限比例回血（只加不减），以及立即给一份魔力。
    /// </summary>
    public void OnApply(string actorId, BattleBuffEffect effect, ResourceCapacities entry)
    {
        foreach (var application in effect.OnApply ?? [])
        {
            switch (application)
            {
                case RestoreHealthFromMaxHealthOnApply restore:
                {
                    var amount = CombatOperations.Apply(entry.MaxHealth, restore.Operation) - entry.MaxHealth;
                    if (amount > 0) scene.RestoreHealth(actorId, amount);
                    break;
                }

                case AddManaOnApply add:
                {
                    // 立即给当前 MP 加这份定值；满蓝时按上限夹取，不改变结果的成功与否。
                    var amount = Math.Max(0, add.Value);
                    if (amount > 0) scene.RestoreMana(actorId, amount);
                    break;
                }
            }
        }
    }
}

/// <summary>
/// 无敌开关的宿主。GM 开关用，刻意不进存档。
/// </summary>
public sealed class SceneInvincibilityPort(WorldScene scene) : IInvincibilityPort
{
    public bool Has(string actorId) => scene.IsInvincible(actorId);

    public void Add(string actorId) => scene.SetInvincible(actorId, true);

    public void Delete(string actorId) => scene.SetInvincible(actorId, false);
}
