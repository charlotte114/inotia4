using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inotia4.Domain.Content;

/// <summary>
/// 一条 NPC 功能的实现方式。原版 <c>NPCFUNCBASE</c> 只写了「叫什么、参数是什么」，
/// 具体做什么在 so 的分派里；这里把它显式写进内容，客户端照 <see cref="Kind"/> 分发。
/// </summary>
public sealed class NpcFunctionBehavior
{
    /// <summary>旅馆休息：全队回满。</summary>
    public const string Rest = "rest";

    /// <summary>复活同伴：把倒下的上阵队员拉起来。</summary>
    public const string Revive = "revive";

    /// <summary>拔出插在地上的剑：按职业给一把武器，剑消失。</summary>
    public const string PullSword = "pull-sword";

    /// <summary>已经接上行为的种类。内容里写了别的就在加载时报错，不留给运行时静默跳过。</summary>
    public static readonly IReadOnlySet<string> KnownKinds =
        new HashSet<string>(StringComparer.Ordinal) { Rest, Revive, PullSword };

    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>复活时回多少百分比的血（<see cref="Revive"/> 用）。</summary>
    [JsonPropertyName("percent")] public int Percent { get; init; } = 100;

    /// <summary>按职业给的奖励物品（<see cref="PullSword"/> 用）。</summary>
    [JsonPropertyName("rewardByClass")] public Dictionary<string, string> RewardByClass { get; init; } = [];
}

/// <summary>一条 NPC 功能，对应 <c>NPCFUNCBASE</c> 的一行。</summary>
public sealed class NpcFunction
{
    [JsonPropertyName("index")] public int Index { get; init; }

    /// <summary>名称的文本 id（<c>memorytext</c> 的键），保留下来方便回查原文。</summary>
    [JsonPropertyName("textId")] public int TextId { get; init; }

    /// <summary>功能名，原版直接把它当交互提示用（「休息」「试图拔出插在地上的剑！」）。</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("params")] public int[] Params { get; init; } = [];

    /// <summary>实现方式；为空表示这个功能只有名字，客户端按「没有实现」处理。</summary>
    [JsonIgnore] public NpcFunctionBehavior? Behavior { get; set; }
}

/// <summary>
/// NPC 功能表（<c>public/content/npc-functions.json</c>）。数据由
/// <c>inotia4/tools/export_npc_functions.py</c> 从 <c>game.dat</c> 的三张表还原：
/// <c>NPCINFOBASE</c>（第 i 号 NPC 的第一条功能槽）→ <c>NPCFUNCLINKBASE</c>（槽位到功能）
/// → <c>NPCFUNCBASE</c>（功能名与三个参数）。
///
/// 地图实体上的 <c>characterId</c>（<c>npc-39</c>）就是 <c>NPCINFOBASE</c> 的下标。
/// </summary>
public sealed class NpcFunctionCatalog
{
    [JsonPropertyName("version")] public int Version { get; init; }

    [JsonPropertyName("note")] public string Note { get; init; } = string.Empty;

    [JsonPropertyName("functions")] public NpcFunction[] Functions { get; init; } = [];

    /// <summary>NPC id（<c>npc-39</c>）→ 它的功能索引列表（一个 NPC 可以挂多个）。</summary>
    [JsonPropertyName("npcs")] public Dictionary<string, int[]> Npcs { get; init; } = [];

    /// <summary>功能索引（字符串）→ 实现方式。</summary>
    [JsonPropertyName("behaviors")] public Dictionary<string, NpcFunctionBehavior> Behaviors { get; init; } = [];

    private NpcFunction[]? _byIndex;

    public NpcFunction? Of(int index)
    {
        _byIndex ??= BuildIndex();
        return index >= 0 && index < _byIndex.Length ? _byIndex[index] : null;
    }

    /// <summary>这个 NPC 挂着的全部功能（没有就返回空表）。</summary>
    public IReadOnlyList<NpcFunction> FunctionsOf(string? characterId)
    {
        if (characterId is null || !Npcs.TryGetValue(characterId, out var indices)) return [];
        var result = new List<NpcFunction>(indices.Length);
        foreach (var index in indices)
        {
            if (Of(index) is { } function) result.Add(function);
        }

        return result;
    }

    /// <summary>
    /// 这个 NPC 有没有「已经实现」的功能。按表里的顺序取第一条——
    /// 原版同样按连接顺序排功能列表（邮件 NPC 是「读取」在前、「编写」在后）。
    /// </summary>
    public NpcFunction? ActionOf(string? characterId) =>
        FunctionsOf(characterId).FirstOrDefault(function => function.Behavior is not null);

    /// <summary>按职业取奖励物品；这个功能没有按职业配就给 <c>null</c>。</summary>
    public static string? RewardFor(NpcFunction function, string? classId) =>
        classId is not null && function.Behavior is { } behavior &&
        behavior.RewardByClass.TryGetValue(classId, out var item)
            ? item
            : null;

    /// <summary>读入并校验。表结构、索引引用、实现方式三样都在这一关查出来。</summary>
    public static NpcFunctionCatalog Parse(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("NPC 功能表格式不正确");
        var catalog = value.Deserialize<NpcFunctionCatalog>()
                      ?? throw new InvalidOperationException("NPC 功能表格式不正确");
        if (catalog.Version != 1) throw new InvalidOperationException("NPC 功能表版本不支持");

        var byIndex = new Dictionary<int, NpcFunction>();
        if (catalog.Functions.Length == 0) throw new InvalidOperationException("NPC 功能表是空的");
        foreach (var function in catalog.Functions)
        {
            if (function.Index < 0 || !byIndex.TryAdd(function.Index, function))
                throw new InvalidOperationException($"NPC 功能索引重复：{function.Index}");
            if (function.Params.Length != 3)
                throw new InvalidOperationException($"NPC 功能 {function.Index} 的参数不是三个");
        }

        foreach (var (npc, indices) in catalog.Npcs)
        {
            if (indices.Length == 0) throw new InvalidOperationException($"NPC {npc} 的功能表是空的");
            foreach (var index in indices)
            {
                if (!byIndex.TryGetValue(index, out var bound))
                    throw new InvalidOperationException($"NPC {npc} 挂到了不存在的功能 {index}");
                // 表里有几条没有人用的功能原本就没有名字（第 38 条），挂到 NPC 身上的必须有名字。
                if (bound.Name.Length == 0)
                    throw new InvalidOperationException($"NPC {npc} 的功能 {index} 没有名字");
            }
        }

        foreach (var (key, behavior) in catalog.Behaviors)
        {
            if (!int.TryParse(key, out var index) || !byIndex.TryGetValue(index, out var function))
                throw new InvalidOperationException($"功能行为挂到了不存在的功能：{key}");
            if (!NpcFunctionBehavior.KnownKinds.Contains(behavior.Kind))
                throw new InvalidOperationException($"功能 {index} 的行为没有实现：{behavior.Kind}");
            if (behavior.Kind == NpcFunctionBehavior.PullSword && behavior.RewardByClass.Count == 0)
                throw new InvalidOperationException($"功能 {index} 没有配置奖励");
            if (behavior.Kind == NpcFunctionBehavior.Revive && behavior.Percent is <= 0 or > 100)
                throw new InvalidOperationException($"功能 {index} 的复活比例不正确：{behavior.Percent}");

            function.Behavior = behavior;
        }

        return catalog;
    }

    private NpcFunction[] BuildIndex()
    {
        var size = Functions.Max(function => function.Index) + 1;
        var array = new NpcFunction[size];
        foreach (var function in Functions) array[function.Index] = function;
        return array;
    }
}
