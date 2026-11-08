using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using InotiaStory.Application;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;

namespace InotiaStory.Rendering;

/// <summary>
/// 地图上的人：一个动作片段可能有多层贴图（身体 + 发光 + 残影），
/// 逐层建一个精灵，按同一帧号同步推进。
///
/// 对应原版 <c>src/rendering/characters.ts</c>：原版每个角色是一个容器，
/// 容器里每层一个 Sprite；<c>replaceLayers</c> 换动作时整批重建图层，
/// <c>showIdlePose</c> 逐层改帧、把多出来的层藏起来，
/// <c>setCharacterClip</c> 决定这一组动作是播一次还是循环。
///
/// Godot 这边每层的贴图是横向片带（每帧切一张 <see cref="AtlasTexture"/>），
/// 所以一层就是一个 <see cref="AnimatedSprite2D"/>，层内动画统一叫 <c>default</c>；
/// 动作名由 <see cref="Animation"/> 记着（原版的 <c>clipName</c>）。
/// </summary>
public partial class CharacterVisual : Node2D
{
    /// <summary>层内动画名。层里只有一条动画，动作名由 <see cref="Animation"/> 承担。</summary>
    private const string LayerAnimation = "default";

    private readonly List<AnimatedSprite2D> _layers = [];

    /// <summary>各层用的片带文件，与 <see cref="_layers"/> 一一对应。</summary>
    private readonly List<string> _layerFiles = [];

    /// <summary>各层的混合方式，与 <see cref="_layers"/> 一一对应。</summary>
    private readonly List<string> _layerBlends = [];

    /// <summary>各层的着色材质（要着色时才建）。</summary>
    private readonly List<ShaderMaterial?> _layerStatusMaterials = [];

    /// <summary>各层自己的普通混合材质（不着色时用；建一次，不逐帧重建）。</summary>
    private readonly List<Material?> _layerPlainMaterials = [];

    /// <summary>当前的增益颜色（原版 <c>StatusColorRenderer</c> 记的那一份）。</summary>
    private IReadOnlyList<BuffColor>? _statusColors;

    /// <summary>上一次着色用的逻辑帧。</summary>
    private int _statusFrame;

    /// <summary>是否正在闪白（原版 <c>flashes</c> 那个集合）。</summary>
    private bool _statusFlash;

    /// <summary>闪白生效的那一帧：下一帧就恢复。</summary>
    private ulong _flashFrame;

    /// <summary>片带切帧缓存：同一张图、同一个片段只切一次。</summary>
    private readonly Dictionary<string, SpriteFrames> _frameCache = new(StringComparer.Ordinal);

    /// <summary>剧情等处显式指定的循环设置（按动作名记住）。</summary>
    private readonly Dictionary<string, bool> _loopOverrides = new(StringComparer.Ordinal);

    private ActorDefinition _actor = new();

    private TextureLease? _lease;

    private bool _placementFlip;

    /// <summary>当前这批图层对应的层签名（文件 + 混合方式）。变了就整批重建。</summary>
    private string _signature = string.Empty;

    private string _animation = string.Empty;

    private int _frame;

    /// <summary>帧内进度（0..1）。走→走之间切换时跟着帧号一起带过去。</summary>
    private float _progress;

    private bool _playing;

    private float _speed = 1f;

    private bool _stealthed;

    /// <summary>一次播完的动作结束（原版 <c>animationcomplete</c>）。</summary>
    public event Action? AnimationFinished;

    /// <summary>按内容建出人物画面，起手播指定动作。</summary>
    public void Build(ActorDefinition actor, TextureLease lease, string initialAnimation, bool placementFlip)
    {
        _actor = actor;
        _lease = lease;
        _placementFlip = placementFlip;
        Play(initialAnimation);
    }

    /// <summary>当前动作名（原版 <c>clipName</c>）。</summary>
    public string Animation => _animation;

    /// <summary>
    /// 播一个动作：整批重建图层并从头播（原版 <c>replaceLayers</c> + <c>setCharacterClip</c>）。
    /// 走→走之间切换保留当前帧号与帧内进度（原版按 <c>walk-</c> 前缀保留）。
    /// </summary>
    public void Play(string name)
    {
        _playing = true;
        SetAnimation(name);
    }

    /// <summary>
    /// 换一个动作，不改播放状态。战斗逐帧取画面时用这条：换片之后画面由逻辑帧接管，
    /// 不能再让引擎自己的节奏推进（原版 <c>setCharacterClip</c> 换片后交给动画播放）。
    /// </summary>
    public void SetAnimation(string name)
    {
        if (!_actor.Clips.TryGetValue(name, out var clip)) return;

        var carried = CarryFrame(name, clip);
        ApplyClip(name, clip);
        _frame = carried;
        ApplyPlayback();
    }

    /// <summary>继续播当前动作。</summary>
    public void Play()
    {
        _playing = true;
        ApplyPlayback();
    }

    /// <summary>暂停：所有层一起停。</summary>
    public void Pause()
    {
        _playing = false;
        foreach (var layer in _layers) layer.Pause();
    }

    /// <summary>当前帧号（所有层同步）。</summary>
    public int Frame
    {
        get => _frame;
        set
        {
            _frame = value;
            ApplyFrame();
        }
    }

    /// <summary>播放速度（0 = 冻帧）。</summary>
    public float SpeedScale
    {
        get => _speed;
        set
        {
            _speed = value;
            foreach (var layer in _layers) layer.SpeedScale = value;
        }
    }

    /// <summary>脚点偏移（同一片段的各层一致）。</summary>
    public Vector2 Offset { get; private set; }

    /// <summary>有没有画出东西（贴图缺失时为假）。</summary>
    public bool HasArtwork => _layers.Count > 0;

    /// <summary>当前画了几层（自检与测试用）。</summary>
    public int LayerCount => _layers.Count;

    /// <summary>各层精灵（自检与测试用）。</summary>
    public IReadOnlyList<AnimatedSprite2D> Layers => _layers;

    /// <summary>各层用的片带文件（自检与测试用）。</summary>
    public IReadOnlyList<string> LayerFiles => _layerFiles;

    /// <summary>这个动作在内容里存不存在。</summary>
    public bool HasAnimation(string name) => _actor.Clips.ContainsKey(name);

    /// <summary>显式指定某个动作要不要循环（剧情姿态用）。</summary>
    public void SetAnimationLoop(string name, bool loop)
    {
        _loopOverrides[name] = loop;
        if (_animation != name) return;
        if (!_actor.Clips.TryGetValue(name, out var clip)) return;

        // 当前正播这个动作：重建图层，让新的循环设置生效。
        ApplyClip(name, clip);
        ApplyPlayback();
    }

    /// <summary>动作的帧数。</summary>
    public int GetFrameCount(string name) =>
        _actor.Clips.TryGetValue(name, out var clip) ? clip.Frames : 0;

    /// <summary>跳到指定帧与帧内进度（剧情姿态回到首帧用）。</summary>
    public void SetFrameAndProgress(int frame, float progress)
    {
        _frame = frame;
        _progress = progress;
        foreach (var layer in _layers)
        {
            var count = layer.SpriteFrames.GetFrameCount(LayerAnimation);
            if (count <= 0) continue;
            layer.SetFrameAndProgress(Math.Clamp(frame, 0, count - 1), progress);
        }
    }

    /// <summary>
    /// 隐身：所有层半透明（原版 <c>character-visibility.ts</c> 的 <c>setCharacterStealth</c>，
    /// 半透明只作用在人物图层上，不影响死亡淡出与头顶状态）。
    /// </summary>
    public void SetStealth(bool stealthed)
    {
        if (_stealthed == stealthed) return;
        _stealthed = stealthed;
        foreach (var layer in _layers) layer.Modulate = StealthTint(stealthed);
    }

    /// <summary>换动作：重建图层并按新的混合与锚点摆放。</summary>
    private void ApplyClip(string name, ActorClip clip)
    {
        _animation = name;

        // 签名里带上循环标志：剧情姿态显式改过循环设置时，层要按新的循环重建。
        //
        // 每层的贴图来源必须算进签名：换装合成出来的图层只有 key（贴图在合成登记表里）、
        // File 是空串，只看 File 的话 idle-south／walk-south 等所有合成片段签名完全相同，
        // 换动作时不会重建图层，人物就停在上一套动作的帧上（原版 replaceLayers 是每次
        // 换片段都整批重建的，这里等价于把「片段本身」也算作图层身份）。
        var signature = name + "#" +
                        string.Join("|", clip.Layers.Select(layer =>
                            $"{(layer.File.Length > 0 ? layer.File : layer.Key)}:{layer.Blend}")) +
                        $"|loop={LoopFor(name)}";
        if (signature != _signature)
        {
            _signature = signature;

            // 换层前记下帧内进度：重建后要接着放（原版把 accumulator 传给新动画）。
            if (_layers.Count > 0) _progress = _layers[0].FrameProgress;

            foreach (var layer in _layers)
            {
                RemoveChild(layer);
                layer.QueueFree();
            }
            _layers.Clear();
            _layerFiles.Clear();
            _layerBlends.Clear();
            _layerStatusMaterials.Clear();
            _layerPlainMaterials.Clear();

            foreach (var layer in clip.Layers)
            {
                var sprite = BuildLayer(clip, layer);
                if (sprite is null) continue;
                AddChild(sprite);
                _layers.Add(sprite);
                _layerFiles.Add(layer.File);
                _layerBlends.Add(layer.Blend);
                _layerStatusMaterials.Add(null);
                _layerPlainMaterials.Add(BlendMaterials.For(layer.Blend));
            }

            // 一次播完的信号只看第一层（原版也是 <c>layers[0]</c>）。
            if (_layers.Count > 0) _layers[0].AnimationFinished += OnLayerFinished;
        }

        Offset = new Vector2(-clip.OriginX * clip.FrameWidth, -clip.OriginY * clip.FrameHeight);
        var flip = _actor.IsMirrored(clip, _placementFlip);
        // FlipH 只在帧矩形里翻图，矩形原地不动——镜像后脚点会从 OriginX 跳到 1-OriginX，
        // 整个人横移 (1-2*OriginX)*帧宽：双手姿态的大剑把包围盒撑向一侧，锚点离中心最远，
        // 朝东时人物明显偏出脚点，头顶血蓝条就挂在原点上跟人对不上（用户实测狂战士向右）。
        // 原版 setScale(-1,1)+setOrigin(o) 是绕脚点镜像：翻转时按「镜像后的脚点」重算偏移。
        if (flip) Offset = new Vector2(-(1f - clip.OriginX) * clip.FrameWidth, Offset.Y);
        foreach (var layer in _layers)
        {
            layer.Offset = Offset;
            layer.FlipH = flip;
        }

        // 换了图层就把颜色规则重新挂一遍（原版 <c>StatusColorRenderer.paint</c> 的注释：
        // 动画换贴图后要为新图层重新挂上同一颜色规则）。
        ApplyStatusMaterials();
    }

    /// <summary>
    /// 按当前增益颜色给各层染色（原版 <c>statusColors.paint</c>）。
    /// 没有颜色也没在闪白时，各层回到自己的普通混合材质。
    /// </summary>
    public void PaintStatus(IReadOnlyList<BuffColor>? colors, int logicalFrame)
    {
        _statusColors = colors;
        _statusFrame = logicalFrame;
        ApplyStatusMaterials();
    }

    /// <summary>
    /// 受击闪白（原版 <c>StatusColorRenderer.flash</c>）：亮一帧，下一帧恢复。
    /// </summary>
    public void FlashStatus()
    {
        _statusFlash = true;
        _flashFrame = Engine.GetProcessFrames();
        ApplyStatusMaterials();
    }

    /// <summary>闪白只亮一帧：这一帧画完之后恢复原样。</summary>
    public override void _Process(double delta)
    {
        if (!_statusFlash) return;
        if (Engine.GetProcessFrames() <= _flashFrame) return;

        _statusFlash = false;
        ApplyStatusMaterials();
    }

    /// <summary>把颜色矩阵写进各层的材质。</summary>
    private void ApplyStatusMaterials()
    {
        var colors = _statusColors;
        var flash = _statusFlash;

        for (var index = 0; index < _layers.Count; index++)
        {
            var layer = _layers[index];
            var blend = _layerBlends[index];

            if (colors is not { Count: > 0 } && !flash)
            {
                // 普通混合材质建一次就够：逐帧重建会不停分配。
                var plain = _layerPlainMaterials[index];
                if (!ReferenceEquals(layer.Material, plain)) layer.Material = plain;
                continue;
            }

            var material = _layerStatusMaterials[index];
            if (material is null)
            {
                material = StatusColorMaterial.Create(blend);
                _layerStatusMaterials[index] = material;
            }

            var matrix = StatusColorRules.Matrix(
                colors is { Count: > 0 } ? colors : NoColors,
                _statusFrame, flash, StatusColorMaterial.IsBlackBackdrop(blend));
            StatusColorMaterial.Apply(material, matrix);
            layer.Material = material;
        }
    }

    /// <summary>没有颜色但要闪白时的占位颜色（原版用黑色）。</summary>
    private static readonly BuffColor[] NoColors = [new BuffColor { Red = 0, Green = 0, Blue = 0 }];

    /// <summary>建一层：片带切帧、按混合方式定材质。</summary>
    private AnimatedSprite2D? BuildLayer(ActorClip clip, ActorClipLayer layer)
    {
        var frames = FramesFor(clip, layer);
        if (frames is null) return null;

        return new AnimatedSprite2D
        {
            SpriteFrames = frames,
            Animation = LayerAnimation,
            Centered = false,
            Modulate = StealthTint(_stealthed),
        };
    }

    /// <summary>
    /// 一层的切帧结果。片带按 <c>frameWidth</c> 横向排开，
    /// 每帧切一张 <see cref="AtlasTexture"/>；播放速率用内容里的 <c>frameRate</c>。
    /// </summary>
    private SpriteFrames? FramesFor(ActorClip clip, ActorClipLayer layer)
    {
        if (_lease is null) return null;

        var loop = LoopFor(_animation);
        // 合成外观的图层只有 key 没有文件：贴图在合成登记表里（原版是 Phaser 的动态纹理）。
        var source = string.IsNullOrEmpty(layer.File) ? layer.Key : layer.File;
        var key = $"{source}|{clip.Frames}|{clip.FrameRate}|{loop}";
        if (_frameCache.TryGetValue(key, out var cached)) return cached;

        Texture2D sheet;
        try
        {
            sheet = string.IsNullOrEmpty(layer.File)
                ? ComposedTextures.Find(layer.Key) ?? throw new InvalidOperationException("合成贴图不在登记表里")
                : _lease.Texture(layer.File);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[character] 贴图缺失：{layer.Key} — {error.Message}");
            return null;
        }

        var frames = new SpriteFrames();
        if (frames.HasAnimation("default")) frames.RemoveAnimation("default");
        frames.AddAnimation(LayerAnimation);
        frames.SetAnimationSpeed(LayerAnimation, clip.FrameRate);
        frames.SetAnimationLoop(LayerAnimation, loop);

        for (var index = 0; index < clip.Frames; index++)
            frames.AddFrame(LayerAnimation, new AtlasTexture
            {
                Atlas = sheet,
                Region = new Rect2(index * clip.FrameWidth, 0, clip.FrameWidth, clip.FrameHeight),
            });

        _frameCache[key] = frames;
        return frames;
    }

    /// <summary>
    /// 动作类动画播一次，行走与待机循环（原版 <c>setCharacterClip</c> 的 <c>single</c>）：
    /// <c>attack-</c>／<c>skill-</c>／<c>die-</c> 前缀与剧情姿态都是一次性的。
    /// </summary>
    private bool LoopFor(string name)
    {
        if (_loopOverrides.TryGetValue(name, out var overridden)) return overridden;
        if (name.StartsWith("attack-", StringComparison.Ordinal)) return false;
        if (name.StartsWith("skill-", StringComparison.Ordinal)) return false;
        if (name.StartsWith("die-", StringComparison.Ordinal)) return false;
        return !StoryPoses.IsPose(name);
    }

    /// <summary>
    /// 走→走之间切换时保留当前帧与帧内进度（原版 <c>setCharacterClip</c>：转向时把
    /// <c>startFrame</c> 与 <c>anims.accumulator</c> 一起接到新动作上）。
    ///
    /// 循环是引擎自己在推的，<see cref="_frame"/>／<see cref="_progress"/> 只在被显式赋值时
    /// 更新，所以这里必须先读画面此刻停在哪一帧——否则转身会跳回字段里那个旧帧号，
    /// 走路循环从中间倒回去重播一次。
    /// </summary>
    private int CarryFrame(string name, ActorClip clip)
    {
        if (!_animation.StartsWith("walk-", StringComparison.Ordinal)) return 0;
        if (!name.StartsWith("walk-", StringComparison.Ordinal)) return 0;
        if (clip.Frames <= 0) return 0;

        if (_layers.Count > 0)
        {
            var live = _layers[0];
            if (live.SpriteFrames.GetFrameCount(LayerAnimation) > 0)
            {
                _frame = live.Frame;
                _progress = live.FrameProgress;
            }
        }

        return _frame % clip.Frames;
    }

    /// <summary>按当前播放状态把各层摆到该播的地方。</summary>
    private void ApplyPlayback()
    {
        foreach (var layer in _layers)
        {
            if (_playing)
            {
                layer.SpeedScale = _speed;
                layer.Play(LayerAnimation);
            }
            else layer.Pause();
        }

        foreach (var layer in _layers)
        {
            var count = layer.SpriteFrames.GetFrameCount(LayerAnimation);
            if (count <= 0) continue;
            layer.SetFrameAndProgress(Math.Clamp(_frame, 0, count - 1), _progress);
        }
    }

    /// <summary>把当前帧号推到各层。</summary>
    private void ApplyFrame()
    {
        foreach (var layer in _layers)
        {
            var count = layer.SpriteFrames.GetFrameCount(LayerAnimation);
            if (count <= 0) continue;
            layer.Frame = Math.Clamp(_frame, 0, count - 1);
        }
    }

    private void OnLayerFinished() => AnimationFinished?.Invoke();

    private static Color StealthTint(bool stealthed) =>
        stealthed ? new Color(1f, 1f, 1f, 0.5f) : Colors.White;

    /// <summary>片段名到脚点偏移：把锚点从帧左上角挪到节点原点。</summary>
    public static Vector2 FootOffset(ActorDefinition actor, string animation) =>
        actor.Clips.TryGetValue(animation, out var clip)
            ? new Vector2(-clip.OriginX * clip.FrameWidth, -clip.OriginY * clip.FrameHeight)
            : Vector2.Zero;
}
