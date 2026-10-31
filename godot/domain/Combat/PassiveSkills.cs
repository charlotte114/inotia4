using System;
using System.Collections.Generic;
using System.Linq;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 被动技能产出的常驻属性修正。对应 <c>src/domain/passive-skills.ts</c>（整文件）。
///
/// 原版 <c>PassiveModifier</c> 与 <c>AttributeModifier</c> 是同一个形状（属性 + 一次运算），
/// 这里直接复用后者，免得两套结构各自演化。
/// </summary>
public static class PassiveSkills
{
    private static readonly string[] ShortOrLongSwords = ["dagger", "shortsword", "longsword"];

    /// <summary>
    /// 原版被动属性按职业技能顺序写入；装备条件读取当前主手类别。
    /// <paramref name="companion"/> 为真时走伙伴成长档（伙伴没有被动单元，因此结果为空）。
    /// </summary>
    public static List<AttributeModifier> PassiveModifiers(SkillCatalog catalog, string classId,
        SkillLoadout loadout, string weaponKind, bool stealthed = false, bool companion = false)
    {
        var result = new List<AttributeModifier>();
        var definition = catalog.Class(classId);
        if (definition is null) return result;

        foreach (var id in definition.SkillIds)
        {
            if (!catalog.Skills.TryGetValue(id, out var skill)) continue;
            var effective = companion ? catalog.SkillForGrowth(id, true) : skill;
            if (effective.PassiveUnits is not { Count: > 0 } units) continue;

            var rank = loadout.LevelOf(id);
            if (rank == 0) continue;

            foreach (var unit in units)
            {
                var allowed = unit.Condition == "always" ||
                              unit.Condition == "stealthed" && stealthed ||
                              unit.Condition == "weapon-two-handed" && weaponKind == "two-handed" ||
                              unit.Condition == "weapon-short-or-long-sword" &&
                              ShortOrLongSwords.Contains(weaponKind) ||
                              unit.Condition == "weapon-mace" && weaponKind == "mace";
                if (!allowed || unit.Ranks.Count == 0) continue;

                var index = Math.Min(unit.Ranks.Count - 1, rank - 1);
                result.Add(new AttributeModifier { Attribute = unit.Attribute, Operation = unit.Ranks[index] });
            }
        }

        return result;
    }
}
