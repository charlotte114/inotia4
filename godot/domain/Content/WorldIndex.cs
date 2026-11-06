using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 世界目录：地图清单、角色定义、景物素材索引与剧情特效表，
/// 对应 <c>public/content/world.json</c>。
/// </summary>
public sealed class WorldIndex
{
    [JsonPropertyName("version")] public int Version { get; set; }

    [JsonPropertyName("maps")] public MapEntry[] Maps { get; set; } = Array.Empty<MapEntry>();

    [JsonPropertyName("actors")] public Dictionary<string, ActorDefinition> Actors { get; set; } = new();

    [JsonPropertyName("props")] public PropEntry[] Props { get; set; } = Array.Empty<PropEntry>();

    /// <summary>
    /// 对白立绘（原版 <c>WorldIndex.portraits</c>）：12 张，按名字索引。
    /// 剧本的 <c>dialogue.portrait</c> 引它；界面资源表里另有同名的一份，供对话框取图。
    /// </summary>
    [JsonPropertyName("portraits")] public Dictionary<string, WorldPortrait> Portraits { get; set; } = new();

    /// <summary>
    /// 剧情特效：特效 id → 若干片段与层位。对应原版 <c>WorldIndex.storyEffects</c>
    /// （层位来自 EFFECTINFOBASE +3：<c>ground</c> 画在底图之上、<c>above-characters</c> 画在所有角色之上）。
    /// </summary>
    [JsonPropertyName("storyEffects")]
    public Dictionary<string, StoryEffectEntry> StoryEffects { get; set; } = new();

    /// <summary>按 id 取一个剧情特效；没有就返回 <c>null</c>。</summary>
    public StoryEffectEntry? StoryEffect(string id) =>
        StoryEffects.TryGetValue(id, out var entry) ? entry : null;
}

/// <summary>对白立绘：图文件与原始尺寸（原版 <c>WorldIndex.portraits</c> 的条目）。</summary>
public sealed class WorldPortrait
{
    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;

    [JsonPropertyName("width")] public int Width { get; set; }

    [JsonPropertyName("height")] public int Height { get; set; }
}

/// <summary>一个剧情特效：按名字索引的片段，以及它画在哪一层。</summary>
public sealed class StoryEffectEntry
{
    [JsonPropertyName("clips")] public Dictionary<string, EffectClip> Clips { get; set; } = new();

    /// <summary><c>ground</c> 或 <c>above-characters</c>；缺省按 <c>above-characters</c> 处理。</summary>
    [JsonPropertyName("placement")] public string? Placement { get; set; }

    /// <summary>是否画在角色之下（原版 <c>placement === 'ground'</c>）。</summary>
    public bool IsGround => Placement == "ground";

    /// <summary>
    /// 取一个片段。<c>default</c> 是剧情 <c>location-effect</c> 用的那一个；
    /// 缺 <c>default</c> 时退回第一个片段，避免整条演出因为命名差异停掉。
    /// </summary>
    public EffectClip? Clip(string? name = "default")
    {
        if (name is not null && Clips.TryGetValue(name, out var exact)) return exact;
        return Clips.TryGetValue("default", out var fallback) ? fallback : Clips.Values.FirstOrDefault();
    }
}

/// <summary>一层特效的绘制方式。对应原版 <c>EffectBlend</c>。</summary>
public static class EffectBlends
{
    public const string Normal = "normal";
    public const string Multiply = "multiply";
    public const string Screen = "screen";
    public const string Add = "add";

    /// <summary>结果依赖背景像素的那些运算；原版单独标出来，按最接近的混合方式画。</summary>
    public const string Backdrop = "backdrop";
}

/// <summary>
/// 特效的一层：一张图集加它的绘制方式与原版运算。
/// 对应原版 <c>EffectLayer</c>。
/// </summary>
public sealed class EffectLayer
{
    /// <summary>纹理键，同时是动画键。</summary>
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;

    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;

    /// <summary><c>normal</c>／<c>multiply</c>／<c>screen</c>／<c>add</c>／<c>backdrop</c>。</summary>
    [JsonPropertyName("blend")] public string Blend { get; set; } = EffectBlends.Normal;

    /// <summary>原版滤镜链，按作用顺序排列（<c>multiply</c>／<c>add</c>／<c>screen</c>／…）。</summary>
    [JsonPropertyName("operations")] public string[] Operations { get; set; } = [];
}

/// <summary>
/// 特效片段：图集加按绘制顺序排列的层。对应原版 <c>EffectClip</c>。
/// </summary>
public sealed class EffectClip
{
    /// <summary>导出契约版本，导出器、校验器和运行时读同一个数。</summary>
    [JsonPropertyName("version")] public int Version { get; set; }

    [JsonPropertyName("frameWidth")] public int FrameWidth { get; set; }

    [JsonPropertyName("frameHeight")] public int FrameHeight { get; set; }

    [JsonPropertyName("frames")] public int Frames { get; set; }

    [JsonPropertyName("originX")] public float OriginX { get; set; }

    [JsonPropertyName("originY")] public float OriginY { get; set; }

    [JsonPropertyName("frameRate")] public float FrameRate { get; set; }

    [JsonPropertyName("mirrorX")] public bool MirrorX { get; set; }

    [JsonPropertyName("layers")] public EffectLayer[] Layers { get; set; } = [];
}

public sealed class MapEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>相对内容根目录的地图定义路径，例如 <c>content/maps/xxx.json</c>。</summary>
    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;
}

/// <summary>景物键到 PNG 的映射。地图 feature 只引用键，不直接写路径。</summary>
public sealed class PropEntry
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;

    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;
}
