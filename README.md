# 艾诺迪亚 · 故事

**《艾诺迪亚4》的逆向重写。** 从原版 APK（`inotia4/`，1.2.9）逆出规则、内容与素材，用 **Godot 4.5（C#）** 重写成可玩的原生版本，目标平台是桌面与 Android。代码在 `godot/`，内容和素材在 `public/`。

行为以原版为准：判定口径、随机数消费次序、存档结构都按逆向出来的实现写，不按手感猜。逆向过程与结论记在 `inotia4/docs/`，重写进度与剩余差异记在 `godot/`。

## 环境要求

- **Godot 4.5.1（.NET/mono 版）**：编辑器与导出都要 mono 版本
- **.NET SDK 9**：`dotnet --version` 能出结果
- Windows / Linux 桌面，或 Android 真机

## 快速开始

```bash
dotnet build godot/InotiaStory.csproj
```

然后用 Godot 编辑器打开 `godot/project.godot` 按 F5 运行。

内容与素材是运行时按需读磁盘的：`godot/scripts/Application/ContentRoot.cs` 会去找 `godot/` 同级的 `public/`，**所以 `public/` 不能挪也不能删**（434 份内容 JSON + 11,556 张 PNG，全量预导入会让首包和导入时间都失控）。

## 常用命令

```bash
dotnet build godot/InotiaStory.csproj                                # 编译，应为 0 错误 0 警告
dotnet run --project godot/tests/InotiaStory.Domain.Tests.csproj     # 域自测，当前 324 项全绿
"<Godot>/Godot_v4.5.1-stable_mono_win64_console.exe" --path godot --headless -- --autoplay --exitcheck
```

无头自检的开关清单（`--autoplay`、`--controlcheck`、`--skillplaycheck`、`--storyaudit` 等）见 [godot/PORTING.md](godot/PORTING.md)。

## 目录结构

```text
godot/                 Godot 4.5 + C# 工程（唯一开发线）
  domain/              纯 C# 规则：内容、角色、战斗、剧情、世界、存档
  scripts/             场景与界面：Scenes、Ui、Application、Rendering、Debug
  tests/               域自测控制台项目，dotnet run 直接跑，不开引擎
  docs/                验收记录
  PORTING.md           能力现状、自检开关、运行方式
  MIGRATION_REVIEW.md  逐组差异底账与验证边界
  EQUIVALENCE_VERDICT_2026-11-10.md  等价性结论与三项已知差异
public/                内容与素材（运行时按需读取）
  content/             434 份内容 JSON（campaign 9.5MB、maps、items、battle…）
  assets/              图片与音频
inotia4/               原版 APK 逆向：工具、文档、反汇编笔记（不参与运行）
docs/                  adr/（决策记录）、agents/（协作规则）、内容格式说明
```

## 内容怎么写

- `public/content/campaign.json` 是剧情、任务、事件与角色摆放的源文件。
- `public/content/world.json`、`maps/`、`battle.json`、`drops.json`、`audio.json` 等保存世界、战斗、掉落与音频数据。
- `public/assets/` 存图片与音频，路径由内容 JSON 引用。
- 字段写法见 [剧情与任务创作](docs/story-content.md)；改完跑域自测——内容形状、跨文件引用与素材引用都在那里校验（原 `npm run validate:content` 的职责已由 C# 侧承接）。

## 验证与验收

- 规则改动：写进 `godot/tests/`，`dotnet run` 全绿。
- 场景与表现改动：跑对应无头自检；画面与手感由人工验收。
- 按项目约定，不主动启动游戏或浏览器自动化；界面和真机效果由用户验收。

## Android

用 `godot/export_presets.cfg` 导出，产物在 `godot/build/`（不入库）。导出前会临时把 `public/` 的内容与素材复制进包，仓库里不会留下副本。

## 归档：早期的对照原型

重写早期用过一份 Phaser 原型作为「规则写对了没有」的对照物，2026-11-10 起不再维护，整份归档在标签 `ts-oracle-final` 上。它不是本项目的源码，只是当年比对用的参照。需要复核旧结论时取回：

```bash
git checkout ts-oracle-final -- src tests package.json tsconfig.json tools
node node_modules/typescript/bin/tsc --noEmit
node --test tests/godot-*.test.ts
```

平时不需要它——现行依据是 `inotia4/docs/` 的逆向记录与 `godot/tests` 的回归用例。

## 特别感谢

<p align="center">测试人员：kj</p>

<p align="center">感谢 kj 的反馈与验证。</p>

## 许可证

本仓库的源代码（`godot/`、`inotia4/tools/` 等）采用 [MIT License](LICENSE)。

`public/assets/` 中的图片、音频等素材，以及 `public/content/` 中派生自原版游戏的剧情、任务和文本，版权归原权利方所有，不包含在 MIT 许可范围内，仅用于学习与研究。

## 版权

游戏素材与派生内容的版权归原权利方所有，本项目用于学习与研究。
