using Godot;
using Inotia4.Application;
using Inotia4.Domain;

namespace Inotia4.Ui;

/// <summary>选档页和读档页各自持有画面，交接时复用已载入的同一张贴图。</summary>
internal sealed record SaveArrival(SaveSummary Summary, TextureCache Art)
{
    // 标题页和选档页只绘制远景。读档时在同一张画面上点燃进度条，最后烧穿远景。
    // 两层余烬按整格移动，交接场景时保留运动相位。
    private const string LandscapeShader = """
        shader_type canvas_item;
        uniform float menu = 0.0;
        uniform float ignition = 0.0;
        uniform float progress = 0.0;
        uniform float burn = 0.0;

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

        vec3 fire_bar(vec3 scene, vec2 p, float half_width, float t) {
            float head = mix(-half_width,half_width,progress);
            float dx = p.x-head;
            float y = abs(p.y);
            float side = abs(p.x)-half_width;
            float bevel = max(y-7.0,side+y-6.0);
            vec3 gold = vec3(1.0,0.62,0.14);
            vec3 hot = vec3(1.0,0.25,0.018);
            vec3 color = scene + hot*0.21*exp(-y/16.0)*step(side,0.0)*step(dx,0.0);
            // 一条内凹的暗色槽，外沿为双层铜金斜边。
            if (bevel < 5.0) {
                color = vec3(0.055,0.025,0.038);
                if (bevel < 3.0) color = mix(vec3(0.53,0.23,0.08),vec3(1.0,0.82,0.46),step(p.y,0.0));
                if (bevel < 1.0) color = vec3(0.22,0.084,0.045);
                if (bevel < 0.0) color = vec3(0.039,0.023,0.052);
            }
            if (bevel < -2.0 && dx <= 0.0) {
                float coal = noise2(vec2(p.x*0.058-t*1.8,p.y*0.22));
                color = flame(0.82 + coal*0.20 - y*0.085 - 0.11*step(0.0,p.y));
            }
            vec2 q = vec2(dx,p.y);
            float glow = exp(-length(q*vec2(0.69,1.0))/19.0);
            color += hot * glow * 0.76;
            if (abs(dx)<86.0 && p.y<12.0) {
                float n = turbulence(p*0.0048,t);
                float height = max(0.0,-p.y);
                float tail = dx + height*0.33 + (n-0.5)*height*0.75;
                float heat = 1.08 - abs(tail)/27.0 - height/64.0 + (n-0.5)*1.95;
                heat = max(heat,0.70 - abs(dx+24.0+height*0.6)/18.0 - height/51.0 + (n-0.5)*1.6);
                heat -= max(p.y,0.0)/10.0;
                heat = max(heat,1.4-length(q)/12.0);
                color = mix(color,flame(heat),smoothstep(0.0,0.21,heat));
                color += gold*exp(-abs(dx)/35.0-y/1.8);
            }
            return mix(scene,color,ignition);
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
            float opacity = 1.0;
            if (ignition > 0.0) {
                // 用同一个原点驱动读条、火星和烧穿边界，宽屏下仍从条内向外蔓延。
                vec2 pos = (floor(p/pixel)+0.5)*pixel;
                vec2 local = (pos-screen*vec2(0.5,0.865)) * (640.0/screen.y);
                float extent = min(406.0,screen.x/screen.y*211.0);
                if (local.y > -112.0 && local.y < 36.0 && abs(local.x)<extent+90.0) {
                    scene = fire_bar(scene,local,extent,TIME);
                    float head = mix(-extent,extent,progress);
                    float ash = embers(floor(pos/pixel)/17.0,TIME*2.8);
                    scene += ignition*vec3(1.0,0.59,0.15)*ash*step(local.y,-8.0)
                        * smoothstep(-110.0,-18.0,local.y)*smoothstep(-24.0,8.0,head-local.x);
                }
                if (burn > 0.0) {
                    vec2 r = pos/screen - vec2(0.5,0.865);
                    float d = length(r*vec2(0.72,1.0));
                    float front = d + 0.13 - 1.36*burn;
                    if (front < -0.26) {
                        opacity = 0.0;
                    } else if (front < 0.42) {
                        vec2 uv_fire = pos/screen.y;
                        float f = turbulence(uv_fire,TIME);
                        float curl = noise2(uv_fire*vec2(5.0,2.9)+vec2(0.0,TIME*1.4));
                        float edge = front + (f-0.5)*0.19 + (curl-0.5)*0.17;
                        float flicker = noise2(uv_fire*vec2(55.0,21.0)+vec2(0.0,TIME*9.0));
                        float tongue = edge - max(0.0,0.57-f)*0.26 + (flicker-0.5)*0.055;
                        float heat = 0.65 - tongue*8.0;
                        float charred = 1.0-smoothstep(0.06,0.16,edge);
                        vec3 paper = mix(scene,scene*vec3(0.25,0.071,0.04),charred);
                        paper += vec3(0.78,0.16,0.018)*exp(-abs(tongue-0.062)*16.0);
                        vec3 fire = mix(paper,flame(heat),smoothstep(-0.03,0.27,heat));
                        float ash = embers(floor(pos/pixel)/7.0,TIME*4.8);
                        fire += vec3(1.0,0.68,0.18)*ash*(1.0-smoothstep(0.07,0.3,abs(edge)));
                        float fade = smoothstep(0.0,0.08,burn);
                        scene = mix(scene,fire,fade);
                        opacity = mix(1.0,smoothstep(-0.046,0.005,edge),fade);
                    }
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
        material.SetShaderParameter("ignition", 0f);
        material.SetShaderParameter("progress", 0f);
        material.SetShaderParameter("burn", 0f);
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
