using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 一条待校验的值：<see cref="Present"/> 是「键在不在」——JSON 里「缺键」与「显式 null」
/// 必须分开，原版的 <c>optional</c>（缺键跳过）与 <c>nullable</c>（null 跳过）就是靠这个区分的，
/// 而 <c>JsonObject[key]</c> 两种都返回 null。
/// </summary>
public readonly struct ShapeValue
{
    public ShapeValue(JsonNode? node)
    {
        Node = node;
        Present = true;
    }

    /// <summary>键不存在（原版的 <c>undefined</c>）。数组元素不会出现这种值。</summary>
    public static ShapeValue Missing => default;

    public JsonNode? Node { get; }

    public bool Present { get; }
}

/// <summary>一条检查：值不合法就抛 <see cref="InvalidDataException"/>（与关系校验同一口径）。</summary>
public delegate void ShapeCheck(ShapeValue value, string path);

/// <summary>
/// 内容文件的形状校验原语，逐条对照 <c>src/application/content-validation.ts</c> 的
/// <c>text</c>／<c>object</c>／<c>array</c>／<c>oneOf</c> 那一套。
///
/// 为什么单独做一层：Godot 侧的内容是直接反序列化成模型的，字段名写错、必填字段缺失都会被
/// 「默认值」静默吞掉——地图少一个 <c>width</c> 就变成 0×0，人物的 <c>clips</c> 拼错就只剩空动作。
/// 原版在构建期用这层 schema 把这类错误挡在内容目录外；这一层搬过来，<c>--validatecontent</c>
/// 才有同一道闸。
///
/// 校验对象是**原始 JSON**（<see cref="JsonNode"/>），不是模型：模型已经丢掉「缺键」这个信息了。
/// </summary>
public static class ContentShape
{
    /// <summary>不合法时的统一口径，与原版 <c>requireValue</c> 的文案一致。</summary>
    public static void Require(bool condition, string path, string message)
    {
        if (!condition) throw new InvalidDataException($"内容无效 {path}: {message}");
    }

    public static readonly ShapeCheck Text = (value, path) =>
        Require(IsKind(value, JsonValueKind.String), path, "需要文字");

    public static readonly ShapeCheck Number = (value, path) =>
        Require(IsKind(value, JsonValueKind.Number) && TryDouble(value.Node, out var number) && double.IsFinite(number),
            path, "需要有限数字");

    public static readonly ShapeCheck Positive = (value, path) =>
    {
        Number(value, path);
        TryDouble(value.Node, out var number);
        Require(number > 0, path, "必须大于零");
    };

    public static readonly ShapeCheck Integer = (value, path) =>
    {
        Number(value, path);
        TryDouble(value.Node, out var number);
        Require(IsInteger(number) && number >= 0, path, "需要非负整数");
    };

    public static readonly ShapeCheck Count = (value, path) =>
    {
        Integer(value, path);
        TryDouble(value.Node, out var number);
        Require(number > 0, path, "必须是正整数");
    };

    /// <summary>骰面：正整数且不超过 99（原版是从 1 掷到 99 的整型判定）。</summary>
    public static readonly ShapeCheck DiceFace = (value, path) =>
    {
        Count(value, path);
        TryDouble(value.Node, out var number);
        Require(number <= 99, path, "骰面不能超过 99");
    };

    /// <summary>可以是负数、但必须是整数（尺寸偏移这类）。</summary>
    public static readonly ShapeCheck OffsetInteger = (value, path) =>
    {
        Number(value, path);
        TryDouble(value.Node, out var number);
        Require(IsInteger(number), path, "需要整数");
    };

    public static readonly ShapeCheck Flag = (value, path) =>
        Require(IsKind(value, JsonValueKind.True) || IsKind(value, JsonValueKind.False), path, "需要布尔值");

    /// <summary>游戏内部资源路径：<c>assets/…</c> 或 <c>content/…</c>，且不许出现 <c>..</c>。</summary>
    public static readonly ShapeCheck AssetPath = (value, path) =>
    {
        Text(value, path);
        var text = Str(value.Node)!;
        Require((text.StartsWith("assets/", StringComparison.Ordinal) ||
                 text.StartsWith("content/", StringComparison.Ordinal)) &&
                text.All(character => character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'
                    or '_' or '.' or '/' or '-') &&
                !text.Split('/').Contains(".."), path, "需要游戏内部资源路径");
    };

    /// <summary>缺键就跳过（原版 <c>optional</c>）；显式 null 仍需通过检查。</summary>
    public static ShapeCheck Optional(ShapeCheck check) => (value, path) =>
    {
        if (value.Present) check(value, path);
    };

    /// <summary>显式 null 就跳过（原版 <c>nullable</c>）；缺键仍要报错，与原版一致。</summary>
    public static ShapeCheck Nullable(ShapeCheck check) => (value, path) =>
    {
        if (value.Present && value.Node is null) return;
        check(value, path);
    };

    public static ShapeCheck OneOf(params string[] values) => (value, path) =>
    {
        Require(IsKind(value, JsonValueKind.String) && Array.IndexOf(values, Str(value.Node)!) >= 0,
            path, $"需要 {string.Join('/', values)}");
    };

    /// <summary>按判别字段派发的联合类型（原版 <c>variant</c>）。</summary>
    public static ShapeCheck Variant(string key, IReadOnlyDictionary<string, ShapeCheck> variants) => (value, path) =>
    {
        Require(IsObject(value), path, "需要对象");
        var kind = Str(((JsonObject)value.Node!)[key]);
        Require(kind is not null && variants.ContainsKey(kind), path, $"未知 {key}: {kind ?? "无"}");
        // 上面这道 Require 已经保证 kind 非空且命中，失败时当场抛错，走不到这一行。
        variants[kind!](value, path);
    };

    public static ShapeCheck ArrayOf(ShapeCheck check) => (value, path) =>
    {
        Require(value.Present && value.Node is JsonArray, path, "需要数组");
        var items = (JsonArray)value.Node!;
        for (var index = 0; index < items.Count; index++)
            check(new ShapeValue(items[index]), $"{path}[{index}]");
    };

    /// <summary>键值表：值逐个检查，键名不校验（内容里本来就是数据键）。</summary>
    public static ShapeCheck Record(ShapeCheck check) => (value, path) =>
    {
        Require(IsObject(value), path, "需要对象");
        foreach (var (key, item) in (JsonObject)value.Node!)
            check(new ShapeValue(item), $"{path}.{key}");
    };

    /// <summary>
    /// 固定字段的对象：**多一个键也报错**（原版同样如此）——内容里最常见的错法就是把
    /// <c>width</c> 敲成 <c>widht</c>，不查未知键的话它会静默变成 0。
    /// </summary>
    public static ShapeCheck Object(IReadOnlyDictionary<string, ShapeCheck> fields) => (value, path) =>
    {
        Require(IsObject(value), path, "需要对象");
        var data = (JsonObject)value.Node!;
        foreach (var (key, _) in data)
            Require(fields.ContainsKey(key), $"{path}.{key}", "未定义字段");
        foreach (var (key, check) in fields)
        {
            // 缺键与显式 null 必须分开传给检查器：optional 只跳过后者里的前者，
            // nullable 正相反（见 ShapeValue 的注释）。
            var present = data.TryGetPropertyValue(key, out var node);
            check(present ? new ShapeValue(node) : ShapeValue.Missing, $"{path}.{key}");
        }
    };

    /// <summary>字段表的构造糖：<c>Fields(("id", Text), ("name", Text))</c>。</summary>
    public static Dictionary<string, ShapeCheck> Fields(params (string Name, ShapeCheck Check)[] fields)
    {
        var table = new Dictionary<string, ShapeCheck>(fields.Length, StringComparer.Ordinal);
        foreach (var (name, check) in fields) table[name] = check;
        return table;
    }

    /// <summary>字段表合并（原版的 <c>{...base, extra}</c>）；同名后者覆盖前者。</summary>
    public static Dictionary<string, ShapeCheck> Merge(params IReadOnlyDictionary<string, ShapeCheck>[] tables)
    {
        var merged = new Dictionary<string, ShapeCheck>(StringComparer.Ordinal);
        foreach (var table in tables)
        foreach (var (key, check) in table)
            merged[key] = check;
        return merged;
    }

    /// <summary>标识唯一（原版 <c>unique</c>）。</summary>
    public static void Unique(IEnumerable<string> ids, string path)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids) Require(seen.Add(id), path, "标识重复");
    }

    /// <summary>取字符串；不是字符串返回 null。</summary>
    public static string? Str(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.TryGetValue<string>(out var text)
            ? text
            : null;

    /// <summary>取数字；不是数字或不是有限值返回 false。JSON 的整数与浮点都能读。</summary>
    public static bool TryDouble(JsonNode? node, out double number)
    {
        number = double.NaN;
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number) return false;
        // 快路径：JsonElement 支撑的数值可以直接读；读不出来再退回文本解析（整数节点曾在这里抛过）。
        if (value.TryGetValue<double>(out var direct))
        {
            if (!double.IsFinite(direct)) return false;
            number = direct;
            return true;
        }

        if (!double.TryParse(node.ToJsonString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return false;
        if (!double.IsFinite(parsed)) return false;
        number = parsed;
        return true;
    }

    private static bool IsObject(ShapeValue value) => value.Present && value.Node is JsonObject;

    private static bool IsKind(ShapeValue value, JsonValueKind kind) =>
        value.Present && value.Node is JsonValue json && json.GetValueKind() == kind;

    private static bool IsInteger(double number) => number == Math.Truncate(number);
}
