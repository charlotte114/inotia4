using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using InotiaStory.Domain.Character;

namespace InotiaStory.Domain;

/// <summary>
/// 地面掉落库，逐条照搬 <c>src/domain/ground-loot.ts</c>：掉落按图索引、每图 64 件封顶
/// 淘汰最旧、飞行状态按帧推进、附近 12px 拾取与剧情接管前的全拾。
/// 存档快照随 <c>SessionState.groundLoot</c> 走，跨切图与重启保留。
/// </summary>
public sealed class GroundLootStore
{
    /// <summary>每张地图保留的地面掉落上限；超出时先清最早生成的。</summary>
    private const int MaxGroundDropsPerMap = 64;

    /// <summary>拾取判定以脚点为中心的半格范围。</summary>
    private const int GroundPickupRadiusPx = 12;

    public sealed record GroundFlight(float X, float Y, int Direction, int RemainingMs, int DurationMs);

    public sealed record GroundDrop(
        string Id, string Map, float X, float Y, Drops.DropReward Reward,
        long? CreatedAtMs = null, GroundFlight? Flight = null);

    /// <summary>存档快照。原版 <c>{nextId, drops}</c>；DropReward 的 kind 判别由转换器处理。</summary>
    public sealed record GroundLootState(int NextId, IReadOnlyList<GroundDrop> Drops);

    private int _nextId;
    private readonly Dictionary<string, GroundDrop> _drops = new();

    /// <summary>每张地图的掉落 id，按插入序排列——原版用 <c>Set</c>，淘汰最旧时靠这个顺序。</summary>
    private readonly Dictionary<string, List<string>> _byMap = new();

    /// <summary>掉落内容/飞行状态的版本号；界面只在它变化时重建，避免每帧克隆整张表。</summary>
    public int Revision { get; private set; }

    public GroundLootState CaptureState() => new(_nextId, _drops.Values.Select(Clone).ToList());

    public void RestoreState(GroundLootState state)
    {
        _nextId = state.NextId;
        _drops.Clear();
        _byMap.Clear();
        foreach (var drop in state.Drops)
        {
            _drops[drop.Id] = Clone(drop);
            Track(_drops[drop.Id]);
        }

        Revision++;
    }

    public IReadOnlyList<GroundDrop> Add(string map, float x, float y, IReadOnlyList<Drops.DropReward> rewards,
        long? nowMs = null)
    {
        var added = new List<GroundDrop>();
        foreach (var reward in rewards)
        {
            var id = $"ground-{++_nextId}";
            var drop = new GroundDrop(id, map, x, y, CloneReward(reward), CreatedAtMs: nowMs);
            _drops[drop.Id] = drop;
            Track(drop);
            added.Add(Clone(drop));
        }

        Prune(map);
        if (added.Count > 0) Revision++;
        return added;
    }

    /// <summary>队伍掉落共用一张背包，但地面总量仍要封顶：每图最多 64 件，超出淘汰最旧的。</summary>
    private void Prune(string map)
    {
        var onMap = OnMap(map);
        if (onMap.Count <= MaxGroundDropsPerMap) return;
        var overflow = onMap
            .OrderBy(drop => drop.CreatedAtMs ?? long.MaxValue)
            .Take(onMap.Count - MaxGroundDropsPerMap);
        foreach (var drop in overflow)
        {
            _drops.Remove(drop.Id);
            Untrack(drop);
        }
    }

    private void Track(GroundDrop drop)
    {
        if (!_byMap.TryGetValue(drop.Map, out var ids)) _byMap[drop.Map] = ids = new List<string>();
        if (!ids.Contains(drop.Id)) ids.Add(drop.Id);
    }

    private void Untrack(GroundDrop drop)
    {
        if (!_byMap.TryGetValue(drop.Map, out var ids)) return;
        ids.Remove(drop.Id);
        if (ids.Count == 0) _byMap.Remove(drop.Map);
    }

    private List<GroundDrop> OnMap(string map)
    {
        if (!_byMap.TryGetValue(map, out var ids)) return [];
        var result = new List<GroundDrop>();
        foreach (var id in ids)
            if (_drops.TryGetValue(id, out var drop))
                result.Add(drop);
        return result;
    }

    public void AddFlying(string map, (float X, float Y) origin, (float X, float Y, int Direction) landing,
        string item, int durationMs)
    {
        var added = Add(map, landing.Item1, landing.Item2, [new Drops.DropReward.ItemDrop(item)]);
        var drop = _drops[added[0].Id];
        _drops[drop.Id] = drop with
        {
            Flight = new GroundFlight(origin.Item1, origin.Item2, landing.Direction, durationMs, durationMs),
        };
    }

    public void Advance(string map, int deltaMs)
    {
        if (deltaMs <= 0) return;
        foreach (var drop in OnMap(map))
            if (drop.Flight is { } flight)
            {
                var remaining = flight.RemainingMs - deltaMs;
                if (remaining <= 0)
                {
                    _drops[drop.Id] = drop with { Flight = null };
                    Revision++;
                }
                else
                {
                    _drops[drop.Id] = drop with
                    {
                        Flight = flight with { RemainingMs = remaining },
                    };
                }
            }
    }

    public IReadOnlyList<GroundDrop> ForMap(string map) => OnMap(map).Select(Clone).ToList();

    /// <summary>
    /// 附近 12px 内的落地掉落：只有一张共享背包，谁走过来都能拾取。
    /// <paramref name="reject"/> 收到没能收下的掉落（回调返回 false，东西留在地上），
    /// 界面用它把「捡不起来」的也摆出来。
    /// </summary>
    public IReadOnlyList<GroundDrop> CollectNearby(string map, float x, float y,
        Func<Drops.DropReward, bool> collect, Action<GroundDrop>? reject = null)
    {
        var nearby = OnMap(map).Where(drop => drop.Flight is null &&
            Math.Abs(drop.X - x) <= GroundPickupRadiusPx && Math.Abs(drop.Y - y) <= GroundPickupRadiusPx);
        var taken = new List<GroundDrop>();
        foreach (var drop in nearby)
        {
            if (!collect(CloneReward(drop.Reward))) { reject?.Invoke(drop); continue; }
            _drops.Remove(drop.Id);
            Untrack(drop);
            taken.Add(Clone(drop));
        }

        if (taken.Count > 0) Revision++;
        return taken;
    }

    /// <summary>
    /// 剧情接管前自动拾取本图全部地面掉落：包括飞行中的魔法宝石和尚未走到的物品。
    /// 回调返回 false 时保留该掉落（例如背包拒收或没有可结算的战斗资源）。
    /// </summary>
    public IReadOnlyList<GroundDrop> CollectAll(string map, Func<Drops.DropReward, bool> collect)
    {
        var taken = new List<GroundDrop>();
        foreach (var drop in OnMap(map))
        {
            if (!collect(CloneReward(drop.Reward))) continue;
            _drops.Remove(drop.Id);
            Untrack(drop);
            taken.Add(Clone(drop));
        }

        if (taken.Count > 0) Revision++;
        return taken;
    }

    private static GroundDrop Clone(GroundDrop drop) => drop with { Reward = CloneReward(drop.Reward) };

    /// <summary>原版快照走 structuredClone：实例与品级快照都是独立一份，改副本不动到地面。</summary>
    private static Drops.DropReward CloneReward(Drops.DropReward reward) => reward switch
    {
        Drops.DropReward.ItemDrop item => item with { Instance = item.Instance?.DeepClone() },
        _ => reward,
    };
}

/// <summary>
/// <see cref="Drops.DropReward"/> 的 JSON 转换器：形状与原版一致——
/// 物品是 <c>{kind:"item", item, quantity, instance?, roll?}</c>，金币是 <c>{kind:"money", amount}</c>。
/// </summary>
public sealed class DropRewardConverter : JsonConverter<Drops.DropReward>
{
    public override Drops.DropReward Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        var kind = root.TryGetProperty("kind", out var kindElement) ? kindElement.GetString() : null;
        return kind switch
        {
            "item" => new Drops.DropReward.ItemDrop(
                root.GetProperty("item").GetString() ?? throw new JsonException("掉落物品引用无效"),
                root.TryGetProperty("instance", out var instance) && instance.ValueKind != JsonValueKind.Null
                    ? instance.Deserialize<ItemInstance>(options)
                    : null,
                root.TryGetProperty("roll", out var roll) && roll.ValueKind != JsonValueKind.Null
                    ? roll.Deserialize<Drops.DropRoll>(options)
                    : null),
            "money" => new Drops.DropReward.MoneyDrop(root.GetProperty("amount").GetInt32()),
            _ => throw new JsonException($"掉落奖励种类无效：{kind}"),
        };
    }

    public override void Write(Utf8JsonWriter writer, Drops.DropReward value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        switch (value)
        {
            case Drops.DropReward.ItemDrop item:
                writer.WriteString("kind", "item");
                writer.WriteString("item", item.Item);
                writer.WriteNumber("quantity", 1);
                if (item.Instance is not null)
                {
                    writer.WritePropertyName("instance");
                    JsonSerializer.Serialize(writer, item.Instance, options);
                }

                if (item.Roll is not null)
                {
                    writer.WritePropertyName("roll");
                    JsonSerializer.Serialize(writer, item.Roll, options);
                }

                break;
            case Drops.DropReward.MoneyDrop money:
                writer.WriteString("kind", "money");
                writer.WriteNumber("amount", money.Amount);
                break;
            default:
                throw new JsonException($"掉落奖励种类无效：{value.GetType().Name}");
        }

        writer.WriteEndObject();
    }
}
