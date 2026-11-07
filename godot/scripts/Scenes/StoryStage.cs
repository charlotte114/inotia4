using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Combat;
using InotiaStory.Rendering;
using InotiaStory.Domain.Story;
using InotiaStory.Domain.World;

namespace InotiaStory.Scenes;

/// <summary>
/// 独立演出舞台，对应原版 <c>StoryStageScene</c>。
///
/// 原版的铁律是**舞台与正式世界分离**：
/// <list type="bullet">
/// <item>舞台有自己的地图（<c>showStage</c> 现画），切图只切舞台，正式世界的地图、
/// 会话状态、玩家位置纹丝不动；</item>
/// <item>舞台画出来后用不透明画面盖住正式世界（原版 <c>setWorldCovered(true)</c>），
/// 世界只停更新不重建；</item>
/// <item>舞台里的玩家是独立的演出演员，走位、对白都只动他——
/// 演出结束时由世界把最终位置用 <c>travel</c> 提交（原版 story-commit）。</item>
/// </list>
/// 之前把 stage 直接 <c>LoadMap</c> 进正式世界，出口、触发器、会话全被剧情搅乱——
/// 这就是「卓拉德隐身」「伯爵卡墙」「对话框冻死」三个 bug 的共同根源。
/// </summary>
public partial class StoryStage : Node2D
{
    private ContentLoader _loader = null!;
    private TextureCache _textures = null!;
    private ActorDefinition _hero = null!;

    /// <summary>舞台地图的根节点。ZIndex 高于正式世界，加上世界被隐藏，形成「盖住」。</summary>
    private Node2D? _mapRoot;

    /// <summary>Y 排序层：演员和景物互相遮挡。</summary>
    private Node2D? _actorRoot;

    private MapDefinition? _stageMap;
    private CollisionGrid? _grid;
    private TextureLease? _mapLease;

    private readonly Dictionary<string, ActorNode> _actors = [];
    private readonly HashSet<string> _missing = [];

    /// <summary>演员的 characterId（world 命令按它撤人）。</summary>
    private readonly Dictionary<ActorNode, string> _characterIds = [];

    /// <summary>world:place 的登记表：entity id → 最后一次摆放。换幕时按当前舞台图重放。</summary>
    private readonly Dictionary<string, WorldPlace> _placed = [];

    /// <summary>舞台当前演出的地图；<c>null</c> 表示舞台没开。</summary>
    public string? StageMapId { get; private set; }

    /// <summary>舞台地图定义（相机边界用）。</summary>
    public MapDefinition? StageMap => _stageMap;

    /// <summary>舞台玩家的最终位置——演出结束时由世界提交（travel 语义）。</summary>
    public (Vec2 Position, string Facing) PlayerExit { get; private set; }

    /// <summary>
    /// 舞台命令的 <c>retainPlayerPosition</c>：这一幕从主角真实站位起步。
    /// 只影响收尾要不要写 travel（原版 story-commit），不改变舞台内部的走位。
    /// </summary>
    public bool RetainPlayerPosition { get; set; }

    /// <summary>舞台点名的演员（原版 <c>stage.cast</c>），收尾撤同图地图副本要用。</summary>
    private readonly List<StoryCommitCastMember> _cast = [];

    /// <summary>解析 stage 命令里的 <c>cast</c>；没有该字段时清空，避免上一幕的名单残留。</summary>
    public void SetCast(JsonElement item)
    {
        _cast.Clear();
        _castMembers.Clear();
        if (!item.TryGetProperty("cast", out var cast) || cast.ValueKind != JsonValueKind.Array) return;

        foreach (var member in cast.EnumerateArray())
        {
            if (member.ValueKind != JsonValueKind.Object) continue;
            var memberId = StoryType.Text(member, "memberId");
            var characterId = StoryType.Text(member, "characterId");
            _cast.Add(new StoryCommitCastMember(
                memberId.Length == 0 ? null : memberId,
                characterId.Length == 0 ? null : characterId));

            // 点名了队员的演员：上台时画这名队员自己的换装外观（原版 showStage 的换装段）。
            var alias = StoryType.Text(member, "id");
            if (alias.Length > 0 && memberId.Length > 0) _castMembers[alias] = memberId;
        }
    }

    /// <summary>cast 里点名了队员的演员：别名 → 队员 id。</summary>
    private readonly Dictionary<string, string> _castMembers = [];

    /// <summary>
    /// 剧情别名 → 舞台演员实例键（原版 <c>bindings</c>）。
    /// <c>world-object</c> 每次 place 都是一个新实例（键是 <c>entity:&lt;id&gt;</c>），
    /// 剧本里的 <c>face</c>／<c>pose</c> 按别名找它。
    /// </summary>
    private readonly Dictionary<string, string> _aliases = [];

    /// <summary>世界物件在舞台上的实例键（原版 <c>entity:&lt;实体 id&gt;</c>）。</summary>
    public static string EntityKey(string entityId) => $"entity:{entityId}";

    /// <summary>
    /// 收尾提交的输入（原版 <c>StoryStageSnapshot</c> 里提交规则用到的部分），
    /// 外加演出期摆上舞台的世界实体。
    ///
    /// 坐标取演员在舞台上的**当前**位置，而不是 place 命令里的初始值——承接演出最终姿态
    /// 正是收尾投影要做的事。原版由表现层累积 <c>getWorldChanges()</c>；这里用舞台的
    /// place 登记表，范围同样限定在「本次演出摆过的人」。
    /// </summary>
    public (StoryCommitStage? Stage, List<StoryEntityState> Changes) CommitSnapshot()
    {
        if (!Active) return (null, []);

        var actors = new List<StoryCommitActor>();
        var changes = new List<StoryEntityState>();
        foreach (var (entityId, place) in _placed)
        {
            if (place.Map != StageMapId) continue;
            // 按实体实例找（原版：舞台上的演员 id 就是 entity:<实体 id>）。
            if (!_actors.TryGetValue(EntityKey(entityId), out var actor) ||
                !GodotObject.IsInstanceValid(actor)) continue;

            actors.Add(new StoryCommitActor(
                entityId, entityId, actor.Position.X, actor.Position.Y, actor.Facing, actor.Visible));
            changes.Add(new StoryEntityState
            {
                Id = entityId,
                Map = place.Map,
                Actor = place.Actor,
                CharacterId = place.CharacterId,
                X = actor.Position.X,
                Y = actor.Position.Y,
                Facing = actor.Facing,
                Visible = actor.Visible,
            });
        }

        return (new StoryCommitStage(
            StageMapId!, PlayerExit.Position.X, PlayerExit.Position.Y, PlayerExit.Facing,
            RetainPlayerPosition, actors, _cast.ToArray()), changes);
    }

    /// <summary>演员表里找不到的目标（动态生成的世界物件等）。</summary>
    public IReadOnlyCollection<string> MissingTargets => _missing;

    /// <summary>调试探针用：当前演员表的只读快照。</summary>
    public IReadOnlyDictionary<string, ActorNode> ActorsSnapshot() => _actors;

    /// <summary>无头/自动模式下不走位也不等待，直接落位——否则一条主线要跑几分钟。</summary>
    public bool Instant { get; set; }

    /// <summary>镜头要跟随的节点；为空表示不接管镜头。</summary>
    public Node2D? CameraFocus { get; private set; }

    /// <summary>镜头要看的固定世界坐标；优先于 <see cref="CameraFocus"/>。</summary>
    public Vec2? CameraPoint { get; private set; }

    public void Setup(ContentLoader loader, TextureCache textures, ActorDefinition hero)
    {
        _loader = loader;
        _textures = textures;
        _hero = hero;
    }

    /// <summary>
    /// 换主角外观（原版剧情舞台用同一套换装外观）：演出里的玩家与正式世界长得一样。
    /// 已经上台的玩家要跟着换——原版 <c>refresh-appearance</c> 之后整幕重画，
    /// 玩家用的是世界侧算好的那套外观。
    /// </summary>
    public void SetHeroAppearance(ActorDefinition hero)
    {
        if (ReferenceEquals(_hero, hero)) return;
        _hero = hero;

        if (_playerActor is not { } actor || !GodotObject.IsInstanceValid(actor)) return;
        var position = actor.Position;
        var facing = actor.Facing;
        var visible = actor.Visible;
        var modulate = actor.Modulate;

        _actorRoot?.RemoveChild(actor);
        actor.Free();
        _actors.Remove("player");
        _playerActor = null;

        var rebuilt = EnsurePlayerActor();
        rebuilt.TeleportTo(position);
        rebuilt.SetFacing(facing);
        rebuilt.Visible = visible;
        rebuilt.Modulate = modulate;
    }

    // ── 舞台地图（原版 showStage） ────────────────────────────────────────

    /// <summary>
    /// 画舞台地图。只动舞台自己的图层，正式世界不碰——
    /// 原版 <c>showStage</c> 里地图数据、三层渲染、NavigationWorld 全部属于舞台场景。
    /// </summary>
    public void ShowStageMap(string mapId, Vec2 playerPosition, string facing)
    {
        ReleaseMap();

        // stage 命令里的坐标就是玩家的演出出发点（原版 scene 的 baseline）；
        // 后续 appear player / walk player 会覆盖它。
        PlayerExit = (playerPosition, facing);

        _mapLease = _textures.Lease();
        _mapRoot = new Node2D { Name = "StageMap", ZIndex = 100 };
        AddChild(_mapRoot);

        _stageMap = _loader.LoadMap(mapId);
        _grid = new CollisionGrid(_stageMap);

        // 舞台地图的三层：地面 / 景物 / 顶盖。没有地图人物——演员由 appear/place 摆，
        // 全部挂进 Y 排序层，与景物互相遮挡。
        _actorRoot = MapLayerRenderer.Build(_stageMap, _loader.PropFiles(), _mapLease, _mapRoot);

        StageMapId = mapId;
        CameraFocus = EnsurePlayerActor();

        // 换幕后重放这批 place 里属于新地图的（原版由世界状态投影完成）。
        foreach (var place in _placed.Values.Where(p => p.Map == mapId))
            PlaceFromWorld(place);
    }

    /// <summary>舞台是否开着（有地图）。</summary>
    public bool Active => StageMapId is not null;

    /// <summary>
    /// 收尾：释放舞台的一切，返回演出提交信息（原版收尾 travel 的依据）。
    /// 玩家最终位置取舞台玩家演员的落点。
    /// </summary>
    public (string MapId, Vec2 Position, string Facing) Release()
    {
        var result = (StageMapId ?? string.Empty, PlayerExit.Position, PlayerExit.Facing);
        ReleaseMap();
        // 地图效果随舞台相机一起消失（原版不随切图复位，只在剧情结束时清掉）。
        MapEffectTone.Reset();
        Material = null;
        return result;
    }

    /// <summary>
    /// 地图效果开关。原版 <c>0x32</c>／<c>0x33</c> 写 <c>MAP_nBaseEffect</c>，
    /// 打开后世界层每帧走 <c>GRP_AddColorTone(2,0)</c>。这里用舞台根节点的材质表达同一件事：
    /// 整棵舞台（地图三层 + 演员）一起被重新着色，与「把世界层包进去」等价。
    /// </summary>
    public void SetMapEffect(bool enabled)
    {
        if (!MapEffectTone.SetEnabled(enabled)) return;

        if (!enabled)
        {
            Material = null;
            return;
        }

        _toneMaterial ??= MapEffectTone.CreateMaterial();
        Material = _toneMaterial;
    }

    private ShaderMaterial? _toneMaterial;

    private void ReleaseMap()
    {
        // 表里可能残留已经 QueueFree 掉的节点（换位／按 characterId 撤人时被别名或
        // 重名键漏掉）。访问已释放对象会抛 ObjectDisposedException，把后面的
        // RevealWorld 一起带走，表现为演出结束后人物看不见、镜头也不跟了。
        foreach (var actor in _actors.Values.ToList())
        {
            if (!GodotObject.IsInstanceValid(actor)) continue;
            actor.GetParent()?.RemoveChild(actor);
            actor.Free();
        }

        _actors.Clear();
        _characterIds.Clear();
        CameraFocus = null;
        CameraPoint = null;
        _actorRoot = null;
        _playerActor = null;

        if (_mapRoot is not null)
        {
            RemoveChild(_mapRoot);
            _mapRoot.Free();
            _mapRoot = null;
        }

        _mapLease?.Dispose();
        _mapLease = null;
        _stageMap = null;
        _grid = null;
        StageMapId = null;
    }

    // ── 演员管理（原版 drawStoryCharacters：一律现建，不借正式世界的人） ──

    /// <summary>舞台玩家。正式世界的玩家在演出期间是隐藏的。</summary>
    private ActorNode? _playerActor;

    private ActorNode EnsurePlayerActor()
    {
        if (_playerActor is not null && GodotObject.IsInstanceValid(_playerActor)) return _playerActor;

        var actor = new ActorNode { Name = "player" };
        _actorRoot!.AddChild(actor);
        actor.Setup(_hero, _mapLease!, PlayerExit.Facing);
        actor.TeleportTo(new Vector2(PlayerExit.Position.X, PlayerExit.Position.Y));
        _actors["player"] = actor;
        _playerActor = actor;
        return actor;
    }

    private ActorNode? Resolve(string target)
    {
        if (target.Length == 0 || _mapRoot is null) return null;
        if (target == "player") return EnsurePlayerActor();

        // 别名优先：world-object 的 target 指向它刚 place 的那个实例。
        if (_aliases.TryGetValue(target, out var bound))
        {
            // 别名绑的实例不在台上（原版：物件所在的图不是这张舞台图时就不画）：
            // 按别名找不到对象就跳过，不要凭空造一个。
            if (_actors.TryGetValue(bound, out var boundActor) && GodotObject.IsInstanceValid(boundActor))
                return boundActor;

            GD.Print($"[stage] 别名「{target}」指向的物件不在本幕舞台上");
            _missing.Add(target);
            return null;
        }

        if (_actors.TryGetValue(target, out var existing) && GodotObject.IsInstanceValid(existing))
            return existing;

        var definition = DefinitionFor(target);
        if (definition is null)
        {
            // 动态世界物件（story-* 那些）由 world-object 命令生成，本实现还没有。
            GD.Print($"[stage] 找不到演员「{target}」，登场/走位会跳过它");
            _missing.Add(target);
            return null;
        }

        var actor = new ActorNode { Name = target };
        _actorRoot!.AddChild(actor);
        actor.Setup(definition, _mapLease!);

        // 先藏起来：剧情里的人物是「登场」的，不是一建出来就杵在那儿。
        actor.Visible = false;
        actor.Modulate = new Color(1f, 1f, 1f, 0f);
        _actors[target] = actor;

        return actor;
    }

    /// <summary>按实例键取台上的演员（自检与查询用）。</summary>
    public ActorNode? ActorFor(string instanceKey) =>
        _actors.TryGetValue(instanceKey, out var actor) && GodotObject.IsInstanceValid(actor) ? actor : null;

    /// <summary>按剧情别名取台上的演员（自检与查询用）。</summary>
    public ActorNode? ActorForAlias(string alias) =>
        _aliases.TryGetValue(alias, out var key) ? ActorFor(key) : null;

    /// <summary>
    /// 把一个剧情别名绑到某个舞台演员实例（原版 <c>bind</c>）：
    /// 之后按这个别名的 <c>face</c>／<c>pose</c> 操作的都是这个实例。
    ///
    /// 一名演员只能被一个别名占用。两个别名指向同一实例时，后者的走位／显隐会作用到
    /// 前者的演员身上（原版在这里直接抛「剧情演员重复绑定」）。这里不让绑定生效并留一条
    /// 日志——内容是死的，让整幕停在一个错字上不值得，但错必须能被看见。
    /// </summary>
    public void BindAlias(string alias, string instanceKey)
    {
        if (alias.Length == 0 || instanceKey.Length == 0) return;

        foreach (var (other, key) in _aliases)
        {
            if (other == alias || key != instanceKey) continue;
            GD.PushWarning($"[stage] 剧情演员重复绑定：{alias} 与 {other} 指向 {instanceKey}");
            return;
        }

        _aliases[alias] = instanceKey;
    }

    /// <summary>
    /// world-object：只改舞台快照，不写世界状态（原版 <c>story-scene.ts</c> 的同名分支）。
    ///
    /// 正式世界的物件由节点命令里的 <c>world:place</c> 登记；这里的 <c>world-object</c>
    /// 是演出期间在舞台上摆／撤的物件，收尾时按舞台快照提交回去。
    /// </summary>
    public void ApplyWorldObject(JsonElement command, string? target)
    {
        var body = command.TryGetProperty("command", out var nested) ? nested : command;
        var kind = StoryType.Text(body, "kind");

        switch (kind)
        {
            case "place":
            {
                if (!body.TryGetProperty("entity", out var entity) || entity.ValueKind != JsonValueKind.Object)
                {
                    GD.Print("[stage] world-object place 缺 entity");
                    return;
                }

                var entityId = StoryType.Text(entity, "id");
                var actor = StoryType.Text(entity, "actor");
                var map = StoryType.Text(entity, "map");
                var characterId = StoryType.Text(entity, "characterId");

                // mapFromStage：落点取当前舞台那张图（原版 mapFromStage 的语义）。
                if (StoryType.Bool(body, "mapFromStage")) map = StageMapId ?? map;

                var place = new WorldPlace(
                    entityId, map, actor, characterId.Length == 0 ? null : characterId,
                    StoryType.Float(entity, "x"), StoryType.Float(entity, "y"),
                    entity.TryGetProperty("facing", out _) ? StoryType.Text(entity, "facing") : null,
                    !entity.TryGetProperty("visible", out _) || StoryType.Bool(entity, "visible"),
                    StoryType.Text(body, "scope") == "visit" ? "visit" : null);

                // 先按旧实体 id 找：同一个物件再 place 一次是覆盖，不是新建。
                PlaceFromWorld(place);

                if (target is { Length: > 0 }) BindAlias(target, EntityKey(entityId));
                return;
            }

            case "remove-character":
            {
                var characterId = StoryType.Text(body, "characterId");
                var map = StoryType.Text(body, "map");
                if (StoryType.Bool(body, "mapFromStage")) map = StageMapId ?? map;
                var all = StoryType.Bool(body, "all");

                // 按 characterId 找台上的物件并撤掉（原版：匹配后隐藏并标记移除）。
                var matched = 0;
                foreach (var actor in _actors.Values.ToList())
                {
                    if (!GodotObject.IsInstanceValid(actor)) continue;
                    if (_characterIds.GetValueOrDefault(actor) != characterId) continue;
                    if (map.Length > 0 && StageMapId != map) continue;
                    if (!all && matched > 0) break;

                    actor.Visible = false;
                    actor.Modulate = new Color(1f, 1f, 1f, 0f);
                    matched++;
                }
                return;
            }

            default:
                GD.Print($"[stage] world-object 的 {kind} 还没接");
                return;
        }
    }

    /// <summary>
    /// 某个角色当前该用哪套外观。对应原版 <c>storyWorld.actorAppearance(actor)</c>：
    /// <c>actor-appearance</c> 命令改过就用新的，否则就是它自己。
    /// </summary>
    public Func<string, string>? AppearanceSource { get; set; }

    private string AppearanceOf(string actor) => AppearanceSource?.Invoke(actor) ?? actor;

    /// <summary>
    /// 舞台上这名演员该用哪份角色定义。三种来源（原版 <c>showStage</c> 的同一顺序）：
    /// ① 主角用换装合成后的外观；
    /// ② cast 点名了队员的演员用那名队员自己的换装外观（原版 <c>wardrobe.prepare</c>）；
    /// ③ 其余演员用世界角色表里的本体素材。
    /// </summary>
    private ActorDefinition? DefinitionFor(string target)
    {
        if (target == "player") return _hero;

        if (_castMembers.TryGetValue(target, out var memberId) &&
            MemberAppearanceSource?.Invoke(memberId) is { } memberAppearance)
            return memberAppearance;

        var appearance = AppearanceOf(target);
        return _loader.World.Actors.GetValueOrDefault(appearance);
    }

    /// <summary>
    /// 队员在舞台上的换装外观（原版 <c>showStage</c> 里对每个队员各 prepare 一套）。
    /// 由世界侧提供：那边才有背包装备与队伍名册。
    /// </summary>
    public Func<string, ActorDefinition?>? MemberAppearanceSource { get; set; }

    /// <summary>
    /// 外观刷新（原版 <c>refresh-appearance</c>）：把舞台上的演员按当前外观重建，
    /// 位置与朝向保留。原版是丢弃旧舞台快照后重放，这里等价地重建受影响的演员。
    /// </summary>
    public void RefreshAppearance()
    {
        foreach (var (id, actor) in _actors.ToList())
        {
            if (!GodotObject.IsInstanceValid(actor)) continue;

            var definition = DefinitionFor(id);
            if (ReferenceEquals(definition, actor.Definition)) continue;

            var position = actor.Position;
            var facing = actor.Facing;
            var visible = actor.Visible;
            var characterId = _characterIds.GetValueOrDefault(actor);

            _actorRoot!.RemoveChild(actor);
            actor.Free();
            _actors.Remove(id);
            _characterIds.Remove(actor);

            var rebuilt = Resolve(id);
            if (rebuilt is null) continue;
            rebuilt.TeleportTo(position);
            rebuilt.SetFacing(facing);
            if (characterId is not null) _characterIds[rebuilt] = characterId;

            rebuilt.Visible = visible;
            rebuilt.Modulate = new Color(1f, 1f, 1f, visible ? 1f : 0f);
        }
    }

    // ── world 命令（原版世界状态投影） ────────────────────────────────────

    /// <summary>
    /// world:place：登记 + 若舞台正好在这张图上就立即摆。
    /// 剧本的 place 都在 stage 演出项**之前**执行（进节点时），所以先登记、
    /// 舞台画出来那一刻再统一落位——这就是原版「先写世界状态，再由舞台投影」的次序。
    /// </summary>
    public void PlaceFromWorld(in WorldPlace place)
    {
        _placed[place.EntityId] = place;
        if (StageMapId != place.Map) return;

        // 每个实体一个实例（原版：场景里的演员 id 是 entity:<实体 id>）：
        // 同一个 actor 被 place 多次时是多个物件，不是同一个节点换位置。
        var key = EntityKey(place.EntityId);
        if (!_actors.TryGetValue(key, out var actor) || !GodotObject.IsInstanceValid(actor))
        {
            var definition = DefinitionFor(place.Actor);
            if (definition is null) return;

            actor = new ActorNode { Name = key };
            _actorRoot!.AddChild(actor);
            actor.Setup(definition, _mapLease!);
            actor.Visible = false;
            actor.Modulate = new Color(1f, 1f, 1f, 0f);
            _actors[key] = actor;
        }

        if (place.CharacterId is not null) _characterIds[actor] = place.CharacterId;

        var spot = Settle(new Vec2(place.X, place.Y), actor);
        actor.TeleportTo(new Vector2(spot.X, spot.Y));
        if (place.Facing is not null) actor.SetFacing(place.Facing);
        actor.Visible = place.Visible;
        actor.Modulate = new Color(1f, 1f, 1f, place.Visible ? 1f : 0f);
    }

    /// <summary>world:remove-character：按 characterId 撤掉舞台演员，并清掉摆放登记。</summary>
    public void RemoveByCharacterId(string? characterId)
    {
        if (characterId is null) return;

        foreach (var (entityId, place) in _placed.Where(pair => pair.Value.CharacterId == characterId).ToList())
            _placed.Remove(entityId);

        foreach (var (actor, id) in _characterIds.Where(pair => pair.Value == characterId).ToList())
        {
            if (!GodotObject.IsInstanceValid(actor)) continue;

            if (ReferenceEquals(CameraFocus, actor)) CameraFocus = null;

            // 不能只按 actor.Name 删：AddChild 会给重名节点自动改名，键和 Name 可能已经不同，
            // 漏删的条目在 ReleaseMap 里就会变成已释放对象。
            foreach (var key in _actors.Where(pair => ReferenceEquals(pair.Value, actor))
                         .Select(pair => pair.Key).ToList())
                _actors.Remove(key);
            _characterIds.Remove(actor);
            if (actor == _playerActor) _playerActor = null;

            actor.GetParent()?.RemoveChild(actor);
            actor.Free();
        }
    }

    /// <summary>world:actor-visibility：按 actor id 显隐舞台演员。</summary>
    public void SetVisibilityByActor(string actorId, string? characterId, bool visible)
    {
        if (!_actors.TryGetValue(actorId, out var actor) || !GodotObject.IsInstanceValid(actor)) return;
        if (characterId is not null &&
            _characterIds.TryGetValue(actor, out var own) && own != characterId) return;

        actor.Visible = visible;
        actor.Modulate = new Color(1f, 1f, 1f, visible ? 1f : 0f);
    }

    // ── 演出项 ────────────────────────────────────────────────────────────

    public void Appear(JsonElement item)
    {
        var target = StoryType.Text(item, "target");
        if (target.Length == 0) return;

        var position = new Vec2(
            StoryType.Float(item, "x", PositionOf(Resolve(target) ?? EnsurePlayerActor()).X),
            StoryType.Float(item, "y", PositionOf(Resolve(target) ?? EnsurePlayerActor()).Y));
        var facing = StoryType.Text(item, "facing", "south");

        if (target == "player")
        {
            // 舞台玩家的落位就是演出的出发点；正式世界等收尾提交。
            var player = EnsurePlayerActor();
            PlayerExit = (position, facing);
            Reveal(player);
            player.TeleportTo(new Vector2(position.X, position.Y));
            player.SetFacing(facing);
            return;
        }

        var actor = Resolve(target);
        if (actor is null)
        {
            GD.Print($"[stage] appear 跳过：舞台没有「{target}」这个演员");
            return;
        }

        Reveal(actor);
        var spot = Settle(position, actor);
        actor.TeleportTo(new Vector2(spot.X, spot.Y));
        actor.SetFacing(facing);
    }

    /// <summary>
    /// 让一名演员登场并摆到指定位置（自检与外部调用用；
    /// 剧情里的 <c>appear</c> 走 <see cref="Appear"/>）。
    /// </summary>
    public ActorNode? AppearActor(string target, Vec2 position, string facing)
    {
        var actor = Resolve(target);
        if (actor is null) return null;

        Reveal(actor);
        var spot = Settle(position, actor);
        actor.TeleportTo(new Vector2(spot.X, spot.Y));
        actor.SetFacing(facing);
        return actor;
    }

    /// <summary>
    /// 台上落位（原版舞台那层 <c>placeAll</c> 的 correction 段）：目标点压在另一位演员身上时
    /// 就近让开一位。只看演员之间——内容给出的坐标通常贴墙或紧邻景物，地形那关不在这里补，
    /// 免得好端端的站位被「贴墙也算非法」挪走。
    /// </summary>
    private Vec2 Settle(Vec2 target, ActorNode actor)
    {
        if (_grid is null || actor.Definition.Collision is not { } box) return target;

        foreach (var other in _actors.Values.Distinct())
        {
            if (ReferenceEquals(other, actor) || !other.Visible) continue;
            if (!Overlaps(target, box, new Vec2(other.Position.X, other.Position.Y), other.Definition.Collision))
                continue;

            // 舞台是按帧现建的查询：演员随演出增删，缓存一张表反而要到处失效。
            var navigation = new NavigationWorld(StageMapId ?? "stage", _grid, DistinctActors);
            try
            {
                return navigation.Nearest(NavigationShape.Of(box), target, new StageNavigationActor(actor));
            }
            catch (InvalidOperationException)
            {
                return target;
            }
        }

        return target;
    }

    /// <summary>台上所有演员（同一节点可能登记在多个键下，按节点去重）。</summary>
    private IEnumerable<INavigationActor> DistinctActors() =>
        _actors.Values.Distinct().Where(GodotObject.IsInstanceValid).Select(node => new StageNavigationActor(node));

    /// <summary>舞台演员的占位包装（原版舞台自己那套 NavigationWorld 里的实体）。</summary>
    private sealed class StageNavigationActor(ActorNode node) : INavigationActor
    {
        public object Key => node;

        public NavigationShape Shape => NavigationShape.Of(node.Definition.Collision);

        public Vec2 Position => new(node.Position.X, node.Position.Y);

        public bool Enabled => node.Visible;

        public bool Party => false;

        public bool Ghost => false;

        public bool StrictTerrain => false;
    }

    /// <summary>两个碰撞盒在同一脚点口径下是否重叠（与原版 <c>overlapsAt</c> 同口径）。</summary>
    private static bool Overlaps(Vec2 a, CollisionBox boxA, Vec2 b, CollisionBox? boxB)
    {
        if (boxB is not { } other) return false;
        return a.X + boxA.X < b.X + other.X + other.Width - 1e-4f &&
               a.X + boxA.X + boxA.Width > b.X + other.X + 1e-4f &&
               a.Y + boxA.Y < b.Y + other.Y + other.Height - 1e-4f &&
               a.Y + boxA.Y + boxA.Height > b.Y + other.Y + 1e-4f;
    }

    public void Face(JsonElement item)
    {
        var facing = StoryType.Text(item, "facing", "south");
        var target = StoryType.Text(item, "target");
        Resolve(target)?.SetFacing(facing);
        if (target == "player") PlayerExit = (PlayerExit.Position, facing);
    }

    public async Task PoseAsync(JsonElement item, CancellationToken token = default)
    {
        var actor = Resolve(StoryType.Text(item, "target"));
        if (actor is null) return;

        var pose = StoryType.Text(item, "pose", "idle");
        var clip = pose + "-" + actor.Facing;
        if (!actor.Visual.HasAnimation(clip))
            throw new InvalidOperationException($"角色动作缺少资源：{actor.Definition.Id}/{clip}");
        var hold = StoryType.Bool(item, "hold") && pose != "idle";
        Action? complete = null;
        if (!Instant)
        {
            actor.Visual.SetAnimationLoop(clip, pose == "idle");
            actor.Visual.Play(clip);
            actor.Visual.SetFrameAndProgress(0, 0);
            if (pose != "idle" && !hold)
            {
                complete = () =>
                {
                    if (GodotObject.IsInstanceValid(actor) && actor.Visual.Animation == clip)
                        actor.SetFacing(actor.Facing);
                };
                actor.Visual.AnimationFinished += complete;
            }
            var duration = StoryType.Int(item, "durationMs");
            if (duration > 0)
                await StoryClock.WaitAsync(this, duration / 1000.0, token);
        }

        if (!GodotObject.IsInstanceValid(actor)) return;
        if (complete is not null) actor.Visual.AnimationFinished -= complete;
        if (hold)
        {
            actor.Visual.Play(clip);
            actor.Visual.Pause();
            actor.Visual.Frame = actor.Visual.GetFrameCount(clip) - 1;
        }
        else actor.SetFacing(actor.Facing);
    }

    public void Show(JsonElement item)
    {
        var actor = Resolve(StoryType.Text(item, "target"));
        if (actor is not null) Reveal(actor);
    }

    /// <summary>登场：可见 + 淡入。自动模式下直接给满不透明度，免得动画停在一半。</summary>
    private void Reveal(ActorNode actor)
    {
        actor.Visible = true;

        if (Instant)
        {
            actor.Modulate = new Color(1f, 1f, 1f, 1f);
            return;
        }

        // 补间挂在演员自己身上：释放演员时补间一起销毁，回调不会再摸已释放的对象。
        actor.CreateTween().TweenProperty(actor, "modulate:a", 1f, 0.18f);
    }

    public void Focus(JsonElement item)
    {
        var target = StoryType.Text(item, "target");
        CameraPoint = null;
        CameraFocus = Resolve(target);
    }

    // ── 剧情特效（原版 effect／location-effect）──────────────────────────

    /// <summary>
    /// 挂在演员身上的特效（表情、光效）。对应原版 <c>effect</c> 分支：
    /// 锚点取角色的 <c>effectAnchor</c>，演员不在画面上时什么都不做
    /// （原版那条注释：角色隐藏时别让感叹号单独浮在地图上）。
    /// </summary>
    public void Effect(JsonElement item)
    {
        var target = StoryType.Text(item, "target");
        var actor = Resolve(target);
        if (actor is null || !actor.Visible) return;

        var entry = _loader.World.StoryEffect(StoryType.Text(item, "effect"));
        var clip = entry?.Clip();
        if (clip is null)
        {
            _missing.Add($"effect:{StoryType.Text(item, "effect")}");
            return;
        }

        var anchor = actor.Definition.EffectAnchor;
        var effect = EffectSprite.Create(clip, _mapLease!, anchor?.X ?? 0f, anchor?.Y ?? 0f);
        if (effect is null) return;
        actor.AddChild(effect);
    }

    /// <summary>
    /// 放在地图坐标上的特效（原版 <c>location-effect</c>）：按 <c>placement</c> 决定画在
    /// 角色之下还是之上。坐标是地图像素，与演员同一套世界坐标。
    /// </summary>
    public void LocationEffect(JsonElement item)
    {
        var entry = _loader.World.StoryEffect(StoryType.Text(item, "effect"));
        var clip = entry?.Clip();
        if (clip is null || _mapRoot is null)
        {
            _missing.Add($"location-effect:{StoryType.Text(item, "effect")}");
            return;
        }

        var x = StoryType.Float(item, "x");
        var y = StoryType.Float(item, "y");
        var effect = EffectSprite.Create(clip, _mapLease!, x, y);
        if (effect is null) return;

        // 地面层画在角色之下：挂到地图根节点并压到最低；其余挂在演员层之上。
        if (entry!.IsGround)
        {
            effect.ZIndex = -1;
            _mapRoot.AddChild(effect);
        }
        else
        {
            effect.ZIndex = (int)y + 1;
            (_actorRoot ?? _mapRoot).AddChild(effect);
        }
    }

    public void Point(JsonElement item) =>
        CameraPoint = new Vec2(StoryType.Float(item, "x"), StoryType.Float(item, "y"));

    /// <summary>让镜头回到玩家身上，剧本结束后调用。</summary>
    public void ReleaseCamera()
    {
        CameraFocus = null;
        CameraPoint = null;
    }

    public async Task WalkAsync(JsonElement item, CancellationToken token = default)
    {
        var target = StoryType.Text(item, "target");
        var destination = new Vec2(StoryType.Float(item, "x"), StoryType.Float(item, "y"));
        var speed = MathF.Max(10f, StoryType.Float(item, "speedPxPerSecond", 133.3f));
        var actor = Resolve(target);
        if (actor is null) return;
        var facing = BasicAttackRules.FaceTarget(PositionOf(actor), destination);
        var followCamera = StoryType.Bool(item, "followCamera");
        if (followCamera) Focus(item);
        await MoveToAsync(target, destination, speed, token);
        if (!GodotObject.IsInstanceValid(actor)) return;
        actor.SetFacing(facing);
        if (target == "player") PlayerExit = (PositionOf(actor), facing);
        if (followCamera)
        {
            CameraFocus = null;
            CameraPoint = PositionOf(actor);
        }
    }

    /// <summary>并行动作使用与顺序动作相同的派发入口，等待全部子动作结束。</summary>
    public async Task ParallelAsync(JsonElement item, Func<JsonElement, Task> execute)
    {
        if (!item.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
            return;

        var running = new List<Task>();
        foreach (var action in actions.EnumerateArray())
            running.Add(execute(action));

        await Task.WhenAll(running);
    }

    public void Leave(JsonElement item)
    {
        var target = StoryType.Text(item, "target");
        if (target == "player") return;

        if (!_actors.TryGetValue(target, out var actor)) return;
        // 同一实例可能被登记在多个键下；只删 target 会在收尾时留下已释放对象。
        foreach (var key in _actors.Where(pair => ReferenceEquals(pair.Value, actor))
                     .Select(pair => pair.Key).ToList())
            _actors.Remove(key);
        _characterIds.Remove(actor);

        // 镜头正跟着他走的话先松开，否则淡出释放后 _PhysicsProcess 会摸到已释放的对象。
        if (ReferenceEquals(CameraFocus, actor)) CameraFocus = null;

        if (Instant)
        {
            actor.QueueFree();
            return;
        }

        // 补间挂在演员自己身上：释放演员时补间一起销毁，回调不会再摸已释放的对象。
        var tween = actor.CreateTween();
        tween.TweenProperty(actor, "modulate:a", 0f, 0.3f);
        tween.TweenCallback(Callable.From(actor.QueueFree));
    }

    private async Task MoveToAsync(string target, Vec2 destination, float speed, CancellationToken token = default)
    {
        var actor = Resolve(target);
        if (actor is null) return;

        // 原版只对「没登记进移动世界」的角色直接落点（`movement.actor(visual).enabled()`）；
        // 隐藏但仍在舞台上的角色照常寻路，只是看不见——不能拿 Visible 当停用。
        if (Instant || _grid is null)
        {
            actor.Position = new Vector2(destination.X, destination.Y);
            if (target == "player") PlayerExit = (destination, actor.Facing);
            return;
        }

        // 舞台走位与玩家同一套 A*：分帧找路、被挡重算。
        var route = new WalkRoute(_grid, PositionOf(actor), destination, speed);

        while (route.State is WalkState.Walking)
        {
            // 剧本可能边走边换幕：ReleaseMap 会立刻释放上一幕的演员，
            // 走位协程必须安静退出，否则下一步访问就是 ObjectDisposedException。
            if (!GodotObject.IsInstanceValid(actor)) return;

            // 跳过：不再等走到，直接落到终点（原版 settle 里的 movement.place(visual, destination)）。
            // 落点照写、过程省略——看不见的角色走位也只影响位置。
            if (token.IsCancellationRequested)
            {
                actor.Position = new Vector2(destination.X, destination.Y);
                actor.UpdateMotion(Vec2.Zero, false);
                if (target == "player") PlayerExit = (destination, actor.Facing);
                return;
            }

            var current = PositionOf(actor);
            var deltaSeconds = (float)GetPhysicsProcessDeltaTime();
            var waypoint = route.Next(current, deltaSeconds * 1000f);

            if (route.State == WalkState.Failed)
            {
                actor.UpdateMotion(Vec2.Zero, false);
                throw new InvalidOperationException($"剧情道路不可达：{target} → ({destination.X}, {destination.Y})");
            }

            if (route.State != WalkState.Walking) break;
            if (waypoint is null)
            {
                // 还在分帧搜路，这一帧原地等。
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                continue;
            }

            var toTarget = waypoint.Value - current;
            var distance = toTarget.Length;
            if (distance < 1e-4f)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                continue;
            }

            var direction = new Vec2(toTarget.X / distance, toTarget.Y / distance);
            var stepLength = MathF.Min(speed * deltaSeconds, distance);
            var applied = MovementSolver.Step(_grid, current, direction * stepLength, 8f);
            var next = current + applied;

            actor.Position = new Vector2(next.X, next.Y);
            actor.UpdateMotion(direction, true);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }

        if (route.State == WalkState.Failed)
            throw new InvalidOperationException($"剧情道路不可达：{target} → ({destination.X}, {destination.Y})");

        if (GodotObject.IsInstanceValid(actor))
        {
            actor.Position = new Vector2(destination.X, destination.Y);
            actor.UpdateMotion(Vec2.Zero, false);
            if (target == "player") PlayerExit = (PositionOf(actor), actor.Facing);
        }
    }

    private static Vec2 PositionOf(ActorNode actor) => new(actor.Position.X, actor.Position.Y);
}
