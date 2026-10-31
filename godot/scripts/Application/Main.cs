using System;
using System.Linq;
using Godot;
using InotiaStory.Domain;
using InotiaStory.Ui;

namespace InotiaStory.Application;

/// <summary>
/// 根场景切换器（原版 main.ts 的 MODE_SCENES：menu ↔ class-select ↔ game）。
///
/// 默认落标题页；带调试旗标启动时直接进世界（回归管线不动）。
/// 标题页点「开始游戏」或某个存档后整体换成世界场景；世界里的「返回主菜单」再换回来。
/// 切换是整树替换：标题页与世界的资源各自带租约，随节点释放。
/// </summary>
public partial class Main : Node
{
    private TitleScene? _title;
    private Scenes.WorldScene? _world;
    private int _shotCountdown = -1;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        var titlePage = ArgValue(args, "--titlepage");
        var titlePlay = ArgValue(args, "--titleplay");

        if (titlePage is not null || titlePlay is not null)
        {
            // 调试：从标题页进入（--titlepage <页> 只看版面，--titleplay <槽|new> 自动开局，
            // 配合世界侧的 --autoplay --exitcheck 走完整链路）。
            var title = new TitleScene
            {
                InitialPage = titlePage,
                AutoPlay = titlePlay,
            };
            title.StartRequested = StartWorld;
            AddChild(title);
            _title = title;

            // --shot [帧数]：给标题页用的截图（世界侧的 --shot 由 WorldScene 自己处理）。
            var shotIndex = Array.IndexOf(args, "--shot");
            if (shotIndex >= 0)
            {
                _shotCountdown = shotIndex + 1 < args.Length && int.TryParse(args[shotIndex + 1], out var frames)
                    ? frames
                    : 150;
                SetProcess(true);
            }

            return;
        }

        // 带任何调试旗标沿用旧入口直接进世界；不带参数才落标题页。
        if (args.Length > 0)
        {
            StartWorld(null, null);
            return;
        }

        ShowTitle();
    }

    /// <summary>回到标题页（原版 returnToMenu）。</summary>
    public void ShowTitle()
    {
        if (_world is not null)
        {
            _world.QueueFree();
            _world = null;
        }

        if (_title is not null) return;
        var title = new TitleScene();
        title.StartRequested = StartWorld;
        AddChild(title);
        _title = title;
    }

    /// <summary>进入世界：<paramref name="resume"/> 是读档开局，<paramref name="newSlot"/>
    /// 是新游戏落在哪个手动槽（原版 <c>app.saveSlot = slot</c>）。</summary>
    private void StartWorld(SaveSlotRef? resume, int? newSlot)
    {
        if (_title is not null)
        {
            _title.QueueFree();
            _title = null;
        }

        if (_world is not null)
        {
            _world.TitleResume = resume;
            _world.TitleNewSlot = newSlot;
            return;
        }

        var world = new Scenes.WorldScene();
        world.TitleResume = resume;
        world.TitleNewSlot = newSlot;
        world.TitleRequest = ShowTitle;
        AddChild(world);
        _world = world;
    }

    private static string? ArgValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    public override void _Process(double delta)
    {
        if (_shotCountdown > 0 && --_shotCountdown == 0) SaveShot();
    }

    /// <summary>标题页截图（与 WorldScene 的 <c>SaveShot</c> 同款，落 .shots/title.png）。</summary>
    private void SaveShot()
    {
        var directory = ProjectSettings.GlobalizePath("res://.shots");
        DirAccess.MakeDirRecursiveAbsolute(directory);

        if (DisplayServer.GetName() == "headless")
        {
            GD.Print("[shot] 无头模式下拿不到视口画面，跳过截图");
            GetTree().Quit();
            return;
        }

        var image = GetViewport().GetTexture().GetImage();
        var path = System.IO.Path.Combine(directory, "title.png");
        image.SavePng(path);
        GD.Print($"[shot] {path}");
        GetTree().Quit();
    }
}
