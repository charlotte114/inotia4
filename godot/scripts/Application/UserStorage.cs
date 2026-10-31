using Godot;

namespace InotiaStory.Application;

/// <summary>
/// <c>user://</c> 下的文本读写。原版这些偏好都放 <c>localStorage</c>，
/// Godot 侧统一落成 <c>user://</c> 的一个文件（键即文件名）。
/// </summary>
public static class UserStorage
{
    public static string? Read(string key)
    {
        using var file = FileAccess.Open($"user://{key}", FileAccess.ModeFlags.Read);
        return file is null ? null : file.GetAsText();
    }

    public static void Write(string key, string content)
    {
        using var file = FileAccess.Open($"user://{key}", FileAccess.ModeFlags.Write);
        file?.StoreString(content);
    }
}
