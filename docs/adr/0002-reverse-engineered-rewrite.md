# 项目定位：对原版 APK 的逆向重写

2026-11-10 定：本仓库（项目名 **inotia4**）是《艾诺迪亚4》（1.2.9）的**逆向重写**——规则、内容与素材都从原包（`inotia4/`）逆出来，用 Godot 4.5 + C# 写成，只开发 `godot/` 这一条线。

同一天把重写早期用作对照物的那份原型（另一套渲染技术栈）从工作区移出，整份归档在标签 `ts-oracle-final`。它是查证用的参照，不是本项目的源码，也不参与构建。

本决定**取代 [ADR-0001](0001-godot-single-track-and-save-compat.md) 中「那份原型的代码永久保留在仓库里作对照」这一条**，其余条款（单线开发、线上部署冻结、跨引擎存档不承诺）继续有效。

## 为什么原型可以移出工作区

- 它自 2026-11-08 起已零维护，只在复核旧结论时被引用。
- 重写的等价性结论已经沉淀成文：九组差异清零七组半，剩三项都是表现层或明确不做
  （见 `godot/EQUIVALENCE_VERDICT_2026-11-10.md`）。结论不依赖「随时能跑一遍对照」来维持。
- C# 侧已能独立承担校验：内容形状、跨文件引用、素材路径都在
  `godot/tests`（324 项）里。

## 移出了什么、为什么留什么

| 处理 | 内容 |
|---|---|
| 移出工作区（仍在标签里） | 那套原型技术栈的源码、测试、构建脚本、入口页、包管理与类型配置，以及只服务于它的 Web 外壳、部署配置、编辑器技能；`docs/` 里讲那套实现与运维的六篇 |
| 保留 | `godot/`（唯一开发线）、`inotia4/`（逆向一手材料）、`docs/adr`、`docs/agents`、`docs/` 里讲共享内容格式与玩法规则的四篇 |
| **必须保留** | `public/` —— 它是运行时依赖。`godot/scripts/Application/ContentRoot.cs` 直接找 `../public` 读 `content/` 与 `assets/`，删掉游戏起不来 |

## Consequences

- **对照能力改为「按需取回」**：删除前打了标签 `ts-oracle-final`。
  `git checkout ts-oracle-final -- src tests package.json tsconfig.json tools`
  之后可恢复那 81 项对照测试（`node --test tests/godot-*.test.ts`）。用完可以再删。
- **「与原版一致」的依据变成逆向记录与底账**：`inotia4/docs/` 记原包字节与反汇编，
  `godot/REWRITE_REVIEW.md` 记历史核对结果。这两处的准确性从此更重要。
- **`public/content/debug/start.json` 失去生成器**：GM 现场表（1.6MB）已入库，
  以后要改只能手改 + 跑域自测确认能解析。
- **风险**：本机仓库没有配置远端，标签只在本地。仓库一旦丢失，标签一起没了。
  建议尽快加远端并推送（含标签：`git push --tags`）。
