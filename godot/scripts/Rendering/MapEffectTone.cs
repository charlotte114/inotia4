using Godot;
using Inotia4.Domain.Story;

namespace Inotia4.Rendering;

/// <summary>
/// 剧情的地图效果（<c>map-effect</c> 演出动作打开的那个开关）：
/// 打开之后每帧把世界层重新着色一遍，按 BT.601 亮度把画面压成一组灰蓝色调。
///
/// 做法是逐像素先求亮度 <c>L = (77R + 151G + 28B) &gt;&gt; 8</c>，再令
/// <c>R' = B' = 230L &gt;&gt; 8</c>、<c>G' = 220L &gt;&gt; 8</c>；把这组式子展开成 4×5 颜色矩阵后，
/// 用 <see cref="CanvasItemMaterial"/> 的着色器实现，<see cref="Enabled"/> 为真时挂上。
/// 矩阵与逐像素式子逐项等价，画面是同一条式子算出来的，不是「看起来差不多」。
///
/// 这个开关**不随切图复位**，只在剧情结束时随舞台一起消失；这里的开关状态由
/// <see cref="Enabled"/> 持有，舞台释放时一并丢掉。
/// </summary>
public static class MapEffectTone
{
    /// <summary>开关是否打开。</summary>
    public static bool Enabled { get; private set; }

    /// <summary>把开关记下来。返回是否需要重新挂材质。</summary>
    public static bool SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return false;
        Enabled = enabled;
        return true;
    }

    /// <summary>舞台释放时清掉（这个开关只在一次剧情演出里有效）。</summary>
    public static void Reset() => Enabled = false;

    /// <summary>
    /// 4×5 行主序的颜色矩阵，逐项来自上面那组亮度和系数：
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
