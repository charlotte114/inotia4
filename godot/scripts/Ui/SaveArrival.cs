using Godot;
using Inotia4.Application;
using Inotia4.Domain;

namespace Inotia4.Ui;

/// <summary>选档页和读档页各自持有画面，交接时复用已载入的同一张贴图。</summary>
internal sealed record SaveArrival(SaveSummary Summary, TextureCache Art)
{
    internal string Caption => $"{Summary.ClassName}   ·   Lv. {Summary.Level}";

    // 保持原画比例。特别宽的横屏将天空和远景往上收，给底部地名留出暗部。
    // 两层余烬按整格移动，交接场景时保留运动相位。
    private const string LandscapeShader = """
        shader_type canvas_item;
        uniform float menu = 0.0;

        float embers(vec2 p, float t) {
            p += vec2(0.12,0.26) * t;
            vec2 cell = floor(p);
            vec2 seed = fract(sin(vec2(dot(cell,vec2(12.7,31.1)),dot(cell,vec2(47.5,22.3)))) * 1375.83);
            vec2 q = fract(p) - (0.22 + 0.56 * seed);
            q.x += 0.11 * sin(t*1.8 + seed.y*25.0);
            float spark = 1.0 - step(0.5/32.0, max(abs(q.x),abs(q.y)));
            float glow = 0.5 + 0.5 * sin(t*2.4 + seed.x*40.0);
            return spark * floor(glow * 4.0) / 4.0;
        }

        void fragment() {
            vec2 screen = 1.0 / SCREEN_PIXEL_SIZE;
            float ratio = screen.x / screen.y * TEXTURE_PIXEL_SIZE.x / TEXTURE_PIXEL_SIZE.y;
            vec2 span = min(vec2(1.0),vec2(ratio,1.0/ratio));
            vec2 uv = (UV - vec2(0.5,0.42)) * span + vec2(0.5,0.42);
            vec3 scene = texture(TEXTURE,uv).rgb;
            vec2 sun = (uv - vec2(0.48,0.333)) * vec2(1.78,1.0);
            float beam = sin(49.0 * (sun.x + sun.y * 0.83) + 0.52 * TIME);
            float light = exp(-length(sun)*5.0) * (0.085 + 0.025*beam + 0.02*sin(TIME*1.8));
            scene += vec3(1.0,0.69,0.23) * light;
            float shade = menu * 0.67 * smoothstep(0.23,0.68,UV.x);
            shade += (1.0 - shade) * 0.87 * smoothstep(0.56,0.94,UV.y);
            scene = mix(scene,vec3(0.017,0.026,0.049),shade);
            float pixel = max(1.0,round(screen.y / 216.0));
            vec2 p = UV * screen;
            float sparks = embers(floor(p / pixel) / 32.0,TIME)
                + 0.54*embers(floor(p / max(1.0,pixel-1.0)) / 32.0,TIME*0.74);
            scene += vec3(1.0,0.60,0.15) * sparks * smoothstep(0.39,0.75,UV.y)
                * (1.0 - smoothstep(0.93,1.0,UV.y)) * (1.0 - menu*smoothstep(0.25,0.48,UV.x));
            COLOR = vec4(scene,COLOR.a);
        }
        """;

    internal static TextureRect CreateLandscape(TextureCache art, bool menu)
    {
        var lease = art.Lease();
        var material = new ShaderMaterial { Shader = new Shader { Code = LandscapeShader } };
        material.SetShaderParameter("menu", menu ? 1f : 0f);
        var view = new TextureRect
        {
            Name = "Dawn", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = lease.Texture("assets/ui/title-menu/dawn-citadel.png"), Material = material,
        };
        view.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        view.TreeExited += lease.Dispose;
        return view;
    }
}
