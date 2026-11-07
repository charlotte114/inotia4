using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>状态 HUD 皮肤（原版 <c>status-hud.json</c> → <c>StatusHudSkin</c>）。</summary>
public sealed class StatusHudSkin
{
    [JsonPropertyName("assets")] public Dictionary<string, string> Assets { get; init; } = new();

    [JsonPropertyName("player")] public StatusPanelSkin Player { get; init; } = new();

    [JsonPropertyName("member")] public StatusMemberSkin Member { get; init; } = new();

    /// <summary>顶部正中那块目标窗：怪物名 + 一条血槽。</summary>
    [JsonPropertyName("target")] public StatusTargetSkin Target { get; init; } = new();

    /// <summary>人物头顶的双条（原版 <c>OverheadStatus</c> 用的那一小段皮肤）。</summary>
    [JsonPropertyName("overhead")] public StatusOverheadSkin Overhead { get; init; } = new();

    /// <summary>面板左下角那一排状态图标（原版 <c>buffIcons</c>）：边长、间距与 id→贴图表。</summary>
    [JsonPropertyName("buffIcons")] public StatusBuffIconSkin BuffIcons { get; init; } = new();

    /// <summary>目标名按「等级差」取色，从大到小第一条命中的生效。</summary>
    [JsonPropertyName("levelColors")] public StatusLevelColorSkin[] LevelColors { get; init; } = [];

    /// <summary>低等级名色（原版字段；实际取色回退到白色，见 <c>StatusTargetRules.NameColor</c>）。</summary>
    [JsonPropertyName("lowestLevelColor")] public string LowestLevelColor { get; init; } = "#ffffff";
}

/// <summary>状态图标：边长、横向间距与 id→贴图表（只有表里有图的增益才画）。</summary>
public sealed class StatusBuffIconSkin
{
    [JsonPropertyName("size")] public float Size { get; init; }

    [JsonPropertyName("step")] public float Step { get; init; }

    [JsonPropertyName("catalog")] public Dictionary<string, string> Catalog { get; init; } = new();
}

/// <summary>目标窗：整块宽高、名字矩形与血槽。</summary>
public sealed class StatusTargetSkin
{
    [JsonPropertyName("width")] public float Width { get; init; }

    [JsonPropertyName("height")] public float Height { get; init; }

    [JsonPropertyName("name")] public StatusRectSkin Name { get; init; } = new();

    [JsonPropertyName("gauge")] public StatusGaugeSkin Gauge { get; init; } = new();
}

/// <summary>目标名配色：等级差达到 <see cref="MinDifference"/> 就用这条颜色。</summary>
public sealed class StatusLevelColorSkin
{
    [JsonPropertyName("minDifference")] public int MinDifference { get; init; }

    [JsonPropertyName("color")] public string Color { get; init; } = "#ffffff";
}

/// <summary>一块面板（大面板与队友面板同构）：框、头像位、等级位与三条槽。</summary>
public class StatusPanelSkin
{
    [JsonPropertyName("width")] public float Width { get; init; }

    [JsonPropertyName("height")] public float Height { get; init; }

    /// <summary>图幅四周的透明留白（右缘对齐以可见边框为准，原版 layout() 的 inset）。</summary>
    [JsonPropertyName("inset")] public StatusInsetSkin Inset { get; init; } = new();

    [JsonPropertyName("portrait")] public StatusRectSkin Portrait { get; init; } = new();

    [JsonPropertyName("level")] public StatusRectSkin Level { get; init; } = new();

    [JsonPropertyName("gauges")] public Dictionary<string, StatusGaugeSkin> Gauges { get; init; } = new();
}

/// <summary>面板四周的透明留白。</summary>
public sealed class StatusInsetSkin
{
    [JsonPropertyName("left")] public float Left { get; init; }

    [JsonPropertyName("top")] public float Top { get; init; }

    [JsonPropertyName("right")] public float Right { get; init; }

    [JsonPropertyName("bottom")] public float Bottom { get; init; }
}

/// <summary>队友面板：在大面板下方一排，<c>slots</c> 是各面板的 x 坐标。</summary>
public sealed class StatusMemberSkin : StatusPanelSkin
{
    [JsonPropertyName("slots")] public float[] Slots { get; init; } = [];
}

/// <summary>皮肤里的一块矩形定位。</summary>
public class StatusRectSkin
{
    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }

    [JsonPropertyName("width")] public float Width { get; init; }

    [JsonPropertyName("height")] public float Height { get; init; }
}

/// <summary>
/// 头顶双条（原版 <c>OverheadStatus</c>）：<c>frame</c> 是底框、<c>leader</c> 是队长标记，
/// <c>health</c>/<c>mana</c> 是两条纯色进度条。坐标都相对人物头顶锚点，
/// 所以整块可以直接挂成角色节点的子节点，跟着人物走、跟着镜头缩放。
/// </summary>
public sealed class StatusOverheadSkin
{
    [JsonPropertyName("frame")] public StatusRectSkin Frame { get; init; } = new();

    [JsonPropertyName("leader")] public StatusRectSkin Leader { get; init; } = new();

    [JsonPropertyName("health")] public StatusBarSkin Health { get; init; } = new();

    [JsonPropertyName("mana")] public StatusBarSkin Mana { get; init; } = new();
}

/// <summary>头顶条里的一条纯色进度条：矩形 + 颜色。</summary>
public sealed class StatusBarSkin : StatusRectSkin
{
    [JsonPropertyName("color")] public string Color { get; init; } = "#ffffff";
}

/// <summary>一条槽（血/蓝/经验）：三段贴图拼出来的进度条。</summary>
public sealed class StatusGaugeSkin
{
    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }

    [JsonPropertyName("fillOffset")] public float FillOffset { get; init; }

    [JsonPropertyName("fillWidth")] public float FillWidth { get; init; }

    [JsonPropertyName("startWidth")] public float StartWidth { get; init; }

    [JsonPropertyName("endWidth")] public float EndWidth { get; init; }

    [JsonPropertyName("height")] public float Height { get; init; }
}
