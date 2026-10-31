using Godot;
using InotiaStory.Domain.Story;

namespace InotiaStory.Rendering;

/// <summary>
/// 剧情的地图效果（原版命令 <c>0x32</c>／<c>0x33</c> 写 <c>MAP_nBaseEffect</c>）：
/// 打开之后每帧把世界层包进 <c>GRP_AddColorTone(2,0)</c>，按 BT.601 亮度重新着色。
///
/// 原版是逐像素式 <c>L = (77R + 151G + 28B) &gt;&gt; 8</c>、<c>R' = B' = 230L &gt;&gt; 8</c>、
/// <c>G' = 220L &gt;&gt; 8</c>；<c>src/domain/story-performance.ts</c> 的 <c>mapEffectTone</c>
/// 把它展开成 4×5 颜色矩阵。这里用同一个矩阵写成 <see cref="CanvasItemMaterial"/> 的着色器，
/// 所以两种实现的画面是同一条式子算出来的，不是「看起来差不多」。
///
/// 原版这个开关**不随切图复位**，只在剧情结束时随舞台一起消失；这里的开关状态由
/// <see cref="Enabled"/> 持有，舞台释放时一并丢掉。
/// </summary>
public static class MapEffectTone
{
    /// <summary>开关是否打开（原版 <c>MAP_nBaseEffect</c>）。</summary>
    public static bool Enabled { get; private set; }

    /// <summary>把开关记下来。返回是否需要重新挂材质。</summary>
    public static bool SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return false;
        Enabled = enabled;
        return true;
    }

    /// <summary>舞台释放时清掉（原版随舞台相机一起消失）。</summary>
    public static void Reset() => Enabled = false;

    /// <summary>
    /// 4×5 行主序的颜色矩阵，逐项来自 <c>mapEffectTone</c>：
    /// 三行系数都是同一组（R'=B'=230L、G'=220L 的展开），第四行是恒等 alpha。
    /// </summary>
    private static readonly float[] Matrix =
    [
        17710f / 65536f, 34730f / 65536f, 6440f / 65536f, 0f, 0f,
        16940f / 65536f, 33220f / 65536f, 6160f / 65536f, 0f, 0f,
        17710f / 65536f, 34730f / 65536f, 6440f / 65536f, 0f, 0f,
        0f, 0f, 0f, 1f, 0f,
    ];

    /// <summary>
    /// 造一份开着地图效果的材质。矩阵按行写进着色器常量，与上面的表逐项对应。
    /// </summary>
    public static ShaderMaterial CreateMaterial()
    {
        var shader = new Shader
        {
            Code = ShaderCode,
        };

        var material = new ShaderMaterial { Shader = shader };
        // 三行输出系数：红／绿／蓝各一行，取矩阵前三列。
        material.SetShaderParameter("row_r", new Vector3(Matrix[0], Matrix[1], Matrix[2]));
        material.SetShaderParameter("row_g", new Vector3(Matrix[5], Matrix[6], Matrix[7]));
        material.SetShaderParameter("row_b", new Vector3(Matrix[10], Matrix[11], Matrix[12]));
        return material;
    }

    /// <summary>
    /// 逐像素乘同一组系数。Godot 的 canvas_item 着色器拿到的 <c>COLOR</c> 已是乘过顶点色的
    /// 纹理采样，所以这里直接按矩阵重算 RGB，alpha 原样透传（矩阵第四行是 [0,0,0,1,0]）。
    /// </summary>
    private const string ShaderCode = """
shader_type canvas_item;

uniform vec3 row_r;
uniform vec3 row_g;
uniform vec3 row_b;

void fragment() {
    vec3 source = COLOR.rgb;
    COLOR.rgb = vec3(dot(source, row_r), dot(source, row_g), dot(source, row_b));
}
""";
}
