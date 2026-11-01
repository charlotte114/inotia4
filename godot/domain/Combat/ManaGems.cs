using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 一次命中的魔力宝石掉落判定与拾取恢复（对照 <c>src/domain/mana-gems.ts</c>，整文件）。
/// 每次造成伤害的接触掷一次；持续状态与后续附带效果不再掷。
/// </summary>
public static class ManaGems
{
    /// <summary>宝石拾取的全队恢复（对照 <c>recoverManaPickup</c>）。</summary>
    public static RecoveryResult? RecoverManaPickup(ManaPickupDefinition pickup,
        IReadOnlyList<ManaMember> members, string collectorId)
    {
        ManaMember? collector = null;
        foreach (var candidate in members)
            if (candidate.Id == collectorId) collector = candidate;
        // 结算失败只表示这枚宝石暂时收不了；不能从帧回调和剧情准备里抛异常。
        if (collector is null || collector.Health <= 0) return null;

        var amount = (int)Math.Floor(collector.MaxMana * pickup.PercentOfCollectorMaxMana / 100.0);
        var restored = new List<string>();
        var effects = new List<string>();
        foreach (var member in members)
        {
            if (member.Health <= 0) continue;
            if (member.Mana < member.MaxMana && amount > 0)
            {
                member.SetMana(Math.Min(member.MaxMana, member.Mana + amount));
                restored.Add(member.Id);
            }

            if (restored.Count > 0) effects.Add(member.Id);
        }

        if (effects.Count == 0) effects.Add(collectorId);
        return new RecoveryResult(amount, restored, effects);
    }

    /// <summary>一次伤害接触掷一次掉落（对照 <c>rollManaGem</c>）。</summary>
    public static ManaLanding? RollManaGem(ManaPickupDefinition pickup, int damage, string rule,
        string? weaponKind, Vec2 target, Func<Vec2, bool> reachable, Func<double> random)
    {
        if (damage <= 0) return null;
        var drop = pickup.HitDrop;
        var threshold = rule == "skill"
            ? drop.SkillThreshold
            : drop.WeaponThresholds.GetValueOrDefault(weaponKind ?? "", 0);
        if (threshold == 0) return null;

        int Roll(int maximum)
        {
            var value = Math.Max(0, Math.Min(1 - 2.220446049250313e-16, random()));
            return (int)Math.Floor(value * maximum);
        }

        if (1 + Roll(drop.RollMaximum) >= threshold) return null;

        var first = Roll(drop.Directions.Count);
        ManaLanding? landing = null;
        for (var attempt = 0; attempt < drop.Directions.Count; attempt++)
        {
            var direction = (first + attempt) % drop.Directions.Count;
            var offset = drop.Directions[direction];
            landing = new ManaLanding(
                target.X + offset.X + Roll(drop.JitterPx * 2 + 1) - drop.JitterPx,
                target.Y + offset.Y + Roll(drop.JitterPx * 2 + 1) - drop.JitterPx,
                direction);
            if (reachable(new Vec2(landing.X, landing.Y))) return landing;
        }

        return landing;
    }

    /// <summary>恢复结果：恢复量、真正回了蓝的成员与要出特效的成员。</summary>
    public sealed record RecoveryResult(int Amount, IReadOnlyList<string> Restored, IReadOnlyList<string> Effects);
}

/// <summary>恢复结算看到的成员视图（原版 <c>ManaMember</c>）。</summary>
public interface ManaMember
{
    string Id { get; }

    int Health { get; }

    int Mana { get; }

    int MaxMana { get; }

    void SetMana(int value);
}

/// <summary>宝石落点：世界坐标与朝向序号（对应 <c>mana-gems.ts</c> 的 landing）。</summary>
public sealed record ManaLanding(float X, float Y, int Direction);

// ── 内容类型（原版定义在 items.ts 的 ManaPickup）────────────────────────────

/// <summary>宝石拾取定义（<c>party-mana</c>）。</summary>
public sealed class ManaPickupDefinition
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = "party-mana";

    [JsonPropertyName("percentOfCollectorMaxMana")]
    public int PercentOfCollectorMaxMana { get; init; }

    [JsonPropertyName("hitDrop")] public ManaHitDropDefinition HitDrop { get; init; } = new();
}

/// <summary>命中掉落参数：掷骰上限、两种阈值、抖动与四向偏移。</summary>
public sealed class ManaHitDropDefinition
{
    [JsonPropertyName("rollMaximum")] public int RollMaximum { get; init; }

    [JsonPropertyName("skillThreshold")] public int SkillThreshold { get; init; }

    [JsonPropertyName("weaponThresholds")]
    public Dictionary<string, int> WeaponThresholds { get; init; } = [];

    [JsonPropertyName("jitterPx")] public int JitterPx { get; init; }

    [JsonPropertyName("directions")] public List<ManaDropDirection> Directions { get; init; } = [];
}

/// <summary>一个掉落方向的偏移与落地动画片段。</summary>
public sealed class ManaDropDirection
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    [JsonPropertyName("x")] public int X { get; init; }

    [JsonPropertyName("y")] public int Y { get; init; }

    [JsonPropertyName("clip")] public EffectClip Clip { get; init; } = new();
}

/// <summary>物品表里的 <c>pickup</c> 原始 JSON 按需要再解析成宝石定义。</summary>
public static class ManaPickupReader
{
    public static ManaPickupDefinition? AsManaPickup(this JsonElement? pickup) =>
        pickup is { } value ? value.Deserialize<ManaPickupDefinition>(SkillActionJson.Options) : null;
}
