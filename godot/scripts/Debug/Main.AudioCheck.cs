using System.Linq;
using Godot;
using Inotia4.Ui;

namespace Inotia4.Application;

public partial class Main
{
    private int _audioCheckVisits;

    internal async void CheckAudio()
    {
        var tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (_world is not { } world || PanelGfx.UiSound?.Target is not GameAudio audio)
        {
            GD.PrintErr("[audiocheck] 世界场景没有接管界面音效");
            QuitGame(1);
            return;
        }
        var tracks = world.GetChildren().OfType<AudioStreamPlayer>()
            .Where(p => p.Name == "Music" || p.Name == "Ambience").ToArray();
        var playing = tracks.Where(track => track.Playing).ToArray();
        var clicks = audio.UiCount;
        PanelGfx.Select();
        world.Notification((int)NotificationApplicationPaused);
        var paused = playing.All(track => track.StreamPaused);
        world.Notification((int)NotificationApplicationResumed);
        if (tracks.Length != 2 || !paused || playing.Any(track => track.StreamPaused) || audio.UiCount != clicks + 1)
        {
            GD.PrintErr("[audiocheck] 暂停、恢复或界面音效检查失败");
            QuitGame(1);
            return;
        }

        if (++_audioCheckVisits == 3)
        {
            GD.Print($"[audiocheck] 通过，三次进入世界，两次回标题，当前播放 {playing.Length} 条循环轨");
            QuitGame();
            return;
        }
        ShowTitle();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(world) || tracks.Any(IsInstanceValid) ||
            PanelGfx.UiSound?.Target is not GameAudio menuAudio || menuAudio == audio)
        {
            GD.PrintErr("[audiocheck] 退出后仍有旧播放器，或标题音效没有接管");
            QuitGame(1);
            return;
        }
        StartWorld(null, null, null);
    }
}
