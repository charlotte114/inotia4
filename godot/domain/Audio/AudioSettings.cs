using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Audio;

/// <summary>
/// 音频偏好：音乐与音效两个开关。对应 <c>src/application/game-audio.ts</c> 的
/// <c>AudioPreferences</c> 与 <c>preferences()</c>／<c>setEnabled()</c>。
///
/// 与原版同口径：只有显式写 <c>false</c> 才算关，缺字段或读取失败一律按开启；
/// 属于本机偏好，不进存档（原版存 <c>localStorage['inotia4.audio.v1']</c>，
/// Godot 侧与画面设置一样落 <c>user://</c> 的一个文件）。
/// </summary>
public sealed class AudioSettings
{
    private readonly Func<string, string?> _read;
    private readonly Action<string, string> _write;

    private bool _music = true;
    private bool _effects = true;

    public AudioSettings(Func<string, string?> read, Action<string, string> write)
    {
        _read = read;
        _write = write;
        Load();
    }

    /// <summary>存储键（原版 <c>inotia4.audio.v1</c>；Godot 侧落 <c>user://</c> 文件）。</summary>
    public static string StorageKey => "audio-settings.json";

    public bool Music => _music;

    public bool Effects => _effects;

    /// <summary>按通道读；原版 <c>settings[channel]</c>。</summary>
    public bool Enabled(string channel) => channel switch
    {
        "music" => _music,
        "effects" => _effects,
        _ => throw new ArgumentException($"未知的音频通道：{channel}"),
    };

    /// <summary>
    /// 写开关。与原版一样「值没变就直接返回」，不重复落盘、也不重播循环音。
    /// 返回是否真的改了。
    /// </summary>
    public bool SetEnabled(string channel, bool enabled)
    {
        if (channel is not ("music" or "effects")) throw new ArgumentException($"未知的音频通道：{channel}");
        if (Enabled(channel) == enabled) return false;

        if (channel == "music") _music = enabled;
        else _effects = enabled;
        Save();
        return true;
    }

    private void Load()
    {
        try
        {
            var raw = _read(StorageKey);
            if (string.IsNullOrEmpty(raw)) return;
            var saved = JsonSerializer.Deserialize<Preferences>(raw, SaveGameStore.JsonOptions);
            if (saved is null) return;
            _music = saved.Music != false;
            _effects = saved.Effects != false;
        }
        catch
        {
            // 存储不可读时按默认值（两项都开）。
            _music = true;
            _effects = true;
        }
    }

    private void Save()
    {
        try
        {
            _write(StorageKey, JsonSerializer.Serialize(
                new Preferences { Music = _music, Effects = _effects }, SaveGameStore.JsonOptions));
        }
        catch
        {
            // 写不进去（只读目录等）时本次会话内仍然生效。
        }
    }

    /// <summary>存储里的形状（原版 <c>AudioPreferences</c>）。</summary>
    private sealed class Preferences
    {
        [JsonPropertyName("music")] public bool? Music { get; set; }

        [JsonPropertyName("effects")] public bool? Effects { get; set; }
    }
}
