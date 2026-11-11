# Godot 重写自检报告（历史底账）

> **这份文件的定位**：本项目是对原版《艾诺迪亚4》的逆向重写（原包与逆向记录在 `inotia4/`）。本文是重写过程中的一次全面自检，左列是当年那份参照原型里的文件（已归档在标签 `ts-oracle-final`，不是本项目源码），右列是本项目的对应实现与核对结论。**它是查证附录，不是项目介绍**；现行结论见 [REWRITE_REVIEW.md](REWRITE_REVIEW.md) 的「2026-11-10 九组差异逐条重核」与文末收尾结论。

生成时间：2026-11-04　基准提交：`796dbf5`（自检开始时的 HEAD）
对照基准：`public/content/`、当年的参照原型与 `tests/`（后两者已归档在标签 `ts-oracle-final`，需要时取回）。旧文档只作线索，结论以代码为准。

## 一、结论

- `src/` 下 **269 个 TypeScript 文件**已逐一建立对应关系：**182 个等价**（含 22 个「等价*」，带已注明的语义差异）、**47 个部分实现**、**7 个未实现**、**22 个由引擎替代**、**10 个不在重写范围**，另有 1 个并入相邻条目，合计 269。（2026-11-08 复核：清单与 `src/` 逐一对得上，无遗漏、无幽灵行。）
- 规则层（domain）的战斗、背包、技能、队伍、任务、宝箱、掉落等主路径与公式基本逐项对应；第三节编号记录已到 **#93**（92 项在案，#77 的读屏着色器随 a8debf9 整体撤回、编号留空），另有一处按用户要求偏离原版的界面调整（#65 地名条底衬）。
- **不能认定与原版完全等价，已知差异三类。** ① 会话语义已补齐：世界载荷（#53）、奖励回执（#66）、节点级检查点（#67）、剧情运行表（#68）都随档，`factSequences` 本就在任务簿快照里；只剩 `trackedQuest` 没迁——它在原版里没有任何写入方（只有 GM 与调试跳转读），属死字段。② 内容校验器已整体补齐：关系校验与 `shape()` 形状校验（世界、地图、八份目录、战斗、换装、剧情）全部就位，唯 debugStory 调试现场表不校验（调试工具链不在重写范围）。GM／调试工具链**不在重写范围**（用户决定不做，2026-11-06）。③ 连打三模板的**内容**未还原：挥击轮换与刀光落点已按原版接上（#91／#93），但模板→片段顺序是假设、人物动作仍是每组武器一套、怪物三模板规则轮换没接（见第四节 16）。
- 编译与自动化验证：Godot 主工程 **0 错误**；领域层 **324 项通过 / 0 失败**（这是 2026-11-04 基准 `796dbf5` 当时的数字，当前为 334 项）；实机自检探针（`--attackcyclecheck`／`--attackanimcheck`／`--frenzycheck`／`--attackrepeatcheck`／`--wardrobecheck`／`--layercheck` 等）**全部通过**。
- 表现层关键行为已经实机验收：遭遇战（#81～#84）、远程弹道（#86）、连打模板与刀光（#88～#93）、镜像锚点（#92）都是 Godot 探针＋截图对拍后修的；仍未逐项对拍全部界面表现。

## 二、逐文件对应

状态口径：

- **等价**：导出符号、公式、阈值、顺序与调用路径逐项对照后未发现行为差异。
- **部分**：主路径已迁，备注里列出仍然缺的规则或表现。
- **缺失**：没有对应实现，或只有零散内联代码。
- **不在范围**：用户明确决定不做的功能（见对应行备注）。
- **引擎替代**：Phaser／浏览器专有机制由 Godot／.NET 承担，属于必要的平台替换，不算玩法规则改动。

### 根目录（2 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `app.ts` | scripts/Application/Main.cs、WorldScene.cs | 部分 | 启动装配拆进主场景；后台/租约差异见 application/app.ts |
| `main.ts` | scripts/Application/Main.cs | 部分 | 三屏切换与启动装配在；后台挂起与 flushForBackground 已补（切后台／关窗时同步写一次自动存档、音频挂起）；差异是原版 `prepareMenu` 的分段进度回调没有对应（菜单图随用随租） |

### application（启动、存档、内容加载、音频、设置）（26 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `asset-version.ts` | 无 | 引擎替代 | Godot 直接读磁盘，无 URL 版本参数 |
| `assets.ts` | Application/TextureCache.cs、TextureLease | 等价 | 引用计数与最后租户释放一致 |
| `auto-save.ts` | domain/AutoSave.cs | 等价 | 计时器改由每帧驱动，请求/重试/落盘语义一致 |
| `browser-compat.ts` | 无 | 引擎替代 | .NET/Godot 无 AbortSignal/structuredClone 补丁需求 |
| `content-hash.ts` | 无 | 引擎替代 | 仅构建期使用，运行时不参与 |
| `content-loader.ts` | Application/ContentLoader.cs | 部分 | 同步整文件读取；无取消、无拆分文件、无 storyDebug |
| `content-relations.ts` | Content/ContentValidation.cs（`ValidateAudio`／`ValidateMaps`／`ValidateStoryPlaces`）、Story/StoryValidation.cs、Story/StoryPerformanceValidation.cs | 等价 | 音频覆盖、地图／剧情引用、演出、剧情引用，以及任务与事件地点（`quest.places`／`event.place` 的 190 个备选点、505 个任务的三阶段地点）全部搬完（见第三节 #46～#49）；调试现场目录（`debugStory`）与 `enemyPlacements` 在内容里一条也没有，未建模 |
| `content-trust.ts` | Application/ContentLoader.cs（运行时不校验） | 等价* | 原版靠构建期注入的常量跳过运行时校验；Godot 运行时本来就不跑内容语义校验（校验只在 `--validatecontent` 工具链），等于恒走 trusted。差异：没有 `?validate` 覆盖开关（GM 与调试工具链不在范围） |
| `content-validation.ts` | Content/ContentValidation.cs（8 条关系校验）、Content/ContentShape.cs 与 Content/WorldShape.cs（`world.json` 与 416 张地图的形状校验）、Application/ContentLoader.cs（`ValidateAll`） | 部分 | 关系校验已补八条（技能/商店/数值/换装/剧情物品/伙伴/菜单职业/剧情立绘）；形状校验已全部补齐：世界、地图、物品、商店、伙伴、职业表、数值表、四份界面皮肤、战斗、换装与剧情（字段白名单、必填、类型、枚举、尺幅、布局边界、增益帧计时一致性、条件与图引用，见第三节 #54～#58）。入口 `--validatecontent`（原版是构建期 `npm run validate:content`，不在加载路径上自动跑） |
| `control-settings.ts` | domain/Ui/ControlSettings.cs | 等价 | 读写键与默认值一致 |
| `control-state.ts` | 无 | 引擎替代 | 场景整树替换，无独立控制态容器 |
| `display-settings.ts` | domain/Ui/DisplaySettings.cs | 等价 | 本轮接上暴击装饰开关，存储与默认值一致 |
| `entry-loading.ts` | scripts/Ui/LoadingOverlay.cs、WorldScene.cs（`SetUpWorld`／`LoadStageAsync`） | 部分 | 分段加载已接上：从 0.5 起、逐段换说明并让出一帧、0.9「正在布置地图…」、1.0 收尾（原版初次进世界也是 0.5 起）；差别在分段内容——原版的 0.88／0.91 是异步素材加载与立绘预载，这里没有对应物，重活在内容解析（365ms）与场景构建（约 580ms），所以分段点按实测耗时切；原版 `continueProgress`（接着已有进度走、不归零）用不上：这里只有开局一段 |
| `entry-plan.ts` | 无 | 缺失 | 进图预取与常驻战斗资源计划未迁。实测收益有限：换图舞台建成 16ms、单个演出项 1～6ms（贴图已在缓存里）；要做的话得先有「本图剧情脚本闭包」的收集器，再把立绘／音效／舞台图素材摊进加载页的 0.88／0.91 两段 |
| `fullscreen.ts` | DisplayServer | 引擎替代 | 全屏切换走引擎；无「不支持环境隐藏/禁用」判定 |
| `game-audio.ts` | Application/GameAudio.cs、domain/Audio/* | 等价 | 选曲／开关／预加载／标题菜单曲（`enterMenu`→`menuMusic`）都在；原版 `.ui()` 实际播到的九种（select／heal／loot／chestOpen／itemMove／enchant／craft／questStart／questComplete）逐一对上；旧条目「整理／附魔无音效」是误判 |
| `game-diagnostics.ts` | 无 | 缺失 | storyDiagnostics 记录点未迁 |
| `game-timing.ts` | 无 | 引擎替代 | 帧率与 vsync 交给引擎配置 |
| `menu-images.ts` | scripts/Ui/TitleScene.cs、PanelGfx.cs | 部分 | 消息图与标题图直接取；原版按 core／extra 分组的预载策略未迁（Godot 走按需租图），只影响菜单首次打开的等待 |
| `ports.ts` | 无 | 引擎替代 | 类型壳由场景/面板上下文对象承担 |
| `saved-game-loader.ts` | 无 | 缺失 | 原版 prepare/install 两段式与中断未迁，改为原地恢复 |
| `saved-game.ts` | domain/SavedGameUpgrades.cs、SaveGame.cs | 部分 | 升级链在（33→42 全覆盖）；`PrepareSavedGame` 逐条对上 `prepareSavedGame`——职业在当前内容里存在（否则拒绝）、地图／落点／朝向、`generatedEntities` 查重查存在、场景快照结构＋主角位置一致性、战斗快照预校验（#33）；33→34、35→36 跳过是**有据的**（对应结构 Godot 侧本来就没有）。**角色卡重建核实为已覆盖**：读档按存档的职业重建角色卡（`ResolveClassId` → `SetUpCharacter` 用当前 `character-stats`），再把等级／加点／血魔／经验／技能点灌回去（`BattleCharacter.RestoreState`），等价于原版 `newStorySession(content…)` + `restoreSaveGame` |
| `scene-keys.ts` | 无 | 引擎替代 | 直接实例化 TitleScene/WorldScene |
| `story-performance-validation.ts` | Story/StoryPerformanceValidation.cs | 等价 | 把 693 段剧本按出口走一遍（含 branch／choice／waitEncounter／call、parallel 各分支独立校验后合并落位）：登场顺序、待机与动作片段、特效、音效／音乐、对白人物与立绘、幕布与镜头数值、人物来源唯一性，并用 CollisionGrid＋NavigationWorld 做落位与走位检查；分支状态按指纹去重，上限 10 万次（见第三节 #48） |
| `story-reference-validation.ts` | Story/StoryValidation.cs（`ReferenceMaps`／`ValidateReferences`） | 等价 | 剧情引用的每一处都查（场景见第三节 #48）：起点、摆放、任务发布／交付与身份、任务目标、事件实体与区域、舞台演员与敌人、世界实体跨图绑定、遭遇敌人与坐标、world 命令的操作对象／出口／外观／旅行落点；`ReferenceMaps` 同时是运行时「只预载剧情要用的图」的那份清单 |
| `ui-events.ts` | Ui/PanelGfx.cs（`Select`） | 等价 | 按钮统一走 `PanelGfx.Select`，等价原版全局 select 总线 |

### debug（调试与无头走查）（5 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `catalog-validation.ts` | 无 | 不在范围 | `content/debug/start.json`（故事现场表）的加载与校验，随 GM／调试工具链一并不做（2026-11-06） |
| `gm-actions.ts` | 无 | 不在范围 | GM 动作层：用户决定不做（2026-11-06） |
| `gm-mode.ts` | 无 | 不在范围 | GM 模式：用户决定不做（2026-11-06） |
| `headless-story.ts` | tests/Program.cs、MainlineAudit.cs | 部分 | 主线走查在；选择/战斗策略回放器缺失 |
| `story-jump.ts` | 无 | 不在范围 | 剧情跳转调试入口，随 GM／调试工具链一并不做（2026-11-06） |

### generated（图集索引）（4 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `effect-atlas.ts` | scripts/Rendering/EffectSprite.cs | 引擎替代 | 直接读 layer.file 原图，不再读图集 |
| `icon-atlas.ts` | 无 | 等价 | 原表是恒等映射，Godot 按原路径取图 |
| `prop-atlas.ts` | Application/ContentLoader.cs、Application/TextureCache.cs | 引擎替代 | 读 world.json 的 prop 文件取原图，不打包图集 |
| `ui-atlas.ts` | Application/TextureCache.cs | 引擎替代 | 按原路径取 PNG |

### domain（规则层）（141 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `action-damage.ts` | Combat/DamageFormula.cs | 等价 | 权重、截断、治疗不吃固定加值逐项一致 |
| `action-dispatch.ts` | Combat/ActionDispatch.cs | 等价 | 破隐判定先于 work、sound 收尾一致 |
| `action-healing.ts` | Combat/ActionHealing.cs | 等价 | rate>0 才乘、向零截断一致 |
| `action-state.ts` | Combat/ActionState.cs | 等价 | 必中与 1..999 严格小于一致 |
| `actor-authority.ts` | Story/StoryWorld.cs（`PlacementAuthority`） | 等价 | 早已迁完：四种来源、按 id 前缀解码（`quest-npc-located-`／`quest-npc-`／`story-`／`quest-target:`）逐条一致；本条此前漏更新 |
| `actor-census.ts` | Story/ActorCensus.cs | 等价 | 实例键（world→member→enemy→story）与可见查重已迁（#60），接线在快照解析与舞台恢复两个边界 |
| `actor-ref.ts` | Story/ActorRef.cs | 等价 | 四种带作用域引用与来源适配已迁（#60）；Godot 舞台尚按名字索引，提交层切换时启用 |
| `attack-proc.ts` | Combat/AttackProc.cs | 等价 | 六段次序、火附重试一致 |
| `attack-splash.ts` | Combat/AttackSplash.cs | 等价 | 候选前 100、16 名额、评分取首个最大一致 |
| `attribute-allocation.ts` | Character/AttributeAllocation.cs | 等价 | 增减/撤销/回滚一致 |
| `bag.ts` | Character/Bag.cs、BagRules.cs、BagState.cs | 等价* | 整理已是稳定排序（#59）；存档袋位形状不同，恢复时按物品归属重排 |
| `basic-attack.ts` | Combat/BasicAttack.cs | 等价 | 距离/评分/投射物步进逐式一致 |
| `basic-attack-repeat.ts` | Combat/BasicAttackRepeat.cs | 等价 | engage／release 门控与「站定才接、目标没了自解除」一致；场景在攻击键按下沿开门、站定帧接下一击 |
| `battle.ts` | Content/BattleContent.cs、Combat/SkillAction.cs | 等价 | 动作/事件/单位/增益字段齐全 |
| `battle-semantics.ts` | Combat/BattleSemantics.cs | 等价 | 三张键表逐项一致 |
| `buff-effects.ts` | Combat/SkillActionRules.cs | 等价 | loop/application/periodic/reactions 递归一致 |
| `buff-reactions.ts` | Combat/BuffReactions.cs | 等价 | 分支与目标展开一致 |
| `campaign.ts` | Story/CampaignContent.cs、Content/CampaignShape.cs | 等价* | 形状（条件/命令/演出/出口/地点递归树）、parseCampaign 结构断言（分组、目标、条件引用、任务前置闭包）与 validateStoryGraph 图校验（节点唯一、入口、出口可达、选项与分支一致、终止性闭包）已齐；*差异：内嵌 debugStory 不校验（调试工具链不在重写范围） |
| `chaos-equipment.ts` | Character/ChaosEquipment.cs | 等价 | 端点两次掷骰取平均一致 |
| `character-stats.ts` | Character/BattleCharacter.cs、CharacterPanel.cs | 等价* | 人物页战斗数值栏已接 WithPassives（#59），只改显示派生字段；战斗仍从基础值重算 |
| `chests.ts` | World/Chests.cs | 等价 | 16×16 脚底、24/25 像素、出现率公式一致 |
| `combat.ts` | Combat/CombatController.cs、CueTargets.cs | 等价* | 控制器、接触判定、捕获目标逐段一致；本轮补等待动作拦截。**有意差异（#91）**：连击槽 `SwingVariant`——原包 `CHAR_SetAction`（0x9cd88）让连续普攻在三条挥击模板间轮换，参考实现没有这条，Godot 按原版补上 |
| `combat-action-dispatcher.ts` | Combat/CombatActionDispatcher.cs | 等价* | 本轮补抵达只结算一次。**有意差异（#91／#93）**：普攻挥击按连击槽取模板、落在目标那一格——原版刀光与朝向无关、按平 A 次数轮换、画在攻击方向的那格；参考实现按朝向取片段、挂在施法者脚下，Godot 按原版改 |
| `combat-actor-lookup.ts` | 无 | 引擎替代 | Enumerable.FirstOrDefault 代替 WeakMap 索引 |
| `combat-clock.ts` | Combat/CombatClock.cs | 等价 | 60ms、余数、停止吞余数一致 |
| `combat-conditions.ts` | Combat/CombatConditions.cs | 等价 | 双计时、叠层、斜坡、128 节点上限一致 |
| `combat-cooldowns.ts` | Combat/CombatCooldowns.cs | 等价 | 截断帧数、0 帧删记录一致 |
| `combat-damage-source.ts` | Combat/DamageFormula.cs、CombatPeriodic.cs | 等价 | 三条伤害公式一致 |
| `combat-effect-executor.ts` | Combat/CombatEffectExecutor.cs | 等价 | 12 分支与随机次序一致 |
| `combat-feedback.ts` | Combat/CombatFeedback.cs | 等价 | 数字/冲击/震屏判据与先抽随机一致 |
| `combat-follow-ups.ts` | Combat/CombatFollowUps.cs | 等价 | 本轮改为取第一条同类反应 |
| `combat-hit-resolution.ts` | Combat/CombatHitResolution.cs | 等价 | 深度与同帧收尾一致 |
| `combat-operation.ts` | Combat/CombatOperation.cs | 等价 | 核实为等价：schema 限定因子是整数，整数×整数不产生小数，截断不生效（#59） |
| `combat-outcomes.ts` | Rendering/CombatOutcomeView.cs | 等价 | 五项效果在；待结算死亡队列有对应（`_pendingDefeats` 与 `SettlePendingDefeat`，演出／战败分支都按它顺延） |
| `combat-periodic.ts` | Combat/CombatPeriodic.cs | 等价 | 血咒先疗后伤、心智加值一致 |
| `combat-reaction-pipeline.ts` | Combat/CombatReactionPipeline.cs | 等价 | 逐条同序，含剑魂/残影骰序 |
| `combat-resources.ts` | Combat/CombatResources.cs | 等价 | 31 帧脉冲、相位保留一致 |
| `combat-runtime.ts` | Combat/CombatRuntime.cs | 等价 | 本轮补普攻等待帧数分支并跳过帧派发 |
| `combat-snapshot.ts` | Combat/CombatSnapshotValidation.cs、WorldSnapshotState.cs | 部分 | 结构、重复 id、召唤链、读档静止化（#33）与行为状态域校验（#69）都已迁：敌方 AI 的状态名／路径／五个计时数值、友方召唤的主人／分工／状态名逐条校；仍缺 `conditions`／`threat` 容器的独立结构校验（现由两者自己的 `RestoreState` 兜底） |
| `combat-state.ts` | Combat/CombatStateRules.cs | 等价 | 五项能力一致 |
| `combat-tempo.ts` | Combat/CombatTempo.cs | 等价 | 截断与命中帧下限一致 |
| `combat-threat.ts` | Combat/ThreatLedger.cs | 等价 | imul/截断、256 淘汰、110%/80% 一致 |
| `combat-threat-system.ts` | Combat/CombatThreatSystem.cs | 等价 | 存在权重、召唤 120% 抬升一致 |
| `combat-unit-execution.ts` | Combat/CombatUnitExecution.cs | 等价 | 区域改写目标、16 上限、复用上次一致 |
| `companion-progression.ts` | Party/CompanionProgression.cs | 等价 | 随机消费顺序一致 |
| `content.ts` | Content/ActorDefinition.cs、MapDefinition.cs | 等价* | 416 张图 2735 个实体实际用到 9 个字段（id／actor／x／y／flip／characterId／appear／downgrade／spring），`MapEntity` 全收；`name`／`condition` 在内容里一次都没出现过（全量扫过），属原版类型里留着没用到的字段 |
| `control-skin.ts` | Content/ControlSkinCatalog.cs、Ui/ActionControls.cs | 等价 | 19 个控件键与素材路径一致 |
| `crafting.ts` | Crafting.cs | 等价* | 提交已包进会话事务（#59），中途失败整体回滚；原版 transaction 只延迟通知、不回滚，这里取更强的语义 |
| `description-text.ts` | Content/DescriptionText.cs | 等价 | 纯文本拼回一致 |
| `disturbance.ts` | Combat/Disturbance.cs | 等价 | +2≤64、己方召唤优先一致 |
| `drops.ts` | Drops.cs | 等价 | 掉落档位、保底、货币换算一致 |
| `dual-wield.ts` | Combat/EquipmentAttributes.cs | 等价 | 140/100/90/皮甲 50、先掷后读一致 |
| `economy.ts` | Economy.cs | 等价 | 金币换算两处调用一致 |
| `enemy-ai.ts` | Combat/EnemyAi.cs | 等价 | 决策、释放条件、闲逛抽样、预算一致 |
| `enemy-engagement.ts` | Combat/EnemyEngagement.cs | 等价 | ceil((w+h)/8)+2 一致 |
| `enemy-roster.ts` | Combat/EnemyRoster.cs | 等价* | 召唤物不入名册（没有生成点），派生属性由节点持有、随世界快照往返；原版名册里那份只做存档往返、没有消费方（见第四节 #10） |
| `enemy-stats.ts` | Combat/EnemyStats.cs | 等价 | 精英/队伍/命中/经验一致 |
| `equipment-attack-procs.ts` | Combat/EquipmentAttributes.cs | 等价 | 六项映射聚合一致 |
| `equipment-grade.ts` | Character/EquipmentGrade.cs | 等价 | 权重缩放/保底/幸运一致 |
| `equipment-recovery.ts` | Combat/EquipmentAttributes.cs | 等价 | 三项、吸血与省魔钳零一致 |
| `equipment-state-immunity.ts` | Combat/EquipmentAttributes.cs | 等价 | 只免疫睡眠/眩晕一致 |
| `equipment-threat.ts` | Combat/EquipmentAttributes.cs | 等价 | 有符号累加一致 |
| `frenzy-animation.ts` | Combat/FrenzyAnimation.cs | 等价 | 状态与快照形状一致 |
| `friendly-summon-ai.ts` | Combat/FriendlySummonAi.cs | 等价 | 优先级、落地环、召回计时一致 |
| `ground-loot.ts` | GroundLoot.cs | 等价 | 64 上限、按创建时间淘汰、12px 拾取一致 |
| `heal-target.ts` | Combat/HealTarget.cs | 等价 | 13/10 放大、+2 范围、最低分优先一致 |
| `inventory.ts` | Character/InventoryViews.cs | 等价 | 名称比较补上数字感知（#59）：文字段按 zh-CN 大小写不敏感比，数字段按数值比 |
| `item-application.ts` | ItemApplication.cs | 等价 | 九类提示文本一致 |
| `items.ts` | Content/ItemCatalog.cs、ItemUseRules.cs | 等价 | 空 classes 按原版口径是「谁都不能穿」（#59） |
| `loot-pity.ts` | LootPity.cs | 等价* | 读档校验补上版本与计数复核（#59）；旧 Godot 存档缺 version 字段按 1 接受，原版严格要求 1 |
| `mana-drain.ts` | Combat/ManaDrain.cs | 等价 | 扣减与获得分离一致 |
| `mana-gems.ts` | Combat/ManaGems.cs | 等价 | 阈值、方向轮转、抖动随机次序一致 |
| `map-placement.ts` | WorldScene 内联 | 部分 | replacesMapEntity 语义内联，无独立可测层 |
| `menu-panels.ts` | Content/MenuPanelsCatalog.cs | 等价 | 面板素材与文案字段一致 |
| `minimap.ts` | 无 | 不在范围 | 剧情小地图：用户决定不做（2026-11-06） |
| `molten-armor.ts` | Combat/MoltenArmor.cs | 等价 | 反射截断、零阈值仍掷一致 |
| `navigation.ts` | World/CollisionGrid.cs、World/MovementSolver.cs、Vec2.cs | 等价 | 碰撞网格与出口重臂距离一致；移动判定按原版「小步窄足底／大步整盒」分派 |
| `navigation-world.ts` | World/NavigationWorld.cs、MovementSolver.cs、CollisionGrid.cs | 等价* | canPlace／canPlaceAll／canSettleAll／evictionsFor／nearest*／path 全部对上；`constrain`（按 ≤3 像素切小步、先横后纵）在 `MovementSolver.Step`，`isWater` 在 `CollisionGrid.IsWater`；*差异：`captureStandability` 的分帧快照没迁，它只有 GM 诊断在用（不在范围） |
| `party.ts` | Party/PartyRoster.cs | 等价 | 伙伴升级遇经验表缺项按原版停升（#59）；招募品质缺省核实为同口径 |
| `party-ai.ts` | Combat/PartyAi.cs | 部分 | regroup 端口在 C# 为必选，原版可选守卫无法逐行对应 |
| `party-buff-targets.ts` | Combat/PartyBuffTargets.cs | 等价 | 本轮补 8 像素向下取整 |
| `party-combat.ts` | Party/PartyCombat.cs | 等价 | 本轮恢复负值参与修正 |
| `party-placement.ts` | Party/PartyPlacement.cs | 等价 | 落点与可达判定一致 |
| `party-revival.ts` | Party/PartyRevival.cs | 等价 | 报价与三条拒绝一致 |
| `party-slots.ts` | Combat/PartyBuffTargets.cs | 等价 | 三槽常量一致 |
| `passive-skills.ts` | Combat/PassiveSkills.cs | 等价 | 条件与末档钳位一致 |
| `path-budget.ts` | Combat/PathBudget.cs | 等价 | 预算计量一致 |
| `pathfinding.ts` | World/Pathfinding.cs | 等价 | A*、邻居序、预算一致 |
| `physical-hit.ts` | Combat/Fighter.cs、HitResolver.cs | 等价 | 闪避/盾挡/格挡/暴击逐式一致 |
| `playback-checkpoint.ts` | 无（语义已内建） | 等价* | 原版把运行快照存档前剥掉缓存外观（版本 3）；Godot 场景快照从不写 appearance（#53 已注明），检查点天然就是剥离后的形态，无需转换 |
| `quest-book.ts` | Story/QuestBook.cs | 等价 | 结算/周期/交付公式一致 |
| `quest-enemies.ts` | Story/QuestEnemyWatch.cs | 等价 | 击杀监看一致 |
| `quest-item-spawns.ts` | World/QuestItemGenerators.cs | 等价 | 150 帧节拍与重生公式一致 |
| `quest-journal.ts` | Story/QuestJournal.cs、QuestJournalView.cs | 等价 | 事件完成表随存档往返（`SessionState.StoryEvents`，格式 39），读档后一次性事件不重演 |
| `quest-text.ts` | Story/QuestTextLayout.cs | 等价 | 断行与标点规则一致 |
| `rear-teleport.ts` | Combat/RearTeleport.cs | 等价 | 方向序、列搜索、break 语义一致 |
| `recovery-items.ts` | RecoveryItems.cs | 等价 | 单次掷骰、冷却换算、弱点顺序一致 |
| `rect-distance.ts` | Combat/RectDistance.cs | 等价 | 两轴 floor/8 相加一致 |
| `save-game.ts` | SaveGame.cs、SavedGameUpgrades.cs | 部分 | world 载荷已按原版形状补齐（location／world／party／enemies／generatedEntities／scene／audio）；receipts 已有升级步骤（#66）；`restoreSaveGame` 与角色卡重建见上一行（同一件事，已核实等价），差别只是「会话由场景层装配」这层结构 |
| `scene-delta.ts` | Story/ScenePlan.cs（`SceneDiffs`） | 等价 | appear/update/remove 差量已迁（#60）；Godot 舞台目前直接铺快照，提交层切换时改走差量 |
| `scene-plan.ts` | Story/ScenePlan.cs（`ScenePlans`） | 等价 | 只读演出计划（别名绑定、可见分组、边界断言）已迁（#60）；同上待提交层启用 |
| `scene-snapshot.ts` | domain/SceneSnapshot.cs | 部分 | 结构与校验等价（id 唯一、坐标有限、朝向、alpha／动画进度 0..1、clip 以朝向结尾、authority 白名单）；存档只写位置／朝向／显隐／透明度与翻转，不写 `appearance`（读档按角色 id 重建）与 `visit`（名册在 world.enemies、掷骰结果在 generatedEntities） |
| `scene-visit.ts` | WorldScene 内联 | 部分 | 访问期计数在，无独立访问模型 |
| `session.ts` | Session.cs、SessionState.cs | 等价* | 快照字段逐项对上：背包／角色卡／技能／队伍／商店／地面掉落／保底／宝箱／泉水／恢复／战斗时钟／冷却／狂气记忆／剧情世界／事件进度／游标／敌人／回执／运行表；*差异：`trackedQuest` 不迁（原版无写入方，只有 GM 读取） |
| `session-checkpoint.ts` | SessionCheckpoint.cs | 等价 | 与原版逐行同一个类：`Capture` 存 `session.CaptureState()` 的深拷贝 + 落点 + 场景世界状态，`Peek` 返回深拷贝，`Restore` 灌回并交回落点与场景状态；会话字段不缺（运行表、回执都在 `SessionState` 里） |
| `shortcut-bar.ts` | Character/ShortcutBar.cs | 等价 | 去重与默认排布一致 |
| `shop.ts` | Content/ShopCatalog.cs、Shop.cs | 等价 | 十八家店、分类、价格与买卖规则一致 |
| `skill-action.ts` | Combat/SkillActionRules.cs | 等价 | 重播展开、取帧、优先排序一致 |
| `skill-action-compiler.ts` | Combat/SkillActionRules.cs | 等价 | 派生字段就地编译且幂等 |
| `skill-configuration.ts` | Character/SkillProgression.cs | 等价 | 本轮补缺键拒绝 |
| `skill-display.ts` | Character/SkillDisplay.cs | 等价 | 模板/小数位/零值校验一致 |
| `skill-geometry.ts` | Combat/SkillGeometry.cs | 等价 | 步进与召唤环搜索一致 |
| `skill-reactions.ts` | Combat/SkillReactions.cs | 等价 | 21 种反应与骰序一致 |
| `skill-unit-sequence.ts` | Combat/SkillUnitSequence.cs | 等价 | 16 上限、失败记忆一致 |
| `springs.ts` | World/Springs.cs、Content/SpringCatalog.cs | 等价 | 两次掷骰与效果一致 |
| `stable-seed.ts` | Combat/StableSeed.cs | 等价 | ×31 回绕一致 |
| `state-application.ts` | Combat/StateApplication.cs | 等价 | 门槛/免疫/抵抗/三档折算一致 |
| `status-color.ts` | Combat/StatusColor.cs | 等价 | 增益色与闪白规则一致 |
| `status-hud.ts` | Content/StatusHudSkin.cs、Ui/StatusHud.cs | 等价* | 960×640 是项目逻辑分辨率、与原版同值（见第四节 #12）；头顶血蓝条（#37）与左下角状态图标（#62）都已画；差异只剩图标无渐隐（原版也没有） |
| `story-class.ts` | Content/StoryClassCatalog.cs、StoryClassAppearance.cs | 等价 | 职业开局与外观锚点一致 |
| `story-commit.ts` | Story/StoryCommit.cs | 等价 | 投影改写、撤旧身份、撤同图地图副本、隐式落位、travel 与完成旗标逐条对上；`moved` 口径与 `currentLocation` 比较一致，收尾命令失败走 `CaptureState`／`RestoreState` 整批撤回 |
| `story-condition.ts` | Story/StoryCondition.cs | 等价 | 本轮修正 always/world 缺省值 |
| `story-debug.ts` | 无 | 不在范围 | 剧情跳转／节拍调试：随 GM 工具链一并不做（2026-11-06） |
| `story-director.ts` | Story/StoryDirector.cs | 部分 | 运行表、defer 队列、阶段回滚、跳过与节点级检查点（`NodeCommitted`，见 #29／#30／#38／#67）已迁；仍是单游标同步解释器：缺节点内逐项回滚与进图预取（prepare） |
| `story-entry.ts` | 无 | 不在范围 | chained／local／direct 入口只服务进图预取（`entry-plan.ts`，已决定不做），没有别的消费方 |
| `story-graph.ts` | Story/CampaignContent.cs、Content/CampaignShape.cs（`CheckStoryGraph`） | 等价* | 图校验已随剧情形状补齐（见第三节 #58）；*差异同上 |
| `story-interface.ts` | Content/StoryInterfaceAssets.cs | 等价 | 接口素材字段一致 |
| `story-performance.ts` | StoryStage.cs、MapEffectTone.cs | 等价* | 动作分派齐；镜头已按原版 `cameraDuration` 匀速滚（cut 直落、跳过时不滚、滚动期间剧本等它走完，见 #61）；*差异：`validateStoryStageSnapshot` 没有校验对象——它校的是运行表里那份 `commit.stage` 快照，Godot 不存舞台快照（收尾时 `CommitSnapshot()` 现算），脏数据无处可进 |
| `story-runtime.ts` | Story/StoryDirector.cs、StoryRunTable.cs | 部分 | runs 表（含随档，见 #68）、occurrence 序号、事件完成表、阶段回滚、defer 与节点级检查点（#67）都已迁；回滚粒度仍到命令批次为止（原版按节点整份取基线） |
| `story-scene.ts` | StoryStage.cs、domain/Story/ScenePlan.cs | 等价* | world-object 的 place／remove-character、别名绑定与唯一性（#75）、可见实例去重（`ScenePlans.Assert`／`ActorCensus`）都在；*差异：`hideUnboundStageActors` 不需要——舞台按 cast 现建演员、不共享世界快照，可见集合天然等于绑定集合 |
| `story-script.ts` | 无（等价逻辑内联在校验器里） | 部分 | `storyActions`／`storyReachableMaps` 的用途由 Godot 的剧情引用与演出校验内联承担（#47／#48）；`compileScript` 原版也没有消费点 |
| `story-skills.ts` | Character/SkillProgression.cs | 等价 | 已学技能与快捷栏一致 |
| `story-trigger-occupancy.ts` | WorldScene 内联（`_triggerOccupancy`） | 部分 | region／near 占用与「走开释放」已补；`near` 已改回原版口径（脚底曼哈顿 24 像素，大件机关用矩形间隙兜底，`--nearcheck`） |
| `story-world.ts` | Story/StoryWorld.cs、WorldCommands.cs | 部分 | 命令语义对应；多 Objective 字段，快照形状不同 |
| `summon-stats.ts` | Combat/SummonStats.cs | 等价 | 主人等级派生公式一致 |
| `summon-tactics.ts` | Combat/SummonTactics.cs | 等价 | 1800ms 窗口与三个记忆表一致 |
| `target-charge.ts` | Combat/TargetCharge.cs | 等价 | 101 步、邻居序一致 |
| `text-markup.ts` | Story/StoryText.cs、Ui/DialoguePager.cs | 部分 | 颜色走 `StoryText.Bbcode`；`visibleIndex`／`typedIndex`／`typedLength` 已按原样搬进 `DialoguePager`。未用的：`typedOffset`（逐字改走「进度↔控件字数」映射表）、`textRuns` 的色段形态 |
| `walk-route.ts` | World/WalkRoute.cs | 部分 | 分帧与 250ms 重算在；不走人物占位快照 |
| `wardrobe.ts` | Character/Wardrobe.cs、Rendering/WardrobeOutfits.cs | 等价 | 姿态合并与外观合成一致 |
| `world-enemies.ts` | World/WorldEnemies.cs | 等价 | 档位/可破坏物/遭遇投影一致 |

### rendering（表现层）（36 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `action-controls.ts` | Ui/ActionControls.cs | 引擎替代 | 常量转发，实际控件由 Godot 节点实现 |
| `arcade-movement.ts` | World/MovementSolver.cs、WorldScene | 等价* | 子步与窄足底在；单位之间不碰撞是**原版行为**（已核实，不算差异）；ghost／noclip 由 `NavigationIgnore` 承担 |
| `blend-modes.ts` | Rendering/BlendMaterials.cs、Rendering/ScreenBlend.cs | 等价 | normal／add／multiply 走 CanvasItemMaterial，screen 走读屏着色器（`1−(1−d)(1−s)`），color-dodge 照原版抛错 |
| `buff-loop-renderer.ts` | WorldScene 内联 | 等价 | 持续特效帧按增益取片一致 |
| `character-visibility.ts` | Rendering/CharacterVisual.cs | 等价 | 隐身与可见性切换一致 |
| `characters.ts` | Rendering/CharacterVisual.cs、Scenes/ActorNode.cs | 等价 | 逐层建 AnimatedSprite2D、按层混合与偏移翻转、`screen` 读屏混合（#64）、走→走切换接上帧号与帧内进度（#70）都逐项对上。引擎差异（#92）：Godot 的 `FlipH` 只在帧矩形里翻图，与原版 `setScale(-1)` 绕锚点不同——镜像时偏移按翻转后的锚点重算，语义对齐 |
| `combat-asset-descriptors.ts` | 无 | 缺失 | 战斗素材描述表未独立迁 |
| `combat-assets.ts` | Scenes/EnemyNode.cs 内联 | 部分 | 按需租图，无常驻包概念 |
| `combat-effects.ts` | Rendering/EffectSprite.cs、WorldScene | 部分 | 无集合式暂停 |
| `combat-feedback.ts` | Rendering/CombatFeedbackView.cs | 等价 | 32 数字槽、震屏一致 |
| `combat-outcomes.ts` | Rendering/CombatOutcomeView.cs | 等价 | 消失/升级/恢复一致 |
| `combat-presenter.ts` | WorldScene 动作段 | 等价 | 普攻与技能帧序、等待分支都在（等待分支已补齐） |
| `combat-visual-coverage.ts` | 无 | 缺失 | 素材覆盖率审计工具未迁 |
| `control-skin.ts` | Ui/ActionControls.cs | 等价 | 控件皮肤键一致 |
| `effect-animations.ts` | 无 | 引擎替代 | Godot 无全局动画缓存概念 |
| `effect-colors.ts` | domain/Effects/EffectColors.cs | 等价 | 颜色表一致 |
| `effects.ts` | Rendering/EffectSprite.cs | 部分 | 素材按横向片带逐帧切（不读图集页，属素材形态差异，逐帧画面一致）；backdrop 层用最接近的加法近似（与 TS 同口径）。试过用读屏着色器把滤镜链算准，但画在频繁增删的特效精灵上会拖出错乱的背景拷贝（暴击冲击实测复现，2026-11-07 撤回） |
| `ground-loot.ts` | Rendering/GroundLootView.cs、GroundLoot.cs | 等价 | 64 上限、按创建时间淘汰、12px 拾取一致；飞行段播 `pickup.hitDrop` 方向片段并按已飞时长对帧，落地换地面小图（#78，`GroundLoot.Advance` 也接上了每帧推进） |
| `hud.ts` | WorldScene CanvasLayer | 引擎替代 | 那张表解决的是 Phaser 场景 sleep/wake 之后「谁该显、谁该隐」（它自己写明「登记表是可见性的唯一权威，绕过去下一帧就被翻回来」）。Godot 侧 HUD 挂在世界场景的 `CanvasLayer` 上、随图重建，显隐由 `CanControl()` 每帧算，没有跨场景重新应用的场景 |
| `map-assets.ts` | Application/ContentLoader.cs | 部分 | 无预取/租约计划 |
| `map-layers.ts` | Rendering/MapLayerRenderer.cs | 等价 | 三层绘制与 color-dodge 一致 |
| `movement-interpolation.ts` | 无（引擎：`physics/common/physics_interpolation`） | 引擎替代 | 原版手写「上一步／这一步」两个采样再按剩余时间 lerp；Godot 4.4+ 的 2D 物理插帧由渲染服务器做同一件事，逐帧移动不用改，瞬移处调 `ResetPhysicsInterpolation`（`NodePlacement.TeleportTo`）|
| `movement-world.ts` | World/MovementSolver.cs、WorldScene | 等价* | 位移子步、窄足底与地形查询在，速度修正与水减速已接（`MovementSpeedRule`，13 处调用点），落位时被压住的角色就近挤开也已补（见 #63）；差异：`placeAll` 收敛成「逐条落位 + 修正 + 挤开」，不做原版那种整组多轮收敛 |
| `name-banner.ts` | Ui/NameBanner.cs | 等价 | 进图报一次地名（150ms→2s→400ms）、贴到可交互对象报对象名、走开即收起、暂停时冻结计时；固定 960×640 视口所以不需要原版 layout()；内容里 0 条摆放写 name 覆盖，永远走人物名 |
| `overhead-status.ts` | Ui/OverheadStatus.cs | 等价 | 主角与队友头顶双条按皮肤坐标画，宽度走 gaugeFillWidth |
| `pickup-messages.ts` | Rendering/PickupMessages.cs、domain/Ui/PickupMessageRules.cs | 等价* | 头顶飘字已逐项对上（#76）：120ms 逐条出、行距 12、停 1.44s 飘 0.96s、上限 32、右缘翻面、稀有度着色、金币三档带图标；*差异：另保留一行左上角拾取汇总（原版没有，用户要求加的） |
| `resident-combat-assets.ts` | 无 | 缺失 | 常驻战斗资源包未迁 |
| `scene-assets.ts` | Application/TextureCache.cs | 部分 | 无 AssetPool 引用计数与配对加载 |
| `status-color.ts` | Rendering/StatusColorMaterial.cs | 等价 | 颜色矩阵与叠加层一致 |
| `status-hud.ts` | Ui/StatusHud.cs | 等价 | HUD 素材取值一致 |
| `story-map-view.ts` | Scenes/StoryStage.cs | 等价 | 舞台地图显示一致 |
| `story-minimap.ts` | 无 | 不在范围 | 剧情小地图：用户决定不做（2026-11-06） |
| `story-presenter.ts` | Scenes/StoryStage.cs、WorldScene | 部分 | 演员／场景快照／帘幕／走位／镜头／特效层都对上了，`instant-message` 也已改成屏幕提示（#73）；剩下的差异是**演出时序**——它拆在导演那一行（回滚粒度到命令批次、无进图预取） |
| `wardrobe.ts` | Rendering/CostumeComposer.cs、WardrobeOutfits.cs | 等价 | 换装合成与频道一致 |
| `webgl-recovery.ts` | 无 | 引擎替代 | Godot 无 WebGL 上下文丢失恢复 |

### scenes（场景）（10 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `animation-debug-scene.ts` | 无 | 不在范围 | 动画调试场景：随 GM 工具链一并不做（2026-11-06） |
| `audio-scene.ts` | Application/GameAudio.cs（挂在场景上） | 等价* | 音频对象随标题页／世界各建一份（原版是常驻场景）；标题页菜单曲已接（`enterMenu`→`menuMusic`） |
| `controls-scene.ts` | Ui/ActionControls.cs | 引擎替代 | 控件并入世界场景 CanvasLayer |
| `formal-ui-scene.ts` | Ui/DialogueBox.cs、ChoiceBox.cs、QuestPopup.cs、Ui/SkipButton.cs | 部分 | 跳过钮、对白立绘（主人左／他人右、底边 606）、分页与逐字、选项面板的上下夹取（#71）都已补；剩下的差异只有任务弹窗的风格细节（九宫格窗与货币行，见 `phaser/quest-popup.ts` 那行） |
| `menu-scene.ts` | Ui/TitleScene.cs | 部分 | 读档／改名／设置三页在，标题页 BGM 已接；设置页五行（背景音乐、音效、暴击光效、全屏、移动方式）都有真实支撑，与游戏内系统页同源；仍缺原版那个按画布尺寸重排的 `layout()`（视口固定 960×640 不需要） |
| `story-class-scene.ts` | Ui/ClassSelectScene.cs | 等价 | 六职业、预览、初始值一致 |
| `story-stage-scene.ts` | Scenes/StoryStage.cs、WorldScene.cs（`ShowInitialCurtain`） | 等价* | 舞台用 `HideWorld`／`RevealWorld` 盖住正式世界（等价 `setWorldCovered`）；起始黑幕已补（跨图开场压黑、剧本 fade 接管、收尾撤掉，见 #61）；*差异：没有 `worldCovered` 的对外查询——原版那个查询是给 `projectStoryWorld` 决定「要不要在重建期加黑幕」用的，Godot 侧改成收尾时显式 `RevealWorld` + 重建黑幕（`--cinematiccheck` 覆盖） |
| `ui-debug-scene.ts` | WorldScene 启动参数 | 部分 | 不做逐视图跳转界面；同样用途由 --menupage/--bag/--shop/--craft 等启动参数承担 |
| `world-combat.ts` | WorldScene 战斗段 | 部分 | 普攻／技能／掉落／经验在；演出期间冻结战斗，开场挂起队伍动作（`SuspendPartyActions`，#72）、交还操作权后收拢掉队佣兵与召唤物（`SettleFriendlyUnitsAroundHero`，#72）；敌人按原版「冻住不取消」继续（原版 `stopEnemies` 只由 `updateEnemies(false)` 调用，那条路径全仓无人触发，属死代码） |
| `world-scene.ts` | Scenes/WorldScene.cs | 部分 | 切图／交互／开箱／触发在；判定读被控者（controlledPosition），移动碰撞按窄足底／整盒分派，`near` 的 24px 近身口径已补（`--nearcheck`） |

### ui（界面）（45 个文件）

| 原文件 | C# 落点 | 状态 | 已完成 / 待完成 |
| --- | --- | --- | --- |
| `action-press-gate.ts` | domain/Ui/ActionPressGate.cs | 等价 | 三方法一致 |
| `bag-layout.ts` | domain/Ui/BagLayout.cs、ItemLayout.cs | 等价 | 框体、格位、偏移逐值一致 |
| `character-values.ts` | domain/Ui/CharacterValues.cs | 等价 | 11 项顺序与一位小数一致 |
| `choice-layout.ts` | scripts/Ui/ChoiceBox.cs、domain/Ui/ChoiceGeometry.cs | 等价 | 描述区（按原版 44 视口封顶）与列表各自滚动已做；面板夹在顶边 20、底边 620 之间，超界从列表视口里扣（#71） |
| `common-button.ts` | domain/Ui/CommonButton.cs、Ui/PanelGfx.cs（ButtonSkin） | 部分 | 按钮皮改用 NinePatchRect 一次绘制（原版 WebGL 的 nineslice）；图与 cap 在；预载清单无对应 |
| `control-layout.ts` | domain/Ui/ControlLayout.cs | 等价 | 读档改成「任一条非法即整份弃用」（#74），其余默认位置、拖动夹取与归一化逐项对上 |
| `description-text-layout.ts` | 无 | 引擎替代 | 改用 RichTextLabel 断行，逐段 x 偏移未迁 |
| `dialogue-text.ts` | scripts/Ui/DialogueBox.cs、Ui/DialoguePager.cs | 等价 | 分页（`Pages`）、逐字节奏（`TypeProgress`）、揭示映射（`TypedToVisibleMap`）逐条搬；字宽由界面层用运行字体提供。`layoutDialogueText`／`revealedRuns` 的「逐行摆位」由 RichTextLabel 自己换行承担 |
| `game-ui.ts` | WorldScene 零散实现、Ui/DialogueBox.cs | 部分 | 单句跳过在 `DialogueBox.Skip`；逐字（24ms／2 字）与按可见字分页已补；提示条（`showInstant`）已按原版落点／寿命／台阶淡出接上（#73） |
| `instant-message.ts` | domain/Ui/InstantMessage.cs、WorldScene 提示条 | 等价 | 水平居中、纵向三成屏高、字号 24、30 个逻辑帧寿命、末四帧按 75／50／25 台阶淡出，对白／选项／弹窗期间不画（#73） |
| `item-detail-lines.ts` | domain/Ui/ItemDetailLines.cs | 等价 | 行序、颜色、前缀一致 |
| `item-layout.ts` | domain/Ui/ItemLayout.cs | 等价 | 几何与按钮偏移一致 |
| `item-name-color.ts` | domain/Ui/ItemNameColor.cs | 等价 | 四档与混沌/史诗色一致 |
| `item-result-details.ts` | domain/Ui/ItemDetailLines.cs | 等价 | 生成逻辑一致；本轮调用方改传名称解析器 |
| `money-display.ts` | domain/Ui/MoneyDisplay.cs | 等价 | 上限与拆分一致 |
| `quest-popup-layout.ts` | domain/Story/QuestTextLayout.cs、Ui/QuestPopup.cs | 部分 | 宽度与高度上限按原版 450/364 折算（×1.2）并按当前文字测量；超出上限走滚动区；金币仍作文本行 |
| `shop-layout.ts` | domain/Ui/ShopLayout.cs | 等价 | 两档框体与列表几何一致 |
| `skill-detail-lines.ts` | domain/Ui/SkillDetailLines.cs | 部分 | 越界等级夹到最后一级，原版直接取即崩 |
| `story-ui.ts` | 多个面板 | 部分 | 各页拆开实现；GM 页不在范围（2026-11-06），全局关闭钮与遮罩已统一 |
| `text-layout.ts` | Ui/DialoguePager.cs（`WrapText`） | 等价 | 按字宽逐字折行，与分页同一套度量 |
| `text-prompt.ts` | scripts/Ui/SystemPanel.cs | 等价 | 本轮改 12 字上限并输入时过滤 |
| `text-style.ts` | scripts/Ui/GameTheme.cs | 部分 | 宋体栈改为无衬线栈，字形与断行宽度变化 |
| `viewport.ts` | 无 | 引擎替代 | 800×480 逻辑单位与安全区未对应 |
| `phaser/action-controls.ts` | scripts/Ui/ActionControls.cs、Ui/CooldownFan.cs、Ui/CircleHitButton.cs | 等价 | 皮肤与几何逐项照搬；命中区改成圆形（普攻 79.5／换格 40／换组 37.5，原版 Circle.Contains）；冷却扇形（技能取控制器冷却表、回血物品取恢复时钟）与「冷却不压暗、其它不可用才压到 0.4」的分工也补齐（见第三节 #52） |
| `phaser/control-layout-editor.ts` | scripts/Ui/ControlLayoutEditor.cs | 部分 | 九控件与工具条在，细节未逐项核 |
| `phaser/control-layout-viewport.ts` | scripts/Ui/ControlViewports.cs | 部分 | 安全区换算未逐式核 |
| `phaser/crafting-panel.ts` | scripts/Ui/CraftingPanel.cs、domain/Ui/CraftingLayout.cs | 等价 | 版面常量与两栏一致 |
| `phaser/description-panel.ts` | scripts/Ui/BagPanel.cs、ShopPanel.cs | 部分 | 面板/标题/关闭在；点线只在技能页 |
| `phaser/description-text.ts` | scripts/Ui/BagPanel.cs | 引擎替代 | RichTextLabel 渲染 |
| `phaser/gm-panel.ts` | 无 | 不在范围 | GM 面板：用户决定不做（2026-11-06） |
| `phaser/modal-placement.ts` | 无 | 缺失 | 各面板自建定位，无统一弹层 |
| `phaser/move-stick.ts` | scripts/Ui/VirtualStick.cs | 等价 | 半径、死区、图标尺寸一致 |
| `phaser/native-message.ts` | scripts/Ui/PanelGfx.cs | 等价 | 横带尺寸与按钮位置一致 |
| `phaser/party-panel.ts` | scripts/Ui/PartyPanel.cs | 部分 | 版面在，逐条交互未全核 |
| `phaser/popup-panel.ts` | scripts/Ui/PanelGfx.cs | 等价 | 81/46/35 与四角落点一致 |
| `phaser/quest-panel.ts` | scripts/Ui/QuestPanel.cs、domain/Ui/QuestLayout.cs | 等价 | 框体、行距、角标一致 |
| `phaser/quest-popup.ts` | scripts/Ui/QuestPopup.cs | 部分 | 高度改成「自己按字宽折行量」而不是取 RichTextLabel 的最小尺寸（后者在隐藏时不重排、会沿用上一个窗的高度），量之前先亮出来，改 `Visible` 后补一帧再校一次；仍差九宫格窗与货币行这两处风格细节 |
| `phaser/quest-text.ts` | domain/Story/QuestTextLayout.cs | 等价 | 标点集合逐字一致 |
| `phaser/round-band.ts` | scripts/Ui/PanelGfx.cs | 等价 | 四角与五条边一致 |
| `phaser/save-board.ts` | scripts/Ui/SaveRowView.cs、domain/SaveBoard.cs | 部分 | 行几何在，控件列未全核 |
| `phaser/shop-panel.ts` | scripts/Ui/ShopPanel.cs、domain/Ui/ShopTrade.cs | 部分 | 版面等价，买卖流程未逐条核 |
| `phaser/solid-border.ts` | scripts/Ui/PanelGfx.cs | 等价 | 24×27/24×26 一致 |
| `phaser/status-hud.ts` | scripts/Ui/StatusHud.cs | 部分 | 960×640 与项目逻辑分辨率同值（已核实等价）；切人已接（`_readControlled`）；仍缺安全区换算 |
| `phaser/ui-asset-host.ts` | 无 | 引擎替代 | 改用 TextureCache 租约 |
| `phaser/widgets.ts` | scripts/Ui/PanelGfx.cs 等 | 部分 | 按下图/选中语义部分丢失 |

## 三、本轮修复

只改与原版不一致的地方，没有新增玩法、优化或重构。

| # | 位置 | 原版行为 | 修复前 | 处理 |
| --- | --- | --- | --- | --- |
| 1 | `CombatController.cs`、`CombatRuntime.cs` | `action.basicAttackWait.durationFrames` 决定动作帧数，等待中不派发帧、不结算 | 动作没有等待字段，`BasicAttack!` 必空引用；狂气动画缺失时直接崩 | 补 `BasicAttackWait`，`Play` 优先取等待帧数，`Step` 跳过帧派发 |
| 2 | `CombatController.cs` 接触判定 | `action.basicAttackWait` 存在时 contact 直接返回 | 少这一项，等待中被回调会结算一次普攻 | 补条件 |
| 3 | `CombatActionDispatcher.cs` | `executeAt` 用 `executed` 保证一次抵达只结算一次 | 每次回调都新建抵达对象，重复 transition 会结算两次 | 改为返回带闭包标志的回调 |
| 4 | `CombatFollowUps.cs` | `find` 取第一条同类反应 | 循环覆盖，取最后一条，概率阈值可能不同 | 命中即 `break` |
| 5 | `PartyCombat.cs` | `if(value)`：0 与缺省不加，负值照加 | `value is not > 0`，负的佣兵团技能被丢弃 | 改为 `null or 0` 才跳过 |
| 6 | `PartyBuffTargets.cs` | `floor(dist/8) <= rangeUnits` | 直接相除，15 像素在 1 格外被排除 | 补向下取整 |
| 7 | `SkillProgression.cs` | 以职业技能表逐项比对，缺键同样拒绝 | 只遍历草稿键，删掉某技能也能存 | 补全表比对 |
| 8 | `StoryCondition.cs` | `always` 取 `value`（缺省为假）；`world` 与 `value` 比较（缺省时只有世界值也不存在才成立） | `always` 缺省为真；`world` 缺省「存在即真」 | 两处改回原口径 |
| 9 | `SaveGame.cs` | 版本号只认整数；37.9 不可读 | `(int)` 截断成 37 并升级 | 要求整数且在 int 范围 |
| 10 | `WorldScene.cs` 击败触发 | `defeat:<敌人>` 事件在击杀时上报 | `battle` 一律返回 false，14 个 BOSS 剧本永不触发 | 击杀登记待触发队列，`battle` 按键匹配；演出中排队，收尾后触发 |
| 11 | `WorldScene.cs` 暴击装饰 | 读 `displaySettings.criticalDecorations` | 设置项存得下但渲染恒为开 | 传入实际开关 |
| 12 | `QuestPopup.cs` | 标题 `$A<任务名>$B 获得/完成`，正文 `经验值: n` | 「新任务：」「任务完成：」「经验值 n」并多出黄色奖励标题 | 改回原格式；标题改用 RichTextLabel 解析颜色码；金币仍作文本行（原版是单独一栏带货币图标，见第五节） |
| 13 | `BagPanel.cs` 结果面板 | 技能/职业显示名称 | 直接显示 `fireball` / `warrior` | 接技能表与职业名 |
| 14 | `SystemPanel.cs` 改名 | 上限 12，输入时过滤非法字符 | 上限 24，只在提交时清洗 | 改 12 并实时过滤 |
| 15 | `BagPanel.cs` 快捷键 | 技能槽再点一次取消登记 | 无条件重新落格 | 同项则写 `null` |
| 16 | `BagPanel.cs` 拖放 | 拖到装备槽也能用药水/卷轴 | 额外要求格子编号，装备槽不生效 | 去掉格子条件，后续分支已有判空 |
| 17 | `StoryDirector.cs`、`DialogueBox.cs`、`WorldScene.cs`、`SkipButton.cs` | 右上角跳过钮：单句立即翻过；之后的对白整句略过；表现等待只结束当前一次；选项处解除 | 整套跳过缺失，玩家只能逐句按键 | 按原版 canSkip/skip/skipping 补齐，按钮位置与显隐条件照搬 |
| 18 | `MovementSolver.cs` | 单步不超过半个碰撞盒时走 4 像素窄足底（`constrainTerrain`），跨过半格才查整盒（`constrainMotion`） | 一律按 16×16 整盒判，一格高的通道必须精确对齐格心才过得去 | 按位移大小分派，并把位移切成 ≤3 像素小步逐段推进 |
| 19 | `BagPanel.cs` | 结果面板只在明细非空时成立；没有可描述的东西就清掉残留选中 | 把「有 itemResult」当成结果面板：用消耗品后明细为空，面板画不出内容，却仍把左栏判成「被盖住」，角色与装备槽整块消失 | 按原版 `renderBag` 的两行判据改回，并加 `--baguse` 自检 |
| 20 | `QuestPopup.cs` | 弹窗尺寸由当前文字量出来：宽 450、高按内容、封顶 364（800×480 稿，均 ×1.2），超出滚动 | 直接取 `GetCombinedMinimumSize()`：`RichTextLabel` 在隐藏状态不重排，量到的是上一个窗的高度，61 字的任务窗被撑到 485 高、底下空一大片；另外 `FitContent` 的标题在拿到宽度前会按「每字一行」算最小高度把面板撑爆，现在隔离在固定高度的盒子里 | 按字数与字号自行测量后显式设尺寸，先显形再排一次 |
| 21 | `PanelGfx.cs`（ButtonSkin）、`StatusHud.cs` | 原版 WebGL 按钮皮走 Phaser nineslice，一次绘制无缝；血条宽度 floor 取整 | 按钮皮拆成三张 TextureRect 拼接，浮点缩放下相邻边界各自取整，露出 1px 暗缝（选中态亮图最明显）；血条 fill/end 交界落在小数位置 | 换 NinePatchRect 一次绘制（几何同原版）；血条宽度按原版 floor；顺带修正按下层叠加混合没生效的问题（Godot 材质不继承，要放到画皮节点上） |
| 22 | `WorldScene.cs`（UpdateTriggers） | 一次性事件触发过或完成就不再起；repeat 事件 region/near 走开放占用、quest/choice/event 按条件边沿派发 | 轮询只看「触发过」，186 条 repeat 事件（接取类、可重开的对话）永远只能演一次 | 加占用表与条件边沿两套判定，`--triggercheck` 锁住「触发→播完→原地不重播→走开回来再触发」 |
| 23 | `WorldScene.cs`（交互/拾取/出口/触发/点击寻路/移动原语） | 原版判定与移动都作用在 `controlledVisual` 上，会话位置只在检查点读主角 | 判定全读 `_position`（主角坐标）：切给伙伴后交互摸不到身边的 NPC、出口/拾取/触发按远处的主角算，点击寻路把主角拉去点击点 | 加 `ControlPosition`（被控者位置）与 `ControllingAlly`；判定点 9 处替换；`Move`/`FollowRoute` 按操控者挪节点，伙伴移动不写会话；`StepControlledMember` 补点击寻路推进；`--controlcheck` 锁住「伙伴进区触发＋伙伴脚边拾取＋会话位置不落账」 |
| 24 | `QuestJournal.cs`、`SessionState.cs`、`Session.cs`、`SaveGame.cs`（38→39） | `story-runtime.ts` 的 `eventStatus` 跟着运行时快照进存档与检查点 | 事件表是进程内两个 `HashSet`：读档后一次性事件能重演，「某事件完成后」的条件退化成「这次运行里没演过」 | `StoryEvents` 进会话状态与存档；`RestoreEvents` 是覆盖式恢复（先清空，避免沿用读档前的标记）；格式升到 39，38 档按空名单读回；新增 1 项回归 |
| 25 | `WorldScene.cs`（`RecoverResources`） | `recoverResources` 的参与者是 `[...activeParty, ...arena]`，每人取 `actorAttribute`（含装备与增益），再生药水加成只给队员 | 只把主角与怪塞进脉冲，且一律用默认属性表：队友脱战后不回血回蓝，装备上的恢复词条与增益一概不生效 | 按 `ActivePartySlots()` 逐个入列、属性走 `AttributeOf`（原版 `actorAttribute` 的对应实现）；回血回蓝统一交给 `RestoreHealth`/`RestoreMana`（成员与敌人两支都已有）；`--recoverycheck` 锁住「主角与伙伴同时回血、伙伴回蓝、倒下的不复活」 |
| 26 | `WorldScene.cs`（`TriggerPlaceMatches` 的 near 分支）、`StoryEventTable.cs` | `PLAYER_DoCheckNearNPC`：走到**那个角色**身边（脚底曼哈顿 24 px，带碰撞盒的大件再用矩形间隙档兜底），角色搬到哪儿就跟到哪儿判 | 按事件表里记的**摆放坐标**算半径 96 px，半个屏幕内就起演；角色被剧情搬走后判定还停在原地 | 触发器补 `Near`/`NearCharacterId`（内容里 92 条 near 事件都有这两项），判定改成遍历本图角色、按 `ChestReach.NearInteractive` 算距离；`--nearcheck` 锁住「90 px 外不触发、20 px 内起演」 |
| 27 | `DialogueBox.cs`、`TypeProgress.cs` | `GameUI.tick`：每 24 ms 出 2 个字，不足一档的毫秒留到下一次；按键先把这一页补全，再按才翻页 | 整句一次性出现，没有打字节奏 | 抽出 `TypeProgress`（domain，可测）按原版节奏推进，界面用 `RichTextLabel.VisibleCharacters` 只露已打出的字；输入先补全再翻页，跳过时补全后整句翻过 |
| 28 | `ChoiceBox.cs`、`WorldScene.cs`（choice 项） | `choice(prompt, options, description)` 与 `layoutChoicePanel`：描述单独一块（视口最多 44），选项列表按剩余高度出滚动条，整块面板不超过可用高度 | 只画提示与按钮，没有描述；选项一多整块面板就往下长，矮屏幕直接顶出画面 | 透传 `description`；描述与列表各套 ScrollContainer，描述视口封顶 53、列表封顶半屏，超出滚动；高度量不到时按字数估，别压成 0 |
| 29 | `StoryRunTable.cs`、`StoryDirector.cs` | `story-runtime.ts` 的 `runs`：每次播放有身份、序号、游标与 `running/waiting/completed`，`eventStatus` 据此区分「在演」与「等战斗」 | 只有 `_script/_node/_indexInNode` 单游标：没有运行身份与序号，事件状态分不出 running 与 waiting，后续的检查点/续播无从下手 | 新增运行表：`Start` 登记身份与实例键、节点跳转同步游标、等遭遇转 `waiting`、收尾记 `completed`（只结 running——等待中被打断不算演完）；带快照与校验；新增 1 项回归 |
| 30 | `WorldScene.cs`（`CommitStage`） | 节点提交前取基线，失败整批撤回（`story-runtime` 的 `rollback`） | 命令逐条落地，中途抛错就留下半写的世界：人物摆了一半、任务与旗标改了一半 | 有命令要落地时先 `CaptureState` 取基线，失败 `RestoreState` 并按回滚后的世界重建当前地图；没有命令的阶段不取，免得每段戏深拷整份会话 |
| 31 | `StoryDirector.cs`、`Session.cs`、`WorldScene.cs`、`SaveGame.cs`（39→40） | 运行时快照恢复 run 游标：读档从「演到哪个节点」接着演，挂在遭遇战上的把等待现场也接回来 | 存档只记会话与世界，不记「演到一半」；读档时导演仍留着内存里的旧运行，事件又已记「开演」，玩家会卡在永不推进的演出里 | 存档写 `storyCursor`（脚本/节点/事件/遭遇实例），格式升到 40（39 档按「没有演到一半」读回）；读档前 `StoryDirector.Reset()` 清场，建图铺完再 `Resume` 从节点续演、遭遇战重新挂起；续不上就把该事件放回未触发；`--resumecheck` 锁住「停在遭遇战→存档→读档仍停在原处」 |
| 32 | `MovementSpeedRule.cs`、`CollisionGrid.cs`、`MapDefinition.cs`、`BattleContent.cs`、`WorldScene.cs` | `world-combat.movementSpeed`：`max(0, trunc(base × GM × moveSpeed/1000 × (水格 ? 0.5 : 1)))`，末尾只截断一次；水格看脚点所在格，`waterImmune` 的飞行单位不减速；敌人与队伍同一公式 | 全程匀速：`moveSpeed` 词条、水格减半、涉水豁免一概不生效（108 张图有水、60 只怪带 `waterImmune`） | `MapDefinition.Water` 稀疏表 + `CollisionGrid.IsWater`（原版口径：越界与无水图算岸上）；`MovementSpeedRule.Apply` 抽出公式；场景九处速度使用点（方向键、点击寻路、路径跟随、战斗追近、伙伴跟随、怪物移动）全部过一遍；`--speedcheck` 锁住「岸上 133、水里 66、属性缺省 1000」 |
| 33 | `CombatSnapshotValidation.cs`、`EnemyAi.cs`（`Stationary()`）、`WorldScene.cs`（`ReadWorldSnapshot`） | `prepareCombatRestore`：读档铺回前校验结构（成员名单/重复 id/朝向/坐标/种类/召唤主人引用与环）并**强制静止**（状态回 idle、清路径目标与回家标记、战斗子状态同样回 idle） | 直接铺回：脏档或内容改版后的旧档会崩在深处；更要紧的是 AI 会带着存档那一刻的追击路径起身，读档瞬间怪已经在跑 | 新增校验（逐条对照原版，含召唤链判环）＋静止化（保留时钟、闲置计时与 `spentOnce`——那是「这场已放过一次」的账）；三处反序列化统一走 `ReadWorldSnapshot`，校验失败即拒绝读档；静止化放在 `ApplyWorldRestore`，读档与回检查点都过一遍；新增 1 项回归 |
| 34 | `ContentValidation.cs` | 内容加载后跑 10 个关系校验器（`content-validation.ts`）：技能候选与职业表对齐、商店人物/商品/地图等级、装备与数值表互为镜像、伙伴与剧情物品引用…… | 只有合成目录一处做了校验，其余目录裸反序列化：写错一个技能名或商店卖一件不存在的物品，会静默变成空引用，直到玩家点开那个面板才炸 | 先搬三条依赖最清晰的：`ValidateItemSkills`（含顺序）、`ValidateShops`（含「拾取物不进柜台」）、`ValidateCharacterStats`（装备/宝石/附魔双向）；在领域测试里对真实内容全量跑一遍，并逐条验证改坏一处会被拒 |
| 35 | `CombatController.cs`（`UnitsReady`）、`SkillSoundRules.cs`、`QuestPopup.cs`、`CraftingPanel.cs`、`BagPanel.cs`、`TitleScene.cs`、`WorldScene.cs` | 技能音效挂在动作帧回调上：**第一次真的有单元落地**才出声，且动作自带音效（`feedback` 带 sound、`units`／`summon` 带 dispatch）时不叠一次；任务弹窗分接取／完成两声；用物品与合成各一声；拾取只在捡到拾取物时出声；标题页播主菜单 BGM | 只有主角命中、盾挡、持续伤害、怪物攻击/死亡、开箱、升级、泉水有声音；施法、拾取、用物品、合成、任务弹窗、标题页 BGM 全无 | 加 `ICombatPort.SkillSounded`（默认空实现，敌人与召唤物的端口不转发）＋ `SkillSoundRules.PlaysOwnSound`；`skillSounded` 标记挂在动作帧回调上，多段单元只出一次声；面板用可空 `UiSound` 回调、场景统一接 `_audio?.Ui`；标题页自带一份 `GameAudio` 并 `EnterMenu`；新增 1 项回归锁住「自带音效不叠」的七种情况 |
| 36 | `WorldScene.cs`（菜单层）、`SystemPanel.cs` | `renderNow` 每页都画同一个右上角关闭钮（原版 947,24 51×51，素材 `content.assets.close`）；菜单打开时压一层全屏黑 0.65（`backdrop`，depth 99） | ✗ 只有系统页画了那个叉，另五页没有；✗ 947 是按「画布宽 ≈ 1010」排的（947+51=998），本视口 960 宽，照搬出界 38 像素、叉只剩一条边；✗ 菜单打开时没有遮罩，世界与状态栏全亮；✗ 系统页自己那套（叉＋遮罩）跑在 **1024 基准 × 0.9375 居中**的画布上，叉的落点与其它页差半格（切页会跳），遮罩只盖 960×600、上下各露 20 像素 | ① 关闭钮只保留**一个**共用实例（`MenuCloseX = 896`，右边距 13），`ZIndex=100` 提到系统页之上，系统页不再自己画；② 遮罩也只保留一个全屏 `MenuBackdrop`（960×640，0.65，盖世界与状态栏、不盖对话/弹窗），删掉系统页那份 1024 遮罩；③ 共用钮与遮罩同用 `MenuOpen()`（八块面板），商店／合成也覆盖；④ **八块面板自带的 0.65 遮罩全部删掉**（背包／合成／技能／人物／任务／队伍／商店，加上先前已删的系统页）——它们都跑在 1024 基准 ×0.9375 的画布上，自带遮罩会叠成两层黑、且上下各露 20 像素；全菜单只剩场景这一层，八页暗度逐值相同（截图四边亮度比对：顶边 15.7～16.2，其余三边完全一致）；`--closecheck` 锁住「打开时出现、点一下关掉、系统页落点仍为 (896,24)」 |
| 37 | `Ui/OverheadStatus.cs`、`Content/StatusHudSkin.cs`、`Ui/GaugeRules.cs`、`WorldScene.cs` | `rendering/overhead-status.ts`：每个角色容器里挂一块头顶双条（底框＋队长标记＋血/蓝两条纯色块），位置取 `headAnchor`，宽度按 `gaugeFillWidth`（`floor(width × value/max)`），空槽整条隐藏；主角跟世界 HUD 显隐，队友只跟「是否在演出中」 | ✗ 主角与队友头顶什么都没有：队友的血蓝只能切目标或在右上队友面板里看；`status-hud.json` 的 `overhead` 段与两张图虽在内容里，`StatusHudSkin` 却根本没解析这一段 | ① 皮肤补 `Overhead`（`frame`/`leader`/`health`/`mana`，两条带 `color`）；② 抽出 `GaugeRules.Width` 一处公式，大面板的 Gauge 也改用它；③ 新建 `OverheadStatus : Node2D`，挂成角色节点的子节点（随人物走、随镜头缩放），绘制顺序照原版 leader→frame→两条；④ 主角建一次、换装后把条提回最上层，队友随 `SyncAllies` 一起建；⑤ 每帧 `RefreshOverheadStatus` 对数值/锚点/显隐（主角取 `CanControl()` 或布局编辑，队友取 `!_storyPlaying`）；`--overheadcheck` 锁住「落在 0,-22、满血 16、半血 8、零血为空、菜单时主角收起、队友条数值对齐名册」 |
| 38 | `WorldScene.cs`（`CollectDeferredTriggers`／`DrainDeferredTriggers`） | `story-runtime.ts` 的 defer：`dispatch` 把这次发生记进 `pendingOccurrences` 再入队，`drain` 串行处理；演出期间的触发不丢，演完按当时状态重新匹配 | 演出中 `CanControl()` 为假，物理步里的 `UpdateTriggers` 整段不跑：期间命中过的区域事件既没进占用表也没派出，演完再落地时占用／条件边沿都已错过，玩家必须「走开再回来」才可能补上，条件类事件则永久丢失 | 轮询搬到 `_Process`（渲染帧，不受 `CanControl` 影响）每 8 帧扫一次，把「此刻本该派发」的候选记进 `_deferredTriggers`，判据与正常路径一致（跳过正在演的那条自己、已在占用／边沿表里的、一次性且已演过的）；收尾后 `DrainDeferredTriggers` 按当时位置与条件重判，命中才起演并照常记账（region/near 占住、条件类记边沿，所以不会自循环），人已走开或条件已变回去的直接作废（等价原版 `validOccurrence` 为假时 break）；`--defercheck` 锁住「演出中排队→收尾补演一次→不重演」 |
| 39 | `Ui/PanelGfx.cs`（`Select`）、`ChoiceBox.cs`、`DefeatPanel.cs`、`QuestPopup.cs`、`SkipButton.cs` | `UI_EVENTS.select` 是全局总线：所有经 `v.button` 造的按钮（菜单、存档行、选项、阵亡面板、任务确认、跳过钮）点击或键盘确认都先 emit，`main.ts` 统一播 `ui.select` | ✗ Godot 只有 `PanelGfx.Hit` 这一个入口出声；自己 `new Button` 的四处（选项／阵亡／任务确认／跳过）是静的，同一次点击在存档页有声、在选项面板没声 | ① 把总线收成 `PanelGfx.Select()`（`Hit` 内部改走它）；② 选项按钮按下先 `Select` 再交回选项、阵亡面板在 `MakeButton` 里连一次（信号按连接顺序触发，四个按钮全覆盖）、任务弹窗在 `Confirm()` 这个唯一收口里发（按钮与键盘两条路都过它）、跳过钮按下先发；③ 核实存档／删档本就走 `SaveRowView` → `Hit`，**并不缺**（旧报告这条是误判）；④ `GameAudio` 加 `LastUi`／`UiCount` 供自检观测，`--soundcheck` 直接按下存档行主钮与「删除」钮，断言各发一次 `select` 且动作照常执行 |
| 40 | `Ui/BagPanel.cs`（`MoveToCell`） | `dropOnCell`：拖到格子上只改这一页排列，`placeInCell` 返回真才发 `itemMove`；落回自己那一格不算移动、也不出声 | 落格只调 `placeInCell`，返回值与异常都吞掉，全程无声——整理之外的每一次手动挪位都没反馈 | 抽 `MoveToCell`（EndDrag 与自检共用一条路），返回真才 `UiSound("itemMove")`；`--soundcheck` 追加一段：背包里把第一件消耗品搬到末尾空格，断言移动成功且只发一次 `itemMove` |
| 41 | `ContentValidation.cs`（`ValidateStoryItems`／`ValidateCompanions`／`ValidateMenuClasses`） | `validateStoryItems`：任务目标、接取/交付物品、奖励物品与职业、剧本命令里的给/收/丢/穿物品都要落在物品表里；`validateCompanions`：外观有碰撞盒、职业与四向动作齐、技能动作齐、成长表满级、品质≤3、固定技能职业一致，训练表与职业绑定且等级递增、徽章权重合计 100、技能池四项、属性骰两档各五项、脚本 party-join 必须是剧情伙伴；`validateMenuClasses`：职业数一致、每个职业有菜单资料且技能数等于技能格数 | 这三条全缺：写错一个物品 id 不会崩，只会在玩家交任务时悄悄少给一件；伙伴缺一个动作要到上阵那刻才炸；菜单缺职业会把技能页画成 15 个空框 | 按原版函数体逐条搬，`Require` 口径不变；在领域测试里对真实内容全量跑（505 个任务、全部伙伴与六个职业），并各做一条「改坏一处必须报出来」的反证；`campaign.enemyPlacements[].rewardItem` 那条跳过——Godot 的战役模型没解析这张表 |
| 42 | `Ui/DialogueBox.cs`（`SetPortrait`／`Texture`）、`WorldScene.cs`（`DialoguePortraitPath`） | `drawPortrait`：对白行带立绘，高 516、底边压 606、宽按原图比例；行内**写了** `portrait` 就用它（写成 null 表示这句故意不要），没写才回退人物定义的 `portrait` 键，再到 `storyInterface.portraits` 查路径；主人（`actor === playerActor`）画在左边左对齐、其他人画在右边右对齐；有立绘时正文让出 482 宽（主人在左时整块右移），全屏叙述不画立绘 | 对白完全没有立绘：谁说话都「没有脸」，剧情演出的观感差一整截；`world.json` 人物上的 `portrait` 键与 `story-interface.json` 的 `portraits` 表都没被消费 | ① `StoryInterfaceAssets` 补 `Portraits` 表；② 对白行按三级取图（行内 portrait／行内 null 不回退／回退人物定义），查到路径才画，缺图或抛错都当没有立绘、正文回整宽（旧档引用没了的立绘不该让对白演不下去）；③ 立绘是 `TopLevel` 的 `TextureRect`（按视口坐标排，不吃对话框的 BottomWide 变换），压在背景板之上、正文之下；④ `--portraitcheck` 锁取图三种情况、左右两侧落点、底边 606／高 516、缺图收起；窗口截图核对过主角在左、对白框右移让位 |
| 43 | `Combat/BasicAttackRepeat.cs`、`WorldScene.cs`（`StandingAutoAttack`／`StepPlayerMotion`／`UpdateCombat`） | `basic-attack-repeat.ts`：原版攻击键只在角色站立时起手，触摸层按住会持续重复按键事件，所以「出手一结束、人还站着就接下一击」；摇杆一动会清当前目标，连打随之停止，要再按一次攻击键才恢复 | 攻击键只认按下那一下（`held && !_attackHeld`），按住不放打完一击就停；要么不停点，要么打一下走一步 | 领域里照搬 `engage`／`release`／`next`（目标没了自己解除，只有 idle 才接）；场景在攻击键按下沿 `Engage()`，`StepPlayerMotion` 的站定分支每帧问一次，命中就再发一次普攻；摇杆分支无条件 `Release()`（出手没落完也解除）；站定判定先排除这版新增的三条自动走位（点地寻路、战斗追近、托管跟随），正在走的时候不被一次普攻打断。`--attackrepeatcheck`：按一次攻击键后站 120 帧自动接上 12 击，推杆后 60 帧 0 次 |
| 44 | `Application/ContentLoader.cs`（`ValidateAll`）、`Application/Main.cs`（`--validatecontent`） | `tools/validate-content.mjs` 的关系校验那一段：内容改动后整包跑一遍，跨文件引用对不上就失败（原版只跑在构建工具里，不在运行时） | 七条关系校验写好了却只有 `godot/tests` 会调：游戏启动不校验、构建也不校验，改了内容只能靠记性去跑测试；`ContentLoader` 类头那句「已有显式校验在各加载入口执行」与事实不符 | ① `ValidateAll()` 强制把物品／技能／商店／数值表／伙伴／剧情／菜单七类目录建出来，按原版次序跑七条校验，返回条目数与耗时；② `Main` 加 `--validatecontent`，跑完打印一行摘要并按结果退出（实测 493 ms：物品 998／技能 90／商店 18／地图 416／任务 505／剧本 693／伙伴 47）；③ 类头注释改对；④ 不挂到加载路径上——原版是构建期工具，且战斗包 4.6MB、剧情包 9.5MB 按需加载正是为了不让跑图买单 |
| 45 | `Ui/NameBanner.cs`、`WorldScene.cs`（`SyncNameBanner`／`LoadMap`／`SetUpHud`） | `rendering/name-banner.ts`：屏幕顶部中间一条 480×34 的横幅（黑 0.55、18px 米色字），进图报一次地名（淡入 150ms、停 2s、淡出 400ms）；贴到可交互对象换成对象名、走开立刻收起；输入被流程接管时暂停计时；名字过长按条宽等比缩小 | 进图没有任何地名提示，走到商人／宝箱／泉水旁边也不显示它是谁——原版这两件事共用同一条横幅 | ① 新建 `NameBanner`（Control）：宽按原版 `min(480, 视口宽×0.6)` 得 480、高 34、顶边 24，挂 HUD 层且排在菜单遮罩之前；② 计时不用 Tween，用自己的一相位状态机（`Advance`）——暂停即不推进，自检可以直接喂时间；③ `LoadMap` 里 `Setup(地图名)` 复位，`_Process` 每帧 `Sync(能控制 ‖ 布局编辑中, 身边交互对象名)`；④ `--bannercheck`：落点尺寸、四段透明度（0→0.5→1→1→0.5→收起）、30 字缩放 0.83、贴到杂货商人显示「杂货商人」、走开到空地立即收起、暂停期间不推进 |
| 46 | `ContentValidation.cs`（`ValidateWardrobe`／`ValidateAudio`）、`ContentLoader.cs`（`ValidateAll`）、`tests/Program.cs` | `validateWardrobe`：每件装备都要有外观；外观点到的样式不能少于动作里最深的那一格；技能姿态四向帧数要等于人物片段；普攻（含双持／狂气）用到的特效要在特效表里。`content-relations` 的音频那半：每张图的 BGM／环境音、每只怪的三条音效、每种武器的命中素材与权重、shieldBlock／periodicDamage、主动技能、动作内派发与单元音效、11 条界面音效 | 两类都不是「一玩就崩」的错：穿上新装备还是原来那身、出手少一截动作、刀光不出现、该响的地方静音；内容改错只有玩到那一步才发现，改完也不知道自己改坏了什么 | ① 换装四条逐条搬（`skill-<id>-<朝向>` 的帧数对人物片段、姿态表的键必须是真职业）；② 音频覆盖按原版顺序搬，动作内音效**复用运行时那套** `SkillActionRules.SkillSoundNames`（单元触发／派发收尾／时间轴反馈三个点），避免校验与实播两套口径；③ 接进 `ValidateAll`：真实内容 662 件外观、170 条音效全过（668 ms）；④ 领域测试补「真实内容全过」与三条反证（拿掉一件外观、一张图的音频、一条武器音效） |
| 47 | `ContentValidation.cs`（`ValidateMaps`）、`StoryEventTable.cs`／`CampaignContent.cs`（摆放补 `afterInteractScript`）、`ContentLoader.cs`（`ReadMapUncached`） | `content-relations` 的地图／剧情引用那半：每张图的出口目标、摆放人物、景物贴图、刷怪点定义与标识全局唯一、宝箱图的掉落等级（0..255）；剧情起点、剧情摆放（含交互后剧本）、触发事件引用的地图与剧本 | 表现是「走到出口没反应」「该出现的人不在」「宝箱开出来没有档位」，只有玩到那张图才发现；刷怪点标识撞车会直接把两张图的怪对调 | ① 逐条搬；② 剧情摆放补解析 `afterInteractScript`（原版有这个字段，Godot 之前解析时丢掉了）；③ **逐张现读不进缓存**：416 张图的地形表全留着要上百 MB（每张 640×528 的 `blocked` 就 300 多 KB），校验不需要它们同时在场；④ `--validatecontent` 现在把 416 张图全走一遍，总耗时 1004 ms；⑤ 领域测试补「真实内容全过」与三条反证（出口指向空图、摆放引用空人物、刷怪点标识撞车） |
| 48 | `Story/StoryValidation.cs`、`Story/StoryPerformanceValidation.cs`、`NavigationWorld.cs`（`CanPlace`／`CanStandAt`／`Path`） | `story-reference-validation.ts`／`story-performance-validation.ts`：剧情引用与演出校验（原版 370 行） | 剧本里写错一个名字，运行时只是「人没上台」「遭遇空着」「任务交不了」，要玩到那一段才发现 | ① 引用校验逐条搬：起点／摆放／任务身份／目标／事件实体与区域／舞台演员与敌人／跨图绑定／遭遇坐标／world 命令；② 演出校验把 693 段剧本按出口走一遍（parallel 各分支独立校验后合并落位，分支按状态指纹去重，上限 10 万次）；③ 给 `NavigationWorld` 补 `CanPlace`（脚点窄足底）／`CanStandAt`／`Path`，与原版 `canPlace`／`canStand`／`path` 同口径，落位与走位才有得查；④ `--validatecontent` 直接跑：真实内容全过（269 张剧情图、719 个舞台、981 次走位），总耗时约 1.4 秒 |
| 49 | `ContentValidation.cs`（`ValidateStoryPlaces`）、`tests/Program.cs` | `content-relations.ts` 的 `checkPlace`／`checkSpot`：任务三阶段地点与事件落点只校验「落在真实地图内」| 坐标指到不存在的图或图外，任务指引就指向一片空白、区域事件永远不触发；这层数据是导出层算的，写错没人看得见 | ① 逐条搬：`fixed` 单点与 `alternatives` 备选点都查（事件 190 个备选点、505 个任务的三阶段地点）；② 尺幅在 `ValidateMaps` 逐张现读时顺手记下（每张只留两个整数，不留格表）；③ 领域测试补三条反证（指向空图、坐标越界、合法地点通过）|
| 50 | `project.godot`（`physics/common/physics_interpolation`）、`Scenes/NodePlacement.cs`、`WorldScene.cs`／`StoryStage.cs`（24 处落位） | `rendering/movement-interpolation.ts`：每帧按「剩余时间／一步时长」在上一物理步与当前步之间插值，只借给绘制，逻辑读真实位置 | 逻辑跑在 60Hz 物理步、画面按 120/144Hz 画，不插帧时同一格会画两次再跳一格，高刷下明显发抖 | ① 开工程的 2D 物理插帧（引擎在渲染服务器里做同一件事），逐帧移动一行不改；② 瞬移会变成「从旧位置滑过来」，所以新增 `NodePlacement.TeleportTo()`＝改位置＋`ResetPhysicsInterpolation()`，铺到运行期的落位点（切图出生、传送、复活、伙伴落位、敌人出生/读档恢复/召唤、剧情摆位，共 24 处）；③ 顺手修掉一处与原版不符：镜头原来开着 `PositionSmoothingSpeed=10` 的平滑，原版是 `startFollow(..., 1, 1)` 直接就位，现在关掉平滑、交给插帧，并显式把镜头设为按物理步更新（免得引擎自己改并打一条警告）；④ 关掉 `physics_jitter_fix`（插帧时它会在物理步之间再挪一次时间，把插值弄得不均匀）；⑤ `--interpcheck` 守住配置（插帧开、镜头没被关）、瞬移落点误差与走位后的位置一致性 |
| 51 | `WorldScene.cs`（`SetUpWorld`／`LoadStageAsync`／`FinishWorldLoad`）、`Ui/LoadingOverlay.cs` | `entry-loading.ts` 的加载页分段：开局把加载页摆出来，按段报进度并让出帧 | 开局就绪整段在主线程一口气跑完，实测 1.3 秒（内容 365ms、角色与舞台 580ms、界面 150ms、进图 220ms），加载页写了却从没显示过（全仓只有一处可见性判断读它）——点开始游戏之后画面 1.3 秒不动 | ① 加载页单独一层（Layer 100）在 `_Ready` 里就建好并显示，之后才分帧干活；② 就绪拆成 5 段，每段之间 `await ProcessFrame`，主循环在 `_worldReady` 之前空转（`_Process`／`_PhysicsProcess`／`_UnhandledInput` 三处早退）；③ 自检 `--loadcheck`：每段加载页可见、标题写对、进度只向前、结束后收起，并核对加载期间真的出了帧（窗口模式 4 帧；无头没有渲染帧，该条自动跳过）|
| 52 | `Ui/CooldownFan.cs`、`Ui/ActionControls.cs`、`Ui/CircleHitButton.cs`、`WorldScene.cs`（`RefreshShortcutPage`） | `ui/phaser/action-controls.ts`：冷却扇形（`paintFan`）、压暗口径与圆形命中区 | 按下技能后按钮没有任何冷却反馈，玩家不知道还要等多久；圆形按钮的四角在 Godot 里也能点（原版只认圆内） | ① 新增 `CooldownFan`（Control 自绘）：黑 0.55 扇形按进度从 `-π/2+进度·2π` 扫到 `1.5π`，剩余比例满时画整圆、为 0 时收起，附 2px 前沿线与 1px 圆环；半径跟图标（技能 75／物品 64 的一半）；② 冷却数据接上真实来源：技能取 `session.cooldowns`（被控者那份），回血类物品取 `session.recovery.Cooldown()`，蓝药不共享（原版 `use.kind === 'recover-health'`）；③ 压暗按原版分工：冷却中只画扇形不压图标，「蓝不够／没数量」才压到 0.4，两者都不可点；④ `PanelGfx.Hit` 加可选 `hitRadius`，新增 `CircleHitButton`（`_HasPoint` 判圆内），操作区三枚圆钮改用它；⑤ 自检 `--cooldowncheck`（扇形出现/推进/收起、两种压暗口径、物品格同套扇形）与 `--cooldownshot`（摆到半程，配 `--shot` 截图形状）|
| 53 | `domain/SceneSnapshot.cs`、`domain/WorldSnapshotState.cs`、`domain/SavedGameUpgrades.cs`、`WorldScene.cs`（`CaptureWorldState`／`SpawnMapActors`／`ApplyWorldRestore`／`RestoreSceneActors`） | `scene-snapshot.ts`，以及 `world.scene`／`world.generatedEntities`／`world.audio` 三份载荷：存档连场景、进图掷骰结果与剧情音轨一起带走 | 读档只恢复落点、条件与敌人：地图摆放每次进图重掷（宝箱可能换一批、泉水换一档）、剧情摆过的 NPC 位置与显隐回到内容原值、剧情音乐也没了 | ① 新增 `SceneSnapshotSaved`／`SceneActorSaved`／`SceneSnapshotRules`，校验逐条照 `validateSceneSnapshot`（id 唯一、x/y 有限、facing 四向、alpha 与 animationProgress 0..1、clip 必须以朝向结尾、authority 白名单、字符串字段非空）；不写 `appearance`（读档按角色 id 加剧情外观覆盖重建）与 `visit`（名册在 `world.enemies`、掷骰在 `generatedEntities`）；② 世界载荷补齐三项，`HasWorld` 一并认它们；③ 捕获口取 `_baseEntities`（本次进图整份掷骰结果）与 `_mapActors`（含没通过可见性判定的角色）；④ 建图时有待恢复快照就整份接收摆放、一个骰子都不再掷，建完按场景铺位置／朝向／显隐／透明度，该露出来的 NPC 补进交互表；⑤ 音轨在 `ApplyWorldRestore` 末尾恢复，名字失效只警告不中断；⑥ `prepareSavedGame` 补三层校验（摆放查重查存在、场景结构与主角落点一致、音轨名非空），坏档在换场景之前拒绝；⑦ 存档格式 40 → 41，旧档只推版本号（缺项时按当前内容重新投影）；⑧ `--savecheck` 扩写：把存档里的摆放坐标故意 +7px、NPC 挪开并换朝向，读回后逐项比对 |
| 54 | `Content/ContentShape.cs`、`Content/WorldShape.cs`、`Application/ContentLoader.cs`（`ValidateAll`／`ReadMapForValidation`）、`tests/Program.cs` | `content-validation.ts` 的 `shape()`／`object()`／`oneOf()` 那套 schema：先按字段白名单逐项过一遍内容再解析，外加 `parseWorld`／`parseMap` 的唯一标识与尺幅检查 | 内容直接反序列化成模型：字段名敲错（`widht`）会静默变成 0，必填项缺失靠默认值兜底，地图格数与行列对不上、水格索引乱序、刷怪点落在图外都要等玩到那张图才发现 | ① 把 schema DSL 搬过来（`text`／`number`／`positive`／`integer`／`count`／`diceFace`／`offsetInteger`／`boolean`／`file`／`optional`／`nullable`／`oneOf`／`variant`／`array`／`record`／`object`／`unique`），关键是 `object` 会拒绝未定义字段、并且把「缺键」与「显式 null」分开（`JsonObject[key]` 两种都返回 null，靠 `TryGetPropertyValue` 判存在）；② 先补 `world.json`（版本、地图索引、693 个人物含 clips／layers、立绘、景物、`storyEffects` 特效片段）与 416 张地图（字段白名单、尺幅、水格、摆放／刷怪点／任务生成点标识唯一且在图内、出口矩形与两侧朝向）；③ 校验对象是原始 JSON（模型已丢掉「缺键」信息），读地图时同一份文本先校验再反序列化，不进运行时加载路径；④ 领域测试补 12 条反证（缺字段、错字段名、类型错、可选字段乱写、格数／尺寸／水格／等级／重复 id／图外刷怪点／出口缺落点），并抽查真实内容前 20 张图；⑤ `--validatecontent` 耗时 1.46 → 1.93 秒 |
| 55 | `Content/CatalogShape.cs`、`Application/ContentLoader.cs`、`tests/Program.cs` | `content-validation.ts` 的 `itemCatalog`／`shops`／`companionCatalog`／`storyClasses` 四张 schema，以及各自 `parse*` 里的纯结构断言 | 物品少写 `stackable`、商店 `stockRules` 的 `kind` 拼错、伙伴 `id` 与定义键不一致、职业表缺 `headAnchor`，全都只表现为「某件东西行为不对」，要玩到那个面板才看得出 | ① 逐表搬：物品（装备槽／用途／药水两种回复模式／掉落动画四个方向）、商店（三类货架规则、随机池、装备品质与报价）、伙伴（定义、成长、招募生成、团技能）、职业表（九张界面图、六职业、预览与实战两套人物定义；人物形状复用 `WorldShape.ActorShape`）；② 常量表（分类／装备槽／用途／定价方式）在 Godot 侧留一份并注明原版出处，枚举写错会在加载期报出允许值；③ 补 `parse*` 的结构断言：初始装备六个职业、初始背包非空且快捷物品在包内、18 个商店与神灯商人、品质档位 15/5/5、伙伴 id 一致、六职业各不相同且默认职业存在、每人五项基础属性与头部锚点；④ 领域测试用真实内容做反证（改一份 JSON 的某个字段再跑），6 条各自报在预期路径上 |
| 56 | `Content/UiShape.cs`、`Application/ContentLoader.cs`、`tests/Program.cs` | `content-validation.ts` 的 `characterStats`／`menuPanels`／`statusHud`／`controlSkin`／`storyInterface` 五张 schema，以及各自 `parse*` 里的布局与条数断言 | 数值表少一列装备、菜单少一个装备槽、状态皮肤少一张素材、血条算出面板外，表现都是「某个格子空着」「血条画歪」，不会抛异常，靠肉眼看 | ① 逐表搬：数值表的装备生成范围／宝石词条／附魔规则，菜单的十个装备槽／十五个技能位／十一个战斗属性标签，状态面板的矩形／留白／血条与等级色，操作皮肤十九个部件，初始面板；② 补 `parse*` 的断言：经验表覆盖全部等级且只有满级为空、等级阈值严格降序、面板留白非负且小于面板、矩形与血条不出面板、队友槽位递增、状态图标尺寸为正、初始生命／魔法／经验不超上限；③ 素材长名单（菜单图、小地图图）不逐项抄——它们与导出器一一对应，抄一份反而脱节，缺键表现为界面空白；状态条与操作控件两份短清单是布局契约，照抄；④ 领域测试用真实内容做反证，9 条各自报在预期路径上 |
| 57 | `Content/BattleActionShape.cs`、`Content/BattleShape.cs`、`Content/WardrobeShape.cs`、`Application/ContentLoader.cs`、`tests/Program.cs` | `content-validation.ts` 的 `battle`／`wardrobe` 两张 schema 与 `parseBattle`／`parseWardrobe` 的结构断言，以及 `buffEffect` 的帧计时一致性检查 | 战斗与换装写错字段的表现都在「数值怪怪的」一层：普攻缺 `cycleFrames` 就永不挥刀、技能 `kind` 写错分类静默失效、动作字段敲错整段结算消失、`tickMs` 与 `simulationFrames` 对不上增益早一拍结束、怪物 `level` 超上限升级曲线算错、换装部件纹理写错满屏缺零件、双持出手顺序颠倒、范围普攻帧数与人物片段不匹配动作僵一半——全都反查不到具体字段 | ① 战斗拆两个文件：`BattleActionShape` 放动作层（事件表 11 种、结算单元 22 变体、增益效果、六种反应与二十种技能反应、状态规则），`BattleShape` 放目录层（职业、技能、普攻、敌人、特效、反馈）；增益与反应互相引用，靠延迟绑定的委托断开环；② 换装 `WardrobeShape` 复用普攻与动作的形状（`BasicAttackShape`／`BoundBasicAttackShape`／`SkillAction`），双持、狂气普攻与等待帧的专门断言照 `parseWardrobe` 逐条搬；③ `parseBattle` 结构断言：技能展示模板含 `{v}` 且数值行数覆盖、怪物等级上限 107、职业与敌人标识唯一、反馈素材逐档存在（数字档普通十档、未命中只有 `10`）、震屏固定六步、五种战斗结果特效必有 `default`；④ 领域测试用真实内容做反证，10 条各自报在预期路径上 |
| 58 | `Content/CampaignShape.cs`、`Content/WorldShape.cs`（开放 Condition／EntityFields／EnemySpawnFields／BoxFields／Facings）、`Application/ContentLoader.cs`、`tests/Program.cs` | `content-validation.ts` 的 `campaign` 表与它引用的 `storyCondition`／`storyCommand`／`worldCommand`／`nodeExit`／`presentation`／`storyPlace`，外加 `parseCampaign` 的结构断言与 `validateStoryGraph` 的图校验 | 剧情内容写错的表现是「走到那一步没反应」「条件永远不成立」「剧本演到一半没有下一节点」：演出动作 `type` 写错整段静默跳过、命令里的任务 id 写错在运行期才炸、分支出口指到不存在的选项后剧情推不进、并行动作同时抓一个人导致状态互相覆盖——运行时多半不抛异常 | ① 三棵递归树逐表搬：条件（复用地图形状那份）、命令（世界命令 17 种、游戏命令 20 种、任务命令 5 种）、演出（22 种动作，`parallel` 递归查重并拒绝内嵌切图）；② 摆放与刷怪点复用 `WorldShape` 的字段表（剧情摆放前面拼 `map`／`facing`，任务敌人拼归属与奖励），不重复维护；③ `parseCampaign` 断言：任务分组不重不空、目标唯一、`itemCompletion` 例外、条件引用（任务／事件／选择／标记／世界键 `region:<id>`）有来源、区域事件带地图与矩形、交互对象存在、任务前置强依赖闭包无循环；④ `validateStoryGraph`：节点唯一、入口存在、出口目标可达、选择表现与分支出口一一对应、事件脚本存在、终止性闭包（每个节点都能到结束／延期／战斗等待）；⑤ 领域测试用真实剧情包做 8 条反证（缺字段、提示任务不存在、动作类型写错、并行重复控制、命令任务不存在、节点重复、入口缺失、分支出口错位），各自报在预期路径上 |
| 59 | `Character/InventoryViews.cs`、`Character/Bag.cs`、`Content/ItemCatalog.cs`、`LootPity.cs`、`Crafting.cs`、`Party/PartyRoster.cs`、`Character/CharacterPanel.cs`（接线 `Ui/StatusPanel.cs`＋`Scenes/WorldScene.cs`）、`tests/Program.cs` | 六处「部分实现」里的一行式语义差异集中清掉：`inventory` 的数字感知排序、`bag` 的稳定整理、`items` 空 classes 判定、`loot-pity` 读档校验、`crafting` 事务、`party` 经验表缺项、`character-stats` 人物页被动 | 各自的表现：名字带数字的物品（封印石2／封印石10）在背包与商店里顺序颠倒；整理对同 rank 的物品可能换位；空职业表装备被误判成全员可穿（正式内容没有这种装备，属脏内容兜底）；保底档坏数据静默读回；合成中途失败留下半写状态；伙伴经验表缺项时一口气连升到满级；人物页战斗数值不叠常驻被动、显示的魔抗比战斗里少一截 | ① 名称比较手工拆「文字段／数字段」交替比较（.NET 的 CompareOptions 没有数值排序开关）；② 整理排序带原下标做最后一层平局判定，补回 `Array.prototype.sort` 的稳定性；③ `Allows` 改成「classes 非空且包含」；④ `LootPityState` 补 version（捕获写 1、读回版本错或负计数拒绝，缺字段按 1 接受以免拒掉旧档）；⑤ 合成提交三步写包进 `Session.Transaction`；⑥ 伙伴升级遇缺项 break（原版 `?? Infinity`）；⑦ 人物页战斗数值栏经 `PartyPassives`＋`WithPassives` 叠常驻被动（只改显示，战斗仍从基础值重算）；⑧ 另核实 `combat-operation.multiply` 为等价（schema 限定整数因子）；⑨ 领域测试补 6 条断言，并给测试夹具 `Def` 补上职业表参数（空表语义变了，夹具要显式写职业） |
| 60 | `Story/ActorCensus.cs`、`Story/ActorRef.cs`、`Story/ScenePlan.cs`、`domain/SceneSnapshot.cs`（校验接线）、`scripts/Scenes/WorldScene.cs`（`RestoreSceneActors` 接线）、`tests/Program.cs` | `actor-census.ts`／`actor-ref.ts`／`scene-plan.ts`／`scene-delta.ts` 四个支撑文件；顺带核实 `actor-authority.ts` 已有等价物、`playback-checkpoint.ts` 语义已内建 | 同一份舞台状态里出现两个「同一个人」时（世界状态 bug 或坏档），原来会静默画出两份：宝箱开完又躺着一个、剧情替身和本体同时在场——没有任何报错，只在肉眼对不上时才怀疑 | ① 实例键 `world:`→`member:`→`enemy:`→`story:` 按来源优先级取，`characterId` 只是外观编号不是实例编号（一张图可以有多盏同样的火把）；② 可见查重只数 `visible && !removed && !stageHidden` 的演员，隐藏的那份不算画面重复；③ 接线两个边界：`SceneSnapshotRules.Validate` 末尾（对拍原版快照解析）与 `RestoreSceneActors` 开头（对拍原版舞台解析），报错带边界前缀（「剧情场景快照／剧情舞台演员实例重复：键 → id 列表」）；④ 带作用域引用与计划/差量一起搬：`ActorRef` 四来源、`planScene`（别名归组、可见分组）、`assertScenePlan`（重复／缺失绑定／重复绑定）、`diffSceneActors`（appear/update/remove，只比身份站位朝向显隐，片段与透明度由表现层平滑；基线保插入序）；⑤ 这些纯函数暂无运行时消费（Godot 舞台仍按名字索引、直接铺快照），是后续「同一事件多实例＋节点级检查点」提交层的地基；⑥ 领域测试补 2 条共 25 项断言 |
| 61 | `domain/Story/StoryCamera.cs`、`WorldScene.cs`（`UpdateCamera`／`PanCamera`／`ShowInitialCurtain`） | `story-performance.ts` 的 `cameraDuration`：镜头按距离匀速滚（≤120 像素每帧 12、超过按十分之一，每帧 60ms），`motion:"cut"` 直接 `centerOn`；`story-presenter.begin` 的 `initialCurtain`：入口舞台落在别的图上时先压黑幕，盖住地图重建，剧本第一个 `fade` 接管 | ✗ 镜头每帧硬设到焦点，剧情摇镜是瞬移——内容里 1864 条 `pan` 全被当成 `cut`；✗ 跨图演出开场没有遮挡：正式世界被拆掉重建的那一瞬直接露给玩家 | ① 把公式搬进领域（`StoryCamera.DurationMs`），`PanCamera` 按距离起一段匀速滚动，物理步里推进，`cut` 走 `SnapCamera` 直落；滚动期间剧本 `await` 走完，跳过／自动模式不等（对齐 `wait` 在自动模式直接跳过的既有口径）；换图清掉滚动，免得落地后从旧位置滑过来；② 起演前窥一眼入口节点的第一个 `stage`：和当前图不同就先压黑幕，剧本第一个 `fade` 接过控制权，收尾没人接就撤掉；③ `--cinematiccheck` 锁「240 像素=600 毫秒、两帧只走 13 像素、cut 直落、跨图压黑／同图不压／收尾可撤」，领域侧再锁 8 个公式取值 |
| 62 | `domain/Ui/BuffIconRules.cs`、`Ui/StatusHud.cs`（`PaintIcons`／`BlinkIcons`）、`Content/StatusHudSkin.cs` | `status-hud.ts` 的 `buffIcons`：面板左下角一排状态图标，第一枚骑在面板左缘（x = −size/2）、之后每枚往左 27，只画皮肤表里有图的条目；大面板只收 `buff`，队友面板不过滤；只剩 30 逻辑帧时每 4 帧闪一次（暗相不画、槽位保留） | ✗ 一排图标完全不画——加了攻速/护盾/泉水效果之后，玩家在界面上看不到任何提示，只能靠血蓝条的间接变化猜 | ① 皮肤补 `buffIcons`（边长 24、间距 27、35 张图）；② 位置与闪烁做成 `BuffIconRules`（纯函数，可单测）；③ HUD 按需建图标节点挂在面板下（负坐标在面板左外侧，面板缩放时跟着缩），贴图与位置只在组合变化时重设，剩余时长每帧写；④ `--buffcheck` 锁「无条件下无图标、两个增益往左排、状态不上大面板、队友面板画状态、清条件后收起」，领域侧锁位置/剩余帧/闪烁相位与皮肤解析 |
| 63 | `World/NavigationWorld.cs`（`NavigationPlacement`／`CanPlaceAll`／`CanSettleAll`／`EvictionsFor`）、`WorldScene.cs`（`SettleLanding`／`EvictPlayerFrom`／`OverlapsBoxes`）、`StoryStage.cs`（`Settle`） | `movement-world.placeAll`：`evictionsFor` 让被权威落位压住的角色就近让开（主角列在 `displaceable` 里），`canSettleAll` 只校验位置真变了的落位（内容实体保持原位时豁免），队伍单位要过整盒 + 脚点两道关 | ✗ 剧情 `place` 把人摆到主角脚下时两人直接重叠，主角站在原地、NPC 从他身体里长出来；✗ 内容坐标压在阻挡格上时人也照摆，卡在墙里；✗ 舞台两名演员被摆到同一点时直接叠在一起 | ① 领域补 `NavigationPlacement`（带位置／显隐的落位替身）与 `CanPlaceAll`／`CanSettleAll`／`EvictionsFor`，`CanPlace`／`CanPlaceBody`／`Nearest*` 都接受替身表，身份按 `Key`（节点按引用、主角战斗 id 按值）比对；② 世界侧 `PlaceStoryActor` 按原版次序落位：先摆到内容坐标 → 被压住的主角就近让开 → 自己站不住再修正 → 挪过之后再挤一次；`TeleportPlayer` 的落点若已站着人就近让开（伙伴不参与，它们本就贴着主角站）；③ 舞台 `world:place`／`appear` 落位时只看演员之间是否重叠，重叠就让后摆的那位挪开（地形那关不补，免得贴墙站位被挪走）；④ `--placementcheck` 锁「主角让位且权威位不动、阻挡格落点被修正、舞台后摆者让开」，领域侧 3 条用例锁挤开／豁免／整组校验 |

补记（同日）：选项面板的提示文字也有同一问题——BBCode 写进了普通 `Label`，会把「[color=…]」原样显示；已一并改为 `RichTextLabel`。

新增回归：`tests/godot-migration-selfcheck.test.ts`（4 项，全部与原版对拍）、`godot/tests/Program.cs`（跳过语义 2 项）。

补记（同日）：**剧情跳过**此前整体缺失，本轮按原版三层语义补齐——单句立即翻过（`DialogueBox.Skip`）、后续对白整句略过且表现等待只结束当前一次（`StoryDirector.Skipping` + `StoryClock`）、选项处自动解除（`BeginChoice`）。无头验证 `--story event-413 --skipstory`：704 项演出在 634 ms 内走完，舞台正常释放。

| 64 | `Rendering/ScreenBlend.cs`（新）、`Rendering/BlendMaterials.cs`、`Rendering/StatusColorMaterial.cs`、`WorldScene.cs`（`BlendTier`／`MaterialTier`／`--colorcheck`） | `blend-modes.ts` 把 `screen` 映射到 `Phaser.BlendModes.SCREEN`，是硬件混合方程 `1−(1−背景)(1−源)`：亮区压得住，不会像加法那样糊成一片白 | ✗ `screen` 一律画成加法叠加——内容里 **759 处**用它（火把／路灯的光晕层、技能特效最多），火把中心与技能闪光成片过曝 | ① 新增 `ScreenBlend`：一段 `canvas_item` 着色器读 `hint_screen_texture`，按原版公式算完再与背景按源 alpha 插值（源透明处结果等于背景，视觉上原样透出），输出 alpha 固定 1；② `BlendMaterials.For("screen")` 与增益着色材质（`StatusColorMaterial`，保留颜色矩阵再滤色）都改走它，着色器共享一份；③ 自检侧把「屏幕」单列一档（`BlendTier`／`MaterialTier` 3）并让 `--colorcheck` 认得这份材质；④ A/B 实测火把区域平均亮度 R 188→175、峰值 233→218（不再过曝），`--layercheck`／`--colorcheck` 全过 |
| 65 | `domain/Ui/NameBannerRules.cs`（新）、`Ui/NameBanner.cs` | 原版 `name-banner.ts` 那块半透明底衬恒为 `min(480, 视口宽×0.6) × 34`，短地名也铺掉半屏 | ✗ 底衬铺满 480 宽、顶边 y=24：和左上角那列 HUD 文字（顶边 y=10、14 号字）在 y 24~32 上叠在一起，地名条像压着状态文字 | ① 底衬改成**贴着文字收窄**：宽 = 文字宽 + 两侧各 16，夹在 [120, 480]，高收到 28 并在名条里垂直居中；② 名条自己的位置与宽度不动，文字仍居中落在同一根竖轴上；③ `--bannercheck` 增断言「短地名底衬不足 480、左边缘右移、水平居中、长名字顶到 480」，领域侧锁宽度夹取与居中偏移。**这是用户指定的偏差**（原版就该更大），与其余修复不同 |

| 66 | `Story/QuestJournal.cs`（回执账）、`SessionState.cs`（`Receipts` + 两个 DTO）、`Session.cs`、`SaveGame.cs`、`SavedGameUpgrades.cs`、`WorldScene.cs`（`quest-popup` 分支／`--receiptcheck`） | `session.receipts`：每次任务结算记一条（任务 + 轮次 → 经验／金币／物品），随存档往返并在恢复时逐条校验；同一轮再结算抛「任务奖励已结算」；剧本里的 `quest-popup(kind=complete)` 用 `rewardReceiptFor(quest.id)` 把奖励列进弹窗 | ✗ 会话根本没有回执账：剧本演的「任务完成」弹窗只画标题，下面的奖励清单一律是空的——内容里 505 条任务、凡是有奖励的都看不见发了什么；✗ 同轮重复结算没有拦截 | ① `QuestJournal` 加回执账（`List` + 键索引保结算顺序），`Apply` 先整批判重再动背包，结算后逐条入账；② `SessionState` 加 `Receipts`（`QuestReceiptState`：quest／cycle／experience／money／items），存档格式 41 → 42，升级步骤只推进版本号（旧档按空账读回，那会儿本来也不列奖励）；③ `RestoreReceipts` 照原版校验：任务要在内容里、「任务 + 轮次」不重复、轮次不超过已完成轮数、数值非负、物品在目录里（目录为空时跳过）；④ 剧本 `quest-popup` 的 `kind=complete` 从会话取最近一轮回执传给弹窗（接取弹窗仍不带）；⑤ `--receiptcheck` 锁「结算入账 → 存档往返后取回同一份 → 同轮不多记账 → 完成弹窗有奖励行」，领域侧 1 条用例锁入账／拒重／最近一条／往返／四条坏档 |

| 67 | `Story/StoryDirector.cs`（`NodeCommitted`）、`WorldScene.cs`（`CanCheckpoint`／`MaybeCapturePendingCheckpoint`／`CompleteNodeCheck`） | 原版 `story-director.commit()` 末尾与 `project()` 之后各调一次 `world.checkpoint()`：死亡回退点随剧情节点往前推，进图那次只是占位（`checkpointPending`，等 `canCheckpoint` 成立再补记） | ✗ 检查点只在地图载入时记一次，`CheckpointStoryWorld()` 写好了却没人调——在剧情遭遇战里挂掉会退回**进图那一刻**，这一段剧情拿到的物品、接的任务、走过的图全丢；✗ 进图那一刻战斗还没就绪，占位检查点本身也可能不是可回退的现场 | ① 导演加 `NodeCommitted` 回调，在「本节点演出播完、命令跑完」时触发一次；② 场景挂 `CheckpointStoryWorld`，另在收尾提交（含切图）之后补记一次；③ 进图只当占位：置 `_checkpointPending`，每帧在「可操控 + 不在演出 + `CanCheckpoint()`」时补记（原版同一条链）；`CanCheckpoint()` 是原版 `canCheckpoint` 的简化版——判倒下／待结算阵亡／在场人都已收招／队伍有人活着，敌人是否 idle 不判（Godot 的 AI 帧会抖，严格照搬会让检查点迟迟记不下来）；④ `--nodecheck`（配 `--story event-18`）锁「演出期间记了 3 次、回退点会话含剧情改动、时间不倒退」，领域侧 1 条用例锁每节点一次且命令已落地 |

| 68 | `SessionState.cs`（`Runtime`）、`Session.cs`（`CaptureStoryRuns`／`ApplyStoryRuns`／`PendingStoryRuns`）、`Story/StoryDirector.cs`（`CaptureRuns`／`RestoreRuns`）、`WorldScene.cs`（接线）、`SaveGame.cs`、`SavedGameUpgrades.cs` | 原版 `story-runtime.ts` 的 runs 表随会话快照往返：实例身份、全局序号、已完成名单、每行游标与 running/waiting/completed；读档后序号接着往上发、`event` 状态的 running／waiting 不会退化成 idle | ✗ Godot 侧 `StoryRunTable.Capture/Restore` 与校验都写好了，却**没有任何调用点**——运行表是纯进程内状态，读档后序号从 1 重发，实例 id 与上次运行撞车，只能靠 `encounterExists` 临时让开 | ① 导演暴露 `CaptureRuns()`／`RestoreRuns()`；② 会话加一根捕获线与一根恢复线（`CaptureStoryRuns`／`ApplyStoryRuns`）——运行表住在导演里、会话不持有它，所以走这两根线而不是直接引用；恢复时若导演还没建出来（读档早于界面装配），先把快照存进 `PendingStoryRuns`，建好导演再消费一次；③ `SessionState.Runtime` 进存档，格式 42 → 43，旧档空表；④ `--nodecheck` 增断言「运行表序号往返不变、已完成名单条数不变」，领域侧 1 条用例锁捕获／交回／未接线暂存／旧档空表 |

| 69 | `Combat/CombatSnapshotValidation.cs`（`ValidateEnemyAi`） | `prepareCombatRestore` 里 `saved.ai` 那一段：敌方行为的状态名必须在五个合法值里、`path` 必须是数组、`accumulator`／`clock`／`nextPathAt`／`lastProgressAt`／`idleElapsed` 必须是非负有限数；友方召唤必须「主人在队伍里、`ownerId` 与召主字段一致、分工与种类对得上（地狱兵→hell-soldier、兽伴→beast）」；上阵成员名下的召唤物挂敌方行为同样拒绝 | ✗ 只校了结构、重复 id 与召唤链，行为状态一笔没看：手改过的档可以带 `NaN` 计时或错位主人一路跑下去，症状是敌人不追人、召唤物原地不动，很难倒查到存档 | ① 新增 `ValidateEnemyAi`：逐条判敌方状态名、路径数组、五个计时非负有限；② 友方召唤按种类推分工，主人／分工对不上就拒；缺行为状态、野生怪带召唤行为、上阵成员名下挂敌方行为三种错配都拒；③ 领域用例扩到 12 条坏档（未知状态／NaN 累加器／负时钟／野生怪带召唤行为／分工不符／主人不在队伍／主人字段不一致／缺行为状态／行为类型相反）＋1 条合法召唤放行；④ `--savecheck`／`--resumecheck`／`--skillcheck` 复跑通过（读档路径不再误拒正常档） |

| 70 | `Rendering/CharacterVisual.cs`（`CarryFrame`） | 原版 `setCharacterClip` 走→走切换时把 `startFrame` 与 `anims.accumulator` 一起接到新动作上：转身接着走，步态不断 | ✗ 只按字段 `_frame` 取模，而循环帧是引擎自己在推的、`_frame` 只在战斗逐帧取画面时才更新——转身会跳回第 0 帧，走路循环当着重播一次 | ① `CarryFrame` 先读画面此刻停在哪一帧（`layers[0].Frame`）与这一帧已过多少（`FrameProgress`），再按新片段帧数取模；待机→行走仍从第 0 帧起；② `--turncheck` 只推画面、不动 `_frame`，锁「走南第 3 帧／帧内 0.60 → 走东仍是第 3 帧／0.60」（旧实现实测跳回第 0 帧，自检会红） |
| 71 | `scripts/Ui/ChoiceBox.cs`、`domain/Ui/ChoiceGeometry.cs`（新） | `layoutChoicePanel` 的面板总是从底边 y=620 往上长，顶边最多到 y=20（最高 600）；放不下时从选项列表视口里扣，最少留一行 | ✗ 面板按内容居中生长，列表只做「最多半屏」的封顶：提示语行数一多，整个面板会顶到屏幕上方外面去 | ① 新增 `ChoiceGeometry`（底边 620／顶边 20／面板高／列表视口／居中夹取）；② `FitViewport` 先按内容全放，量出自然高度，超界就把差额从列表视口里扣；③ `Recenter` 的顶边夹进 `[20, 620-高]`；④ 领域侧 3 组用例锁高度、视口与居中夹取 |
| 72 | `WorldScene.cs`（`SuspendPartyActions`／`SettleFriendlyUnitsAroundHero`／`ShouldSettleFriendly`） | `world-combat.suspendPartyActions` 在演出接管时取消队伍控制器、清临时状态、停移动；`settleFriendlyUnitsAroundHero` 在交还操作权后把掉队佣兵与友方召唤物收拢到主角身边（离主角 >64 像素或站位已不成立才动） | ✗ 演出只冻结、不挂起：收尾后伙伴还带着上一条追敌路径往外跑；剧情把人丢在远处也不会拉回来，只能等 PartyAi 自己掉队收拢 | ① 演出开始处调 `SuspendPartyActions`（主角不动：演出期他的走位归导演）；② 收尾提交后调 `SettleFriendlyUnitsAroundHero`，逐单位判「AI 空闲、没有目标、离得远或站不住」；③ `--settlecheck` 锁「170px 外 → 收拢后 23px」且第二遍不再挪动 |
| 73 | `domain/Ui/InstantMessage.cs`（新）、`WorldScene.cs`（`TickHudNotice`／`instant-message` 分支） | `INSTANTMSG_Draw`：水平居中、纵向三成屏高、字号 24、活 30 个逻辑帧，最后四帧按 75／50／25 台阶淡出；对白／选项／弹窗期间不画 | ✗ 提示条钉在屏幕下方、固定 2.5 秒全不透明后突然消失；剧情里的 `instant-message` 还被当成对话框，要按一下才走 | ① 新增 `InstantMessages`（寿命 1800ms／落点／台阶透明度）；② 提示条改成左上锚点 + 每帧按落点摆，透明度由剩余帧数算，被界面挡住时不画但计时照走；③ 剧情 `instant-message` 改走屏幕提示（不再弹对白框）；连着几条时等上一条放完再上新的，不丢句子；④ `--noticecheck` 锁落点 (480,192)、30 帧、末段 1／0.75／0.5／0.25／收起 |
| 74 | `domain/Ui/ControlLayout.cs`（`Load`） | `ControlLayoutPreferences` 读档时任一条不合法（id 不认识、坐标越界）就**整份弃用**，不做逐条挑拣 | ✗ 逐条过滤：坏掉一条，其余几条照样生效——摇杆在默认位、普攻跑到别处，比全默认更难用，也像存档坏了 | ① `Load` 先整体校验，任一条不过就整份不采用；② 领域侧 4 组用例锁合法读回、越界、陌生 id、版本不符 |
| 75 | `scripts/Scenes/StoryStage.cs`（`BindAlias`）、`domain/Story/ScenePlan.cs` | `bind` 让一名演员只归一个别名：先摘同名别名，再检查有没有别的别名占着这个实例，占着就抛「剧情演员重复绑定」 | ✗ `_aliases[alias] = key` 直接覆盖，两个别名可以同时指向同一台演员——后者的走位／显隐会作用到前者身上，而且悄无声息 | ① 绑之前查占用，冲突就不绑并留一条 `PushWarning`（内容是死的，让整幕停在错字上不值得，但错必须看得见）；② 去重与绑定校验沿用已有的 `ScenePlans.Assert`／`ActorCensus.AssertUnique` |

| 76 | `Rendering/PickupMessages.cs`（新）、`domain/Ui/PickupMessageRules.cs`（新）、`WorldScene.cs`（接线） | `rendering/pickup-messages.ts`：每次拾取在收集者头顶飘一行——物品名按稀有度着色（1~4 号绿／蓝／黄／紫，0 号基础色），金币拆金／银／铜三档各带面额图标；相邻两条错开 120ms、行距 12px、同人多条领最低空行；原地停 1440ms 后用 960ms 上飘 16px 再移除；等待 + 在演合计上限 32；收集者靠视野右缘不足 100px 时整条翻到左侧；演出接管期间冻结（计时停走、画面藏起） | ✗ 完全没迁：原版按「引擎替代」记成左上角汇总行——飘字里「稀有度着色」是战利品观感的一半，掉落品质一眼可辨这件事丢了 | ① 新增 `PickupMessageRules`（节奏／几何／颜色全部落成纯函数）与 `PickupMessages` 渲染节点（挂地图根下、随图销毁，文字按 1/镜头缩放收缩）；② 入队挂在 `CollectGroundLoot`：金币总飘，物品只飘非拾取型（魔力宝石走各自结算，与原版同口径）；③ 左上角汇总行保留（用户要求加的，报告注明）；④ `--pickupcheck` 锁首条落点／行距／上飘／上限 32／2.4s 收摊，领域侧 1 组用例锁节奏、行位、翻面与颜色 |

| 77 | （编号留空） | `effect-colors.ts` 的 `backdrop` 层读屏着色器 | 曾实现 `BackdropBlend` 读屏滤镜链（9981367），实测暴击时拖出错乱贴图，随 a8debf9 整体撤回；backdrop 层退回加法近似（与参考实现同口径，见 #80 的 screen 折中）。编号不复用，便于历史提交回溯 |
| 78 | `Rendering/GroundLootView.cs`（飞行特效）、`WorldScene.cs`（`GroundLoot.Advance` 接线、`--flightcheck`）、`Rendering/EffectSprite.cs`（`StartAt`） | 原版每帧 `store.advance(map, stepDelta)` 推进飞行倒计时（world-scene.ts:1712）；飞行中的宝石播 `pickup.hitDrop` 的方向片段，按已飞时长对到起始帧，落地由 revision 推动换成地面小图；接管期间冻结 | ✗ **`GroundLoot.Advance` 写好了却没有任何调用点**——飞行中的宝石永远悬在飞行态，`CollectNearby` 只收落地掉落，所以打出来的宝石**永远捡不起来**（只能等读档或换图丢掉）；飞行段也完全不画 | ① 每帧 `Advance` 接进可操控分支；② `GroundLootView` 补飞行形态：`EffectSprite`（不自动销毁，由差量换掉）按 `已飞时长×帧率` 对起始帧，形态变化（飞行↔落地）先销毁再重画；`SetPaused` 冻结飞行动画；③ 新自检 `--flightcheck` 锁飞行特效、冻结开关与落地换小图 |\n
| 79 | `scripts/Scenes/WorldScene.cs`（`ResetCombatRuntimeForRestore`、`--defeatcheck`）、`tests/Program.cs` 无改动 | 战斗运行时的重建边界 | 读档／回检查点后按攻击键没反应：运行时整份 `Dispose` 重建，控制器表被清空，但主角控制器与托管 AI 还挂在旧那份上，`EnsurePlayerCombat` 见字段非空就早退——新运行时里没有 player，请求直接 no-target | ① 重建时把 `_playerCombat`／`_playerAttack`／`_heroAi` 一起作废，由建图末尾重新装配登记，并按回退后的装备重算普攻规则；② `--defeatcheck` 加两条探针（复活圣文后、返回检查点后各起一次普攻），且先摆一只靶子——没有靶子时「找不到目标」与「控制器没登记」都是 no-target，分不出来；探针用完撤掉临时靶子，否则下一次建图释放地图层会让旧引用撞 `ObjectDisposedException`（这条也顺手暴露了自检自身的坑） |
| 80 | `scripts/Rendering/BlendMaterials.cs`、`EffectSprite.cs`、`ScreenBlend.cs`、`Scenes/WorldScene.cs`（`--layercheck`） | `blend-modes.ts` 的 screen 在「一次性精灵」上的画法 | 被怪打的时候，主角和身边的阻挡物会「缺一块」（一块直角矩形被刷成空白）。挥击弧光／命中冲击这类特效的 screen 层挂着读屏着色器，而读屏要的屏幕拷贝在每几下就新建销毁的精灵上不稳，拿到残缺的一份就把精灵整块矩形盖到画面上——#77 在 backdrop 滤镜链上踩过同一个坑 | ① `BlendMaterials.For` 增加 `transient` 参数：一次性特效的 screen 退回加法近似，常驻图层（人物、火把光晕、景物）继续读屏；② `EffectSprite` 一律按 `transient` 取材质；③ `ScreenBlend` 对全透明片元 `discard`（精灵边框常常整片透明，写上去只会盖住拷贝出错的范围）；④ `--layercheck` 断言 sword-swing 的 screen 层是加法近似、不是读屏着色器 |
| 81 | `scripts/Scenes/WorldScene.cs`（`SpawnMapEnemy`／`PlaceOnMap`／`ClampToMap`／`StepInside`／`TakenSpot`、`--encounterplay` 的 `--encountershot`） | 刷怪点落位（原版 `world-enemies.ts` 直接按坐标立怪，没有边界处理） | 营地的哥布林遭遇战（`event-37`）开打后**一只怪都没有**：四个生成点写在 x=504～568，而营地图只有 400×480，怪被立到地图右侧外面，玩家既看不见也走不到，剧本永远等不到「清场」 | ① `SpawnMapEnemy` 的落点先过 `PlaceOnMap`：越界坐标夹回图内（留 16 像素边），再交给 `LootLanding` 找最近可站格，同一侧折回来的点朝图心退一格避免叠在一起；界内坐标照原版口径原样使用，不做二道加工；② `--encounterplay` 配 `--encountershot`：遭遇怪上场后停 20 帧、打印场上每只怪的位置与可见性再截图，用来分清「没立起来」和「没画出来」；③ 验证：`--map shadow-camp --encounterplay event-37` 从 0 只可见变成 4 只在营地右上角上场并清场续播通过，`event-86`（屋内三只 y=296 越界到 256 高的图外）同样折回，`--encountercheck` 与域测试 324 项不回归 |
| 82 | `scripts/Scenes/WorldScene.cs`（`SettleFinishedEncounters`、`ResolveStoryEncounter`、`--encounterrecover`、`--encounterplay` 的进图等待） | `world-enemies.ts` 的 `completedStoryEncounters` 与 `story-runtime.encounterResult` | 影子丛林2（shadow-forest-east）的 `event-13` 遭遇战「一只怪都没有」：存档里这场遭遇停在 `active`，三只怪却全是 `deadPermanently`——怪打完了、结果没写回，名册每次进图仍按 `active` 把它们算成「在场」，而 `CanSpawnEnemy` 又因永久死亡拒绝生成，于是场上永远是空的，剧情也再没有机会往下走 | ① 新增 `SettleFinishedEncounters`（接在 `RebuildMapEnemies` 末尾）：进图时若本图有 `active` 遭遇、生成点全部已倒下且不是被剧情接走，直接补记 `won`（正在等的这一场交给 `UpdateStoryEncounter` 续播，不在这里静默收尾）；② `ResolveStoryEncounter` 在导演已经不在等待（等待期间被别的剧本 `Start` 顶掉、读档没续上游标）时，把结果直接写进剧情世界，不再让状态悬在 `active`；③ `--encounterplay` 先等进图事件演完再起目标剧本（影子丛林2 一进图就演 `event-14`，否则 `PlayStory` 被拒、探针永远等不到遭遇）；④ 新自检 `--encounterrecover`：造一场「三只全灭、结果没写回」的遭遇再重建地图，断言 `active → won`、名册不再列点、场上 0 只 |
| 83 | `scripts/Scenes/WorldScene.cs`（`PlayStory` 的遭遇等待闸门、`_encounterDeferredStory`、`FinishStory`、`--encounterplay --encounterdefer`） | 原版 `story-runtime.ts` 的 run 表：等待中的 run 与别的 run 并存，遭遇的 `pending` 不会被顶掉 | 遭遇战等待期间任何触发器都能起新剧本——`StoryDirector.Start` 一开头就把 `_pendingEncounter` 清空，这场遭遇之后就算打赢也交不回结果分支，于是停在 `active`、怪全躺下、场上再也刷不出来（#82 的病根） | ① `PlayStory` 在 `_waitingEncounter` 非空时不再启动，把剧本记进 `_encounterDeferredStory`；② `FinishStory` 收尾后（结果分支已演完）把它接上；③ `--encounterplay --encounterdefer`：在等待期硬起 `event-14`，断言被暂缓且遭遇仍是 `active`，结算后断言暂缓已续上 |
| 84 | `scripts/Scenes/WorldScene.cs`（`RemoveStoryActor`／`ToggleStoryEntity` 的 `ForgetMapActor`、`CaptureSceneSnapshot`、`CheckpointStoryWorld`、`--actorremovecheck`、`--encounterplay a,b`） | `story-scene.ts` 撤人后世界快照只记还在场的演员 | **影子丛林2 的遭遇战从来没开打过**：实机日志里 `event-13` 在巨石那批 `world-object` 之后抛 `ObjectDisposedException: ActorNode`（`CaptureSceneSnapshot` 读已 `QueueFree` 的节点），`StoryDirector.Next()` 整个抛出去、演出在 69 项处直接收场，`waitEncounter` 一步都没走到——玩家看到的就是「剧本演完了却一只怪都没有」 | ① 撤人（`remove-character`／`show|hide|remove`）时用 `ForgetMapActor` 同步把 `_mapActors` 里的记录摘掉，不再留悬空引用；② `CaptureSceneSnapshot` 兜一层 `GodotObject.IsInstanceValid`，失效的顺手剔除；③ `CheckpointStoryWorld` 包 try/catch：回退点记不下来只记警告，不能把正在演的剧本掐断；④ `--actorremovecheck` 锁「撤人后快照表 0 残留、记检查点不抛、快照里没有这个人」；⑤ `--encounterplay a,b` 支持串演前面的剧本，复现「前一段留下的人让后一段崩」；⑥ 验证：`--encounterplay event-2,event-13` 三只上场、胜利、续播通过 |
| 85 | `scripts/Scenes/WorldScene.cs`（`PlaceStoryActor` 的 duplicate 分支、`ForgetMapActor`、`FindAllyNode`、`ApplyFlightEvent`） | 同 #84 的「记录表与节点生命周期」一类 | 顺着 #84 往下查，同类悬空引用还有三处：① place 剧情人物时被顶掉的静态副本只从 `_npcs` 删、`_mapActors` 留记录；② 交互目标 `_nearNpc` 指向被撤下的人时下一次交互会去摸已释放节点；③ 伙伴节点重建后 `FindAllyNode` 可能返回失效节点；④ 飞行特效有「播完自毁」的一档，`FlightStepEvent` 仍会写它的 `Position` | ① duplicate 分支补 `ForgetMapActor`；② `ForgetMapActor` 顺手清 `_nearNpc`；③ `FindAllyNode` 过滤 `IsInstanceValid`；④ `FlightStepEvent` 先判有效再写坐标。验证：`--actorremovecheck`、`--allycheck`、`--savecheck`、`--resumecheck`、`--interactcheck`、`--placementcheck`、`--triggercheck`、`--defercheck`、`--nearcheck`、`--objectcheck` 全通过 |
| 86 | `scripts/Scenes/WorldScene.cs`（`SpawnFlightVisual`、`ApplyFlightEvent`、`--flighteffectcheck`） | `combat-presenter.ts` 的 `renderFlight`：`event.directional ? 'heading-<角度>' : 'default'`，每步 `setEffectClip` 换朝向 | 游侠与巫术师**平 A 一点特效都没有**：这两个职业没有挥击（`swings` 为空），普攻特效是弹道（`arrow`／`magic-bolt`），而这两套素材只有 `heading-0/23/45/…` 角度键、四向一个都没有；`SpawnFlightVisual` 却把角度折成 south/east/… 再去取片段，取不到就返回 null，整支箭／法术弹都不画 | ① 定向弹道按 `heading-<角度>` 取片段、非定向用 `default`（与原版同口径）；② `FlightStepEvent` 按新角度换片段（原版 `setEffectClip`），转向与追踪时朝向跟着变；③ `above-characters` 的弹道走「压在人物之上」层，其余按 `y+1` 排深；④ `--flighteffectcheck` 逐个职业验：近战看挥击片段、远程看 `heading-45` 能否生成 |
| 87 | `scripts/Scenes/WorldScene.cs`（`EquipmentAttack`／`CostumeRecipeFor`／`SelectBasicAttack`／`ResolveMemberAttack`／`ProjectMemberEquipment`／`ProjectPlayerEquipment` 的次序、`--basicvariantcheck`） | `world-combat.selectBasicAttack`（对**每名成员**都装）、`combat-assets.equipmentAttackFor(wardrobe, items, hero, actor, memberId)`、`world-combat.updateEquipment(id)` | 原版普攻的动作不止一套：按手里武器分 31 组（空手／匕首／长剑／斧／锤／双手／法杖／法球／弓／弩，动作片段 5～12 帧、周期 8～13 帧、挥击或弹道各不相同），另有两套变体——双持时左右手各一击（16 组 `dualWieldAttacks`，`strikes` 两帧）、战栗的狂气时换狂气动作（27 组 `frenzyAttacks`，`swingOrder: after-strike`）。早期版本里**伙伴**这三样都没接：普攻按职业绑定解析，换武器不换动作、不换特效，双持与狂气也只对主角生效 | ① `EquipmentAttack`／`CostumeRecipeFor` 加成员参数，伙伴按**自己的装备与自己的职业**取普攻（原版 `equipmentAttack(actor, id)`），解析失败才退回职业绑定；② `SelectBasicAttack(memberId, classId, normal)` 抽成主角与伙伴共用，`PartyWorldPort` 接上 `SelectBasicAttack`，双持与狂气对伙伴同样生效；③ `ProjectMemberEquipment`：伙伴装备签名变了就重算普攻、更新狂气记忆、撤动作换新规则（原版逐成员调 `updateEquipment(id)`）；④ `ProjectPlayerEquipment` 改成「先合成外观再重算普攻」——帧序列是按这组武器的动作片段展开的，顺序反了会拿旧动作的帧数切新动作，换武器后动画尾巴卡在最后一帧；⑤ `--basicvariantcheck`：按当前职业把 31 组武器逐组装上，核对配方、动作片段、挥击／弹道特效、双持两击（主手/副手）、狂气 `after-strike`，六个职业全过 |

| 88 | `scripts/Scenes/WorldScene.cs`（`--attackanimcheck`） | `combat-presenter.ts` 的 `playCharacterSequence`／`showIdlePose`：每击按 `attackSequence` 从第 0 帧重播 | 核实「连续平A 每一下的动作应该不一样」：内容里每组武器只有**一套**攻击动作（`attack-<朝向>`，姿态 8～12 帧），`wardrobe.attacks` 只换节奏与特效、不换动作；`dual-*`／`frenzy-*` 是双持与狂气两套**变体**，各自有独立条件（副手出手率／狂气率），不是连击的第二段。实测连打 20 击，每击都是 `attack-<朝向>` 帧 0..7 再改画待机尾帧，画面完全一致——与参考实现同口径 | 新增 `--attackanimcheck`：站定连打并在每个逻辑帧采样人物当前的动画名与帧号，逐击打出「播了哪些帧」并断言三点——动作名只能是这套普攻的片段（尾帧允许 `idle-<朝向>`）、每击至少画到 3 个动作帧（不是定帧）、帧号单调不回退；同时打印「每击画面一致」这一事实。真实内容下 20 击全一致、退出码 0 |
| 89 | `scripts/Scenes/WorldScene.cs`（`BeginFrenzyCheck`、`BeginAttackAnimCheck` 的诊断行）、`domain/Character/SkillProgression.cs`（`DebugInstallLevels`） | `world-combat.ts` 的 `selectBasicAttack` 狂气分支（`frenzyAttackChance` → 换成 `frenzy-*` 动作、`targeting.target='area'` 范围结算）；`libgame.so` 的 `CHAR_MakeDefaultAttack`（按武器姿态查一条 action 写进 `+0x264`） | 用户指出「原版普攻动作会变换，比如狂战士」。查证结果是**两条独立机制**，都在内容里、也都已接线：① **战栗的狂气**（狂战士 50 级被动，`insanity-thrills.passiveUnits` 给 `frenzyAttackChance` 170→370‰）：掷中的那一击整套换成 `frenzy-two-handed` 等狂气动作，并按 `targeting: area / 32px / octagonal-grid` 同时打周围的敌人；② **双持**（`twin-blade`／`storm-of-frenzy` 给 `offhandAttackChance`）：一周期两击、动作换成 `dual-attack`／`dual-quick-attack`。素材层与引擎层都没有「连击第二套动作」：每个角色每朝向只有一条 `attack`，`CHAR_MakeDefaultAttack` 也只是按姿态取一条 action、无计数或轮换 | ① `--attackanimcheck` 增诊断行：打印狂气率、副手率、当前姿态、这套装备有没有狂气／双持动作、狂气被动等级——「为什么不换动作」一眼可见（新号实测狂气 0‰）；② 新增 `--frenzycheck`：把狂气被动铺到 5 级（310‰）后站定连打，统计每击出现的动画名，断言确实换过 `frenzy-*` 且片段与当前朝向一致。实测 `--classselect warrior --classstart --frenzycheck`：67 击里 14 击换成 `frenzy-two-handed-east`，退出码 0 |
| 90 | `scripts/Scenes/WorldScene.cs`（`SelectBasicAttack` 的副手判定、`--dualcheck`、`--attackshot`） | `bag.ts` 的 `rule.dualWield`＋`dualWieldClasses`（`slots.push('off-hand')`）；`combat-action-dispatcher.ts` 的普攻挥击派发 | 用户给出原版录屏（2 级狂战士），问为什么普攻有两种表现。查证：那是**普通一击**与**左手一击**——副手带武器时按副手出手率（`BaseOffhandAttackChance`：短剑 140‰／长剑 100‰／斧锤 90‰，皮甲 +50‰，再叠被动）把这一击换成 `dual-attack-*`（一周期两击、动作 7 帧、刀光 `dual-blade-swing`）。狂气要 50 级，2 级看不到，所以低等级唯一会变的就是这条。顺带查出一处口径偏差：判断「副手算不算一件武器」原本用 `slot == "main-hand"`，而原版看物品自己的 `dualWield` 标记——双手剑、弓、法杖同样占 main-hand 槽却不能双持 | ① 判定改成 `Equipment.DualWield`；② 新增 `--dualcheck`：把主角换成「长剑＋副手短剑」后站定连打，统计左手一击占比并断言动作是这套装备的 `dual-*` 片段（实测 52 击里 7 击、13%，配置 140‰）；③ 新增 `--attackshot [帧]`：在指定动作帧截图，用来核对挥击刀光（双手剑的 `heavy-swing` 蓝月牙）到底有没有画出来、落在哪一层 |
| 91 | `domain/Combat/CombatController.cs`（连击槽＋`CombatAction.SwingVariant`）、`domain/Combat/CombatActionDispatcher.cs`（普攻挥击按槽取片段）、`scripts/Scenes/WorldScene.cs`（特效钩子＋`--attackcyclecheck`） | `CHAR_SetAction`（0x9cd88）的连击槽：连续普攻在动作 5→6→7 间 `(slot+1)%3` 轮换、上次动作不是普攻就归零 | 用户点破：原版不管朝向，挥砍动画只和平 A 次数有关、是个循环。复核导出素材实锤——五套近战挥击特效（`sword-swing`／`heavy-swing`／`dagger-swing`／`dual-blade-swing`／`dual-dagger-swing`）的 east 与 west 两份 PNG 逐字节相同，加 south、north 各一条，每套挥击实际只有**三条不同动画**＝连击槽 0/1/2 的三条模板，提取时把三条模板错标成了四个朝向（原版挥击不随朝向镜像） | ① `CombatController` 记连击槽（连续普攻 `(slot+1)%3`、插技能归零），普攻动作带 `SwingVariant`；② 派发器普攻挥击按 `SwingVariant` 取片段（顺序 east 横斩→south 下斩→north 上斩，与朝向无关；技能等非普攻路径仍按朝向）；③ 新增 `--attackcyclecheck`：站定连打采样每击挥击模板，断言按 east→south→north 循环。实测 `--classselect warrior --classstart --map training-dungeon-two --attackcyclecheck`：7 击依次 east→south→north→east→south→north→east，退出码 0；回归 `--attackanimcheck`／`--frenzycheck`／`--attackcheck`／`--attackrepeatcheck` 与领域测试 324 项全过。已知差异：模板顺序是按素材推的假设；人物动作仍是每组武器一套（模板 2/3 的 i_player.dat 缺口姿态未导出）；怪物三模板规则轮换没接，只轮挥击片段 |
| 92 | `scripts/Rendering/CharacterVisual.cs`（`ApplyClip` 的镜像偏移）、`scripts/Rendering/EffectSprite.cs`（`BuildLayer` 同修） | 原版 `characters.ts` 的 `.setScale(flipped ? -1 : 1, 1)`＋`.setOrigin(originX, originY)`：镜像绕脚点锚点 | 用户实测：狂战士朝右（东）时头顶血蓝条跟人物对不上。根因是 Godot 的 `FlipH` 与原版的负缩放语义不同——`FlipH` 只在帧矩形里翻图、矩形原地不动，镜像后脚点从 `OriginX` 跳到 `1-OriginX`，整个人横移 `(1-2·OriginX)×帧宽`；双手姿态的大剑把合成帧的包围盒撑向一侧（锚点离中心最远），偏移最明显。特效同样中招：23 条 `mirrorX` 特效片段里有 9 条锚点离 0.5 超过 0.1（`dagger-swing/east` 锚点 0.86，偏 30px） | 翻转时把层偏移按「镜像后的锚点」重算（`Offset.X = -(1-OriginX)×帧宽`），与原版绕锚点负缩放视觉等价；`EffectSprite` 同一套修正。实测 `--attackshot 5`（面东连打）前后对比：血蓝条从悬在人物左侧回到头顶正中，剑刃也从指向背后（西）回到随攻击挥向东。回归：领域测试 324 项、`--attackcyclecheck`／`--attackanimcheck`／`--frenzycheck`／`--wardrobecheck`／`--layercheck` 全过 |
| 93 | `domain/Combat/CombatActionDispatcher.cs`（普攻挥击落点）、`scripts/Scenes/WorldScene.cs`（`--attackshot` 加方向参数） | 原版刀光画在攻击方向的那一格（目标头顶），不是施法者脚下 | 用户实测：面朝下平A，三段刀光应都出现在角色下方，但有一段出现在角色右方——普攻挥击特效原来挂在**施法者**脚点，而三段刀光的横向那段（east 弧，89×72、锚点约居中）以施法者为原点就会向角色右旁伸出；原版刀光落在**目标**所在的那一格（此前 `--attackshot` 面东截图恰好目标在右，落点偏差被掩盖） | 挥击特效落点从 `caster.Position` 改为 `target?.Position ?? caster.Position`（有目标落在目标头顶，落空退回原位）；`--attackshot` 加第二参方向（east/west/south/north），把靶子摆到角色任意一边核对落点。实测 `--attackshot 5 south`：刀光落在角色下方的目标区（此前在右旁）；`--attackshot 5 east` 落在右侧目标上不变。回归：领域测试 324 项、`--attackcyclecheck`／`--attackanimcheck`／`--frenzycheck`／`--attackrepeatcheck` 全过 |

## 四、仍然存在的差异

按影响排序。P1 影响状态或流程，P2 是表现或边界。

### P1 · 剧情运行时与触发

1. **剧情运行时（部分实现）**。运行表已立：每次播放有身份、序号、游标与 `running/waiting/completed`（`StoryRunTable`，见第三节 #29），`eventStatus` 能分出「在演」与「等战斗」。已经补上的：阶段提交前的基线与失败整批回滚（见 #30）、中断后从节点续播与遭遇战等待现场恢复（见 #31）。仍然没有的：节点级细粒度检查点。原版 `story-runtime.ts` 维护 runs 表、occurrence 序号、eventStatus、调用栈与 defer；Godot 只有 `_script/_node/_indexInNode` 单游标（`StoryDirector.cs`）。后果：同一事件不能多实例、事件状态条件仍偏进程内。**调度队列／defer（已修）**：演出期间本该派发的触发不再永久丢失——物理步的轮询在演出中整段让位，`_Process` 里的 `CollectDeferredTriggers` 先把候选记进待办，收尾后 `DrainDeferredTriggers` 按当时的世界状态重判补演，且占用／边沿照常记账（不会自循环）；见第三节 #38。
2. **检查点与回滚（阶段提交粒度已修）**。原版节点前取基线、失败整批回滚；Godot 现在在有命令落地时先取会话基线，失败恢复并按回滚后的世界重建地图（见第三节 #30）。**节点级检查点（已补，见 #67）**：每演完一个节点就把死亡回退点推到那里，收尾提交（含切图）之后再记一次；进图那份只当占位，等能操控了补记。中断后从节点续播也已就位（`StoryCursor`，格式 39 起）。
3. **事件完成表（已修）**。`QuestJournal` 的已触发/已完成进存档与检查点（`SessionState.StoryEvents`，格式 39），读档后一次性事件不再重演、`event` 条件照旧成立。原版这份表在运行时快照里，随 `runtime` 一起往返，`story-runtime.ts` 的其余部分（runs 表、occurrence、defer）仍未实现，见第 1 条。
4. **触发判据（near 已修）**。`repeat`（186 条）已生效：一次性事件触发过就不再起，repeat 事件 region/near 走开即放占用、quest/choice/event 按条件边沿（false→true）派发，对应原版 occupiedRegions 与 handled(!repeat && completed)（见 `--triggercheck`）。`near` 改回原版口径：走到那个角色身边（脚底曼哈顿 24 像素，大件机关用矩形间隙兜底），不再按事件落点 96 像素近似（见 `--nearcheck`）。
5. **操控伙伴后位置来源（已修）**。交互、拾取、开箱、泉水、出口、区域/近身触发与点击寻路都改读被控者（原版 `controlledPosition`）；会话位置保持主角——存档与检查点口径不变（原版 checkpoint.capture 读主角），伙伴移动不落账。见 `--controlcheck`。
6. **存档世界载荷（已补）**。`world` 现在与原版同形：除了落点、战斗快照（条件／仇恨／成员／敌人），还带上 `generatedEntities`（本次进图的整份掷骰结果）、`scene`（场景快照）与 `audio`（剧情音轨），格式升到 41（见第三节 #53）。读档时宝箱与泉水不再重掷、剧情摆过的 NPC 回到存档位置与显隐、剧情音乐接着放。仍缺：`scene` 不写 `appearance`（按角色 id 加会话里的外观覆盖重建）与 `visit`（名册在 `world.enemies`、掷骰在 `generatedEntities`）；落到重叠位置时不做 `placeAll` 式挤开；33→34、35→36 升级仍只推版本号。
7. **内容校验器（部分补齐）**。原版 10 个关系校验器已全部搬完：物品技能候选、商店、角色数值表（#34）、剧情物品、伙伴、菜单职业（#41）、剧情立绘覆盖（#41）、换装外观（#46），外加从 `content-relations.ts` 搬来的两半——音频覆盖（#46）与地图／剧情引用（#47）。剧情脚本本身的两层校验也补齐了（#48）：`story-reference-validation`（谁在哪、指到哪张图、任务交付给谁）与 `story-performance-validation`（把 693 段剧本按出口走一遍，核对登场顺序、动作片段、特效音效、对白立绘，并用地形做落位与走位检查）。入口 `--validatecontent`（#44）现在会读 269 张剧情图＋416 张全量图：物品 998／技能 90／商店 18／地图 416／任务 505／剧本 693／伙伴 47／外观 662／音效 170，约 1.9 秒（其中世界与地图形状校验约 0.5 秒），失败以退出码 1 结束。**没有挂到加载路径上**：原版只在构建工具里跑这套（`npm run validate:content`），而战斗包 4.6MB、剧情包 9.5MB 按需加载正是为了不让跑图买单。任务与事件地点（`quest.places`／`event.place`）也补上了（#49）。`shape()` 已全部补齐：世界、416 张地图（#54）、物品／商店／伙伴／职业表（#55）、数值表与四份界面皮肤（#56）、战斗与换装（#57）、剧情目录（#58）都按原版 schema 逐字段校验；唯内嵌的 debugStory 调试现场表不校验（调试工具链不在重写范围）。`--validatecontent` 耗时约 3.0 秒（战斗 4.6MB、换装 4.8MB 与剧情 10MB 的第二次解析约占 1 秒）。

### P1 · 战斗与队伍

8. **移动速度（已修）**。`moveSpeed` 属性、水格减半、`waterImmune` 豁免都按原版公式生效（`MovementSpeedRule`，见第三节 #32），敌人与队伍同一口径。单位之间不碰撞是**原版行为**（`arcade-movement` 的行走只查地形窄足底，不查人物占位），不算差异。GM 倍率随 GM 模式一并不做（公式里那个乘数恒为 1，留了位置但不接入口）；渲染帧插值已补（`physics/common/physics_interpolation` 打开，瞬移处清插帧历史，见第三节 #50）。
9. **队伍资源恢复（已修）**。脉冲参与者改为整支上阵队伍，属性走 `AttributeOf`（装备词条与增益都在内），回血回蓝统一走 `RestoreHealth`/`RestoreMana`，倒下的成员不复活。见 `--recoverycheck`。
10. **召唤物派生属性（核实为等价实现，不是缺口）**：原版把 `summonedStats` 挂在名册的 `PlacedEnemy` 上、属性一律从名册算；Godot 的召唤物不进名册（没有生成点），派生属性由 `EnemyNode.ApplySummonStats` 落在节点上、存档走世界快照的 `summonAttributes`，重建时原样盖回。读取侧（目标窗、血蓝、容量）对没有 `SpawnKey` 的单位全部回退到节点值，所以显示与结算的读数一致。原版名册里那两份 `summonTauntChance`／`summonedBySkill` 在 TS 里也只是存档往返、没有消费方，Godot 未存不影响行为。
11. **读档战斗校验（已补齐）**：结构、召唤链、读档前强制静止（见第三节 #33）与 `enemy-ai` 的行为状态域（状态名、路径数组、五个计时非负有限、友方召唤的主人／分工自洽，见 #69）都按原版逐项校。只剩 `conditions` / `threat` 容器由各自 `RestoreState` 兜底，没有再单独做一遍结构校验。

### P2 · 界面与表现

12. **对白逐字与分页（已修）**：24 ms/2 字的节奏按原版补齐（`TypeProgress`），按键先补全当前页、再翻到下一页，翻完最后一页这句才结束；长句按对话框**实际宽高**切页（原版 `dialoguePages` 的 `DialoguePager`），控制码零宽、页首换行由分页承担、页尾色段结束码留在前页；逐字进度不含换行，与控件的可见字数按原文下标对齐（`TypedToVisibleMap`）。选项面板（已修）：描述单独一块、列表与描述各自滚动，不再顶出屏幕；任务弹窗不是 450×364 九宫格、金币无货币图标；字体从宋体栈改为无衬线栈。**右上角关闭钮与菜单遮罩（已修）**：所有菜单页共用一个叉（960 基准右对齐到 896，`ZIndex=100`），系统页不再自己画——它那套跑在 1024 基准缩放画布上，切页时位置会跳；遮罩也统一成全屏一层（系统页原来那份只盖 960×600，上下各露 20 像素）。见第三节 #36。核实后去掉一条误判：**HUD 并非「写死 960×640」**——项目的逻辑分辨率就是 960×640（`project.godot` 的 viewport + `canvas_items` 拉伸），原版 `size = min(w/800, h/480)` 在同一视口下也是 1.2，两者等价；操控身份也早已通过 `_readControlled` 接上。
13. **多层角色片段（核实为已实现，不是缺口）**：`CharacterVisual` 逐层建 `AnimatedSprite2D`、按 `layer.Blend` 挂材质、偏移与翻转逐层对齐，播完信号只看 `layers[0]`（与原版一致）。`screen` 混合已按原版公式走读屏着色器（见第三节 #64）。仍缺：剧情小地图**不在重写范围**（用户决定不做）；拾取飞行时的打击特效、受击显隐/振动不完整。**演出镜头与开场黑幕（已修）**：镜头按原版 `cameraDuration` 匀速滚（内容里 1864 条 `pan` 原本全被当成 `cut` 瞬移），跨图剧本开场先压黑幕再让剧本 `fade` 接管 —— 见第三节 #61。**状态图标（已修）**：面板左下角那排 buff 图标按 `buffIcons` 段画（只收有图的条目、最后一秒闪），见第三节 #62。**头顶血蓝条（已修）**：主角与队友都按 `status-hud.json` 的 `overhead` 段画在 `headAnchor` 上，见第三节 #37。
14. **音频（部分补齐）**：标题页 BGM、施法（首次单元落地，自带音效不叠）、拾取、用物品、合成、任务弹窗都已接上（见第三节 #35）。**界面选中音（已修）**：原版所有按钮都经 `v.button` 先 emit `UI_EVENTS.select`，由 `main.ts` 的总线统一出声；Godot 把这条总线收成 `PanelGfx.Select()` 一个入口，`Hit` 内部走它，自己 new Button 的四处（选项、阵亡面板、任务确认、跳过钮）也都接上，存档／删档按钮本就经 `SaveRowView` → `Hit`，所以「点了就有声」。见第三节 #39。**背包落格音（已补）**：原版 `dropOnCell` 真的搬成了才响 `itemMove`，Godot 的 `BagPanel` 之前忽略返回值、也不出声；现在抽成 `MoveToCell`，返回真才发（落回原格不算移动，与原版同口径），`--soundcheck` 一并锁住。**核实掉一条误判**：`open`／`move` 在原版 `game-audio.ts` 的类型里声明了，但全仓没有任何调用点——开面板与切页原本就是静音的，不是缺口。
15. **GM／调试工具链不在重写范围**（用户决定不做，2026-11-06）：GM 面板、GM 模式、剧情跳转、动画调试场景与 `content/debug/start.json` 的内容目录校验整体不做，分类表里对应七个文件已经标成「不在范围」（`gm-actions.ts`、`gm-mode.ts`、`phaser/gm-panel.ts`、`story-debug.ts`、`animation-debug-scene.ts`、`catalog-validation.ts`、`story-jump.ts`）。领域里那些被 GM 用到的钩子（调试无敌、技能恒就绪、任务钉住）保留着——战斗与任务逻辑本来就按它们结算，只是没有面板入口，永远走默认值。
16. 小项：背包整理改用不稳定排序；中文数字自然序未迁；`items.classes` 为空时的可穿判定不同；`loot-pity` 缺版本与安全整数校验；`crafting` 提交未包事务；`combat-operation` 的 `multiply` 立即截断。
17. **连打三模板（表现已接，内容未全还原）**：挥击轮换（`CHAR_SetAction` 动作 5→6→7 的连击槽）与刀光落点（画在目标那一格）已按原版接上（#91／#93）；仍未还原的部分——① 模板→片段的顺序（横斩→下斩→上斩）是按素材推的假设；② 人物动作仍是每组武器一套（模板 2/3 的人物动画锁在 `i_player.dat`，pose-4076-4084 等缺口姿态未导出）；③ 怪物的三模板规则轮换（`monster-melee-*-variant-2` 无刀光等）没接，怪与玩家一样只轮挥击片段。详见 PORTING.md「连打的攻击模板」节。

## 五、含义不明或无法直接照搬的部分

| 情形 | 具体情况 | 处理 |
| --- | --- | --- |
| Phaser `screen` 混合 | Godot CanvasItem 没有同名混合模式 | 已用读屏着色器按原版公式实现（第三节 #64）；同一帧里多处 screen 图层读到的是同一份背景快照，重叠处不会互相累加，差别小于原来的 Add 近似 |
| 相机后处理（舞台整体着色） | Phaser 作用于相机；Godot 挂在父 `Node2D` 材质 | 保留矩阵系数，覆盖范围需视觉验收 |
| `structuredClone` 深拷贝 | C# 无同语义内建 | 用 JSON 往返或逐字段克隆；子类型保真度已由快照测试覆盖部分 |
| TS `number`（双精度）与 C# `int` | 属性管线在 C# 是整数；原版 `multiply` 返回未截断乘积 | 保持整数管线，`multiply` 立即截断；当前内容因子为整数，未观察到差异 |
| 可选端口（如 `regroup`、`selectBasicAttack`） | 原版允许宿主不实现；C# 接口为必选 | 保留必选接口，行为差异记在对应文件备注，不改成可空重构 |
| 任务弹窗金币 | 原版是独立一栏 + 货币图标；Godot 弹窗没有图标宿主 | 暂作文本行 `金币: n`，并在此标注 |
| 逐字显示与按可见字分页 | 需要文本测量与可见索引；Godot 用 RichTextLabel 一次渲染 | 未实现，列入 P2 |
| 浏览器存储与资源 URL | localStorage、URL 版本号、图集索引 | 由 `user://` 文件与磁盘路径替代，属平台边界 |

## 六、验证记录

```bash
dotnet build godot/Inotia4.csproj          # 0 错误（13 个可空性警告）
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj   # 320 通过 / 0 失败
npx tsc --noEmit                              # 通过
node tools/test.ts tests/godot-migration-selfcheck.test.ts          # 4 通过 / 0 失败
Godot --headless --path godot -- --story event-413 --skipstory      # 704 项 / 634 ms，舞台已释放
Godot --headless --path godot -- --encounterplay event-13           # 通过：True
Godot --headless --path godot -- --map shadow-forest-east --savecheck  # 通过（场景 8~9 人、摆放 7~8 条；摆放坐标改 +7px、NPC 挪位换朝向后仍铺回原样）
Godot --headless --path godot -- --validatecontent                     # 通过：全部内容形状（含剧情图校验）+ 12 条关系校验，3046 ms
Godot --headless --path godot -- --continue auto --exitcheck           # 40 版旧档升级读档后照常切图
Godot --headless --path godot -- --defeatcheck                         # 回检查点（快照里多了场景）通过
Godot --headless --path godot -- --map shadow-camp --bag --baguse     # 左栏在，符合原版（不带 --map 会在建图前开背包，必崩）
Godot --headless --path godot -- --popupcheck                          # 长描述 267 / 奖励 184，同宽 540
Godot --path godot -- --popupshot cardinal-summons --hold --shot 90    # 窗口模式截图：弹窗 540x198 紧凑
Godot --headless --path godot -- --triggercheck --map leap-gate-district-a474941a  # repeat 事件二次触发，通过（event-74 在这张图）
Godot --headless --path godot -- --controlcheck --map leap-gate-district-a474941a  # 切人后判定读被控者，通过（event-74 在这张图）
Godot --headless --path godot -- --recoverycheck                       # 队伍恢复脉冲覆盖伙伴，通过
Godot --headless --path godot -- --resumecheck                         # 停在遭遇战存档后读档仍停原处，通过
Godot --headless --path godot -- --map shadow-camp --speedcheck        # 岸上 133 / 水里 66，通过
Godot --headless --path godot -- --closecheck                          # 菜单关闭钮出现/生效/让位，通过
Godot --headless --path godot -- --map shadow-camp --pagecheck         # 长句切页/不丢字/不超行，通过
Godot --headless --path godot -- --nearcheck --map goblin-s-lair-3-c6e77244  # 近身 24 像素判定，通过
Godot --headless --path godot -- --map shadow-camp --overheadcheck     # 头顶血蓝条落点/宽度/显隐，通过
Godot --headless --path godot -- --map shadow-camp --soundcheck        # 存档行主钮与删除钮都发 select，通过
Godot --headless --path godot -- --map shadow-camp --portraitcheck     # 对白立绘取图/左右落点/底边 606，通过
Godot --headless --path godot -- --map shadow-camp --cinematiccheck    # 镜头按距离滚、cut 直落、跨图压黑幕，通过
Godot --headless --path godot -- --map shadow-camp --buffcheck         # 状态图标位置/过滤/清条件收起，通过
Godot --headless --path godot -- --map shadow-camp --placementcheck    # 主角让位/非法落点修正/舞台挤开，通过
Godot --headless --path godot -- --defercheck --map leap-gate-district-a474941a  # 演出期间排队、收尾补演一次，通过
Godot --headless --path godot -- --map shadow-camp --bannercheck       # 地名条：四段透明度 + 底衬 158×28 收窄居中（长名 480），通过
Godot --headless --path godot -- --map shadow-camp --receiptcheck      # 结算入账/存档往返取回/同轮不多记账/完成弹窗有奖励行，通过
Godot --headless --path godot -- --map shadow-camp --story event-18 --nodecheck  # 3 次检查点 + 运行表序号 1→往返后 1，通过
Godot --headless --path godot -- --map shadow-camp --layercheck        # 逐层混合档（normal/add/mul/screen）、帧号同步，通过
Godot --headless --path godot -- --map shadow-camp --colorcheck        # 增益着色矩阵与闪白，screen 层回读屏材质不算残留，通过
Godot --headless --path godot -- --map shadow-camp --turncheck        # 走→走接上帧号与帧内进度、待机→行走从 0 起，通过
Godot --headless --path godot -- --map shadow-camp --noticecheck      # 提示条落点 (480,192)、30 帧、末段 1/0.75/0.5/0.25/收起，通过
Godot --headless --path godot -- --map shadow-camp --settlecheck      # 170px 外 → 收拢后 23px，第二遍不再挪动，通过
Godot --headless --path godot -- --map shadow-camp --pickupcheck      # 飘字落点/行距/上飘/上限 32/2.4s 收摊，通过
Godot --headless --path godot -- --map shadow-camp --flightcheck      # 宝石飞行特效/冻结/落地换地面小图，通过
Godot --headless --path godot -- --map leap-gate-district-a474941a --controlcheck  # 伙伴拾取+进区触发（必须配 event-74 所在地图），通过
Godot --headless --path godot -- --map shadow-camp --interpcheck      # 瞬移后画面与会话位置一致（落点被就地让开 17.89px 属正常让位），通过

补记（同日）：**移动碰撞口径**与原版不一致——原版 `arcade-movement.update` 只有单步
超过半个碰撞盒才查整盒，平时走 `TERRAIN_RADIUS=4` 的窄足底（`navigation-world.ts`
明确写了「行走、寻路和普通摆放继续走窄足底口径」），实现一律用整盒，导致一格高的
通道必须把 16×16 的身体精确对齐到格心，摇杆推过去永远差一点，而点击寻路因为航点
在格心反而过得去。已按原版分派，并把位移切成 ≤3 像素的小步。
```

未做：浏览器/游戏窗口实机验收、Android 真机、跨引擎存档互读。

## 七、复现与维护

- 逐文件清单的数据源在本报告第二节；新增或改名源文件时同步更新对应行。
- 本报告只覆盖 `src/`；`public/content/` 与素材的消费关系沿用旧审计，不在本次逐文件表内。
- `godot/REWRITE_AUDIT.json` 是上一轮（2026-11-01）的快照，部分结论已被后续提交与本轮修复覆盖；以本报告为准。
