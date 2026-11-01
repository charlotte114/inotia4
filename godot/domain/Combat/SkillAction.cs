using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 技能动作的视觉特效：作用对象 + 摆放层 + 特效名。
/// 对应 <c>src/domain/battle.ts</c> 的 <c>SkillVisualEffect</c>。
/// </summary>
public sealed class SkillVisualEffect
{
    /// <summary>特效名，索引 <c>attackEffects</c>。</summary>
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    /// <summary><c>caster</c> 或 <c>target</c>。</summary>
    [JsonPropertyName("recipient")] public required string Recipient { get; init; }

    /// <summary><c>attached</c>／<c>ground</c>／<c>above-characters</c>。</summary>
    [JsonPropertyName("placement")] public required string Placement { get; init; }
}

/// <summary>
/// 一个特效触发项：选哪批目标、多远、放哪些特效。
/// 对应 <c>SkillEffectCue</c>。
/// </summary>
public sealed class SkillEffectCue
{
    /// <summary><c>current</c>／<c>self</c>／<c>area</c>／<c>target-area</c>／<c>ally-heal</c> 等。</summary>
    [JsonPropertyName("target")] public required string Target { get; init; }

    [JsonPropertyName("targetRangePx")] public required float TargetRangePx { get; init; }

    /// <summary><c>search</c> 或 <c>reuse-previous</c>；相邻单元可以复用上一次的目标搜索。</summary>
    [JsonPropertyName("targetSelection")] public string? TargetSelection { get; init; }

    /// <summary>原版只有 <c>always</c> 一种。</summary>
    [JsonPropertyName("unitFeedbackPolicy")] public string? UnitFeedbackPolicy { get; init; }

    [JsonPropertyName("sound")] public string? Sound { get; init; }

    /// <summary><c>octagonal-grid</c> 时按八像素网格近似距离；省略表示圆形范围。</summary>
    [JsonPropertyName("targetRangeMetric")] public string? TargetRangeMetric { get; init; }

    [JsonPropertyName("effects")] public List<SkillVisualEffect> Effects { get; init; } = [];
}

/// <summary>
/// 一次动作派发的收尾：入口记隐身，完成直接单元或发射过渡后按序执行。
/// 对应 <c>ActionDispatchDefinition</c>。
/// </summary>
public sealed class ActionDispatchDefinition
{
    [JsonPropertyName("breaksStealth")] public required bool BreaksStealth { get; init; }

    [JsonPropertyName("casterEffects")] public List<SkillVisualEffect>? CasterEffects { get; init; }

    [JsonPropertyName("shake")] public bool? Shake { get; init; }

    [JsonPropertyName("vibrationMs")] public int? VibrationMs { get; init; }

    [JsonPropertyName("sound")] public string? Sound { get; init; }
}

/// <summary>
/// 技能动作里的一个执行事件。同一帧可以有多项，列表顺序就是原版的执行顺序。
/// 对应 <c>SkillEvent</c> 联合类型的十一个分支。
/// </summary>
public abstract class SkillEvent
{
    [JsonPropertyName("frame")] public required int Frame { get; init; }
}

/// <summary>时间轴反馈：震屏、振动、音效（只由当前操控的施法者触发）。</summary>
public sealed class FeedbackEvent : SkillEvent
{
    [JsonPropertyName("shake")] public bool? Shake { get; init; }

    [JsonPropertyName("vibrationMs")] public int? VibrationMs { get; init; }

    [JsonPropertyName("sound")] public string? Sound { get; init; }
}

/// <summary>把一批目标抓进「已捕获」名单，后续 <see cref="CapturedEffectEvent"/> 使用。</summary>
public sealed class CaptureTargetsEvent : SkillEvent
{
    [JsonPropertyName("target")] public required string Target { get; init; }

    [JsonPropertyName("targetRangePx")] public required float TargetRangePx { get; init; }

    [JsonPropertyName("limit")] public required int Limit { get; init; }
}

/// <summary>在被捕获的目标身上放特效。</summary>
public sealed class CapturedEffectEvent : SkillEvent
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("placement")] public required string Placement { get; init; }
}

/// <summary>召唤生物登场。</summary>
public sealed class SummonEvent : SkillEvent
{
    [JsonPropertyName("creatures")] public List<SummonCreature> Creatures { get; init; } = [];

    [JsonPropertyName("placement")] public required SummonPlacement Placement { get; init; }

    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("dispatch")] public ActionDispatchDefinition? Dispatch { get; init; }
}

/// <summary>帧 0 的动作特效，挂在施法者身上。</summary>
public sealed class CastEvent : SkillEvent
{
    [JsonPropertyName("effect")] public required SkillVisualEffect Effect { get; init; }
}

/// <summary>执行动作单元：按触发项选目标，再放出各单元的视觉效果。</summary>
public sealed class UnitsEvent : SkillEvent
{
    [JsonPropertyName("cues")] public List<SkillEffectCue> Cues { get; init; } = [];

    [JsonPropertyName("dispatch")] public ActionDispatchDefinition? Dispatch { get; init; }
}

/// <summary>动作单元之后附着到施法者自己的动作级特效。</summary>
public sealed class CasterEvent : SkillEvent
{
    [JsonPropertyName("effects")] public List<SkillVisualEffect> Effects { get; init; } = [];
}

/// <summary>四个挥击槽，按朝向取预烘焙的那一版。</summary>
public sealed class SwingEvent : SkillEvent
{
    [JsonPropertyName("effects")] public List<SkillVisualEffect> Effects { get; init; } = [];
}

/// <summary>逐目标特效，画在每个候选目标的当前位置。</summary>
public sealed class ImpactEvent : SkillEvent
{
    [JsonPropertyName("target")] public required string Target { get; init; }

    [JsonPropertyName("effect")] public required SkillVisualEffect Effect { get; init; }
}

/// <summary>从 <see cref="SkillEvent.Frame"/> 起每逻辑帧在施法者周围随机位置生成一个特效，直到 <see cref="Until"/>。</summary>
public sealed class SpawnEvent : SkillEvent
{
    [JsonPropertyName("until")] public required int Until { get; init; }

    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("placement")] public required string Placement { get; init; }

    [JsonPropertyName("marginPx")] public required float MarginPx { get; init; }
}

/// <summary>把全屏填充色的透明度改掉（100 是全透明）。</summary>
public sealed class ScreenEvent : SkillEvent
{
    [JsonPropertyName("fillTransparency")] public required int FillTransparency { get; init; }
}

/// <summary>召唤事件里列出的生物。</summary>
public sealed class SummonCreature
{
    [JsonPropertyName("enemyId")] public required string EnemyId { get; init; }
}

/// <summary>
/// 召唤物先在自己身边找落点，再按招式配置加偏移；单位是世界像素。
/// 对应 <c>SummonPlacement</c>。
/// </summary>
public sealed class SummonPlacement
{
    [JsonPropertyName("searchGapPx")] public required float SearchGapPx { get; init; }

    [JsonPropertyName("searchExtentPx")] public required float SearchExtentPx { get; init; }

    [JsonPropertyName("offsetChoices")] public List<SummonOffset> OffsetChoices { get; init; } = [];

    [JsonPropertyName("jitterPx")] public required float JitterPx { get; init; }
}

public sealed class SummonOffset
{
    [JsonPropertyName("x")] public required float X { get; init; }

    [JsonPropertyName("y")] public required float Y { get; init; }
}

/// <summary>
/// 动作过渡：命中后由过渡对象放出的效果。
/// 对应 <c>SkillTransition</c>。
/// </summary>
public sealed class SkillTransition
{
    [JsonPropertyName("directional")] public bool? Directional { get; init; }

    [JsonPropertyName("missEffects")] public List<SkillVisualEffect>? MissEffects { get; init; }

    /// <summary>施法者自身的逐帧雷击：从施放帧起每逻辑帧在实时位置加偏移生成一次。</summary>
    [JsonPropertyName("casterStrikes")] public CasterStrikes? CasterStrikes { get; init; }

    /// <summary>过渡落点跟随哪个角色；省略表示跟随选中的敌人。</summary>
    [JsonPropertyName("anchor")] public string? Anchor { get; init; }

    /// <summary><c>stationary</c>／<c>trace</c>／<c>position</c>。</summary>
    [JsonPropertyName("kind")] public required string Kind { get; init; }

    [JsonPropertyName("effect")] public string? Effect { get; init; }

    [JsonPropertyName("actionEffect")] public string? ActionEffect { get; init; }

    [JsonPropertyName("switchFrame")] public required int SwitchFrame { get; init; }

    [JsonPropertyName("stepDistancePx")] public required float StepDistancePx { get; init; }

    [JsonPropertyName("offsetX")] public required float OffsetX { get; init; }

    [JsonPropertyName("offsetY")] public required float OffsetY { get; init; }
}

public sealed class CasterStrikes
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("offsets")] public List<SummonOffset> Offsets { get; init; } = [];
}

/// <summary>
/// 发射帧归零重播；次数按技能等级取值。
/// 对应 <c>SkillAction['repeat']</c>。
/// </summary>
public sealed class SkillRepeat
{
    [JsonPropertyName("restartAfterFrame")] public required int RestartAfterFrame { get; init; }

    [JsonPropertyName("countByLevel")] public List<int> CountByLevel { get; init; } = [];

    [JsonPropertyName("requiresLivingTarget")] public bool? RequiresLivingTarget { get; init; }

    [JsonPropertyName("endsWithoutTarget")] public bool? EndsWithoutTarget { get; init; }

    [JsonPropertyName("facesTargetOnRelease")] public bool? FacesTargetOnRelease { get; init; }
}

/// <summary>
/// 突进：在指定帧抵达预定落点；贴身时只做短促的顶身动作。
/// 对应 <c>SkillCharge</c>。
/// </summary>
public sealed class SkillCharge
{
    [JsonPropertyName("arrivalFrame")] public required int ArrivalFrame { get; init; }

    [JsonPropertyName("closeDistanceUnits")] public required int CloseDistanceUnits { get; init; }

    [JsonPropertyName("lungeDistancePx")] public required float LungeDistancePx { get; init; }

    [JsonPropertyName("stoppingDistanceUnits")] public required int StoppingDistanceUnits { get; init; }

    [JsonPropertyName("gridSizePx")] public required int GridSizePx { get; init; }
}

/// <summary>残影：在第几帧、多不透明、往身后留几道。</summary>
public sealed class SkillAfterimages
{
    [JsonPropertyName("frame")] public required int Frame { get; init; }

    [JsonPropertyName("opacity")] public required float Opacity { get; init; }

    [JsonPropertyName("distancesPx")] public List<float> DistancesPx { get; init; } = [];
}

/// <summary>在动作执行帧瞬移到目标背后。</summary>
public sealed class RearTeleport
{
    [JsonPropertyName("frame")] public required int Frame { get; init; }
}

/// <summary>一次技能动作：素材动画 + 按逻辑帧排列的执行事件。</summary>
public sealed class SkillAction : IApproachProfile
{
    /// <summary>起手要求副手有盾（发现于 <c>shield-bash</c>）。</summary>
    [JsonPropertyName("requiredOffhand")] public string? RequiredOffhand { get; init; }

    [JsonPropertyName("hitEffectStyle")] public string? HitEffectStyle { get; init; }

    /// <summary><c>skill</c> 或 <c>weapon</c>：魔法宝石按技能还是武器掉落。</summary>
    [JsonPropertyName("manaGemDrop")] public string? ManaGemDrop { get; init; }

    /// <summary>结算单元，与 <see cref="UnitsEvent.Cues"/> 一一对应。</summary>
    [JsonPropertyName("combatUnits")] public List<ICombatUnit>? CombatUnits { get; init; }

    [JsonPropertyName("usesSkillDamageBuff")] public bool UsesSkillDamageBuff { get; init; }

    [JsonPropertyName("repeat")] public SkillRepeat? Repeat { get; init; }

    [JsonPropertyName("charge")] public SkillCharge? Charge { get; init; }

    /// <summary>起手要求施法者至少有一个自己的活动召唤。</summary>
    [JsonPropertyName("requiresActiveSummon")] public bool RequiresActiveSummon { get; init; }

    [JsonPropertyName("rearTeleport")] public RearTeleport? RearTeleport { get; init; }

    [JsonPropertyName("afterimages")] public SkillAfterimages? Afterimages { get; init; }

    /// <summary>是否需要先锁定敌人；省略时由触发项推断（<see cref="SkillActionRules.NeedsTarget"/>），编译时写回这里。</summary>
    [JsonPropertyName("requiresTarget")] public bool? RequiresTarget { get; set; }

    /// <summary>起手门槛：当前生命必须严格高于最大生命的这一千分率。</summary>
    [JsonPropertyName("minHealthRatePerThousand")] public int? MinHealthRatePerThousand { get; init; }

    [JsonPropertyName("events")] public List<SkillEvent> Events { get; init; } = [];

    /// <summary>动作冷却的逻辑帧数，与技能等级无关。</summary>
    [JsonPropertyName("cooldownFrames")] public required int CooldownFrames { get; init; }

    /// <summary>八像素量化的接近距离，含近身余量。</summary>
    [JsonPropertyName("approachDistanceUnits")] public required int ApproachDistanceUnits { get; init; }

    [JsonPropertyName("searchRadiusPx")] public required float SearchRadiusPx { get; init; }

    [JsonPropertyName("transition")] public SkillTransition? Transition { get; init; }

    /// <summary>构建期派生的运行时 IR；源 JSON 缺失时运行时回退计算（见 <see cref="SkillActionRules"/>）。</summary>
    [JsonIgnore] public string[]? EffectNames { get; set; }

    [JsonIgnore] public string[]? SoundNames { get; set; }

    [JsonIgnore] public string[]? SummonNames { get; set; }

    /// <summary>非 repeat 动作的逻辑帧索引：帧号 → <see cref="Events"/> 下标。</summary>
    [JsonIgnore] public Dictionary<int, int[]>? EventFrames { get; set; }
}

/// <summary>
/// 一个结算单元。原版是 <c>CombatUnit</c> 联合类型，这里用接口表示：
/// 数值单元复用 <see cref="NumericUnit"/>（与普攻共用同一份公式形状），其余各有自己的类型。
/// </summary>
public interface ICombatUnit
{
    /// <summary><c>physical</c>／<c>magic</c>／<c>heal</c>／<c>drain</c>／<c>state</c>／<c>buff</c>／<c>summon</c>／<c>set-attribute</c>／<c>clear-attribute</c>／<c>action</c>／<c>taunt</c>／<c>visual</c>。</summary>
    string Effect { get; }
}

/// <summary>不携带任何参数的三类：只发一个动作／嘲讽／表现。</summary>
public sealed class SimpleCombatUnit : ICombatUnit
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }
}

/// <summary>给目标挂一个状态，命中门槛与时长按等级给。</summary>
public sealed class StateCombatUnit : ICombatUnit
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("state")] public required string State { get; init; }

    [JsonPropertyName("ranks")] public List<StateUnitRank> Ranks { get; init; } = [];
}

public sealed class StateUnitRank
{
    [JsonPropertyName("chanceThreshold")] public required int ChanceThreshold { get; init; }

    [JsonPropertyName("durationMs")] public required int DurationMs { get; init; }

    [JsonPropertyName("stateDurationProfile")] public StateDurationProfile? StateDurationProfile { get; init; }
}

/// <summary>给目标挂一个增益；每级的强度与效果体各不相同。</summary>
public sealed class BuffCombatUnit : ICombatUnit
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("buff")] public required string Buff { get; init; }

    [JsonPropertyName("ranks")] public List<BuffUnitRank> Ranks { get; init; } = [];
}

public sealed class BuffUnitRank
{
    [JsonPropertyName("strength")] public required int Strength { get; init; }

    [JsonPropertyName("chanceThreshold")] public required int ChanceThreshold { get; init; }

    [JsonPropertyName("effect")] public required BattleBuffEffect Effect { get; init; }
}

/// <summary>召唤一只生物；寿命、攻速、生命倍率按等级给。</summary>
public sealed class SummonCombatUnit : ICombatUnit
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("creature")] public required string Creature { get; init; }

    [JsonPropertyName("ranks")] public List<SummonUnitRank> Ranks { get; init; } = [];

    /// <summary>原版 <c>CHAR_GetAttrFromSummonMonster</c>：按主人等级派生这几项。</summary>
    [JsonPropertyName("ownerDerived")] public SummonOwnerDerivation? OwnerDerived { get; init; }

    /// <summary>原版 <c>CHAR_Act_Summon</c>：寿命 = trunc((主人属性×每点＋基础)/1000)，再按 15/10 换算成帧。</summary>
    [JsonPropertyName("lifetimeFromOwner")] public SummonLifetime? LifetimeFromOwner { get; init; }

    [JsonPropertyName("appearanceEffects")] public List<SkillVisualEffect>? AppearanceEffects { get; init; }
}

public sealed class SummonUnitRank
{
    [JsonPropertyName("durationMs")] public required int DurationMs { get; init; }

    [JsonPropertyName("simulationFrames")] public BuffSimulationFrames? SimulationFrames { get; init; }

    [JsonPropertyName("attackRatePerThousand")] public int? AttackRatePerThousand { get; init; }

    [JsonPropertyName("healthRatePerThousand")] public int? HealthRatePerThousand { get; init; }

    [JsonPropertyName("tauntChanceThreshold")] public int? TauntChanceThreshold { get; init; }
}

/// <summary>召唤物按主人等级派生的属性；未列出的属性沿用召唤物自身的数据。</summary>
public sealed class SummonOwnerDerivation
{
    /// <summary>攻击 = trunc((每级×主人等级＋基础) × 本等级倍率/1000)。</summary>
    [JsonPropertyName("attack")] public required SummonOwnerAttack Attack { get; init; }

    /// <summary>生命上限 = 每级×主人等级＋基础。</summary>
    [JsonPropertyName("health")] public required SummonOwnerHealth Health { get; init; }

    [JsonPropertyName("physicalResistanceBonus")] public required int PhysicalResistanceBonus { get; init; }

    [JsonPropertyName("magicResistance")] public required int MagicResistance { get; init; }
}

public sealed class SummonOwnerAttack
{
    /// <summary><c>physicalAttack</c> 或 <c>magicAttack</c>。</summary>
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    [JsonPropertyName("perLevel")] public required int PerLevel { get; init; }

    [JsonPropertyName("flat")] public required int Flat { get; init; }
}

public sealed class SummonOwnerHealth
{
    [JsonPropertyName("perLevel")] public required int PerLevel { get; init; }

    [JsonPropertyName("flat")] public required int Flat { get; init; }
}

public sealed class SummonLifetime
{
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    [JsonPropertyName("perPoint")] public required int PerPoint { get; init; }

    [JsonPropertyName("base")] public required int Base { get; init; }
}

/// <summary>把某个属性按等级直接设成运算结果。</summary>
public sealed class SetAttributeUnit : ICombatUnit
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    [JsonPropertyName("ranks")] public List<CombatOperation> Ranks { get; init; } = [];
}

/// <summary>把某个属性的临时设定清掉。</summary>
public sealed class ClearAttributeUnit : ICombatUnit
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("attribute")] public required string Attribute { get; init; }
}

/// <summary>
/// 一份增益的效果体。对应 <c>BattleBuffEffect</c>：时长、逐帧模拟、修正、状态与周期效果。
/// 本轮只解出数据，施加与结算属于条件系统（<c>combat-conditions.ts</c>）那一轮。
/// </summary>
public sealed class BattleBuffEffect
{
    [JsonPropertyName("durationMs")] public required int DurationMs { get; init; }

    [JsonPropertyName("tickMs")] public required int TickMs { get; init; }

    [JsonPropertyName("appearanceColors")] public List<BuffColor>? AppearanceColors { get; init; }

    /// <summary>按 60ms 战斗逻辑步计龄；首步为零，超过最后有效步时移除。</summary>
    [JsonPropertyName("simulationFrames")] public BuffSimulationFrames? SimulationFrames { get; init; }

    [JsonPropertyName("applicationEffect")] public string? ApplicationEffect { get; init; }

    [JsonPropertyName("onApply")] public List<BuffOnApply>? OnApply { get; init; }

    /// <summary>本条增益被接受之后才执行的动作；被拒绝时（例如更低等级）什么都不做。</summary>
    [JsonPropertyName("onAccepted")] public List<BuffOnAccepted>? OnAccepted { get; init; }

    [JsonPropertyName("loopEffects")] public List<BuffLoopEffect>? LoopEffects { get; init; }

    [JsonPropertyName("reactions")] public List<BuffReaction>? Reactions { get; init; }

    [JsonPropertyName("maxStacks")] public int? MaxStacks { get; init; }

    [JsonPropertyName("modifiers")] public List<AttributeModifier> Modifiers { get; init; } = [];

    [JsonPropertyName("invalidatesAttributes")] public List<string>? InvalidatesAttributes { get; init; }

    /// <summary>每过若干逻辑帧把同一次运算再叠一份；原版用于逐段恢复这类斜坡。</summary>
    [JsonPropertyName("attributeRamps")] public List<BuffAttributeRamp>? AttributeRamps { get; init; }

    /// <summary>寿命上限按施法者的这一属性放大：上限帧 ×(1000+属性值)/1000 后截断。</summary>
    [JsonPropertyName("durationRateFromOwner")] public BuffDurationRateFromOwner? DurationRateFromOwner { get; init; }

    /// <summary>施放时把施法者这一属性按原版 15/10 换算成帧后加进寿命上限。</summary>
    [JsonPropertyName("durationFramesFromOwner")] public BuffDurationFramesFromOwner? DurationFramesFromOwner { get; init; }

    [JsonPropertyName("states")] public List<string> States { get; init; } = [];

    [JsonPropertyName("stateDurationProfiles")] public Dictionary<string, StateDurationProfile>? StateDurationProfiles { get; init; }

    [JsonPropertyName("periodic")] public List<BuffPeriodicEffect> Periodic { get; init; } = [];

    /// <summary>
    /// 浅拷贝：列表引用照抄（内容来自解析好的表，当作不可变），
    /// 时长与寿命帧可覆盖。原版 <c>withLifetimeFrames</c> 的展开复制就是这件事。
    /// </summary>
    public BattleBuffEffect Copy(int? durationMs = null, BuffSimulationFrames? simulationFrames = null) => new()
    {
        DurationMs = durationMs ?? DurationMs,
        TickMs = TickMs,
        AppearanceColors = AppearanceColors,
        SimulationFrames = simulationFrames ?? SimulationFrames,
        ApplicationEffect = ApplicationEffect,
        OnApply = OnApply,
        OnAccepted = OnAccepted,
        LoopEffects = LoopEffects,
        Reactions = Reactions,
        MaxStacks = MaxStacks,
        Modifiers = Modifiers,
        InvalidatesAttributes = InvalidatesAttributes,
        AttributeRamps = AttributeRamps,
        DurationRateFromOwner = DurationRateFromOwner,
        DurationFramesFromOwner = DurationFramesFromOwner,
        States = States,
        StateDurationProfiles = StateDurationProfiles,
        Periodic = Periodic,
    };
}

public sealed class BuffColor
{
    [JsonPropertyName("red")] public required int Red { get; init; }

    [JsonPropertyName("green")] public required int Green { get; init; }

    [JsonPropertyName("blue")] public required int Blue { get; init; }
}

public sealed class BuffSimulationFrames
{
    [JsonPropertyName("lastActiveFrame")] public required int LastActiveFrame { get; init; }

    [JsonPropertyName("pulseIntervalFrames")] public int? PulseIntervalFrames { get; init; }

    /// <summary>存活检查与计龄之后触发周期效果。</summary>
    [JsonPropertyName("pulseAfterAgeIncrement")] public bool? PulseAfterAgeIncrement { get; init; }
}

/// <summary>各种目标持续规则下预先算好的状态最后有效逻辑步。</summary>
public sealed class StateDurationProfile
{
    [JsonPropertyName("normal")] public required StateDurationBound Normal { get; init; }

    [JsonPropertyName("targetShortened")] public StateDurationBound? TargetShortened { get; init; }

    [JsonPropertyName("buffShortened")] public StateDurationBound? BuffShortened { get; init; }

    [JsonPropertyName("buffAndTargetShortened")] public StateDurationBound? BuffAndTargetShortened { get; init; }
}

public sealed class StateDurationBound
{
    [JsonPropertyName("lastActiveFrame")] public required int LastActiveFrame { get; init; }
}

public sealed class BuffLoopEffect
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }

    [JsonPropertyName("firstFrameAge")] public required int FirstFrameAge { get; init; }
}

/// <summary>增益挂载时立刻执行的一项。</summary>
public abstract class BuffOnApply
{
    [JsonPropertyName("kind")] public required string Kind { get; init; }
}

/// <summary>先保存生命上限，按运算结果与该快照的差额恢复生命。</summary>
public sealed class RestoreHealthFromMaxHealthOnApply : BuffOnApply
{
    [JsonPropertyName("operation")] public required CombatOperation Operation { get; init; }
}

/// <summary>立即给当前 MP 加这份定值。</summary>
public sealed class AddManaOnApply : BuffOnApply
{
    [JsonPropertyName("value")] public required int Value { get; init; }
}

/// <summary>增益被接受之后给来源或目标叠一层已学被动。</summary>
public sealed class BuffOnAccepted
{
    [JsonPropertyName("kind")] public required string Kind { get; init; }

    /// <summary>四个已学被动之一，见 <see cref="BattleSemantics.AcceptedLearnedBuffSkillIds"/>。</summary>
    [JsonPropertyName("skill")] public required string Skill { get; init; }

    /// <summary><c>source</c> 或 <c>target</c>。</summary>
    [JsonPropertyName("target")] public required string Target { get; init; }
}

/// <summary>每过若干逻辑帧把同一次运算再叠一份。</summary>
public sealed class BuffAttributeRamp
{
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    [JsonPropertyName("operation")] public required CombatOperation Operation { get; init; }

    [JsonPropertyName("intervalFrames")] public required int IntervalFrames { get; init; }
}

public sealed class BuffDurationRateFromOwner
{
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    [JsonPropertyName("baseFrames")] public required int BaseFrames { get; init; }
}

public sealed class BuffDurationFramesFromOwner
{
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }
}

/// <summary>增益每一跳的周期效果。</summary>
public abstract class BuffPeriodicEffect
{
    [JsonPropertyName("kind")] public required string Kind { get; init; }
}

public sealed class FixedDamageTick : BuffPeriodicEffect
{
    [JsonPropertyName("amount")] public required int Amount { get; init; }
}

public sealed class MagicCurseTick : BuffPeriodicEffect
{
    [JsonPropertyName("ratePerThousand")] public required int RatePerThousand { get; init; }

    /// <summary>每脉冲给恢复到的角色播的表现（AddLife 自带的吸血效果）。</summary>
    [JsonPropertyName("healEffect")] public string? HealEffect { get; init; }
}

public sealed class NormalDamageTick : BuffPeriodicEffect
{
    [JsonPropertyName("operation")] public required CombatOperation Operation { get; init; }
}

public sealed class AttackDamageTick : BuffPeriodicEffect
{
    /// <summary><c>physical</c> 或 <c>magic</c>。</summary>
    [JsonPropertyName("source")] public required string Source { get; init; }

    [JsonPropertyName("operation")] public required CombatOperation Operation { get; init; }
}

public sealed class HealingTick : BuffPeriodicEffect
{
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    [JsonPropertyName("operation")] public required CombatOperation Operation { get; init; }
}

public sealed class AttributeDamageTick : BuffPeriodicEffect
{
    [JsonPropertyName("attribute")] public required string Attribute { get; init; }

    [JsonPropertyName("operation")] public required CombatOperation Operation { get; init; }
}

public sealed class VisualTick : BuffPeriodicEffect
{
    [JsonPropertyName("effect")] public required string Effect { get; init; }
}

/// <summary>
/// 当前生效的增益可以创建独立子增益、恢复资源，或改变本次命中的仇恨分配。
/// 对应 <c>BuffReaction</c>；结算在 <c>buff-reactions.ts</c>，本轮只解数据。
/// </summary>
public abstract class BuffReaction
{
    [JsonPropertyName("kind")] public required string Kind { get; init; }
}

/// <summary>带一份子增益的反应。</summary>
public interface IBuffReactionWithBuff
{
    BuffReactionBuff Buff { get; }
}

public sealed class PhysicalAvoidanceReaction : BuffReaction, IBuffReactionWithBuff
{
    [JsonPropertyName("buff")] public required BuffReactionBuff Buff { get; init; }
}

public sealed class PhysicalSuccessPartyReaction : BuffReaction, IBuffReactionWithBuff
{
    [JsonPropertyName("buff")] public required BuffReactionBuff Buff { get; init; }
}

public sealed class WeaponBlockCounterReaction : BuffReaction, IBuffReactionWithBuff
{
    [JsonPropertyName("buff")] public required BuffReactionBuff Buff { get; init; }
}

public sealed class ManaOnPhysicalSuccessReaction : BuffReaction
{
    [JsonPropertyName("amount")] public required int Amount { get; init; }

    [JsonPropertyName("effect")] public required string Effect { get; init; }
}

public sealed class WeaponBlockStunReaction : BuffReaction
{
    [JsonPropertyName("state")] public required string State { get; init; }

    /// <summary>时长取受击方自身这一属性。</summary>
    [JsonPropertyName("durationAttribute")] public required string DurationAttribute { get; init; }
}

/// <summary>熔岩反应结束后，按本次物理伤害重新分配被击者的仇恨。没有额外参数。</summary>
public sealed class PhysicalSuccessThreatReaction : BuffReaction
{
}

public sealed class BuffReactionBuff
{
    [JsonPropertyName("key")] public required string Key { get; init; }

    [JsonPropertyName("rankPriority")] public required int RankPriority { get; init; }

    [JsonPropertyName("effect")] public required BattleBuffEffect Effect { get; init; }
}
