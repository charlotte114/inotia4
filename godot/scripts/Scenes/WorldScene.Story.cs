using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Story;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void RestoreStoryAudioBaseline()
    {
        if (_storyAudioBaseline is not { } baseline) return;
        _storyAudioBaseline = null;
        try
        {
            _audio?.RestoreStoryAudio(baseline.Music, baseline.Ambience);
        }
        catch (InvalidOperationException error)
        {
            GD.PushWarning($"[story] 恢复音轨失败：{error.Message}");
        }
    }

    private void ShowInitialCurtain(string scriptId)
    {
        if (_fade is null) return;

        var map = EntryStageMap(scriptId);
        if (map is null || map.Length == 0 || map == _map?.Id) return;

        _fadeTween?.Kill();
        _fadeTween = null;
        _fade.Color = new Color(0f, 0f, 0f, 1f);
        _fade.Modulate = new Color(1f, 1f, 1f, 1f);
        _initialCurtain = true;
    }

    private string? EntryStageMap(string scriptId)
    {
        if (!_loader.Campaign.Scripts.TryGetValue(scriptId, out var script)) return null;

        foreach (var node in script.Nodes)
        {
            if (node.Id != script.Entry) continue;

            foreach (var item in node.Presentation)
            {
                if (StoryType.Of(item) != "stage") continue;
                var map = StoryType.Text(item, "map");
                if (map.Length > 0) return map;
            }
        }

        return null;
    }

    private void ClearInitialCurtain()
    {
        if (!_initialCurtain) return;

        _initialCurtain = false;
        _fadeTween?.Kill();
        _fadeTween = null;
        _fade.Modulate = new Color(1f, 1f, 1f, 0f);
    }

    private async void ContinueStory()
    {
        if (_storyPlaying)
        {
            _storyResumeQueued = false;
            GD.PushWarning("[story] 上一段演出还没收尾，忽略续播");
            return;
        }

        _storyResumeQueued = false;
        await RunStoryLoop();
    }

    /// <summary>
    /// 从导演当前所在的节点往下演到「剧本结束」或「停在遭遇战」。
    ///
    /// 停在 <c>waitEncounter</c> 时**不**记事件完成：那一段的运行状态是 waiting，
    /// 结果回来后续播，最后才在 <c>end</c> 上落账。
    /// </summary>
    /// <summary>
    /// 跳过钮能不能露面。逐项对应条件：演出中、就绪、未挂起、
    /// 没有立绘／遮罩、不在加载、没战败、没有选项面板、没有任务弹窗、导演允许跳过。
    /// Godot 版没有立绘与遮罩层，其余照搬；自动演出本来就不等按键，也不出这个钮。
    /// </summary>
    private bool CanSkipStory() =>
        _storyPlaying && !_autoStory && _story.CanSkip &&
        _loading?.Visible != true && _defeatPanel?.Visible != true && !_choice.Visible && !_questPopup.Visible;

    private void OnStorySkipped()
    {
        _dialogue.Skip();
        _storySkip?.Cancel();
    }

    private void SuspendPartyActions()
    {
        foreach (var ally in _allies)
        {
            if (!GodotObject.IsInstanceValid(ally.Node)) continue;
            ally.Ai.Cancel();
            Conditions.ClearTemporary(ally.MemberId);
            ally.Node.HaltMotion();
        }
    }

    private async Task RunStoryLoop()
    {
        var scriptId = _storyOwnerScript ?? _story.ScriptId ?? string.Empty;

        _storyPlaying = true;
        // 演出会改变可触发的任务地点，即使任务进度本身没变。
        _shownQuest = null;
        _dialogue.AutoAdvance = _autoStory;

        // 队伍动作挂起：演出期间这些人由剧本摆，不能带着旧路径进来。
        SuspendPartyActions();

        _story.Skipped += OnStorySkipped;
        _storySkip?.Dispose();
        _storySkip = new CancellationTokenSource();

        _storyAudioBaseline ??= _audio?.CaptureStoryAudio();
        _audio?.EnterStory();

        // 无头模式没有画面，走位直接落位；--autoplay 要验证真实走位，所以不瞬移。
        _stage.Instant = DisplayServer.GetName() == "headless";

        _nodeCheckStartCaptures = _checkpointCaptures;
        _nodeCheckStartTime = _session.GameTimeMs;
        _nodeCheckStartSession = _checkpoint.Peek() is { } before
            ? JsonSerializer.Serialize(before.Session, SaveGameStore.JsonOptions)
            : string.Empty;

        var commandMark = _story.CommandLog.Count;        // 世界命令同理：收尾提交只投影这一段演出下发过的命令。
        var worldMark = _story.WorldLog.Count;
        var skippedMark = _story.SkippedCommands.Count;
        var unknownMark = _story.UnknownConditions.Count;

        var played = 0;
        var startedAt = Time.GetTicksMsec();

        while (true)
        {
            StoryStep step;
            try
            {
                step = _story.Next();
            }
            catch (Exception error)
            {
                GD.PushWarning($"[story] 取下一步失败：{error}");
                break;
            }

            if (step.Kind == StoryStepKind.End)
            {
                if (step.Note is not null) GD.Print($"[story] 停在：{step.Note}");
                break;
            }

            if (step.Kind == StoryStepKind.Encounter)
            {
                var plan = step.Encounter!;

                // 无头与自动演出没有战斗输入，按-story 的做法直接判胜；
                // 没有刷怪点的遭遇也没有可打的东西，同样按胜利走（否则永远凑不齐清场条件）。
                // 判胜会写 encounter-result，名册随即撤下这场遭遇的怪。
                if (!_suppressEncounterAutoWin &&
                    (_autoStory || DisplayServer.GetName() == "headless" || plan.Spawns.Count == 0))
                {
                    GD.Print($"[encounter] {plan.Id} 自动判胜（自动模式或没有刷怪点）");
                    _story.ResolveEncounter(true);
                    continue;
                }

                ApplyStoryEnemyRemovals();
                _waitingEncounter = plan.Id;
                GD.Print($"[encounter] {plan.Id} 开打：{plan.Spawns.Count} 个生成点，" +
                         $"地图 {plan.Map}，当前 {_map.Id}");
                break;
            }

            played++;
            // 单个演出项失败（缺素材、空引用等）只丢这一步，不能让异常逃出循环：
            // 逃出去 _storyPlaying 就永远是 true，出口/触发器/交互会一路锁死。
            try
            {
                await PlayPresentation(step.Item);
            }
            catch (Exception error)
            {
                GD.PushWarning($"[story] 演出项 {StoryType.Of(step.Item)} 失败：{error}");
            }
        }

        _dialogue.Close();
        _story.Skipped -= OnStorySkipped;
        _storySkip?.Dispose();
        _storySkip = null;
        _storyPlaying = false;
        ClearInitialCurtain();
        try
        {
            CommitStage(worldMark, _storyEventId);
        }
        catch (Exception error)
        {
            GD.PushWarning($"[story] 收尾提交失败：{error}");
            // 收尾失败也必须把正式世界放回来：舞台释放本身再抛一次的话，
            // RevealWorld 会跟着被跳过，画面只剩 HUD，人物看不见、镜头也像卡住。
            try
            {
                _stage.Release();
            }
            catch (Exception releaseError)
            {
                GD.PushWarning($"[story] 舞台释放失败：{releaseError}");
            }

            RevealWorld();
            UpdateCameraLimits();
        }
        // 收尾提交（舞台落位、可能的切图）算一个新的回退点：原版 `project()` 走完就记一次，
        // 玩家在剧情之后挂掉不该退回演出开始前。
        CheckpointStoryWorld();
        SettleFriendlyUnitsAroundHero();
        RestoreStoryAudioBaseline();
        _autoSaver.Request(AutoSaveReason.StoryEvent, (long)Time.GetTicksMsec());

        if (_waitingEncounter is not null)
        {
            GD.Print($"[story] {scriptId} 停在遭遇战 {_waitingEncounter}，打完再续");
            if (_skipCheck)
            {
                GD.Print("[skipcheck] 剧本停在遭遇战，自检未跑完");
                QuitGame(1);
            }

            return;
        }

        FinishStory(scriptId);

        var elapsed = Time.GetTicksMsec() - startedAt;
        var commands = _story.CommandLog.Skip(commandMark).ToList();
        var skipped = _story.SkippedCommands.Skip(skippedMark).ToList();
        var unknown = _story.UnknownConditions.Skip(unknownMark).ToList();

        GD.Print($"[story] {scriptId} 播完 {played} 项、{elapsed} 毫秒，" +
                 $"执行命令 {commands.Count} 条，未实现演出 {_unsupportedStoryTypes.Count} 类");

        if (commands.Count > 0)
            GD.Print($"[story] 命令：{string.Join("，", commands)}");

        if (skipped.Count > 0)
            GD.Print($"[story] 跳过的命令类型：{string.Join(", ", skipped)}");

        if (_unsupportedStoryTypes.Count > 0)
            GD.Print($"[story] 未实现：{string.Join(", ", _unsupportedStoryTypes)}");

        if (unknown.Count > 0)
            GD.Print($"[story] 未知条件：{string.Join(", ", unknown)}");

        var touched = _journal.Entries
            .Where(pair => pair.Value is QuestStatus.Active or QuestStatus.Ready or QuestStatus.Completed)
            .Select(pair => $"{pair.Key}={QuestJournal.Name(pair.Value)}")
            .ToList();
        if (touched.Count > 0)
            GD.Print($"[story] 任务变化：{string.Join("，", touched)}");

        // 自动模式在剧本播完后退出；但挂着的切图检查（--exitcheck）要继续走，
        // 否则永远到不了下一个触发点，自动链路验证就断在半路。
        // --hold：演完留在世界里，配合 --shot 截「剧情之后」的画面（任务指引等）。
        if (_autoStory && !_placementCheck && !_exitCheck && !_hold) QuitGame();

        if (_skipCheck)
        {
            GD.Print($"[skipcheck] 剧本收尾：按下过跳过={_skipCheckFired}，跳过状态={_story.Skipping}，" +
                     $"舞台={(_stage.Active ? "仍开着" : "已释放")}");
            QuitGame(_skipCheckFired ? 0 : 1);
        }
        if (_placementCheck) CompletePlacementCheck();
        if (_nodeCheck) CompleteNodeCheck(scriptId);
    }

    // 转阶段要优先于战斗期间请求的其他演出，避免占掉它们的暂缓位置。
    private string? _encounterPhase;

    private void FinishStory(string? scriptId)
    {
        if (scriptId is { Length: > 0 }) _journal.MarkEventDone(scriptId);
        _storyOwnerScript = null;
        _story.StageMap = null;   // 原版收尾会删 run.stage：mapFromStage 不能带进下一段剧本

        SettlePendingDefeat();

        if (_encounterPhase is { } phase && !_storyPlaying)
        {
            _encounterPhase = null;
            _storyResumeQueued = true;
            Callable.From(() =>
            {
                _storyResumeQueued = false;
                _journal.MarkEventStarted(phase);
                PlayStory(phase, phase);
            }).CallDeferred();
            return;
        }

        if (_encounterDeferredStory is { } deferred && !_storyPlaying)
        {
            _encounterDeferredStory = null;
            GD.Print($"[story] 遭遇战结算完，续上被挡下的 {deferred.Script}");
            Callable.From(() => PlayStory(deferred.Script, deferred.EventId)).CallDeferred();
        }

        if (_exitCheck) BeginExitCheck();
    }
}
