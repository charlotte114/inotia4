# inotia4

**《艾诺迪亚4》的逆向重写。** 从原版 APK（`inotia4/`，1.2.9）逆出规则、内容与素材，用 **Godot 4.5（C#）** 重写成可玩的原生版本，目标平台是桌面与 Android。代码在 `godot/`，内容和素材在 `public/`。

行为以原版为准：判定口径、随机数消费次序、存档结构都按逆向出来的实现写，不按手感猜。逆向过程与结论记在 `inotia4/docs/`，[1.2.9 移植清单](docs/porting-checklist.md)列出逐项实现和验收结果，重写进度与剩余差异记在 [godot/ARCHITECTURE.md](godot/ARCHITECTURE.md)。

## 环境要求

- **Godot 4.5.1（.NET/mono 版）**：编辑器与导出都要 mono 版本
- **.NET SDK 9**：`dotnet --version` 能出结果
- Windows / Linux 桌面，或 Android 真机

## 快速开始

```bash
dotnet build godot/Inotia4.csproj
```

然后用 Godot 编辑器打开 `godot/project.godot` 按 F5 运行。

内容与素材是运行时按需读磁盘的：`godot/scripts/Application/ContentRoot.cs` 会去找 `godot/` 同级的 `public/`，**所以 `public/` 不能挪也不能删**（437 份内容 JSON + 11,628 张 PNG，全量预导入会让首包和导入时间都失控）。

## 常用命令

```bash
dotnet build godot/Inotia4.csproj                                # 编译，应为 0 错误 0 警告
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj     # 域自测，包含内容校验和存档回归
"<Godot>/Godot_v4.5.1-stable_mono_win64_console.exe" --path godot --headless -- --autoplay --exitcheck
```

无头自检的开关清单（`--autoplay`、`--controlcheck`、`--skillplaycheck`、`--storyaudit` 等）见 [godot/ARCHITECTURE.md](godot/ARCHITECTURE.md)。

## Android 安装包核对

导出前用 `python godot/tools/pack_game_data.py` 生成内容包，需要 Pillow 和 Godot 4.5.1 Mono 的 Android 构建模板。用项目里的 Android 预设导出后，在同一份源代码下核对实际产物。以下命令中的路径换成这次生成的 APK。

```bash
python godot/tools/check_android_package.py godot/build/inoita4.apk
apksigner verify --verbose godot/build/inoita4.apk
zipalign -c -P 16 4 godot/build/inoita4.apk
```

第一条检查 ARM64 引擎、C# 程序集、脚本资源编号、临时文件和内容包压缩方式，并逐一对照 `public/` 中的文件。转成 WebP 的图片会解码后逐像素比较。后两条使用 Android SDK Build Tools 检查签名和对齐。

## 目录结构

```text
godot/                 Godot 4.5 + C# 工程（唯一开发线）
  domain/              纯 C# 规则：内容、角色、战斗、剧情、世界、存档
  scripts/             场景与界面：Scenes、Ui、Application、Rendering、Debug
  tests/               域自测控制台项目，dotnet run 直接跑，不开引擎
  docs/                验收记录
  ARCHITECTURE.md       能力现状、自检开关、运行方式
public/                内容与素材（运行时按需读取）
  content/             437 份内容 JSON（campaign 9.5MB、maps、items、battle…）
  assets/              图片与音频
inotia4/               原版 APK 逆向：工具、文档、反汇编笔记（不参与运行）
docs/                  adr/（决策记录）、内容格式说明
```

当前问题、验证方法和功能建议见[项目待办清单](docs/TODO.md)。

## 内容怎么写

- `public/content/campaign.json` 是剧情、任务、事件与角色摆放的源文件。
- `public/content/world.json`、`maps/`、`battle.json`、`drops.json`、`audio.json` 等保存世界、战斗、掉落与音频数据。
- `public/assets/` 存图片与音频，路径由内容 JSON 引用。
- 字段写法见 [剧情与任务创作](docs/story-content.md)；改完跑域自测——内容形状、跨文件引用与素材引用都在那里校验。

## 验证与验收

- 规则改动：写进 `godot/tests/`，`dotnet run` 全绿。
- 场景与表现改动：跑对应无头自检；画面与手感由人工验收。
- 按项目约定，不主动启动游戏或浏览器自动化；界面和真机效果由用户验收。

## Android

导出前先生成内容包：

```bash
python godot/tools/pack_game_data.py
```

脚本会把 `public/` 打成 `godot/game_data.zip`（不入库）：PNG 转成无损 WebP，内容完全相同的素材只留一份。打包脚本还会检查 Android 构建模板里的 `aaptOptions { noCompress "zip" }`（模板重装会冲掉，缺了就补上），保证内容包在 APK 里不被二次压缩、能按偏移直接读取。

用 `godot/export_presets.cfg` 中的 `Android` 预设开发调试。发布时选择 `Android Release`，关闭调试导出，单独输出 `godot/build/inoita4-release.apk`，保留开发包。发布预设只额外收录 `game_data.zip`，省去 .NET 调试符号。发布签名在本机 Godot 编辑器中配置，私钥和密码不入库。

首次启动只在应用私有目录 `user://game_data` 写一个版本标记，之后读到哪个文件才把哪个文件从包里解出来。
