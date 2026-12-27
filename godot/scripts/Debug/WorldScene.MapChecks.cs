using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Inotia4.Application;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>租约回归：连续切若干张图再原路走回来，贴图数必须回到基线。
    /// 回不去就说明有租约没还——这正是「切图不释放」那个洞的守门用例。
    /// </summary>
    private void RunTextureAudit(int mapCount)
    {
        var baseline = _textures.Count;

        var ids = new List<string>();
        var scanned = 0;
        foreach (var entry in _loader.World.Maps)
        {
            if (ids.Count >= mapCount || ++scanned > 120) break;
            if (_loader.LoadMap(entry.Id).Features.Length >= 20) ids.Add(entry.Id);
        }

        GD.Print($"[tex] 基线 {baseline} 张（{_textures.ImageCount} 张留像素），往返 {ids.Count} 张图：" +
                 string.Join(", ", ids));

        foreach (var id in ids.Concat(ids.AsEnumerable().Reverse()))
        {
            var map = _loader.LoadMap(id);
            var spawn = FindStandable(new CollisionGrid(map), new Vec2(map.Width / 2f, map.Height / 2f));
            LoadMap(id, spawn, "south");
        }

        LoadMap(StartMapId, StartPosition, "south");

        var after = _textures.Count;
        var passed = after <= baseline;
        GD.Print($"[tex] {ids.Count * 2} 次切图后 {after} 张（{_textures.ImageCount} 张留像素），" +
                 $"{(passed ? "通过" : "泄漏")}");
        QuitGame(passed ? 0 : 1);
    }

    // 把主角放到每个问题出口格中央，按正常出口处理完成转场，再实际走一步。
    private async void BeginLandingCheck()
    {
        _autoSaver.Suspend();
        var checkedExits = 0;
        try
        {
            foreach (var source in _loader.World.Maps)
            foreach (var exit in _loader.LoadMap(source.Id).Exits)
            {
                var requested = new Vec2(exit.Spawn.X, exit.Spawn.Y);
                if (new CollisionGrid(_loader.LoadMap(exit.Destination)).CanStand(requested)) continue;

                var gate = new Vec2(exit.X + exit.Width / 2, exit.Y + exit.Height / 2);
                LoadMap(source.Id, gate, exit.Facing);
                _exitLocked = false;
                CheckExits();
                for (var tick = 0; _loadingWorld && tick < 360; tick++)
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

                var arrived = _position;
                var canMove = new[] { new Vec2(2, 0), new Vec2(-2, 0), new Vec2(0, 2), new Vec2(0, -2) }
                    .Any(MovePlayer);
                GD.Print($"[landingcheck] {source.Id} → {_map.Id} ({requested.X},{requested.Y}) → " +
                         $"({arrived.X},{arrived.Y}) 移动={canMove}");
                if (_loadingWorld || _map.Id != exit.Destination || !_grid.CanStand(arrived) ||
                    !_exitLocked || _exitLockAnchor != arrived || !canMove)
                    throw new InvalidOperationException($"从 {source.Id} 的 {gate} 切图后落位失败");
                checkedExits++;
            }
            GD.Print($"[landingcheck] {checkedExits} 个异常落点已验证");
            QuitGame();
        }
        catch (Exception error)
        {
            GD.PushError(error.Message);
            QuitGame(1);
        }
    }

    private void BeginExitCheck()
    {
        _exitCheck = true;
        if (_map.Exits.Length == 0)
        {
            GD.Print("[exitcheck] 这张图没有出口");
            QuitGame(1);
            return;
        }

        var nearest = _map.Exits
            .OrderBy(exit => GoalQuery.Distance(_position, new Vec2(exit.X + exit.Width / 2f, exit.Y + exit.Height / 2f)))
            .First();

        var target = new Vec2(nearest.X + nearest.Width / 2f, nearest.Y + nearest.Height / 2f);
        _route = new WalkRoute(_grid, _position, target, MovementSpeed(PlayerCombatId, PlayerSpeed));
        GD.Print($"[exitcheck] 自动走向最近的出口 ({target.X:F0}, {target.Y:F0}) -> {nearest.Destination}");
    }

    /// <summary>
    /// 无头验证演出期间的触发排队：演出中踩进区域、
    /// 或演出中条件才成立的触发不会丢——先记进待办，收尾后按当时的世界状态补演一次，
    /// 且只补一次（占用／边沿照常记账，不会自循环）。
    ///
    /// 跑法：<c>--map leap-gate-district-a474941a --defercheck</c>。这张图上
    /// <c>event-74</c> 是 repeat 的区域事件，条件是 quest-57 进行中。
    /// </summary>
    private async void BeginDeferCheck()
    {
        _hold = true;
        _journal.Apply(QuestCommand.Accept("quest-57", source: "debug"));

        async Task Wait(int frames)
        {
            for (var index = 0; index < frames; index += 1)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }

        _storyPlaying = true;
        _session.Moved(new Vec2(240f, 376f), "south");
        _player.Position = new Vector2(240f, 376f);
        _route = null;
        _combatApproach = null;

        await Wait(16);
        var queued = _deferredTriggers.Contains("event-74");
        var notStarted = !_journal.EventStarted("event-74");
        GD.Print($"[defercheck] 演出中排队={queued}（待办 {_deferredTriggers.Count} 项），" +
                 $"尚未开演={notStarted}，起演次数={_debugTriggerFires}");

        _storyPlaying = false;
        var fired = false;
        for (var frame = 0; frame < 120; frame += 1)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (_debugTriggerFires < 1) continue;
            fired = true;
            break;
        }

        GD.Print($"[defercheck] 收尾后补演={fired}，起演次数={_debugTriggerFires}");

        // ③ 不能自循环：人还站在区域里，但占用已记，不该再演第二次。
        await Wait(120);
        var total = _debugTriggerFires;
        GD.Print($"[defercheck] 再等 120 帧，起演次数={total}（应为 1）");

        var ok = queued && notStarted && fired && total == 1;
        GD.Print($"[defercheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }

    /// <summary>
    /// 从当前地图最近的出口往返，检查罗盘、银翼、罗盘三次换图的遮盖、报地名和收尾。
    /// 跑法：<c>--transitioncheck</c>（默认在开局的黑暗骑士团营地）。
    /// </summary>
    private async void BeginTransitionCheck()
    {
        _hold = true;
        _autoSaver.Suspend();
        var problems = new List<string>();
        for (var frame = 0; frame < 120 && _loading is { Visible: true }; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var exit = _map.Exits
            .OrderBy(e => GoalQuery.Distance(_position, new Vec2(e.X + e.Width / 2f, e.Y + e.Height / 2f)))
            .FirstOrDefault();
        if (exit is null)
        {
            GD.Print("[transitioncheck] 当前地图没有出口");
            QuitGame(1);
            return;
        }

        var start = _map.Id;
        var position = _position;
        var facing = _session.Facing;
        var spawn = new Vec2(exit.Spawn.X, exit.Spawn.Y);
        await CheckTransition(exit.Destination, spawn, exit.Facing, false, problems);
        if (problems.Count == 0) await CheckTransition(start, position, facing, true, problems);
        if (problems.Count == 0) await CheckTransition(exit.Destination, spawn, exit.Facing, false, problems);
        foreach (var problem in problems) GD.Print($"[transitioncheck] 问题：{problem}");
        GD.Print(problems.Count == 0 ? "[transitioncheck] 通过" : "[transitioncheck] 失败");
        QuitGame(problems.Count == 0 ? 0 : 1);
    }

    private async Task CheckTransition(string mapId, Vec2 spawn, string facing, bool silverWings, List<string> problems)
    {
        var destination = _loader.LoadMap(mapId);
        var origin = _map.Id;
        var transition = _transition;
        LoadMapWithTransition(mapId, spawn, facing);

        if (!_loadingWorld) problems.Add("转场开始后没有冻住操作");
        if (transition is not { Active: true }) problems.Add("转场画面没显示");
        else if (transition.SilverWings != silverWings) problems.Add("罗盘和银翼没有按顺序轮换");
        else if (transition.Title != destination.Name)
            problems.Add($"地名卡写的是「{transition.Title}」，应是「{destination.Name}」");
        if (_loading is { Visible: true }) problems.Add("换图还在显示旧的进度条加载页");
        if (_map.Id != origin || transition is { Covered: true }) problems.Add("转场开始时应仍显示原场景");

        var swapped = false;
        for (var frame = 0; frame < 240; frame += 1)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (_map.Id != origin)
            {
                swapped = true;
                break;
            }
        }
        if (!swapped) problems.Add("转场中没有换图");
        if (transition is not { Active: true, Covered: true }) problems.Add("换图时地图未完全盖住场景");
        var frozenAtSwap = _loadingWorld;
        if (!frozenAtSwap) problems.Add("换图后转场立刻放开了操作（地名卡还没演完）");

        for (var frame = 0; frame < 600 && _loadingWorld; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (_loadingWorld) problems.Add("转场没有收尾");
        if (transition is { Active: true } or { Covered: true }) problems.Add("转场收尾后遮罩还留着");
        if (_map.Id != mapId) problems.Add($"落地地图是 {_map.Id}，应为 {mapId}");

        for (var frame = 0; frame < 24; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (_nameBanner is { Showing: true }) problems.Add("地名卡之后顶部名条又重复报了一遍");

        GD.Print($"[transitioncheck] {(silverWings ? "银翼" : "罗盘")} {origin} → {_map.Id}（{destination.Name}），" +
                 $"换图={swapped}，转场中冻结={frozenAtSwap}，旧加载页可见={_loading is { Visible: true }}，" +
                 $"名条重复={_nameBanner is { Showing: true }}");
    }

    private async void BeginExitDiagnose()
    {
        _hold = true;
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        var exit = _map.Exits
            .OrderBy(e => GoalQuery.Distance(_position, new Vec2(e.X + e.Width / 2f, e.Y + e.Height / 2f)))
            .FirstOrDefault();
        if (exit is null)
        {
            GD.Print("[exitdiagnose] 当前地图没有出口");
            QuitGame(1);
            return;
        }

        var target = new Vec2(exit.X + exit.Width / 2f, exit.Y + exit.Height / 2f);
        _session.Moved(new Vec2(target.X - 8f, target.Y), _player.Facing);
        _player.Position = new Vector2(_position.X, _position.Y);
        GD.Print($"[exitdiagnose] 地图 {_map.Id}（{_map.Exits.Count()} 个出口），挪到 ({_position.X:F0},{_position.Y:F0})，" +
                 $"目标出口 {exit.X},{exit.Y} → {exit.Destination}");

        var moved = false;
        for (var frame = 0; frame < 240; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (frame % 40 == 0)
            {
                var distance = GoalQuery.Distance(_position, target);
                GD.Print($"[exitdiagnose] 第 {frame} 帧：位置 ({_position.X:F0},{_position.Y:F0}) 距出口 {distance:F0}px，" +
                         $"演出中={_storyPlaying} 出口锁={_exitLocked}(锚 {_exitLockAnchor.X:F0},{_exitLockAnchor.Y:F0}) " +
                         $"载图中={_loadingWorld} 出口开={_session.StoryWorld.ExitEnabled(_map.Id, exit)} " +
                         $"压格={OverlapsFoot(_position, exit)} 地图={_map.Id}");
            }

            if (_map.Id == exit.Destination) { moved = true; break; }
        }

        GD.Print(moved ? "[exitdiagnose] 已切图" : "[exitdiagnose] 240 帧内没有切图");
        QuitGame(moved ? 0 : 1);
    }

    /// <summary>
    /// 端到端走一遍「营地 → 影子丛林」：踩进剧情区触发 event-1，让演出自动跑完，
    /// 断言收尾提交后正式世界真的换成 shadow-forest-west（否则玩家会卡在营地出不去）。
    /// </summary>
    /// <summary>
    /// 触发器 repeat 自检（event-74：leap-gate-district 的 repeat 区域事件，条件是
    /// quest-57 进行中）。第一次踩进区域触发、自动播完收尾；原地不动不能重播；
    /// 走出区域（占用放下）再走回来，同一段戏要能第二次起演——对应
    /// occupiedRegions 加 handled(!repeat && completed) 的组合。
    /// </summary>
    private async void BeginTriggerCheck()
    {
        _hold = true;
        _journal.Apply(QuestCommand.Accept("quest-57", source: "debug"));

        async Task<bool> WaitFire(int count, int frames)
        {
            for (var frame = 0; frame < frames; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                if (_debugTriggerFires >= count) return true;
            }

            return false;
        }

        async Task WaitIdle(int frames)
        {
            for (var frame = 0; frame < frames; frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }

        void Teleport(float x, float y)
        {
            _session.Moved(new Vec2(x, y), "south");
            _player.Position = new Vector2(x, y);
            _route = null;
            _combatApproach = null;
        }

        Teleport(240f, 376f);
        var first = await WaitFire(1, 600);
        GD.Print($"[triggercheck] 第一次触发={first}");

        for (var frame = 0; frame < 600 && _storyPlaying; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await WaitIdle(30);
        var doneOnce = _journal.EventDone("event-74");
        GD.Print($"[triggercheck] 收尾完成={doneOnce}，起演次数={_debugTriggerFires}");

        await WaitIdle(60);
        var replayed = _debugTriggerFires > 1;
        GD.Print($"[triggercheck] 原地重播={replayed}（应为 False）");

        Teleport(240f, 200f);
        await WaitIdle(30);
        Teleport(240f, 376f);
        var second = await WaitFire(2, 600);
        GD.Print($"[triggercheck] 走开再回来第二次触发={second}，起演次数={_debugTriggerFires}");

        var ok = first && doneOnce && !replayed && second && _debugTriggerFires == 2;
        GD.Print($"[triggercheck] 通过={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private async void BeginPopupShot()
    {
        _questPopup.AutoConfirm = false;
        var arguments = OS.GetCmdlineUserArgs();
        var index = Array.IndexOf(arguments, "--popupshot");
        var questId = index + 1 < arguments.Length && !arguments[index + 1].StartsWith("--")
            ? arguments[index + 1]
            : "cardinal-summons";
        var quest = _loader.Campaign.FindQuest(questId);
        if (quest is null)
        {
            GD.Print($"[popupshot] 任务表里没有 {questId}");
            QuitGame(1);
            return;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _ = _questPopup.ShowAsync(quest, "start");
        GD.Print($"[popupshot] {questId} 已摆出，配 --hold --shot 截图");
    }

    private async void BeginStoryFlowCheck()
    {
        _hold = true;
        _session.Moved(new Vec2(388f, 320f), _player.Facing);
        _player.Position = new Vector2(_position.X, _position.Y);

        var problems = new List<string>();
        for (var frame = 0; frame < 3600; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (frame > 120 && !_storyPlaying && _map.Id != "shadow-camp") break;
        }

        if (_storyPlaying) problems.Add("演出没有结束");
        if (_map.Id != "shadow-forest-west") problems.Add($"正式世界仍是 {_map.Id}");
        GD.Print($"[storyflowcheck] 结束：演出 {(_storyPlaying ? "仍在进行" : "已结束")}，" +
                 $"正式世界 {_map.Id} ({(int)_position.X},{(int)_position.Y})，" +
                 $"v{_session.Visit}");

        if (problems.Count == 0)
        {
            GD.Print("[storyflowcheck] 通过");
            QuitGame();
        }
        else
        {
            GD.Print($"[storyflowcheck] 未通过：{string.Join("；", problems)}");
            QuitGame(1);
        }
    }

    private async void BeginPopupCheck()
    {
        // 无头/自动模式里 AutoConfirm 会让 ShowAsync 直接早退、正文根本不渲染；
        // 这条自检要看的就是渲染出来的文本，必须真把它摆出来。
        _questPopup.AutoConfirm = false;

        var quest = _loader.Campaign.FindQuest("grafton-mission");
        if (quest is null)
        {
            GD.Print("[popupcheck] 任务表里没有 grafton-mission");
            QuitGame(1);
            return;
        }

        // 先用最长的任务描述（露娜那条 156 字）把窗撑到上限，再用最少的奖励行收窄。
        // 两个窗的高度必须由各自的文字算出来——沿用上一个窗的高度就会「有时候特别大、
        // 底下空一大片」，这是实际报过的问题。cardinal-summons 是玩家实际报过尺寸的窗。
        var longQuest = _loader.Campaign.FindQuest("cardinal-summons") ?? quest;
        _ = _questPopup.ShowAsync(longQuest, "start");
        for (var frame = 0; frame < 5; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var panel = _questPopup.GetNode<PanelContainer>("Panel");
        var viewport = GetViewport().GetVisibleRect();
        var longSize = panel.Size;
        GD.Print($"[popupcheck] 视口 {viewport.Size}，弹窗控件 rect={_questPopup.GetRect()}，" +
                 $"长描述窗 global={panel.GlobalPosition} size={longSize}");

        _questPopup.Visible = false;

        var prologue = _loader.Campaign.FindQuest("quest-381");
        if (prologue is not null)
        {
            var receipt = new RewardReceipt();
            foreach (var item in prologue.Rewards?.Items ?? [])
                receipt.Items.Add(new RewardItem(item.Item, item.Quantity));
            try
            {
                _ = _questPopup.ShowAsync(prologue, "complete", receipt);
            }
            catch (Exception error)
            {
                GD.Print($"[popupcheck] 弹奖励窗抛错：{error}");
                QuitGame(1);
                return;
            }
            for (var frame = 0; frame < 5; frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            var body = _questPopup.BodyText;
            var named = body.Contains("再生药水（特大） ×3");
            var shortSize = panel.Size;
            GD.Print($"[popupcheck] 完成窗 size={shortSize}（长描述窗 {longSize}）");

            var sized = MathF.Abs(shortSize.X - longSize.X) < 1f &&
                        MathF.Abs(longSize.X - 540f) < 1f &&
                        longSize.Y <= 437f && longSize.Y >= 180f &&
                        shortSize.Y < longSize.Y && shortSize.Y >= 180f;
            GD.Print($"[popupcheck] 尺寸按内容计算={sized}");

            var raw = body.Contains("life-potion-xl");
            GD.Print($"[popupcheck] 奖励行显示名称={named}，残留生料 id={raw}");
            if (!named || raw || !sized) { QuitGame(1); return; }
        }

        if (!_hold) QuitGame();
    }

    /// <summary>
    /// 无头验证「剧情区压在出口瓦片上」这一条：把玩家挪进营地东侧的 event-1 触发区
    /// （(384,304) 16×64，正压在通往影子丛林的出口上）。触发器起剧情后，同一帧的
    /// 出口判定不能把图切走——否则 LoadMap 会顺手 release 舞台，演员当场消失。
    /// </summary>
    private async void BeginStoryBlockCheck()
    {
        _autoStory = false;

        _session.Moved(new Vec2(388f, 320f), _player.Facing);
        _player.Position = new Vector2(_position.X, _position.Y);
        _route = null;
        _combatApproach = null;

        var started = false;
        for (var frame = 0; frame < 240; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (!_storyPlaying) continue;
            started = true;
            break;
        }

        if (!started)
        {
            GD.Print("[storyblockcheck] 240 帧内没有触发剧情");
            QuitGame(1);
            return;
        }

        for (var frame = 0; frame < 90; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (_stage.ActorsSnapshot().ContainsKey("darius")) break;
        }

        var problems = new List<string>();
        if (!_stage.Active) problems.Add("舞台被释放了");
        if (_stage.StageMapId != "shadow-forest-west") problems.Add($"舞台地图是 {_stage.StageMapId ?? "无"}");
        if (_map.Id != "shadow-camp") problems.Add($"正式世界被切到了 {_map.Id}");
        if (!_stage.ActorsSnapshot().ContainsKey("darius")) problems.Add("舞台上没有卓拉德");

        GD.Print($"[storyblockcheck] 剧情中：舞台 {_stage.StageMapId ?? "无"}，" +
                 $"正式世界 {_map.Id}，演员 {_stage.ActorsSnapshot().Count} 个，" +
                 $"卓拉德{(_stage.ActorsSnapshot().ContainsKey("darius") ? "在场" : "缺席")}");

        if (problems.Count == 0)
        {
            GD.Print("[storyblockcheck] 通过");
            if (!_hold) QuitGame();
        }
        else
        {
            GD.Print($"[storyblockcheck] 未通过：{string.Join("；", problems)}");
            QuitGame(1);
        }
    }

    private async void BeginUnpackCheck()
    {
        _hold = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        // 这张图在包里是别名：和同目录 summon-offering-east 逐字节相同，包里只存了后者。
        const string DuplicateSample =
            "assets/characters/enemy-dark-forces-of-evil-1/skill-monster-summon-offering-north-normal.png";

        var problems = new List<string>();
        Inotia4.Debug.ContentCacheCheck.Run(problems);
        var root = ProjectSettings.GlobalizePath("user://game_data");
        var mark = System.IO.Path.Combine(root, ".ready");
        var world = System.IO.Path.Combine(root, "content", "world.json");

        GD.Print($"[unpackcheck] 目录 {root}");
        if (!System.IO.File.Exists(mark)) problems.Add("没有版本标记 .ready");
        if (!System.IO.File.Exists(world)) problems.Add("content/world.json 没解出来");

        var files = System.IO.Directory.Exists(root)
            ? System.IO.Directory.GetFiles(root, "*", System.IO.SearchOption.AllDirectories).Length
            : 0;
        GD.Print($"[unpackcheck] 已解出 {files} 个文件（整包 12200，按需的话应该少一个量级）");
        GD.Print($"[unpackcheck] 解包累计 {ContentRoot.ExtractedFiles} 次、" +
                 $"{ContentRoot.ExtractMicroseconds / 1000.0:F0} 毫秒" +
                 $"（读包 {ContentRoot.ReadMicroseconds / 1000.0:F0}，写盘 {ContentRoot.WriteMicroseconds / 1000.0:F0}）");

        if (Inotia4.Application.PackedContent.Open("res://game_data.zip") is { } pack)
        {
            var t0 = Time.GetTicksUsec();
            var probeEntry = ContentRoot.PackEntry("assets/ui/status/overhead-frame.png");
            for (var i = 0; i < 10; i += 1) pack.Read(probeEntry);
            var t1 = Time.GetTicksUsec();
            GD.Print($"[unpackcheck] 读取器：10 次小文件共 {(t1 - t0) / 1000} 毫秒（每次 {(t1 - t0) / 10000.0:F2} 毫秒）");

            var duplicateEntry = ContentRoot.PackEntry(DuplicateSample);
            var canonical = pack.CanonicalOf(duplicateEntry);
            GD.Print($"[unpackcheck] 重复素材 {duplicateEntry} → {canonical ?? "（无别名）"}（共 {pack.AliasCount} 条）");
            if (canonical is null) problems.Add("内容包里没有重复素材别名（包没去重？）");
            pack.Dispose();
        }

        var devRoot = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "public"));
        foreach (var relative in new[]
                 {
                     "content/world.json", "content/items.json",
                     "assets/ui/status/overhead-frame.png",
                     DuplicateSample,
                 })
        {
            ContentRoot.Resolve(relative);
            var packedRelative = ContentRoot.PackEntry(relative);
            var here = System.IO.Path.Combine(root, packedRelative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            var there = System.IO.Path.Combine(devRoot, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (!System.IO.File.Exists(here) || !System.IO.File.Exists(there)) continue;

            var same = false;
            if (relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                // 包里是打包时转的无损 WebP，和源 PNG 比解码后的像素。
                using var extracted = Godot.Image.LoadFromFile(here);
                using var source = Godot.Image.LoadFromFile(there);
                if (extracted is not null && source is not null)
                {
                    if (extracted.GetFormat() != Godot.Image.Format.Rgba8)
                        extracted.Convert(Godot.Image.Format.Rgba8);
                    if (source.GetFormat() != Godot.Image.Format.Rgba8)
                        source.Convert(Godot.Image.Format.Rgba8);
                    same = extracted.GetWidth() == source.GetWidth()
                           && extracted.GetHeight() == source.GetHeight()
                           && extracted.GetData().AsSpan().SequenceEqual(source.GetData());
                }
                GD.Print($"[unpackcheck] 像素比对 {relative}：{(same ? "一致" : "不一致")}");
            }
            else
            {
                same = System.IO.File.ReadAllBytes(here)
                    .AsSpan().SequenceEqual(System.IO.File.ReadAllBytes(there));
                GD.Print($"[unpackcheck] 字节比对 {relative}：{(same ? "一致" : "不一致")}");
            }
            if (!same) problems.Add($"{relative} 解出来跟源文件不一致");
        }
        if (files <= 0) problems.Add("一个文件都没解出来");
        if (files > 3000) problems.Add($"解出 {files} 个文件，按需解包没生效（像整包解）");

        if (problems.Count > 0)
        {
            foreach (var problem in problems) GD.Print($"[unpackcheck] 问题：{problem}");
            QuitGame(1);
            return;
        }

        GD.Print("[unpackcheck] 通过：只解了用到的那一小部分");
        QuitGame(0);
    }

    private async void BeginEffectShot(string name)
    {
        for (var frame = 0; frame < 600 && !_worldReady; frame += 1)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (!_loader.Battle.AttackEffects.TryGetValue(name, out var directions) ||
            directions.Clips.Count == 0)
        {
            GD.Print($"[effectshot] 内容里没有特效 {name}（或它没有片段）");
            QuitGame(1);
            return;
        }

        var clip = directions.Clips.TryGetValue("south", out var south)
            ? south
            : directions.Clips.Values.First();

        var effect = EffectSprite.Create(clip, _heroLease, _position.X, _position.Y,
            loop: true, destroyOnFinish: false);
        if (effect is null)
        {
            GD.Print($"[effectshot] 特效 {name} 建不出来");
            QuitGame(1);
            return;
        }

        AddChild(effect);
        GD.Print($"[effectshot] {name}：帧 {clip.FrameWidth}×{clip.FrameHeight}，" +
                 $"{clip.Frames} 帧，采样比例 {EffectSprite.ScaleFor(clip):P0}，" +
                 $"当前贴图 {_textures.Bytes / 1048576.0:F1} MB");

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SaveShot();
    }

    private async void BeginTexCheck(int frames)
    {
        if (frames > 0)
            for (var i = 0; i < frames; i += 1)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (i % 300 == 299)
                    GD.Print($"[texcheck] 第 {i + 1} 帧：当前 {_textures.Bytes / 1048576.0:F1} MB，" +
                             $"峰值 {_textures.PeakBytes / 1048576.0:F1} MB");
            }
        else
        {
            _hold = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        var megabytes = _textures.Bytes / 1048576.0;
        GD.Print($"[texcheck] {_map.Id}：贴图 {_textures.Count} 张，" +
                 $"当前 {megabytes:F1} MB，峰值 {_textures.PeakBytes / 1048576.0:F1} MB，" +
                 $"保留像素 {_textures.ImageCount} 张");

        var index = 0;
        foreach (var (name, width, height, bytes) in _textures.Largest(10))
        {
            index += 1;
            GD.Print($"[texcheck] {index,2}. {bytes / 1048576.0,6:F1} MB  {width}×{height}  {name}");
        }

        GD.Print("[texcheck] 注：换装／闪避的合成条带不走这个缓存，未计入");

        if (frames <= 0) QuitGame(0);
    }
}
