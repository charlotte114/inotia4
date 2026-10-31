using System;
using System.Collections.Generic;

namespace InotiaStory.Domain.Audio;

/// <summary>
/// 命中反馈该放哪条音效。对应 <c>src/application/game-audio.ts</c> 的 <c>playerHit</c>：
/// 落空 → 该武器的落空声；打中的敌人自带受击声 → 用它；暴击 → 暴击声；
/// 被格挡 → 格挡声；其余按权重从普通命中里抽一条。
///
/// 抽取顺序是规则的一部分（先看敌人受击声，再看暴击），所以这里单独成一处、
/// 由调用方把随机值传进来，方便逐条验。
/// </summary>
public static class AudioCueRules
{
    /// <summary>原版 <c>playerHit(weaponKind, kind, targetEnemy)</c> 的选音结果；没有可放的返回 <c>null</c>。</summary>
    public static string? PlayerHit(AudioCatalog catalog, string weaponKind, string hitKind, string? targetEnemy,
        Func<double> random)
    {
        var entry = catalog.Combat.Weapons.TryGetValue(weaponKind, out var found)
            ? found
            : catalog.Combat.Weapons.GetValueOrDefault("unarmed");
        if (entry is null) return null;

        if (hitKind == "miss") return entry.Miss;

        if (targetEnemy is not null &&
            catalog.Enemies.TryGetValue(targetEnemy, out var enemy) &&
            enemy.Struck is { Length: > 0 } struck)
            return struck;

        if (hitKind == "critical") return entry.Critical;

        if (hitKind != "hit") return entry.Blocked;

        var total = 0;
        foreach (var cue in entry.Normal) total += cue.Weight;
        if (total <= 0) return null;

        var value = random();
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value >= 1)
            throw new InvalidOperationException("音频随机值无效");

        var roll = value * total;
        foreach (var cue in entry.Normal)
        {
            roll -= cue.Weight;
            if (roll < 0) return cue.Sound;
        }

        return null;
    }

    /// <summary>
    /// 战斗前要预加载的音效名。对应原版 <c>prepareCombat</c>：
    /// 升级音、盾挡、持续伤害、全部武器的四种反馈、全部敌人的三条、参战技能，
    /// 再加上技能动作自带的那些分支音效。
    /// </summary>
    public static List<string?> PrepareCombatNames(AudioCatalog catalog,
        IEnumerable<string?> skillIds, IEnumerable<string?> actionSounds)
    {
        var names = new List<string?>
        {
            LevelUpEffect,
            catalog.Combat.ShieldBlock,
            catalog.Combat.PeriodicDamage,
        };

        foreach (var weapon in catalog.Combat.Weapons.Values)
        {
            names.Add(weapon.Critical);
            names.Add(weapon.Blocked);
            foreach (var cue in weapon.Normal) names.Add(cue.Sound);
            names.Add(weapon.Miss);
        }

        foreach (var enemy in catalog.Enemies.Values)
        {
            names.Add(enemy.Attack);
            names.Add(enemy.Death);
            names.Add(enemy.Struck);
        }

        foreach (var id in skillIds)
            names.Add(id is not null && catalog.Skills.TryGetValue(id, out var sound) ? sound : null);

        names.AddRange(actionSounds);
        return names;
    }

    /// <summary>界面音效的预加载清单。对应原版 <c>prepareUi</c>。</summary>
    public static List<string?> PrepareUiNames(AudioCatalog catalog) =>
    [
        catalog.Ui.Open, catalog.Ui.Move, catalog.Ui.Select, catalog.Ui.QuestStart,
        catalog.Ui.QuestComplete, catalog.Ui.Heal, catalog.Ui.Loot, catalog.Ui.ItemMove,
        catalog.Ui.ChestOpen, catalog.Ui.Enchant, catalog.Ui.Craft,
    ];

    /// <summary>
    /// 升级音效不在目录结构的任何索引里，只能按资源名直接引用。
    /// 对应原版 <c>LEVEL_UP_EFFECT</c>。
    /// </summary>
    public const string LevelUpEffect = "Common_LevelUp";
}
