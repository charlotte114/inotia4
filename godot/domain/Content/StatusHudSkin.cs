using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>状态 HUD 皮肤（原版 <c>status-hud.json</c> → <c>StatusHudSkin</c>）。</summary>
public sealed class StatusHudSkin
{
    [JsonPropertyName("assets")] public Dictionary<string, string> Assets { get; init; } = new();

    [JsonPropertyName("player")] public StatusPanelSkin Player { get; init; } = new();

    [JsonPropertyName("member")] public StatusMemberSkin Member { get; init; } = new();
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
public sealed class StatusRectSkin
{
    [JsonPropertyName("x")] public float X { get; init; }

    [JsonPropertyName("y")] public float Y { get; init; }

    [JsonPropertyName("width")] public float Width { get; init; }

    [JsonPropertyName("height")] public float Height { get; init; }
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
