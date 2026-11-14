using System;
using System.Collections.Generic;
using Godot;

namespace Inotia4.Rendering;

/// <summary>
/// 合成出来的外观贴图登记表（对应原版 Phaser 的纹理管理器里那批动态纹理）。
///
/// 原版的合成外观是往 <c>scene.textures</c> 里注册一张动态纹理，片段的图层只带 key 不带文件；
/// Godot 这边合成出来的是内存贴图，所以按 key 记在这里，<see cref="CharacterVisual"/> 取图层时
/// 先看文件、为空就看这张表。
/// </summary>
public static class ComposedTextures
{
    private static readonly Dictionary<string, Texture2D> Registry = new();

    /// <summary>还没合、等第一次要用时再合的贴图（按 key 存合成函数）。</summary>
    private static readonly Dictionary<string, Func<Texture2D?>> Pending = new();

    /// <summary>已退休但还没释放的纹理（节点可能还指着它）。</summary>
    private static readonly Dictionary<string, Texture2D> Retired = new();

    /// <summary>登记一张合成贴图。</summary>
    public static void Register(string key, Texture2D texture) => Registry[key] = texture;

    /// <summary>
    /// 登记一张「迟些再合」的贴图：只记下 key 与合成函数，像素等第一次 <see cref="Find"/> 时才算。
    ///
    /// 一套外观五十来段，进图那一刻只用得到待机与行走；进攻与技能的片段留到真播到时再合，
    /// 一段 3–7 ms，看不出来。合成必须在主线程（<c>ImageTexture.CreateFromImage</c>），
    /// 而 <see cref="Find"/> 只在画面换动作时被调用，天然是主线程。
    /// </summary>
    public static void RegisterLazy(string key, Func<Texture2D?> render) => Pending[key] = render;

    /// <summary>这个 key 有没有登记（含还没合的）。不会触发合成。</summary>
    public static bool Has(string key) => Registry.ContainsKey(key) || Pending.ContainsKey(key);

    /// <summary>按 key 取合成贴图；还没合的这一刻合出来并留在登记表里。</summary>
    public static Texture2D? Find(string key)
    {
        if (Registry.TryGetValue(key, out var texture)) return texture;
        if (!Pending.Remove(key, out var render)) return null;

        var built = render();
        if (built is not null) Registry[key] = built;
        return built;
    }

    /// <summary>
    /// 退休一张合成贴图：从登记表里摘掉，但纹理先不释放——
    /// 这一帧里可能还有节点指着它（节点换完外观之后才该真正释放）。
    /// </summary>
    public static void Retire(string key)
    {
        Pending.Remove(key);
        if (!Registry.Remove(key, out var texture)) return;
        Retired[key] = texture;
    }

    /// <summary>真正释放一张退休的贴图。</summary>
    public static void Destroy(string key)
    {
        if (!Retired.Remove(key, out var texture)) return;
        texture.Dispose();
    }

    /// <summary>丢掉一张合成贴图（纹理一并释放）。</summary>
    public static void Remove(string key)
    {
        Pending.Remove(key);
        if (Registry.Remove(key, out var texture)) texture.Dispose();
        if (Retired.Remove(key, out var retired)) retired.Dispose();
    }

    /// <summary>当前登记了几张（自检用）。</summary>
    public static int Count => Registry.Count;
}
