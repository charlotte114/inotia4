using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 角色定义：一组按方向命名的动画片段，加上一个脚底碰撞盒。
/// 片段名形如 <c>walk-east</c>、<c>idle-south</c>、<c>attack-north</c>。
/// </summary>
public sealed class ActorDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>立绘键（菜单里的头像按它查 <c>menu-panels.json</c> 的 <c>character.portraits</c>）。</summary>
    [JsonPropertyName("portrait")] public string? Portrait { get; set; }

    /// <summary>没有任务可谈时的闲话。空串表示一路小心。</summary>
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;

    /// <summary>
    /// 这个角色提供的功能。目前用到 <c>fusion-machine</c>（融合器，开合成台）；
    /// 商店不看这个字段（商人按 actor id 就是商店 id 判定）。
    /// </summary>
    [JsonPropertyName("service")] public string Service { get; set; } = string.Empty;

    /// <summary>
    /// 这个角色是可开的宝箱，值就是掉落目录里的宝箱档位（<c>ordinary</c> / <c>improved</c> / <c>boss</c>）。
    /// <c>null</c> 表示不是宝箱。对应原版 <c>ActorDefinition.chest</c>。
    /// </summary>
    [JsonPropertyName("chest")] public string? Chest { get; set; }

    [JsonPropertyName("clips")] public Dictionary<string, ActorClip> Clips { get; set; } = new();

    /// <summary>相对脚点的碰撞盒，例如 <c>{x:-8, y:-8, width:16, height:16}</c>。</summary>
    [JsonPropertyName("collision")] public CollisionBox Collision { get; set; } = new();

    /// <summary>
    /// 特效锚点（相对脚点）。剧情 <c>effect</c> 把表情／光效挂在这个点上；
    /// 缺省是 (0,0)，即脚点本身。对应原版 <c>actor.effectAnchor ?? {x:0,y:0}</c>。
    /// </summary>
    [JsonPropertyName("effectAnchor")] public AnchorPoint? EffectAnchor { get; set; }

    /// <summary>头顶锚点（相对脚点），头顶状态条与标记用；缺省按 (0,0)。</summary>
    [JsonPropertyName("headAnchor")] public AnchorPoint? HeadAnchor { get; set; }

    public bool HasClip(string name) => Clips.ContainsKey(name);

    /// <summary>
    /// 是不是「四向素材」：有东西向片段，朝向已经由片段本身表达。
    /// 这类角色不能再叠加地图摆放点的 flip，否则东西镜像正负抵消，人会背对行进方向走。
    /// </summary>
    public bool IsDirectional =>
        Clips.ContainsKey("idle-east") || Clips.ContainsKey("idle-west") ||
        Clips.ContainsKey("walk-east") || Clips.ContainsKey("walk-west");

    /// <summary>
    /// 当前片段要不要水平镜像。
    ///
    /// 朝东的素材通常是朝西图的原样副本再翻转（<see cref="ActorClip.MirrorX"/>），
    /// 所以四向角色直接听片段的；只有单向素材（灯、火把这类静态物件）才用摆放点的 flip 决定左右。
    /// </summary>
    public bool IsMirrored(ActorClip clip, bool placementFlip) =>
        clip.MirrorX != (IsDirectional ? false : placementFlip);
}

/// <summary>
/// 一个动画片段。对应的 PNG 是一条横向片带：共 <see cref="Frames"/> 帧，
/// 每帧 <see cref="FrameWidth"/> × <see cref="FrameHeight"/>。
/// </summary>
public sealed class ActorClip
{
    [JsonPropertyName("frameWidth")] public int FrameWidth { get; set; }

    [JsonPropertyName("frameHeight")] public int FrameHeight { get; set; }

    [JsonPropertyName("frames")] public int Frames { get; set; }

    /// <summary>以帧宽为基准的锚点比例，乘出来就是脚点在该帧里的横坐标。</summary>
    [JsonPropertyName("originX")] public float OriginX { get; set; }

    /// <summary>以帧高为基准的锚点比例，乘出来就是脚点在该帧里的纵坐标。</summary>
    [JsonPropertyName("originY")] public float OriginY { get; set; }

    /// <summary>每秒帧数。</summary>
    [JsonPropertyName("frameRate")] public float FrameRate { get; set; } = 16.67f;

    [JsonPropertyName("mirrorX")] public bool MirrorX { get; set; }

    [JsonPropertyName("layers")] public ActorClipLayer[] Layers { get; set; } = Array.Empty<ActorClipLayer>();
}

/// <summary>片段的一层贴图。绝大多数角色只有一层；多层用于叠加衣物或武器。</summary>
public sealed class ActorClipLayer
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;

    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;

    [JsonPropertyName("blend")] public string Blend { get; set; } = "normal";
}

public sealed class CollisionBox
{
    [JsonPropertyName("x")] public float X { get; set; } = -8f;

    [JsonPropertyName("y")] public float Y { get; set; } = -8f;

    [JsonPropertyName("width")] public float Width { get; set; } = 16f;

    [JsonPropertyName("height")] public float Height { get; set; } = 16f;
}

/// <summary>
/// 一个相对脚点的锚点，只有位置没有尺寸。用于 <c>effectAnchor</c>／<c>headAnchor</c>：
/// 这两处在内容里是 <c>{x, y}</c>，与碰撞盒的四个字段不是同一个形状。
/// </summary>
public sealed class AnchorPoint
{
    [JsonPropertyName("x")] public float X { get; set; }

    [JsonPropertyName("y")] public float Y { get; set; }
}
