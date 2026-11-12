using System;
using Godot;
using Inotia4.Application;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

/// <summary>
/// 一个可战斗的敌人：在普通人物之上加了生命值。数值来自 battle.json，
/// 命中结算交给领域层的 <see cref="HitResolver"/>。
///
/// 原版不给敌人画头顶血条：要看的血在屏幕正中的目标窗里（见 <c>StatusHud</c> 的 target）。
/// 精英怪例外——按用户要求给它们（以及 Boss）头顶挂一枚金色警示标记，
/// 判定与落点在 <see cref="EliteWarning"/>，画法在 <see cref="EliteMarker"/>。
/// </summary>
public partial class EnemyNode : ActorNode
{

    /// <summary>战斗数值来源。不叫 Definition 是因为基类已经用它表示外观定义。</summary>
    public EnemyDefinition EnemyInfo { get; private set; } = new();

    public Fighter Fighter { get; private set; } = new();

    public int Health { get; private set; }

    public bool Dead => Health <= 0;

    /// <summary>精英怪的头顶警示标记；普通怪为 <c>null</c>。</summary>
    public EliteMarker? EliteMark { get; private set; }

    /// <summary>这只怪要不要警示（精英与 Boss 都要）。</summary>
    public bool Warns { get; private set; }

    public void SetupEnemy(EnemyDefinition definition, TextureCache textures, Fighter? fighter = null,
        Func<string, Texture2D?>? markerTexture = null, bool warns = false)
    {
        EnemyInfo = definition;
        Fighter = fighter ?? definition.ToFighter();
        Health = Fighter.MaxHealth;
        Setup(definition.Actor, textures);
        SetupWarning(definition, markerTexture, warns);
    }

    /// <summary>
    /// 挂上精英标记。判定由调用方给（场景按掉落表的 <c>threat</c> 算），
    /// 因为同一个敌人定义在不同地图上可能属于不同档位（档位怪）。
    /// </summary>
    public void SetupWarning(EnemyDefinition definition, Func<string, Texture2D?>? markerTexture, bool warns)
    {
        Warns = warns;
        if (!warns || markerTexture is null) return;
        if (EliteMark is not null && GodotObject.IsInstanceValid(EliteMark)) return;

        EliteMark = new EliteMarker().Build(markerTexture);
        EliteMark.PlaceAt(definition.Actor, Facing);
        AddChild(EliteMark);
    }

    /// <summary>
    /// 把召唤物按主人等级派生的属性盖到战斗数值上（原版 <c>CHAR_GetAttrFromSummonMonster</c>
    /// 的落点）：未列出的项沿用召唤物自己的数据。
    /// </summary>
    public void ApplySummonStats(SummonStats stats)
    {
        var fighter = Fighter;
        Fighter = new Fighter
        {
            Level = fighter.Level,
            PhysicalAttack = stats.PhysicalAttack ?? fighter.PhysicalAttack,
            MagicAttack = stats.MagicAttack ?? fighter.MagicAttack,
            Defense = fighter.Defense,
            DefenseRate = fighter.DefenseRate,
            PhysicalResistanceBonus = stats.PhysicalResistanceBonus,
            MagicResistance = stats.MagicResistance,
            MaxHealth = stats.MaxHealth,
            HitBase = fighter.HitBase,
            HitBonus = fighter.HitBonus,
            EvasionBase = fighter.EvasionBase,
            EvasionBonus = fighter.EvasionBonus,
            CriticalRate = fighter.CriticalRate,
            CriticalResistance = fighter.CriticalResistance,
            CriticalDamage = fighter.CriticalDamage,
            CriticalDamageResistance = fighter.CriticalDamageResistance,
            WeaponBlock = fighter.WeaponBlock,
            ShieldBlock = fighter.ShieldBlock,
        }.Resolved();
        Health = Fighter.MaxHealth;
        SummonAttributes = stats;
    }

    /// <summary>
    /// 这只召唤物当初按主人等级派生出的那组属性（原版 <c>summonOwnerStats</c> 的结果）。
    /// 读档重建时原样盖回去：主人的等级与装备此刻可能已经变了，重算出来的数值就不对了。
    /// </summary>
    public SummonStats? SummonAttributes { get; private set; }

    /// <summary>召唤的主人战斗身份；<c>null</c> 表示野生怪。</summary>
    public string? SummonedBy { get; set; }

    /// <summary>召唤剩余寿命（毫秒）；<c>null</c> 表示常驻。</summary>
    public int? SummonRemainingMs { get; set; }

    /// <summary>生成点 id：地图自带的怪、宝箱怪都按它回写会话里的血魔与死亡计时。</summary>
    public string? SpawnKey { get; set; }

    /// <summary>战斗身份：有生成点的用生成点 id（同一只怪跨帧稳定），临时怪退回节点名。</summary>
    public string CombatId => SpawnKey ?? Name;

    /// <summary>这只怪的普攻（规则 + 四向动画序列）；景物怪与纯展示单位没有。</summary>
    public ResolvedBasicAttack? Attack { get; private set; }

    /// <summary>
    /// 出手控制器（原版 <c>EnemyController</c> 里的 <c>combat</c>）。
    /// 接近与出手节奏都在域层，场景只提供移动、播放与命中结算。
    /// 玩家侧召唤物用 <see cref="SummonAi"/>，普通敌人用 <see cref="Ai"/>；两者的战斗控制器共用一个属性出口。
    /// </summary>
    public CombatController? Combat => Ai?.CombatController ?? SummonAi?.CombatController;

    /// <summary>
    /// 行为控制器（原版 <c>EnemyController</c>）：选敌、仇恨、巡逻、回家与跨帧寻路都在域层，
    /// 场景只负责「把路径变成位移」和「把命中变成伤害」。
    /// </summary>
    public EnemyController? Ai { get; private set; }

    /// <summary>
    /// 玩家侧召唤物的受命 AI（原版 <c>controller: FriendlySummonController</c>——
    /// 原版两种控制器共用一个 <c>controller</c> 字段，C# 侧类型不同，分两个属性存放）。
    /// </summary>
    public FriendlySummonController? SummonAi { get; private set; }

    /// <summary>出生点（原版 <c>port.home()</c>）：追丢之后要回到这里。</summary>
    public Vec2 Home { get; set; }

    /// <summary>接上行为控制器；普攻为空时这只怪永远不出手（景物怪就是这种）。</summary>
    public void AttachAi(EnemyBehavior behavior, ResolvedBasicAttack? attack, IEnemyPort port)
    {
        Attack = attack;
        Ai = new EnemyController(CombatId, behavior, attack, port, skills: EnemyInfo.Skills);
    }

    /// <summary>接上玩家侧召唤物的受命 AI（原版 <c>new FriendlySummonController(...)</c>）。</summary>
    public void AttachSummonAi(EnemyBehavior behavior, ResolvedBasicAttack? attack, IFriendlySummonPort port,
        string ownerId, string role)
    {
        Attack = attack;
        SummonAi = new FriendlySummonController(CombatId, ownerId, role, behavior, attack, port);
    }

    private Vec2? _moveTarget;
    private Func<Vec2?>? _waypoints;

    /// <summary>交给物理系统一条路径：每个物理步回调一次取下一个路径点。</summary>
    public void FollowPath(Func<Vec2?> nextWaypoint)
    {
        _waypoints = nextWaypoint;
        _moveTarget = null;
    }

    /// <summary>直接朝一点走（原版 <c>movement.toward</c>）。</summary>
    public void MoveToward(Vec2 target)
    {
        _moveTarget = target;
        _waypoints = null;
    }

    /// <summary>停下（原版 <c>movement.stop</c>）：清掉当前的移动意图。</summary>
    public void HaltMotion()
    {
        _moveTarget = null;
        _waypoints = null;
    }

    /// <summary>物理步要走的下一站；没有移动意图时返回 <c>null</c>。</summary>
    public Vec2? NextMotionTarget() => _waypoints is not null ? _waypoints() : _moveTarget;

    /// <summary>
    /// 物理步更新动画。原版对 <c>canTurn: false</c> 的敌人（炮台一类）不改朝向，
    /// 所以这里走完之后把朝向还原成走之前的那一面。
    /// </summary>
    public void StepMotion(Vec2 axis, bool moving, bool canTurn)
    {
        var facing = Facing;
        UpdateMotion(axis, moving);
        if (canTurn && Facing != facing) SyncEliteMark();

        if (canTurn || Facing == facing) return;

        // 朝向还原成走之前那一面，动画也跟着回到那一面的退待机／行走。
        SetFacing(facing);
        var wanted = (moving ? "walk-" : "idle-") + facing;
        if (moving && Definition.HasClip(wanted) && Visual.Animation != wanted) Visual.Play(wanted);
    }

    /// <summary>朝向变了，头顶警示标记跟着挪（各朝向的帧高不同，头顶高度也不同）。</summary>
    public void SyncEliteMark() => EliteMark?.PlaceAt(Definition, Facing);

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
        // 受击闪白由颜色矩阵那一套负责（原版 <c>statusColors.flash</c>），这里不再另做闪红。
        return applied;
    }
}
