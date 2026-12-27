# 艾诺迪亚 4 · Inotia 4

用 **Godot 4.5.1 和 C#** 重写《艾诺迪亚 4》，支持桌面键鼠和 Android 触屏。项目以原版 1.2.9 APK 的逆向记录为依据，把战斗、任务、地图和存档规则写成可以单独测试的 C# 代码。

[从源码运行](#从源码运行) · [操作与存档](#操作与存档) · [开发与测试](#开发与测试) · [Android 打包](#android-打包) · [移植清单](docs/porting-checklist.md)

| 标题画面 | 黑暗骑士团营地 |
| :---: | :---: |
| ![标题画面与开始游戏按钮](docs/screenshots/title.png) | ![营地中的队伍、虚拟摇杆和技能快捷栏](docs/screenshots/camp.png) |

## 现在能玩到哪里

从黑暗骑士团营地出发，跟随任务指引穿过森林、前往帝国首都。途中可以招募伙伴、切换操控角色，为队员搭配装备和技能。开局有六种职业可选。

- **探索**　点击地面自动寻路。任务目标在另一张地图时，打开罗盘查看建议出口和沿途地点。
- **战斗**　为角色保存三套快捷栏方案，调整技能自动施放的频率，或设置自动喝药的生命值门槛。
- **装备**　按部位、品质和队员能否穿戴筛选装备。收藏能防止误卖，一键出售前可以逐件核对售价。

**实测进度**　黑暗骑士使用普通属性从新局走到交付骑士团制服，途经 11 张地图。后续测试开启免伤并临时提高物攻，走完了主线和记忆地下城，回到帝国首都。普通属性全程通关、其他职业的完整流程和 Android 真机长时间运行仍待验证。详见[连续游玩记录](docs/mainline-playthrough.md)和[待办清单](docs/TODO.md)。

## 从源码运行

安装 **Godot 4.5.1 .NET 版**和 **.NET 9 SDK**。在终端中克隆仓库并编译。

```bash
git clone https://github.com/charlotte114/inotia4.git
cd inotia4
dotnet build godot/Inotia4.csproj
```

1. 在 Godot 项目管理器中导入 `godot/project.godot`，打开项目后按 **F5**。
2. 点击「开始游戏」，选一个空存档位，再选择职业。已有进度时，选择对应存档即可继续。
3. 进入营地后，按 `Q` 查看任务，点击左侧罗盘查看路线。

> **保留 `godot/` 与 `public/` 的同级目录结构。** 桌面版直接从 `public/` 读取剧情、地图、图片和音频。只复制 `godot/` 会缺少游戏内容。运行游戏无需原版 APK，也无需生成 Android 内容包。

如果 Windows 提示找不到 SDK，先运行 `dotnet --list-sdks`。若已安装 .NET 9 但列表为空，用 `where.exe dotnet` 检查终端是否优先找到了只装有运行时的目录。

## 操作与存档

| 操作 | 桌面键鼠 |
| --- | --- |
| 移动 | `WASD`、方向键，或鼠标左键点击地面 |
| 普通攻击 | `空格` 或 `J` |
| 与附近人物交谈、开宝箱 | 走近并面向目标，按 `E` |
| 推进对白 | 点击画面，或按 `空格`、`Enter`、`Z` |
| 打开菜单 | `Q` 任务 · `I` 背包 · `K` 技能 · `C` 人物 |

触屏默认用左下角摇杆移动，右下角普攻和施放技能。在「系统 → 设置」里可以调整按键位置和大小。Android 返回键会逐层关闭菜单，回到游戏画面后再按可打开系统页。

点击左侧保存按钮手动存档。在「系统」的保存或读取页可以备份和导入进度。桌面版使用 JSON 文件，Android 支持本机备份和复制粘贴。**导入只写入空的手动存档位。** 本项目保证能读取上一版的存档，原版 APK 的存档不在[兼容范围](docs/adr/0001-godot-single-track-and-save-compat.md)内。

## 开发与测试

| 想做什么 | 从这里开始 |
| --- | --- |
| 修改战斗、角色或存档规则 | [godot/domain/](godot/domain/) 放纯 C# 规则，回归用例写在 [godot/tests/](godot/tests/) |
| 调整地图场景、界面或输入 | [godot/scripts/](godot/scripts/) 负责 Godot 节点、渲染和交互 |
| 编写剧情、任务或角色摆放 | 编辑 [campaign.json](public/content/campaign.json)，字段说明见[剧情与任务创作](docs/story-content.md) |
| 查找地图、物品、图片或音频 | [public/content/](public/content/) 保存数据，[public/assets/](public/assets/) 保存素材 |
| 核对某条规则的来源 | 查阅[逆向记录](inotia4/docs/)和[回归用例](godot/tests/)，各项移植进度见[移植清单](docs/porting-checklist.md) |

在仓库根目录运行以下命令。构建应为零警告、零错误。第二条命令无需启动 Godot，会检查游戏规则、存档兼容性、内容字段和素材引用。

```bash
dotnet build godot/Inotia4.csproj
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj
```

改动场景后，还可以让 Godot 在后台自动走到最近的出口，检查能否切换地图。在单独的 PowerShell 窗口运行，将第一行换成本机引擎路径。第二行把测试存档放进临时目录，避免影响平时的进度。

```powershell
$engine = 'D:\Godot\Godot_v4.5.1-stable_mono_win64\Godot_v4.5.1-stable_mono_win64_console.exe'
$env:APPDATA = Join-Path $env:TEMP "inotia-exit-$PID"
& $engine --headless --path godot -- --autoplay --exitcheck
```

日志出现 `[exitcheck] 切图成功` 且退出码为 0 即通过。更多场景检查见[工程说明](godot/ARCHITECTURE.md)。

## Android 打包

准备 Python 3、Android SDK、JDK 和 Godot 4.5.1 .NET 导出模板，在 Godot 中安装 Android 构建模板。当前[导出预设](godot/export_presets.cfg)面向 ARM64 设备。Windows 上如果 `python` 打开了应用商店，可以将下文的 `python` 换成 `py -3`。

**第一步，生成内容包。** 每次修改 `public/` 后，导出前都要重新运行打包脚本。

```bash
python -m pip install Pillow
python godot/tools/pack_game_data.py
```

脚本把内容和素材写入 `godot/game_data.zip`，合并重复文件，并在能缩小体积时把 PNG 转成无损 WebP。它还会检查构建模板，确保 APK 内的 ZIP 保持未压缩，游戏才能按需读取其中的文件。

**第二步，在 Godot 中导出。** 发布签名在本机配置，私钥和密码不要提交到仓库。

| 预设 | 用途 | 默认输出 |
| --- | --- | --- |
| `Android` | 开发调试 | `godot/build/inoita4.apk` |
| `Android Release` | 发布，关闭调试导出 | `godot/build/inoita4-release.apk` |

**第三步，核对安装包。** 下面以开发包为例。检查发布包时，将三条命令中的文件名都换成 `inoita4-release.apk`。

```bash
python godot/tools/check_android_package.py godot/build/inoita4.apk
apksigner verify --verbose godot/build/inoita4.apk
zipalign -c -P 16 4 godot/build/inoita4.apk
```

第一条命令用当前仓库的 `public/` 核对包内文件，并检查引擎、C# 程序集和内容包的压缩方式。后两条使用 Android SDK Build Tools 检查签名和文件对齐。

## 许可与素材来源

仓库采用 [MIT 许可证](LICENSE)。原作名称、图像和音频等素材的权利归各自权利人所有。项目中的原包资料与运行时素材各自如何使用，见[项目定位与素材边界](docs/adr/0002-project-positioning.md)。
