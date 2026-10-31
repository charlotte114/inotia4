using InotiaStory.Domain.Content;

namespace InotiaStory.Domain.Effects;

/// <summary>
/// 一层的绘制方式：按某种混合方式直接画，还是按整条原版滤镜链读背景合成。
/// 对应 <c>src/rendering/effect-colors.ts</c> 的 <c>LayerDraw</c>。
/// </summary>
public sealed record LayerDraw(string Kind, string? Blend, string[] Operations)
{
    public bool IsBackdrop => Kind == "backdrop";
}

/// <summary>
/// 特效颜色与混合的公共判断：每层该按哪种方式画、哪些运算必须读背景。
/// 逐条照搬 <c>src/rendering/effect-colors.ts</c>。
///
/// 原版给一帧挂一串滤镜，滤镜按顺序作用在「背景通道」和「源通道」上，透明度是链末的最后一步。
/// 这里不碰引擎，渲染器与内容校验共用同一份判断。
/// </summary>
public static class EffectColors
{
    /// <summary>运行时支持的导出契约版本，与 <c>work/tools/game_content/effects.py</c> 同值。</summary>
    public const int FormatVersion = 1;

    /// <summary>原版滤镜运算名，按 <c>SNASYS_ApplyFrameFilter</c> 的位序排列。</summary>
    public static readonly string[] Operations =
        ["multiply", "add", "screen", "hard-light", "color-dodge", "overlay"];

    /// <summary>能直接混合的绘制方式，对应普通／正片叠底／滤色／相加。</summary>
    public static readonly string[] DirectBlends = [EffectBlends.Normal, EffectBlends.Multiply, EffectBlends.Screen, EffectBlends.Add];

    /// <summary>
    /// <c>backdrop</c> 层在没有背景合成路径时用的混合方式。
    ///
    /// 原版这两个运算按背景截顶或按背景分支，离线折不出精确的两层编码；读背景的合成
    /// 还没接通，所以先按最接近的相加画，颜色偏亮的部分记为差异。
    /// </summary>
    public static string BackdropApproximation(string[] operations) =>
        operations.Contains("multiply") ? EffectBlends.Multiply : EffectBlends.Add;

    /// <summary>一层的绘制方式；<c>backdrop</c> 层带上它的整条原版滤镜链。</summary>
    public static LayerDraw LayerDrawOf(EffectLayer layer)
    {
        if (layer.Blend != EffectBlends.Backdrop)
            return new LayerDraw("blend", layer.Blend, []);

        if (layer.Operations.Length == 0)
            throw new InvalidOperationException($"backdrop 层没有可作用的运算：{layer.Key}");

        return new LayerDraw("backdrop", null, layer.Operations);
    }

    /// <summary>一层是否能画：契约版本、运算名和绘制方式都要认得出。返回问题描述，<c>null</c> 表示可以画。</summary>
    public static string? LayerProblem(EffectClip clip, EffectLayer layer)
    {
        if (clip.Version != FormatVersion)
            return $"特效契约版本不匹配：{layer.Key} 是 {clip.Version}，运行时支持 {FormatVersion}";

        foreach (var operation in layer.Operations)
            if (!Operations.Contains(operation))
                return $"未核实的颜色运算：{layer.Key} {operation}";

        if (layer.Blend == EffectBlends.Backdrop)
            return layer.Operations.Length > 0 ? null : $"backdrop 层没有可作用的运算：{layer.Key}";

        return DirectBlends.Contains(layer.Blend) ? null : $"未核实的绘制方式：{layer.Key} {layer.Blend}";
    }

    /// <summary>一份内容里的全部特效是否能画；问题逐条列出，供校验器与启动检查使用。</summary>
    public static List<string> Problems(IReadOnlyDictionary<string, StoryEffectEntry> effects)
    {
        var problems = new List<string>();
        foreach (var (name, effect) in effects)
        foreach (var clip in effect.Clips.Values)
        foreach (var layer in clip.Layers)
        {
            var problem = LayerProblem(clip, layer);
            if (problem is not null) problems.Add($"{name}: {problem}");
        }

        return problems;
    }
}
