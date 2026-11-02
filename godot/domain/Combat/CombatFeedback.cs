using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 命中反馈的定义（原版 <c>src/domain/combat-feedback.ts</c> 的 <c>CombatFeedbackDefinition</c>）。
/// 它描述「打中一下要画什么」：伤害数字的五组素材、普通／技能／暴击三种冲击、
/// 暴击光环与爆闪、落空特效，以及震屏的逐帧偏移。
/// </summary>
public sealed class CombatFeedbackDefinition
{
    /// <summary>伤害数字按阵营分五组（敌方／敌方暴击／我方／我方暴击／落空）。</summary>
    [JsonPropertyName("digits")] public CombatDamageDigits Digits { get; init; } = new();

    [JsonPropertyName("normalImpacts")] public string[] NormalImpacts { get; init; } = [];

    [JsonPropertyName("skillImpact")] public string? SkillImpact { get; init; }

    [JsonPropertyName("criticalImpact")] public string? CriticalImpact { get; init; }

    [JsonPropertyName("criticalRing")] public string? CriticalRing { get; init; }

    [JsonPropertyName("criticalBursts")] public string[] CriticalBursts { get; init; } = [];

    [JsonPropertyName("missEffect")] public string? MissEffect { get; init; }

    /// <summary>暴击震屏的位移偏移表，逐帧取。</summary>
    [JsonPropertyName("shakeOffsets")] public CombatShakeOffset[] ShakeOffsets { get; init; } = [];

    /// <summary>
    /// 按数字样式取素材池（<c>enemy</c>／<c>enemyCritical</c>／<c>party</c>／<c>partyCritical</c>／<c>miss</c>）。
    /// 原版是 <c>definition.digits[style]</c> 的直接下标；这里给一个明确的取法，取不到就返回空。
    /// </summary>
    public string[] DigitPool(string style) => style switch
    {
        "enemy" => Digits.Enemy,
        "enemyCritical" => Digits.EnemyCritical,
        "party" => Digits.Party,
        "partyCritical" => Digits.PartyCritical,
        "miss" => Digits.Miss,
        _ => [],
    };

    /// <summary>这份定义会用到的全部素材名。原版 <c>feedbackEffects</c> 用它算预加载清单。</summary>
    public IReadOnlyList<string> AllEffects()
    {
        var names = new List<string>();
        names.AddRange(Digits.Enemy);
        names.AddRange(Digits.EnemyCritical);
        names.AddRange(Digits.Party);
        names.AddRange(Digits.PartyCritical);
        names.AddRange(Digits.Miss);
        names.AddRange(NormalImpacts);
        if (SkillImpact is not null) names.Add(SkillImpact);
        if (CriticalImpact is not null) names.Add(CriticalImpact);
        if (CriticalRing is not null) names.Add(CriticalRing);
        names.AddRange(CriticalBursts);
        if (MissEffect is not null) names.Add(MissEffect);
        return names;
    }
}

/// <summary>伤害数字素材池。对应原版 <c>feedback.digits</c> 的五个键。</summary>
public sealed class CombatDamageDigits
{
    [JsonPropertyName("enemy")] public string[] Enemy { get; init; } = [];

    [JsonPropertyName("enemyCritical")] public string[] EnemyCritical { get; init; } = [];

    [JsonPropertyName("party")] public string[] Party { get; init; } = [];

    [JsonPropertyName("partyCritical")] public string[] PartyCritical { get; init; } = [];

    [JsonPropertyName("miss")] public string[] Miss { get; init; } = [];
}

/// <summary>一帧震屏偏移。对应原版 <c>feedback.shakeOffsets</c> 里的 <c>Point</c>。</summary>
public sealed class CombatShakeOffset
{
    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }
}

/// <summary>
/// 一次命中的反馈输入（原版 <c>CombatHitFeedback</c>）。
/// 「是否受玩家操控」「目标是我方还是敌方」这几位决定了这一下要不要画数字、画哪一组。
/// </summary>
public sealed record CombatHitFeedback(
    HitResult Hit,
    string Style,
    bool Periodic,
    bool CasterControlled,
    bool TargetFriendly,
    bool TargetParty,
    bool InvolvesControlled);

/// <summary>
/// 这一下「要不要显示」。原版 <c>feedbackPlan</c> 的返回值：
/// <paramref name="Impact"/> 是 <c>miss</c>／<c>normal</c>／<c>critical</c>，<c>null</c> 表示不放冲击。
/// </summary>
public sealed record FeedbackPlan(bool Digits, string DigitStyle, string? Impact, bool Flash, bool Shake);

/// <summary>选中的一处冲击：素材名 + 是否跟着受击者一起动（原版 <c>attached</c>）。</summary>
public sealed record FeedbackImpact(string Name, bool Attached);

/// <summary>一次命中要放的素材（原版 <c>CombatFeedbackSelection</c>）。</summary>
public sealed record CombatFeedbackSelection(
    IReadOnlyList<FeedbackImpact> Impacts,
    string? DigitEffect);

/// <summary>伤害数字里的一位：素材号、世界落点偏移、出现延迟与停留帧数。</summary>
public readonly record struct DamageDigitSpec(int Digit, float X, float Y, int DelayMs, int HoldFrames);

/// <summary>
/// 命中反馈的纯逻辑（原版 <c>src/domain/combat-feedback.ts</c>，整文件）。
///
/// 这里只回答「该画什么」：数字用哪一组、冲击放哪一个、要不要震屏。
/// 真正画出来、放声音的那一层在场景里，随机源由调用方传进来——
/// 原版注释特别提到：**先抽随机再判可见性**，否则关掉装饰会改变后续战斗的随机序列。
/// </summary>
public static class CombatFeedback
{
    /// <summary>
    /// 这一下要不要显示。判据逐条照搬原版：
    /// 只有「主角或召唤物参与」或「目标是我方」才看得见；只有真掉血才闪；
    /// 震屏要同时满足「掉血、暴击、主角出手、不是持续伤害」。
    /// </summary>
    public static FeedbackPlan Plan(CombatHitFeedback feedback)
    {
        var hit = feedback.Hit;
        var visible = feedback.InvolvesControlled || feedback.TargetParty;
        var critical = hit.Kind == HitKind.Critical;

        var digits = visible && (hit.Kind == HitKind.Miss || hit.Damage > 0);
        var digitStyle = hit.Kind == HitKind.Miss
            ? "miss"
            : feedback.TargetFriendly
                ? (critical ? "partyCritical" : "party")
                : (critical ? "enemyCritical" : "enemy");

        string? impact;
        if (hit.Kind == HitKind.Miss) impact = visible ? "miss" : null;
        else if (hit.Damage <= 0 || feedback.Periodic) impact = null;
        else if (critical) impact = feedback.InvolvesControlled ? "critical" : null;
        else impact = hit.Kind == HitKind.Hit ? "normal" : null;

        return new FeedbackPlan(
            Digits: digits,
            DigitStyle: digitStyle,
            Impact: impact,
            Flash: hit.Damage > 0,
            Shake: hit.Damage > 0 && critical && feedback.CasterControlled && !feedback.Periodic);
    }

    /// <summary>
    /// 选出这一下要放的素材。随机源由调用方给（战斗用可复现的种子）。
    ///
    /// 关键次序照原版：暴击的爆闪**先抽一次**，即使 <paramref name="criticalDecorations"/>
    /// 关着也照抽——否则同一个种子在开关装饰后走向不同，战斗结果会跟着变。
    /// </summary>
    public static CombatFeedbackSelection Select(
        CombatHitFeedback feedback,
        CombatFeedbackDefinition definition,
        Func<double> random,
        bool criticalDecorations = true)
    {
        var plan = Plan(feedback);
        var impacts = new List<FeedbackImpact>();

        // 原版是 values.length===1 ? values[0] : values[floor(random()*length)]；
        // 空池在 TS 里照样抽一次随机数（下标恒为 0，取到 undefined），
        // 这里保留这次抽取，否则空池会让后续战斗的随机序列和原版错位。
        string? Choose(IReadOnlyList<string> values)
        {
            if (values.Count == 0)
            {
                random();
                return null;
            }

            if (values.Count == 1) return values[0];
            var index = Math.Min(values.Count - 1, (int)Math.Floor(random() * values.Count));
            return values[index];
        }

        if (plan.Impact == "miss" && definition.MissEffect is { } miss)
            impacts.Add(new FeedbackImpact(miss, true));

        if (plan.Impact == "normal")
        {
            var name = feedback.Style == "skill" ? definition.SkillImpact : Choose(definition.NormalImpacts);
            if (name is not null) impacts.Add(new FeedbackImpact(name, true));
        }

        if (plan.Impact == "critical")
        {
            var burst = Choose(definition.CriticalBursts);
            var name = feedback.Style == "skill" ? definition.SkillImpact : definition.CriticalImpact;
            if (name is not null) impacts.Add(new FeedbackImpact(name, true));

            if (criticalDecorations)
            {
                if (definition.CriticalRing is { } ring) impacts.Add(new FeedbackImpact(ring, true));
                if (burst is not null) impacts.Add(new FeedbackImpact(burst, false));
            }
        }

        var digitEffect = plan.Digits ? Choose(definition.DigitPool(plan.DigitStyle)) : null;
        return new CombatFeedbackSelection(impacts, digitEffect);
    }

    /// <summary>
    /// 把一个数字拆成逐位的摆放：以中间为原点向两侧铺开，偶数位错开两像素，
    /// 每位延后 60 毫秒出现、后一位停得更久（原版 <c>damageDigits</c>）。
    /// 落空画的是素材 10，摆在中点、不偏移。
    /// </summary>
    public static IReadOnlyList<DamageDigitSpec> DamageDigits(int damage, bool miss = false)
    {
        var digits = miss
            ? [10]
            : Math.Max(0, damage).ToString().Select(character => character - '0').ToArray();

        var specs = new List<DamageDigitSpec>(digits.Length);
        for (var index = 0; index < digits.Length; index += 1)
        {
            specs.Add(new DamageDigitSpec(
                digits[index],
                miss ? 0f : -digits.Length * 4f + index * 8f,
                miss ? 0f : (index % 2) * 2f,
                index * 60,
                digits.Length - 1 - index));
        }

        return specs;
    }

    /// <summary>
    /// 每一位数字在「第几帧显示」上的展开：每个逻辑帧各占一项，第 4 帧按停留帧数重复
    /// （原版 <c>digitSequence</c>）。
    /// </summary>
    public static IReadOnlyList<int> DigitSequence(int frames, int holdFrames)
    {
        var sequence = new List<int>(frames + Math.Max(0, holdFrames));
        for (var frame = 0; frame < frames; frame += 1)
        {
            var repeat = frame == 4 ? holdFrames + 1 : 1;
            for (var copy = 0; copy < repeat; copy += 1) sequence.Add(frame);
        }

        return sequence;
    }

    /// <summary>
    /// 数字池满了要复用哪一个：取进度最大的一项；还没有任何一项开始推进时返回 -1
    /// （原版 <c>reusableDigit</c>，尚未开始或仍在首帧的不能被替换）。
    /// </summary>
    public static int ReusableDigit(IReadOnlyList<int> progress)
    {
        var chosen = -1;
        var maximum = 0;
        for (var index = 0; index < progress.Count; index += 1)
        {
            if (progress[index] <= maximum) continue;
            chosen = index;
            maximum = progress[index];
        }

        return chosen;
    }
}
