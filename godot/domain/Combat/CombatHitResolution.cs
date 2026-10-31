using System;
using System.Collections.Generic;
using System.Linq;

namespace InotiaStory.Domain.Combat;

/// <summary>
/// 一次命中与它触发的后续反应共用一个「结算完再判死」的门。
/// 逐条对应 <c>src/domain/combat-hit-resolution.ts</c>。
///
/// 为什么需要：多段伤害链（连射、溅射、反应追加）会在同一次命中里嵌套触发更多命中，
/// 中间某一环把目标打到 0 时不能立刻走死亡流程——后面几环还在读这个目标。
/// 所以死亡动作排到最外层结算结束时执行，届时再按当前生命确认一次。
/// </summary>
public sealed class CombatHitResolution
{
    private int _depth;
    private readonly Dictionary<string, Action> _finalizers = [];

    /// <summary>把一段结算包进来；最外层结束时按登记顺序执行排队的死亡动作。</summary>
    public T Run<T>(Func<T> resolve)
    {
        _depth += 1;
        try
        {
            return resolve();
        }
        finally
        {
            _depth -= 1;
            if (_depth == 0)
            {
                var finalizers = _finalizers.Values.ToList();
                _finalizers.Clear();
                foreach (var finalize in finalizers) finalize();
            }
        }
    }

    /// <summary>排队一次死亡结算：回调自己检查当前生命，再走正常死亡流程。</summary>
    public void DeferDefeat(string id, Action finalizeIfStillZero)
    {
        if (_depth == 0)
        {
            finalizeIfStillZero();
            return;
        }

        _finalizers[id] = finalizeIfStillZero;
    }

    /// <summary>这名角色血量已经归零、但死亡流程还排在队里——界面上仍算「在场」。</summary>
    public bool IsAwaitingDefeat(string id) => _depth > 0 && _finalizers.ContainsKey(id);
}
