using System.Text.Json.Serialization;

namespace InotiaStory.Domain.Audio;

/// <summary>
/// 音频目录，对应 <c>public/content/audio.json</c> 与参照原型 <c>src/application/game-audio.ts</c>
/// 的 <c>AudioCatalog</c>。字段名与内容一一对应，一个都不省——预加载与播放全靠它索引。
/// </summary>
public sealed class AudioCatalog
{
    [JsonPropertyName("version")] public int Version { get; init; } = 3;

    /// <summary>BGM 名 → 相对 <c>public/</c> 的路径。</summary>
    [JsonPropertyName("music")] public Dictionary<string, string> Music { get; init; } = new();

    /// <summary>音效名 → 路径。BGM 与环境音也在这张表里（环境音按音效播放）。</summary>
    [JsonPropertyName("effects")] public Dictionary<string, string> Effects { get; init; } = new();

    /// <summary>菜单音乐。原版 <c>menuMusic</c>。</summary>
    [JsonPropertyName("menuMusic")] public string MenuMusic { get; init; } = string.Empty;

    /// <summary>地图 → 该图的 BGM 与环境音；<c>null</c> 表示「保留当前，不更换」。</summary>
    [JsonPropertyName("maps")] public Dictionary<string, AudioMapEntry> Maps { get; init; } = new();

    /// <summary>敌人 → 出手／死亡／受击音效；任一项为 <c>null</c> 表示这条没有该音效。</summary>
    [JsonPropertyName("enemies")] public Dictionary<string, AudioEnemyEntry> Enemies { get; init; } = new();

    [JsonPropertyName("combat")] public AudioCombatEntry Combat { get; init; } = new();

    /// <summary>技能 id → 音效名。</summary>
    [JsonPropertyName("skills")] public Dictionary<string, string> Skills { get; init; } = new();

    [JsonPropertyName("ui")] public AudioUiEntry Ui { get; init; } = new();

    /// <summary>内容里引用到、但音频表里找不到对应资源的名字。校验时用它报问题。</summary>
    [JsonPropertyName("unbound")] public string[] Unbound { get; init; } = [];
}

/// <summary>一张地图的循环音轨。两项都是 <c>null</c> 表示进这张图什么都不换。</summary>
public sealed class AudioMapEntry
{
    [JsonPropertyName("music")] public string? Music { get; init; }

    [JsonPropertyName("ambience")] public string? Ambience { get; init; }
}

/// <summary>一种敌人的三条音效。</summary>
public sealed class AudioEnemyEntry
{
    [JsonPropertyName("attack")] public string? Attack { get; init; }

    [JsonPropertyName("death")] public string? Death { get; init; }

    [JsonPropertyName("struck")] public string? Struck { get; init; }
}

/// <summary>战斗音效：按武器种类分组的命中反馈，加两条通用音效。</summary>
public sealed class AudioCombatEntry
{
    [JsonPropertyName("weapons")] public Dictionary<string, AudioWeaponEntry> Weapons { get; init; } = new();

    [JsonPropertyName("shieldBlock")] public string ShieldBlock { get; init; } = string.Empty;

    [JsonPropertyName("periodicDamage")] public string PeriodicDamage { get; init; } = string.Empty;
}

/// <summary>一种武器的命中反馈：普通命中有若干条按权重抽，暴击／落空／被格挡各一条。</summary>
public sealed class AudioWeaponEntry
{
    [JsonPropertyName("normal")] public AudioWeaponCue[] Normal { get; init; } = [];

    [JsonPropertyName("critical")] public string Critical { get; init; } = string.Empty;

    /// <summary>落空音效；<c>null</c> 表示这种武器没有落空声（徒手就是）。</summary>
    [JsonPropertyName("miss")] public string? Miss { get; init; }

    [JsonPropertyName("blocked")] public string Blocked { get; init; } = string.Empty;
}

/// <summary>普通命中的一条候选：音效名与抽取权重。</summary>
public sealed class AudioWeaponCue
{
    [JsonPropertyName("sound")] public string Sound { get; init; } = string.Empty;

    [JsonPropertyName("weight")] public int Weight { get; init; }
}

/// <summary>界面音效。键名与原版 <c>AudioCatalog['ui']</c> 的联合类型一致。</summary>
public sealed class AudioUiEntry
{
    [JsonPropertyName("open")] public string Open { get; init; } = string.Empty;

    [JsonPropertyName("move")] public string Move { get; init; } = string.Empty;

    [JsonPropertyName("select")] public string Select { get; init; } = string.Empty;

    [JsonPropertyName("questStart")] public string QuestStart { get; init; } = string.Empty;

    [JsonPropertyName("questComplete")] public string QuestComplete { get; init; } = string.Empty;

    [JsonPropertyName("heal")] public string Heal { get; init; } = string.Empty;

    [JsonPropertyName("loot")] public string Loot { get; init; } = string.Empty;

    [JsonPropertyName("itemMove")] public string ItemMove { get; init; } = string.Empty;

    [JsonPropertyName("chestOpen")] public string ChestOpen { get; init; } = string.Empty;

    [JsonPropertyName("enchant")] public string Enchant { get; init; } = string.Empty;

    [JsonPropertyName("craft")] public string Craft { get; init; } = string.Empty;

    /// <summary>按原版的键名取；不认识的键返回空串（原版也是 <c>undefined</c>，播放时静默跳过）。</summary>
    public string Of(string name) => name switch
    {
        "open" => Open,
        "move" => Move,
        "select" => Select,
        "questStart" => QuestStart,
        "questComplete" => QuestComplete,
        "heal" => Heal,
        "loot" => Loot,
        "itemMove" => ItemMove,
        "chestOpen" => ChestOpen,
        "enchant" => Enchant,
        "craft" => Craft,
        _ => string.Empty,
    };
}
