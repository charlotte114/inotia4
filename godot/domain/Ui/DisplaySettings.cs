using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 画面开关（原版 <c>src/application/display-settings.ts</c>）：帧率显示与暴击光效。
/// 属于本机偏好，不进存档，也不随存档回退。
///
/// 两项都是「只有显式写 false 才算关」——原版读档时用 <c>saved.fps !== false</c> 判定，
/// 缺字段或读取失败一律按开启。
/// </summary>
public sealed class DisplaySettings
{
    private readonly Func<string, string?> _read;
    private readonly Action<string, string> _write;

    private bool _fps = true;
    private bool _criticalDecorations = true;

    public DisplaySettings(Func<string, string?> read, Action<string, string> write)
    {
        _read = read;
        _write = write;
        Load();
    }

    /// <summary>存储键（原版 <c>inotia4.display.v1</c>，Godot 侧落 <c>user://</c> 文件）。</summary>
    public static string StorageKey => "display-settings.json";

    /// <summary>帧率显示，默认开启。</summary>
    public bool Fps => _fps;

    /// <summary>暴击光环与爆闪，默认开启；只控制装饰，不影响暴击冲击、数字、震屏或音效。</summary>
    public bool CriticalDecorations => _criticalDecorations;

    public void SetFps(bool enabled)
    {
        _fps = enabled;
        Save();
    }

    public void SetCriticalDecorations(bool enabled)
    {
        _criticalDecorations = enabled;
        Save();
    }

    private void Load()
    {
        try
        {
            var raw = _read(StorageKey);
            if (string.IsNullOrEmpty(raw)) return;
            var saved = JsonSerializer.Deserialize<Preferences>(raw, SaveGameStore.JsonOptions);
            if (saved is null) return;
            _fps = saved.Fps != false;
            _criticalDecorations = saved.CriticalDecorations != false;
        }
        catch
        {
            // 存储不可读时按默认值（两项都开）。
            _fps = true;
            _criticalDecorations = true;
        }
    }

    private void Save()
    {
        try
        {
            _write(StorageKey, JsonSerializer.Serialize(
                new Preferences { Fps = _fps, CriticalDecorations = _criticalDecorations },
                SaveGameStore.JsonOptions));
        }
        catch
        {
            // 写不进去（只读目录等）时本次会话内仍然生效。
        }
    }

    /// <summary>存储里的形状（原版 <c>DisplayPreferences</c>）。</summary>
    private sealed class Preferences
    {
        [JsonPropertyName("fps")] public bool? Fps { get; set; }

        [JsonPropertyName("criticalDecorations")] public bool? CriticalDecorations { get; set; }
    }
}
