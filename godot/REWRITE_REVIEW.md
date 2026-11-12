# Godot 重写逐文件自检（历史底账）

> **这份文件的定位**：本项目是对原版《艾诺迪亚4》的逆向重写——规则、内容与素材都从原包（`inotia4/`）逆出来，用 Godot 4.5 + C# 写。本文是重写过程中留下的逐文件核对底账，核对时另有一份参照原型当对照物；下面出现的 `src/…`、`tests/…`、`docs/architecture.md`、`docs/module-guide.md` 都指那份原型（已归档在标签 `ts-oracle-final`），不是本项目源码。**现行结论见文末「2026-11-10 收尾结论」一节**（含判定口径与四项已知差异），本文前半部只作查证用。

固定基准：`f605b02d309beda60aabfd1146bd4c9f8d2fccf5`。日期：2026-11-01。

**已完成基准范围的逐文件静态核对并修复可独立确认的问题，当前仍不能认定 Godot 与原版完全等价。** 剩余功能缺口列在下文，不能把编译成功、页面存在或历史主线助手运行成功当成重写完成的证明。

对应清单：[REWRITE_AUDIT.json](REWRITE_AUDIT.json)。每个目标文件都有原始依据、核对状态和具体备注；其中另列全部内容文件的消费关系、定向回归文件及逐问题提交。

| 范围 | 核对方式与边界 |
| --- | --- |
| 基准中 221 个代码、场景、配置、说明及历史测试文件 | 全部建立对应并静态核对。历史测试入口检查组织与数据来源，没有逐条重审或执行其全部断言。 |
| 41 个已跟踪的 `.uid` 文件 | 格式及同名脚本关联检查通过；它们只是引擎资源标识，不含游戏规则。 |
| 新增 2 个规则适配文件 | 按压指针管理与资源上限序列化，分别沿用原版行为并有针对回归。 |
| 434 份原内容文件 | 416 份地图经世界索引读取，15 份目录已有加载入口，泉水、换装、调试 3 份目录缺完整消费链。共用原文件，没有复制或改写内容。读取关系不代表所有地图已实机运行。（434 是 2026-11-01 基准时的份数；内容此后有增补，当前 436 份，见 AGENTS.md。） |
| 原版源码与测试 | 沿目标文件追踪对应实现、调用方和相关测试；不声称全部原版文件均被逐行重新审查。 |

**按模块完成的修复**

| 模块 | 本次修正的实际行为 |
| --- | --- |
| 输入与界面 | 快捷槽各自保留编号；按压只接受持有指针；正确区分鼠标与空闲；退出时解除设置订阅；连续选择清理旧按钮焦点；安全区默认位置；长按加点重复间隔。 |
| 背包、任务、角色 | 按物品身份整理；每次跨图重置商店访问库存；伙伴技能成长包含被动、后续动作和反应；保留职业立绘锚点；任务空分组、计数标签与锁定颜色；装备五维进入加点预览；地面宝石不丢失；零箱品质不多抽随机数。 |
| 存档 | 读回装备宝石和词条；生命、魔法上限改为具名对象；格式升至 38，补齐 37→38 升级。旧空上限按面板重算，当前血量、魔力保留；正常的旧具名上限保持不变。重复启动自动存档重建计时基准；坏保底快照在写入前拒绝，剧情世界快照与查询互不污染。 |
| 战斗规则 | 阵营与成员成长身份；副手负数取整；抗性上限；动态魔力费用；快照隔离；随机数消费顺序；高数值血量与仇恨；敌人选技、一次性限制与冷却接线；血量门读取增益后上限；增益缺省附加动作不再异常；事件目标、重复边界、非法动作时长。 |
| 世界运行 | 当前操控者每帧推进；队员移动按秒换算并避免重复推进；暂停与不能移动状态；持续效果及状态到期；成员资源、增益进入结算；地图敌人的等级、精英配置、血魔写回和任务生成资格。 |
| 剧情与表现 | 原格式的旗标、选择、移动和遭遇命令；世界条件保留字符串、数字和布尔值的区别；舞台起点/朝向/走路失败处理；完整派发并行动作；播放姿态和末帧；等待淡入淡出；附着特效跟随接收者；一次性特效延迟/末帧；伤害数字槽释放；循环音频与标题纹理释放。 |

本次产生 65 个修复提交，分别记录修复行为和验证结果。完整提交清单在对应清单的 `fixCommits`，可用 `git log f605b02..HEAD --oneline` 查阅。没有加入原项目不存在的玩法，也没有借审查改造无关结构。

## Standards

本次改动未发现新增的硬性规范违规。新增回归均放在根目录 `tests/*.test.ts`，辅助编译器仅放 `tests/support/`；未往历史 C# 总测试入口追加测试。存档结构变化同步更新 TypeScript 与 C# 的格式和升级链，包含上一版与坏档回归。保留用户原有 `project.godot`、未跟踪资源标识和工作记录。

引擎不同造成的必要适配不直接判为结构问题：Godot 节点与控件替代 Phaser 场景和对象；`user://` 文件替代浏览器存储；磁盘纹理读取替代浏览器资源请求。规则仍应按原实现核对。原生导出包的资源路径和完整跨引擎存档互读没有验收，不能承诺兼容。

完整源码审查仍确认两项既有规范边界没有满足，不计作本轮新引入：

- `StoryDirector` 在演出前执行正式世界命令；`docs/architecture.md:89`、`docs/module-guide.md:60` 要求演出成功后再提交。
- `StoryDirector` 与 `StoryCommandExecutor` 逐条修改状态，缺整批预演及失败恢复；`docs/architecture.md:36`、`docs/module-guide.md:124` 要求剧情批次成功后才整体提交。

规范维度：**0 项新增违规，2 项既有边界违反；最严重的是剧情失败可能留下部分正式状态。** 下述验证阻塞另行说明，不伪装为检查通过。

## Spec

修复后仍有 **9 组功能或行为差异**。这不是新增需求，也不是认可这些差异为最终实现；它们需要连同缺失的状态管理、调用路径或引擎表现一起处理。P1 表示会影响状态或流程的高优先级问题，P2 表示其余需要对齐的行为或表现问题。

对本次战斗接线的最终复审另发现 2 项问题，均已修正并回归：缺省增益附加动作会空引用（P1），敌人选技读取增益前的生命上限（P2）。限定复审未再发现可复现的新错误，不等同于下列历史缺口已消除。

| 问题组 | 原始依据与剩余差异 | 原因和本次处理 |
| --- | --- | --- |
| 1. 剧情提交与身份（P1） | `story-scene`、`story-commit`、`story-runtime`、`story-presenter`：演出前就写正式世界，失败可能继续；演员绑定、多实例、保留位置、事件重复/优先级、任务目标转化不完整。 | 原版先预演，成功后统一提交，失败恢复原状态；Godot 将这些步骤分散在导演、舞台和世界。已修独立命令与演出时序，未把局部补丁包装成整批回滚。 |
| 2. 战斗续存和会话（P1） | `session`、`combat-clock`、`world-combat`、`combat-snapshot` 测试：共享时钟/冷却、部分小数帧进度、召唤重建与移动状态未完整保存；部分 JSON 形状也不同。 | 缺对应的会话字段与恢复顺序。已修快照别名和资源子结构；保存成功不等于完整恢复战斗，格式 38 也不代表整个存档已跨引擎互通。 |
| 3. 队伍战斗剩余规则（P1） | `party-combat`、`frenzy-animation`、`world-combat`：群体/血量/装甲修正、恢复脉冲、伙伴击杀经验、双持/狂气选择、捕获与剧情移除判定仍有遗漏（整队败北管线已接）。 | 相关装备、队伍状态和动作选择链尚未完整接上。已接现有成员属性/成长/资源接口，未只添空类型或直接套用主角规则。 |
| 4. 移动与操控对象（P1） | `movement-world`、`world-scene`、队伍归位测试：动态身体占位、水减速和碰撞分离不完整；控制伙伴后部分出口/交互/拾取仍使用主角位置；部分补间暂停未对应。 | 原版所有角色共用移动与物理层，当前存在直接写坐标。已修步长、重复推进和统一暂停入口，其余需贯通角色位置来源。 |
| 5. 多层角色与混合表现（P2） | `characters`、`effects`、`blend-modes`、`map-layers`：多层角色片段已逐层画（原为只读首层，161 个片段的第二层从未画过）；混合方式共用一张表，`screen` 仍按叠加近似；增益着色与受击闪白已接（原版 `status-color.ts`）；换装外观合成已接（原版 `wardrobe.ts`，主角、上场伙伴与剧情舞台上的队员）。 | Phaser 图层/相机效果不能逐行替换为父节点材质。已修播放、末帧、生命周期、逐层绘制、颜色矩阵着色与换装合成；剩余是 `screen` 的近似。 |
| 6. 掉落、投射物与反馈（P2） | `ground-loot`、`mana-gems`、`combat-feedback`、`combat-presenter`：飞行掉落与拾取动画、魔力宝石领取、部分投射物方向/转向、受击显隐和振动尚未完整消费。 | 数据存在但缺相应动作或视图调用。已修宝石数据保留、落点规则、数字池和附着对象；未将未接入的表现称为完成。 |
| 7. 界面与音频生命周期（P2） | 原 `src/ui/`、标题/菜单场景、`game-audio`：对话分页头像、取消/错误重试、任务弹层细节、冷却显示、键位覆盖、动态缩放、操控头像、标题功能及音频缓存/声部仍有差异。 | 通用 Godot 控件只覆盖部分原界面流程。已修明确的回调、输入、长按和资源释放问题；精确剩余按对应 UI 文件列出。 |
| 8. 内容消费与校验（P1） | `content-validation`、`content-relations`、`springs`、`wardrobe`、`debug/start`：大多数 C# 目录仅反序列化，缺完整跨文件校验；三份目录缺完整运行链。 | 解析成功不会自动拒绝遗漏字段或保证消费者存在。保留原内容并标记缺口，没有虚构替代规则。 |
| 9. 细节与边界（P2） | `InventoryViews` 的数字名称排序、`CombatFeedback` 空列表随机数消费、`ThreatLedger` 数字范围等，见逐文件备注。 | 两种语言的排序/数值边界不同；已修本次可独立验证的明确问题，其余不以“语言不同”宣称等价。 |

规格维度：**9 组剩余差异；最高为 P1，剧情失败可能留下正式世界的部分改动。** 各组内的文件、来源和未解决细节以对应清单为准。

**验证结果与限制**

- 使用 Node 24.22.1；TypeScript 类型检查通过。
- 完整 Godot C# 工程编译通过：0 错误，16 个警告。实际运行、点击与触控效果未验收。
- 新增 38 个定向回归文件均分别通过，直接编译真实 C# 规则源码；两个场景回归只替换引擎协作者，执行实际场景方法。部分同时运行原 TypeScript 函数作对照。19 项新增规则测试、25 项存档及相关测试、12 项原剧情姿态/物理命中测试，以及最后 4 项状态边界和 2 项集成测试分别通过。其它按问题执行的回归和命令见对应清单与提交说明。不同批次有重复，不能相加宣称互不重复覆盖量。
- `npm test -- ...` 包装命令在本机 Windows 报 `spawnSync npm ENOENT`；改为先执行 `node node_modules/typescript/bin/tsc --noEmit`，再以 `node --test` 运行明确选定的相关文件。
- `npm run validate:content` **未通过**：现有 `tools/build-icon-atlas.ts` 将文件 URL 当磁盘路径，产生 `D:\D:\Desktop\...`。未修改无关构建工具，也未跳过此错误后声称内容验收完成。
- 没有执行全量单元测试、独立安装/导出验收，没有启动浏览器或游戏界面。历史主线助手会自动满足目标和判定遭遇成功，不能验证真实行走、战斗和剧情完整体验。

固定点差异命令为 `git diff f605b02...HEAD`。开始时差异为空；根据本次明确指令，以整个 `godot/` 作为审查范围，固定点用于追踪本次修改。

审查计数：Standards 新增 0 项、既有 2 项，最严重为剧情失败后的状态残留；Spec 剩余 9 组，最高为 P1 的剧情提交与恢复差异。

## 2026-11-02 增量补齐（继续对照归档原型）

本轮只做能由原实现给出确定口径、且可用同一份内容做 TS↔C# 对拍的规则，不改场景表现，不引入原版没有的玩法。

| 原版文件与范围 | 目标文件 | 状态 |
| --- | --- | --- |
| `src/domain/campaign.ts` 的 `QuestTargetChange` 与 `quest.targetChanges` | `domain/Story/CampaignContent.cs` | 已完成：解析 `goal`／`enemyId`／`actor`／`removeAfterInteraction`／`changedText`／`interactText`；实测内容 13 个任务 20 条 |
| `src/domain/quest-enemies.ts` 的 `snapshot()` | `domain/Story/QuestEnemyWatch.cs` | 已完成：进行中任务的击杀目标、物品掉落来源、`targetChanges.enemyId` 三类合并；仍按任务簿版本缓存、版本未变返回同一集合 |
| `src/domain/combat-feedback.ts` 的 `choose()` | `domain/Combat/CombatFeedback.cs` | 已完成：素材池为空时仍抽一次随机数（原版下标恒为 0、取到 `undefined`），避免空池让后续战斗随机序列错位 |

**捕捉链（2026-11-02 第二批已完成）**：

- `Session.WeakenQuestTarget`：残血（跨过 30%）或致死一击时把敌人换成 `quest-target:<enemyId>`
  可交互角色，以 `place` + `scope:"visit"` 写入剧情世界，并把源敌人记为本次进图永久占用
  （`EnemyState.Capture`）。查找规则与 `canSpawnEnemy` 前置判定照原版。
- `Session.Interact` 的 `quest-target:` 分支：认 `removeAfterInteraction`、校验本次进图与可见性，
  按目标 kind 各记一条事实（`talk`／`interact` 同时挂时会各记一次），交互后把角色从剧情世界撤下。
- `StoryDirector.HealthChanged`：30% 血量门，先尝试捕捉，失败再落到
  `battle` 源的 `health-below-30:<敌人>` 事件；`StoryEventTrigger` 相应补上 `key`／`repeat`。
- `Session.EnterMap`：按 `capture.map`／`capture.visit` 清掉过期捕捉，源怪重新按生成点登记。
- 世界交互入口 `WorldScene.TryInteract` 改走 `Session.Interact`，并把实体 `hint` 传给对话。

**仍未接**：战斗伤害结算还没有调用 `HealthChanged`，所以实机里敌人不会自己变成可交互目标；
遭遇战判胜也还没把 capture 的生成点算作已清场。这两处需要接战斗回调并实机验收。

**验证**：`tests/godot-quest-target-changes.test.ts`（13/20 条、quest-18 的监视集合与 TS 一致）、
`tests/godot-combat-feedback-random.test.ts`（空池抽 2 次、可见素材与 TS 一致）、
`tests/godot-quest-enemy-spawn.test.ts` 与 `tests/godot-quest-journal.test.ts` 复跑通过；
`npm run typecheck`、`dotnet build godot/Inotia4.csproj`（0 错误）通过。

## 2026-11-02 增量补齐（剧情收尾提交）

`src/domain/story-commit.ts` 只有 61 行，语义却很密：演出结束后世界停在哪，全由它决定。
早先的实现只做了「travel 把玩家带回舞台落点」，NPC 的最终姿态、旧身份、归队 NPC 的地图副本、
事件完成旗标都没提交，剧情一结束世界就退回演出开始时的样子。

| 原版文件与范围 | 目标文件 | 状态 |
| --- | --- | --- |
| `story-commit.ts` 的 `storyCommitCommands` 全文 | `domain/Story/StoryCommit.cs` | 已完成：四段规则逐条对照（落位投影、`entity:` 重绑定、`cast` 副本移除、`bindings` + `travel` + `flag`） |
| `story-performance.ts` 的 `StoryStageSnapshot`／`SceneActorState` 提交子集 | 同名文件的 `StoryCommitStage`／`StoryCommitActor` | 已完成：只收提交用到的字段，镜头/帘幕/音轨不参与命令合成 |
| `story-world.ts` 的 `place.mapFromStage` | `StoryWorld.cs` 的 `PlaceCommand.MapFromStage` + `WorldCommands.cs` | 已完成：内容里当前 0 处使用，但投影判定需要它才与原版等价 |
| `StoryNodeCommit.commands`（原版一次执行整批） | `StoryCommandExecutor.WorldLog` + `RecordingSink` | 已完成：本实现边演边执行，收尾要拿回这批发过的命令做投影，因此转发时留一份类型化副本 |
| `StoryStageSnapshot.retainPlayerPosition`／`cast` | `StoryStage.RetainPlayerPosition`／`SetCast` | 已完成：`PlayStage` 解析，`WorldScene.CommitStage` 使用 |

**为什么要有 `Incremental`**：原版 `commit.commands` 从未执行过，提交时才整批跑；本实现在
`StoryDirector.Enter` 阶段已经执行了 world 命令、在 `Next` 里执行了其余命令。若照原版整批再跑一遍，
会二次接任务、二次给物品。`StoryCommitResult.Commands` 保持原版的完整序列（对拍用），
`Incremental` 只含收尾阶段才产生的命令（隐式落位、投影改写、重绑定、副本移除、travel）。

**同一模块内仍存在的差异**（不宣称完全等价）：

- `entity:` 重绑定分支已实现并有用例覆盖，但本实现的舞台登记表用 `worldEntityId` 作演员 id，
  不会出现 `entity:<旧 id>` 这种身份，所以实机上这条分支目前不触发。
- `changes` 用舞台的 place 登记表近似原版表现层累积的 `getWorldChanges()`：范围是「本次演出摆过的人」，
  可能包含没被移动过的实体。写的是同值 place，不改变状态，但与原版的「只记变更」不完全相同。
- 事件完成仍由 `FinishStory(scriptId)` 写 `_eventsDone`，收尾额外按原版写一条 `flag(eventId)`。
  两套键（scriptId 与 trigger.Id）在 `UpdateTriggers` / `MarkEventDone` 之间本来就不一致，属既有问题，本轮未动。
- 演出项失败仍「丢这一步继续演」（原版整场中止）。收尾仍会照常提交，因此失败位置会被写进正式世界。

**验证**：`tests/godot-story-commit.test.ts`（5 个场景与 TS `storyCommitCommands` 逐条对拍：
投影+隐式落位+travel、旧身份撤销、队伍副本移除、保留位置不 travel、完成态旗标）、
`tests/godot-story-command-log.test.ts`（下发命令既进日志也照样转发、投影取舞台最终坐标）；
`godot-world-commands`、`godot-story-world-snapshot`、`godot-quest-enemy-spawn` 复跑通过；
`npm run typecheck` 与 `dotnet build godot/Inotia4.csproj`（0 错误）通过。

## 2026-11-02 增量补齐（捕捉任务闭环）

上一轮的 `targetChanges` 只做到「任务怪不会被档位筛掉」；这一轮把结算链接上。

| 原版范围 | 目标文件 | 状态 |
| --- | --- | --- |
| `session.ts` 的 `weakenQuestTarget` | `Session.WeakenQuestTarget` + `EnemyState.Capture` | 已完成：查找规则、`canSpawnEnemy` 前置、`place` + `scope:"visit"`、源怪永久占用 |
| `session.ts` 的 `waitingGoals` | `QuestJournal.WaitingGoals` | 已完成：进行中任务的 talk／interact 目标，按 `characterId` 优先比对 |
| `session.ts` 的 `interact` | `Session.Interact` | 已完成：`quest-target:` 三道门、按 kind 各记事实、`removeAfterInteraction` 撤下 |
| `session.ts` 的 `enterMap` 捕捉清理 | `Session.EnterMap` | 已完成：`capture.map`／`capture.visit` 对不上就清，源怪重新登记 |
| `story-director.ts` 的 `healthChanged` | `StoryDirector.HealthChanged` + `HealthChange` | 已完成：30% 阈值（`trunc(max*3/10)`）、致死一击、事件兜底 |
| `story-graph.ts` 事件触发器的 `key`／`repeat` | `StoryEventTable.StoryEventTrigger` | 已完成：内容 593 条事件、186 条 `repeat` 全部解析 |
| 世界交互入口 | `WorldScene.TryInteract` | 已完成：改走 `Session.Interact`，把实体 `hint` 传给对话 |

**验证**：`tests/godot-quest-capture.test.ts`（quest-18 全链：换人字段、源怪状态、一次交互记账、
撤下后不再可交互，与 TS 逐字段对拍）、`tests/godot-health-gate.test.ts`（跨阈值捕获、致死一击捕获、
无转化目标时落到 `event-55`、血量未降不接管）。

**战斗接线（2026-11-02 第三批已完成）**：

- `WorldScene.DamageEnemy` 按原版 `settleHit` 的顺序改为「先算拟扣后的血量 → 问剧情 → 再决定扣多少」。
  被捕捉接管时撤下源怪（`RemoveMapEnemy`）并调 `ApplyStoryCommand` 把 `quest-target:` 摆到场上，
  返回 true 让调用方跳过击杀结算——否则同一串多段伤害会接着打死只剩 1 点血的它。
- `WorldEnemyRoster.CompletedEncounters` 补上 `capture is null`：被剧情接走的生成点不算清场
  （原版 `state.deadUntil !== undefined && !state.capture`）。

**仍未接（下一轮）**：

- `quest-target:` 角色的名字与头顶提示仍按 actor 定义走，`changedText` 目前只进对话首句；
- `campaign.enemyPlacements`（`activeQuest` 强制生成点）在内容里是 0 条，暂不实现，等有数据再接。

## 2026-11-02 自测修复（5 条既有失败）

`dotnet run --project godot/tests` 之前有 5 条失败，逐条核对后**全部是用例过时**，实现本身与原版一致：

| 用例 | 结论 |
| --- | --- |
| world 命令解析 | travel 用例还是平铺 `map/x/y`；原版与内容都是 `destination:{...}` |
| 读槽三态 | 用例把 38 当成「未来版本」，而 `SAVE_FORMAT` 已经是 38 |
| 升级链 33→37 | 同上，`Upgrade(38)` 不再是未来版本 |
| 魔力宝石 | 原版 `rollManaGem` 最后一行 `return landing`，全部不可达也返回落点 |
| 斜走滑墙 | 用例的几何按角色半宽 8 算，调用的却是默认 4（原版 `TERRAIN_RADIUS`） |

修完 271 通过、0 失败。**移动判定已对齐**：`MovementSolver.Step` 增加可选碰撞盒参数，
玩家与手动操控的伙伴改按角色 `collision` 判定（原版 `canMove` + `collisionAt`）；
敌人追近等没有身体信息的调用仍用地形半径（原版 `TERRAIN_RADIUS`）。
`TeleportPlayer` 的落点检查仍按地形半径，因为传送不参与行走滑动。

**战斗期事件派发**：`DamageEnemy` 在 battle 事件分支上先写 `MarkEventStarted`，再 `CallDeferred`
排演 `PlayStory`。演出期间 `CanControl` 为假，`CombatRuntime.SetPaused("control")` 会把战斗停住，
播完复用现有的收尾提交。当前内容里 19 条 `health-below-30` 事件都靠这条路径。

## 2026-11-02 增量补齐（泉水与恢复药）

这两块之前都只有「有内容、没规则」：`springs.json` 的 5 档 20 条效果没解析，
内容里 29 张图的 30 口泉水只是站着不动的 `clear-springs`；恢复药被当成
「在队伍界面结算」拦在 `Bag.Use` 之外，而队伍界面并没有那个入口——喝药等于没反应。

| 原版文件与范围 | 目标文件 | 状态 |
| --- | --- | --- |
| `src/domain/springs.ts` 的 `parseSprings` | `domain/Content/SpringCatalog.cs` | 已完成：版本、喝空外观、档位字段、效果挂靠与权重的校验口径逐条照搬 |
| `src/domain/springs.ts` 的 `rollSpring`／`rollSpringEffect` | 同文件的 `SpringRoll` | 已完成：按等级过滤后均匀取一档；同档内按权重累减，随机数只抽一次 |
| `src/domain/springs.ts` 的 `SpringVisits` | `domain/World/Springs.cs` | 已完成：`map`／`used` 快照、同图沿用、`Drain` 只认当前地图 |
| `src/domain/scene-visit.ts` 的 `entity.spring` 分支 | `WorldScene.RollSpringActor` | 已完成：进图时按主角等级把角色换成掷出来的那一档；喝空的画成 `springs.empty` |
| `CHAR_DrinkSpring`（`world-scene.drinkSpring`／`drainSpring`） | `WorldScene.DrinkSpring`／`DrainSpringActor` | 已完成：heal／heal-mana／buff／spawn／skill-point 五种效果、换水井外观、提示与音效 |
| `src/domain/recovery-items.ts` 全文 | `domain/RecoveryItems.cs` | 已完成：冷却（逻辑帧）、持续回复、区间／比例两种回复、弱点与佣兵团加成、四类拒绝原因 |
| `world-combat.useRecoveryItem` | `WorldScene.UseRecoveryItem` | 已完成：按上阵名单收集成员、睡眠与佣兵团加成、成功才播音效 |
| 背包与快捷栏的用药入口 | `BagPanel.UseRecovery`／`WorldScene.UseShortcutItem` | 已完成：`recover-health` 与 `regenerate` 改走全队结算，不再抛「要在队伍界面使用」 |

**对不上的地方与处理**：

- 泉水权重之和不足 10000 时，原版掷 0..9999 的定值骰会落空并走通用提示；`rollSpringEffect`
  本身就是按权重归一化、没有落空分支，所以这里保持归一化——与原版实现一致，不是新差异。
- 恢复药的区间式回复在原版是 `Math.floor(random()*(max-min+1))`，C# 照写；
  回血百分比那一步原版用 JS 的 `Math.round`（.5 向上），这里用 `floor(x+0.5)`，
  因为 C# 的 `Math.Round` 默认是银行家舍入，会在 `.5` 上与原版差 1 点。
- 泉水回血写的是主角角色卡（`hero.SetHealth`），与 `session.setHealth` 有角色卡时的分支一致。

**验证**：`tests/godot-springs.test.ts`（6 个等级 × 5 个随机数取档、5 档 × 3 个随机数取效果、
`SpringVisits` 的同图／换图语义）、`tests/godot-recovery-items.test.ts`（区间上下限、冷却、
睡眠拦截、满血拒绝、灵药比例式全队回满、持续回复的生效名单、弱点＋佣兵团加成）；
既有 9 条 Godot 规则回归与 C# 领域自测 271 条全绿。

## 2026-11-02 增量补齐（任务物品生成）

内容里 159 张图上有 263 个任务物品生成点（`questItemSpawns`），此前 C# 侧**完全没解析**：
收集类任务（比如「记忆碎片」）需要的地面物品根本不会出现，任务也就交不掉。

| 原版文件与范围 | 目标文件 | 状态 |
| --- | --- | --- |
| `content.ts` 的 `QuestItemSpawn` | `domain/Content/MapDefinition.cs` | 已完成：`id`／`quest`／`item`／`x`／`y`／`respawnFrames`，实测 263 条 |
| `quest-item-spawns.ts` 的 `QuestItemGenerators` | `domain/World/QuestItemGenerators.cs` | 已完成：进图建表、150 帧一档检查、`collected` 区分一次性与重刷、`captureState`／`restoreState` 的逐项校验 |
| `session.ts` 的 `enterMap` / `advanceCombatFrames` / `restoreState` | `Session.EnterMap`／`WorldScene` 帧循环／`SessionState.QuestItemGeneration` | 已完成：进图传本图生成点、每逻辑帧推进、捡到掉落回报、状态进存档 |
| 地面拾取后的回报 | `WorldScene.CollectGroundLoot` | 已完成：把捡到的掉落 id 交给生成器，一次性生成点作废、其余重新计时 |

**按最接近原意处理的地方**：

- 原版 `advance` 的判据是 `nextCheckFrame >= frame` 就跳过，所以「刚好落在检查节拍上的那一帧」不检查、
  要等下一档。这一条照搬，没有为了「早点刷」而放宽。
- 换图时的清理是把上一次留下的任务物品从地面移除（原版 `captureState` → 过滤 → `restoreState`），
  这里用同样的捕获-过滤-恢复，不做额外的「按地图批量删」。

**顺带修正的一条用例**：`godot-follow-up-growth` 之前断言「伙伴不触发后续技能」，
但按 `combat-follow-ups.ts` 的实现，伙伴只是**换用自己那一档**（概率 160 而不是 180），
`random` 取 0 时照样触发。用例改成用真实 TS 跑同一份数据对拍，两边的 `calls`／`rolls`／
`heroAction` 现在逐项一致——之前那条断言是过渡期的假设，不是实现差异。

**验证**：`tests/godot-quest-item-spawns.test.ts`（6 个生成点铺开、检查节拍、捡走、重刷、
任务不在进行中、一次性作废、换图清理，全部与 TS 同数据对拍）；`godot-follow-up-growth` 改为双面对拍；
51 条 Godot 规则回归、C# 领域自测 271 条全绿。

## 2026-11-03 增量补齐（战斗时钟与冷却续存）

评审表第 2 组「战斗续存和会话」的核心缺口是**时钟与冷却不在会话里**：
`_combatClock`、`_recovery`、`_cooldowns` 三份账都挂在 `WorldScene` 上，
存档只写会话，于是「读档后技能全部就绪、回血相位回到起点、不足一帧的毫秒每次重算」。

| 原版文件与范围 | 目标文件 | 状态 |
| --- | --- | --- |
| `combat-clock.ts` 的 `CombatClockState` | `domain/Combat/CombatClock.cs` 的 `CombatClockState` | 已完成：`{frame, remainderMs}`，校验口径照原版（帧非负、余数落在 `[0,60)`） |
| `combat-clock.ts` 的 `advance(deltaMs, step)` | 同文件 `Advance(long, Func<long,bool>?)` | 已完成：逐帧回调；回调返回 `false` 时**当场停住且不再把剩余毫秒计入余数**（原版直接 `return`） |
| `session.ts` 的 `combatClock` / `cooldowns` / `resourceRecovery` | `Session.CombatClock`／`Session.Cooldowns`／`Session.ResourceRecovery` | 已完成：三份账都归会话；冷却读会话时钟（`() => CombatClock.Frame`） |
| `session.ts` 的 `advanceCombatFrames` | `Session.AdvanceCombatFrames` | 已完成：每逻辑帧先推进任务物品生成器（`status === 'active'` 判定），再交给场景结算 |
| `session.ts` 的 `captureState` / `restoreState` | `Session.CaptureState`／`RestoreState` | 已完成：写 `combatClock`／`cooldowns`／`resourceRecovery`；旧档没有 `combatClock` 时用 `resourceRecovery.elapsedMs` 折出帧号与余数；恢复后把 `elapsedMs` 改写回 `frame × 60`，与原版次序一致 |
| `combat-cooldowns.ts` 的 `CombatCooldownState` | `CombatCooldownStateConverter` | 已完成：存档形状从具名对象改回原版的嵌套数组 `[[角色,[[技能,{readyFrame,durationFrames}]]]]`；读侧跳过不认识的键、写侧顺序与原版一致 |

**接线与一处必须配套的修正**：

- `WorldScene` 的 `_combatClock`／`_recovery`／`_cooldowns` 现在都是转发到会话的属性，
  帧循环改成 `_session.AdvanceCombatFrames(deltaMs, frame => {…})`（原来自己算 `before + frame + 1`）。
- **读档要重建战斗运行时**：原版读档等于新建一份 `world-combat`，运行时的帧游标从恢复后的时钟重新起算；
  Godot 版场景常驻，旧游标还停在读档前那一帧，而 `CombatRuntime.Step` 要求帧号逐个加一，
  时钟被恢复成存档帧号后会直接抛「战斗推进帧无效」。三处读档点（`--savecheck`、系统页读档、标题页/`--continue`）
  都在 `RestoreSaveGame` 之后调用 `ResetCombatRuntimeForRestore()`，顺带丢掉在途动作（对应原版
  `prepareCombatRestore` 把角色清回 `idle`）。
- 补帧回调在这个版本里恒返回 `true`：原版那三个早退条件（倒下／关闭／操控权被拿走）由外层
  「只在可操控时调用 `UpdateCombat`」保证，这里不重复判断，也不改变现有的补帧上限。

**同一轮的收尾（召唤物重建与站位）**：

- 召唤物**会**读档重建：世界快照里逐只敌人补了 `enemyId`／`x`／`y`／`health`／`summonedBy`／`summonAttributes`，
  `RestoreSummons` 先立实体（按快照里那组派生属性盖回去，不重算——主人等级此刻可能已经变了），
  再重建 `summonGroups`，最后才恢复条件、仇恨与各 AI 的记忆。
- 敌人**实时位置**进快照：写侧取节点坐标，读侧盖回名册坐标。
- 召唤物的战斗生命单独记：它们没有生成点，`enemyStates` 里没有它们的位置，只能靠这份快照。

**仍未接（下一轮）**：

- `frenzy-animation` 的 `FrenzyAnimationMemory`（双持／狂气的动作周期选择）在 C# 侧**完全没有**，
  所以 `frenzyAnimations` 这一项仍不进存档；
- 世界快照的 JSON 形状仍与原版 `WorldCombatState`（`roster`／`summonGroups`／`focusTargetId`／`damageCount`）不同，
  跨引擎读档因此还不能宣称互通。

**验证**：`tests/godot-combat-clock.test.ts`（同一串毫秒增量下的帧号与余数、逐帧回调序列、
回调叫停后不累积余数、冷却快照的存档形状与读回后的剩余读数、三种非法时钟状态双方都拒绝）；
`godot/tests` 新增「会话：战斗时钟、技能冷却与恢复相位随存档往返」（含旧档按 `elapsedMs` 折算的兜底）；
53 条 Godot 规则回归、C# 领域自测 272 条全绿，`dotnet build` 0 错误，`npm run typecheck` 通过。

## 2026-11-03 增量补齐（装备普攻、双持/狂气与队伍修正）

承接上一节「时钟与冷却续存」的收尾，这一轮处理第 3 组「队伍战斗剩余规则」里的动作选择与群体修正，
另补两处「数据已就位、世界没接线」的欠账。

| 原版文件与范围 | 目标文件 | 状态 |
| --- | --- | --- |
| `domain/wardrobe.ts`（整文件） | `domain/Character/Wardrobe.cs` | 已完成：目录类型、`hasOffhandShield`、`costumeRecipe`（姿态合并次序与两条抛错口径照搬） |
| `frenzy-animation.ts`（整文件） | `domain/Combat/FrenzyAnimation.cs` | 已完成：`select`／`updateEquipment`／`removeActor`／快照往返；存档形状是原版二元组数组 |
| `session.ts` 的 `frenzyAnimations` | `Session.FrenzyAnimations` + `SessionState.FrenzyAnimations` | 已完成：随存档往返，旧档按「没触发过」处理 |
| `combat-assets.ts` 的 `equipmentAttackFor` | `WorldScene.EquipmentAttack` | 已完成：普攻规则改由当前装备的换装配方提供，片段名仍是写死的四向攻击 |
| `world-combat.selectBasicAttack` | `WorldScene.SelectPlayerBasicAttack` | 已完成：双持优先、狂气其次；动画缺失退成 `BasicAttackWait` |
| `battle.ts` 的 `BasicAttackWait` | `BasicAttackSelection`／`Active.BasicAttackWait` | 已完成：控制器接受「动画缺失」这一支，不出手也不结算 |
| `world-combat.updateEquipment` | `WorldScene.UpdateEquipment`＋按装备签名投影 | 已完成：换装后更新狂气记忆、重算普攻、撤动作换普攻 |
| `dual-wield.ts` 的 `chooseDualWield` | `EquipmentAttributes.ChooseDualWield` | 已修正：改为惰性回调，没资格时不取骰（原来在调用点就把随机取走了） |
| `domain/party-combat.ts`（整文件） | `domain/Party/PartyCombat.cs` | 已完成：`memberCombatModifiers`（职业被动在前、佣兵团技能在后）、六条装备口径、低血阈值、`partyProcSucceeds` |
| `world-combat.partyPassives` | `WorldScene.PartyPassives`（`PassivesOf` 转发） | 已完成：武器/护甲从装备读，生命与上限取角色卡（与原版同源，不递归） |
| `world-combat.collectMana` | `WorldScene.CollectMana` | 已完成：按收集者上限百分比回全队蓝；全灭时宝石留在地上 |
| `settleHit` 的 `earnsExperience` | `GrantDefeatExperience` 判定 | 已完成：队伍成员的召唤物打死也算战功 |

**过程中自查出并修掉的两个真实问题**：换装配方误把背包条目 id（`owned-2`）当物品 id，
导致主角普攻解析失败、完全不能出手；`frenzyWaitFrames` 用 `GetValueOrDefault` 读缺键得到 0，
把「没有等待帧数」误判成有值。

**仍未接**：

- 外观侧（变体、姿态、多图层绘制）：`costumeRecipe` 目前只被战斗取用普攻；
- `domain/party-placement.ts` 的 `choosePartyLanding`：缺 `NavigationWorld` 端口
- ~~`choosePartyLanding`~~：**已接**（连同它要的 `NavigationWorld` 落点查询一起搬：
  `NavigationWorld` + `PartyPlacement.ChoosePartyLanding`，换图/收拢/复活落位改走真落点，
  见 PORTING.md「本轮：伙伴落点与通行世界」）；
- ~~拾取/治疗后的「恢复」表现（`outcomes.recover`）~~：**已补**（连同 `combat-outcomes.ts` 的
  敌人消失、升级特效与 `setPerformanceActive` 的 `outcomes.setVisible` 一起落位，
  见 PORTING.md「本轮：战斗表现层 CombatOutcomes」）；
- ~~整队败北管线~~：**已接**（`memberDefeated` → 死亡淡出 → `playerDefeated` → `DefeatPanel` 的复活圣文／
  返回检查点，`SessionCheckpoint` 与 `PartyRevival` 已落位，见 PORTING.md「本轮：整队阵亡管线与检查点」）。

**验证**：C# 领域自测 282 条全绿（+1：增益着色颜色矩阵；另 +1 剧情姿态名单、+3 伙伴落点用例见前两轮）；
换装合成是渲染层的，域层配方早已就位，这一轮加的是 `--wardrobecheck`（合成 52 段片段、待机片带
50×42／14 帧、主角身上确实换成合成外观，并把片带存成 PNG 肉眼核对过）；
`--defeatcheck`（倒下 → 面板 → 圣文复活 → 返回检查点，复活特效 > 0）、`--attackcheck`（734→720）、
`--enemycheck`（击杀经验 0→3561，倒下表现「消失特效 1 个、淡出中 1 只」）、`--reactioncheck`、
`--allycheck`（上场落点对角 16 像素、敌人打到伙伴且伙伴反击）、`--autoplay --exitcheck` 全过，零 ERROR；
新增 `--layercheck`（18 只多层怪抽 4 只：层数、各层片带、帧数、帧号同步、锚点、混合档全部与内容一致）
与 `--colorcheck`（普通层行系数 0.608／偏移 100，叠加层 1.392／偏移 0，闪白 0.304／177.8）、
`--stageoutfit`（剧情舞台上的队员画的是换装合成外观：76 段片段里 52 段是合成的）
与 `--objectcheck`（同一 actor 连摆 3 个物件＝3 个独立实例、别名指向最后一个、没有写进正式世界）。

## 2026-11-09 差异组 4 收尾（规格票 03）

- ~~就近落点扫描与原版不一致~~：**已修**——`NavigationWorld.Scan` 从「8 像素环形扩散取第一个命中」
  改成原版 `scanNearest` 的「全图半格步长、欧氏距离最近、行优先平局」；此前空地上伙伴落点会
  系统性偏向主角左上方，`nearestBody`／`nearestSettledBody`／`nearest` 三个调用方随之对齐
  （见 PORTING.md「本轮：落点就近扫描对齐原版」）。
- 差异组 4 的域对拍沉淀完成：`tests/godot-movement-solver.test.ts`（窄足底 13 例 + 整盒 9 例，
  对齐 `arcade-movement.update` 的口径选择与 `constrain` 分轴推进）、
  `tests/godot-party-landing.test.ts`（六场景逐例同点，含口袋绕行 Dijkstra 场景，
  对齐 `choosePartyLanding`；动态身体占位另附逐点对拍：同队互不挡、ghost 双向不挡、
  停用不挡、ghost 仍受地形）与 `NavigationWorld.CanStandAt` 同口径对齐。
- `TerrainRoute` 连通块标签为空的分支对齐原版：退回精确搜索而不是直接判不可达
  （防御性口径，16 像素瓦片下正常点总能挂上 8 像素格点）。
  水减速（`godot-water-tile`、`godot-movement-speed`）、
  碰撞边界（`godot-collision-boundary`）与操控者位置来源（`--controlcheck`）此前已绿。

## 2026-11-09 差异组 2 收尾（规格票 04）

- ~~世界快照的 JSON 形状仍与原版 `WorldCombatState` 不同~~：**已接**——`focusTargetId`／`damageCount`
  进世界快照（`WorldSnapshotState`），场景层把两笔账从「恒 null／恒 0」接到真值：按下攻击锁定
  当前选中目标、目标死亡／剧情移除／召唤到期／不可瞄准／团灭与复活收尾时清空；队员被非队伍
  单位命中计数 +1、全队打出过伤害清零（延迟档自动反击由此生效）。
  `summonGroups` 仍按 `summonedBy` 现推（实现差别，行为同口径，见 CombatSnapshotValidation 注释）。
- ~~`frenzyAnimations` 不进存档~~：**已接**（2026-11-03 装备普攻一轮：`FrenzyAnimation` +
  `Session.FrenzyAnimations` 随存档往返）。
- 对拍沉淀：`tests/godot-combat-clock.test.ts`（时钟逐帧／冷却存档形状／非法状态两侧都拒；
  2026-11-03 写毕、本轮入库）与 `tests/godot-combat-snapshot.test.ts`（`prepareCombatRestore` ↔
  `Validate`+`Stationaryize` 判定与静止化逐例一致，9 场景；`focusTargetId` 丢弃规则与
  `damageCount` 保留；JSON 键名与原版 `WorldCombatState` 同名）。
- **复审后修正三处接线**：`focusSelected` 原本错接在攻击键上（原版是**状态栏大面板的点击回调**，
  `world-scene.ts:388`），现接到 `StatusHud` 主角面板的 onFocus；受击计数补上原版那四道生死门
  （`world-combat.ts:989-993`）；全队交战的名单改用 `ActivePartySlots`、换图重建时
  `dealtDamage` 一并清空（原版每张图新建 world-combat）。
  仍未接：**点选敌人**（原版 `selectEnemy` → `focusTarget`）——Godot 侧没有敌人点选入口，
  玩家目前只能经状态栏的跟随分支解除锁定，不能主动锁定某个敌人。

## 2026-11-09 技能双侧接线（规格票 06）

技能管道（动作表、施放管道、反应系统、战斗运行时）在更早批次已就位且逐行对齐；
本轮确认**接线**并补验收手段：

- 主角/伙伴：`PlayerCastSkill` → `RequestManualSkill`（被控伙伴走自己的配置）。
- 敌人：`EnemyController` 按 battle.json 绑定选技（释放条件、每场一次、冷却、站位门槛），
  取最后一个可用技能，起手失败按原版回家。63 只怪带技能、34 门技能 id。
- 新增 `--skillplaycheck`（配 `--map`／`--class`）：每门主动技能走真实起手路径并推到动作结束，
  异常与卡死才算失败。六职业实测各 9/9 受理、零失败，合计覆盖全部 54 门。

验证：六职业 `--skillplaycheck` 全通过；C# 域自检 324 条全绿；godot 工程 0 错误。

## 2026-11-09 差异组 3 收尾（规格票 05）

- ~~伙伴击杀经验~~：**已修**——`GrantDefeatExperience` 的战功判定原本只认主角
  （`killerId == PlayerCombatId`），原版 `world-combat.ts:1114` 的 `earnsExperience` 是
  「队伍成员本人，或它的召唤物」——伙伴击杀不发经验、一场白打。
  按那一层判据修好；**没有**复用递归的 `PartySideOf`（那是 `combat-effect-executor` 的口径，
  超出 `earnsExperience` 的 oracle；伙伴也不能召唤，多层递归验不出来）。
  注：这条修复在场景层，`tests/*.test.ts` 够不到，**只有引擎内验证**，不算对拍。
- 差异组 3 的其余代码 2026-11-03 已接（`PartyCombat`／`FrenzyAnimation`／双持与狂气选择／
  `collectMana`／整队败北管线）；本轮补五份对拍：
  `godot-party-combat`（群体修正 15 例 + 概率判定逐点）、`godot-combat-resources`
  （恢复脉冲：相位、间隔、倒地、紧急恢复 + 法力消耗 7 例）、`godot-dual-wield`
  （副手出手率 + 判定含**取骰次数** + 副手伤害）、`godot-frenzy-animation`（狂气记忆 12 步）、
  `godot-story-enemy-removal`（剧情移除选人 8 场景）。

## 2026-11-10 九组差异逐条重核

规格收尾前的复审。逐组打开代码与测试核对「上表里写的剩余差异现在还成不成立」，
不改历史记录，只追加本轮的核对结论。核对基准：master `0076623`。

**结论先说**：上表那几行（第 5、6、7、9 组与第 8 组的一部分）写于 2026-11-01，
此后 11-05 至 11-09 的多批提交已经把其中大部分做掉了，**描述已过时**。
真正还剩下的只有第 7 组的两项（见末尾）。

| 组 | 上表所述剩余 | 重核结果 |
| --- | --- | --- |
| 1 剧情提交与身份 | 演出前写正式世界、缺整批回滚 | **已消除**。`StoryCommandExecutor.ApplyBatch`（`StoryCommandExecutor.cs:149`）先拍基线、逐条应用、失败恢复并原样抛出；`StoryDirector` 两处改用（`:382`、`:611`）；`tests/godot-story-batch-rollback.test.ts` 六场景对拍。 |
| 2 战斗续存与会话 | 时钟/冷却/小数帧/召唤未完整入档、JSON 形状不同 | **已消除**。`Session` 持有 `CombatClock`/`Cooldowns`/`ResourceRecovery`/`FrenzyAnimations`（`Session.cs:149/160/167/173`）；世界快照补 `focusTargetId`/`damageCount` 且键名与原版同名（`WorldSnapshotState.cs:39/45`）；两份对拍在库。 |
| 3 队伍战斗剩余规则 | 群体/血量/装甲修正、脉冲、伙伴经验、双持、移除判定遗漏 | **已消除**。`PartyCombat`/`FrenzyAnimation`/`StoryEnemyRemovalRules` 在库，五份对拍在库；伙伴击杀经验按 `earnsExperience` 一层判据修好（该条在场景层，只有引擎内验证）。 |
| 4 移动与操控对象 | 动态占位、水减速、碰撞分离不完整；操控伙伴后位置来源仍取主角 | **已消除**。五份对拍在库（`godot-movement-solver`、`godot-party-landing`、`godot-movement-speed`、`godot-water-tile`、`godot-collision-boundary`）；操控者位置来源由 `--controlcheck` 覆盖。 |
| 5 多层角色与混合表现 | 「剩余是 `screen` 的近似」 | **已消除**。`ScreenBlend.cs` 用读屏着色器实现真 screen 混合（提交 `e42a845`），经 `BlendMaterials.cs:40` 接到全部 `screen` 层，另有一处一次性特效刻意退回叠加近似（`6065744`）。分层绘制、增益着色、受击闪白、换装合成均已接。 |
| 6 掉落、投射物与反馈 | 飞行掉落与拾取动画、宝石领取、投射物方向、受击显隐与振动未完整消费 | **已消除**。`GroundLootView` 管飞行掉落与方向片段、`ManaGems.cs` 管宝石、`BasicAttack` 管投射物方向、受击显隐与振动在 `CombatFeedback`/`SkillAction`；相关对拍 7 份在库。 |
| 7 界面与音频生命周期 | 对话分页头像、取消/错误重试、任务弹层、冷却显示、键位覆盖、动态缩放、操控头像、标题功能、音频缓存/声部 | **部分仍在**，见下方「第 7 组真正剩余」。其余各项已在库。 |
| 8 内容消费与校验 | 多数目录仅反序列化、缺跨文件校验；三份目录缺消费链 | **已消除**。跨文件引用校验在 `ContentValidation.cs:345`（音频那半）与 `:435`（地图／剧情那半），对应原版 `validateContentRelations`；其余 `ValidateXxx` 逐条对齐；泉水／换装／调试三条消费链齐备。 |
| 9 细节与边界 | 数字名称排序、空列表随机数消费、数字范围 | **已消除**。`InventoryViews.CompareNames`（`:74`，按文字段与数字段交替比较）、`CombatFeedback` 空池仍抽一次随机数（`:175`）、`ThreatLedger` 按 32 位有符号整数运算（`:35`）。 |

### 第 7 组真正剩余（本轮确认仍在）

- **动态缩放**：原版在 `scale.on('resize')` 上重排界面（`formal-ui-scene.ts:51`、
  `menu-scene.ts:50`、`animation-debug-scene.ts:72`）；Godot 侧是
  `window/stretch/mode="canvas_items"` 的整屏等比拉伸（`project.godot:22`），
  没有等价的「窗口尺寸变化 → 界面重排」路径。窗口尺寸变化时的表现与原版不同。
- **操控头像**：原版会为当前操控角色单独取一张头像；Godot 侧没有对应的
  「操控者头像」取图与绘制路径（全仓搜 `Controlled*Portrait` 无命中）。

这两项是表现层差异，不影响游戏状态与流程。要不要在收尾规格里补票处理，
由报告人决定；本文件只如实登记。

### 重核方法

逐条按「上表点名的文件／测试名」在当前树里查证：代码存在且接上线、或有对应
对拍在库，才算消除；只查到文件存在但没接线的不算。第 7 组的两项是按原版
`src/` 里的行为逐条比对后确认缺口的，不是照抄旧描述。

## 2026-11-10 收尾结论

九组差异的重核结论是：**按「状态与流程等价」的口径可以收尾，剩四项已知差异全部有意保留。**
（第四项是 2026-11-12 按用户要求新增的加点交互差异，其余三项仍是原结论。）

原先这份结论单独写在 `godot/EQUIVALENCE_VERDICT_2026-11-10.md` 里，该文档已在提交 `2a582c7`
按报告人确认删除。结论本身不能跟着丢，所以搬到这里；需要原文时用
`git show 2a582c7^:godot/EQUIVALENCE_VERDICT_2026-11-10.md` 取回。

### 判定口径

这里的「等价」指**状态与流程等价**，不指像素级一致：

- **算在范围内**：游戏状态（会话、存档、背包、任务、战斗数值、剧情世界）、
  流程（能进图、能打、能存读档、剧情能推进）、规则（随机数消费次序、判定口径）。
- **不算在范围内**：帧级渲染差异、窗口尺寸变化时的排版、界面细节精度、
  跨引擎/原包存档互读（ADR-0001 明确划出）。
- 判定手段：早年用一组对照测试（同一份内容分别喂给参照原型与 C# 实现，逐字段比结果），
  现在靠 `godot/tests` 的回归用例与 `inotia4/` 的逆向记录。

### 四项已知差异（全部有意保留，不影响状态与流程）

**1. 窗口尺寸变化时界面按比例缩放，不重新排版。**
原版在 `scale.on('resize')` 上重排（`formal-ui-scene.ts:51`、`menu-scene.ts:50`、
`animation-debug-scene.ts:72`）；Godot 侧用 `window/stretch/mode="canvas_items"`
整屏等比拉伸（`project.godot:22`），没有「窗口变了 → 界面重排」的路径。
桌面拉窗口时布局按比例缩放，不改任何状态与流程。报告人 2026-11-10 确认不做。

**2. 操控伙伴时不显示该角色头像。**
原版为当前操控角色单独取一张头像；Godot 侧没有对应的取图与绘制路径
（全仓搜 `Controlled*Portrait` 无命中）。切换操控角色时界面少一张头像。同上，不做。

**3. 连打特效缺 9 条人物 posedata（4076–4084）。**
`public/content/wardrobe.json` 的 pose 编号从 4075 直接跳到 4085，缺一整块连续 9 条。
查清的事（详见 `inotia4/docs/COMBO_FX_REVERSE.md` 第十一节）：
① 这 9 条在 `i_player.dat` 里都存在，段号就是 pose 号，帧数 11/11/11/11/11/11/18/18/18；
② 槽宽是 8 字节不是 11，槽＝时间帧（不是部件层），结构层已通；
③ 唯一缺的是 `SNAFRAME` 帧组表（帧号 → 该帧的部件表），仓库里没有解析它的工具；
④ 这 9 条的帧号（3583–3709）与已有数据几乎不重叠，抄不出来。
影响：连打三模板里第 2、3 组的人形动画不完整；不崩、不报错。
按已知差异记账，**这是唯一还剩的实质缺口**；要补的接手入口在第十一节，
工作量是解一张帧组表 + 用 153 条已知条目做回归。

同轮清理：`dotnet build` 的 45 条警告清零（逐条换成真实的空引用闸门，没有用 `!` 压制），
提交 `9233dd5`；连打特效缺口的复核过程写进了 `inotia4/docs/COMBO_FX_REVERSE.md` 第十一节。

### 2026-11-12 追加的第四项

**4. 能力点分配不再弹二次确认。**
原版在加点视图点那枚勾钮后，先弹「确定按当前分配增加能力？」（原型 `requestAllocationExit`），
点「确定」才写回角色；Godot 侧现在勾钮点了就直接写回并回到属性总览，切队员栏也按同一条路先写回。
按用户要求改动（体感上只是少一次点击）。**账目口径没变**：点数怎么记、被角色拒绝时怎么还原，
仍是 `domain/Character/AttributeAllocation.cs` 的 `Commit`／`Cancel` 原逻辑，
`godot/tests` 里那组加点用例照旧覆盖。差异只在「要不要再问一次」这一步交互上。
