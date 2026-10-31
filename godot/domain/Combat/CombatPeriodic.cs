using System;
using System.Collections.Generic;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 周期效果结算时能读到的施法者属性。对应 <c>src/domain/combat-damage-source.ts</c> 的
/// <c>CombatActorAttributes</c>：攻击力已经合并自身属性修改，但尚未乘伤害增幅。
/// </summary>
public sealed class CombatActorAttributes
{
    public required int PhysicalAttack { get; init; }

    public required int MagicAttack { get; init; }

    public required int PhysicalDamageRate { get; init; }

    public required int MagicDamageRate { get; init; }

    public required int StealthDamageRate { get; init; }

    public required int MaxHealth { get; init; }

    /// <summary>怪物与召唤物的基础五维为零。</summary>
    public required PrimaryAttributes PrimaryAttributes { get; init; }
}

/// <summary>周期效果的来源：职业（决定普通伤害走物理还是魔法）、属性、吸血率与按需取值。</summary>
public sealed class PeriodicSource
{
    public required string? ClassId { get; init; }

    public required CombatActorAttributes Attributes { get; init; }

    public required int LifeFeastRate { get; init; }

    public required Func<string, int> AttributeValue { get; init; }
}

/// <summary>一次周期脉冲的上下文。</summary>
public sealed class PeriodicContext
{
    public required string BuffId { get; init; }

    public required int StackCount { get; init; }

    public required PeriodicSource? Source { get; init; }

    public required int TargetHealingRate { get; init; }
}

/// <summary>周期效果产出的命令，由调用方按顺序执行（伤害、治疗、表现）。</summary>
public abstract class PeriodicCommand
{
    public required int Amount { get; init; }
}

public sealed class DamageTargetCommand : PeriodicCommand
{
}

/// <summary>恢复命令带表现时，施放者要为每名实际恢复到的角色各播一次。</summary>
public abstract class HealCommand : PeriodicCommand
{
    public string? Effect { get; init; }
}

public sealed class HealTargetCommand : HealCommand
{
}

public sealed class HealSourceCommand : HealCommand
{
}

public sealed class HealPartyCommand : HealCommand
{
}

public sealed class PeriodicVisualCommand : PeriodicCommand
{
    public required string EffectName { get; init; }
}

/// <summary>
/// 把增益的周期效果换算成命令。逐条对应 <c>src/domain/combat-periodic.ts</c>（整文件）。
///
/// 返回的命令按原版顺序排列：血咒先给恢复、再打伤害；其余只有一条。
/// 来源死亡本身不改变公式，来源对象仍由调用方提供。
/// </summary>
public static class CombatPeriodic
{
    public static List<PeriodicCommand> Resolve(BuffPeriodicEffect effect, PeriodicContext context)
    {
        switch (effect)
        {
            case VisualTick visual:
                return [new PeriodicVisualCommand { Amount = 0, EffectName = visual.Effect }];

            case FixedDamageTick fixedDamage:
                return [new DamageTargetCommand { Amount = fixedDamage.Amount * context.StackCount }];

            case MagicCurseTick curse:
            {
                var source = RequiredSource(context);
                var attributes = source.Attributes;
                var baseValue = attributes.MagicAttack + attributes.PrimaryAttributes.Intelligence +
                                (int)Math.Truncate(attributes.PrimaryAttributes.Mentality * 12.0 / 10);
                var amount = (int)Math.Truncate(
                    baseValue * (double)curse.RatePerThousand * context.StackCount / 1000);

                // 血之盛宴：先取整出血咒基础量，再按倍率整体增幅；
                // 正倍率时改为固定三个活动队伍槽各恢复整份。
                if (source.LifeFeastRate > 0)
                    amount = (int)Math.Truncate(amount * (1000.0 + source.LifeFeastRate) / 1000);

                HealCommand heal = source.LifeFeastRate > 0
                    ? new HealPartyCommand { Amount = amount, Effect = curse.HealEffect }
                    : new HealSourceCommand { Amount = amount, Effect = curse.HealEffect };
                return [heal, new DamageTargetCommand { Amount = amount }];
            }

            case NormalDamageTick normal:
            {
                var baseValue = context.Source is { } source
                    ? NormalDamageForClass(source.Attributes, source.ClassId)
                    : 0;
                return
                [
                    new DamageTargetCommand
                    {
                        Amount = CombatOperations.Apply(baseValue,
                            StackedOperation(normal.Operation, context.StackCount)),
                    },
                ];
            }

            case AttackDamageTick attack:
            {
                var source = RequiredSource(context);
                var baseValue = attack.Source == "physical"
                    ? DamageFormula.PhysicalNormalDamage(source.Attributes.PhysicalAttack,
                        source.Attributes.PhysicalDamageRate, source.Attributes.StealthDamageRate)
                    : DamageFormula.MagicNormalDamage(source.Attributes.MagicAttack,
                        source.Attributes.MagicDamageRate);
                return
                [
                    new DamageTargetCommand
                    {
                        Amount = CombatOperations.Apply(baseValue,
                            StackedOperation(attack.Operation, context.StackCount)),
                    },
                ];
            }

            case AttributeDamageTick attribute:
            {
                var baseValue = RequiredSource(context).AttributeValue(attribute.Attribute);
                return
                [
                    new DamageTargetCommand
                    {
                        Amount = CombatOperations.Apply(baseValue,
                            StackedOperation(attribute.Operation, context.StackCount)),
                    },
                ];
            }

            case HealingTick healing:
            {
                var source = RequiredSource(context);
                var baseValue = (int)Math.Truncate(
                    source.AttributeValue(healing.Attribute) * (double)context.TargetHealingRate / 1000);
                if (context.BuffId == "light-command")
                    baseValue += (int)Math.Truncate(source.Attributes.PrimaryAttributes.Mentality / 10.0);

                var amount = CombatOperations.Apply(baseValue, StackedOperation(healing.Operation, context.StackCount));
                return [new HealTargetCommand { Amount = amount }];
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(effect), $"未知的周期效果：{effect.GetType().Name}");
        }
    }

    /// <summary>普通伤害取物理、魔法里较大的那一条（术士与祭司走魔法）。</summary>
    public static int NormalDamageForClass(CombatActorAttributes attributes, string? classId) =>
        classId is "warlock" or "priest"
            ? DamageFormula.MagicNormalDamage(attributes.MagicAttack, attributes.MagicDamageRate)
            : DamageFormula.PhysicalNormalDamage(attributes.PhysicalAttack, attributes.PhysicalDamageRate,
                attributes.StealthDamageRate);

    /// <summary>叠层乘操作数，再执行一次运算；百分比增加和除法也遵守相同顺序。</summary>
    private static CombatOperation StackedOperation(CombatOperation operation, int count) => operation.Kind switch
    {
        "keep" => operation,
        "set" or "add" or "subtract" => new CombatOperation
        {
            Kind = operation.Kind, Amount = operation.Amount * count,
        },
        "multiply" => new CombatOperation { Kind = operation.Kind, Factor = operation.Factor * count },
        "divide" => new CombatOperation { Kind = operation.Kind, Divisor = operation.Divisor * count },
        "multiply-thousandth" or "increase-thousandth" or "decrease-thousandth" => new CombatOperation
        {
            Kind = operation.Kind, RatePerThousand = operation.RatePerThousand * count,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(operation), $"未知的运算类型：{operation.Kind}"),
    };

    private static PeriodicSource RequiredSource(PeriodicContext context) =>
        context.Source ?? throw new InvalidOperationException($"Periodic buff {context.BuffId} requires its source actor");
}
