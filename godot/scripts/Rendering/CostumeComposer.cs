using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Content;

namespace InotiaStory.Rendering;

/// <summary>合成出来的一条外观片段：贴图与片段定义。</summary>
public sealed record ComposedClip(Texture2D Texture, string TextureKey, ActorClip Clip);

/// <summary>
/// 把换装部件逐帧贴成一条外观片带（对应原版 <c>src/rendering/wardrobe.ts</c> 的 <c>compose</c>）。
///
/// 原版用 Phaser 的动态纹理（<c>addDynamicTexture</c> + <c>stamp</c>）把每个部件
/// 盖到一张大画布上，再把这一串画布当成人物片段的贴图。
/// Godot 这边没有动态纹理，就在 CPU 上合成：先按部件角点算包围盒，
/// 再逐像素反变换取样（最近邻，与原版 <c>pixelArt: true</c> 的纹理过滤一致）。
///
/// 变换次序与原版的 <c>stamp</c> 一致：先平移到部件位置、再旋转、最后缩放；
/// 部件按自己的锚点（<c>anchorX</c>／<c>anchorY</c>）对齐，而不是按贴图中心。
/// </summary>
public static class CostumeComposer
{
    /// <summary>
    /// 合成一个动作。<paramref name="atlas"/> 按图集键取原始像素（键是
    /// <c>wardrobe.textures</c> 里的 key），取不到就跳过这个部件。
    /// </summary>
    public static ComposedClip? Compose(WardrobeCatalog catalog, CostumeRecipe recipe, string poseId,
        Func<string, Image?> atlas, string textureKey)
    {
        if (!catalog.Poses.TryGetValue(poseId, out var pose)) return null;

        CostumePiece? Source(CostumePart part)
        {
            if (!recipe.Variants.TryGetValue(part.Part, out var variant)) return null;
            if (!catalog.Variants.TryGetValue(variant, out var pieces)) return null;
            if (part.Piece < 0 || part.Piece >= pieces.Count) return null;
            var key = pieces[part.Piece];
            if (key is null) return null;
            return catalog.Sprites.GetValueOrDefault(key);
        }

        // 一、包围盒：所有帧的所有部件角点映射后的最小矩形（原版同一算法）。
        var points = new List<(float X, float Y)>();
        foreach (var frame in pose.Frames)
        foreach (var part in frame)
        {
            var piece = Source(part);
            if (piece is null) continue;
            var angle = part.Angle * MathF.PI / 180f;
            var cos = MathF.Cos(angle);
            var sin = MathF.Sin(angle);
            foreach (var (px, py) in Corners(piece))
            {
                var u = (px - piece.AnchorX) * part.ScaleX;
                var v = (py - piece.AnchorY) * part.ScaleY;
                points.Add((part.X + u * cos - v * sin, part.Y + u * sin + v * cos));
            }
        }

        if (points.Count == 0) points.Add((0f, 0f));

        var left = MathF.Floor(Min(points, p => p.X)) - 1f;
        var top = MathF.Floor(Min(points, p => p.Y)) - 1f;
        // 原版是 `ceil(max) - left + 1`：包围盒右／下边也算进一列一行（多出的那一列通常是空的，
        // 但公式少算这一格会让片带比原始素材窄一号，锚点比例跟着偏）。
        var width = MathF.Ceiling(Max(points, p => p.X)) - left + 1f;
        var height = MathF.Ceiling(Max(points, p => p.Y)) - top + 1f;
        if (width <= 0f || height <= 0f) return null;

        var frameWidth = (int)width;
        var frameHeight = (int)height;
        var frameCount = pose.Frames.Count;
        if (frameCount <= 0) return null;

        // 二、逐帧合成，再横向排成一条片带（与原版的动态纹理同一套帧序）。
        var strip = new byte[frameWidth * frameCount * frameHeight * 4];
        var atlases = new Dictionary<string, AtlasPixels>();

        for (var index = 0; index < frameCount; index++)
        {
            var frame = new byte[frameWidth * frameHeight * 4];
            foreach (var part in pose.Frames[index])
            {
                var piece = Source(part);
                if (piece is null) continue;

                if (!atlases.TryGetValue(piece.Texture, out var pixels))
                {
                    var image = atlas(piece.Texture);
                    if (image is null) continue;
                    pixels = new AtlasPixels(image.GetData(), image.GetWidth(), image.GetHeight());
                    atlases[piece.Texture] = pixels;
                }

                Stamp(frame, frameWidth, frameHeight, pixels, piece, part, left, top);
            }

            // 把这一帧搬到片带上的第 index 格。
            for (var y = 0; y < frameHeight; y++)
            {
                var source = y * frameWidth * 4;
                var destination = (y * frameWidth * frameCount + index * frameWidth) * 4;
                Array.Copy(frame, source, strip, destination, frameWidth * 4);
            }
        }

        var image2 = Image.CreateFromData(frameWidth * frameCount, frameHeight, false, Image.Format.Rgba8, strip);
        var texture = ImageTexture.CreateFromImage(image2);

        var clip = new ActorClip
        {
            FrameWidth = frameWidth,
            FrameHeight = frameHeight,
            Frames = frameCount,
            // 片段的锚点是「人物原点落在这一帧的哪个位置」：合成时整体挪了 (-left, -top)。
            OriginX = -left / width,
            OriginY = -top / height,
            FrameRate = pose.FrameRate,
            MirrorX = pose.MirrorX,
            Layers = [new ActorClipLayer { Key = textureKey, File = string.Empty, Blend = "normal" }],
        };

        return new ComposedClip(texture, textureKey, clip);
    }

    /// <summary>部件的四个角（部件自己的像素坐标）。</summary>
    private static (float X, float Y)[] Corners(CostumePiece piece) =>
    [
        (0f, 0f),
        (piece.Width, 0f),
        (0f, piece.Height),
        (piece.Width, piece.Height),
    ];

    private static float Min(List<(float X, float Y)> points, Func<(float X, float Y), float> pick)
    {
        var value = float.MaxValue;
        foreach (var point in points) value = MathF.Min(value, pick(point));
        return value;
    }

    private static float Max(List<(float X, float Y)> points, Func<(float X, float Y), float> pick)
    {
        var value = float.MinValue;
        foreach (var point in points) value = MathF.Max(value, pick(point));
        return value;
    }

    /// <summary>
    /// 把一个部件盖到帧上。逐像素反变换取样：
    /// 画面坐标 → 部件像素坐标，再用最近邻取原图（像素画，不做平滑）。
    /// </summary>
    private static void Stamp(byte[] frame, int frameWidth, int frameHeight, AtlasPixels atlas,
        CostumePiece piece, CostumePart part, float left, float top)
    {
        var angle = part.Angle * MathF.PI / 180f;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        var scaleX = part.ScaleX;
        var scaleY = part.ScaleY;
        if (MathF.Abs(scaleX) < 0.0001f || MathF.Abs(scaleY) < 0.0001f) return;
        if (part.Alpha <= 0f) return;

        // 目标范围：部件四角映射到画面坐标后的最小矩形。
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var (px, py) in Corners(piece))
        {
            var u = (px - piece.AnchorX) * scaleX;
            var v = (py - piece.AnchorY) * scaleY;
            var fx = part.X + u * cos - v * sin - left;
            var fy = part.Y + u * sin + v * cos - top;
            minX = MathF.Min(minX, fx);
            maxX = MathF.Max(maxX, fx);
            minY = MathF.Min(minY, fy);
            maxY = MathF.Max(maxY, fy);
        }

        var x0 = Math.Max(0, (int)MathF.Floor(minX));
        var x1 = Math.Min(frameWidth - 1, (int)MathF.Ceiling(maxX));
        var y0 = Math.Max(0, (int)MathF.Floor(minY));
        var y1 = Math.Min(frameHeight - 1, (int)MathF.Ceiling(maxY));
        if (x1 < x0 || y1 < y0) return;

        for (var dy = y0; dy <= y1; dy++)
        for (var dx = x0; dx <= x1; dx++)
        {
            // 反变换：画面坐标 → 部件像素坐标。
            var fx = dx + left - part.X;
            var fy = dy + top - part.Y;
            var u = (fx * cos + fy * sin) / scaleX;
            var v = (-fx * sin + fy * cos) / scaleY;
            var px = piece.AnchorX + u;
            var py = piece.AnchorY + v;

            var alpha = atlas.Sample(piece.X + px, piece.Y + py, out var r, out var g, out var b);
            if (alpha <= 0f) continue;
            alpha *= part.Alpha;
            if (alpha <= 0f) continue;

            // source-over 合成。
            var index = (dy * frameWidth + dx) * 4;
            var destinationAlpha = frame[index + 3] / 255f;
            var outAlpha = alpha + destinationAlpha * (1f - alpha);
            if (outAlpha <= 0f) continue;

            frame[index] = Mix(frame[index] / 255f, r, alpha, destinationAlpha, outAlpha);
            frame[index + 1] = Mix(frame[index + 1] / 255f, g, alpha, destinationAlpha, outAlpha);
            frame[index + 2] = Mix(frame[index + 2] / 255f, b, alpha, destinationAlpha, outAlpha);
            frame[index + 3] = (byte)Math.Clamp((int)MathF.Round(outAlpha * 255f), 0, 255);
        }
    }

    /// <summary>source-over 之后每个通道的取值。</summary>
    private static byte Mix(float destination, float source, float alpha, float destinationAlpha, float outAlpha)
    {
        var value = (source * alpha + destination * destinationAlpha * (1f - alpha)) / outAlpha;
        return (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
    }

    /// <summary>图集的原始像素（只读）。</summary>
    private sealed record AtlasPixels(byte[] Data, int Width, int Height)
    {
        /// <summary>
        /// 最近邻取样。
        ///
        /// 原版游戏开着 <c>pixelArt: true</c>（Phaser 会据此把画布纹理过滤设成 NEAREST，
        /// 并且关掉 <c>imageSmoothing</c>），动态纹理的 <c>stamp</c> 落笔同样是最近邻；
        /// 再加上换装数据里的变换只有整数平移、±1 翻转与 90° 步进的旋转，每个目标像素都
        /// 恰好对得上一个源像素——这里若做双线性插值，正好落在两格中间，等于给整张人物
        /// 糊了一层 50/50 混色（实测待机首帧 244 个半透明像素，原始素材是 0 个）。
        ///
        /// 另外按最近邻取单个像素，也天然不会把图集透明区的色键绿 (33,146,33,0) 平均进边缘。
        /// </summary>
        public float Sample(float x, float y, out float r, out float g, out float b)
        {
            // 传进来的是像素索引坐标（整数即格子中心），最近邻就是四舍五入。
            var sx = (int)MathF.Floor(x + 0.5f);
            var sy = (int)MathF.Floor(y + 0.5f);

            r = 0f;
            g = 0f;
            b = 0f;
            if (sx < 0 || sy < 0 || sx >= Width || sy >= Height) return 0f;

            var index = (sy * Width + sx) * 4;
            var alpha = Data[index + 3] / 255f;
            if (alpha <= 0f) return 0f;

            r = Data[index] / 255f;
            g = Data[index + 1] / 255f;
            b = Data[index + 2] / 255f;
            return alpha;
        }
    }
}
