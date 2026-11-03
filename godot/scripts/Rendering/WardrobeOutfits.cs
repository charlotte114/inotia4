using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;

namespace InotiaStory.Rendering;

/// <summary>
/// 换装外观的合成与缓存（对应原版 <c>src/rendering/wardrobe.ts</c> 的 <c>Wardrobe</c> 类）。
///
/// 原版只合成「当前穿在身上」的那几套：按配方算出姿态与变体，把每个姿态贴成一条片带，
/// 拼成一份新的角色定义；用签名缓存，缓存最多留三套，没人用的旧套回收掉。
/// </summary>
public sealed class WardrobeOutfits
{
    /// <summary>合成好的一套外观：角色定义与它用到的合成贴图。</summary>
    public sealed record Outfit(ActorDefinition Actor, IReadOnlyList<string> TextureKeys)
    {
        /// <summary>正在显示这套外观的角色数；只有 0 才能回收。</summary>
        public int Users;
    }

    /// <summary>原版的缓存上限。</summary>
    private const int CacheLimit = 3;

    private readonly WardrobeCatalog _catalog;
    private readonly ItemCatalog _items;
    private readonly TextureLease _lease;
    private readonly Dictionary<string, string> _files = new();
    private readonly Dictionary<string, Outfit> _cache = new();
    private int _serial;
    private Outfit? _current;

    public WardrobeOutfits(WardrobeCatalog catalog, ItemCatalog items, TextureLease lease)
    {
        _catalog = catalog;
        _items = items;
        _lease = lease;
        foreach (var texture in catalog.Textures) _files[texture.Key] = texture.File;
    }

    /// <summary>
    /// 按当前装备算一套外观并合成。原版的签名是「角色 id + 姿态表 + 变体表」，
    /// 命中缓存就直接返回。
    /// </summary>
    public Outfit Prepare(ActorDefinition baseActor, IReadOnlyDictionary<string, string> equipment,
        string? classId = null, string? appearanceId = null)
    {
        var recipe = WardrobeRules.CostumeRecipe(_catalog, _items, equipment, classId, appearanceId);
        var signature = Signature(baseActor.Id, recipe);
        if (_cache.TryGetValue(signature, out var cached)) return cached;

        var clips = new Dictionary<string, ActorClip>();
        var keys = new List<string>();

        foreach (var (name, poseId) in recipe.Poses)
        {
            if (poseId is null) continue;

            var key = $"outfit-{++_serial}";
            var composed = CostumeComposer.Compose(_catalog, recipe, poseId, Atlas, key);
            if (composed is null) continue;

            ComposedTextures.Register(key, composed.Texture);
            clips[name] = composed.Clip;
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
        Evict();
        return outfit;
    }

    /// <summary>
    /// 切换当前外观：旧外观的引用减一，新外观加一；同一套重复激活不重复计数。
    /// </summary>
    public void Activate(Outfit outfit)
    {
        if (ReferenceEquals(_current, outfit)) return;
        if (_current is not null) _current.Users = Math.Max(0, _current.Users - 1);
        outfit.Users += 1;
        _current = outfit;
    }

    /// <summary>丢掉没人用的旧外观（缓存超过上限时）。</summary>
    private void Evict()
    {
        while (_cache.Count > CacheLimit)
        {
            var oldest = _cache.FirstOrDefault(pair =>
                !ReferenceEquals(pair.Value, _current) && pair.Value.Users <= 0);
            if (oldest.Value is null) break;

            foreach (var key in oldest.Value.TextureKeys) ComposedTextures.Remove(key);
            _cache.Remove(oldest.Key);
        }
    }

    /// <summary>
    /// 场景收尾：把这一套管理器合成出来的贴图从登记表里摘掉。
    /// 合成贴图不在租约体系里（它们是内存贴图），只能在这里显式回收。
    /// </summary>
    public void Dispose()
    {
        foreach (var outfit in _cache.Values)
            foreach (var key in outfit.TextureKeys) ComposedTextures.Remove(key);
        _cache.Clear();
        _current = null;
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
