using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using InotiaStory.Domain.Story;

namespace InotiaStory.Domain;

/// <summary>
/// 存档里的场景快照：这张图上都有谁、各自在哪、看不看得见。
/// 对应原版 <c>src/domain/scene-snapshot.ts</c> 的 <c>SceneSnapshot</c>。
///
/// 只存「换图后重投影不出来」的那部分：地图静态摆放本来就会重建，但剧情摆过的位置、
/// 显隐与朝向只有这一刻是真的，读档要照它铺回去。
///
/// 与原版的两处差异（都在 <see cref="SceneSnapshotRules"/> 里有注释）：
/// ① 不写 <c>visit</c>——名册在 <c>world.enemies</c>、宝箱掷骰在 <c>generatedEntities</c>；
/// ② 不写 <c>appearance</c>——外观由内容与 <c>session.storyWorld</c> 的外观覆盖重新解析。
/// </summary>
public sealed class SceneSnapshotSaved
{
    [JsonPropertyName("map")] public string Map { get; set; } = string.Empty;

    [JsonPropertyName("actors")] public List<SceneActorSaved> Actors { get; set; } = [];
}

/// <summary>
/// 场景里的一个人物（原版 <c>SceneActorState</c>）。主角的 <c>id</c> 固定是 <c>player</c>，
/// 地图人物是 <c>entity:&lt;摆放 id&gt;</c>，队员是 <c>member:&lt;成员 id&gt;</c>。
/// </summary>
public sealed class SceneActorSaved
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("actor")] public string Actor { get; set; } = string.Empty;

    [JsonPropertyName("characterId")] public string? CharacterId { get; set; }

    /// <summary>地图摆放 id；没有它的人物（主角、队员）在读档时按别处归位。</summary>
    [JsonPropertyName("worldEntityId")] public string? WorldEntityId { get; set; }

    /// <summary><c>registered</c>／<c>npc</c>／<c>story</c>／<c>static</c>。</summary>
    [JsonPropertyName("authority")] public string? Authority { get; set; }

    [JsonPropertyName("memberId")] public string? MemberId { get; set; }

    [JsonPropertyName("enemyKey")] public string? EnemyKey { get; set; }

    [JsonPropertyName("enemyId")] public string? EnemyId { get; set; }

    [JsonPropertyName("summonedBy")] public string? SummonedBy { get; set; }

    [JsonPropertyName("x")] public double X { get; set; }

    [JsonPropertyName("y")] public double Y { get; set; }

    [JsonPropertyName("facing")] public string Facing { get; set; } = "south";

    [JsonPropertyName("visible")] public bool Visible { get; set; }

    [JsonPropertyName("stageHidden")] public bool? StageHidden { get; set; }

    [JsonPropertyName("followsPlayer")] public bool? FollowsPlayer { get; set; }

    [JsonPropertyName("followVisibility")] public bool? FollowVisibility { get; set; }

    [JsonPropertyName("removed")] public bool? Removed { get; set; }

    [JsonPropertyName("flip")] public bool? Flip { get; set; }

    /// <summary>当前动作名，形如 <c>idle-south</c>；必须以朝向结尾。</summary>
    [JsonPropertyName("clip")] public string? Clip { get; set; }

    [JsonPropertyName("animationProgress")] public double? AnimationProgress { get; set; }

    [JsonPropertyName("animationPlaying")] public bool? AnimationPlaying { get; set; }

    [JsonPropertyName("unpositioned")] public bool? Unpositioned { get; set; }

    [JsonPropertyName("alpha")] public double? Alpha { get; set; }
}

/// <summary>存档里的剧情音轨（原版 <c>world.audio</c>）：读档后接着放同一首。</summary>
public sealed class StoryAudioSaved
{
    [JsonPropertyName("music")] public string? Music { get; set; }

    [JsonPropertyName("ambience")] public string? Ambience { get; set; }
}

/// <summary>
/// 场景快照的读档校验，逐条对照原版 <c>validateSceneSnapshot</c>：
/// 存档里的人物必须能重新建出节点与纹理，坏档在切换场景之前就被拒绝，
/// 而不是铺到一半下标越界、或者画出一个人物却找不到它的动作片段。
/// </summary>
public static class SceneSnapshotRules
{
    private static readonly string[] Facings = ["north", "south", "east", "west"];

    private static readonly string[] Authorities = ["registered", "npc", "story", "static"];

    private static Exception Fail(string detail) =>
        new InvalidOperationException($"剧情场景快照格式无效：{detail}");

    /// <summary>校验一份场景快照；<c>null</c> 表示这份存档没有场景（旧档），直接跳过。</summary>
    public static void Validate(JsonNode? node)
    {
        if (node is null) return;
        if (node is not JsonObject snapshot) throw Fail("缺少地图或对象列表");
        if (Text(snapshot["map"]) is not { Length: > 0 }) throw Fail("缺少地图或对象列表");
        if (snapshot["actors"] is not JsonArray actors) throw Fail("缺少地图或对象列表");

        // visit（原版剧情地图访问快照）Godot 版不写也不读：名册在 world.enemies，
        // 宝箱掷骰在 generatedEntities。真出现也不校验——它不影响这里铺回去的任何东西。
        var ids = new HashSet<string>();
        for (var index = 0; index < actors.Count; index++)
        {
            var at = $"actors[{index}]";
            if (actors[index] is not JsonObject actor) throw Fail($"{at}.不是对象");

            var id = Text(actor["id"]);
            if (id is not { Length: > 0 }) throw Fail($"{at}.id 必须是非空字符串");
            if (!ids.Add(id)) throw Fail($"{at}.id 重复：{id}");
            if (Text(actor["actor"]) is not { Length: > 0 }) throw Fail($"{at}.actor 必须是非空字符串");
            if (!Number(actor["x"], out _) || !Number(actor["y"], out _))
                throw Fail($"{at}.x/y 必须是有限数字");
            if (Text(actor["facing"]) is not { } facing || Array.IndexOf(Facings, facing) < 0)
                throw Fail($"{at}.facing 无效");
            if (actor["visible"] is not JsonValue visibleValue ||
                !visibleValue.TryGetValue<bool>(out _))
                throw Fail($"{at}.visible 必须是布尔值");

            foreach (var key in new[] { "characterId", "worldEntityId", "memberId", "enemyKey", "enemyId", "summonedBy" })
            {
                if (actor[key] is null) continue;
                if (Text(actor[key]) is not { Length: > 0 }) throw Fail($"{at}.{key} 必须是非空字符串");
            }

            if (actor["authority"] is not null &&
                (Text(actor["authority"]) is not { } authority || Array.IndexOf(Authorities, authority) < 0))
                throw Fail($"{at}.authority 无效");

            foreach (var key in new[] { "flip", "unpositioned", "removed", "animationPlaying", "stageHidden" })
            {
                if (actor[key] is null) continue;
                if (actor[key] is not JsonValue flag || !flag.TryGetValue<bool>(out _))
                    throw Fail($"{at}.{key} 必须是布尔值");
            }

            if (actor["alpha"] is not null &&
                (!Number(actor["alpha"], out var alpha) || alpha < 0 || alpha > 1))
                throw Fail($"{at}.alpha 必须在 0..1");

            if (actor["animationProgress"] is not null &&
                (!Number(actor["animationProgress"], out var progress) || progress < 0 || progress > 1))
                throw Fail($"{at}.animationProgress 必须在 0..1（当前 {actor["animationProgress"]?.ToJsonString()}）");

            if (actor["clip"] is not null)
            {
                var clip = Text(actor["clip"]);
                if (clip is not { Length: > 0 } ||
                    !(clip.EndsWith("-north", StringComparison.Ordinal) ||
                      clip.EndsWith("-south", StringComparison.Ordinal) ||
                      clip.EndsWith("-east", StringComparison.Ordinal) ||
                      clip.EndsWith("-west", StringComparison.Ordinal)))
                    throw Fail($"{at}.clip 必须以朝向结尾（当前 {actor["clip"]?.ToJsonString()}）");
            }

            // appearance：原版会把它整份写进存档；Godot 版一律不写（37 版之后舞台也不写外观），
            // 读档按 actor id 从内容加剧情外观覆盖重建，所以这里不校验它。
        }

        // 实例查重（原版 validateSceneSnapshot 末尾的 assertUniqueActorInstances）：
        // 同一个摆放／队员／敌人出现两个可见演员，读档会画出两份——坏档在这里拒，
        // 而不是铺完才发现画面上多一个人。
        var parsed = node.Deserialize<SceneSnapshotSaved>(SaveGameStore.JsonOptions)
            ?? throw Fail("剧情场景快照无法物化");
        ActorCensus.AssertUnique(parsed.Actors, "剧情场景快照");
    }

    /// <summary>取字符串；不是字符串返回 <c>null</c>。空串照样返回，交给调用方判长度。</summary>
    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>取有限数字；JSON 里整数与浮点都能读（<c>GetValue&lt;double&gt;</c> 对整数节点会抛）。</summary>
    private static bool Number(JsonNode? node, out double number)
    {
        number = double.NaN;
        if (node is not JsonValue value || value.GetValueKind() != System.Text.Json.JsonValueKind.Number)
            return false;
        if (!double.TryParse(node!.ToJsonString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return false;
        if (!double.IsFinite(parsed)) return false;
        number = parsed;
        return true;
    }
}
