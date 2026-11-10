namespace InotiaStory.Domain.Content;

using System.Text.Json.Serialization;

/// <summary>
/// 已解释好的一段说明文字，对应参照原型 <c>src/domain/description-text.ts</c> 的
/// <c>DescriptionTextPart</c>。颜色是 <c>#rrggbb</c> 大写小写都认，换行保留在 <see cref="Text"/> 里。
///
/// 内容文件里到处都用这个形状：物品说明、装备的「职业加成」、技能说明片段。
/// 它只是「一段带色的字」，由界面层决定怎么断行、怎么上色。
/// </summary>
public sealed class DescriptionTextPart
{
    [JsonPropertyName("text")] public string Text { get; init; } = string.Empty;

    [JsonPropertyName("color")] public string? Color { get; init; }

    public static DescriptionTextPart Of(string text, string? color = null) => new() { Text = text, Color = color };

    /// <summary>拼回纯文本，对应原版 <c>plainDescription</c>。</summary>
    public static string Plain(IEnumerable<DescriptionTextPart> parts) =>
        string.Concat(parts.Select(part => part.Text));
}
