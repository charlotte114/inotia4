using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 剧情界面图，对应 <c>public/content/story-interface.json</c>。
/// 这里取两张表：<c>assets</c> 是各类界面图（金币／银币／铜币图标、对话框边、关闭钮……），
/// <c>portraits</c> 是对白用的立绘（键与人物定义里的 <c>portrait</c> 同名）。
/// 文件只有几 KB，整包照读。
/// </summary>
public sealed class StoryInterfaceAssets
{
    [JsonPropertyName("assets")] public Dictionary<string, string> Assets { get; init; } = new();

    /// <summary>
    /// 立绘键 → 图片路径。原版 <c>storyInterface.portraits</c>：
    /// 对白行给出 <c>portrait</c> 就用它，否则用人物定义里的 <c>portrait</c> 当键来这里查。
    /// 查不到就整句不画立绘（原版也是 <c>key ? portraits[key] : undefined</c>）。
    /// </summary>
    [JsonPropertyName("portraits")] public Dictionary<string, string> Portraits { get; init; } = new();
}
