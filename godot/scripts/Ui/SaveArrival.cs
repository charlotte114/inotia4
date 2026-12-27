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
        uniform float reveal = 0.0;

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
            // 读档完成时从日轮向外揭开新场景。远端角落也在最后一帧完全透明。
            float opacity = 1.0;
            if (reveal > 0.0) {
                vec2 origin = vec2(0.5,0.42) + (vec2(0.48,0.325)-vec2(0.5,0.42)) / span;
                float farthest = length(max(origin,1.0-origin) * screen);
                vec2 tile = floor(p/pixel);
                float noise = fract(sin(dot(tile,vec2(46.12,18.78))) * 571.13);
                float front = length((UV-origin) * screen)/farthest - reveal*1.40 + 0.18;
                opacity = smoothstep(-0.08,0.10,front);
                float arc = abs(front-0.025);
                float halo = exp(-arc*22.0);
                float rim = exp(-arc*320.0) + 0.35*exp(-abs(front-0.047)*560.0);
                float dust = step(0.979,noise) * smoothstep(0.0,0.55,halo);
                scene += vec3(1.0,0.55,0.12) * halo * 0.73 + vec3(1.0,0.87,0.51)*(rim+dust);
            }
            COLOR = vec4(scene,COLOR.a*opacity);
        }
        """;

    // 金线先向两侧展开，亮部只随实际完成的加载阶段推进。用同一像素网格绘制光芒和升起的星火。
    private const string HorizonShader = """
        shader_type canvas_item;
        render_mode blend_add;
        uniform float width;
        uniform float opening;
        uniform float progress;
        uniform float burst;

        void fragment() {
            vec2 p = (UV-vec2(0.5,0.0))*vec2(width,240.0) - vec2(0.0,160.0);
            float x = abs(p.x);
            float y = abs(p.y);
            float end = 0.41*width;
            float rim = 1.0-smoothstep(end-40.0,end+6.0,x);
            float shown = smoothstep(-18.0,8.0,opening*(end+35.0)-x);
            float head = mix(40.0,end,progress);
            float hot = 1.0-smoothstep(head-4.0,head+2.0,x);
            float dx = abs(x-head);
            vec3 gold = vec3(1.0,0.50,0.10);
            vec3 white = vec3(1.0,0.87,0.52);
            float bar = 1.0-smoothstep(1.0,2.0,y);
            float rails = (1.0-smoothstep(0.0,1.25,abs(y-5.0))) * (1.0-smoothstep(0.08,0.96,x/end));
            vec3 light = gold * (0.52*bar + 0.39*rails + 0.12*exp(-y/9.0));
            light += hot * (white*bar + gold*(0.53*exp(-y/7.0) + 0.18*exp(-y/24.0)));
            light *= rim;
            // 两颗引路星，横向拖尾与竖向星芒。
            float star = exp(-dx/26.0-y/2.2) + exp(-dx/2.0-y/13.0);
            light += white * (star*2.4 + 0.45*exp(-length(vec2(dx,y))/17.0));
            float wave = abs(x-opening*end);
            light += gold * exp(-wave/34.0-y/9.0);
            light += white * (1.0-opening) * exp(-wave/3.0-y/19.0);
            // 每条窄列里有一粒余烬，离开光带后逐渐熄灭。
            float column = floor(p.x/12.0);
            float seed = fract(sin(column*34.51)*726.58);
            float age = fract(TIME * (0.35+seed*0.55) + 7.0*seed);
            float lift = age*(25.0+seed*60.0) + burst*110.0*seed;
            float sx = mod(p.x,12.0)-floor(2.0+8.0*seed);
            float sy = p.y + floor(lift*0.5)*2.0;
            float spark = step(abs(sx),1.0)*step(abs(sy),1.0+step(0.8,seed));
            light += white * spark * (1.0-age) * (0.25+hot+burst) * rim;
            COLOR = vec4(light * shown, COLOR.a);
        }
        """;

    internal static ColorRect CreateHorizon()
    {
        var material = new ShaderMaterial { Shader = new Shader { Code = HorizonShader } };
        material.SetShaderParameter("opening", 0f);
        material.SetShaderParameter("progress", 0f);
        material.SetShaderParameter("burst", 0f);
        var strip = new ColorRect
        {
            Name = "Horizon", AnchorTop = .5f, AnchorBottom = .5f, AnchorRight = 1,
            OffsetTop = 58, OffsetBottom = 298, MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = material,
        };
        strip.Resized += () => material.SetShaderParameter("width", strip.Size.X);
        return strip;
    }

    internal static TextureRect CreateLandscape(TextureCache art, bool menu)
    {
        var lease = art.Lease();
        var material = new ShaderMaterial { Shader = new Shader { Code = LandscapeShader } };
        material.SetShaderParameter("menu", menu ? 1f : 0f);
        material.SetShaderParameter("reveal", 0f);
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
