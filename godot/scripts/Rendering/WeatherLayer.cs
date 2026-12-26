using Godot;
using Inotia4.Application;
using Inotia4.Domain.Content;
using Inotia4.Domain.Ui;

namespace Inotia4.Rendering;

public static class WeatherLayer
{
    // i_efx 的光束用颜色减淡，薄雾用叠加。读取顶盖画完后的背景，透明处不写像素。
    private static readonly Shader Lighting = new()
    {
        Code = """
            shader_type canvas_item;
            uniform sampler2D backdrop : hint_screen_texture, repeat_disable, filter_nearest;
            uniform bool overlay;
            void fragment() {
                vec4 src = COLOR;
                if (src.a <= 0.001) discard;
                vec3 bg = texture(backdrop, SCREEN_UV).rgb;
                vec3 lit = min(vec3(1.0), bg / max(vec3(0.001), 1.0 - src.rgb));
                if (overlay) {
                    lit = mix(2.0 * bg * src.rgb, 1.0 - 2.0 * (1.0 - bg) * (1.0 - src.rgb), step(vec3(0.5), bg));
                }
                COLOR = vec4(mix(bg, lit, src.a), 1.0);
            }
            """,
    };

    public static void Mount(MapDefinition map, Node2D parent, TextureLease textures, DisplaySettings display)
    {
        if (map.Weather.Length == 0) return;
        var layer = new Node2D { Name = "Weather", ZIndex = 1001 };
        parent.AddChild(layer);
        layer.AddChild(new BackBufferCopy { CopyMode = BackBufferCopy.CopyModeEnum.Viewport });
        foreach (var point in map.Weather)
        {
            var sprite = new Sprite2D
            {
                Texture = textures.Texture(point.Texture),
                Position = new Vector2(point.X, point.Y),
                Material = MaterialFor(point.Kind),
            };
            layer.AddChild(sprite);
            if (point.Kind is "drifting-light" or "cloud")
            {
                // WEATHERSYSTEM_Process 每个 60 毫秒的逻辑帧走一像素，越过边界 50 像素后绕回。
                var left = point.X >= map.Width / 2;
                var start = left ? map.Width + 50 : -50;
                var end = left ? -50 : map.Width + 50;
                var drift = sprite.CreateTween().SetLoops();
                drift.TweenProperty(sprite, "position:x", end, (map.Width + 100) * .06).From(start);
                drift.CustomStep(System.Math.Abs(point.X - start) * .06);
            }
            else if (point.Kind == "shimmer")
            {
                var pulse = sprite.CreateTween().SetLoops();
                pulse.TweenProperty(sprite, "modulate:a", .9f, .06);
                pulse.TweenProperty(sprite, "modulate:a", 1f, .06);
            }
        }
        void Apply(bool enabled)
        {
            layer.Visible = enabled;
            layer.ProcessMode = enabled ? Node.ProcessModeEnum.Inherit : Node.ProcessModeEnum.Disabled;
        }
        Apply(display.Weather);
        display.WeatherChanged += Apply;
        layer.TreeExiting += () => display.WeatherChanged -= Apply;
    }

    private static Material? MaterialFor(string kind)
    {
        if (kind is "sunbeam" or "shimmer" or "haze")
        {
            var mat = new ShaderMaterial { Shader = Lighting };
            mat.SetShaderParameter("overlay", kind == "haze");
            return mat;
        }
        return BlendMaterials.For(kind switch { "cloud" => "multiply", "glow" => "add", _ => "screen" });
    }
}
