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

    /// <summary>血条与贴图顶端之间的空隙（局部像素，会随镜头缩放）。</summary>
    private const float BarGap = 6f;

    /// <summary>战斗数值来源。不叫 Definition 是因为基类已经用它表示外观定义。</summary>
    public EnemyDefinition EnemyInfo { get; private set; } = new();

    public Fighter Fighter { get; private set; } = new();

    public int Health { get; private set; }

    public bool Dead => Health <= 0;

    public void SetupEnemy(EnemyDefinition definition, TextureCache textures)
    {
        EnemyInfo = definition;
        Fighter = definition.ToFighter();
        Health = Fighter.MaxHealth;
        Setup(definition.Actor, textures);
        // 换片段会改帧尺寸与脚点偏移，血条要跟着重画。
        Sprite.AnimationChanged += QueueRedraw;
    }

    /// <summary>生成点 id：地图自带的怪、宝箱怪都按它回写会话里的血魔与死亡计时。</summary>
    public string? SpawnKey { get; set; }

    /// <summary>战斗身份：有生成点的用生成点 id（同一只怪跨帧稳定），临时怪退回节点名。</summary>
    public string CombatId => SpawnKey ?? Name;

    /// <summary>这只怪的普攻（规则 + 四向动画序列）；景物怪与纯展示单位没有。</summary>
    public ResolvedBasicAttack? Attack { get; private set; }

    /// <summary>
    /// 出手控制器（原版 <c>EnemyController</c> 里的 <c>combat</c>）。
    /// 接近与出手节奏都在域层，场景只提供移动、播放与命中结算。
    /// </summary>
    public CombatController? Combat { get; private set; }

    /// <summary>接上普攻：解析结果为空时这只怪不会出手（景物怪就是这种）。</summary>
    public void AttachCombat(ResolvedBasicAttack? attack, ICombatPort port)
    {
        Attack = attack;
        Combat = attack is null ? null : new CombatController(CombatId, attack, port);
    }

    /// <summary>
    /// 被动怪（<c>aggression: passive</c>）挨了打才还手：原版由敌人 AI 记目标，
    /// 这里只留一个「被招惹过」的记号。
    /// </summary>
    public bool Aggroed { get; private set; }

    /// <summary>按会话里记的当前血量恢复（原版名册 <c>restoreEnemy</c> 带血量回来）。</summary>
    public void RestoreHealth(int health)
    {
        Health = Math.Clamp(health, 0, Fighter.MaxHealth);
        QueueRedraw();
    }

    /// <summary>扣血并返回真正扣掉的量（不会扣成负数）。</summary>
    public int ApplyDamage(int damage)
    {
        if (Dead) return 0;

        var applied = Math.Min(damage, Health);
        Health -= applied;
        Aggroed = true;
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

        // 血条挂在贴图顶上：贴图偏移按锚点算（脚点在节点原点），所以不能写死 -52，
        // 否则大个子的血条会压在身子里、小个子又会飘在半空。
        var top = Sprite is null ? BarOffsetY : Sprite.Offset.Y - BarGap;

        DrawRect(new Rect2(-BarWidth / 2f, top, BarWidth, BarHeight), new Color(0f, 0f, 0f, 0.65f));

        var ratio = Mathf.Clamp((float)Health / Fighter.MaxHealth, 0f, 1f);
        if (ratio <= 0f) return;

        DrawRect(
            new Rect2(-BarWidth / 2f + 1f, top + 1f, (BarWidth - 2f) * ratio, BarHeight - 2f),
            new Color(0.86f, 0.22f, 0.22f));
    }
}
