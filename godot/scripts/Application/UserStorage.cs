using Godot;

namespace Inotia4.Application;

/// <summary>
/// <c>user://</c> 下的文本读写：各种本机偏好都落成一个文件（键即文件名），
/// 不进存档，换存档也不会互相覆盖。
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
