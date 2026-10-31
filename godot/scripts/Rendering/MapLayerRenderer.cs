using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Content;

namespace InotiaStory.Rendering;

/// <summary>
/// 静态地图的三层：地面、景物、顶盖。对应原项目的 <c>rendering/map-layers.ts</c>。
///
/// 层次关系是固定的：
/// <list type="bullet">
/// <item>地面整图垫在最底下，永远不参与前后排序；</item>
/// <item>景物和人物放在同一个按 Y 排序的节点里，谁脚点更靠下谁画在上面；</item>
/// <item>顶盖（树冠、屋檐）盖住所有人物，营造「走到树下」的效果。</item>
/// </list>
/// </summary>
public static class MapLayerRenderer
{
    /// <summary>地面沉到这个层级，低于任何景物和人物。</summary>
    private const int GroundZIndex = -1000;

    /// <summary>顶盖升到这个层级，高于任何景物和人物。</summary>
    private const int CanopyZIndex = 1000;

    /// <summary>
    /// 建好三层并挂到 <paramref name="parent"/> 上，返回需要继续塞人物和景物的排序节点。
    /// 所有贴图都从 <paramref name="textures"/> 租用，父节点释放时由调用方归还。
    /// </summary>
    public static Node2D Build(
        MapDefinition map, IReadOnlyDictionary<string, string> propFiles, TextureLease textures, Node2D parent)
    {
        // 先取像素再取贴图：颜色减淡要拿地面原图逐像素合成，顺序反了会解码两次。
        var groundImage = textures.Image(map.Ground);

        var ground = new Sprite2D
        {
            Name = "Ground",
            Texture = textures.Texture(map.Ground),
            Centered = false,
            ZIndex = GroundZIndex,
        };
        parent.AddChild(ground);

        var entities = new Node2D { Name = "Entities", YSortEnabled = true };
        parent.AddChild(entities);

        var missing = new HashSet<string>();

        foreach (var feature in map.Features)
        {
            if (!propFiles.TryGetValue(feature.Texture, out var file))
            {
                if (missing.Add(feature.Texture))
                    GD.PushWarning($"景物 {feature.Texture} 不在 world.json 的 props 清单里，已跳过。");
                continue;
            }

            entities.AddChild(CreateFeature(feature, file, textures, groundImage));
        }

        var canopy = new Sprite2D
        {
            Name = "Canopy",
            Texture = textures.Texture(map.Canopy),
            Centered = false,
            ZIndex = CanopyZIndex,
        };
        parent.AddChild(canopy);

        return entities;
    }

    private static Sprite2D CreateFeature(
        MapFeature feature, string propFile, TextureLease textures, Image groundImage)
    {
        var left = feature.X - (feature.Flip ? feature.Width - feature.OffsetX : feature.OffsetX);

        // 节点的 Y 取景物底边，交给按 Y 排序去决定前后；实际画到哪里由偏移补偿。
        var sprite = new Sprite2D
        {
            Centered = false,
            Position = new Vector2(left, feature.Y),
            Offset = new Vector2(0f, -feature.OffsetY),
        };

        if (feature.Blend == "color-dodge")
        {
            var propImage = textures.Image(propFile);
            var width = Math.Max(1, (int)MathF.Round(feature.Width));
            sprite.Texture = DodgeComposer.Compose(
                groundImage, propImage, (int)left, (int)(feature.Y - feature.OffsetY),
                width, propImage.GetHeight(), feature.Flip);
            return sprite;
        }

        sprite.Texture = textures.Texture(propFile);
        sprite.FlipH = feature.Flip;
        ApplyBlend(sprite, feature.Blend);
        return sprite;
    }

    private static void ApplyBlend(Sprite2D sprite, string blend)
    {
        switch (blend)
        {
            case "normal":
                return;
            case "add":
                sprite.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
                return;
            case "multiply":
                sprite.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Mul };
                return;
            default:
                // 不静默画成普通叠加：说清楚哪一项还没接，免得以为效果已经对了。
                GD.PushWarning($"混合模式 {blend} 还没有 Godot 对应实现，暂按普通叠加绘制。");
                return;
        }
    }
}
