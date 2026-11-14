using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Application;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;

namespace Inotia4.Rendering;

/// <summary>
/// 换装外观的合成与缓存（对应原版 <c>src/rendering/wardrobe.ts</c> 的 <c>Wardrobe</c> 类）。
///
/// 原版每个用得到换装的角色各有一份 <c>Wardrobe</c>（主角一份、每个伙伴一份、
/// 舞台上每个队员一份），每份各有自己的缓存与「当前显示的那套」，缓存上限三套。
/// 这里用「渠道」复刻这一点：同一个签名合成的外观全局共用一份纹理，
/// 但每条渠道各自记着自己的当前外观与 LRU 次序，回收时不会把别处正在显示的收回。
/// </summary>
public sealed class WardrobeOutfits
{
    /// <summary>合成好的一套外观：角色定义与它用到的合成贴图。</summary>
    public sealed record Outfit(ActorDefinition Actor, IReadOnlyList<string> TextureKeys)
    {
        /// <summary>正在显示这套外观的渠道数；只有 0 才能回收。</summary>
        public int Holders;
    }

    /// <summary>一条使用渠道（原版的一份 <c>Wardrobe</c>）。</summary>
    public sealed class Channel
    {
        /// <summary>本渠道当前显示的外观。</summary>
        public Outfit? Current { get; internal set; }

        /// <summary>LRU 次序，最旧的在最前。</summary>
        internal readonly List<string> Order = [];
    }

    /// <summary>
    /// 这套外观里哪些姿态要在加载期就合出像素：人物一露面就要画的待机与行走。
    ///
    /// 依据是「露面即用」而不是省事：50 多段里其余的都是攻击／技能／狂怒这类要按键或进战斗
    /// 才会播的片段，留到第一次播时再合（那一下 3–7 ms，且只在第一次）。
    /// </summary>
    private static bool IsImmediatePose(string name) =>
        name.StartsWith("idle-", StringComparison.Ordinal) ||
        name.StartsWith("walk-", StringComparison.Ordinal);

    /// <summary>原版的缓存上限（每份 <c>Wardrobe</c> 各三套）。</summary>
    private const int CacheLimit = 3;

    private readonly WardrobeCatalog _catalog;
    private readonly ItemCatalog _items;
    private readonly TextureLease _lease;
    private readonly Dictionary<string, string> _files = new();
    private readonly Dictionary<string, Outfit> _cache = new();
    private readonly Dictionary<string, Channel> _channels = new();
    private int _serial;

    /// <summary>上一步回收的外观：纹理先退休，等节点换完再释放。</summary>
    private readonly List<Outfit> _retired = [];

    public WardrobeOutfits(WardrobeCatalog catalog, ItemCatalog items, TextureLease lease)
    {
        _catalog = catalog;
        _items = items;
        _lease = lease;
        foreach (var texture in catalog.Textures) _files[texture.Key] = texture.File;
    }

    /// <summary>
    /// 取（或新建）一条渠道。键按用途分：<c>player</c>、<c>member:&lt;id&gt;</c>、<c>stage:&lt;id&gt;</c>。
    /// </summary>
    public Channel ChannelFor(string key)
    {
        if (!_channels.TryGetValue(key, out var channel))
        {
            channel = new Channel();
            _channels[key] = channel;
        }
        return channel;
    }

    /// <summary>
    /// 按当前装备算一套外观并合成。原版的签名是「角色 id + 姿态表 + 变体表」，
    /// 命中缓存就直接返回；合成好之后这条渠道就切到这套外观（原版 <c>activate</c>）。
    /// </summary>
    public Outfit Prepare(ActorDefinition baseActor, IReadOnlyDictionary<string, string> equipment,
        string? classId = null, string? appearanceId = null, Channel? channel = null)
    {
        // 上一步退休的纹理现在可以释放了：节点那会儿已经换成新外观。
        ReleaseRetired();

        var recipe = WardrobeRules.CostumeRecipe(_catalog, _items, equipment, classId, appearanceId);
        var signature = Signature(baseActor.Id, recipe);
        if (_cache.TryGetValue(signature, out var cached))
        {
            Touch(channel, signature);
            return cached;
        }

        var clips = new Dictionary<string, ActorClip>();
        var keys = new List<string>();

        foreach (var (name, poseId) in recipe.Poses)
        {
            if (poseId is null) continue;

            var key = $"outfit-{++_serial}";
            if (IsImmediatePose(name))
            {
                var composed = CostumeComposer.Compose(_catalog, recipe, poseId, Atlas, key);
                if (composed is null) continue;

                ComposedTextures.Register(key, composed.Texture);
                clips[name] = composed.Clip;
                keys.Add(key);
                continue;
            }

            // 其余姿态只登记形状，像素等第一次播到再合（实测一段 3–7 ms，看不出来）。
            // 片段本身必须是齐的：动作名查不到就会退回待机，走路／进攻的动画会静默消失。
            var lazyClip = CostumeComposer.Measure(_catalog, recipe, poseId, key);
            if (lazyClip is null) continue;

            var lazyPose = poseId;
            ComposedTextures.RegisterLazy(key, () => CostumeComposer.Render(_catalog, recipe, lazyPose, key, Atlas));
            clips[name] = lazyClip;
            keys.Add(key);
        }

        var merged = new Dictionary<string, ActorClip>(baseActor.Clips);
        foreach (var (name, clip) in clips) merged[name] = clip;

        var actor = new ActorDefinition
        {
            Id = baseActor.Id,
            Name = baseActor.Name,
            Portrait = baseActor.Portrait,
            Description = baseActor.Description,
            Service = baseActor.Service,
            Chest = baseActor.Chest,
            Collision = baseActor.Collision,
            EffectAnchor = baseActor.EffectAnchor,
            HeadAnchor = baseActor.HeadAnchor,
            Clips = merged,
        };

        var outfit = new Outfit(actor, keys);
        _cache[signature] = outfit;

        if (channel is not null)
        {
            channel.Order.Add(signature);
            Activate(channel, outfit);
            Evict(channel);
        }

        return outfit;
    }

    /// <summary>
    /// 切换当前外观：旧的那套引用减一，新的一套加一；同一套重复激活不重复计数。
    /// 对应原版 <c>Wardrobe.activate</c>。
    /// </summary>
    public void Activate(Channel channel, Outfit outfit)
    {
        if (ReferenceEquals(channel.Current, outfit)) return;
        if (channel.Current is not null) channel.Current.Holders = Math.Max(0, channel.Current.Holders - 1);
        outfit.Holders++;
        channel.Current = outfit;
    }

    /// <summary>丢掉没人用的旧外观（这条渠道的缓存超过上限时）。</summary>
    private void Evict(Channel channel)
    {
        while (channel.Order.Count > CacheLimit)
        {
            var oldest = channel.Order.FirstOrDefault(signature =>
                _cache.TryGetValue(signature, out var outfit) && outfit.Holders <= 0);
            if (oldest is null) break;

            if (_cache.TryGetValue(oldest, out var retired))
            {
                // 纹理先退休，等节点换完再释放（这一帧里节点还指着它）。
                foreach (var key in retired.TextureKeys) ComposedTextures.Retire(key);
                _retired.Add(retired);
            }

            foreach (var other in _channels.Values) other.Order.Remove(oldest);
            _cache.Remove(oldest);
        }
    }

    /// <summary>把某套外观挂到这条渠道的 LRU 次序上。</summary>
    private static void Touch(Channel? channel, string signature)
    {
        if (channel is null) return;
        channel.Order.Remove(signature);
        channel.Order.Add(signature);
    }

    /// <summary>释放退休外观的纹理。</summary>
    private void ReleaseRetired()
    {
        foreach (var outfit in _retired)
            foreach (var key in outfit.TextureKeys) ComposedTextures.Destroy(key);
        _retired.Clear();
    }

    /// <summary>
    /// 场景收尾：把这一套管理器合成出来的贴图从登记表里摘掉。
    /// 合成贴图不在租约体系里（它们是内存贴图），只能在这里显式回收。
    /// </summary>
    public void Dispose()
    {
        foreach (var outfit in _cache.Values)
            foreach (var key in outfit.TextureKeys) ComposedTextures.Remove(key);
        foreach (var outfit in _retired)
            foreach (var key in outfit.TextureKeys) ComposedTextures.Destroy(key);
        _cache.Clear();
        _retired.Clear();
        _channels.Clear();
    }

    /// <summary>按图集键取原始像素。</summary>
    private Image? Atlas(string key)
    {
        if (!_files.TryGetValue(key, out var file)) return null;
        try
        {
            return _lease.Image(file);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>签名：角色 id + 姿态表 + 变体表（变体按字典序排，原版同口径）。</summary>
    private static string Signature(string actorId, CostumeRecipe recipe)
    {
        var poses = string.Join(",", recipe.Poses.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
        var variants = string.Join(",", recipe.Variants.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
        return $"{actorId}|{poses}|{variants}";
    }
}
