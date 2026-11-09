# 任务台账：每次更新都要记一笔

本仓库（艾诺迪亚 · 故事）的**所有改动**都要在工作区根目录的 `ledger/` 里留一条记录。

`ledger/` 是「任务台账」插件的数据目录：一个任务一份过程文档，记着这件事**谁在做、做到哪一步、什么时候结**。
它和 commit 不是一回事：commit 记「代码改了什么」，台账记「这件事的归属与进度」。两边都要有。

> 一句话：**没有记进 `ledger/` 的更新，等于没做完收尾。**
> 手上没有台账插件的 agent，也要先把「这次改了什么」写进 `ledger-inbox/`，回到 DSH 会话再补进 `ledger/`。

---

## 一、有 task-ledger 插件（DSH 会话）

直接跑命令。**不要手改 `ledger/` 里的任何文件**（连标题、错字、执行记录都不能手改）——台账由脚本维护，手写会把数据写坏。

```powershell
# 可执行文件在 task-ledger 插件的 skill 目录里，每台机器装的位置可能不同：
#   Windows：<插件目录>\skill\scripts\bin\ledger-windows-amd64.exe
#   macOS / Linux：<插件目录>\skill\scripts\progress
# 本机（DSH desktop profile）当前是：
#   C:\Users\charlotte\.dsh\profiles\desktop\node_modules\dsh-task-ledger\skill\scripts\bin\ledger-windows-amd64.exe
$ledger = "<本机插件目录>\skill\scripts\bin\ledger-windows-amd64.exe"

# 建任务并认领（--self 表示现在就做；标题一句话说清做了什么，别加类型前缀）
& $ledger new --title "……" --tags "标签1,标签2" --category "分类" --self --repo "<仓库根>"

# 记一条进展：写结论 / 文件:行号 / 符号名 / 提交哈希之一
& $ledger log --id <任务号> --note "改了……；验证：……"

# 结案（用户明确说「结束掉 / 做完」时才跑）
& $ledger close --id <任务号> --summary "做完了什么，验证结果"
```

口径：

- 一轮有可见产出 → 至少一条 `log`；一次状态 / 结论变化一条，不是一个工具调用一条。
- `--tags` 1~5 个，含中文时每条最多 4 个字；`--category` 建任务时定死，之后谁都改不了。
- 任务号就是 `new` 回执里的那一串（形如 `20261109-0841-62e0-实施-godot-移动与操控收尾票`）。
- 改过程文档正文（Background / To Do / Next / Process / Conclusion）必须紧跟一条 `log`；`## Execution Log` 一节禁止手写。

---

## 二、没有这个插件（Claude Code / Codex / Cursor / 一次性脚本 …）

在 `ledger-inbox/` 下**新建一个 md 文件**，文件名 `YYYYMMDD-HHMM-<一句话的短名>.md`，照 `ledger-inbox/_template.md` 填：头部三行（时间、执行者、提交短哈希——还没提交就写「未提交」）加三个小节：

1. **改了什么** —— 行为层面说清，不要只列文件；
2. **改了哪些文件** —— 路径清单；
3. **验证** —— 跑了什么命令、结果如何；没验证就写「未验证」和原因；
4. **提交** —— 短哈希；还没提交就写「未提交」。

写完照常提交，并在回复里告诉用户一句：**「已写台账待入账：ledger-inbox/xxx.md」**。
不要自己去动 `ledger/`：没有脚本就会写坏。

> 为什么要单独放 `ledger-inbox/` 而不是直接追加到某个公共文件：多个 agent 并行时，一人一个文件才不会互相冲突；DSH 会话入账后按文件消费，也不会漏。

---

## 三、回到 DSH 后怎么补账

DSH 会话开工第一步先看 `ledger-inbox/`：

1. 有未入账文件 → 逐条 `log`（已有任务）或 `new --self`（新任务）把内容记进 `ledger/`；
2. 记完把文件用 `git mv` 挪到 `ledger-inbox/archived/`：原始记录留着，活动目录保持干净，一眼就能看出还有没入账的；
3. `log` / `new` 的回执里会带任务号，入账内容要能对上。

`ledger-inbox/` 里还有文件、而 `ledger/` 里找不到对应记录 ⇒ 这次更新就是没入账，别当已经记过。

---

## 四、为什么要这么麻烦

- **能追溯**：隔几天回来，或者换一个人接手，看台账就知道这件事做到哪、为什么停、下一步做什么。
- **口径单一**：进度只在一个地方，不在聊天记录、commit message、`docs/` 三处各说一套。
- **跨工具连续**：不同的 agent 工具轮流上阵时，靠 `ledger/` + `ledger-inbox/` 接力，不靠谁记得。
