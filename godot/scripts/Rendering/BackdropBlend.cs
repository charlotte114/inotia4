using Godot;
using InotiaStory.Domain.Effects;

namespace InotiaStory.Rendering;

/// <summary>
/// <c>backdrop</c> 特效层的读屏着色器：按原版滤镜链逐项作用在背景与源上，
/// 透明度留到链末（结果与背景按源 alpha 插值）。
///
/// 原版给一帧挂一串滤镜（<c>SNASYS_ApplyFrameFilter</c>），运算按背景像素本身算——
/// 离线导出折不成「系数×背景＋亮度」的层都标成 <c>backdrop</c>。TS 侧因为 WebGL
/// 读背景要额外通道，按最接近的加法／正片叠底近似（findings/56）；Godot 有
/// <c>hint_screen_texture</c>，这里直接把链算准。内容里 230 个 backdrop 层只有两种链：
/// <c>[add]</c>（206 个）与 <c>[color-dodge]</c>（24 个），着色器按序号选公式，
/// 出现别的链时调用方退回加法近似并留警告。
///
/// 写法要点与 <see cref="ScreenBlend"/> 相同：输出 alpha 恒 1、颜色已按源 alpha
/// 与背景插值，源透明处原样透出；同帧多层读到同一份背景快照。
/// </summary>
public static class BackdropBlend
{
    /// <summary>运算序号：0 = 整链只有 add，1 = 整链只有 color-dodge。</summary>
    public const int OpAdd = 0;
    public const int OpColorDodge = 1;

    /// <summary>链里只有一种运算时返回它的序号；否则返回 null（调用方退回近似）。</summary>
    public static int? OperationOf(string[] operations) => operations.Length switch
    {
        1 when operations[0] == "add" => OpAdd,
        1 when operations[0] == "color-dodge" => OpColorDodge,
        _ => null,
    };

    /// <summary>整份着色器源码；占位符在声明处就地替换成真实序号。</summary>
    public static readonly string Code = """
    shader_type canvas_item;

    __SAMPLER__

    uniform int op = __OP_ADD__;

    void fragment() {
        // 片元里的 COLOR 已经是「贴图 × 顶点色（含 modulate）」，别再乘一次 TEXTURE。
        vec4 source = COLOR;
        vec3 backdrop = texture(screen_texture, SCREEN_UV).rgb;
        vec3 lit;
        if (op == __OP_DODGE__) {
            // 颜色减淡：d / (1 − s)，s 打满直接白；结果按通道夹进 [0,1]。
            lit = clamp(backdrop / max(1.0 - source.rgb, vec3(1e-4)), vec3(0.0), vec3(1.0));
            lit = mix(lit, vec3(1.0), step(vec3(0.999), source.rgb));
        } else {
            // 颜色减淡之外的链先只接 add：d + s 按通道夹顶。
            lit = clamp(backdrop + source.rgb, vec3(0.0), vec3(1.0));
        }
        // 透明度是链末的最后一步：链结果与背景按源 alpha 插值（等价硬件 alpha-over）。
        COLOR = vec4(mix(backdrop, lit, source.a), 1.0);
    }
    """
        .Replace("__SAMPLER__", ScreenBlend.Sampler)
        .Replace("__OP_ADD__", OpAdd.ToString())
        .Replace("__OP_DODGE__", OpColorDodge.ToString());

    private static Shader? _shader;

    /// <summary>backdrop 材质：同一条着色器、各层各设自己的运算序号。</summary>
    public static ShaderMaterial Material(int operation) =>
        new() { Shader = _shader ??= new Shader { Code = Code }, RenderPriority = 0 };

    /// <summary>返回带运算序号的材质；链认不出时退回加法近似（原版 TS 的口径）。</summary>
    public static Material? For(string[] operations)
    {
        if (OperationOf(operations) is not { } op)
        {
            GD.PushWarning($"[effect] backdrop 链没有专用着色器，退回近似：{string.Join("/", operations)}");
            return BlendMaterials.For(EffectColors.BackdropApproximation(operations));
        }
        var material = Material(op);
        material.SetShaderParameter("op", op);
        return material;
    }

    /// <summary>这份材质是不是 backdrop 那份（自检按材质断言时用）。</summary>
    public static bool IsBackdrop(Material? material) =>
        material is ShaderMaterial shader && shader.Shader is not null && shader.Shader == _shader;
}
