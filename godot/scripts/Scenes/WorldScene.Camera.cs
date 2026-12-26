using System;
using System.Threading.Tasks;
using Godot;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private readonly record struct CameraPan(Vector2 From, Vector2 To, float Elapsed, float Duration);

    /// <summary>
    /// 剧本镜头要看的点：固定点优先，其次是指定的跟随目标，最后才是当前操控者。
    /// 焦点演员可能刚被剧情退场释放（淡出结束时 QueueFree），碰之前必须验活。
    /// </summary>
    private Vector2 ResolveCameraTarget()
    {
        if (_stage.CameraPoint is { } point) return new Vector2(point.X, point.Y);

        var focus = _stage.CameraFocus;
        if (focus is not null && GodotObject.IsInstanceValid(focus)) return focus.GlobalPosition;

        return ControlledNode().GlobalPosition;
    }

    /// <summary>
    /// 每物理步摆镜头：有滚动就沿直线推进，没有就直接贴到目标（跟随移动中的角色也走这条）。
    /// 滚动只在剧本换镜头时起，跟随本身不该每帧重启一段——所以目标变了不自动起滚动，
    /// 由 <see cref="PanCamera"/> 显式发起。
    /// </summary>
    private void UpdateCamera(float seconds)
    {
        var target = ResolveCameraTarget();

        if (_cameraPan is { } pan)
        {
            var elapsed = pan.Elapsed + seconds;
            var t = Math.Clamp(elapsed / pan.Duration, 0f, 1f);
            _camera.GlobalPosition = pan.From.Lerp(pan.To, t);
            if (t >= 1f)
            {
                _cameraPan = null;
                _camera.GlobalPosition = target;
            }
            else
            {
                _cameraPan = pan with { Elapsed = elapsed };
            }

            return;
        }

        // 目标每帧都可能动（跟着角色走），所以这里不做「变了才写」的短路。
        _camera.GlobalPosition = target;
    }

    /// <summary>
    /// 把镜头滚到当前目标，返回需要等的毫秒数；0 表示已经就位。
    /// 跳过、自动演示与「本来就在那儿」都直接落位，不浪费时间。原版的 pan 是线性匀速，
    /// 时长由距离决定，所以近距离一眨眼、远距离慢慢推过去。
    /// </summary>
    private int PanCamera()
    {
        var target = ResolveCameraTarget();
        var distance = _camera.GlobalPosition.DistanceTo(target);

        var ms = _storySkip is not null ? 0 : StoryCamera.DurationMs(distance);

        if (ms <= 0)
        {
            _cameraPan = null;
            _camera.GlobalPosition = target;
            return 0;
        }

        _cameraPan = new CameraPan(_camera.GlobalPosition, target, 0f, ms / 1000f);
        return ms;
    }

    private async Task WaitCameraAsync(int ms)
    {
        if (ms <= 0) return;

        if (_autoStory) return;

        try
        {
            await StoryClock.WaitAsync(this, ms / 1000f, _storySkip?.Token ?? default);
        }
        finally
        {
            if (_cameraPan is { } pan) _camera.GlobalPosition = pan.To;
            _cameraPan = null;
        }
    }

    private void SnapCamera()
    {
        _cameraPan = null;
        _camera.GlobalPosition = ResolveCameraTarget();
    }

    private void UpdateCameraLimits()
    {
        var map = _stage.Active && _stage.StageMap is { } stageMap ? stageMap : _map;

        _camera.LimitLeft = 0;
        _camera.LimitTop = 0;
        _camera.LimitRight = map.Width;
        _camera.LimitBottom = map.Height;
        ApplyCameraZoom(map);
        _camera.ResetSmoothing();
        _camera.GlobalPosition = new Vector2(_position.X, _position.Y);
    }

    private void OnViewportResized()
    {
        if (_map is not null) UpdateCameraLimits();
        PlaceHudButtons();
    }

    /// <summary>
    /// 镜头缩放：3 倍是基准（见 <see cref="CameraZoom"/>）。
    /// 地图比可见区域还小的时候（宽屏手机上很常见：可见宽度 = 视口宽 ÷ 3），
    /// 镜头会被边界卡住、在地图两侧露出背景，看起来又像黑边——所以按需再拉近一点，
    /// 让地图至少铺满屏幕。最窄的地图 256 宽、宽屏手机视口 1422，需要 5.55 倍，
    /// 所以上限放到 2 倍（6 倍）；再往上就是安全栏，不是常态。
    /// </summary>
    private void ApplyCameraZoom(MapDefinition map)
    {
        var viewport = GetViewportRect().Size;
        var needed = MathF.Max(viewport.X / map.Width, viewport.Y / map.Height);
        var zoom = MathF.Min(MathF.Max(CameraZoom, needed), CameraZoom * 2f);
        _camera.Zoom = new Vector2(zoom, zoom);
    }
}
