using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using InotiaStory.Domain.Audio;

namespace InotiaStory.Application;

/// <summary>
/// 音频播放层。对应 <c>src/application/game-audio.ts</c> 的 <c>GameAudio</c>：
/// 音乐与环境音各占一条循环轨，音效按需解码、播放后即弃；两条开关各自管一条轨。
///
/// 与原版（Phaser SoundManager + 加载队列）的差别只在实现：
/// <list type="bullet">
/// <item>Godot 的 <c>AudioStreamMP3</c> 直接从磁盘读，没有「解码进缓存」这一步，
///   所以原版那套 <c>cache.audio</c>／<c>retainedMusic</c>／<c>failedUntil</c> 缓存策略在这里没有对象，
///   取而代之的是「每条音轨一个 <see cref="AudioStreamPlayer"/>」；</item>
/// <item>原版的「加载完成再补播」在这里退化成「解码失败就不播」——磁盘读取是同步的，
///   不存在等待窗口，补播队列因此没有必要；</item>
/// <item>原版用 <c>queueMicrotask</c> 把同一轮的多次请求合成一批；Godot 侧没有加载器，
///   这里直接同步解码，行为等价（同一个音效连点两次就是响两次，与原版一致）。</item>
/// </list>
/// 路径一律相对 <c>public/</c>，与贴图走同一个 <see cref="ContentRoot"/>。
/// </summary>
public sealed class GameAudio
{
    /// <summary>原版 <c>effect()</c> 的固定音量。</summary>
    private const float EffectVolume = .75f;

    /// <summary>原版 <c>applyLoop</c> 的音量：音乐 0.65、环境音 0.45。</summary>
    private const float MusicVolume = .65f;

    private const float AmbienceVolume = .45f;

    private readonly AudioCatalog _catalog;

    private readonly Node _host;

    private readonly Func<bool> _isSuspended;

    private readonly Dictionary<string, AudioStream?> _decoded = new();

    private readonly AudioStreamPlayer _music;

    private readonly AudioStreamPlayer _ambience;

    private readonly List<AudioStreamPlayer> _effects = [];

    private int _effectCursor;

    private string? _playingMusicKey;

    private string? _playingAmbienceKey;

    public GameAudio(Node host, AudioCatalog catalog, AudioSettings settings, Func<bool> isSuspended)
    {
        _host = host;
        _catalog = catalog;
        Settings = settings;
        _isSuspended = isSuspended;

        _music = new AudioStreamPlayer { Name = "Music", Bus = "Master" };
        _ambience = new AudioStreamPlayer { Name = "Ambience", Bus = "Master" };
        host.AddChild(_music);
        host.AddChild(_ambience);
    }

    public AudioCatalog Catalog => _catalog;

    public AudioSettings Settings { get; }

    /// <summary>当前 BGM 名；没有在放是 <c>null</c>。原版 <c>musicId</c>。</summary>
    public string? MusicId { get; private set; }

    /// <summary>当前环境音名；没有在放是 <c>null</c>。原版 <c>ambienceId</c>。</summary>
    public string? AmbienceId { get; private set; }

    // ── 偏好 ───────────────────────────────────────────────────────────────

    /// <summary>切换音乐／音效开关。原版改完立刻重算对应的那条循环轨。</summary>
    public void SetEnabled(string channel, bool enabled)
    {
        if (!Settings.SetEnabled(channel, enabled)) return;
        ApplyLoop(channel == "music" ? "music" : "ambience");
    }

    // ── 场景切换 ───────────────────────────────────────────────────────────

    /// <summary>进菜单：放菜单音乐、停环境音。对应 <c>enterMenu</c>。</summary>
    public void EnterMenu()
    {
        SetLoop("music", _catalog.MenuMusic);
        SetLoop("ambience", null);
    }

    /// <summary>进剧情：两条循环轨都停（剧情自己会按剧本点音乐）。对应 <c>enterStory</c>。</summary>
    public void EnterStory()
    {
        SetLoop("music", null);
        SetLoop("ambience", null);
    }

    /// <summary>
    /// 进地图。原版地图记录里两个字节都用 255 表示「不更换」，导出时变成 <c>null</c>，
    /// 所以 <c>null</c> 只能表示保留、不能表示停止——这里照做。
    /// </summary>
    public void EnterMap(string mapId)
    {
        if (!_catalog.Maps.TryGetValue(mapId, out var entry)) return;
        if (entry.Music is { Length: > 0 }) SetLoop("music", entry.Music);
        if (entry.Ambience is { Length: > 0 }) SetLoop("ambience", entry.Ambience);
    }

    // ── 剧情 ───────────────────────────────────────────────────────────────

    /// <summary>剧情现场的音乐与环境音，存档往返用。对应 <c>captureStoryAudio</c>。</summary>
    public (string? Music, string? Ambience) CaptureStoryAudio() => (MusicId, AmbienceId);

    /// <summary>恢复剧情现场的音轨。名字不存在时抛错（原版也是抛）。</summary>
    public void RestoreStoryAudio(string? music, string? ambience)
    {
        if (music is not null && !_catalog.Music.ContainsKey(music))
            throw new InvalidOperationException($"剧情音乐不存在：{music}");
        if (ambience is not null && !_catalog.Effects.ContainsKey(ambience))
            throw new InvalidOperationException($"剧情环境音不存在：{ambience}");

        SetLoop("music", music);
        SetLoop("ambience", ambience);
    }

    /// <summary>剧情点播音乐；<c>null</c> 表示停。对应 <c>setStoryMusic</c>。</summary>
    public void SetStoryMusic(string? sound)
    {
        if (sound is not null && !_catalog.Music.ContainsKey(sound))
            throw new InvalidOperationException($"剧情音乐不存在：{sound}");
        SetLoop("music", sound);
    }

    /// <summary>剧情收尾：两条循环轨归零并停掉全部音效。对应 <c>stopStoryAudio</c>。</summary>
    public void StopStoryAudio()
    {
        RestoreStoryAudio(null, null);
        foreach (var player in _effects) player.Stop();
    }

    // ── 音效 ───────────────────────────────────────────────────────────────

    /// <summary>
    /// 放一条音效。名字为空、不在目录里、或音效开关关着都静默跳过——
    /// 原版 <c>effect()</c> 第一行就是这个判断。
    /// </summary>
    public void Effect(string? name)
    {
        if (string.IsNullOrEmpty(name) || !Settings.Effects) return;
        if (!_catalog.Effects.TryGetValue(name, out var path) || string.IsNullOrEmpty(path)) return;
        if (_isSuspended()) return;

        var stream = Decode(path);
        if (stream is null) return;

        var player = NextEffectPlayer();
        player.Stream = stream;
        player.VolumeDb = Mathf.LinearToDb(EffectVolume);
        player.Play();
    }

    /// <summary>界面音效，按原版的键名。对应 <c>ui(name)</c>。</summary>
    public void Ui(string name)
    {
        // 自检用：记下最近一次界面音效的名字与累计次数（正常玩法不读它们）。
        LastUi = name;
        UiCount += 1;
        Effect(_catalog.Ui.Of(name));
    }

    /// <summary>最近一次界面音效名，空串表示还没播过。<c>--soundcheck</c> 靠它核对「点了有没有声」。</summary>
    public string LastUi { get; private set; } = string.Empty;

    /// <summary>界面音效累计触发次数（自检用）。</summary>
    public int UiCount { get; private set; }

    /// <summary>玩家命中反馈。选音规则在 <see cref="AudioCueRules.PlayerHit"/>。</summary>
    public void PlayerHit(string weaponKind, string hitKind, string? targetEnemy) =>
        Effect(AudioCueRules.PlayerHit(_catalog, weaponKind, hitKind, targetEnemy, Random.Shared.NextDouble));

    /// <summary>盾挡成功。</summary>
    public void ShieldBlock() => Effect(_catalog.Combat.ShieldBlock);

    /// <summary>持续伤害跳一次。</summary>
    public void PeriodicDamage() => Effect(_catalog.Combat.PeriodicDamage);

    /// <summary>升级。音效名不在目录索引里，只能按资源名直接取。</summary>
    public void PlayerLevelUp() => Effect(AudioCueRules.LevelUpEffect);

    public void PlayerSkill(string id) => Effect(_catalog.Skills.GetValueOrDefault(id));

    public void MonsterAttack(string id) =>
        Effect(_catalog.Enemies.TryGetValue(id, out var entry) ? entry.Attack : null);

    public void MonsterDeath(string id) =>
        Effect(_catalog.Enemies.TryGetValue(id, out var entry) ? entry.Death : null);

    // ── 预加载 ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 进战斗前把要用的音效解码好。原版是分批异步加载；这里同步解码并记进
    /// <see cref="_decoded"/>，第一次播放时不再有磁盘 IO。
    /// </summary>
    public void PrepareCombat(IEnumerable<string?> skillIds, IEnumerable<string?> actionSounds)
    {
        foreach (var name in AudioCueRules.PrepareCombatNames(_catalog, skillIds, actionSounds))
            if (!string.IsNullOrEmpty(name) && _catalog.Effects.TryGetValue(name, out var path)) Decode(path);
    }

    /// <summary>界面音效的预加载。对应 <c>prepareUi</c>。</summary>
    public void PrepareUi()
    {
        foreach (var name in AudioCueRules.PrepareUiNames(_catalog))
            if (!string.IsNullOrEmpty(name) && _catalog.Effects.TryGetValue(name, out var path)) Decode(path);
    }

    /// <summary>剧情 <c>sound</c> 动作引用的音效。对应 <c>prepareStoryEffects</c>。</summary>
    public void PrepareStoryEffects(IEnumerable<string?> names)
    {
        foreach (var name in names)
            if (!string.IsNullOrEmpty(name) && _catalog.Effects.TryGetValue(name, out var path)) Decode(path);
    }

    // ── 循环轨 ─────────────────────────────────────────────────────────────

    /// <summary>换一条循环轨。同一个 id 重复设置是空操作（原版 <c>setLoop</c> 首行）。</summary>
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

    /// <summary>
    /// 按当前 id 与开关重放这条轨。原版先停旧的、再按开关决定要不要装新的；
    /// 开关关着时只停不装（音轨位置留在原地，重新打开会从头放，与原版一致）。
    /// </summary>
    private void ApplyLoop(string channel)
    {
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
        if (_isSuspended()) player.StreamPaused = true;

        if (music) _playingMusicKey = id;
        else _playingAmbienceKey = id;
    }

    /// <summary>
    /// 解码一个音频文件。<c>.mp3</c> 走 <see cref="AudioStreamMP3"/>，其余按 WAV 处理。
    /// 解码结果按路径缓存——原版也有同样的缓存（Phaser 的 audio cache）。
    /// </summary>
    private AudioStream? Decode(string path, bool loop = false)
    {
        // 环境音也可能作为一次性音效播放，两种播放方式不能共用可变的循环标记。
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

    /// <summary>
    /// 轮转取一个音效播放器。原版每次 <c>sound.play(key)</c> 都是一个新实例（可叠加），
    /// 这里用固定的一小池轮流复用：池子够大时行为一样（同时叠放互不打断），
    /// 也避免每次开枪都 new 一个节点。
    /// </summary>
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

    /// <summary>同时可叠放的音效条数。原版没有上限，这里取一个够用的固定值。</summary>
    private const int EffectVoices = 12;

    /// <summary>
    /// 退出前主动收尾。顺序按「让引擎退出清理时看不到任何音频对象」来排：
    /// 停播 → 摘掉播放器节点并释放 → 释放解码缓存里的流。
    ///
    /// <c>AudioStreamMP3</c> 的 playback 对象由音频线程持有，引擎在退出清理时会与它
    /// 抢同一个对象表；偶发的「ObjectDB instances leaked」就是这一下抢出来的。
    /// 所以这里在停播之后把播放器节点与流都立刻释放，尽可能把窗口压到最小。
    /// 这一步必须在 <c>GetTree().Quit()</c> 之前发生。
    /// </summary>
    public void Shutdown()
    {
        if (_shutdown) return;
        _shutdown = true;

        var players = new List<AudioStreamPlayer>(_effects);
        players.Add(_music);
        players.Add(_ambience);

        // 1) 停播。
        foreach (var player in players)
            if (GodotObject.IsInstanceValid(player)) player.Stop();

        // 2) 摘掉播放器节点并释放，它们不再持有流。
        foreach (var player in players)
        {
            if (!GodotObject.IsInstanceValid(player)) continue;
            player.Stream = null;
            player.GetParent()?.RemoveChild(player);
            player.Free();
        }

        // 3) 释放解码缓存里的流。
        foreach (var stream in _decoded.Values)
            if (stream is not null && GodotObject.IsInstanceValid(stream)) stream.Dispose();

        _effects.Clear();
        _decoded.Clear();
        MusicId = null;
        AmbienceId = null;
        _playingMusicKey = null;
        _playingAmbienceKey = null;
    }

    private bool _shutdown;

    /// <summary>当前正在放的循环轨名，调试打印用。</summary>
    public string Describe() =>
        $"音乐 {(_playingMusicKey ?? "（无）")}／环境音 {(_playingAmbienceKey ?? "（无）")}" +
        $"，开关 音乐 {(Settings.Music ? "开" : "关")} 音效 {(Settings.Effects ? "开" : "关")}";
}
