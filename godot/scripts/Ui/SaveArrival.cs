using Godot;
using Inotia4.Application;
using Inotia4.Domain;

namespace Inotia4.Ui;

/// <summary>选档页和读档页各自持有画面，交接时复用已载入的同一张贴图。</summary>
internal sealed record SaveArrival(SaveSummary Summary, TextureCache Art)
{
    // 标题页和选档页只绘制远景。地图就绪后火焰从左向右烧穿远景。
    // 两层余烬按整格移动，交接场景时保留运动相位。
    private const string LandscapeShader = """
        shader_type canvas_item;
        uniform float menu = 0.0;
        uniform float burn = 0.0;
        uniform sampler2D cape_motion : filter_nearest, repeat_disable;
        const vec2 CAPE_ORIGIN = vec2(0.0, 300.0);
        const float COLLAR_X = 405.0;

        // 披风数据对应原画 (0,300) 起的局部区域。R 区分布料、轮廓过渡及背景，
        // GB 是布料移开后同一段石柱或天空的采样偏移，128 表示不偏移。
        void windblown_cape(vec2 p, vec2 texel, inout vec2 sample_uv, inout float shade) {
            vec2 size = vec2(textureSize(cape_motion, 0));
            float from_neck = COLLAR_X - p.x;
            float loose = clamp(from_neck / 355.0, 0.0, 1.0);
            float hem = smoothstep(82.0, 200.0, p.y);
            // 风从颈后传到左侧。领口只起伏几格，下摆稍慢，末端再叠加小褶。
            float t = TIME * TAU / 5.0;
            float wave = 3.0*t - from_neck*0.018 - hem*0.74;
            float ripple = 5.0*t - from_neck*0.037 + hem*0.85;
            float lift = (39.0+5.0*sin(t))*sin(wave) + 6.0*sin(ripple);
            vec2 offset = loose * vec2(7.0*cos(wave), lift);
            vec2 cloth = p - round(offset);
            if (texture(cape_motion, cloth/size).r > 0.5) {
                sample_uv = (cloth+CAPE_ORIGIN)*texel;
                float fold = 0.09*cos(wave) + 0.045*cos(ripple);
                shade = 1.0 + loose*fold;
                return;
            }
            vec3 rest = texture(cape_motion,p/size).rgb;
            if (rest.r > 0.1) {
                vec2 reveal = round(rest.gb*255.0) - 128.0;
                sample_uv = (p+CAPE_ORIGIN+reveal)*texel;
            }
        }

        float hash(vec2 v) {
            vec3 p = fract(v.xyx*vec3(0.1031,0.1030,0.0973));
            p += dot(p,p.yzx+33.33);
            return fract((p.x+p.y)*p.z);
        }

        float noise2(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            f = f*f*(3.0-2.0*f);
            return mix(mix(hash(i), hash(i+vec2(1,0)), f.x),
                       mix(hash(i+vec2(0,1)),hash(i+vec2(1,1)),f.x), f.y);
        }

        // 大股火舌与小股火苗向上流动，按像素格采样，保留阶梯状的轮廓。
        float turbulence(vec2 p, float t) {
            vec2 flow = p*vec2(11.0,5.0) + vec2(0.0, t*3.0);
            flow.x += 0.86*noise2(flow.yx*0.57);
            return noise2(flow)*0.54 + noise2(flow*2.43+vec2(0,t))*0.30
                 + noise2(flow*5.92-vec2(0,t))*0.16;
        }

        vec3 flame(float heat) {
            float h = floor(clamp(heat,0.0,1.0)*12.0)/12.0;
            vec3 c = mix(vec3(0.40,0.036,0.018),vec3(1.0,0.21,0.016),smoothstep(0.0,0.42,h));
            c = mix(c,vec3(1.0,0.69,0.063),smoothstep(0.40,0.75,h));
            return mix(c,vec3(1.0,1.0,0.74),smoothstep(0.73,1.0,h));
        }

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
            vec2 sample_uv = uv;
            float cloth_light = 1.0;
            vec2 cape = floor(uv/TEXTURE_PIXEL_SIZE) + 0.5 - CAPE_ORIGIN;
            // 只在披风和下摆最多向下摆动 50 像素的范围内查询局部数据。
            if (cape.x < COLLAR_X && cape.y > 0.0 && cape.y < 244.0+50.0) {
                windblown_cape(cape, TEXTURE_PIXEL_SIZE, sample_uv, cloth_light);
            }
            vec3 scene = texture(TEXTURE,sample_uv).rgb * cloth_light;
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
            float opacity = 1.0;
            if (burn > 0.0) {
                // 火沿按屏高保持厚度。两边留足余量，起始时整张图可见，结束时完全透明。
                vec2 pos = (floor(p/pixel)+0.5)*pixel/screen.y;
                float front = pos.x - burn*screen.x/screen.y + mix(0.26,-0.33,burn);
                if (front < -0.29) {
                    opacity = 0.0;
                } else if (front < 0.46) {
                    // 大团火舌向右卷，细火苗和余烬向右上飘。
                    vec2 flow = vec2(pos.y + pos.x*0.23 + TIME*0.18,-pos.x);
                    float f = turbulence(flow,TIME);
                    float curl = noise2(flow*vec2(4.3,2.6)+vec2(0.0,TIME*1.4));
                    float edge = front + (f-0.5)*0.21 + (curl-0.5)*0.21;
                    float flicker = noise2(flow*vec2(55.0,21.0)+vec2(0.0,TIME*9.0));
                    float tongue = edge - max(0.0,0.57-f)*0.26 + (flicker-0.5)*0.055;
                    float heat = 0.65 - tongue*8.0;
                    float charred = 1.0-smoothstep(0.06,0.16,edge);
                    vec3 paper = mix(scene,scene*vec3(0.25,0.071,0.04),charred);
                    paper += vec3(0.78,0.16,0.018)*exp(-abs(tongue-0.062)*16.0);
                    vec3 fire = mix(paper,flame(heat),smoothstep(-0.03,0.27,heat));
                    float ash = embers(floor(vec2(-p.x,p.y)/pixel)/7.0,TIME*4.8);
                    fire += vec3(1.0,0.68,0.18)*ash*(1.0-smoothstep(0.07,0.3,abs(edge)));
                    scene = mix(scene,fire,smoothstep(0.0,0.06,burn));
                    opacity = smoothstep(-0.046,0.005,edge);
                }
            }
            COLOR = vec4(scene,COLOR.a*opacity);
        }
        """;

    internal static TextureRect CreateLandscape(TextureCache art, bool menu)
    {
        var lease = art.Lease();
        var material = new ShaderMaterial { Shader = new Shader { Code = LandscapeShader } };
        material.SetShaderParameter("menu", menu ? 1f : 0f);
        material.SetShaderParameter("burn", 0f);
        material.SetShaderParameter("cape_motion", lease.Texture("assets/ui/title-menu/dawn-cape-motion.png"));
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
