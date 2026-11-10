# 下线 TS 版：仓库只保留 Godot

2026-11-10，维护者决定把从 GitHub 下载的 Phaser/TS 源码从工作区删除，仓库以后只开发 `godot/`。`inotia4/`（原版 APK 逆向）保留，`public/`（内容与素材）保留。

本决定**取代 [ADR-0001](0001-godot-single-track-and-save-compat.md) 中「TS 版代码永久保留作 oracle」这一条**，其余条款（单线开发、线上部署冻结、跨引擎存档不承诺）继续有效。

## 为什么可以删

- TS 版自 2026-11-08 起已零维护，只在对拍时被引用。
- Godot 版的对拍沉淀已经落地：九组差异清零七组半，剩三项都是表现层或明确不做
  （见 `godot/EQUIVALENCE_VERDICT_2026-11-10.md`）。等价性的结论已经写在文档里，
  不再依赖「随时能跑一遍对拍」来维持。
- C# 侧已经能独立承担校验：内容形状、跨文件引用、素材路径都在
  `godot/tests`（324 项）里，`validate:content` 的职责早就转移过去了。

## 删了什么、为什么留什么

| 处理 | 内容 |
|---|---|
| 删除 | `src/`、`tests/`、`tools/`、`index.html`、`package.json`、`package-lock.json`、`vite.config.ts`、`tsconfig.json`、`android/`（WebView 壳）、`deploy/`（Web 站 nginx）、`.agents/skills`、`.claude/skills`、`CLAUDE.md`，以及 `docs/` 里讲这套实现与运维的六篇 |
| 保留 | `godot/`（唯一开发线）、`inotia4/`（逆向一手材料）、`docs/adr`、`docs/agents`、`docs/` 里讲共享内容格式与玩法规则的四篇 |
| **必须保留** | `public/` —— 它不是 TS 版私有目录。`godot/scripts/Application/ContentRoot.cs` 运行时直接找 `../public` 读 `content/` 与 `assets/`，删掉游戏起不来 |

## Consequences

- **对拍能力改为「按需取回」**：删除前打了标签 `ts-oracle-final`。
  `git checkout ts-oracle-final -- src tests package.json tsconfig.json tools`
  之后可恢复 81 项对拍（`node --test tests/godot-*.test.ts`）。用完可以再删。
- **「与原版一致」的依据变成文档与标签**：新人按 `godot/MIGRATION_REVIEW.md` 的
  记录判断，不再能随手跑一遍验证。所以那份底账与 `inotia4/docs/` 的准确性更重要了。
- **`public/content/debug/start.json` 失去生成器**：GM 现场表（1.6MB）已入库，
  以后要改只能手改 + 跑域自测确认能解析。
- **风险**：本机仓库没有配置远端，标签只在本地。仓库一旦丢失，`src/`/`tests/`
  与标签一起没了。建议尽快加一个远端并推送（含标签：`git push --tags`）。
