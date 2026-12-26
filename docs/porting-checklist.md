# 艾诺迪亚 4 · 1.2.9 cat 包移植清单

建议先修**技能冷却、黑暗奇袭、经验入账、封印盒概率**。这四处都有能复算的差异，且会改变现有存档继续游玩时的结果。地图、职业和任务已有大量内容，适合按下面的规则差异逐项补齐。

本表对照指定的 `艾诺迪亚4_1.2.9_cat.apk` 和 Godot 提交 `b43eedc`。核对时间为 2026-12-26 至 27 日。[原包核对记录](../inotia4/docs/CAT_129_AUDIT.md) 列出文件指纹、函数地址、表号和样例。优先级是建议排期，勾选表示已通过该项验收。本次只做核对，未改玩法。

| 分组 | 数量 | 处理建议 |
|---|---:|---|
| P0 | 4 | 先修现有功能中会改变战斗与奖励的偏差 |
| P1 | 12 | 补规则和界面入口，涉及收费、限制或旧档时先确认产品取舍 |
| P2 | 5 | 补地图信息、环境表现和学习引导 |
| 待核实 | 4 | 先找触发证据或确认素材对应关系，暂不计入以上 21 项 |

## P0 先修这四项

- [ ] **01 · 三种被动触发后真正清除技能冷却**　部分实现。[原包 E1](../inotia4/docs/CAT_129_AUDIT.md#e1-战斗与动作)

  [SkillReactions.cs](../godot/domain/Combat/SkillReactions.cs) 能为完美配合、战斗本能、不屈意志生成重置指令。[WorldScene.Hits.cs](../godot/scripts/Scenes/WorldScene.Hits.cs) 的 `ApplyReactionCommand` 收到后直接丢弃。[CombatController.cs](../godot/domain/Combat/CombatController.cs) 已有只清冷却的 `ResetSkillCooldowns`。

  **验收**　让两名队员各有一个技能在冷却。分别强制触发三种反应和一次未触发，核对受益者、另一名队员、快捷键冷却扇形和正在播放的动作。[ReactionsTests.cs](../godot/tests/Cases/ReactionsTests.cs) 现有测试只核对发出的指令，还要测场景执行结果。

- [ ] **02 · 黑暗奇袭不能跳进走不到的封闭区域**　部分实现。[原包 E1](../inotia4/docs/CAT_129_AUDIT.md#e1-战斗与动作)

  [玩家战斗接口](../godot/scripts/Scenes/PlayerCombatPort.cs) 的可达性检查转给 [CanPlayerReach](../godot/scripts/Scenes/WorldScene.Movement.cs)，当前固定返回空值。[战斗控制器](../godot/domain/Combat/CombatController.cs) 会把它当作可以到达。原包还要查通路。

  **验收**　目标背后有空地但四周封闭时改选可达方向。所有候选都不可达时不传送、不结算该次攻击伤害。补 [CombatConditionsTests.cs](../godot/tests/Cases/CombatConditionsTests.cs) 和带实际阻挡格的场景用例。

- [ ] **03 · 区分击杀经验、交任务经验和候补结算**　部分实现。[原包 E2](../inotia4/docs/CAT_129_AUDIT.md#e2-经验与佣兵)

  [击杀](../godot/scripts/Scenes/WorldScene.Loot.cs) 经 [PartyRoster.AddExperience](../godot/domain/Party/PartyRoster.cs) 给符合条件的在场者与候补直接加经验。[交任务](../godot/domain/Story/QuestJournal.cs) 经 [Session.GrantReward](../godot/domain/Session.cs) 只给主角。原包先区分来源和成员资格，再在角色入账时减半。候补还有待领记录。**别全局改低怪物数据或升级门槛**，553 个敌人的两项基础数值和 104 个升级门槛已逐行核过。

  **验收**　无加成、同级单人打 1 级蝙蝠，主角实收应为 530，当前 1,060。交「刺杀格里普顿伯爵」应给主角和符合条件的同级上阵伙伴各 745，当前分别为 1,490 和 0。另测奇数舍入、低级伙伴击杀加成、倒地、伙伴不得超过主角、候补跨存档只领取一次。更新 [PartyTests.cs](../godot/tests/Cases/PartyTests.cs) 里候补即时入账的旧预期。

- [ ] **04 · 三种封印盒按权重抽奖励**　部分实现。[原包 E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成)

  [ItemReward](../godot/domain/Content/ItemCatalog.cs) 只存道具和数量，[Bag.PickReward](../godot/domain/Character/Bag.cs) 等概率选择。项链盒首项「生命之真理」当前为 10%，原包为 **2%**。为项链、铠甲、武器盒的 10、24、52 个候选保留顺序与权重，别影响同用此方法的解封道具。

  **验收**　每组权重和均为 1,000。项链盒掷点 19 取首项、20 取第二项、999 取末项。使用一次只扣一个盒子。补 [BagTests.cs](../godot/tests/Cases/BagTests.cs) 与 [内容校验](../godot/tests/Cases/ContentValidationTests.cs)。

## P1 补齐规则与操作入口

### 队伍和物品

- [ ] **05 · 佣兵名册按格解锁**。[PartyRoster.cs](../godot/domain/Party/PartyRoster.cs) 定义 18 格，未区分锁定与可用。[原包 E2、E5](../inotia4/docs/CAT_129_AUDIT.md#e2-经验与佣兵) 开局可用 6 格，每次花 20,000 铜开一格。验第七人、余额 19,999/20,000、重复点击和旧档超过六人时原成员仍在。
- [ ] **06 · 佣兵升级补品质属性**。[CompanionProgression.cs](../godot/domain/Party/CompanionProgression.cs) 有招募时的属性生成，[伙伴升级](../godot/domain/Party/PartyRoster.cs) 未见 [原包 E2](../inotia4/docs/CAT_129_AUDIT.md#e2-经验与佣兵) 的分档修正。分别测普通与稀有佣兵升至 26、51、76、101 级，跨多级与逐级结果相同，读档不再加一次。
- [ ] **07 · 潜力提升卷轴**。[使用规则](../godot/domain/ItemUseRules.cs) 目前拒绝使用。[原包 E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成) 的状态 91 对五项属性各增加 30%。验三人中只给合资格者生效、全失败不扣、重复使用、过期还原与退出清除。
- [ ] **08 · 经验增幅卷轴**。同样被拦。按 [原包 E2、E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成) 接在 03 的击杀路径。验三个队员同时有增益时只翻一倍，固定任务经验不变。两张卷轴都要核对计时与获取渠道，详见待核实第 2 项。
- [ ] **09 · 融合器一次生成宝石孔**。[FusionBench.TargetProblem](../godot/domain/FusionBench.cs) 允许未达上限的装备继续开孔，[Bag.ApplySocket](../godot/domain/Character/Bag.cs) 每次加一。[原包 E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成) 已有孔就拒绝，普通品质按权重一次开 1–4 孔。验掷点 34/35、64/65、84/85，其他品质一孔，拒绝时原装备与材料不变。另查首饰资格。
- [ ] **10 · 批量合成上限**。[FusionBench.MaxBatch](../godot/domain/FusionBench.cs) 按材料估算，报价没有 99 份上限。[原包 E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成) 的可做数量最多 99。验可堆叠产物 98、99、100 份，装备改造限 1，保留 [整批失败回滚](../godot/tests/Cases/CraftingTests.cs)。传说装备另核对非堆叠产物规则。

### 地图、任务和人物交互

- [ ] **11 · 地图禁存与入场提醒**。[地图定义](../godot/domain/Content/MapDefinition.cs) 缺少 [原包 E4 所列 63 张地图](../inotia4/docs/CAT_129_AUDIT.md#e4-地图天气与禁存) 的标记。[捕获存档](../godot/scripts/Scenes/WorldScene.Save.cs) 只在没有地图时返回空。若采用原包限制，先测营地与神殿旧址，覆盖手动、快捷、自动、切后台四条路径。离开限制区后能继续保存，保留上一次有效存档。
- [ ] **12 · 接取容量和主动放弃任务**。[QuestBook.cs](../godot/domain/Story/QuestBook.cs) 支持脚本重置，[任务页](../godot/scripts/Ui/QuestPanel.cs) 未见手动放弃流程。[原包 E6](../inotia4/docs/CAT_129_AUDIT.md#e6-任务与剧情) 对总数和接支线时的可见任务数分开判断。验 44/45、9/10，含主线、隐藏和演出接取。放弃时测取消、清指定物品、刷新指引、再次接取。
- [ ] **13 · 黑店与古老武器按条件出现**。[进图摆放](../godot/scripts/Scenes/WorldScene.Maps.cs) 已有 [出现概率规则](../godot/domain/World/Chests.cs)，11 个黑店点与 23 个古老武器点均未配置门槛。[原包 E5](../inotia4/docs/CAT_129_AUDIT.md#e5-交互与收费) 分别测试 4/5、15/16，古老武器在候选中只选一处。读档保留已生成的现场。
- [ ] **14 · 拔剑奖励**。[PullSwordAsync](../godot/scripts/Scenes/WorldScene.Interactions.cs) 按职业给固定武器，先记已领取再入包。[原包 E5](../inotia4/docs/CAT_129_AUDIT.md#e5-交互与收费) 按 1–500 分段抽取，含两个项目已移除的物品。先决定替代奖励。验 9/10、159/160、319/320、499/500，发放失败保留物件，成功只领一次。同步更新 `--npccheck` 的固定职业预期。
- [ ] **15 · 复活师使用已有报价**。[ReviveCompanionsAsync](../godot/scripts/Scenes/WorldScene.Interactions.cs) 当前直接免费复活。[PartyRevival.cs](../godot/domain/Party/PartyRevival.cs) 和 [RevivePartyAtHealer](../godot/scripts/Scenes/WorldScene.Defeat.cs) 已有收费和场上恢复逻辑。[原包 E5](../inotia4/docs/CAT_129_AUDIT.md#e5-交互与收费) 的费用为 10 加上阵倒地成员等级之和的两倍。用 5、8 级两人倒地验报价 36、余额不足、取消、确认、复活后可切控。保留全灭的专门流程。
- [ ] **16 · 旅馆和菜单重置的收费**。[RestAtInnAsync](../godot/scripts/Scenes/WorldScene.Interactions.cs)、[能力重置](../godot/scripts/Ui/StatusPanel.cs)、[技能重置](../godot/scripts/Ui/SkillPanel.cs) 未按 [原包 E5](../inotia4/docs/CAT_129_AUDIT.md#e5-交互与收费) 收取每次 20,000 铜。若恢复收费，三处各验余额边界和失败不扣，使用卷轴不重复收费。旅店换图另查，不直接改成传送。

## P2 地图信息、表现与引导

- [ ] **17 · 场上小地图和任务交付方向**。[世界地图页](../godot/scripts/Ui/WorldMapPanel.cs) 和 [任务跟踪](../godot/domain/Story/QuestTracker.cs) 已有，未见 [原包 E4](../inotia4/docs/CAT_129_AUDIT.md#e4-地图天气与禁存) 两条场上显示路径。用阻挡格、出口、人物状态验证小地图。另验任务可交付时显示相关出口，交付或放弃后清除。避免把未知目标一律显示成精确坐标。
- [ ] **18 · 天气与显示开关**。[地图定义](../godot/domain/Content/MapDefinition.cs)、[地图绘制](../godot/scripts/Rendering/MapLayerRenderer.cs) 和 [显示设置](../godot/domain/Ui/DisplaySettings.cs) 未接 [原包 E4](../inotia4/docs/CAT_129_AUDIT.md#e4-地图天气与禁存) 的 129 图、465 个天气点。先以黑暗骑士团营地三个点作样例，验开关、剧情时显示、切到凯恩的房间后无残留。
- [ ] **19 · 切换操控后的伤害数字与暴击震屏**。[命中处理](../godot/scripts/Scenes/WorldScene.Hits.cs) 和 [技能表现](../godot/scripts/Scenes/WorldScene.SkillEffects.cs) 用主角编号判断施法者，[战斗反馈](../godot/scripts/Scenes/WorldScene.Combat.cs) 又将友方、队员、受控目标都等同主角。按 [原包 E1](../inotia4/docs/CAT_129_AUDIT.md#e1-战斗与动作) 分别验操控佣兵、该佣兵的召唤物、未操控队友、敌人，以及暴击特效开关。
- [ ] **20 · 分步骤的新手操作引导**。已有开场剧情和操作按钮，未见 [原包 E7](../inotia4/docs/CAT_129_AUDIT.md#e7-界面音频与外部服务) 按进图、接近人物、升级和菜单变化触发的独立引导记录。验新局、首次触发、换图与读档后不重复，按键提示跟随 [自定义布局](../godot/scripts/Ui/ControlLayoutEditor.cs)。
- [ ] **21 · 系统菜单内的离线帮助**。[SystemPanel.cs](../godot/scripts/Ui/SystemPanel.cs) 没有 [原包 E7](../inotia4/docs/CAT_129_AUDIT.md#e7-界面音频与外部服务) 的帮助入口。按当前操作方式说明队伍、技能、物品和合成。验滚动阅读、返回原菜单、触屏和键盘提示，排除过期的在线服务说明。

## 待核实的四项

| 待核实 | 已能确认 | 还需要什么证据 |
|---|---|---|
| 1 · 开放之符文与额外地下城 | [E6 的完整分组](../inotia4/docs/CAT_129_AUDIT.md#e6-任务与剧情) 含 **13 组、25 个现有任务**。原包任务页商店服务 997 把一至两项改为可交付。项目的符文 927 使用键[明确置灰](../godot/tests/Cases/InventoryUiTests.cs)。 | 追物品 927 的实际触发入口、选组与扣道具条件。服务 997 与物品 927 的关联、独立无限循环玩法都未证实。不要据此新建整套副本，或给 459、472 补发奖励。 |
| 2 · 卷轴的时长与来源 | [E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成) 初始计数为 2,925 和 9,900，说明写 3 和 10 分钟。两卷轴和开放之符文在 `public/content` 按各自物品标识全文检索都只命中定义。 | 测计数何时递减，核对切图、后台、退出与重新读档。追掉落、任务或商店来源，避免只实现背包分支后玩家仍拿不到。 |
| 3 · 普攻连段和刀光 | [动作记录 §13.8–13.10、§8.5](../inotia4/docs/COMBO_FX_REVERSE.md) 显示已导出姿态，三段顺序仍属推定。目前 93 套普攻中 17 套有独立挥击特效。 | 先核对动作 5/6/7 与姿态 4073/4076/4079 的实际引用，再决定是否替换独立刀光。用 `--attackanimcheck`、`--attackcyclecheck` 和 `--layercheck` 验朝向和层级。 |
| 4 · 地图景物分层 | [E4](../inotia4/docs/CAT_129_AUDIT.md#e4-地图天气与禁存) 的 22,151 条景物中，项目有 17,535 条独立绘制。 | 分层对照地面、景物和顶盖，确认剩余 4,616 条的去向。直接按差额补图可能导致重复绘制。 |

## 已有能力和明确保留的差异

| 模块 | 已核实的项目范围 | 对照依据 |
|---|---|---|
| 职业与战斗 | 6 职业，54 主动、36 被动，动作、技能、状态、敌人决策和召唤已有实现。553 个敌人只逐项验证了基础生命与物攻。 | [E1–E2](../inotia4/docs/CAT_129_AUDIT.md#e1-战斗与动作)、[技能](../godot/tests/Cases/SkillsAndMenusTests.cs)、[敌人行为](../godot/tests/Cases/EnemyAiTests.cs)、[召唤](../godot/tests/Cases/SummonsTests.cs) |
| 地图、剧情和任务 | 416 张地图，2,735 个实体、2,553 个生成点按图核对位置。693 段剧本、593 个触发、505 个任务。397 次接取和 279 次剧情结算按事件与任务逐次计数相符。 | [E4](../inotia4/docs/CAT_129_AUDIT.md#e4-地图天气与禁存)、[E6](../inotia4/docs/CAT_129_AUDIT.md#e6-任务与剧情)、[剧情测试](../godot/tests/Cases/StoryTests.cs) |
| 物品、合成与商店 | 998 项物品中 662 件装备，123 项有使用行为定义。18 个商店、69 条配方、189 行材料。已有强化、镶嵌、背包整理、配方登记、限量买卖。 | [E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成)、[合成笔记 §17](../inotia4/docs/SO_REVERSE.md)、[角色测试](../godot/tests/Cases/CharacterTests.cs)、[商店测试](../godot/tests/Cases/ShopTests.cs) |
| 存档、音频和操作 | 10 个手动槽和自动槽，存档格式 45。音频目录有 416 张地图、54 个技能条目。已有虚拟摇杆、快捷键、自定义布局、震动和暴击光效开关。 | [E7](../inotia4/docs/CAT_129_AUDIT.md#e7-界面音频与外部服务)、[存档测试](../godot/tests/Cases/SaveGameTests.cs)、[音效测试](../godot/tests/Cases/AudioAndEffectsTests.cs)、[按键布局测试](../godot/tests/Cases/ControlLayoutTests.cs) |

**不自动回改的设计决定**

- [旧档迁移](../godot/domain/SavedGameUpgrades.cs) 明确替换扩容包、移除五种骰子和能力初始化卷轴。结合金币、合成占位和服务项，能解释物品表全部 20 行差额。若重启骰子或扩容，先调整旧档处理。
- [融合器免费](../godot/domain/Content/FusionCatalog.cs) 与 [任务和掉落金币乘十](../godot/domain/Economy.cs) 属于项目取舍。恢复 05、15、16 的收费前一并评估经济节奏。世界地图 [20 个地点的快速传送](../godot/tests/Cases/WorldTravelTests.cs) 也保留现有规则。
- [剧情范围](story-content.md) 排除了事件 594 的付费商店教学。当前内容没有使用 `skill`、`map-visible` 命令与 `call`、`defer` 出口。相关代码留有未实现分支，不能由此推断当前剧情中断。
- 六个内购页面、每日奖励、云存档、联网复活、语言切换均单列为范围决策。现有 [战败页](../godot/scripts/Ui/DefeatPanel.cs) 提供复活圣文和检查点。未核实服务器能否使用，也不按人物功能表中的公会、邮件等名称逐条立项。

## 验证记录

在提交 `b43eedc` 的独立快照中运行，避免与同时进行的开发共用编译产物。

| 检查 | 结果 |
|---|---|
| `dotnet build godot/Inotia4.csproj` | 0 错误，0 警告 |
| `dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj` | 379 项通过，0 失败 |
| `py -X utf8 -B godot/tools/quest_path_audit.py` | 返回 1。505 条中 487 条有通路，18 条与[已有逐条记录](quest-paths.md)相符，含 9 条无接取入口、6 条内部记账、3 条搁置。另 5 条只开不结已单独解释。 |

测试通过说明当前项目符合已有用例，01 的冷却指令与 15 的复活报价仍要验证界面操作后的实际结果。此轮没有运行原包、Godot 场景或 Android 真机。后续若修改存档结构或校验口径，按[兼容约定](adr/0001-godot-single-track-and-save-compat.md)升级格式并补旧档用例。
