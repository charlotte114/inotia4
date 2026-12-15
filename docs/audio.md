# 游戏音频

> **说明**：本文的字段定义与玩法规则有效；Godot 侧的消费入口在
> `godot/domain/`，改内容后跑 `dotnet run --project godot/tests` 校验。

`public/content/audio.json` 是运行时的音频目录，当前结构版本为 3。字段定义在 `godot/domain/Audio/AudioCatalog.cs`，播放层在 `godot/scripts/Application/GameAudio.cs`，本机偏好设置在 `godot/domain/Audio/AudioSettings.cs`。跨文件引用由域自测校验。

地图进场按 `maps[mapId]` 切换曲目。原版用 255 表示“这张图不更换音轨”，导出成 `null`，所以地图的 `music: null` 和 `ambience: null` 都表示保留此前音轨，而不是停止：`EnterMap` 只在记录里有非空值时切换对应轨道。返回标题（`EnterMenu`）切到菜单音乐并停环境音，进入剧情（`EnterStory`）会停掉音乐与环境音。剧情 `SetStoryMusic(null)` 明确停止音乐，与地图的保留语义不同；世界快照保存正在播的音乐与环境音，恢复时 `RestoreStoryAudio` 先确认目录里有这两个引用（不存在就抛异常），再切回原来的轨道。`StopStoryAudio` 会清空两条循环轨并停掉所有一次性音效。

标题设置和游戏设置分别提供音乐与音效开关。音效开关同时控制环境音，音乐开关只控制背景音乐。偏好是纯 C# 的 `AudioSettings`，构造时传入读写委托，游戏里落到 `user://audio-settings.json`；只有显式写 `false` 才算关闭，缺字段或读取失败按开启处理；值没有变化就不写入文件。

播放层有音乐、环境音各一条循环轨，加上最多 12 路一次性音效播放器轮流复用（`EffectVoices = 12`）。音频是同步读盘解码的，结果按 `loop:路径` / `路径` 两份缓存复用（循环标记挂在流对象上，所以循环和非循环不能共用一份）；文件缺失或解码失败会打印警告并缓存空结果，后续请求不再重试。没有“加载完成再补播”的队列，没有失败后的冷却重试，也没有换地图或进入剧情时的上下文编号；同一个音效连续请求两次就会各播一次。

`PrepareUi` 在标题和世界场景启动时调用，提前解码界面音效；`PrepareCombat` 与 `PrepareStoryEffects` 是公开的预解码入口，由调用方给出技能、动作或剧情音效名。预解码只是提前填缓存，不改变播放规则。

应用挂起时，一次性音效不播放；挂起期间新起或切换的循环轨会以暂停状态起播（`StreamPaused`）。恢复通知只解除挂起标记，要等下一次切换曲目或改动开关、重新应用循环轨时才会恢复播放。退出前 `Shutdown` 会停播并释放所有播放器节点与缓存里的音频流。目录的 `unbound` 保存未明确接入用途的音效。

音频目录由 `public/content/audio.json` 提供。改动后跑域自测（`dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj`）。实际设备格式支持、触摸解锁、音量及后台恢复需要在游戏入口验收。
