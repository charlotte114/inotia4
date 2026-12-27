# 艾诺迪亚 4 · 1.2.9 cat 包移植清单

**20 项功能已实现并回归。** 初次核对为 2026-12-26 至 27 日，项目基线 `b43eedc`，原始清单见提交 `5ff12e7a`。原始包为 `inotia4/艾诺迪亚4_1.2.9_cat.apk`。[核对记录 E1–E7](../inotia4/docs/CAT_129_AUDIT.md)列出文件指纹、函数、表号与样例，[补查 E8](../inotia4/docs/CAT_129_AUDIT.md#e8-移植时的补查)说明新证据和推断。勾选表示过了本项目对应测试。原包仅作静态核对，未在手机上逐帧比对。

**继续旧进度**。存档升到 47。多次放弃再完成的任务保留原领奖记录，读取 46 版时不补发或重排奖励。见[任务读档回归](../godot/tests/Cases/QuestJournalTests.cs)。读取 45 版时保留全部 18 格、原有成员和已获得的经验，跳过新手提示。新局初始开 6 格。离线价格、任务代办、替代奖励和未证实的细节见下文。[升级逻辑](../godot/domain/SavedGameUpgrades.cs)及[读档回归](../godot/tests/Cases/PartyTests.cs) · `df2549b9`

## P0 战斗与奖励

- [x] **01 · 被动清冷却**　完美配合、战斗本能、不屈意志只清受益者的技能冷却，保留当前动作。验证未触发、其他队员、召唤物转发及快捷栏。E1 · `1384e9c5` · `--reactioncheck`、`--memberbarcheck`
- [x] **02 · 黑暗奇袭**　第八帧检查落点和通路。背后封闭时换方向，四面不通时取消这次位移与伤害。E1 · `3735218c` · [战斗用例](../godot/tests/Cases/CombatConditionsTests.cs)、`--skillcheck`
- [x] **03 · 经验入账**　无加成单人同级蝙蝠实收 **530**。交「刺杀格里普顿伯爵」主角和合资格同级上阵伙伴各得 **745**，弹窗和回执同步。低级伙伴的 110% 只用于击杀，倒地不入账。候补佣兵的待领经验随档保存，开名册结算一次。E2 · `e1bb4640`、`c2553a1f` · [队伍测试](../godot/tests/Cases/PartyTests.cs)
- [x] **04 · 封印盒**　项链、铠甲、武器三组 86 条奖励按顺序和千分权重抽取。遍历三组共 3,000 个掷点，「生命之真理」占 20 点。技能书解封单独处理。E3 · `dcda7f9d` · [背包测试](../godot/tests/Cases/BagTests.cs)

## P1 队伍与物品

- [x] **05 · 名册解锁**　确认后花 20,000 铜开指定一格，余额不足和重复操作不扣。E2、E5 · `65b6dbed` · [队伍测试](../godot/tests/Cases/PartyTests.cs)、`--menucostcheck`
- [x] **06 · 佣兵成长**　普通与稀有佣兵在 26、51、76、101 级分档补五项属性。修正黑魔导和暗影猎手的职业列。逐级、跳级、读档结果相同。补查招募时的两次除法，1–105 级都只用职业与品质对应的骰面。已入队成员不重掷。E2、E8 · `48bd3334` · [成长测试](../godot/tests/Cases/PartyTests.cs)
- [x] **07 · 潜力提升卷轴**　存活的上阵成员五项属性各提高 30%，重复使用刷新，无人能用时不消耗。E3、E8 · `f4209746` · [背包测试](../godot/tests/Cases/BagTests.cs)、`--scrollcheck`
- [x] **08 · 经验增幅卷轴**　战斗经验只翻一倍，三人样例从 318 到 636，固定任务经验不变。背包和快捷键共用同一套判定。E2、E3 · `7f82a167` · `--scrollcheck`
- [x] **09 · 宝石孔**　无孔装备含首饰可开孔。普通品质一次开 1–4 孔，概率 35%、30%、20%、15%，其他品质固定一孔。已有孔就拒绝，保留材料。E3、E8 · `907757c9` · [合成测试](../godot/tests/Cases/CraftingTests.cs)
- [x] **10 · 批量合成**　可堆叠产物一次最多 99 份，宝石、传说装备与改造每次一份。核对 98、99、100 份和整批失败回滚。E3、E8 · `a0da1ad5` · [合成测试](../godot/tests/Cases/CraftingTests.cs)、`--craftcheck`

## P1 地图、任务与人物交互

- [x] **11 · 禁存**　63 张地图入场提醒，阻止手动、快捷、自动和后台写档。保留上次有效文件及内存检查点，离开后可存。E4 · `5d59d7a4` · [存档测试](../godot/tests/Cases/AutoSaveTests.cs)、`--quicksavecheck`
- [x] **12 · 接取与放弃**　在册上限 45，非演出接支线还检查可见在册数是否达到 10，包含可见主线。为避免切断剧情，只开放可回委托人处重接的可见支线。确认后清指定道具和指引。E6 · `7d5b6a23`、`c2a50768` · [任务测试](../godot/tests/Cases/QuestJournalTests.cs)、`--questcheck`
- [x] **13 · 随机出现**　11 个黑店点按 4/99，23 个古老武器候选点按 15/99，成功后只选一个剑位。读档沿用原现场。E5 · `894b445c` · [出现概率测试](../godot/tests/Cases/DropsTests.cs)
- [x] **14 · 拔剑**　掷 1–500，成功入包才消耗场景物件。已移除的大背包改发元气恢复药水，混沌骰子改发英雄徽章，区间不变。E5 · `0e032d6d` · [分界与失败测试](../godot/tests/Cases/PresentationTests.cs)、`--npccheck`
- [x] **15 · 复活师**　先报价再确认，费用为 10 加上阵倒地成员等级之和的两倍。5 级和 8 级两人合计 36。全灭仍走战败页。E5 · `676ff189` · [收费规则](../godot/domain/Party/PartyRevival.cs)、`--npccheck --npcfunc 39`
- [x] **16 · 旅馆与重置**　住宿、菜单重置能力、菜单重置技能每次分别 20,000 铜。取消、余额不足和无效重置不收钱，使用卷轴不再收费。八家旅馆均可原地恢复或按路线出行，落点选目标入口附近可站位置。E5 · `9cf4f988`、`d5b27c3e`、`8a860b95` · [八条路线](../godot/domain/World/Inn.cs)、[重置测试](../godot/tests/Cases/SkillsAndMenusTests.cs)、`--npccheck --npcfunc 0`、`--menucostcheck`

## P2 表现与引导

- [x] **17 · 天气**　恢复六种天气，覆盖 129 图 465 个点。设置开关同时作用于探索和演出，进入无天气房间清场。E4、E8 · `6a681d23` · [导出工具](../inotia4/tools/export_weather.py)、`--weathercheck`
- [x] **18 · 命中反馈**　按实际操控者、其召唤物和上阵槽判定伤害数字，操控者本人暴击才触发对应震屏，遵守光效设置。E1 · `f228d1ca` · [切控测试](../godot/scripts/Debug/WorldScene.MemberBarCheck.cs)
- [x] **19 · 新手提示**　移动、交谈、升级、菜单各提示一次，跟随玩家调整后的按键位置，换图读档不重复。E7 · `c6c08156` · [引导测试](../godot/tests/Cases/ControlLayoutTests.cs)、`--guidecheck`
- [x] **20 · 离线帮助**　系统菜单「操作帮助」或 F1 进入，按当前触屏与键盘操作编写，支持滚动和返回系统页。E7 · `b10cc389` · [帮助页](../godot/scripts/Ui/SystemPanel.Help.cs)、`--guidecheck`、`--backcheck`

## 原清单四项待核实内容的处理结果

| 事项 | 已完成的实现和验证 | 证据范围 |
|---|---|---|
| 开放之符文 | 在任务页选中适用任务，确认消耗一枚符文，豁免该轮碎片交付，13 组共 25 个任务可转为可交付。实际交付才给奖励，读档、重复点击、重接均有回归。[分组规则](../godot/domain/Story/DungeonRune.cs) · `bc74a1cd` | E6 证明任务页服务 997 的分组与状态变化。改用物品 927 是离线方案，二者直接关联未证实。未新增随机循环地下城，未改 459、472。 |
| 卷轴计时与获取 | 神灯商人常备潜力卷轴、经验卷轴、符文，未折扣时分别扣 1,700、3,600、2,000 铜。卷轴效果持续至第 2,925、9,900 个战斗帧。切图保留，菜单与后台暂停，读盘清除。另修复换图时访问已释放敌人的异常。[交易测试](../godot/tests/Cases/ShopTests.cs) · `2a28b991`、`86832d88` | E3、E8。商人和价格由本地版决定，未接入原付费商店。 |
| 普攻连段与刀光 | 25 套近战组合接三段动作、挥击和命中帧。256 条姿态逐字段核对，长剑、匕首和双手武器实跑循环，另验混合层。[动作笔记](../inotia4/docs/COMBO_FX_REVERSE.md) · `2b80e006` | E1、E8。动作 5/6/7 由表和指令交叉核对，画面采用 Godot 现有混合方式。 |
| 景物分层 | 17,535 处已独立绘制，4,276 处已合在地面，补 273 处底层和 67 处上层。共 22,151 处，涉及新增 36 张纹理。[核对工具](../inotia4/tools/export_missing_scenery.py) · `118a2d00` | E4、E8。已合并部分按块头与地面像素判定。场景抽查书房吊灯和放逐之地阴影。 |

## 已有能力和明确保留的差异

| 模块 | 已核实的项目范围 | 对照依据 |
|---|---|---|
| 职业与战斗 | 6 职业，54 主动、36 被动，动作、技能、状态、敌人决策和召唤已有实现。553 个敌人只逐项验证了基础生命与物攻。 | [E1–E2](../inotia4/docs/CAT_129_AUDIT.md#e1-战斗与动作)、[技能](../godot/tests/Cases/SkillsAndMenusTests.cs)、[敌人行为](../godot/tests/Cases/EnemyAiTests.cs)、[召唤](../godot/tests/Cases/SummonsTests.cs) |
| 地图、剧情和任务 | 416 张地图，2,735 个实体、2,553 个生成点按图核对位置。693 段剧本、593 个触发、505 个任务。397 次接取和 279 次剧情结算按事件与任务逐次计数相符。 | [E4](../inotia4/docs/CAT_129_AUDIT.md#e4-地图天气与禁存)、[E6](../inotia4/docs/CAT_129_AUDIT.md#e6-任务与剧情)、[剧情测试](../godot/tests/Cases/StoryTests.cs) |
| 物品、合成与商店 | 998 项物品中 662 件装备，123 项有使用行为定义。18 个商店、69 条配方、189 行材料。已有强化、镶嵌、背包整理、配方登记、限量买卖。 | [E3](../inotia4/docs/CAT_129_AUDIT.md#e3-物品与合成)、[合成笔记 §17](../inotia4/docs/SO_REVERSE.md)、[角色测试](../godot/tests/Cases/CharacterTests.cs)、[商店测试](../godot/tests/Cases/ShopTests.cs) |
| 存档、音频和操作 | 10 个手动槽和自动槽，存档格式 47。音频目录有 416 张地图、54 个技能条目。已有虚拟摇杆、快捷键、自定义布局、震动和暴击光效开关。 | [E7](../inotia4/docs/CAT_129_AUDIT.md#e7-界面音频与外部服务)、[存档测试](../godot/tests/Cases/SaveGameTests.cs)、[音效测试](../godot/tests/Cases/AudioAndEffectsTests.cs)、[按键布局测试](../godot/tests/Cases/ControlLayoutTests.cs) |

**不自动回改的设计决定**

- [旧档迁移](../godot/domain/SavedGameUpgrades.cs) 明确替换扩容包、移除五种骰子和能力初始化卷轴。结合金币、合成占位和服务项，能解释物品表全部 20 行差额。若重启骰子或扩容，先调整旧档处理。
- [融合器免费](../godot/domain/Content/FusionCatalog.cs) 与 [任务和掉落金币乘十](../godot/domain/Economy.cs) 属于项目取舍。开格、复活师、住宿和重置已分别按上表收费。世界地图 [38 个地点的快速传送](../godot/tests/Cases/WorldTravelTests.cs) 也保留现有规则。
- [剧情范围](story-content.md) 排除了事件 594 的付费商店教学。当前内容没有使用 `skill`、`map-visible` 命令与 `call`、`defer` 出口。相关代码留有未实现分支，不能由此推断当前剧情中断。
- 六个内购页面、每日奖励、云存档、联网复活、语言切换均单列为范围决策。现有 [战败页](../godot/scripts/Ui/DefeatPanel.cs) 提供复活圣文和检查点。未核实服务器能否使用，也不按人物功能表中的公会、邮件等名称逐条立项。

## 验证记录

[电脑与安卓模拟器验收](runtime-audit.md)记录连续新局、出口、战斗计时和旧档升级。下表汇总 Godot 4.5.1 Mono 在独立用户目录下的桌面检查。各场景开关分次运行。脚本逐段结束、任务数据通路和整局通关分别衡量不同问题。

| 检查 | 结果 |
|---|---|
| `dotnet build godot/Inotia4.csproj` | 0 错误，0 警告 |
| `dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj` | 431 项通过，0 失败 |
| `--validatecontent`、`--storyaudit 700` | 416 张地图、505 个任务等全量校验通过，693 段剧本逐段正常结束 |
| `--map training-dungeon-two --class <职业> --skillplaycheck` | 六职业分别运行，每个职业 9 门，54 门主动技能均受理并跑完 |
| `--attackanimcheck`、`--attackcyclecheck`、`--memberbarcheck`、`--controlcheck` | 已修复开场换图干扰，支持自动选择所需地图，仍可指定 `--map`。四项重跑通过，见 `5c5a462d` |
| `--weathercheck`、`--guidecheck`、`--exitcheck`、`--settingscheck`、`--backcheck` | 天气、景物、引导、帮助、换图、设置和返回通过 |
| `--menucostcheck`、`--quicksavecheck`、`--questcheck`、`--scrollcheck`、`--lampcheck` | 开格与重置收费、禁存、放弃与重接、符文、卷轴和商人通过 |
| `--map training-dungeon-two --savecheck`、`--restorecheck`、`--titleloadcheck`、`--transfercheck` | 保存并恢复战斗现场、拒绝坏档、跨职业切换、导入与备份均通过。坏档测试故意制造非法任务或剧情，日志会给出预期的读档警告。见 `bcd63b41` |
| `py -X utf8 -B inotia4/tools/export_missing_scenery.py`、`py -X utf8 -B inotia4/tools/export_wardrobe_poses.py --check` | 22,151 处景物核对通过，256 条姿态无差异 |
| `py -X utf8 -B godot/tools/quest_path_audit.py` | **退出码 1**。505 条中 487 条有通路，18 条与[原有记录](quest-paths.md)相同，含 9 条无接取入口、6 条内部记账、3 个[控制重复剧情的隐藏开关](../inotia4/docs/QUEST_REOPEN_AUDIT.md)。另 5 条只开不结在原记录里单列，未虚构触发条件或结算。 |
