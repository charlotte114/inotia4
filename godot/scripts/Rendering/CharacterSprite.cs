using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Content;

namespace InotiaStory.Rendering;

/// <summary>
/// 把内容里的「横向片带」还原成 Godot 动画。
///
/// 一个片段就是一张 PNG：从左到右排着 N 帧，每帧同样大小。这里把每帧切成
/// AtlasTexture 注册成一条动画，播放速率用内容里的 <c>frameRate</c>。
///
/// 锚点：内容存的是比例（<c>originX</c>/<c>originY</c>），乘上帧尺寸得到脚点在帧里的位置。
/// 节点位置代表脚点，所以绘制时要减去这段偏移。
/// </summary>
public static class CharacterSprite
{
    public static AnimatedSprite2D Create(
        ActorDefinition actor, TextureLease textures, string initialAnimation = "idle-south", bool placementFlip = false)
    {
        var frames = new SpriteFrames();
        if (frames.HasAnimation("default")) frames.RemoveAnimation("default");

        foreach (var (name, clip) in actor.Clips)
        {
            if (clip.Layers.Length == 0 || clip.Frames <= 0 || clip.FrameWidth <= 0 || clip.FrameHeight <= 0)
                continue;

            // 目前只取第一层。多层片段用于叠加衣物或武器，等内容真用到再接。
            var sheet = textures.Texture(clip.Layers[0].File);
            frames.AddAnimation(name);
            frames.SetAnimationSpeed(name, clip.FrameRate);

            for (var index = 0; index < clip.Frames; index++)
            {
                var frame = new AtlasTexture
                {
                    Atlas = sheet,
                    Region = new Rect2(index * clip.FrameWidth, 0, clip.FrameWidth, clip.FrameHeight),
                };
                frames.AddFrame(name, frame);
            }
        }

        var sprite = new AnimatedSprite2D
        {
            SpriteFrames = frames,
            Centered = false,
        };

        var animation = frames.HasAnimation(initialAnimation)
            ? initialAnimation
            : FirstAnimation(actor);
        if (animation is not null)
        {
            sprite.Animation = animation;
            ApplyFrame(actor, sprite, placementFlip);
        }

        // 片段之间帧尺寸不同（待机 51×43、行走 37×44），换片段必须重算偏移；
        // 朝向也在这里定——朝东的片段是朝西图的镜像，漏了它人会背对行进方向走。
        sprite.AnimationChanged += () => ApplyFrame(actor, sprite, placementFlip);

        return sprite;
    }

    private static void ApplyFrame(ActorDefinition actor, AnimatedSprite2D sprite, bool placementFlip)
    {
        if (!actor.Clips.TryGetValue(sprite.Animation.ToString(), out var clip)) return;

        sprite.Offset = FootOffset(clip);
        sprite.FlipH = actor.IsMirrored(clip, placementFlip);
    }

    /// <summary>片段名到脚点偏移：把锚点从帧左上角挪到节点原点。</summary>
    public static Vector2 FootOffset(ActorDefinition actor, string animation) =>
        actor.Clips.TryGetValue(animation, out var clip) ? FootOffset(clip) : Vector2.Zero;

    private static Vector2 FootOffset(ActorClip clip) =>
        new(-clip.OriginX * clip.FrameWidth, -clip.OriginY * clip.FrameHeight);

    private static string? FirstAnimation(ActorDefinition actor)
    {
        foreach (var name in actor.Clips.Keys) return name;
        return null;
    }
}
