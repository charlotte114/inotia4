using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private string? DialoguePortraitPath(JsonElement item, string actor)
    {
        string? key;
        if (item.TryGetProperty("portrait", out var portrait))
            key = portrait.ValueKind == JsonValueKind.Null ? null : StoryType.Text(item, "portrait");
        else
            key = _loader.World.Actors.TryGetValue(actor, out var definition) ? definition.Portrait : null;

        return key is not null && _loader.Interface.Portraits.TryGetValue(key, out var path) ? path : null;
    }

    private async Task PlayPresentation(JsonElement item)
    {
        // 原版 `perform()` 每执行一项动作前先 `ui.closeDialogue()`：台词翻过去就收框，
        // 后面的走位、转身、镜头移动不该还压着上一句台词。之前只在整段剧本收尾时
        // 才关框，于是「那么，我就到野营地……」之后卓拉德走掉的几秒里对话框一直挂着，
        // 看上去就像卡死在这一句。对白/选项/任务弹窗自己占着框，不在此列。
        switch (StoryType.Of(item))
        {
            case "dialogue":
            case "choice":
            case "quest-popup":
                break;
            default:
                _dialogue.Close();
                break;
        }

        switch (StoryType.Of(item))
        {
            case "dialogue":
                if (_story.Skipping) return;
                var speakerActor = StoryType.Text(item, "actor");
                await _dialogue.ShowAsync(
                    StoryType.Text(item, "speaker"),
                    StoryType.Text(item, "text"),
                    StoryType.Text(item, "presentation") == "screen",
                    DialoguePortraitPath(item, speakerActor),
                    speakerActor.Length > 0 && speakerActor == _loader.Campaign.Start.Actor);
                return;

            case "instant-message":
            {
                if (_story.Skipping) return;
                var notice = StoryType.Text(item, "text");
                if (!_autoStory && _hudNoticeRemainingMs > 0)
                    await StoryClock.WaitAsync(this, _hudNoticeRemainingMs / 1000.0,
                        _storySkip?.Token ?? default);
                ShowHudNotice(notice);
                return;
            }

            case "wait":
                if (!_autoStory)
                    await StoryClock.WaitAsync(this, StoryType.Int(item, "durationMs") / 1000.0,
                        _storySkip?.Token ?? default);
                return;

            case "fade":
                await PlayFadeAsync(item);
                return;

            case "choice":
            {
                var options = new List<(string Label, string Value)>();
                if (item.TryGetProperty("options", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var option in list.EnumerateArray())
                        options.Add((StoryType.Text(option, "label"), StoryType.Text(option, "value")));

                _story.BeginChoice();
                string picked;
                try
                {
                    picked = await _choice.AskAsync(StoryType.Text(item, "prompt"), options,
                        StoryType.Text(item, "description"));
                }
                finally
                {
                    _story.EndChoice();
                }

                _story.Choose(picked);
                return;
            }

            case "stage":
                PlayStage(item);
                return;

            case "appear":
                _stage.Appear(item);
                return;

            case "face":
                _stage.Face(item);
                return;

            case "pose":
                await _stage.PoseAsync(item, _storySkip?.Token ?? default);
                return;

            case "show":
                _stage.Show(item);
                return;

            case "walk":
                await _stage.WalkAsync(item, _storySkip?.Token ?? default);
                return;

            case "parallel":
                await _stage.ParallelAsync(item, PlayPresentation);
                return;

            case "leave":
                _stage.Leave(item);
                return;

            case "camera":
                _stage.Focus(item);
                if (StoryType.Text(item, "motion") == "cut") SnapCamera();
                else await WaitCameraAsync(PanCamera());
                return;

            case "camera-point":
                _stage.Point(item);
                if (StoryType.Text(item, "motion") == "cut") SnapCamera();
                else await WaitCameraAsync(PanCamera());
                return;

            case "quest-popup":
            {
                var questId = StoryType.Text(item, "quest");
                var quest = _loader.Campaign.FindQuest(questId);

                if (quest is null)
                {
                    _unsupportedStoryTypes.Add($"quest-popup({questId})");
                    return;
                }

                _story.BeginConfirm();
                try
                {
                    // -director 只给完成弹窗带回执（`kind==='complete'` 时查会话的
                    // 奖励账，取该任务最近一轮）；接取弹窗没有回执，正文就是任务描述。
                    // 原版在完成弹窗取不到回执时直接抛错「任务尚未结算」——这里只记一条警告：
                    // 内容写错不该把整段演出打断，弹窗照常出，只是没有奖励行。
                    var kind = StoryType.Text(item, "kind", "start");
                    var receipt = kind == "complete" ? _journal.RewardReceiptFor(questId) : null;
                    if (kind == "complete" && receipt is null)
                        GD.PushWarning($"[story] 完成弹窗取不到结算回执：{questId}（任务尚未结算）");
                    await _questPopup.ShowAsync(quest, kind, receipt);
                }
                finally
                {
                    _story.EndConfirm();
                }

                return;
            }

            case "sound":
                _audio?.Effect(StoryType.Text(item, "sound"));
                return;

            case "stop-audio":
                _audio?.StopStoryAudio();
                return;

            case "music":
            {
                var track = item.TryGetProperty("sound", out var sound) &&
                            sound.ValueKind == JsonValueKind.String
                    ? sound.GetString()
                    : null;
                try
                {
                    _audio?.SetStoryMusic(track);
                }
                catch (InvalidOperationException error)
                {
                    _unsupportedStoryTypes.Add($"music({track})");
                    GD.PushWarning($"[story] {error.Message}");
                }

                return;
            }

            case "map-effect":
                _stage.SetMapEffect(StoryType.Bool(item, "enabled"));
                return;

            case "effect":
                _stage.Effect(item);
                return;

            case "location-effect":
                _stage.LocationEffect(item);
                return;

            case "world-object":
            {
                if (!item.TryGetProperty("command", out var command))
                {
                    _unsupportedStoryTypes.Add("world-object（缺 command）");
                    return;
                }

                var target = StoryType.Text(item, "target");
                _stage.ApplyWorldObject(command, target);
                return;
            }

            case "refresh-appearance":
                _stage.RefreshAppearance();
                return;

            default:
                _unsupportedStoryTypes.Add(StoryType.Of(item));
                return;
        }
    }

    private async Task PlayFadeAsync(JsonElement item)
    {
        var opacity = StoryType.Float(item, "opacity", 1f);
        var duration = StoryType.Int(item, "durationMs") / 1000.0f;
        var tint = StoryType.Int(item, "color") == 0xFFFFFF ? new Color(1f, 1f, 1f) : new Color(0f, 0f, 0f);

        _initialCurtain = false;
        _fadeTween?.Kill();
        _fadeTween = null;
        _fade.Color = new Color(tint.R, tint.G, tint.B, 1f);

        if (duration <= 0f || _autoStory)
        {
            _fade.Modulate = new Color(1f, 1f, 1f, opacity);
            return;
        }

        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(_fade, "modulate:a", opacity, duration);

        await StoryClock.WaitAsync(this, duration, _storySkip?.Token ?? default);
    }

    private void PlayStage(JsonElement item)
    {
        var declared = StoryType.Text(item, "map");
        var currentMap = StoryType.Bool(item, "mapFromWorld") ? _map?.Id : null;
        var retain = StoryType.Bool(item, "retainPlayerPosition");
        var mapId = currentMap ?? declared;
        if (mapId.Length > 0 && mapId != _stage.StageMapId)
        {
            // 沿用现场的演出从实际站位开始，不能把占位坐标当成剧中走位。
            // 之后若演员确有移动，仍由 StoryCommit 提交最终位置。
            var useCurrentPosition = currentMap is not null && retain;
            var position = useCurrentPosition ? _position : new Vec2(
                StoryType.Float(item, "x", _position.X), StoryType.Float(item, "y", _position.Y));
            var facing = useCurrentPosition ? _player.Facing : StoryType.Text(item, "facing", "south");
            _stage.ShowStageMap(mapId, position, facing);
        }

        if (mapId.Length > 0) _story.StageMap = mapId;

        _stage.RetainPlayerPosition = retain;
        _stage.SetCast(item);

        HideWorld();
        UpdateCameraLimits();
    }

    private void CommitStage(int worldMark, string? eventId)
    {
        if (!_stage.Active)
        {
            _stage.ReleaseCamera();
            // stage 演出项会先 HideWorld 再画舞台；舞台没建起来时这里必须把世界放回来。
            RevealWorld();
            return;
        }

        var (snapshot, changes) = _stage.CommitSnapshot();
        var (mapId, position, facing) = _stage.Release();
        RevealWorld();

        var traveled = false;
        if (snapshot is not null)
        {
            var logged = _story.WorldLog.Skip(worldMark).ToList();
            var result = StoryCommit.Commands(
                logged, _session.StoryWorld, changes, snapshot,
                _waitingEncounter is not null ? "waiting" : "completed", eventId,
                memberId => _session.Party?.Get(memberId) is not null);

            void ApplyCommands()
            {
                foreach (var command in result.Incremental)
                {
                    // travel 只写剧情世界的落点；真正的切图交给下面的 LoadMap，
                    // 否则同一次收尾会切两遍图（第二次还会把刚摆好的人重建成投影）。
                    if (command is TravelCommand)
                    {
                        _session.StoryWorld.Apply(command);
                        traveled = true;
                        continue;
                    }

                    WorldSink.Apply(command);
                }

                if (result.CompletionFlag is not null) _journal.SetFlag(result.CompletionFlag, true);
            }

            // 原版节点提交前取基线、失败整批撤回（story-runtime 的 rollback）。
            // 只在真有命令要落地时才取：多数舞台收尾没有命令，不该为此每帧深拷会话。
            if (logged.Count == 0)
            {
                ApplyCommands();
            }
            else
            {
                var baseline = _session.CaptureState();
                try
                {
                    ApplyCommands();
                }
                catch (Exception error)
                {
                    _session.RestoreState(baseline);
                    GD.PushWarning($"[story] 节点提交失败，已整批撤回：{error.Message}");
                    LoadMap(_map.Id, ControlPosition, facing);
                    return;
                }
            }
        }

        if (mapId.Length > 0 && traveled) LoadMap(mapId, position, facing);
    }

    private void HideWorld()
    {
        _mapRoot.Visible = false;
        _player.Visible = false;
        _outcomes?.SetVisible(false);
    }

    private void RevealWorld()
    {
        if (_mapRoot is not null) _mapRoot.Visible = true;
        if (_player is not null) _player.Visible = true;
        _outcomes?.SetVisible(true);
    }
}
