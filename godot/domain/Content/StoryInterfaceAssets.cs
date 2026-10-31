using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Content;

/// <summary>
/// 剧情界面图，对应 <c>public/content/story-interface.json</c> 的 <c>assets</c> 一栏。
/// 这里只取图片表：金币／银币／铜币图标、对话框边、小地图那些。文件只有 2.5KB，整包照读。
/// </summary>
public sealed class StoryInterfaceAssets
{
    [JsonPropertyName("assets")] public Dictionary<string, string> Assets { get; init; } = new();
}
