using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace InotiaStory.Scenes;

/// <summary>
/// 剧情演出的可跳过等待。原版每个等待（延迟、镜头、走位）都同时监听
/// <c>playback.signal</c> 与 <c>playback.skipSignal</c>：
/// 取消终止整段播放，跳过只结束**当前这一次**等待
/// （<c>story-performance.ts</c>：「跳过仅结束表现等待；取消终止整段播放」）。
///
/// Godot 侧取消走 async 的异常/返回值，跳过走这个令牌。
/// </summary>
internal static class StoryClock
{
    /// <summary>
    /// 等一段时间，被跳过就提前返回。返回 true 表示这次等待是被跳过打断的，
    /// 调用方据此决定要不要把落点之类的收尾一次做完。
    /// </summary>
    public static async Task<bool> WaitAsync(Node owner, double seconds, CancellationToken token)
    {
        if (seconds <= 0) return token.IsCancellationRequested;
        if (owner.GetTree() is not { } tree) return false;

        var elapsed = 0.0;
        while (elapsed < seconds)
        {
            if (token.IsCancellationRequested) return true;
            await owner.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            elapsed += owner.GetProcessDeltaTime();
        }

        return token.IsCancellationRequested;
    }
}
