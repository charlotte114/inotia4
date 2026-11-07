using Godot;

namespace InotiaStory.Rendering;

/// <summary>
/// <c>screen</c> 混合的着色器实现（对应原版 <c>blend-modes.ts</c> 里的 <c>Phaser.BlendModes.SCREEN</c>）。
///
/// Godot 的 <see cref="CanvasItemMaterial"/> 只有 Mix／Add／Sub／Mul，没有 Screen；
/// 但 Phaser 那边是硬件混合方程，画面差别是实打实的：屏幕混合按
/// <c>1 − (1 − 背景)(1 − 源)</c> 算，亮区不会像加法那样一片糊白。
/// 内容里 759 处用了 <c>screen</c>（火把／路灯的光晕层、技能特效用得最多），
/// 所以这里用一段 <c>canvas_item</c> 着色器读屏实现，而不是继续用加法近似。
///
/// 写法要点：
/// <list type="bullet">
/// <item>读 <c>screen_texture</c>（Godot 会自动插一次 backbuffer 拷贝）；</item>
/// <item>输出 alpha 恒为 1，让默认混合直接覆盖——但颜色已经按源 alpha 与背景插值过，
/// 源透明处结果就等于背景，视觉上是原样透出；</item>
/// <item>同一帧里多处 screen 图层读到的是同一份背景快照，彼此不会叠加进对方的背景——
/// 原版是逐对象硬件混合，这里会有细微差别，但比加法近似小得多。</item>
/// </list>
/// </summary>
public static class ScreenBlend
{
    /// <summary>
    /// 屏幕混合的片元着色器。状态染色的那份材质也要这一段，
    /// 所以公式只在这里写一次（见 <see cref="StatusColorMaterial"/>）。
    /// </summary>
    public const string Body = """
    void fragment() {
        // 片元里的 COLOR 已经是「贴图 × 顶点色（含 modulate）」，别再乘一次 TEXTURE。
        vec4 source = COLOR;
        // 全透明的地方直接扔掉：不写就什么都不改，写上去反而要依赖屏幕拷贝正确。
        // 精灵的矩形边框常常整片透明，留着写会把拷贝出错的范围一起盖到画面上。
        if (source.a <= 0.001) discard;
        vec3 backdrop = texture(screen_texture, SCREEN_UV).rgb;
        vec3 lit = 1.0 - (1.0 - backdrop) * (1.0 - source.rgb);
        COLOR = vec4(mix(backdrop, lit, source.a), 1.0);
    }
    """;

    /// <summary>取样器声明（着色器顶部那段 uniform）。</summary>
    public const string Sampler = "uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_nearest;";

    /// <summary>整份着色器源码。</summary>
    public const string Code = $"""
    shader_type canvas_item;

    {Sampler}

    {Body}
    """;

    // 着色器是资源，建一次就够：每个人物图层各建一份会白占显存。
    private static Shader? _shader;

    /// <summary>屏幕混合材质。每次返回一份新材质（各图层可各自调 modulate），共享同一份着色器。</summary>
    public static ShaderMaterial Material() =>
        new() { Shader = _shader ??= new Shader { Code = Code } };

    /// <summary>
    /// 这份材质是不是屏幕混合那份。<c>screen</c> 层挂的是 ShaderMaterial 而不是 CanvasItemMaterial，
    /// 自检里按「层材质对不对」比对时要认得出它（见 WorldScene 的层混合自检）。
    /// </summary>
    public static bool IsScreen(Material? material) =>
        material is ShaderMaterial shader && shader.Shader is not null && shader.Shader == _shader;
}
