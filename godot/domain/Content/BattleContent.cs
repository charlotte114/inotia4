using System.Text.Json;
using System.Text.Json.Serialization;
using InotiaStory.Domain.Combat;

namespace InotiaStory.Domain.Content;

/// <summary>
/// battle.json 里战斗相关的部分：敌人、普攻规则（<c>basicAttacks</c> + 职业绑定）、
/// 特效索引（<c>attackEffects</c>）与命中反馈素材（<c>feedback</c>）。
/// </summary>
public sealed class BattleContent
{
    [JsonPropertyName("enemies")] public EnemyDefinition[] Enemies { get; init; } = Array.Empty<EnemyDefinition>();

    /// <summary>普攻规则字典，按武器动作命名；职业与敌人用它引用其中一份。</summary>
    [JsonPropertyName("basicAttacks")]
    public Dictionary<string, BasicAttackDefinition> BasicAttacks { get; init; } = new();

    /// <summary>职业的战斗定义。这一轮只取外观与普攻绑定，技能表在技能系统那一轮接。</summary>
    [JsonPropertyName("classes")] public BattleClassDefinition[] Classes { get; init; } = Array.Empty<BattleClassDefinition>();

    /// <summary>
    /// 特效索引：特效名 → 四个方向的片段。技能与普攻里的 <c>effect</c> 字段按它取素材。
    /// 对应原版 <c>BattleCatalog.attackEffects</c>（158 条）。
    /// </summary>
    [JsonPropertyName("attackEffects")]
    public Dictionary<string, EffectDirections> AttackEffects { get; init; } = new();

    /// <summary>命中反馈素材（数字、冲击、暴击光环等）。对应原版 <c>battleCatalog.feedback</c>。</summary>
    [JsonPropertyName("feedback")] public BattleFeedbackDefinition? Feedback { get; init; }

    /// <summary>
    /// 取一个特效在指定朝向上的片段；没有这个朝向时退回 <c>south</c>，
    /// 两者都没有返回 <c>null</c>（原版也是按方向取、取不到就不画）。
    /// </summary>
    public EffectClip? EffectClip(string effect, string facing)
    {
        if (!AttackEffects.TryGetValue(effect, out var directions)) return null;
        if (directions.Clips.TryGetValue(facing, out var clip)) return clip;
        return directions.Clips.GetValueOrDefault("south");
    }
}

/// <summary>一个特效的四向片段（原版 <c>attackEffects[name].clips</c>）。</summary>
public sealed class EffectDirections
{
    [JsonPropertyName("clips")] public Dictionary<string, EffectClip> Clips { get; init; } = new();
}

/// <summary>
/// 命中反馈素材。对应原版 <c>battleCatalog.feedback</c>：伤害数字、普通／技能／暴击冲击、
/// 暴击光环与爆闪、落空特效、震屏偏移。
/// </summary>
public sealed class BattleFeedbackDefinition
{
    /// <summary>伤害数字按阵营分五组（敌方／敌方暴击／我方／我方暴击／落空）。</summary>
    [JsonPropertyName("digits")] public BattleDamageDigits Digits { get; init; } = new();

    [JsonPropertyName("normalImpacts")] public string[] NormalImpacts { get; init; } = [];

    [JsonPropertyName("skillImpact")] public string? SkillImpact { get; init; }

    [JsonPropertyName("criticalImpact")] public string? CriticalImpact { get; init; }

    [JsonPropertyName("criticalRing")] public string? CriticalRing { get; init; }

    [JsonPropertyName("criticalBursts")] public string[] CriticalBursts { get; init; } = [];

    [JsonPropertyName("missEffect")] public string? MissEffect { get; init; }

    /// <summary>暴击震屏的位移偏移表，逐帧取。</summary>
    [JsonPropertyName("shakeOffsets")] public BattleShakeOffset[] ShakeOffsets { get; init; } = [];
}

/// <summary>伤害数字素材池。对应原版 <c>feedback.digits</c> 的五个键。</summary>
public sealed class BattleDamageDigits
{
    [JsonPropertyName("enemy")] public string[] Enemy { get; init; } = [];

    [JsonPropertyName("enemyCritical")] public string[] EnemyCritical { get; init; } = [];

    [JsonPropertyName("party")] public string[] Party { get; init; } = [];

    [JsonPropertyName("partyCritical")] public string[] PartyCritical { get; init; } = [];

    [JsonPropertyName("miss")] public string[] Miss { get; init; } = [];
}

/// <summary>一帧震屏偏移。对应原版 <c>feedback.shakeOffsets</c> 里的 <c>Point</c>。</summary>
public sealed class BattleShakeOffset
{
    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }
}

/// <summary>
/// 一份普攻规则（原版 <c>BasicAttackDefinition</c>，见 <c>src/domain/battle.ts</c>）。
///
/// 伤害（<see cref="Damage"/>）与派发（<see cref="Dispatch"/>）按原始 JSON 留着不动：
/// 伤害公式属于战斗结算那一轮，现在仍由 <see cref="HitResolver"/> 按面板属性算。
/// 这一轮真正生效的是节奏与射程：周期帧数、出手帧、接近距离、选敌半径。
/// </summary>
public sealed class BasicAttackDefinition
{
    /// <summary>伤害定义原样保留（数值运算链未迁）。</summary>
    [JsonPropertyName("damage")] public JsonElement Damage { get; init; }

    [JsonPropertyName("dispatch")] public ActionDispatchDefinition? Dispatch { get; init; }

    [JsonPropertyName("hitEffectStyle")] public string? HitEffectStyle { get; init; }

    /// <summary><c>skill</c> 或 <c>weapon</c>：击中时掉哪种魔力宝石。</summary>
    [JsonPropertyName("manaGemDrop")] public string? ManaGemDrop { get; init; }

    /// <summary><c>fixed-animation</c> 表示按完整素材帧播放；缺省时周期由攻速决定。</summary>
    [JsonPropertyName("timing")] public string? Timing { get; init; }

    /// <summary>一个逻辑帧的时长。</summary>
    [JsonPropertyName("frameDurationMs")] public int FrameDurationMs { get; init; } = CombatClock.LogicFrameMs;

    /// <summary>一次普攻占用的逻辑帧数，含挥动和末帧停留。</summary>
    [JsonPropertyName("cycleFrames")] public int CycleFrames { get; init; }

    /// <summary>八像素量化的接近距离，含近身余量。</summary>
    [JsonPropertyName("approachDistanceUnits")] public int ApproachDistanceUnits { get; init; }

    /// <summary>选敌半径（像素，走 <see cref="BasicAttackRules.TargetScore"/>）。</summary>
    [JsonPropertyName("searchRadiusPx")] public float SearchRadiusPx { get; init; }

    /// <summary>出手帧：挥击或发射投射物的逻辑帧。</summary>
    [JsonPropertyName("strikeFrame")] public int StrikeFrame { get; init; }

    /// <summary>每击各自派发；动作周期可以在后续击之前结束。</summary>
    [JsonPropertyName("strikes")] public BasicAttackStrike[]? Strikes { get; init; }

    /// <summary>挥击特效帧；<c>null</c> 表示这个动作没有挥击。</summary>
    [JsonPropertyName("swingFrame")] public int? SwingFrame { get; init; }

    /// <summary>同帧挥击特效在整次命中派发及其收尾之后播放。</summary>
    [JsonPropertyName("swingOrder")] public string? SwingOrder { get; init; }

    [JsonPropertyName("projectilePlacement")] public string? ProjectilePlacement { get; init; }

    [JsonPropertyName("swingPlacement")] public string? SwingPlacement { get; init; }

    [JsonPropertyName("impactPlacement")] public string? ImpactPlacement { get; init; }

    /// <summary>出手时以自身为中心收集一批敌人（范围普攻）。</summary>
    [JsonPropertyName("targeting")] public BasicAttackTargeting? Targeting { get; init; }

    /// <summary>挥击特效名，按方向抽一条播放。</summary>
    [JsonPropertyName("swings")] public string[] Swings { get; init; } = [];

    /// <summary>命中特效名；每击按 <c>impacts</c> 随机池播一条。</summary>
    [JsonPropertyName("impacts")] public string[] Impacts { get; init; } = [];

    /// <summary>每次接触全部播放的目标效果（原版 <c>targetEffects</c>）。</summary>
    [JsonPropertyName("targetEffects")] public List<SkillVisualEffect>? TargetEffects { get; init; }

    /// <summary>近身过渡（冲锋一类）；<c>null</c> 表示原地出手。</summary>
    [JsonPropertyName("transition")] public SkillTransition? Transition { get; init; }

    /// <summary>投射物定义；<c>null</c> 表示近战。</summary>
    [JsonPropertyName("projectile")] public BasicAttackProjectile? Projectile { get; init; }

    /// <summary>挥击是否在命中派发之后播（原版 <c>swingOrder === 'after-strike'</c>）。</summary>
    public bool SwingAfterStrike => SwingOrder == "after-strike";
}

/// <summary>
/// 普攻的投射物：飞行特效、步长与步时、从施法者出发的偏移。
/// 对应原版 <c>BasicAttackDefinition.projectile</c>。
/// </summary>
public sealed class BasicAttackProjectile
{
    [JsonPropertyName("effect")] public string Effect { get; init; } = string.Empty;

    [JsonPropertyName("stepDistancePx")] public float StepDistancePx { get; init; }

    [JsonPropertyName("stepDurationMs")] public int StepDurationMs { get; init; }

    [JsonPropertyName("offsetX")] public float OffsetX { get; init; }

    [JsonPropertyName("offsetY")] public float OffsetY { get; init; }
}

/// <summary>范围普攻的选敌参数（原版 <c>targeting</c>）。</summary>
public sealed class BasicAttackTargeting
{
    [JsonPropertyName("target")] public string Target { get; init; } = "area";

    [JsonPropertyName("targetRangePx")] public float TargetRangePx { get; init; }

    /// <summary><c>octagonal-grid</c> 表示按八方向量化距离判定。</summary>
    [JsonPropertyName("targetRangeMetric")] public string TargetRangeMetric { get; init; } = string.Empty;
}

/// <summary>
/// 一个职业的战斗定义见 <see cref="BattleClassDefinition"/>（与技能目录共用同一份 JSON 形状）；
/// 这里只补上战斗表现要用的外观与普攻绑定。
/// </summary>
public sealed class EnemyDefinition
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>树丛、罐子这类可破坏物没有等级，解析成 <c>null</c>。</summary>
    [JsonPropertyName("level")] public int? Level { get; init; }

    [JsonPropertyName("maxHealth")] public int MaxHealth { get; init; }

    [JsonPropertyName("attributes")] public EnemyAttributes Attributes { get; init; } = new();

    [JsonPropertyName("actor")] public ActorDefinition Actor { get; init; } = new();

    [JsonPropertyName("behavior")] public EnemyBehavior Behavior { get; init; } = new();

    /// <summary>这只怪的普攻绑定；景物怪与纯展示单位没有。</summary>
    [JsonPropertyName("basicAttack")] public BasicAttackBinding? BasicAttack { get; init; }

    /// <summary>
    /// 转成命中结算用的数值：走 <see cref="EnemyStatsCalculator"/> 的同一套公式
    /// （等级、精英、队伍人数都在那里算），命中／闪避基值也按等级取，不再用固定值。
    /// </summary>
    public Fighter ToFighter(int playerLevel = 1, int partySize = 1, bool elite = false, int? level = null)
    {
        var stats = EnemyStatsCalculator.Calculate(this, new EnemyStatsOptions(
            Level: level, PartySize: partySize, PlayerLevel: playerLevel, Elite: elite));

        // 防御率由 Fighter.Resolved() 统一放大，所以这里给原始防御与防御率，
        // 不能把已经乘过防御率的 EnemyStats.Defense 再填一遍。
        return new Fighter
        {
            Level = stats.Level,
            PhysicalAttack = stats.PhysicalAttack,
            MagicAttack = stats.MagicAttack,
            Defense = Attributes.Defense,
            DefenseRate = Attributes.DefenseRate,
            PhysicalResistanceBonus = Attributes.PhysicalResistanceBonus,
            MagicResistance = stats.MagicResistance,
            MaxHealth = stats.MaxHealth,
            HitBase = stats.HitBase,
            HitBonus = Attributes.HitBonus,
            EvasionBase = stats.EvasionBase,
            EvasionBonus = stats.EvasionBonus,
            CriticalRate = Attributes.CriticalRate,
            CriticalResistance = Attributes.CriticalResistance,
            CriticalDamage = Attributes.CriticalDamage,
            CriticalDamageResistance = Attributes.CriticalDamageResistance,
            WeaponBlock = Attributes.WeaponBlock,
            ShieldBlock = Attributes.ShieldBlock,
        }.Resolved();
    }
}

public sealed class EnemyAttributes
{
    [JsonPropertyName("maxMana")] public int MaxMana { get; init; }

    [JsonPropertyName("physicalAttack")] public int PhysicalAttack { get; init; }

    [JsonPropertyName("magicAttack")] public int MagicAttack { get; init; }

    [JsonPropertyName("defense")] public int Defense { get; init; }

    [JsonPropertyName("defenseRate")] public int DefenseRate { get; init; }

    [JsonPropertyName("physicalResistanceBonus")] public int PhysicalResistanceBonus { get; init; }

    [JsonPropertyName("magicResistance")] public int MagicResistance { get; init; }

    [JsonPropertyName("hitBonus")] public int HitBonus { get; init; }

    [JsonPropertyName("evasionBonus")] public int EvasionBonus { get; init; }

    [JsonPropertyName("criticalRate")] public int CriticalRate { get; init; }

    [JsonPropertyName("criticalResistance")] public int CriticalResistance { get; init; }

    [JsonPropertyName("criticalDamage")] public int CriticalDamage { get; init; }

    [JsonPropertyName("criticalDamageResistance")] public int CriticalDamageResistance { get; init; }

    [JsonPropertyName("weaponBlock")] public int WeaponBlock { get; init; }

    [JsonPropertyName("shieldBlock")] public int ShieldBlock { get; init; }
}

public sealed class EnemyBehavior
{
    [JsonPropertyName("aggression")] public string Aggression { get; init; } = "passive";

    /// <summary>同地图内立即参战；缺省时按自身警戒范围发现敌人。</summary>
    [JsonPropertyName("engagement")] public string? Engagement { get; init; }

    /// <summary>察觉距离，单位是「单位」——1 单位 = 8 像素。</summary>
    [JsonPropertyName("awarenessRangeUnits")] public int AwarenessRangeUnits { get; init; }

    [JsonPropertyName("moveSpeedPxPerSecond")] public float MoveSpeedPxPerSecond { get; init; }

    [JsonPropertyName("canMove")] public bool CanMove { get; init; } = true;

    /// <summary>能不能转身面向目标；为假时出手保持原朝向。</summary>
    [JsonPropertyName("canTurn")] public bool CanTurn { get; init; } = true;

    /// <summary>闲逛节奏；没有这份配置的敌人原地待机。</summary>
    [JsonPropertyName("wander")] public EnemyWander? Wander { get; init; }
}

public sealed class EnemyWander
{
    /// <summary>每次闲逛决策前的待机时间（毫秒）。</summary>
    [JsonPropertyName("idleDurationMs")] public int IdleDurationMs { get; init; }
}
