using System;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;

namespace InotiaStory.Scenes;

/// <summary>
/// 一个可战斗的敌人：在普通人物之上加了生命值、受击闪红和头顶血条。
/// 数值来自 battle.json，命中结算交给领域层的 <see cref="HitResolver"/>。
/// </summary>
public partial class EnemyNode : ActorNode
{
    private const float BarWidth = 26f;
    private const float BarHeight = 4f;
    private const float BarOffsetY = -52f;

    /// <summary>战斗数值来源。不叫 Definition 是因为基类已经用它表示外观定义。</summary>
    public EnemyDefinition EnemyInfo { get; private set; } = new();

    public Fighter Fighter { get; private set; } = new();

    public int Health { get; private set; }

    public bool Dead => Health <= 0;

    /// <summary>下一次可出手的倒计时（毫秒）。负值表示随时能打。</summary>
    public float AttackCooldownMs;

    public void SetupEnemy(EnemyDefinition definition, TextureCache textures)
    {
        EnemyInfo = definition;
        Fighter = definition.ToFighter();
        Health = Fighter.MaxHealth;
        Setup(definition.Actor, textures);
    }

    /// <summary>扣血并返回真正扣掉的量（不会扣成负数）。</summary>
    public int ApplyDamage(int damage)
    {
        if (Dead) return 0;

        var applied = Math.Min(damage, Health);
        Health -= applied;
        QueueRedraw();
        FlashHurt();
        return applied;
    }

    private void FlashHurt()
    {
        Sprite.Modulate = new Color(1f, 0.55f, 0.55f);
        CreateTween().TweenProperty(Sprite, "modulate", new Color(1f, 1f, 1f), 0.18f);
    }

    public override void _Draw()
    {
        if (Fighter.MaxHealth <= 0) return;

        DrawRect(new Rect2(-BarWidth / 2f, BarOffsetY, BarWidth, BarHeight), new Color(0f, 0f, 0f, 0.65f));

        var ratio = Mathf.Clamp((float)Health / Fighter.MaxHealth, 0f, 1f);
        if (ratio <= 0f) return;

        DrawRect(
            new Rect2(-BarWidth / 2f + 1f, BarOffsetY + 1f, (BarWidth - 2f) * ratio, BarHeight - 2f),
            new Color(0.86f, 0.22f, 0.22f));
    }
}
