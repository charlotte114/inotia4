using Godot;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private bool IsAnyPanelOpen() =>
        _bagPanel is { IsOpen: true } || _shopPanel is { IsOpen: true } ||
        _craftPanel is { IsOpen: true } || _skillPanel is { IsOpen: true } ||
        _statusPanel is { IsOpen: true } || _questPanel is { IsOpen: true } ||
        _partyPanel is { IsOpen: true } || _worldMapPanel is { IsOpen: true } ||
        _systemPanel is { IsOpen: true };

    public override void _Notification(int what)
    {
        // 切到后台时只保存已就绪的世界，读档中的临时场景不能写入自动槽。
        if (_worldReady && !_loadingWorld &&
            (what == (int)NotificationWMCloseRequest || what == (int)NotificationApplicationPaused))
            _autoSaver?.FlushForBackground((long)Time.GetTicksMsec());

        if (what is (int)NotificationApplicationPaused or (int)NotificationApplicationResumed)
        {
            _audioSuspended = what == (int)NotificationApplicationPaused;
            _audio?.SetSuspended(_audioSuspended);
        }

        // 安卓返回键：工程里已经把 quit_on_go_back 关掉（否则引擎会直接结束进程），
        // 所以这条通知现在真的会到这里来，交给和 Esc／右上角那个叉同一套次序。
        if (what == (int)NotificationWMGoBackRequest && !_loadingWorld) HandleBackRequest();
    }

    private static string FacingLabel(string facing) => facing switch
    {
        "south" => "朝南",
        "north" => "朝北",
        "east" => "朝东",
        "west" => "朝西",
        _ => facing,
    };

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!_worldReady) return;

        if (@event is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (_layoutEditor is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape) _layoutEditor.Cancel();
                return;
            }

            if (_worldMapPanel is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape && !_worldMapPanel.CloseDetails()) _worldMapPanel.Close();
                return;
            }

            if (_craftPanel is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape) _craftPanel.Escape();
                return;
            }

            if (_shopPanel is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape) _shopPanel.Escape();
                return;
            }

            if (_bagPanel is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape)
                {
                    if (!_bagPanel.Escape()) _bagPanel.Close();
                }
                else if (key.Keycode == Key.I) _bagPanel.Close();
                else _bagPanel.PagerKey(key.Keycode);
                return;
            }

            if (_skillPanel is { IsOpen: true })
            {
                if (key.Keycode is Key.Escape)
                {
                    if (!_skillPanel.Escape()) _skillPanel.Close();
                }
                else if (key.Keycode == Key.K) _skillPanel.Close();
                return;
            }

            if (_statusPanel is { IsOpen: true })
            {
                if (key.Keycode is Key.Escape) _statusPanel.Close();
                else if (key.Keycode == Key.C) _statusPanel.Close();
                return;
            }

            if (_questPanel is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape) _questPanel.Close();
                return;
            }

            if (_partyPanel is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape)
                {
                    if (!_partyPanel.Escape()) _partyPanel.Close();
                }
                return;
            }

            if (_systemPanel is { IsOpen: true })
            {
                if (key.Keycode == Key.Escape) _systemPanel.Back();
                else _systemPanel.HelpKey(key.Keycode);
                return;
            }

            if (!CanControl()) return;

            if (key.Keycode == Key.I)
            {
                ToggleBag();
                return;
            }

            if (key.Keycode == Key.K)
            {
                ToggleSkills();
                return;
            }

            if (key.Keycode == Key.C)
            {
                ToggleStatus();
                return;
            }

            if (key.Keycode == Key.Q)
            {
                ToggleQuests();
                return;
            }

            if (key.Keycode is Key.E or Key.Space or Key.J)
            {
                if (_nearNpc is not null && !_storyPlaying)
                {
                    TryInteract();
                    return;
                }

                if (key.Keycode == Key.E) PlayerAttack();
                return;
            }
        }

        if (!CanControl()) return;   // 被界面挡住的点击不应变成世界走位目标。

        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;

        // 剧情演出期间点地面不该变成走路：这一下多半是在点对话框翻页，
        // 对话框本身现在不吃鼠标（原版就是点画面任意处翻页）。
        if (_storyPlaying) return;

        var target = GetGlobalMousePosition();
        if (!_grid.CanStandOnTerrain(target.X, target.Y)) return;   // 点到墙里就当作没点

        _route = new WalkRoute(_grid, ControlPosition, new Vec2(target.X, target.Y),
            MovementSpeed(ControlledId, PlayerSpeed));
    }

    private Vec2 CombineAxes()
    {
        var axis = _stick.Axis;
        return new Vec2(axis.X, axis.Y);
    }

    /// <summary>
    /// 播一段剧本。演出项由领域层的 <see cref="StoryDirector"/> 逐步给出，
    /// 这里只负责把它变成画面：对白等按键、淡入淡出走补间、舞台直接换位置。
    ///
    /// 用 <c>async void</c> 是因为它由引擎事件触发（不是被 await 的库函数），
    /// 内部用 <c>_storyPlaying</c> 把走位与出口判定挡在外面。
    /// </summary>
    private async void PlayStory(string scriptId, string? eventId = null)
    {
        if (_storyPlaying)
        {
            GD.PushWarning($"[story] 已在演出中，忽略 {scriptId}");
            return;
        }

        if (_waitingEncounter is { Length: > 0 })
        {
            _encounterDeferredStory ??= (scriptId, eventId);
            GD.Print($"[story] 遭遇战 {_waitingEncounter} 还没结算，暂缓 {scriptId}");
            return;
        }

        _storyOwnerScript = scriptId;
        _storyEventId = eventId;
        // 开场黑幕要先于舞台建起来：跨图演出时正式世界会被拆掉重建，那一瞬不能给玩家看见。
        ShowInitialCurtain(scriptId);
        _story.Start(scriptId, _storyEventId);
        await RunStoryLoop();
    }
}
