using System;
using Godot;

namespace InotiaStory.Rendering;

/// <summary>
/// 混合方式到 Godot 材质的映射（原版 <c>src/rendering/blend-modes.ts</c> 的 <c>blendModeOf</c>）。
///
/// 原版把人物图层、场景物件与特效都交给同一张表：
/// <c>normal</c>／<c>multiply</c>／<c>screen</c>／<c>add</c> 各对应一个 Phaser 混合模式，
/// <c>color-dodge</c> 没有对应，原版直接报错（它走各自的合成路径）。
///
/// Godot 的 <see cref="CanvasItemMaterial"/> 有 <c>Add</c> 与 <c>Mul</c>，但没有 <c>Screen</c>。
/// <c>screen</c> 走 <see cref="ScreenBlend"/> 那支读屏着色器（公式与原版硬件混合一致）；
/// 之前按叠加近似，亮区会糊成一片白——内容里 759 处用它，火把光晕与技能特效最明显。
///
/// <c>color-dodge</c> 仍然按原版报错：不能悄悄画成普通混合。
/// </summary>
public static class BlendMaterials
{
    /// <summary>
    /// 按混合名取材质。<c>normal</c> 返回 <c>null</c>（走默认画法），
    /// <c>color-dodge</c> 直接抛错（原版 <c>blendModeOf</c> 的口径）。
    /// </summary>
    public static Material? For(string blend) => blend switch
    {
        "normal" => null,
        "add" => new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
        "multiply" => new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Mul },
        // Godot 没有内置的 screen 混合，用读屏着色器按 1-(1-d)(1-s) 算（见 ScreenBlend）。
        "screen" => ScreenBlend.Material(),
        "color-dodge" => throw new InvalidOperationException($"颜色混合模式没有 Godot 对应：{blend}"),
        _ => null,
    };
}
