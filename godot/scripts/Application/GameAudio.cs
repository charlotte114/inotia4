using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Inotia4.Domain.Audio;

namespace Inotia4.Application;

/// <summary>
/// 音频播放层：音乐与环境音各占一条循环轨，音效由最多 12 路播放器轮流复用；
/// 音乐开关只控制背景音乐，音效开关同时控制音效与环境音。
///
/// 解码与播放上的几处取舍：
/// <list type="bullet">
/// <item>音频流是同步从磁盘加载解码的，结果按「循环/非循环 + 路径」缓存在 <c>_decoded</c> 里复用；
///   文件缺失或解码失败会打印警告并缓存空结果；</item>
/// <item>没有「加载完成再补播」这一步：磁盘读取是同步的，解码失败就不播，
///   不存在等待窗口，补播队列、失败冷却重试和切换上下文的作废编号都没有必要；</item>
/// <item>同一轮的多次请求直接各自同步解码，不合并成一批（同一个音效连点两次就是响两次）。</item>
/// </list>
/// 路径一律相对 <c>public/</c>，与贴图走同一个 <see cref="ContentRoot"/>。
/// </summary>
public sealed class GameAudio
{
    private const float EffectVolume = .75f;

    private const float MusicVolume = .65f;

    private const float AmbienceVolume = .45f;

    private readonly AudioCatalog _catalog;

    private readonly Node _host;

    private bool _suspended;

    private readonly Dictionary<string, AudioStream?> _decoded = new();

    private readonly AudioStreamPlayer _music;

    private readonly AudioStreamPlayer _ambience;

    private readonly List<AudioStreamPlayer> _effects = [];

    private int _effectCursor;

    private string? _playingMusicKey;

    private string? _playingAmbienceKey;

    public GameAudio(Node host, AudioCatalog catalog, AudioSettings settings, bool suspended = false)
    {
        _host = host;
        _catalog = catalog;
        Settings = settings;
        _suspended = suspended;

        _music = new AudioStreamPlayer { Name = "Music", Bus = "Master" };
        _ambience = new AudioStreamPlayer { Name = "Ambience", Bus = "Master" };
        host.AddChild(_music);
        host.AddChild(_ambience);
    }

    public AudioCatalog Catalog => _catalog;

    public AudioSettings Settings { get; }

    public string? MusicId { get; private set; }

    public string? AmbienceId { get; private set; }

    public void SetEnabled(string channel, bool enabled)
    {
        if (!Settings.SetEnabled(channel, enabled)) return;
        ApplyLoop(channel == "music" ? "music" : "ambience");
    }

    /// <summary>暂停循环轨，丢弃已经打响的短音效，恢复时从原位置续播。</summary>
    public void SetSuspended(bool suspended)
    {
        if (_shutdown) return;
        _suspended = suspended;
        _music.StreamPaused = suspended;
        _ambience.StreamPaused = suspended;
        if (suspended)
            foreach (var player in _effects) player.Stop();
    }

    public void EnterMenu()
    {
        SetLoop("music", _catalog.MenuMusic);
        SetLoop("ambience", null);
    }

    public void EnterStory()
    {
        SetLoop("music", null);
        SetLoop("ambience", null);
    }

    /// <summary>
    /// 进地图。地图记录里的音乐与环境音各自可以缺省，缺省表示「这一项不更换」，
    /// 所以 <c>null</c> 只能表示保留、不能表示停止。
    /// </summary>
    public void EnterMap(string mapId)
    {
        if (!_catalog.Maps.TryGetValue(mapId, out var entry)) return;
        if (entry.Music is { Length: > 0 }) SetLoop("music", entry.Music);
        if (entry.Ambience is { Length: > 0 }) SetLoop("ambience", entry.Ambience);
    }

    public (string? Music, string? Ambience) CaptureStoryAudio() => (MusicId, AmbienceId);

    public void RestoreStoryAudio(string? music, string? ambience)
    {
        if (music is not null && !_catalog.Music.ContainsKey(music))
            throw new InvalidOperationException($"剧情音乐不存在：{music}");
        if (ambience is not null && !_catalog.Effects.ContainsKey(ambience))
            throw new InvalidOperationException($"剧情环境音不存在：{ambience}");

        SetLoop("music", music);
        SetLoop("ambience", ambience);
    }

    public void SetStoryMusic(string? sound)
    {
        if (sound is not null && !_catalog.Music.ContainsKey(sound))
            throw new InvalidOperationException($"剧情音乐不存在：{sound}");
        SetLoop("music", sound);
    }

    public void StopStoryAudio()
    {
        RestoreStoryAudio(null, null);
        foreach (var player in _effects) player.Stop();
    }

    public void Effect(string? name)
    {
        if (_shutdown || string.IsNullOrEmpty(name) || !Settings.Effects) return;
        if (!_catalog.Effects.TryGetValue(name, out var path) || string.IsNullOrEmpty(path)) return;
        if (_suspended) return;

        var stream = Decode(path);
        if (stream is null) return;

        var player = NextEffectPlayer();
        player.Stream = stream;
        player.VolumeDb = Mathf.LinearToDb(EffectVolume);
        player.Play();
    }

    public void Ui(string name)
    {
        LastUi = name;
        UiCount += 1;
        Effect(_catalog.Ui.Of(name));
    }

    public string LastUi { get; private set; } = string.Empty;

    public int UiCount { get; private set; }

    public void PlayerHit(string weaponKind, string hitKind, string? targetEnemy) =>
        Effect(AudioCueRules.PlayerHit(_catalog, weaponKind, hitKind, targetEnemy, Random.Shared.NextDouble));

    public void ShieldBlock() => Effect(_catalog.Combat.ShieldBlock);

    public void PeriodicDamage() => Effect(_catalog.Combat.PeriodicDamage);

    public void PlayerLevelUp() => Effect(AudioCueRules.LevelUpEffect);

    public void PlayerSkill(string id) => Effect(_catalog.Skills.GetValueOrDefault(id));

    public void MonsterAttack(string id) =>
        Effect(_catalog.Enemies.TryGetValue(id, out var entry) ? entry.Attack : null);

    public void MonsterDeath(string id) =>
        Effect(_catalog.Enemies.TryGetValue(id, out var entry) ? entry.Death : null);

    public void PrepareCombat(IEnumerable<string?> skillIds, IEnumerable<string?> actionSounds)
    {
        foreach (var name in AudioCueRules.PrepareCombatNames(_catalog, skillIds, actionSounds))
            if (!string.IsNullOrEmpty(name) && _catalog.Effects.TryGetValue(name, out var path)) Decode(path);
    }

    public void PrepareUi()
    {
        foreach (var name in AudioCueRules.PrepareUiNames(_catalog))
            if (!string.IsNullOrEmpty(name) && _catalog.Effects.TryGetValue(name, out var path)) Decode(path);
    }

    public void PrepareStoryEffects(IEnumerable<string?> names)
    {
        foreach (var name in names)
            if (!string.IsNullOrEmpty(name) && _catalog.Effects.TryGetValue(name, out var path)) Decode(path);
    }

    private void SetLoop(string channel, string? id)
    {
        if (channel == "music")
        {
            if (MusicId == id) return;
            MusicId = id;
        }
        else
        {
            if (AmbienceId == id) return;
            AmbienceId = id;
        }

        ApplyLoop(channel);
    }

    private void ApplyLoop(string channel)
    {
        if (_shutdown) return;
        var music = channel == "music";
        var player = music ? _music : _ambience;
        var id = music ? MusicId : AmbienceId;
        var enabled = music ? Settings.Music : Settings.Effects;

        player.Stop();
        player.Stream = null;
        if (music) _playingMusicKey = null;
        else _playingAmbienceKey = null;

        if (!enabled || id is null) return;
        var path = music ? _catalog.Music.GetValueOrDefault(id) : _catalog.Effects.GetValueOrDefault(id);
        if (string.IsNullOrEmpty(path)) return;

        var stream = Decode(path, loop: true);
        if (stream is null) return;

        player.Stream = stream;
        player.VolumeDb = Mathf.LinearToDb(music ? MusicVolume : AmbienceVolume);
        player.Play();
        if (_suspended) player.StreamPaused = true;

        if (music) _playingMusicKey = id;
        else _playingAmbienceKey = id;
    }

    private AudioStream? Decode(string path, bool loop = false)
    {
        // 环境音也可能作为一次性音效播放，两种播放方式不能共用可变的循环标记。
        if (_shutdown) return null;
        var cacheKey = loop ? $"loop:{path}" : path;
        if (_decoded.TryGetValue(cacheKey, out var cached)) return cached;

        AudioStream? stream = null;
        try
        {
            var full = ContentRoot.Resolve(path);
            if (!File.Exists(full))
            {
                GD.PushWarning($"[audio] 找不到音频文件：{path}");
            }
            else
            {
                stream = Path.GetExtension(full).ToLowerInvariant() switch
                {
                    ".mp3" => AudioStreamMP3.LoadFromFile(full),
                    _ => AudioStreamWav.LoadFromFile(full),
                };
                if (loop && stream is AudioStreamMP3 mp3) mp3.Loop = true;
                if (loop && stream is AudioStreamWav wav)
                {
                    wav.LoopBegin = 0;
                    wav.LoopEnd = (int)Math.Round(wav.GetLength() * wav.MixRate);
                    wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                }
            }
        }
        catch (Exception error)
        {
            GD.PushWarning($"[audio] 音频解码失败：{path} — {error.Message}");
            stream = null;
        }

        _decoded[cacheKey] = stream;
        return stream;
    }

    private AudioStreamPlayer NextEffectPlayer()
    {
        if (_effects.Count < EffectVoices)
        {
            var created = new AudioStreamPlayer { Name = $"Effect{_effects.Count}" };
            _host.AddChild(created);
            _effects.Add(created);
            return created;
        }

        var player = _effects[_effectCursor];
        _effectCursor = (_effectCursor + 1) % _effects.Count;
        return player;
    }

    private const int EffectVoices = 12;

    /// <summary>停止播放并解除播放器对音频流的引用。播放器节点随宿主一起释放。</summary>
    public void Shutdown(List<AudioStream>? pendingStreams = null)
    {
        if (_shutdown) return;
        _shutdown = true;

        static void Stop(AudioStreamPlayer player)
        {
            if (!GodotObject.IsInstanceValid(player)) return;
            player.Stop();
            player.Stream = null;
        }

        Stop(_music);
        Stop(_ambience);
        foreach (var player in _effects) Stop(player);

        foreach (var stream in _decoded.Values)
        {
            if (stream is null || !GodotObject.IsInstanceValid(stream)) continue;
            if (pendingStreams is null) stream.Dispose();
            else pendingStreams.Add(stream);
        }

        _effects.Clear();
        _decoded.Clear();
        MusicId = null;
        AmbienceId = null;
        _playingMusicKey = null;
        _playingAmbienceKey = null;
    }

    private bool _shutdown;

    public string Describe() =>
        $"音乐 {(_playingMusicKey ?? "（无）")}／环境音 {(_playingAmbienceKey ?? "（无）")}" +
        $"，开关 音乐 {(Settings.Music ? "开" : "关")} 音效 {(Settings.Effects ? "开" : "关")}";
}
