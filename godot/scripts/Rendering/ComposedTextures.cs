using System.Collections.Generic;
using Godot;

namespace InotiaStory.Rendering;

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

    /// <summary>登记一张合成贴图。</summary>
    public static void Register(string key, Texture2D texture) => Registry[key] = texture;

    /// <summary>按 key 取合成贴图。</summary>
    public static Texture2D? Find(string key) => Registry.GetValueOrDefault(key);

    /// <summary>丢掉一张合成贴图（纹理一并释放）。</summary>
    public static void Remove(string key)
    {
        if (!Registry.Remove(key, out var texture)) return;
        texture.Dispose();
    }

    /// <summary>当前登记了几张（自检用）。</summary>
    public static int Count => Registry.Count;
}
