using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.Story;
using Inotia4.Domain.Ui;
using Inotia4.Domain.World;
using Inotia4.Rendering;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene : Node2D
{
    private const float PlayerSpeed = 8f * 1000f / 60f;

    private const float CameraZoom = 3f;

    private const float SaveIconSize = 75f;

    private const float HudIconGap = 14f;

    private const string StartMapId = "shadow-camp";

    private const string FallbackClassId = "dark-knight";

    private string _classId = FallbackClassId;

    private static readonly Vec2 StartPosition = new(120f, 312f);

    private const float FootRadius = 8f;

    private const float ExitLockRadius = 24f;

    private ContentLoader _loader = null!;

    private TextureCache _textures = null!;

    /// <summary>主角专用租约。主角会被 reparent，所以它的贴图不能挂在某张地图的租约上。</summary>
    private TextureLease _heroLease = null!;

    private TextureLease? _mapLease;

    private MapDefinition _map = null!;

    private CollisionGrid _grid = null!;

    private Node2D _mapRoot = null!;

    private ActorNode _player = null!;

    private OverheadStatus? _overhead;

    private Camera2D _camera = null!;

    private CameraPan? _cameraPan;

    private VirtualStick _stick = null!;

    private VBoxContainer _hudColumn = null!;
    private Label _hud = null!;
    private Label _fpsHud = null!;
    private (string Map, int Visit, string Facing, int X, int Y, int? Fps, WalkState? Route)? _shownLocation;

    private Label _questHud = null!;

    private Label _hintHud = null!;

    private Label _lootHud = null!;

    private ulong _lootHudUntilMs;

    private readonly Dictionary<string, int> _lootTally = new();

    private int _lootMoney;

    private Label _lootMissedHud = null!;

    private readonly Dictionary<string, int> _lootMissed = new();

    private readonly HashSet<string> _lootMissedSeen = new();

    private Inotia4.Rendering.GroundLootView _groundLootView = null!;

    private int _groundLootRevision = -1;

    private Inotia4.Rendering.PickupMessages _pickupMessages = null!;

    private ActionControls _actionControls = null!;

    private ControlLayoutPreferences? _controlLayout;

    private DisplaySettings _displaySettings = null!;

    private ControlSettings _controlSettings = null!;

    private GameAudio? _audio;

    private SceneWorldCommands WorldSink => _worldSink ??= new SceneWorldCommands(this);

    private SceneWorldCommands? _worldSink;

    private ControlLayoutEditor? _layoutEditor;

    private Label _hudNotice = null!;

    private long _hudNoticeRemainingMs;

    private BagPanel? _bagPanel;

    private ShopPanel? _shopPanel;

    private CraftingPanel? _craftPanel;

    private SkillPanel? _skillPanel;

    private StatusPanel? _statusPanel;

    private PartyPanel? _partyPanel;

    private WorldMapPanel? _worldMapPanel;

    private WorldEnemyRoster? _mapRoster;

    private QuestEnemyWatch? _questEnemyWatch;

    private string _menuMemberId = "player";

    private StorySkillProgression? _skills;

    private BattleCharacter? _hero;

    private PartyRoster? _party;

    private readonly List<PartyAlly> _allies = [];

    private string _partySignature = string.Empty;

    private readonly HashSet<string> _fallen = [];

    private readonly Dictionary<string, Tween> _deathTweens = [];

    private readonly Dictionary<string, Action> _partyDefeatWork = [];

    private Vec2? _wipeoutPosition;

    private bool _defeated;

    private bool _defeatPending;

    private bool _deathVisualsPaused;

    private readonly SessionCheckpoint<WorldSnapshotState> _checkpoint = new();

    private bool _checkpointPending;

    private int _checkpointCaptures;

    private DefeatPanel? _defeatPanel;

    private StatusHud? _statusHud;

    private Control? _saveButton;


    private Control? _mapButton;

    private PartyController? _heroAi;

    private Func<Vec2?>? _heroFollow;

    private string ControlledId => _party?.ControlledId ?? PlayerCombatId;

    private const float AllyMinSpacing = 30f;

    private const float AllyNudgeStep = 2.5f;

    private readonly Dictionary<string, ResolvedBasicAttack> _memberAttacks = [];

    /// <summary>
    /// 本图的通行查询。随地图重建：地形是图的属性，
    /// 实体列表每次查询现读，所以换图只要换掉这一份。
    /// </summary>
    private NavigationWorld? _navigation;

    private NavigationWorld Navigation => _navigation ??= new NavigationWorld(
        _map?.Id ?? "world", _grid, EnumerateNavigationActors);

    private QuestPanel? _questPanel;

    private readonly Session _session = new();

    private SaveSlots _saveSlots = null!;

    private AutoSaver _autoSaver = null!;

    private SystemPanel _systemPanel = null!;

    private SaveSlotRef? _currentSaveSlot;

    public SaveSlotRef? TitleResume { get; set; }
    internal SaveArrival? TitleArrival { get; set; }

    public int? TitleNewSlot { get; set; }

    public string? TitleClassId { get; set; }

    public Action? TitleRequest { get; set; }

    private CharacterPanel _panel = null!;

    private Vec2 _position => _session.Position;

    /// <summary>
    /// 判定与交互用的位置：操控者切给伙伴时，
    /// 交互、拾取、开箱、出口、触发的判定都跟着伙伴走。
    /// 会话位置始终是主角的——存档与检查点口径不变，
    /// 所以伙伴移动不写 <see cref="_session"/>。
    /// </summary>
    private Vec2 ControlPosition
    {
        get
        {
            var node = ControlledNode();
            return new Vec2(node.Position.X, node.Position.Y);
        }
    }

    private bool ControllingAlly => ControlledId != PlayerCombatId;

    private WalkRoute? _route;

    private bool _awaitingInputRelease;

    private ColorRect _fade = null!;

    private Tween? _fadeTween;

    private bool _initialCurtain;

    private Inotia4.Ui.LoadingOverlay? _loading;

    private Inotia4.Ui.MapTransitionOverlay? _transition;

    /// <summary>
    /// 加载页单独一层：它要在内容都还没读的时候就能画出来，所以不能等 <see cref="SetUpHud"/>
    /// 建 HUD 层。层级压在所有界面之上（HUD 是 1）。
    /// </summary>
    private CanvasLayer? _loadingLayer;

    private bool _worldReady;

    private readonly List<LoadStage> _loadStages = [];

    private long _loadFirstFrame;

    private long _loadFrames;

    private bool _loadingWorld;

    private Node2D _entities = null!;

    private StoryDirector _story = null!;

    private StoryStage _stage = null!;

    private QuestTracker _tracker = null!;

    private QuestJournal _journal = null!;

    private Bag _bag = null!;

    private DialogueBox _dialogue = null!;

    private ChoiceBox _choice = null!;

    private QuestPopup _questPopup = null!;

    private Control? _menuClose;

    private ColorRect? _menuBackdrop;

    private const float MenuCloseX = 960f - 51f - 13f;

    private const float MenuCloseY = 54f;

    private string? CloseAsset => _loader.Interface.Assets.GetValueOrDefault("menu-close");

    private CanvasLayer _hudLayer = null!;

    private Inotia4.Ui.NameBanner? _nameBanner;

    private readonly List<MapNpc> _npcs = [];

    private MapNpc? _nearNpc;

    private int _questBagRevision = -1;

    private bool _storyPlaying;

    private CancellationTokenSource? _storySkip;

    private SkipButton _skipButton = null!;

    private bool _loadedFromSave;

    /// <summary>
    /// 读档建图这一趟不要写自动档： 进场只装载、不再写一遍，
    /// 否则刚读出来的状态会立刻覆盖自动槽。
    /// </summary>
    private bool _skipMapEntryAutoSave;

    private readonly List<string> _pendingDefeats = [];

    private readonly HashSet<string> _triggerOccupancy = [];

    private readonly HashSet<string> _triggerConditionHeld = [];

    internal int _debugTriggerFires;

    private readonly HashSet<string> _deferredTriggers = [];

    private int _deferScanFrames;

    private bool _autoStory;

    private bool _skipCheck;

    private bool _skipCheckFired;

    private int _skipCheckFrames;

    private bool _nodeCheck;

    private int _nodeCheckStartCaptures;

    private long _nodeCheckStartTime;

    private string _nodeCheckStartSession = string.Empty;

    private readonly HashSet<string> _unsupportedStoryTypes = [];

    private string? _waitingEncounter;

    /// <summary>
    /// 遭遇结果已写回、续播已排队但还没开演。这一帧里 <c>_storyPlaying</c> 还是 false，
    /// 触发器若插进来会起第二段剧情，所以两个入口都要把它当成「演出未收尾」。
    /// </summary>
    private bool _storyResumeQueued;

    private string? _storyOwnerScript;

    private string? _storyEventId;

    private bool _suppressEncounterAutoWin;

    private (string Script, string? EventId)? _encounterDeferredStory;

    private bool _arena;

    private BattleContent? _battle;

    private readonly List<EnemyNode> _enemies = [];

    private readonly Random _random = new();

    internal const string PlayerCombatId = "player";

    private CombatClock _combatClock => _session.CombatClock;

    private readonly PathBudget _pathBudget = new(PathBudgetPerRenderFrame);

    private const int PathBudgetPerRenderFrame = 512;

    private CombatThreatSystem? _threat;

    private SummonCombatAwareness? _summonAwareness;

    private long SummonNow => _combatClock.Frame * CombatClock.LogicFrameMs;

    private SummonCombatAwareness SummonAwareness => _summonAwareness ??= new SummonCombatAwareness(SummonNow);

    private readonly CombatHitResolution _hits = new();

    private CombatResourceRecovery _recovery => _session.ResourceRecovery;

    /// <summary>
    /// 战斗运行时：动作帧、定时任务、在途攻击共用一个时钟。
    /// 时钟就是逻辑帧号，所以它按帧推进而不是按毫秒。
    /// </summary>
    private CombatRuntime? _combatRuntime;

    private CombatConditions? _conditions;

    public CombatRuntime CombatRuntime => _combatRuntime ??= new CombatRuntime(() => _combatClock.Frame);

    private CombatConditions Conditions => _conditions ??= new CombatConditions(
        new SceneBuffResourcePort(this), new SceneInvincibilityPort(this));

    private readonly HashSet<string> _invincible = [];

    private Fighter _playerFighter = null!;

    private int _playerHealth => _hero?.Player.Health ?? 0;

    private void SetPlayerHealth(int value) => _hero?.SetHealth(value);

    private int PlayerMaxHealth => _hero?.Player.MaxHealth ?? _playerFighter.MaxHealth;

    private bool _attackHeld;

    private readonly BasicAttackRepeat _autoAttack = new();

    /// <summary>按住普攻键疾跑的门控。每次按住只在按下那一刻条件成立时进入疾跑。</summary>
    private readonly SprintGate _sprintGate = new();

    private readonly List<SprintThreat> _sprintThreats = [];

    /// <summary>这一物理步里是否真的按疾跑速度挪过控制者（动画按这个值放快）。</summary>
    private bool _sprintApplied;

    private bool _exitLocked;

    private Vec2 _exitLockAnchor;

    private int _spawnedActors;

    private readonly List<MapEntity> _baseEntities = [];

    private readonly List<MapActorRecord> _mapActors = [];

    private int _shotCountdown = -1;

    private bool _probeFps;

    private int _probeFrames;

    private int _frameCounter;

    private bool _hold;

    private bool _exitCheck;

    private int _exitCheckFrames;

    private bool _placementCheck;

    private sealed class RecoveryTarget(
        string id, Func<PlayerVitals> read, Action<int> setHealth, Action<int> setMana) : IRecoveryMember
    {
        public string Id => id;

        public int Health => read().Health;

        public int MaxHealth => read().MaxHealth;

        public int Mana => read().Mana;

        public int MaxMana => read().MaxMana;

        public void SetHealth(int value) => setHealth(value);

        public void SetMana(int value) => setMana(value);
    }

    private sealed record MapNpc(
        ActorNode Node, string EntityId, string ActorId, string? CharacterId, ActorDefinition Definition,
        bool OneTime = false, string? Objective = null, string? Hint = null, bool Spring = false)
    {
        public string? ChestKind => Definition.Chest;
    }

    /// <summary>
    /// 本图摆出来的一个角色：节点、摆放身份与可交互包装。
    /// 不可见的角色也在表里——存档快照要记「它现在不画」，读档才知道该不该露出来。
    /// </summary>
    private sealed record MapActorRecord(
        string EntityId, string ActorId, string? CharacterId, string? Authority, bool Flip,
        ActorNode Node, MapNpc Npc);

    public override async void _Ready()
    {
        GameTheme.Apply(this);

        // 加载页要在第一帧就能画出来。整段就绪实测 1.3 秒（内容 365ms、角色与舞台 580ms、
        // 界面 150ms、进图 220ms），一口气跑完的话加载页连一次都画不出来，
        // 玩家看到的就是「点开始游戏之后画面不动」。所以先建这一层、立刻显示，再分帧干活。
        _loadingLayer = new CanvasLayer { Name = "LoadingLayer", Layer = 100 };
        AddChild(_loadingLayer);
        _loading = new Inotia4.Ui.LoadingOverlay { Name = "Loading" };
        _loadingLayer.AddChild(_loading);
        _transition = new Inotia4.Ui.MapTransitionOverlay { Name = "MapTransition" };
        _loadingLayer.AddChild(_transition);
        _loading.Show("正在载入…");

        // 菜单读档由旧场景等待新场景搭建完毕，再决定是否交接。
        if (_loadingFromMenu) return;
        try
        {
            if (TitleArrival is { } arrival) await _loading.IntroduceSave(arrival);
            await SetUpWorld();
        }
        catch (Exception error) when (!_worldReady &&
            (TitleResume is not null || Array.IndexOf(OS.GetCmdlineUserArgs(), "--continue") >= 0))
        {
            // 识别存档职业和准备角色也可能失败，此时尚未进入 LoadFromSlot。
            RejectStartupLoad(LoadFailure(error));
        }
    }

    private async Task SetUpWorld(PreparedSavedGame? incoming = null)
    {
        await LoadStageAsync("正在读取内容…");

        _autoStory = DisplayServer.GetName() == "headless" ||
                     Array.IndexOf(OS.GetCmdlineUserArgs(), "--autoplay") >= 0;

        // --skipstory：跳过自检要的正是「本该等按键」的状态，所以不自动翻页；
        // 演出推进全靠那一次跳过，跳过没接上就会一直等（超时即失败）。
        _skipCheck = Array.IndexOf(OS.GetCmdlineUserArgs(), "--skipstory") >= 0;
        if (_skipCheck) _autoStory = false;

        _nodeCheck = Array.IndexOf(OS.GetCmdlineUserArgs(), "--nodecheck") >= 0;

        var shotIndex = Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot");
        if (shotIndex >= 0)
        {
            _shotCountdown = shotIndex + 1 < OS.GetCmdlineUserArgs().Length &&
                             int.TryParse(OS.GetCmdlineUserArgs()[shotIndex + 1], out var shotFrames)
                ? shotFrames
                : 150;
        }
        _probeFps = Array.IndexOf(OS.GetCmdlineUserArgs(), "--fpsprobe") >= 0;
        _hold = Array.IndexOf(OS.GetCmdlineUserArgs(), "--hold") >= 0;
        _autoPress = Array.IndexOf(OS.GetCmdlineUserArgs(), "--autopress") >= 0;

        _loader ??= new ContentLoader();
        _journal = new QuestJournal(_loader.Campaign);
        _questEnemyWatch = new QuestEnemyWatch(_journal, _loader.Campaign.Quests, _loader.Drops.QuestItems);
        _textures ??= new TextureCache();
        _heroLease = _textures.Lease();
        _transition?.SetArt(_heroLease);

        _saveSlots ??= UserStorage.OpenSaves();
        _classId = incoming?.Game.Summary.ClassId ?? ResolveClassId();

        var debugArgs = OS.GetCmdlineUserArgs();
        var levelIndex = Array.IndexOf(debugArgs, "--level");
        if (levelIndex >= 0 && levelIndex + 1 < debugArgs.Length &&
            int.TryParse(debugArgs[levelIndex + 1], out var debugLevel) && debugLevel >= 1)
            _session.PlayerLevel = debugLevel;

        await LoadStageAsync("正在准备角色…");
        SetUpCharacter();

        _journal.Bag = _bag;
        _journal.Session = _session;
        _journal.ClassIdProvider = () => _classId;
        _session.Journal = _journal;
        _session.MapEntryPlacements = _loader.Campaign.EntryPlacements;

        if (incoming is not null)
        {
            // 在创建主角外观、面板和战斗控制器之前恢复装备、技能与上阵名单。
            SaveGameStore.RestoreSaveGame(_session, incoming.Game);
            _pendingWorldRestore = ReadWorldSnapshot(incoming.Game);
            RefreshCharacterFromBag();
        }

        _autoSaver = new AutoSaver(new AutoSavePorts(this), _journal.Book);
        _autoSaver.Start();

        // 主角战斗数值对剧情遭遇战也是必需的：遭遇战开场就按面板建好，
        // 不能等 --arena 才建——否则血量是 0，一进战斗立刻判负。
        SetUpPlayerCombat();

        _arena = Array.IndexOf(OS.GetCmdlineUserArgs(), "--arena") >= 0;
        if (_arena) _battle = _loader.Battle;

        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--panel") >= 0 ||
            Array.IndexOf(OS.GetCmdlineUserArgs(), "--gear") >= 0) PrintPanel();

        var startActor = _loader.Campaign.Start.Actor;
        if (!_loader.World.Actors.TryGetValue(startActor, out var heroActor))
            throw new InvalidOperationException($"world.json 里找不到主角 {startActor}");

        var hero = StoryClassAppearance.Merge(heroActor, _loader.StoryClasses.Class(_classId));

        _player = new ActorNode { Name = "Player" };
        _player.Setup(hero, _heroLease);
        _overhead = new OverheadStatus { Name = "Overhead" }
            .Build(_loader.StatusHud, path => _heroLease.Texture(path))
            .Data(() => OverheadVitals(PlayerCombatId));
        _player.AddChild(_overhead);

        _heroBase = hero;
        _outfits = new Inotia4.Rendering.WardrobeOutfits(_loader.Wardrobe, _loader.Items, _heroLease);
        ApplyPlayerOutfit();

        _stage = new StoryStage { Name = "Stage" };
        AddChild(_stage);
        _stage.Setup(_loader, _textures, hero);
        _stage.AppearanceSource = actor => _session.StoryWorld.ActorAppearance(actor);
        _stage.MemberAppearanceSource = StageMemberAppearance;

        _camera = new Camera2D
        {
            Name = "Camera",
            Zoom = new Vector2(CameraZoom, CameraZoom),
            PositionSmoothingEnabled = false,
            // 开插帧后镜头必须按物理步更新；显式写出来，免得引擎自己改并打一条警告。
            ProcessCallback = Camera2D.Camera2DProcessCallback.Physics,
        };
        AddChild(_camera);
        _camera.MakeCurrent();
        GetViewport().SizeChanged += OnViewportResized;

        await LoadStageAsync("正在准备界面…");
        SetUpHud();
        _stage.Display = _displaySettings;
        await LoadStageAsync("正在摆放面板…");
        SetUpHudPages();

        await LoadStageAsync("正在布置地图…");

        var arguments = OS.GetCmdlineUserArgs();

        var scaleIndex = Array.IndexOf(arguments, "--texscale");
        if (scaleIndex >= 0 && scaleIndex + 1 < arguments.Length &&
            float.TryParse(arguments[scaleIndex + 1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var textureScale))
        {
            EffectSprite.TextureScale = Math.Clamp(textureScale, 0.25f, 1f);
            GD.Print($"[effect] 特效条带采样比例 {EffectSprite.TextureScale:P0}");
        }

        var facing = "south";
        var faceIndex = Array.IndexOf(arguments, "--face");
        if (faceIndex >= 0 && faceIndex + 1 < arguments.Length) facing = arguments[faceIndex + 1];

        if (incoming is not null)
        {
            EnterSavedMap(incoming);
            await LoadStageAsync("正在布置场景…");
            FinishWorldLoad();
            return;
        }

        var mapIndex = Array.IndexOf(arguments, "--map");
        var resume = TitleResume;
        var continueIndex = Array.IndexOf(arguments, "--continue");
        if (resume is null && continueIndex >= 0)
        {
            if (continueIndex + 1 >= arguments.Length ||
                !SaveSlotRef.TryParse(arguments[continueIndex + 1], out var resumeSlot))
            {
                RejectStartupLoad("存档槽号无效。");
                return;
            }
            resume = resumeSlot;
        }
        if (resume is { } startupSlot)
        {
            if (LoadFromSlot(startupSlot) is { } error)
            {
                RejectStartupLoad(error);
                return;
            }
            var source = TitleResume is null ? "continue" : "title";
            if (TitleArrival?.Summary.MapName == _map.Name) _nameBanner?.SuppressMapAnnouncement();
            GD.Print($"[{source}] 已从{SaveGameStore.SaveSlotLabel(startupSlot)}继续");
        }
        else if (TitleNewSlot is { } titleSlot)
        {
            _currentSaveSlot = new SaveSlotRef(titleSlot);
        }

        var checkMap = StartupCheckMap(arguments);
        var requestedMap = mapIndex >= 0 && mapIndex + 1 < arguments.Length
            ? arguments[mapIndex + 1]
            : _map is null ? checkMap : null;
        if (continueIndex < 0 && requestedMap is { } mapId)
        {
            var debugMap = _loader.LoadMap(mapId);
            var center = new Vec2(debugMap.Width / 2f, debugMap.Height / 2f);
            LoadMap(mapId, FindStandable(new CollisionGrid(debugMap), center), facing);
        }
        else if (_map is null)
        {
            LoadMap(StartMapId, StartPosition, facing);
        }

        await LoadStageAsync("正在布置场景…");
        FinishWorldLoad();

        // 这几项自检分帧执行，开场剧情会在下一帧前把测试地图换回营地。
        if (RunStartupChecks(arguments) || checkMap is not null) return;

        var autoplayNewGame = !_loadedFromSave &&
                              (!Array.Exists(arguments, argument => argument.StartsWith("--")) ||
                               Array.IndexOf(arguments, "--autoplay") >= 0 && Array.IndexOf(arguments, "--story") < 0);
        if (autoplayNewGame)
        {
            var startScript = _loader.Campaign.Start.Script;
            if (startScript is not null)
            {
                foreach (var trigger in _loader.Campaign.EventTable.Triggers)
                    if (trigger.Source == "start")
                        _journal.MarkEventStarted(trigger.Id);

                GD.Print("[game] 新的一局：先演开场");
                PlayStory(startScript);
            }
        }

        ReportWorldLoad(arguments);
    }

    private sealed record LoadStage(string Label, string Shown, bool Visible, ulong Ticks);

    /// <summary>
    /// 走一段加载：更新加载页上的说明文字，然后让出一帧让引擎把它画出来。
    ///
    /// 让出这一帧不是礼貌——就绪整段在主线程上跑，中间不交还控制权的话加载页一次都画不出来，
    /// 玩家看到的就是「点了开始游戏之后画面不动」。
    /// </summary>
    private async Task LoadStageAsync(string label)
    {
        if (_loadStages.Count == 0) _loadFirstFrame = Engine.GetFramesDrawn();
        if (TitleArrival is not null && _loading is not null)
            await _loading.AdvanceSaveAsync(_loadStages.Count + 1);
        else _loading?.Show(label);
        _loadStages.Add(new LoadStage(label, _loading?.Label ?? string.Empty,
            _loading?.Visible == true, Time.GetTicksMsec()));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void FinishWorldLoad()
    {
        var visible = _loading?.Visible == true;
        _loadStages.Add(new LoadStage("就绪", _loading?.Label ?? string.Empty, visible, Time.GetTicksMsec()));
        _loading?.HideOverlay();
        _loadFrames = Engine.GetFramesDrawn() - _loadFirstFrame;
        _worldReady = true;
    }

    private void ReportWorldLoad(string[] arguments)
    {
        if (_loadStages.Count < 2) return;

        var total = _loadStages[^1].Ticks - _loadStages[0].Ticks;
        var parts = new List<string>();
        for (var index = 0; index + 1 < _loadStages.Count; index += 1)
            parts.Add($"{_loadStages[index].Label.TrimEnd('…')} {_loadStages[index + 1].Ticks - _loadStages[index].Ticks}ms");
        GD.Print($"[load] 开局就绪 {total} ms，期间画了 {_loadFrames} 帧（{string.Join("，", parts)}）");

        if (Array.IndexOf(arguments, "--loadcheck") < 0) return;

        var problems = new List<string>();
        for (var index = 0; index + 1 < _loadStages.Count; index += 1)
        {
            var stage = _loadStages[index];
            if (!stage.Visible) problems.Add($"「{stage.Label}」这一段加载页没显示");
            if (stage.Shown != (TitleArrival is null ? stage.Label : string.Empty))
                problems.Add($"「{stage.Label}」写进加载页的是「{stage.Shown}」");
        }

        if (!(_loading?.Dismissing ?? true)) problems.Add("加载结束后没有收起");
        if (TitleResume is not null && (_loading?.SaveStepsComplete != true || TitleArrival is null))
            problems.Add("标题页读档没有走完存档转场");
        _loading?.CompleteFade();

        if (_loadStages.Count < 5) problems.Add($"只走了 {_loadStages.Count} 段，分帧没生效");
        if (total < 100) problems.Add($"总耗时只有 {total} ms，看起来没真的加载");
        // 加载期间必须真出帧：一帧都没有就说明加载页根本没被画出来（整段又挤回一帧了）。
        // 每段结尾让出一帧，收尾那次采样会差一帧，所以按「段数 - 2」兜底。
        // 无头模式没有渲染帧（恒为 0），这一条只在有渲染时生效。
        var expectedFrames = Math.Max(1, _loadStages.Count - 2);
        if (_loadFrames > 0 && _loadFrames < expectedFrames)
            problems.Add($"加载期间只画了 {_loadFrames} 帧，至少该有 {expectedFrames} 帧");

        foreach (var problem in problems) GD.Print($"[loadcheck] 问题：{problem}");
        GD.Print($"[loadcheck] {_loadStages.Count - 1} 段，共 {total} ms，期间 {_loadFrames} 帧，" +
                 $"每段可见={_loadStages.Take(_loadStages.Count - 1).All(stage => stage.Visible)}，" +
                 $"结束后收起={_loading is not { Visible: true }}");
        GD.Print(problems.Count == 0 ? "[loadcheck] 通过" : "[loadcheck] 失败");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    internal void StopAudio(List<AudioStream>? pendingStreams = null)
    {
        if (_audio is not { } audio) return;
        // 新场景可能已经接管按键音，旧场景只能解除自己的回调。
        if (PanelGfx.UiSound == audio.Ui) PanelGfx.UiSound = null;
        audio.Shutdown(pendingStreams);
        _audio = null;
    }

    public override void _ExitTree()
    {
        // 加载失败时主角可能尚未挂到地图，场景树不会替它回收。
        if (_player is { } player && IsInstanceValid(player) && player.GetParent() is null) player.Free();
        _heroLease?.Dispose();
        _mapLease?.Dispose();
        _outfits?.Dispose();
        _outfits = null;
        StopAudio();
    }

    private void QuitGame(int exitCode = 0)
    {
        if (GetParent() is Main main) main.QuitGame(exitCode);
        else GetTree().Quit(exitCode);
    }

    private readonly PhysicsStepClock _physicsClock = new();

    public override void _PhysicsProcess(double delta)
    {
        // 就绪是分帧跑的：加载页还在的时候世界还没建完，这一步什么都不该推进。
        if (!_worldReady) return;

        var seconds = (float)delta;
        var enabled = CanControl();
        // 菜单/剧情期间的冻结只针对「逻辑推进」：原版暂停的是战斗角色的动画与补间、
        // 特效和受击反馈（world-combat.setPaused），地图 NPC 与环境特效照常播。
        // 所以这里不关整棵 _mapRoot 的 ProcessMode，否则整张地图会一起静止。
        CombatRuntime.SetPaused("control", !enabled);
        _feedbackView?.SetPaused(!enabled || _defeated);
        _outcomes?.SetPaused(!enabled || _defeated);
        SyncDeathVisualPause(!enabled || _defeated);
        SyncStealthVisuals();
        SyncStatusColors();
        var elapsedMs = enabled ? _physicsClock.TakeMilliseconds(delta) : 0;
        if (enabled) _session.Advance(elapsedMs);

        // 按住普攻键能不能疾跑，每物理步先更新一次；这一帧有没有真的用上倍速另记，动画照着放。
        _sprintApplied = false;
        UpdateSprintInput(enabled);

        var axis = !enabled
            ? Vec2.Zero
            : MovementSolver.NormalizeAxis(CombineAxes());

        if (_awaitingInputRelease)
        {
            if (axis.X == 0f && axis.Y == 0f) _awaitingInputRelease = false;
            else axis = Vec2.Zero;
        }

        if (!enabled)
        {
            if (_storyPlaying)
            {
                _route = null;
                _combatApproach = null;
                _heroFollow = null;
                _player.UpdateMotion(Vec2.Zero, false);
            }
            if (_storyPlaying && FindAllyNode(ControlledId) is { } controlledAlly)
            {
                controlledAlly.HaltMotion();
                controlledAlly.UpdateMotion(Vec2.Zero, false);
            }
        }
        else if (ControlledId != PlayerCombatId)
        {
            StepControlledMember(axis, seconds);
        }
        else
        {
            StepPlayerMotion(axis, seconds);
        }

        if (enabled)
        {
            UpdateExitLock();
            ApplyStoryEnemyRemovals();
            SyncMapEnemies();
            UpdateStoryEncounter();
            // 正式地图里一旦有敌人（宝箱怪、景物怪、遭遇怪），战斗循环就要照常跑——
            // 原版世界战斗一直是开着的，这里此前只有竞技场与遭遇战会驱动。
            // 现在资源恢复脉冲也挂在同一个循环上（回血回蓝、仇恨衰减），
            // 所以没有敌人的地图同样要推进，否则在营地里就永远不会回血。
            UpdateCombat(elapsedMs);
            // 位移在物理步上推进，
            // 与逻辑帧上的决策分开：追近的敌人不会因为掉帧而少走一段。
            if (_enemies.Count > 0) MoveEnemies(seconds);
            foreach (var ally in _allies)
                if (ally.MemberId != ControlledId && Conditions.CanMove(ally.MemberId))
                    ally.Node.StepMotion(MovementSpeed(ally.MemberId, PlayerSpeed) * seconds);
            SeparatePartyAllies();

            // 触发器必须先于出口判定：两者的区域常常重叠（营地出口那 16×64 的
            // 剧情区就压在出口瓦片上），晚一帧就被切图抢走了。
            UpdateTriggers();
            CheckExits();
            UpdateInteraction();

            if (_bag.Revision != _questBagRevision)
            {
                _questBagRevision = _bag.Revision;
                foreach (var questId in _tracker.RefreshItemGoals(_bag))
                    GD.Print($"[quest] {questId} 物品集齐，可以回去交付了");
            }
        }

        SyncSprintPlayback();
        UpdateCamera(seconds);
    }

    /// <summary>临时：每 24 帧推一次空格，走真实输入管线验证「按键能不能翻页」。</summary>
    private bool _autoPress;

    private int _pressFrames;

    public override void _Process(double delta)
    {
        if (!_worldReady) return;

        _autoSaver?.Update((long)Time.GetTicksMsec());

        SyncAllies();

        MaybeCapturePendingCheckpoint();
        _statusHud?.Refresh();
        RefreshOverheadStatus();

        // 演出期间 CanControl 为假，物理步里的触发器轮询整段让位——但触发不能就这么丢。
        // 先把此刻本该派发的候选记进待办，等这段演完再按当时的世界状态重判补演
        //。
        if (_storyPlaying) CollectDeferredTriggers();
        _statusHud?.SetTarget(CanControl() ? CurrentTargetStatus() : null);
        SyncNameBanner();

        if (_skipButton is not null) _skipButton.Visible = CanSkipStory();

        // 菜单遮罩与关闭钮：只要有菜单页开着就一起露面（含系统页——它的画布是另一套
        // 缩放坐标，自己画的那个叉会和这里对不上，所以统一由这一个负责）。
        // 键位编辑器例外：它自己左上角就有一枚关闭钮，这枚再露出来就是画布右上角多一个叉，
        // 点下去还会把整个菜单连同编辑现场一起关掉。
        var menuOpen = MenuOpen();
        var editingLayout = _layoutEditor is { IsOpen: true };
        if (_menuBackdrop is not null) _menuBackdrop.Visible = menuOpen;
        if (_menuClose is not null) _menuClose.Visible = menuOpen && !editingLayout;
        if (_statusHud is not null) _statusHud.Visible = !menuOpen;
        // 非操作状态收起左侧的存档、地图按钮。
        var hudButtons = !menuOpen && !editingLayout && !_storyPlaying && !_defeated;
        if (_saveButton is not null) _saveButton.Visible = hudButtons;
        if (_mapButton is not null) _mapButton.Visible = hudButtons;

        if (_autoPress && ++_pressFrames % 8 == 0)
        {
            Input.ParseInputEvent(new InputEventKey { Pressed = true, Keycode = Key.Space });
            Input.ParseInputEvent(new InputEventKey { Pressed = false, Keycode = Key.Space });
        }

        if (_skipCheck && _storyPlaying && !_skipCheckFired && ++_skipCheckFrames >= 30)
        {
            _skipCheckFired = true;
            var visible = CanSkipStory();
            _story.Skip();
            GD.Print($"[skipcheck] 第 {_skipCheckFrames} 帧按下跳过：按钮可见={visible}，" +
                     $"跳过中={_story.Skipping}，节点={_story.NodeId ?? "无"}");
        }

        if (_probeFps && ++_frameCounter % 60 == 0)
            GD.Print($"[fps] 第 {_frameCounter} 帧：{Engine.GetFramesPerSecond()} fps");

        if (_shotCountdown > 0 && --_shotCountdown == 0) SaveShot();

        if (_exitCheck)
        {
            if (_map.Id != StartMapId)
            {
                GD.Print($"[exitcheck] 切图成功：{_map.Id}，落点 ({_position.X:F0}, {_position.Y:F0})");
                _exitCheck = false;
                QuitGame();
                return;
            }

            if (++_exitCheckFrames > 1200)
            {
                GD.Print($"[exitcheck] 超时：停在 ({_position.X:F0}, {_position.Y:F0})，走位状态 {_route?.State.ToString() ?? "无"}");
                _exitCheck = false;
                QuitGame(1);
                return;
            }

            if (_exitCheckFrames % 60 == 0)
                GD.Print($"[exitcheck] 第 {_exitCheckFrames} 帧，位置 ({_position.X:F0}, {_position.Y:F0})，路线 {_route?.State.ToString() ?? "无"}");
        }

        RefreshTutorial();
        if (_hud is null) return;
        _hudColumn.Visible = !menuOpen && !editingLayout && !_storyPlaying && !_defeated;
        if (_hudColumn.Visible) RefreshHudText();

        if (_actionControls is not null)
        {
            var playing = CanControl();
            _actionControls.Visible = playing;
            _stick.SetStickVisible(playing);
            if (playing)
                _actionControls.SetInteraction(_nearNpc switch
                {
                    null => "",
                    { ChestKind: not null } => "开箱",
                    { Spring: true } => "饮水",
                    _ => "交谈",
                });
            RefreshShortcutPage();
        }

        ProjectEquipment();

        if (CanControl()) _session.GroundLoot.Advance(_map.Id, (int)(delta * 1000.0));
        if (CanControl()) CollectGroundLoot();
        SyncGroundLoot();

        _pickupMessages.SetPaused(!CanControl());
        _pickupMessages.Tick((long)Time.GetTicksMsec(), (int)(delta * 1000.0));
        _groundLootView.SetPaused(!CanControl());

        TickHudNotice((float)(delta * 1000.0));
    }

    private bool CanControl() =>
        !_loadingWorld && !_audioSuspended && _layoutEditor is not { IsOpen: true } &&
        !_defeated && _defeatPanel is not { IsOpen: true } &&
        !IsAnyPanelOpen() && !_storyPlaying && !_dialogue.Visible && !_choice.Visible && !_questPopup.Visible;

    private readonly HudShortcutSlot[] _shortcutSlots = new HudShortcutSlot[ShortcutLayout.SlotCount];

    private readonly SkillPlayback?[] _shortcutActions = new SkillPlayback?[ShortcutLayout.SlotCount];

    private (string Owner, SkillConfiguration Skills, int Version, int BagRevision)? _shortcutSource;

    private PlayerCombatPort? _shortcutPort;

    private bool _audioSuspended;

    private (string? Music, string? Ambience)? _storyAudioBaseline;

    private WorldSnapshotState? _pendingWorldRestore;

    private (int PhysicalAttack, int MagicAttack, int PhysicalDamageRate, int MagicDamageRate,
        int StealthDamageRate, int MaxHealth, PrimaryAttributes Primary)? ActorAttributesOf(string id)
    {
        var isPlayer = id == PlayerCombatId;
        var member = isPlayer ? null : _party?.Get(id);
        var enemy = isPlayer || member is not null ? null : FindEnemy(id);
        if (!isPlayer && member is null && enemy is null) return null;

        var passives = PassivesOf(id);
        int Attribute(string key, int original) => Math.Max(0, Conditions.Attribute(id, key, original, passives));
        var fighter = isPlayer ? _playerFighter : member is not null ? member.Panel.ToFighter() : enemy!.Fighter;
        var panel = isPlayer ? _panel : member?.Panel;

        return (
            Attribute("physicalAttack", panel?.PhysicalAttack ?? fighter.PhysicalAttack),
            Attribute("magicAttack", panel?.MagicAttack ?? fighter.MagicAttack),
            Attribute("physicalDamageRate", 0),
            Attribute("magicDamageRate", 0),
            Conditions.Attribute(id, "stealthAttackEnabled", 0, passives) > 0
                ? Conditions.Attribute(id, "stealthDamageRate", 0, passives)
                : 0,
            Attribute("maxHealth", panel?.MaxHealth ?? fighter.MaxHealth),
            panel?.Attributes ?? new PrimaryAttributes());
    }

    private readonly AttackProcExecutor _attackProcs = new();

    private CombatEffectExecutor? _effectExecutor;

    private SceneEffectPort? _effectPort;

    private readonly HashSet<string> _dealtDamage = [];

    /// <summary>
    /// 当前锁定的攻击目标：按下攻击时锁到当前选中目标，
    /// 目标消失／不可瞄准／团灭与复活收尾时清空；进世界快照。
    /// </summary>
    private string? _focusTargetId;

    private int _damageCount;

    private CombatThreatSystem ThreatSystem => _threat ??= new CombatThreatSystem(new ThreatPort(this));

    private static readonly string[] AttackProcKeys =
    [
        "windStrikeChance", "fireSplashChance", "frostStrikeChance",
        "divineStrikeChance", "darknessStrikeChance", "poisonStrikeChance",
    ];

    private static readonly string[] NonNegativeKeys =
    [
        .. AttackProcKeys,
        "maxHealth", "maxMana", "healthRecoveryPerPulse", "manaRecoveryPerPulse",
        "manaCostRate", "manaCostReductionRate",
        "physicalAttack", "magicAttack", "defense", "defenseRate", "healingPowerRate",
        "threatGenerationRate", "threatReductionRate", "sightBonusUnits",
        "bloodThirstChance", "bloodThirstLifeDrainPerThousand", "bloodThirstManaRecovery",
        "revengeChance", "cooldownResetChance", "defenseCooldownResetChance",
        "offhandAttackChance", "frenzyAttackChance",
    ];

    public BattleContent BattleContent => _battle ??= _loader.Battle;

    public Func<double> RandomSource => _random.NextDouble;

    /// <summary>
    /// 「压在人物之上」的层号。原版按层深度排；这里沿用地图自己的三档
    /// （地面 -1000／人物按 Y／树冠 1000），取比树冠高一档。
    /// 注意 Godot 的 CanvasItem 层号上限是 4096，不能随手写个大数。
    /// </summary>
    private const int AboveCharactersZIndex = 1001;

    private readonly Dictionary<int, FlightVisual> _flights = [];

    private bool _combatNotices;

    private readonly Dictionary<string, List<string>> _summonsByOwner = [];

    private int _summonSerial;

    private CombatController? _playerCombat;

    private Inotia4.Rendering.CombatFeedbackView? _feedbackView;

    private Inotia4.Rendering.WardrobeOutfits? _outfits;

    private Inotia4.Domain.Content.ActorDefinition _heroBase = null!;

    private Inotia4.Rendering.WardrobeOutfits.Outfit? _playerOutfit;

    private Inotia4.Rendering.CombatOutcomeView? _outcomes;

    private SceneActionPort? _actionPort;

    private CombatActionDispatcher? _dispatcher;

    public bool StoryPlaying => _storyPlaying;

    public string PlayerFacing => _player.Facing;

    public Rect MapBounds => _grid.Bounds;

    public CombatState PlayerActionState => _playerCombat?.ActionState() ?? CombatState.Idle;

    private ResolvedBasicAttack? _playerAttack;

    public Action<string, string>? EffectSpawnedHook;

    public Inotia4.Domain.Content.SkillCatalog SkillCatalog => _loader.Skills;

    public int PlayerMana => _hero?.Player.Mana ?? 0;

    public int PlayerHealth => _playerHealth;

    public bool PlayerHasOffhandShield =>
        WardrobeRules.HasOffhandShield(_loader.Items,
            _bag.EquipmentItems(_bag.EquipmentFor(PlayerCombatId)), _loader.Wardrobe.DefaultShield);

    /// <summary>
    /// 全场的技能冷却账本。
    /// 它读会话时钟，所以归会话所有：读档回来这一场技能还该在冷却里。
    /// </summary>
    private CombatCooldownStore _cooldowns => _session.Cooldowns;

    private readonly Dictionary<string, string> _memberEquipmentSignatures = [];

    private string _playerEquipmentSignature = string.Empty;

    private int _playerDispatchedFrames;

    private int _playerContacts;

    private Vec2? _combatApproach;

    /// <summary>
    /// 挑出身边的交互对象： 用曼哈顿距离 24 像素，最近的一个胜出；
    /// 有任务槽的 NPC 优先于普通闲话对象（任务目标与交付人可能摆在同一点，
    /// 目标没记满前必须选得中目标）。
    ///
    /// 距离档：宝箱只认 24 像素；其余对象也是人形范围 24 像素，
    /// 只有碰撞盒比人形大的机关（路障、栅栏、大门）才允许脚底方框贴着碰撞盒
    /// （空隙 ≤ 8 像素）。旧口径对所有带碰撞盒的角色都套 48 像素兜底，
    /// 普通 NPC 隔着几格也会抢走攻击键，这就是误触的来源。
    /// </summary>
    /// <summary>
    /// 除了任务槽之外，这个物件还有没有别的可交互理由。对应 「交互候选」那套判定：
    /// 带提示、带交互目标、是宝箱／泉水、是商店摊位、有 NPC 功能（拔剑、旅馆、复活），
    /// 是融合器，或者写了描述（描述就是那句闲聊台词）。任务目标物本身也算——交互即推进。
    ///
    /// 一条都不满足的就是纯装饰：火把、尸体、柴堆、门板。它们不该进候选，
    /// 否则战斗里按攻击键会先撞上这些东西。
    /// </summary>
    /// <summary>
    /// 当过任务发布人／交付人的 actor 与角色编号。这些 NPC 即使当前没有任务槽
    /// （任务还没解锁、或处于隐藏任务阶段）也必须留在交互候选里——
    /// 剧情里「去找某某人说话」这一步不能因为过滤装饰物而断掉。
    /// </summary>
    private HashSet<string>? _questActors;

    public string CurrentMapId => _map.Id;

    public bool StageActive => _stage.Active;
}

public sealed class SceneWorldCommands(Inotia4.Scenes.WorldScene scene) : IWorldCommandSink
{
    public void Apply(StoryWorldCommand command) => scene.ApplyStoryCommand(command);

    public void DropItem(string map, float x, float y, string item, int quantity)
    {
        for (var index = 0; index < quantity; index += 1)
            scene.SpawnStoryDrop(map, x, y, item);
    }
}
