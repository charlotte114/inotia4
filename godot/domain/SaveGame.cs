using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain;

/// <summary>手动存档槽数量：原版三个，体验版扩到十个，方便反复测任务时保进度。</summary>
public static class SaveGameStore
{
    public const int ManualSaveSlotCount = 10;

    /// <summary>
    /// 存档格式版本。记录结构或校验口径变了就加一，并在读档侧的升级链里补上从上一版
    /// 读回的迁移；比 <see cref="LegacySaveFormats"/> 更旧的档才按空槽处理。
    /// </summary>
    public const int SaveFormat = 43;

    /// <summary>仍然能读回并升级到当前格式的旧版本；新增升级步骤时同步加入这里。</summary>
    public static readonly int[] LegacySaveFormats = [42, 41, 40, 39, 38, 37, 36, 35, 34, 33];

    public static bool IsReadableSaveFormat(int format) =>
        format == SaveFormat || LegacySaveFormats.Contains(format);

    /// <summary>界面上的默认叫法；自定义名字在 <see cref="SaveSummary.Name"/>。</summary>
    public static string SaveSlotLabel(SaveSlotRef reference) =>
        reference.IsAuto ? "自动存档" : $"存档槽 {reference.Slot!.Value + 1}";

    /// <summary>存档名字的最大长度（按字符计）。</summary>
    public const int SaveNameMaxLength = 12;

    /// <summary>
    /// 存档名字只保留中文、英文和数字。<paramref name="value"/> 里其他字符直接去掉，超长截断；
    /// 全部被过滤掉时返回空串，调用方据此清掉自定义名字、回退到「存档槽 N」。
    /// 原版按 code point 过滤，范围都在基本平面内，逐字符判断等价。
    /// </summary>
    public static string SanitizeSaveName(string value)
    {
        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var character in value)
        {
            var kept = (character >= '\u3400' && character <= '\u4DBF')   // 㐀-䶿
                || (character >= '\u4E00' && character <= '\u9FFF')       // 一-鿿
                || (character >= '\uF900' && character <= '\uFAFF')       // 豈-﫿
                || (character >= 'A' && character <= 'Z')
                || (character >= 'a' && character <= 'z')
                || (character >= '0' && character <= '9');
            if (kept) builder.Append(character);
        }

        return builder.Length <= SaveNameMaxLength
            ? builder.ToString()
            : builder.ToString(0, SaveNameMaxLength);
    }

    /// <summary>会话当前的职业：会话只有角色卡一档（原版还有剧情会话的职业设定一档）。</summary>
    public static string? SessionClassId(Session session) => session.ClassId;

    /// <summary>存档槽里显示的一行摘要。对应原版 <c>SaveSummary</c>。</summary>
    public static SaveSummary SaveSummary(Session session, string mapId, string mapName,
        string storyClassName, string portrait)
    {
        var classId = SessionClassId(session) ?? throw new InvalidOperationException("存档缺少职业");
        return new SaveSummary
        {
            ClassId = classId,
            ClassName = storyClassName,
            Portrait = portrait,
            Level = session.PlayerLevel,
            MapId = mapId,
            MapName = mapName,
        };
    }

    /// <summary>把会话与世界状态收成一份存档。对应原版 <c>captureSaveGame</c>。</summary>
    public static SaveGame CaptureSaveGame(Session session, JsonNode? world, SaveSummary summary)
    {
        var snapshot = summary.Clone();
        snapshot.SavedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new SaveGame
        {
            Format = SaveFormat,
            Summary = snapshot,
            Session = session.CapturePersistentState(),
            World = world?.DeepClone(),
        };
    }

    /// <summary>把存档灌回一个同职业的新会话，返回世界状态。对应原版 <c>restoreSaveGame</c>。</summary>
    public static JsonNode? RestoreSaveGame(Session session, SaveGame game)
    {
        session.RestoreState(game.Session);
        return game.World;
    }

    /// <summary>Godot 版存档共用的一份 JSON 口径：camelCase 字段，与原版 <c>JSON.stringify</c> 同形。</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new DropRewardConverter() },
    };
}

/// <summary>
/// 存档写给谁：手动槽用序号（0..9），唯一的自动槽用 <see cref="SaveSlotRef.Auto"/>。
/// 对应原版 <c>SaveSlotRef = number | 'auto'</c>。
/// </summary>
public readonly record struct SaveSlotRef(int? Slot)
{
    public static SaveSlotRef Auto { get; } = new((int?)null);

    public static implicit operator SaveSlotRef(int slot) => new(slot);

    public bool IsAuto => Slot is null;

    /// <summary>
    /// 解析槽号文本：<c>auto</c> 是自动槽，<c>0</c>–<c>9</c> 是手动槽
    /// （原版标题页与 <c>--continue</c> 调试旗标共用这条口径）。
    /// </summary>
    public static bool TryParse(string value, out SaveSlotRef reference)
    {
        if (value == "auto")
        {
            reference = Auto;
            return true;
        }

        if (int.TryParse(value, out var slot) && slot is >= 0 and <= SaveGameStore.ManualSaveSlotCount - 1)
        {
            reference = new SaveSlotRef(slot);
            return true;
        }

        reference = Auto;
        return false;
    }
}

/// <summary>
/// 存档槽里显示的一行摘要。职业名、地图名和立绘路径在存档时就展开：标题页读档只要
/// 这份摘要加一张立绘，不必先把整个世界目录和职业目录加载起来。
/// <c>Name</c> 是玩家改的名字（只允许中文、英文、数字）；<c>SavedAt</c> 是写入时刻。
/// </summary>
public sealed class SaveSummary
{
    public string ClassId { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string Portrait { get; set; } = string.Empty;
    public int Level { get; set; }
    public string MapId { get; set; } = string.Empty;
    public string MapName { get; set; } = string.Empty;
    public string? Name { get; set; }
    public long? SavedAt { get; set; }

    public SaveSummary Clone() => new()
    {
        ClassId = ClassId,
        ClassName = ClassName,
        Portrait = Portrait,
        Level = Level,
        MapId = MapId,
        MapName = MapName,
        Name = Name,
        SavedAt = SavedAt,
    };
}

/// <summary>
/// 一份存档：会话状态加世界视图。原版的 <c>World</c> 是场景快照
/// （<c>StoryWorldViewSnapshot</c>）；Godot 版对应 <see cref="WorldSnapshotState"/>，
/// 这里保留原始 JSON 是为了让升级链在类型之外原样搬运（升级只看版本与道具，不改世界载荷），
/// 读档时由场景层反序列化并按 <see cref="SceneSnapshotRules"/> 校验。
/// </summary>
public sealed class SaveGame
{
    public int Format { get; set; }
    public SaveSummary Summary { get; set; } = new();
    public SessionState Session { get; set; } = new();
    public JsonNode? World { get; set; }
}

/// <summary>读一个槽的三种结果。对应原版 <c>SlotReading</c>。</summary>
public abstract record SlotReading
{
    public sealed record Empty : SlotReading;

    public sealed record Unreadable(string Reason) : SlotReading;

    public sealed record Ok(SaveGame Game) : SlotReading;
}

/// <summary>只带摘要的读槽结果：存档页显示用，不必把整份存档留在内存里。</summary>
public abstract record SlotSummaryReading
{
    public sealed record Empty : SlotSummaryReading;

    public sealed record Unreadable(string Reason) : SlotSummaryReading;

    public sealed record Ok(SaveSummary Summary) : SlotSummaryReading;
}

/// <summary>存档要用的那部分键值存储；测试传内存实现，引擎层用文件实现。</summary>
public interface ISaveStorage
{
    string? GetItem(string key);
    void SetItem(string key, string value);
    void RemoveItem(string key);
}

/// <summary>
/// 没有存储后端时（纯域层测试）读起来是空槽，写入直接失败。
/// 对应原版的 <c>noStorage</c> 兜底。
/// </summary>
public sealed class NoSaveStorage : ISaveStorage
{
    public static readonly NoSaveStorage Instance = new();

    public string? GetItem(string key) => null;

    public void SetItem(string key, string value) =>
        throw new InvalidOperationException("当前环境不支持本地存档");

    public void RemoveItem(string key) =>
        throw new InvalidOperationException("当前环境不支持本地存档");
}

/// <summary>
/// 手动槽与自动槽的本地持久化。手动键形如 <c>inotia4.story.v1.slot0</c>，自动槽是
/// <c>inotia4.story.v1.auto</c>，与音频设置 <c>inotia4.audio.v1</c> 同一套命名。
/// 对应原版 <c>SaveSlots</c>。
/// </summary>
public sealed class SaveSlots
{
    public const string DefaultPrefix = "inotia4.story.v1";

    private readonly ISaveStorage _storage;
    private readonly string _prefix;

    /// <summary>按原始字符串缓存的摘要；存档页反复读同一批槽时只解析一次。</summary>
    private readonly Dictionary<string, (string Raw, SlotSummaryReading Reading)> _summaryCache = new();

    public SaveSlots(ISaveStorage? storage = null, string prefix = DefaultPrefix)
    {
        _storage = storage ?? NoSaveStorage.Instance;
        _prefix = prefix;
    }

    private string Key(SaveSlotRef reference)
    {
        if (reference.IsAuto) return $"{_prefix}.auto";
        var slot = reference.Slot!.Value;
        if (slot < 0 || slot >= SaveGameStore.ManualSaveSlotCount)
            throw new InvalidOperationException("存档槽编号无效");
        return $"{_prefix}.slot{slot}";
    }

    /// <summary>删除与改名只对手动槽开放；自动槽是固定的一格，界面也不会给出入口。</summary>
    private string ManualKey(SaveSlotRef reference)
    {
        if (reference.IsAuto) throw new InvalidOperationException("自动存档不能删除或改名");
        return Key(reference);
    }

    /// <summary>
    /// 只读摘要：标题页/存档页显示用。解析结果按原始字符串缓存，存档没变就不重复解析；
    /// 要整份存档（真正读档）仍用 <see cref="Inspect"/>。
    /// </summary>
    public SlotSummaryReading Peek(SaveSlotRef reference)
    {
        var key = Key(reference);
        string? raw;
        try { raw = _storage.GetItem(key); }
        catch { return new SlotSummaryReading.Unreadable("无法读取本地存档"); }
        if (raw is null)
        {
            _summaryCache.Remove(key);
            return new SlotSummaryReading.Empty();
        }

        if (_summaryCache.TryGetValue(key, out var cached) && cached.Raw == raw) return cached.Reading;
        var reading = SummaryOf(raw);
        _summaryCache[key] = (raw, reading);
        return reading;
    }

    private SlotSummaryReading SummaryOf(string raw)
    {
        JsonObject? record;
        try { record = JsonNode.Parse(raw) as JsonObject; }
        catch { return new SlotSummaryReading.Unreadable("存档内容不是有效 JSON"); }
        if (record is null) return new SlotSummaryReading.Unreadable("存档内容不是对象");
        var format = ReadFormat(record);
        if (format is not null && !SaveGameStore.IsReadableSaveFormat(format.Value))
            return new SlotSummaryReading.Empty();
        if (format is null) return new SlotSummaryReading.Unreadable("存档缺少有效版本");
        if (record["session"] is null || record["world"] is null)
            return new SlotSummaryReading.Unreadable("存档缺少会话或世界状态");
        if (!ReadSummary(record, out var summary))
            return new SlotSummaryReading.Unreadable("存档摘要无效");
        return new SlotSummaryReading.Ok(summary);
    }

    public SlotReading Inspect(SaveSlotRef reference)
    {
        var key = Key(reference);
        string? raw;
        try { raw = _storage.GetItem(key); }
        catch { return new SlotReading.Unreadable("无法读取本地存档"); }
        if (raw is null) return new SlotReading.Empty();

        JsonObject? record;
        try { record = JsonNode.Parse(raw) as JsonObject; }
        catch { return new SlotReading.Unreadable("存档内容不是有效 JSON"); }
        if (record is null) return new SlotReading.Unreadable("存档内容不是对象");
        var format = ReadFormat(record);
        if (format is not null && !SaveGameStore.IsReadableSaveFormat(format.Value))
            return new SlotReading.Empty();
        if (format is null) return new SlotReading.Unreadable("存档缺少有效版本");
        if (record["session"] is null || record["world"] is null)
            return new SlotReading.Unreadable("存档缺少会话或世界状态");
        if (!ReadSummary(record, out _))
            return new SlotReading.Unreadable("存档摘要无效");

        SaveGame game;
        try { game = JsonSerializer.Deserialize<SaveGame>(raw, SaveGameStore.JsonOptions)!; }
        catch (JsonException) { return new SlotReading.Unreadable("存档内容不符合存档结构"); }
        return new SlotReading.Ok(game);
    }

    /// <summary>写不进去（容量或权限）就抛错，由界面报「保存失败」。</summary>
    public void Write(SaveSlotRef reference, SaveGame game)
    {
        // 覆盖旧档时沿用那个槽原来的自定义名字：只有玩家改名才会换名字。
        var existing = game.Summary.Name is null ? ExistingName(reference) : null;
        var record = game;
        if (existing is not null)
        {
            var summary = game.Summary.Clone();
            summary.Name = existing;
            record = new SaveGame
            {
                Format = game.Format,
                Summary = summary,
                Session = game.Session,
                World = game.World,
            };
        }

        var key = Key(reference);
        _storage.SetItem(key, JsonSerializer.Serialize(record, SaveGameStore.JsonOptions));
        _summaryCache.Remove(key);
    }

    public void Erase(SaveSlotRef reference)
    {
        var key = ManualKey(reference);
        _storage.RemoveItem(key);
        _summaryCache.Remove(key);
    }

    /// <summary>
    /// 改存档名字。名字按 <see cref="SaveGameStore.SanitizeSaveName"/> 过滤；过滤后为空表示
    /// 清掉自定义名字。返回实际存下的名字（清空时为 null）；槽里没有有效存档时不改。
    /// </summary>
    public string? Rename(SaveSlotRef reference, string name)
    {
        ManualKey(reference);
        var reading = Inspect(reference);
        if (reading is not SlotReading.Ok ok)
            throw new InvalidOperationException("这个存档槽里没有可以改名的存档");
        var applied = SaveGameStore.SanitizeSaveName(name);
        if (applied.Length == 0) applied = null;
        var summary = ok.Game.Summary.Clone();
        summary.Name = applied;
        var key = Key(reference);
        _storage.SetItem(key, JsonSerializer.Serialize(new SaveGame
        {
            Format = ok.Game.Format,
            Summary = summary,
            Session = ok.Game.Session,
            World = ok.Game.World,
        }, SaveGameStore.JsonOptions));
        _summaryCache.Remove(key);
        return applied;
    }

    private string? ExistingName(SaveSlotRef reference)
    {
        var reading = Inspect(reference);
        return reading is SlotReading.Ok ok ? ok.Game.Summary.Name : null;
    }

    /// <summary>format 是数字且不可读 → 空槽；不是数字 → 无效版本。与原版同口径。</summary>
    private static int? ReadFormat(JsonObject record)
    {
        if (record["format"] is not JsonValue value) return null;
        // 原版只认整数版本号：37.9 这类值不截断成 37，按无效版本处理。
        if (!value.TryGetValue<double>(out var number) || !double.IsFinite(number) ||
            number != Math.Truncate(number) || number < int.MinValue || number > int.MaxValue)
            return null;
        return (int)number;
    }

    /// <summary>摘要校验照原版：classId / mapId 必须是字符串，level 必须是有限数字。</summary>
    private static bool ReadSummary(JsonObject record, out SaveSummary summary)
    {
        summary = new SaveSummary();
        if (record["summary"] is not JsonObject node) return false;
        if (node["classId"] is not JsonValue classId || !classId.TryGetValue<string>(out var classIdValue))
            return false;
        if (node["mapId"] is not JsonValue mapId || !mapId.TryGetValue<string>(out var mapIdValue))
            return false;
        if (node["level"] is not JsonValue level || !level.TryGetValue<double>(out var levelValue)
            || !double.IsFinite(levelValue))
            return false;

        summary = JsonSerializer.Deserialize<SaveSummary>(node.ToJsonString(), SaveGameStore.JsonOptions) ??
                  new SaveSummary();
        summary.ClassId = classIdValue;
        summary.MapId = mapIdValue;
        summary.Level = (int)levelValue;
        return true;
    }
}
