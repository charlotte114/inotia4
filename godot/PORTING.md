# Godot 重写：进度与路线

> 本文是重写过程的进度记录。逐组差异与验证边界见 [REWRITE_REVIEW.md](REWRITE_REVIEW.md)，逐文件核对底账见 [REWRITE_AUDIT.json](REWRITE_AUDIT.json)。文中出现的 `src/…`、`tests/…` 是当年核对时用过的参照原型路径（已归档在标签 `ts-oracle-final`），不是本项目源码。

本目录是 **inotia4** 的重写实现：规则、内容与素材都从原版《艾诺迪亚4》（1.2.9，逆向资料在 `inotia4/`）逆出来，用 Godot 4.5 + C# 写成，运行在原生 Android 与桌面，不做 Web 导出。

## 现在能做什么

启动即进入黑暗骑士团营地（`shadow-camp`）：三层地图（地面 / 景物 / 顶盖）、83 个景物、12 个地图人物、按 Y 排序的前后遮挡、镜头跟随、三种移动方式（键盘、虚拟摇杆／符文十字键两套皮、点地面自动寻路）、地形阻挡、**走到出口会切换地图**（带 24 像素回程锁与 0.28 秒黑场淡入）。位置、朝向、游戏时间与地图访问次数记在 `Session` 里，切图不丢。实测 164–165 fps。

**战斗（`--arena`）**：一只 1 级蝙蝠主动追击，空格或 `J` 出招。命中走完整的闪避 → 盾挡 → 武器格挡 → 暴击判定链，伤害按防御/抗性换算，屏幕正中的目标窗（名字 + 血槽）、飘伤害数字、受击闪红、倒下淡出、主角倒下原地重置都已接好。

**地图上的怪**：248 张图共 2553 个刷怪点按主角等级选档（例如训练场二层 35 个点，1 级只放 5 级档的 11 只），可破坏物槽会按 5%／2% 换成罐子怪或箱子怪；怪物按 `battle.json` 的 `behavior` 决定动不动手（树丛／罐子不还手，被动怪挨打才还手），击败后 60 秒复活、一次性生成点永久消失，血魔随存档往返。

**怪物的行动**（照原版 `EnemyController` 逐个决策）：每 60 毫秒一次决策、每个物理步走一段路。主动怪按察觉范围把主角记进仇恨账本再扑上来，被动怪要挨过一次打才会还手；追近走八像素网格 A*（预算每渲染帧 512 个扩展，几十只怪一起算不卡），一路追不上就 180 毫秒重算、算不出路就 600 毫秒后再试。追丢、被撤下或仇恨清零之后自己走回出生点；带 `wander` 配置的怪在原地待机一段时间后按原版的掷骰规则闲逛（先掷要不要转身、再掷走几步）。

**打怪有经验，站着会回血**：击杀普通怪按原版 `calculateEnemy` 的 `experience` 项给经验（等级差修正 ±8／+5 档、队伍人数每多一人折减 20%），经验够了当场升级——面板重算、生命魔力回满，HUD 与人物页同步。景物怪、自检代打不计经验。每 31 个逻辑帧（1.86 秒）一次资源恢复脉冲：主角按「成员档」回 `trunc((960+36×等级)÷10)` 点生命与 8 点魔力，怪物的生命基数是 0（原版就是 0）只回魔；同一个脉冲顺带让仇恨账本衰减一次。

**角色数值与初始装备**：1 级黑暗骑士按 `character-stats.json` + `items.json` 算出真实面板——徒手攻 10，配上职业初始的长剑与盾后是 **攻 18 / 魔攻 19 / 血 1672 / 防 24 / 减伤 230‰ / 命中 956‰ / 暴击 70‰ / 盾挡 120‰**。装备词条按原版算法掷骰（同一件装备永远同一组词条），强化等级按卷轴规则加值。

**剧情演出与触发**：普通启动就是新的一局——先自动演开场（接下第一个任务），之后靠 593 条事件触发器推进：走到区域（`region`，178 条）、任务到状态（`quest`，192 条）、靠近物件（`near`，92 条）、选过选项（`choice`，101 条）、事件链（`event`，9 条）、进图（`map-entry`）。触发器每物理帧检查（窄区域轮询会漏），且先于出口判定（两者的区域常常重叠）。剧本遭遇战走原版那条路：`waitEncounter` 把遭遇登记成 `active` 交给世界名册布怪，剧情转 waiting、操作权交回玩家，清场或倒下后回填胜负，再从 `outcomes.won`／`lost` 续播。

**剧情世界**：剧情改过的世界（谁被摆到哪、谁被撤下、哪些敌人按图禁用或换位、出口开关、旗标与选择）现在记在会话的 `StoryWorld` 里，随存档往返；每次进图由它投影出人物名单——营地 12 人、森林西侧 6 人，摆位、朝向与「开过的箱子不再出现」都从这份状态算出来。

**舞台与世界分离**（照原版 `StoryStageScene` 复刻）：`stage` 演出项画的是**舞台自己的地图**，正式世界被隐藏、会话与出口完全冻结；舞台里的玩家是独立演出演员，走位、对白只动他；剧本收尾才把舞台玩家的最终位置用 `travel` 语义提交回正式世界。`world` 命令（place/remove-character/actor-visibility/travel）在节点演出**之前**执行（原版 prepare → begin 的次序），演员先落位，appear/walk 才有对象和坐标。

`--storyaudit 700` 是覆盖率的守门指标：把 693 段剧本各跑一遍（只推进状态机不演出），统计每段停在哪。当前 **693 段全部正常结束**（branch / choice / waitEncounter 都已接通；审计中遭遇战自动判胜）。

**任务与战斗**：击杀计数与物品计数都会推进任务目标（265 个 `defeat` 目标 + 151 个 `item` 目标，集齐后任务变「可交付」），HUD 显示当前任务指引（`◆ 任务标题：目标 n/m`），接任务/任务完成有弹窗（`quest-popup`，475 处）。剧本遭遇战按原版语义挂起与续播：怪在场上打，清场后剧情自己接着走。敌人出手走原版口径：射程按八像素量化碰撞盒距离，出招按 `basicAttacks` 的周期与命中帧结算（93 份普攻规则、553 只敌人 548 份绑定），动作素材按逻辑帧取帧。**技能双侧接线已完成**：主角/伙伴走 `PlayerCastSkill`（技能页与快捷栏起手），敌人按 battle.json 的绑定选技施放（释放条件、每场一次、冷却与站位门槛全按原版），命中后二十一种技能反应与十六步命中反应链随接线生效；54 门主动技能经 `--skillplaycheck` 逐个实放冒烟全过（六职业各 9/9 受理、零失败）。

**宝箱**：地图上 87 处宝箱摆放每次进图掷一次原生 1..99（普通宝箱 29% 出现，优质宝箱降级后约 11.6%）。走到箱子身边 24 像素、正面朝着它按 `E` 开箱：按地图的宝箱等级（`chestLevel`，没有就用 `lootLevel`，再没有按 1 级）掷一次掉落，保底加成按宝箱档位记账，开出来的东西落在箱子脚下；出场规则里那 100 的槽位基数按原版公式折算（等级相当时约 1%），引出的是「古代的魔箱怪」。箱子 600 毫秒淡出后消失，本次访问不再出现；剧情摆放的一次性宝箱开过之后跨访问也不再出现。

**职业选择**：标题页点「开始游戏」先进职业选择——六个职业各有图标、说明、五行初始值和一段待机预览，选中格加亮，底部「开始游戏」才真正装配会话。职业决定角色卡（1 级忍者是血 1592／攻 16／暴击 130‰，黑暗骑士是血 1672／攻 18／暴击 70‰）、初始装备与主角的战斗动作；剧情姿态仍取自主角定义。读档直接进世界，职业从存档里读（标题页存档槽会显示「LV.1 · 忍者」这样的职业名）。

**背包与装备账本**：散装物品、五个分类袋各自的格位、全部页的独立格位、穿在身上的实例、伙伴装备、
十二格快捷栏、配方本都在 `domain/Character/Bag.cs` 里，逐条照搬原版 `bag.ts`。穿脱是原子的
（双手武器挤掉副手、副手要先有主手、换下的装备落进新装备腾出的那一格），拖动落格、整理收拢空位、
堆叠与拆栈、强化与宝石写在实例上、用途没实现的物品拒绝而不销毁都已接上。面板现在从背包读装备，
不再有第二份装备表。**页面上的拖放**也接好了：格子上按住 350 毫秒起拖，落到别的格子换位／交换、
落到装备槽穿上、落到另一件物品上用掉；丢弃走原版那块 450×350 的操作弹层（−／＋／全部 + 确定／取消）。

**融合器与合成台**：地图上的融合器（`service: fusion-machine`）按 `E` 开合成页——左栏先是一列
**竖排整行**的五类合成菜单（药水／宝石／宝石孔／传说装备／混沌两档，原版 `UIMix_CreateMainControl`
就是 442×343 的滚动组里排五个满宽行），选一类之后列表收起、换成那一类的加工区（合成目标格、
名称与「等级／攻防」数值、四个材料格、花费、组合按钮），左栏左上角一枚「菜单」钮把列表叫回来；
右栏是背包与余额，顶上居中一行 NPC 名。目标靠点选或把装备拖进那一格；点「组合」先出报价，
再弹原版那条横贯全屏的原生提示确认；材料不足、金币不足、已到上限等情况走同一块提示显示理由
（文案取 `menu-panels.json` 的 `itemMessages`）。提交会扣材料，并按混沌规则重掷目标的数值与等级。

**技能页**（按 `K` 打开）：左栏是队伍列与三列技能格——主动技能两列、被动一列，未学的格子盖一层
半透明遮罩、学过的右下角带等级角标，选中的格子套金色大圆环；右栏是「技能点: n」标题带与说明区：
`技能名 (LV n)` → 介绍 → 每行详情（魔耗、冷却、各项效果，数值按蓝色高亮）→ 浅蓝点线 →
「条件：投入 n 技能点 / 需要技能点数」→ 下一级预览（只列会变的项，冷却不列，旧值→新值，魔耗蓝、效果红）。
底部两枚原版按钮：「学习」立即扣点，「快捷键」进登记屏（已登记则变成「取消快捷键」）。
说明区与技能格都能滚动；页签里的「AI 设置」「设置」要读队伍，队伍系统没搬，按原版无队伍时的样子
禁用（压在 40% 透明度上）。

**快捷键登记屏**：菜单整块让位，露出压暗的画面；顶部一行「请选择要设置的快捷键。」，
右下角一排出六个圆槽与换组钮（位置按操作区默认键位算），屏幕中间偏右单独画着待登记的对象，
左上角一枚圆形关闭钮。点一格就落格，技能槽再点一次是取消，落完留在这一屏继续登记。
技能页的「快捷键」与背包物品详情里的「快捷键」都进这一屏（原版两处调同一个 `openShortcutScreen`），
登的是同一行十二格；物品侧点「取消快捷键」把该物品从两组里一次清掉。

**菜单页签**：人物页、背包页与技能页顶部都画着原版那排六个页签（人物／背包／技能／队伍／任务／系统）——
命中区 102×116、x=35 步进 149、图标 78×78、文案 20 号居中，当前页不透明、其余 0.65。
点「人物」「背包」「技能」「任务」四页可以互切；另外两页还没搬，点了只打印一行提示。

**人物页**：左栏立绘卡（等级／职业／名字）与三条槽（生命／魔法／经验），中列五行属性，
右列十二行战斗数值；右上角「能力点」带与加号进入加点视图——五行各配左右步进钮（可长按连点），
暂存的增量以橙色 +N 显示，点右上那枚勾钮就**直接写回**（原版的「确定按当前分配增加能力？」
确认框按用户要求于 2026-11-12 去掉），「能力初始化」一键清空已分配的点。

**任务页**：左栏任务组列表（主线组在前、组内按任务表倒序，每行配 MAIN／可交付角标），
右栏同组各段任务的详情正文——完成段整段灰掉、目标数值红字、说话人与对话目标蓝字，
逐字断行、行尾不留起始标点；默认选中第一组并展开详情，滚动列表只收起详情不换选中项。

**NPC 交互**：走到人物身边 24 像素内（曼哈顿距离，与原版同口径），HUD 出现「E 交谈」提示与任务标记。按 `E` 交互——有任务的 NPC 按原版任务槽优先级（可交付独占 → 主线 → 支线 → 进行中）走接取/交付/进度；交付会收走任务物品、发经验金钱装备、弹带奖励清单的完成窗；没任务的 NPC 说闲话（商人念他的招牌词）。

已验证的切图路径：`shadow-camp` → 出口 (392, 312) → `shadow-forest-west`，落点 (40, 168)。

```bash
dotnet build godot/Inotia4.csproj
"D:/Godot/Godot_v4.5.1-stable_mono_win64/Godot_v4.5.1-stable_mono_win64.exe" --path godot

# 打开编辑器
... --path godot --editor

# 领域层测试（零依赖，不需要 Godot）
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj
```

调试参数（写在 `--` 之后）：

| 参数 | 作用 |
|---|---|
| `--shot` | 跑 150 帧后截图到 `godot/.shots/world.png` 并退出 |
| `--fpsprobe` | 每 60 帧打印一次实时帧率 |
| `--map <id>` | 直接进入指定地图，落点取地图中心最近的可站位置 |
| `--face <dir>` | 进图时按指定方向站定（south / west / north / east） |
| `--exitcheck` | 自动走向最近的出口，验证切图后退出（无头模式下也能跑） |
| `--interactcheck` | 站到营地杂货商人旁边走一遍交互链路：选人 → 计划 → 闲话（无头也能跑） |
| `--npccheck` | NPC 功能分派：在 `--map delos-cave-9172c82a` 上站到插在地上的剑旁边按一次交互，核对「提示 → 按职业发武器 → 剑消失 → 不重复领取」；加 `--npcfunc <编号>` 可只验一条（0 旅馆休息、39 复活同伴） |
| `--arena` | 在主角旁边放一只 1 级蝙蝠，验证战斗流程（空格或 `J` 攻击） |
| `--panel` / `--gear` | 打印初始装备清单与「徒手 / 装备后」两套面板，核对数值公式 |
| `--texaudit <n>` | 连续切 n 张景物密集地图再原路返回，贴图数回不到基线就以退出码 1 失败 |
| `--story [脚本id]` | 播一段剧本；不填则从 `campaign.json` 的 start 开始。无头模式下自动翻页并在演完后退出 |
| `--storyaudit <n>` | 前 n 段剧本各跑一遍，统计停在哪（正常结束 / choice / waitEncounter） |
| `--placementcheck` | 配合 `--story`：演完回营地验证剧情摆放的 NPC（如卓拉德）真的上场 |
| `--autoplay` | 窗口模式也自动翻页/自动走位，用来在真实走位下回归剧情链路（窗口模式舞台不瞬移） |
| `--mainline` | 主线走查（跑在测试项目里：`dotnet run --project tests/… -- --mainline`）：按 `places` 接任务、打目标、交付，报第一个断点与卡住原因 |
| `--validatecontent` | 全量内容校验（原版构建期 `npm run validate:content` 的对等入口）：物品/技能/商店/数值表/伙伴/剧情/菜单/换装/音频＋416 张地图十条关系校验，再加剧情引用与演出两层（269 张剧情图、693 段剧本按出口走一遍，含落位与走位）。打印条目数与耗时，失败按退出码 1 退出（约 1.4 秒） |
| `--cooldowncheck` | 快捷位冷却：技能挂一条冷却后扇形出现（起点满）→ 半程推进 → 走完收起；冷却中图标不压暗，不可用才压到 0.4；物品格同套扇形。合成格子顺带核对绘制口径 |
| `--cooldownshot` | 把第一格技能的冷却摆到半程，配 `--shot`（可加 `--shotrect`）截图形状核对；自检只量状态，量不到几何 |
| `--loadcheck` | 开局加载页：每段都可见、标题写对、进度只向前、结束后收起，并核对加载期间真的出了帧（窗口模式；无头恒为 0 时该条跳过）。同时打印各段耗时 |
| `--interpcheck` | 渲染插帧：工程开了 `physics/common/physics_interpolation`、镜头没被单独关掉，瞬移落点误差与走 10 步后节点/会话位置一致。画面平滑本身读不到（2D 没有查插帧后坐标的接口），只守配置与逻辑位置 |
| `--bannercheck` | 顶部名条：落点尺寸、淡入/停留/淡出四段透明度、超长名字缩放、贴到商人显示「杂货商人」、走开即收起、暂停期间不推进（配 `--shot` 时留在原地截图） |
| `--bag` | 开局直接打开背包页；配 `--shot` 截版面图核对像素落点 |
| `--bagstep discard` | 配 `--bag`：直接摆到丢弃操作面板（挑一件数量大于一的，才会画出 −／＋／全部） |
| `--bagdrag` | 配 `--bag`：把第一件物品「拖」到第 12 格，打印是否到位（验证落点判定） |
| `--bagselect` / `--baggear` | 配 `--bag`：分别选中背包第一件物品／身上第一件装备，核对说明面板停在左栏还是右栏 |
| `--bagshortcut` | 配 `--bag`：进物品侧的快捷键登记屏（原版点物品详情的「快捷键」） |
| `--bagassign <格>` | 配 `--bagshortcut`：在登记屏里点某一格（0 起算），打印落格结果 |
| `--menupage <页名>` | 走与点顶部页签同一条路（`ShowMenuPage`）：`status` / `bag` / `skills` 可互切，其余三页只打印提示 |
| `--status` | 开局直接打开人物页（配 `--shot` 截版面）；`--level <n>` 先把等级摆到某一档再开 |
| `--statusadjust` / `--statusadd <属性>[:<次数>]` / `--statuscommit` | 配 `--status`：进加点视图／给某一行加点（超额自动停在点数用尽）／点那枚「勾」直接写回，各打印一行账目 |
| `--quests` / `--questaccept <任务id>` | 配 `--shot`：开任务页／先接一个任务再看（开局日志为空是正常态） |
| `--skills` / `--skillsel <id>` / `--skilllearn` | 开技能页／选中某门技能／给选中项学一级 |
| `--skillshortcut` / `--skillassign <格>` | 进技能侧的登记屏／在里面点某一格 |
| `--skillscroll <像素>` | 把技能说明区滚下去，核对分隔线与「下一级」预览 |
| `--shop <id>` | 开局直接开一家店（省略 id 用神灯商人），配 `--shot` 截商店页 |
| `--shopstep <browse\|description\|quantity\|confirm\|notice>` | 配 `--shop`：直接把交易摆到某一步 |
| `--shopsell` | 配 `--shopstep`：走「卖」的方向（说明面板改盖左栏） |
| `--craft` | 开局直接开融合器的合成页（配 `--shot` 截版面）；`--craftgear` 先塞一把匕首、三套混沌材料与 20 万金币 |
| `--craftstep <select\|confirm\|message\|drag\|commit>` | 配 `--craft`：选目标／出报价／摆一条提示／把装备拖进合成格／一路提交 |
| `--craftcheck` | 站到最近的融合器旁边按一次交互键，验证「有任务先对话、没任务开合成台」这条分支；开页后逐个打印五个页签的配方条数，再补三片生命之叶真合出一瓶药水（无头也能跑） |
| `--chestcheck` | 站到本图第一个宝箱旁边、正面朝向它按一次交互，打印开箱记录与地面掉落；再同图重进一次核对「箱子不再出现」（无头也能跑） |
| `--classselect [职业]` | 直接打开职业选择场景（`--shot` 截版面；`--classstart` 立刻以该职业开局，不给职业就用默认职业） |
| `--enemycheck` | 档位选中的刷怪点与场上敌人对齐、静止怪不动、主动怪靠近、把主动怪贴身后推 90 逻辑帧验证普攻命中、击败一只后同图重建不再出现（无头也能跑） |
| `--bagpage <页>` | 塞一背包不可堆叠的装备并翻到指定页（0 起），配 `--bag` `--shot` 核对翻页条版面 |
| `--bagpagecheck` | 背包翻页自检：塞够两页物品后开背包，翻到底再翻回，核对页号、页码文案与「翻页不改格号」 |
| `--attackcheck` | 贴一只怪到身边按一次普攻，验证「控制器接单 → 派发器逐帧 → 命中帧结算 → 回 idle」（无头也能跑，配 `--map <有怪的图>`） |
| `--storycheck` | 剧情世界状态自检：登记物件、`actor-visibility` 在场标记、敌人按图禁用／剧情换位／按名移除、出口开关、存档往返（退出码 0 表示全过） |
| `--encountercheck` | 直接登记一场两怪的剧本遭遇：怪按实例前缀上场、全灭才算打完、结果写回后撤场（退出码 0 表示全过，配 `--map <有刷怪点的图>`） |
| `--encounterplay <剧本>` | 跑一段真实的 `waitEncounter` 剧本：自动翻页但**不**自动判胜，剧情停在遭遇战 → 自检代打清场 → 续播结果分支（配 `--map shadow-forest-west --encounterplay event-11`） |
| `--settingscheck` | 无头自检：开设置页 → 画面开关／移动方式／键位各写一次并重读 → 键盘 W 的轴 → 键位编辑器开合与拖一次普攻（退出码 0 表示全过） |
| `--movestyle <stick\|dpad>` | 把移动方式摆到某一档（会写进偏好），配 `--shot` 核对摇杆／十字键两种皮 |
| `--layouteditor` | 开局直接开键位编辑器（配 `--menupage settings` 与 `--shot` 截版面） |
| `--shotrect x,y,w,h` | 配 `--shot`：只存这一块（屏幕像素），核对按钮或某行字的落点 |
| `--shot <帧数>` | 截图前等多少帧（默认 150）；剧情中途或演完再截时用 |
| `--hold` | 配 `--autoplay`：剧本演完不退出，留在世界里配 `--shot` 截「剧情之后」的画面 |
| `--autopress` | 每 8 帧推一次空格键（走真实输入管线），用来验证「按键能不能翻页 / 能不能关任务窗」 |

**自动回归链路**（覆盖用户实际游玩路径）：

```bash
# 开场 → 自动走到出口 → region 触发 event-1 → 舞台真实走位 → 收尾提交
timeout 240 "D:/Godot/Godot_v4.5.1-stable_mono_win64/Godot_v4.5.1-stable_mono_win64_console.exe" --path godot -- --autoplay --exitcheck
```

判据：日志出现 10 条 `[world] place ...`（9 条落到 shadow-forest-west，1 条是营地的黑暗教团士兵）、**零**「找不到路」、零异常，最后 `切图成功：shadow-forest-west`。

## 工程结构

```text
godot/
  project.godot
  Inotia4.csproj            引擎层；domain/ 与 tests/ 已从编译项排除
  scenes/World.tscn             唯一场景，逻辑全在脚本里
  scripts/
	Application/                内容根目录、JSON 加载、贴图缓存与租约、音频播放层
	Rendering/                  地图三层、颜色减淡合成、角色动画、地图效果着色器
	Scenes/                     世界场景与人物节点
	Ui/                         对白、选项、任务弹窗、背包页、虚拟摇杆
  domain/                       独立类库，编译期不允许引用 Godot
	Content/                    地图、世界目录、角色定义、物品与装备数值、菜单面板与界面图
	Character/                  角色卡（等级/经验/技能点/加点/背包规则）、面板公式、装备实例、背包与快捷栏、技能进度
	Party/                      伙伴表、招募掷骰、伙伴技能成长、十八格名册与上阵
	Combat/                     数值运算、伤害公式、命中结算、逻辑帧时钟、敌人 AI、仇恨账本、技能动作表与冷却、状态与增益容器、技能施放管道、反应系统与战斗运行时
	Story/                      剧本、任务簿、条件求值、NPC 交互
	Ui/                         版面常量、物品说明正文、动作菜单、金额与名称配色
	World/                      向量、矩形、通行判定、移动求解、寻路
	Audio/                      音频目录、偏好（音乐/音效两个开关）、命中反馈选音与预加载清单
  tests/                        控制台自测，dotnet run 直接跑
```

## 接手点（本轮结束时的状态）

前几轮搬完角色卡、名册、存档域层、自动存档、系统页、存读档界面、队伍页、菜单三页的成员化、
读档开局、操作区 HUD、标题页场景、掉落域层、掉落的世界接线、宝箱、职业选择、设置页与键位编辑器、
敌人属性与世界敌人名册、剧情世界投影、剧情遭遇战、基础攻击、敌人 AI 本体与仇恨账本、
技能动作表与冷却、技能施放管道、**反应系统与战斗运行时**（见下节）。
下一轮从下面任一处接：

- **表现层派发**（`combat-action-dispatcher.ts`）：动作时间轴的推进（`CombatRuntime`）与
  命中后的反应链（`SkillReactions`／`CombatReactionPipeline`）都已就位，缺的是
  「事件 → 画面」那一段——挥击槽、投射物贴图、过渡、召唤落点、屏幕填充、震屏与音效。
  它需要先补上普攻定义里的 `dispatch`／`projectile`／`transition`／`swingOrder` 解析。
  搬完之后才谈得上把玩家技能栏、敌人 `skills` 与 `enemies[].skills` 接上。
- **世界接线**：`CombatConditions` 在世界里还没有实例、`Combatant.States` 没有写入方、
  `ICombatEffectPort` 的 `Reactions`／`LearnedBuff`／`RearBonus` 也还没有实现——
  反应系统目前只有域层与自检，没有接到任何一次真实命中上。
- **玩家侧普攻与目标选择**：仍是占位（420 毫秒冷却 + 40 像素找最近怪 + 立即结算）。
  玩家控制器一旦接上，`CombatController` 的完整入口（手动技能、冲锋、连射）就能直接用。
- **战斗属性表**（攻速、仇恨生成率、技能伤害增幅等）：面板与战斗共用，缺它则装备／被动加成不生效。
- **战斗反馈素材**（`battleCatalog.feedback`）：暴击光效的开关已经存下来了，等它进来才有画面可关。
- ~~设置页的两行音频条目~~：**已补**（本轮音频系统，见下面的「本轮：音频系统」）。
- **战斗反馈素材**（`battleCatalog.feedback`）：暴击光效的开关已经存下来了，等它进来才有画面可关。

改完之后照旧跑这三条：

```bash
dotnet build godot/Inotia4.csproj
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj     # 241 条，应全绿
"D:/Godot/…/Godot_v4.5.1-stable_mono_win64_console.exe" --path godot --headless -- --autoplay --exitcheck
```

最后一条的判据：日志出现 10 条 `[world] place …`、零「找不到路」、零异常，最后 `切图成功：shadow-forest-west`。
职业相关再补一条：`--classselect assassin --classstart --autoplay --exitcheck`，同样要切图成功、
面板打印的是忍者（血 1592／攻 16）。设置相关补一条：`--settingscheck`（退出码 0）。
敌人类再补一条：`--map training-dungeon-two --enemycheck`（退出码 0，日志里档位选中与上场数一致，
有 `普攻结算：贴身 90 帧，玩家生命 1672 → …` 一行——贴身怪按 basicAttacks 节奏打中玩家），
以及 `仇恨接战：挨打前目标 无，挨打后 player` 一行——被动怪挨打之后才记目标、
`资源脉冲：790 → …` 一行——受伤后按脉冲回血、`击杀经验：1 级 0 → 1 级 …` 一行——玩家打死的普通怪要发经验。
剧情世界再补一条：`--map training-dungeon-two --storycheck`（退出码 0：登记物件、在场标记、
敌人禁用／换位／按名移除、出口开关、存档往返六项全过）。
剧情遭遇战补两条：`--map shadow-forest-west --encountercheck`（退出码 0，上场 2/2、全灭判完成、
结算后残敌 0）与 `--map shadow-forest-west --encounterplay event-11`（退出码 0，日志依次出现
`停在 event-11:done:event-11-battle`、`上场 3/3`、`胜利`、`遭遇状态 won`）。
技能动作表补一条：`--skillcheck`（退出码 0，日志两行：`技能 90，主动动作 54，事件 102，结算单元 109，
需要站位 21，连续施放 2，特效名 115` 与 `dark-strike 冷却 90 帧，序列 6 帧，第 8 帧事件 1，站位 True`）。
状态与增益补一条：`--conditioncheck`（退出码 0，日志四行：`被动 3 条（武器 longsword）：防御 24→25，
减伤 230→238…`、`挂上 dark-strike（强度 101）：skillDamageBonus=210，寿命 75 帧，剩余 4620 毫秒`、
`推进 2 帧后持续特效 2 条（soul-sword-magic,soul-sword）`、`状态门：眩晕禁行动、隐身只挡敌对选取=True`）。
反应系统补一条：`--reactioncheck`（退出码 0，日志五行：`已学反应 5 条（职业 dark-knight）：soul-sword,
blood-sword,shield-of-rage,flares-of-pain,wrath-of-darkness`、`带反应的技能 22 门，反应特效名共 8 个`、
`soul-sword 物理命中：2 条命令（apply-buff,play-effect）`、
`命中反应链 10 步：buff:physical-avoidance→summon-owner→disturbance→attack-success→physical-flare→
buff:physical-success-threat→attack-effects→physical-hit-received→buff:physical-success→proc`、
`运行时定时任务：第 1 帧跑 0 次，第 2 帧跑 1 次`）。
技能施放管道这一轮的两份基准由脚本生成（改了原版函数就重跑）：
`node --experimental-strip-types tools/export-combat-rules-fixture.mjs` 写
`godot/tests/data/combat-rules-output.json`（选点／治疗／队伍增益／冲锋／背后瞬移／三条公式／
触发项选人，全部是原版函数的输出，不是手抄期望值）；`tools/export-skill-action-fixture.mjs`
仍是技能动作表那一份；反应这一轮的是 `node --experimental-strip-types tools/export-reactions-fixture.mjs`
（写 `godot/tests/data/reactions-output.json`：22 门技能的特效清单、6 个职业的已学反应、26 条事件用例、
4 条嗜血、72 条增益反应——全部是原版函数的输出，骰子用同一个 mulberry32 序列）。

## 三个关键决定

**1. `domain` 是独立类库，不是文件夹。** 参照原型的纪律是「领域层不依赖渲染引擎」，这里把它变成编译期约束：`Inotia4.Domain.csproj` 根本不引用 Godot，想 import 也 import 不到。所以通行判定、移动求解这类规则可以脱离引擎跑测试，测试项目也不需要拉起 Godot 运行时。

**2. 运行时读 `public/`，不让 Godot 预导入素材。** 素材有 11,556 张 PNG。走 Godot 的导入管线意味着整个素材库进包、编辑器卡在导入上、`.godot` 缓存几个 GB。这套做法原型里本来就是「进这张图才加载这张图要的素材」，这里沿用：`ContentRoot` 定位到仓库的 `public/`，`TextureCache` 按需解码。导出到 Android 时 `res://` 不再是文件路径，所以先由 `godot/tools/pack_game_data.py` 把 `public/` 打成 `game_data.zip` 随包分发，首次启动解压到应用私有目录，之后的读取路径不变。

**3. 不引入 NUnit。** 参照原型用零外部依赖的断言器，换机器不用先还原一堆包。这里对应地写了一个几十行的断言器：`dotnet run` 就能跑，失败数决定退出码。

## 已实现

| 参照原型 | 这里 | 状态 |
|---|---|---|
| `domain/navigation.ts` 的 `canStandInRect` / `canStandOnTerrain` | `domain/World/CollisionGrid.cs` | 逐行照搬，含 1e-7 浮点容差 |
| `PLAYER_MOVE_SPEED`（8 像素／逻辑帧） | `WorldScene.PlayerSpeed` | 数值一致 |
| `WORLD_ZOOM_SCALE`（3 倍） | `WorldScene.CameraZoom` | 一致 |
| `rendering/map-layers.ts` 三层绘制 | `Rendering/MapLayerRenderer.cs` | 含 depth = 景物底边 Y 的排序语义 |
| `dodgePixel` 颜色减淡 | `Rendering/DodgeComposer.cs` | CPU 逐像素合成；翻转按原实现的右对齐 |
| 角色片带动画与锚点 | `Rendering/CharacterSprite.cs` | 片段间帧尺寸不同，切片段时重算偏移 |
| `clipMirrored` 朝向镜像规则 | `ActorDefinition.IsMirrored` | 四向素材听片段的 `mirrorX`，单向素材才听摆放点 `flip` |
| 地图实体摆放、Y 排序遮挡 | `Scenes/ActorNode.cs` | 人物与景物同处一个排序节点 |
| `domain/pathfinding.ts` 八邻接 A* | `domain/World/Pathfinding.cs` | 八像素栅格、禁止斜穿墙角、节点预算分帧；预算耗尽返回 `Pending` |
| `domain/walk-route.ts` 走位 | `domain/World/WalkRoute.cs` | 首次 256／重算 128 节点预算、3 秒搜索超时、250 毫秒被挡重算 |
| 出口触发与回程锁 | `WorldScene.CheckExits` | 16×16 脚底方框相交；落点 24 像素内不重复触发 |
| `Session` 的跨图状态 | `domain/Session.cs` | 先只收位置、朝向、游戏时间、访问次数；任务/背包/战斗待迁 |
| 切图后方向输入回中 | `WorldScene._awaitingInputRelease` | 必须先松手一次，否则按住方向会立刻走回门口 |
| `combat-operation.ts` 九种数值运算 | `domain/Combat/CombatOperation.cs` | 向零截断，除零给 0 |
| `action-damage.ts` + `combat-damage-source.ts` | `domain/Combat/DamageFormula.cs` | 五维权重求和除十截断；治疗不吃固定加值 |
| `physical-hit.ts` 命中结算 | `domain/Combat/HitResolver.cs` | 闪避→盾挡→武器格挡→暴击的阈值顺序；随机数可注入 |
| 有效防御与魔抗上限 | `domain/Combat/Fighter.cs` | 减伤 = 1000×防御/(防御+20×(等级+3))；魔抗封顶 750 |
| 逻辑帧时钟与技能冷却 | `domain/Combat/CombatClock.cs` | 60 毫秒一帧，余数留存；冷却按可用帧记 |
| `calculateCharacter` 面板公式 | `domain/Character/CharacterPanel.cs` | 武器系数、装备加成、词条、盾挡全部接上，与真实内容逐项吻合 |
| `items.json` 装备身份与初始装备 | `domain/Content/ItemCatalog.cs`、`domain/Character/EquipmentSet.cs` | 槽位／职业／等级校验；职业初始装备表 |
| `rollEquipmentNumbers` 掷骰 | `domain/Character/ItemInstance.cs` | FNV-1a 种子 + LCG，与原版同序列；词条不重复、开槽按权重 |
| `equipmentPower` 强化加值 | `EquipmentPowerCalculator` | 卷轴规则缺失时强化不生效，与原版一致 |
| `AssetPool` / `AssetLease` 贴图租约 | `Application/TextureCache.cs` | 引用计数，最后一个租户还完才释放贴图与像素 |
| `character-stats.equipment` 数值表 | `domain/Content/EquipmentNumbers.cs` | 十五档变体、默认档、无前缀名全部解析；装备数值随档变化 |
| 剧本解释（节点 / 演出 / 出口） | `domain/Story/StoryDirector.cs` | 六种出口全部接通：`next` / `end` / `branch` / `choice` / `waitEncounter` / 隐式结束 |
| 剧本内容 DTO | `domain/Story/CampaignContent.cs` | 脚本 693、任务 505；`presentation` / `commands` 保留原始 JSON，按 `type` 取值 |
| 剧本命令执行 | `domain/Story/StoryCommandExecutor.cs` | 任务接取（含发放任务道具）／完成／可交付／重置、旗标、物品给收（背包）、金钱给收；队伍与换装记进跳过清单 |
| 任务状态机 | `domain/Story/QuestJournal.cs` | 未接 → 进行中 → 可交付 → 已完成；708 个分支条件全依赖它 |
| 任务目标进度 | `domain/Story/QuestTracker.cs` | 击杀计数（265 个 defeat 目标）+ 物品计数（151 个 item 目标，按背包刷新）、集齐变「可交付」、HUD 指引 |
| NPC 交互与任务槽 | `domain/Story/NpcInteraction.cs` + `WorldScene` | 曼哈顿 24 像素选人、任务槽优先级（可交付独占 → 主线 → 支线 → 进行中）、按 E 交互：接取/交付/进度/闲话 |
| 任务交付与奖励 | `NpcInteraction.Settle` | 收走 `handoverItems`（505 个任务）、发经验/金钱/物品、弹带奖励清单的完成窗 |
| 任务弹窗 | `Ui/QuestPopup.cs` | 对应内容里 475 处 `quest-popup`，标题 + 正文 + 确定；完成时附奖励清单 |
| 剧本遭遇战 | `StoryDirector.BuildEncounter` + `WorldEnemyRoster` + `WorldScene.UpdateStoryEncounter` | `waitEncounter` 登记 active 遭遇（实例 id＝剧本:节点:内容 id）、名册按 `instance:spawn` 布怪、全灭判胜／倒下判负、结果写回后续播；无头与自动模式判胜 |
| 事件触发器 | `domain/Story/StoryEventTable.cs` + `WorldScene.UpdateTriggers` | 593 条事件：region/quest/near/choice/event/map-entry 已接，battle 待战斗系统；每帧检查且先于出口 |
| 独立演出舞台 | `Scenes/StoryStage.cs` | 照原版 `StoryStageScene`：舞台有自己的地图与玩家演员，世界被隐藏冻结；登场淡入、转身、A* 走位、退场、跟随镜头 |
| world 命令 | `domain/Story/WorldCommands.cs` + `SceneWorldCommands` | place/remove-character/actor-visibility/travel，在节点演出**之前**执行（原版 prepare → begin 次序）；unknown kind 记跳过 |
| NPC 摆放规则 | `CampaignContent.PlacementTable` + `SpawnPlacedActors` | 196 条：旗标满足时把 NPC 摆上指定地图坐标（如卓拉德 → 营地 (264,344)） |
| 收尾提交 | `domain/Story/StoryCommit.cs` + `WorldScene.CommitStage` | 原版 `storyCommitCommands` 全量：隐式落位、同图最后一次落位投影、旧身份撤销、队伍成员地图副本移除、travel、事件旗标 |
| 对白框与全屏叙述 | `Ui/DialogueBox.cs` | 对应内容里的 `presentation: "screen"` 与默认底部框；点击或空格翻页 |
| 选项面板 | `Ui/ChoiceBox.cs` | 真按钮列表，键盘焦点与鼠标都可用；无头模式取第一项 |
| 文本控制码（`$A`…`$Y`、`$B`、`&N`、`&P`） | `domain/Story/StoryText.cs` | 转成 BBCode；纯文本版本供日志与无头测试 |
| 中文字形 | `Ui/GameTheme.cs` | `SystemFont` 按名字向系统要字体，桌面命中雅黑／苹方，Android 命中 Noto CJK |
| `domain/bag.ts` 的物品事务与格位 | `domain/Character/Bag.cs` | 实例表／五个分类袋／全部页三套状态同步维护；`verifyBagState` 是同一道自检 |
| `domain/inventory.ts` 的分类与整理次序 | `domain/Character/InventoryViews.cs` | 左右手拆武器与防具、四列网格、至少 16 格并留一行 |
| `domain/shortcut-bar.ts` 十二格快捷栏 | `domain/Character/ShortcutBar.cs` | 技能去重「最后一次登记生效」；物品用光清掉物品格 |
| `domain/item-application.ts` 加工提示 | `domain/ItemApplication.cs` | 九种类别逐条对应，异常带类别供界面取文案 |
| `domain/springs.ts` 的目录与两次掷骰 | `domain/Content/SpringCatalog.cs` | 5 档 20 条效果；`parseSprings` 的校验口径照搬；`rollSpring` 按等级过滤后均匀取，`rollSpringEffect` 按权重累减 |
| `domain/springs.ts` 的 `SpringVisits` | `domain/World/Springs.cs` | 喝空记录按地图访问；同图重建沿用、换图才清 |
| `domain/quest-item-spawns.ts` | `domain/World/QuestItemGenerators.cs` | 150 帧一档检查、任务进行中才落地、捡走按 `respawnFrames` 重刷、换图清掉上次留下的任务物品；状态进存档 |
| `domain/recovery-items.ts` | `domain/RecoveryItems.cs` | 全队共用一份时钟；区间式回复全队同一数值、比例式逐人算；弱点减半与佣兵团加成；冷却按 60 毫秒逻辑帧 |
| `domain/combat-clock.ts` | `domain/Combat/CombatClock.cs` | 帧号 ＋ 不足一帧的余数；`advance(deltaMs, step)` 逐帧回调，回调返回 false 当场停住且不再累积余数；两项都进存档 |
| `domain/combat-cooldowns.ts` 的会话归属 | `Session.Cooldowns` | 冷却账本归会话（原版 `session.cooldowns`），读会话时钟；存档形状是原版的嵌套数组 `[[角色,[[技能,{readyFrame,durationFrames}]]]]` |
| `session.ts` 的 `advanceCombatFrames` | `Session.AdvanceCombatFrames` | 每逻辑帧先推进任务物品生成器，再交给场景结算；`captureState`/`restoreState` 带上 `combatClock`／`cooldowns`／`resourceRecovery`，旧档用恢复时钟的 `elapsedMs` 折算帧号 |
| `domain/items.ts` 的用途分派表 | `domain/ItemUseRules.cs` | 十六种用途全数列出；未实现与「界面层结算」分开 |
| `rollEquipmentNumbers` 的实例初始化 | `domain/Character/BagRules.cs` | 身份串 `battle:职业:物品:实例编号` 与原版一致，开局装备数值不变 |
| 面板读取 `bag.equipment` | `CharacterPanel.Calculate(…, IReadOnlyDictionary<string, ItemInstance>)` | 装备账本只剩背包一份；`EquipmentSet` 已删除 |
| `story-condition.ts` | `domain/Story/StoryCondition.cs` | 七种条件（含 `accepted` / `settled`）；剧本出口、任务可见性共用同一份求值 |
| `quest-book.ts`（595 行） | `domain/Story/QuestBook.cs` | 锁定/可接/进行中/可交付/已完成五态；计划-提交、写时复制、运行池、事实序号、周期、`pin-active`、`reset-side-quests`、快照校验 |
| `quest-book.ts` 的 accept 分支 | `domain/Story/QuestRules.cs` | 接取＝写状态＋发任务道具＋`talk` 类当场转可交付，NPC 与剧本命令走同一处 |
| `quests` 目标记账 | `domain/Story/QuestTracker.cs` | 四种事实（talk/interact/defeat/recruit）都由这里上报，不再自己存进度 |
| `crafting.ts` + `chaos-equipment.ts` 掷骰 | `domain/Crafting.cs`、`Character/ChaosEquipment.cs` | 两档合成、报价-复核-提交、材料与金币扣除；混沌掷骰（两骰取平均、等级偏移夹取） |
| `economy.ts` | `domain/Economy.cs` | 金币 ×10；任务奖励、掉落共用 |
| `shop.ts` 估价与回收价 | `domain/Shop.cs` 的 `ShopValues` | 武器／防具／饰品三套公式，`pricePremium` 八倍加三万；回收价 `floor(v×2/11)+1` |
| `shop.ts` 限定库存 | `domain/Shop.cs` 的 `ShopVisits` | 十八家店共用十六货位、换图清空、`merchandise-N` 身份串、快照往返 |
| `shop.ts` 柜台（`Storefront`） | `domain/Shop.cs` 的 `Storefront` | 分类货架／固定商品／`random-stock`／`rare-equipment` 四种上货路径；双层权重抽档、64 条候选、珍稀固定 10 档不开孔；买卖与原版同序（先入包再扣钱） |
| `shops.json` 内容表 | `domain/Content/ShopCatalog.cs` | 18 家店、662 条模板、15 档品质、两层稀有度权重、按图定级；校验口径照搬 `parseShops` |
| `equipment-grade.ts` 品级抽样 | `domain/Character/EquipmentGrade.cs` | 稀有度缩放／品质下限／幸运搬权重；`RollGrade` 与 `StaticGrade` 两层权重与原版同序 |
| `ui/item-layout.ts` | `domain/Ui/ItemLayout.cs` | 格子 74／步长 83／图标内缩 5／选中外扩 5；货币间距 103；六格分类列偏移是字面值 `0 70 139 208 277 347` |
| `ui/bag-layout.ts` | `domain/Ui/BagLayout.cs` | 左右栏、网格、分类列、整理、金额、说明面板全套矩形；`descriptionPanel(width)` 按所盖那一栏双向平移子件 |
| `ui/money-display.ts` | `domain/Ui/MoneyDisplay.cs` | 铜币拆金／银／铜，上限 99 999 999 |
| `ui/item-name-color.ts` | `domain/Ui/ItemNameColor.cs` | 四档稀有度配色；混沌蓝、史诗混沌橙压过稀有度 |
| `ui/character-values.ts` | `domain/Ui/CharacterValues.cs` | 十一项战斗数值与千分比写法（一位小数） |
| `ui/item-detail-lines.ts` | `domain/Ui/ItemDetailLines.cs` | 说明正文行序（类型／等级／适合职业／强化耐久／孔数／攻速／攻防／职业加成／词条／技能／说明）与操作结果详情 |
| `ui/story-ui.ts` 的 `bagMenu` | `domain/Ui/BagMenu.cs` | 卸下／装备／替换X／使用／快捷键／丢弃六种动作与置灰条件 |
| 背包页画面 | `Ui/BagPanel.cs` | 按 `bagLayout` 逐块贴图：十槽、预览、四列网格、六格分类列、金额、整理、说明面板与动作行；`I` 开关、`Esc` 关闭 |
| `content/menu-panels.json` | `domain/Content/MenuPanelsCatalog.cs` | 图框／格子／按钮图与十个装备槽落点、职业预览；其余页签字段按需再补 |
| `content/story-interface.json` 的 `assets` | `domain/Content/StoryInterfaceAssets.cs` | 金币／银币／铜币图标等界面图 |
| `ui/shop-layout.ts` | `domain/Ui/ShopLayout.cs` | 两栏／标题框／分类列／货架／背包网格／金额／角标全套矩形；`PopupFrame` 四角与四边；数量框 450×350、确认框按行数长 |
| `ui/phaser/shop-panel.ts` 的状态机 | `domain/Ui/ShopTrade.cs` | 选中 → 说明 → 数量／确认／提示四步；上限 99／1／持有量；买卖与失败原因 |
| 商店页画面 | `Ui/ShopPanel.cs` | 按 `shopLayout` 贴两栏与十六格货架、分类页签、六格背包筛选、金额；说明面板盖对面栏；数量框与确认框居中弹层 |
| `ui/phaser/popup-panel.ts` | `Ui/PanelGfx.cs` 的 `PopupPanel` | 图组 19 的四角与四条边 + 内缩 35 的黑底 |
| `ui/common-button.ts` | `domain/Ui/CommonButton.cs` + `Ui/PanelGfx.cs` 的 `ButtonSkin` | 470×112 三段式（两端各 80 不拉伸），按下叠亮图并改用叠加混合；`selected` 让亮图常亮（档位页签用） |
| `ui/phaser/crafting-panel.ts` 的版面 | `domain/Ui/CraftingLayout.cs` | 左栏 10/0/462、右栏 484/0/395、目标格 204/48 74×74、材料 x=49 间距 104、花费 x=82 间距 103、组合 139/360 205×62；右栏直接借背包页的 `bagLayout()` |
| `ui/phaser/crafting-panel.ts` 的状态 | `Ui/CraftingPanel.cs` | 档位切换、选中目标、报价、确认、提交；被拒理由全部走提示横带；拖动落格与背包页同一套落点判定 |
| `domain/battle.ts` 的 `skills` / `classes` | `domain/Content/SkillCatalog.cs` | 90 门技能（每门 4–8 级）与 6 个职业；解析后立刻编译展示行，内容对不上就在加载时报错 |
| `domain/skill-display.ts` | `domain/Character/SkillDisplay.cs` | 把「伤害增加：+21.0%」拆成模板 `{v}` + 小数位，逐级只换数值；行数／标签／模板对不上一律拒绝 |
| `domain/skill-configuration.ts` + `story-skills.ts` | `domain/Character/SkillProgression.cs` | 按职业记的技能等级与快捷组页码；技能点＝(等级−1)×每级 ＋ 药水 − 已花；学习／技能书／初始化 |
| `ui/skill-detail-lines.ts` | `domain/Ui/SkillDetailLines.cs` | 说明正文、学习条件、下一级预览（只列会变的项，冷却不列） |
| `ui/story-ui.ts` 的 `renderSkills` 版面 | `domain/Ui/SkillLayout.cs` | 左栏 85/0/409×431、右栏标题带 537/0/409×53 + 内容框 537/53/409×378、队伍列 8/49 间距 113、页签 486/38 间距 118、技能格 91×89 步进、说明区 565/71 353 宽 |
| 技能页画面 | `Ui/SkillPanel.cs` | 三列技能格、等级角标、未学遮罩、选中环、说明区与底部「学习／快捷键」两枚按钮；两处滚动位置跨重建保留 |
| `ui/control-layout.ts` 的默认键位 | `domain/Ui/ControlLayout.cs` | 六个快捷位与换组钮相对普攻中心的偏移、待登记对象的偏移、按 960×640 等比缩放 |
| 登记快捷键那一屏（`renderShortcutScreen`） | `Ui/ShortcutScreen.cs` + `domain/Content/ControlSkinCatalog.cs` | 六个圆槽、换组钮、待登记圆框、顶部提示、左上关闭钮；圆槽与按下叠层读 `control-skin.json`。技能页与背包页共用这一份（原版两处也调同一个 `openShortcutScreen`） |
| `ui/story-ui.ts` 的 `renderNow` 页签栏 | `domain/Ui/MenuTabs.cs` + `Ui/MenuTabBar.cs` | 六页（人物／背包／技能／队伍／任务／系统）的文案与次序；命中区 102×116、x=35 步进 149、y=25，图标 78×78 在 +(12,0)，文案 20 号居中于 +(51,85)，非当前页 0.65 |
| `domain/character-stats.ts` 的属性加点 | `domain/Character/AttributeAllocation.cs` + `PlayerAttributes.cs` | 能力点＝(等级−1)×每级−已分配；加减只认 ±1、超额报「没有可分配的能力点」；确认时把增量交给角色写回，被拒就原样还原 |
| `ui/story-ui.ts` 的 `renderStatus` 版面 | `domain/Ui/StatusLayout.cs` | 内容块 (32,172) 960×431；左立绘卡、三条槽（生命/魔法/经验）、中列五行属性（行高 58 间距 66）、右列战斗数值、能力点带与对勾确认钮 |
| 人物页画面 | `Ui/StatusPanel.cs` | 立绘、三条槽、五行属性的「当前值 +N（暂存）」、战斗数值列、加点视图（左右步进钮 + 长按连点）、勾钮直接写回（无二次确认）、能力初始化 |
| 技能页与人物页的左栏队伍列 | `domain/Ui/PartyColumnLayout.cs` + `Ui/MenuMember.cs`（`MenuMemberColumn`）／`Ui/SkillPanel.cs`（`DrawPartyColumn`） | 三格图框 8/49 步进 113、头像相对按钮 (9,9)；原版两页画的是同一套坐标，因此数值统一放在 `PartyColumnLayout` |
| `domain/quest-journal.ts` | `domain/Story/QuestJournalView.cs` | 任务日志的分组与排序：只显示已接取的任务、整组同进退、主线组在前、组内倒序；详情正文（`Text`）含完成段灰锁与对话目标兜底 |
| `domain/quest-text.ts` + `ui/quest-popup-layout.ts` 的排版 | `domain/Story/QuestTextLayout.cs` | 控制符拆段（`$A/$R/$S/$G/$B/&N/&C` 灰锁）与逐字断行（合法断点规则）；任务窗口的五色在 draw 侧 |
| `ui/phaser/quest-panel.ts` | `Ui/QuestPanel.cs` + `domain/Ui/QuestLayout.cs` | 两栏只画图框不铺底；左列表（行 514×56 步进 64、MAIN／可交付角标、标题让位规则）、右详情滚动（20 号字、行高 +5）；分组按任务簿版本缓存 |
| `ui/phaser/native-message.ts` | `Ui/PanelGfx.cs` 的 `NativeMessage` | 横贯全屏的黑带（高＝文字高＋150）、上下 240 宽花纹、94×50 原生按钮（确认／是／否都是原图自带文字） |
| `domain/chests.ts` 的 `ChestVisits` | `domain/World/Chests.cs` | 一次地图访问的开启记录与宝箱怪生成记录；`open` 先记后掷、掷错撤回；同图重建沿用、换图清空；一次性宝箱按「地图:实体」跨访问保留 |
| `chests.ts` 的 `rollPlacement` | `ChestPlacement.RollPlacement` | 每次进图掷原生 1..99；`appear.atMost` 不过就不摆，`downgrade.atLeast` 不过就换成普通宝箱（摆放 id 不变） |
| `chests.ts` 的 `nearInteractable` / `nearInteractive` / `canReachChest` / `facesTarget` | `ChestReach` | 24 像素曼哈顿；24 像素外的矩形间隙档（两轴间隙之和 ÷ 8 ≤ 6）；朝向取间隙较大的那一轴 |
| `world-scene.ts` 的 `openChest` | `WorldScene.OpenChest` | 地图宝箱等级（`chestLevel` → `lootLevel` → 1）、保底加成按档位记账、掉落落在箱脚、600 毫秒淡出后隐藏、开过的当场退出交互 |
| `world-combat.ts` 的 `syncChestEnemies` | `WorldScene.SpawnSummonedEnemies` / `RestoreSummonedEnemies` | 生成记录里的怪按落点上场；同图重建时按记录重建（血量不随快照恢复） |
| `world-combat.ts` 的景物怪分支 | `WorldScene.SettleDefeatDrops` | 景物怪开出的怪记进 `session.chests.spawnBreakableEnemies` 再上场；掉落补上原版的队伍加成 |
| `content.ts` 的 `map.chestLevel` / `actor.chest` / `entity.appear`、`entity.downgrade` | `MapDefinition.ChestLevel`、`ActorDefinition.Chest`、`MapEntity.Appear`、`MapEntity.Downgrade` | 内容字段按原名解析 |
| `session.ts` 的 `session.chests` | `Session.Chests` + `SessionState.Chests` | 进图开新访问；随存档往返；旧档没有这个字段按空记录处理 |
| `src/scenes/story-class-scene.ts` | `Ui/ClassSelectScene.cs` | 960×640 版面：背景／标题条／六格弧形图标／选中加亮／开始钮／说明面板（622 宽折行）／五行面板（右对齐数值）／放大三倍的预览人物；Esc 与关闭钮回标题页 |
| `src/domain/story-class.ts` 的外观合并 | `domain/Content/StoryClassAppearance.cs` | 主角定义打底、职业战斗动作覆盖同名片段、剧情姿态保留 |
| `story-classes.json` 的 background／assets／classes | `StoryClassCatalog` 扩写 | 九张版面素材、说明、图标、五行初始值、预览与战斗动作、开局血魔法经验 |
| `application/display-settings.ts` | `domain/Ui/DisplaySettings.cs` | 帧率显示与暴击光效，默认都开、只有显式 false 才算关；落 `user://display-settings.json` |
| `application/control-settings.ts` | `domain/Ui/ControlSettings.cs` | 移动方式 stick／dpad，默认摇杆；同值不重复通知；落 `user://control-settings.json` |
| `ui/phaser/move-stick.ts` | `Ui/VirtualStick.cs` | 摇杆（底盘 210／头 70／限位 63／死区 8.75）与十字键（1.08 半透明底盘、四箭头 ±73、1.14／1.25、死区 12）双视图；热区 105／137；键盘历史与箭头发光；按键位偏好摆位 |
| `ui/phaser/control-layout-viewport.ts` | `Ui/ControlViewports.cs` | 视口尺寸＋安全区内缩；只在窗口铺满屏幕时采用 `GetDisplaySafeArea`，窗口模式为 0 |
| `ui/story-ui.ts` 的 `renderSettings` | `Ui/SystemPanel.cs` 的 `PageSettings` | 标题居中于 x=473、行距 90、960×431 滚动区（内容高 700）；帧率显示／暴击光效／全屏／移动方式四行＋「操作设置」；页签高亮「系统」 |
| `menu-scene.ts` 的设置页 | `Ui/TitleScene.cs` 的 `RenderSettings` | 标签 x=38、按钮 x=270 的 190×67、行距 100；暴击光效／全屏／移动方式（原版标题页就没有帧率与操作设置两行） |
| `ui/phaser/control-layout-editor.ts` | `Ui/ControlLayoutEditor.cs` | 九个预览控件按实际落点铺开、拖动归一化写偏好、左上关闭图＋居中「恢复默认」、Esc 取消拖动并重摆 |
| `domain/enemy-stats.ts` | `domain/Combat/EnemyStats.cs` | 精英／队伍人数系数、命中与闪避基值、命中率／闪避率／物理减伤、基础经验与等级差修正（比率全千分数，取整向零） |
| `domain/enemy-roster.ts` | `domain/Combat/EnemyRoster.cs` | 实例键 `enemy-N`、登记／恢复／移除／移动、带血魔的快照、改血改蓝、改队伍人数（先算后写） |
| `domain/world-enemies.ts` 的 `selectMapSpawns` | `WorldEnemyRules.SelectMapSpawns` | 按主角等级取档、任务关键敌人豁免、整体不可生成时只回退一档 |
| `domain/world-enemies.ts` 的 `WorldEnemyRoster` | `domain/World/WorldEnemies.cs` | 刷怪点＋宝箱怪＋任务敌人的合并名单、可破坏物替换与重掷、`refresh` 增删、`source` 取真实身份 |
| `domain/quest-enemies.ts` | `domain/Story/QuestEnemyWatch.cs` | 进行中任务的击杀目标、`targetChanges` 转化目标与任务物品掉落来源，按任务簿版本缓存 |
| `content.ts` 的 `EnemySpawn`／`map.enemySpawns`／`map.breakableSpawn` | `MapDefinition.EnemySpawns`／`BreakableSpawn` | 2553 个刷怪点与替换类别按原名解析 |
| `session.ts` 的 `enemyStates`／`canSpawnEnemy`／`enemyDefeated` | `Session.EnemyVitals`／`CanSpawnEnemy`／`MarkEnemyDefeated` + `SessionState.Enemies` | 血魔、复活到期、永久死亡；换图重置普通怪、清宝箱怪与非永久状态；随存档往返 |
| `main.ts` 的 `MODE_SCENES`／`enterGame`／`startStory`／`resumeSlot` | `Main` + `WorldScene.TitleClassId`／`ResolveClassId` | 标题页 → 职业选择 → 世界；读档直接进世界并从存档取职业 |
| `domain/story-world.ts`（整文件） | `domain/Story/StoryWorld.cs` | 剧情世界状态机：物件登记／撤下、出口开关、旗标与选择、敌人禁用／换位／移除、队伍状态、遭遇战进度、当前落点、投影、快照校验 |
| `domain/actor-authority.ts` | `PlacementAuthority`（同文件） | 按 id 前缀解码 `registered`／`npc`／`story`／`static`，显式字段优先 |
| `story-world.ts` 的 `projectEntities` + `scene-visit.ts` | `WorldScene.SpawnMapActors` | 静态摆放掷出现判定 → 有效剧情摆放 → 剧情世界投影 → 场景节点（外观、朝向、可见性） |
| `StoryWorldPort`／world 命令 | `domain/Story/WorldCommands.cs` | 九种 world 命令解析成 `StoryWorldCommand`，不认识的记跳过清单 |
| `campaign.json` 的 `mapEntryPlacements` | `CampaignContent.EntryPlacements` + `Session.EnterMap` | 换图时按条件摆出人物，只活一次访问 |
| `domain/combat-state.ts` | `domain/Combat/CombatStateRules.cs` | 五种状态键（sleep/stun/immobilized/stealthed/damage-immune/ambush）推出的五项能力 |
| `domain/path-budget.ts` | `domain/Combat/PathBudget.cs` | 每渲染帧 512 个扩展，多个 AI 共享同一份额度 |
| `domain/combat-resources.ts` | `domain/Combat/CombatResources.cs` | 默认每脉冲恢复（成员 `trunc((960+36×等级)÷10)`、怪物 0）、法力消耗千分率、31 帧脉冲时钟与快照 |
| `world-combat.ts` 的 `recoverResources` | `WorldScene.RecoverResources` | 每脉冲给在场角色回生命（主角与怪物两档），脉冲末尾 `threat.decay()` |
| `world-combat.ts` 的击败经验 | `WorldScene.GrantDefeatExperience` | `calculateEnemy(...).experience` → `party.addExperience`；景物怪与非玩家击杀不计 |
| `domain/enemy-engagement.ts` | `domain/Combat/EnemyEngagement.cs` | 全图参战取「(宽+高)÷8+2」与自身察觉的较大者 |
| `domain/combat-threat.ts`（整文件） | `domain/Combat/ThreatLedger.cs` | 伤害／治疗／状态三条仇恨算式；账本 256 条容量、110% 换目标、嘲讽压到 80%、越距减半再扣 10、快照校验 |
| `domain/combat-threat-system.ts`（整文件） | `domain/Combat/CombatThreatSystem.cs` | 存在仇恨（等级+10）×角色权重、召唤物登场抬到 120%、`eligible` 过活动与隐身、`decay` 跳过当前目标 |
| `domain/enemy-ai.ts`（整文件，技能那段除外） | `domain/Combat/EnemyAi.cs` | `EnemyController`：五态状态机、仇恨选敌、闲逛掷骰、回家、跨帧 A*（128／帧、施法前同步 1024、闲逛 512）、180 毫秒重算、600 毫秒失败重试、释放条件表 |
| `world-combat.ts` 的 `buildEnemy` 端口 | `WorldScene.EnemyPort` / `EnemyThreatPort` / `ThreatPort` | 路径交给物理步、出生点、察觉边界、仇恨视图、`canFinishApproach` 看账本 |
| `world-combat.ts` 的 `updateEnemies` | `WorldScene.UpdateCombat` + `MoveEnemy` | 决策在逻辑帧、位移在物理步；寻路预算每渲染帧复位 |
| `domain/battle.ts` 的 `SkillAction`／`SkillEvent`／`CombatUnit`／`SkillTransition`／`BattleBuffEffect`／`BuffReaction` | `domain/Combat/SkillAction.cs` + `SkillActionJson.cs` + `BattleSemantics.cs` | 十一种事件、十二种结算单元、过渡／连射／冲锋／残影、增益效果体与六种反应；判别字段派发，认不出的值直接报错 |
| `battle.json` 的 `action` 字段 | `SkillCatalog.Action` + `SkillCatalog.Prepare` | 54 个主动动作在建目录时解析并编译（站位需求、特效／音效／召唤清单、逐帧索引） |
| `domain/skill-action.ts`（整文件） | `domain/Combat/SkillActionRules.cs` | 动画名、触发项、特效／音效／召唤清单、站位需求、逐帧事件、序列展开、连续施放的停止与跳过 |
| `domain/skill-action-compiler.ts` | `SkillActionCompiler`（同文件） | 编译派生字段；非连射动作的帧索引（spawn 按 [frame, until) 展开） |
| `domain/buff-effects.ts` | `SkillActionRules.BuffEffectNames` | 增益与它能创建的每个子增益引用的特效名（递归） |
| `domain/combat-cooldowns.ts`（整文件） | `domain/Combat/CombatCooldowns.cs` | 绝对截止帧、千分率缩放、快照只留未到点的、GM 无冷却开关不入快照 |
| `domain/skill-unit-sequence.ts`（整文件） | `domain/Combat/SkillUnitSequence.cs` | 单元→目标两层展开、失败目标跳过后续单元、设置属性单元豁免、16 目标上限 |
| `domain/skill-geometry.ts`（整文件） | `domain/Combat/SkillGeometry.cs` | 固定落点过渡的步进、召唤落点的八像素搜索 |
| `domain/combat-hit-resolution.ts`（整文件） | `domain/Combat/CombatHitResolution.cs` | 命中结算深度门、死亡动作排队到最外层、待判死在场的判定 |
| `domain/skill-reactions.ts`（整文件） | `domain/Combat/SkillReactions.cs` | 二十一种反应、十八个事件阶段、六种命令、已学反应收集、特效名收集、嗜血两段、逐阶段结算 |
| `domain/buff-reactions.ts`（整文件） | `domain/Combat/BuffReactions.cs` | 六种增益反应与事件/命令，`mana-on-physical-success` 走 `physical-success` 事件、队伍反应只取前三槽 |
| `domain/combat-reaction-pipeline.ts`（整文件） | `domain/Combat/CombatReactionPipeline.cs` | 十六步有序反应链与宿主端口；骰子次序与原版一致，落空/魔法盾挡提前收尾 |
| `domain/combat-runtime.ts`（整文件） | `domain/Combat/CombatRuntime.cs` | 动作时间轴（逐帧按攻速重算）、定时任务（4096 上限）、在途攻击、过渡、暂停主、控制器注册与快照 |
| `battle.json` 的 `reactionsByRank` | `SkillCatalog.ReactionsByRank` + `SkillReactionJson.cs` | 22 门技能各八档；伙伴成长档按原版清空 |
| `world-combat.ts` 的 `settleHit` 结算门 | `WorldScene.PlayerAttack` + `_hits` | 伤害、仇恨记账、死亡结算包在同一个 `Run` 里，死亡走 `DeferDefeat` |
| `domain/action-state.ts`（整文件） | `domain/Combat/ActionState.cs` | 概率门槛（1000 必成、其余对 1–999 严格小于）与状态单元的等级取值 |
| `domain/state-application.ts`（整文件） | `domain/Combat/StateApplication.cs` | 四个拒绝理由（无来源／概率／免疫／抵抗）、三个时长折算、15/10 帧龄换算与分支选择 |
| `domain/combat-conditions.ts`（整文件） | `domain/Combat/CombatConditions.cs` | 增益／状态存储、强度覆盖与叠层、帧计时与毫秒计时、周期脉冲回调、临时属性、资源上限缓存、属性与战斗视图、快照 |
| `domain/passive-skills.ts`（整文件） | `domain/Combat/PassiveSkills.cs` + `SkillCatalog.PassiveUnits` | 按职业技能顺序取被动单元、五种装备／隐身条件、等级越界钳两端 |
| `domain/combat-periodic.ts`（整文件） | `domain/Combat/CombatPeriodic.cs` | 七种周期效果 → 伤害／治疗／表现命令，血咒「先恢复再伤害」、血之盛宴改队伍恢复 |
| `combat-damage-source.ts` 的 `normalDamageForClass` | `CombatPeriodic.NormalDamageForClass` | 术士与祭司走魔法，其余走物理 |
| `domain/combat.ts`（整文件） | `domain/Combat/CombatController.cs`（重写） | 技能请求／手动接管／触发动作、扣蓝与冷却、冲锋、背后瞬移、捕获目标、连射整击边界、units 派发、`resolveCueTargets` 拆到 `CueTargets.cs` |
| `domain/combat-unit-execution.ts`（整文件） | `domain/Combat/CombatUnitExecution.cs` | 单元→目标两层展开的宿主：复用上一次目标、目标区域选点、逐单元准备数值、失败历史与收尾回调 |
| `domain/combat-effect-executor.ts`（整文件） | `domain/Combat/CombatEffectExecutor.cs` | 十二种单元分支、敌对伤害门与无敌门、等级取档、命中与吸蓝／治疗钩子 |
| `domain/attack-splash.ts` + `rect-distance.ts`（整文件） | `domain/Combat/AttackSplash.cs` + `RectDistance.cs` | 范围选点三分支、按角色池收集（16 上限）、矩形格距 |
| `domain/heal-target.ts`（整文件） | `domain/Combat/HealTarget.cs` | 治疗评分（13/10 放大）与按格距 +2 的选人 |
| `domain/party-buff-targets.ts` + `party-slots.ts`（整文件） | `domain/Combat/PartyBuffTargets.cs` | 三队伍槽、阵营与显示资格、0 表示不限距离 |
| `domain/target-charge.ts`、`rear-teleport.ts`、`mana-drain.ts`、`action-healing.ts`、`combat-tempo.ts`（整文件） | `TargetCharge.cs`、`RearTeleport.cs`（类名 `RearTeleportRules`）、`ManaDrain.cs`、`ActionHealing.cs`、`CombatTempo.cs` | 冲锋 A*（101 步上限）、四向背后搜索、吸蓝三段、治疗倍率、攻速周期 |

### 本轮新增（角色卡 · 队伍名册 · 技能成长）

这一轮把「主角的角色卡」和「队伍名册」整块搬了过来。上一轮之前，等级、经验、生命魔法、
技能点、能力点分散在 `Session`／`StorySkillProgression`／`PlayerAttributes` 三处，各记一份；
现在它们都收在 `BattleCharacter` 上，其余各处只读它——原版 `session.hero` 就是这么一份账。

| 参照原型 | 这里 | 状态 |
|---|---|---|
| `domain/character-stats.ts` 的 `BattleCharacter` | `domain/Character/BattleCharacter.cs` | 等级／经验／生命魔法／技能点／能力点／面板缓存全部照搬；面板按「背包版本 + 等级 + 面板版本」三键缓存 |
| `character-stats.ts` 注入给背包的 `BagRules` | 同上内部的 `CharacterBagRules` | 掷数值（身份串 `battle:职业:物品:实例编号`）、穿脱等级判定、`targetProblem`、`applyUse`、`enchant` 五条全接 |
| `character-stats.ts` 的 `enhancementSucceeds` | `BattleCharacter.EnhancementSucceeds` | `1+floor(x×998) < 阈值`；混沌卷轴先判成败（失败降一级、不耗耐久），普通卷轴第二次判定再升一级（总 +2） |
| `character-stats.ts` 的 `effectiveCharacterPanel` | `CharacterPanel.WithPassives` | 只改显示用的派生字段，`baseDefense`／`baseMagicResistance` 保持原始值 |
| `character-stats.ts` 的 `BattleCharacterState` | `BattleCharacterState` | 等级、五维分配、生命魔法、战斗上限、经验、药水点与已花点 |
| `domain/companion-progression.ts` | `domain/Party/CompanionProgression.cs` | 招募掷骰（`randomInteger`／`weightedIndex`／不放回抽）、技能位分组、品质权重、五维骰、技能等级按角色等级成长 |
| `companion-progression.ts` 的 `CompanionSkillProgression` | 同上 | 继承 `SkillConfiguration`，只重写「当前等级该有几级」与「写入只接受成长值」 |
| `domain/party.ts` 的 `CompanionMember` | `domain/Party/PartyRoster.cs` | 面板 = 职业基础 + 成长五维 − 2×基础 + 掷骰五维；装备读背包；战斗上限、经验、技能成长、AI 频率、反击档位 |
| `domain/party.ts` 的 `PartyRoster` | 同上 | 十八格佣兵名册、两个上阵位、候补、操控切换、倒下环形换人、复活（圣文／普通卷轴／改良卷轴）、放逐、剧情入队离队、佣兵团技能合并、存档往返 |
| `skill-configuration.ts` 的 `captureState`／`restoreState` | `SkillConfiguration.CaptureState`／`RestoreState` | 职业 → 等级表、职业 → 快捷组页码 |
| `domain/story-skills.ts` | `domain/Character/SkillProgression.cs` 的 `StorySkillProgression` | 改为持有角色卡：技能点读 `hero.skillPoints`、背包读 `hero.bag`、初始化调 `hero.resetSkillPoints()`；新增 `ApplyItem`（技能书／洗点／卓越灵药） |
| `battle.ts` 的 `skillForGrowth` 伙伴分支 | `SkillCatalog.SkillForGrowth` + `SkillDefinition.WithGrowth` | 用 `skill.companion` 覆盖 `ranks`／`action`／`requiredInvestedSkillPoints`，并清掉只属于主角的后续动作、被动单元与逐级反应表 |
| `session.ts` 的 `session.hero` / `session.party` | `Session.Hero`／`Session.Party` | 等级与经验改读角色卡（没有角色卡的会话仍用兜底值）；`GroupModifiers()` 优先读名册 |
| `session.ts` 的 `applyActorCommand` | `StoryCommandExecutor.ApplyActorCommand` | 剧本里的 `party-join`／`party-leave`／`party-control`／`health`／`mana`／`equip`／`unequip-destroy` 七种命令全部落地（此前一律记进跳过清单） |
| `character-stats.ts` 的 `itemRandom` 副本语义 | `ItemInstance.Clone`／`Bag.CloneInstance` | 数值也深拷贝：界面拿到的副本改词条不再回写背包 |
| `character-stats.ts` 的 `targetProblem` 里 `use.maxLevel && …` 口径 | `Bag.ApplicationProblem` | 卷轴内容里 `maxLevel: 0` 表示「不限等级」，不再被当成「要求 0 级」 |
| 技能页的「AI 设置」页（`renderSkillAi`） | `Ui/SkillPanel.cs` 的 `DrawAi` | 两列主动技能、两列标题、两条压暗竖条、每格右侧的频率按钮（0／1／2 回绕） |
| 技能页的「设置」页（`renderSkillSettings`） | 同上 `DrawSettings` | 自动反击三档（当前档不透明、其余 0.55）、主角专属的「技能点初始化」+ 原生确认弹窗 |
| 技能页／人物页的左栏队伍列 | `Ui/SkillPanel.cs` 的 `DrawPartyColumn` | 按上阵名单铺格、点格切换操控；佣兵用职业图，主角与剧情同伴用立绘小图 |
| 背包「使用」的分流 | `Ui/BagPanel.cs` 的 `UseItem` | 招募走名册、复活走队伍流程、其余交背包；技能书与洗点的效果经 `SkillUseHandler` 进技能进度 |

新增测试（`godot/tests/Program.cs`，共 16 条）覆盖：面板缓存三键、经验跨级与满级、能力点与技能点余额、
战斗上限的覆盖语义、穿脱与掷骰保留、强化与宝石词条只并一次、混沌卷轴的两次判定、法杖魔攻百分比、
招募与名册、经验与复活、剧情入队离队、名册满员、品质权重与技能成长、佣兵团技能、上阵与倒下换人、
复活圣文与改良卷轴、存档往返、资源投影、非法随机源、技能成长两种身份、技能点账本、物品用途分流、
剧本演员命令。域测试从 92 条增至 **117 条，全部通过**。

## 本轮：存档域层（对照 `src/domain/save-game.ts` + `src/application/saved-game.ts`）

- **`domain/SaveGame.cs`**（逐条照搬 `save-game.ts`）：`SaveGameStore` 常量（`ManualSaveSlotCount = 10`、
  `SaveFormat = 37`、`LegacySaveFormats = [36,35,34,33]`）、`SaveSlotRef`（序号或 `Auto`）、
  `SaveSlotLabel`、`SaveSummary`、`SaveGame`、`SlotReading`／`SlotSummaryReading` 三态、
  `ISaveStorage` 与 `NoSaveStorage` 兜底、`SaveNameMaxLength = 12` 与 `SanitizeSaveName`、
  `SaveSummary` 汇集、`CaptureSaveGame`／`RestoreSaveGame`、`SaveSlots`
  （键名 `inotia4.story.v1.slot0`／`.auto`、`Peek` 按原始字符串缓存摘要、`Inspect`、
  `Write` 沿用旧名、`Erase`／`Rename` 只对手动槽开放）。
- **`domain/SessionState.cs` + `Session` 扩展**（对照 `session.ts` 的
  `captureStateWith`／`capturePersistentState`／`restoreState`）：会话现在挂
  `Journal`（任务簿宿主）与 `Skills`（技能进度），`CaptureState` 汇集任务簿、金币、游戏时间、
  背包、角色卡、技能、队伍、商店八个已实现的子系统；`CapturePersistentState` 写档前剥离 GM 调试钉；
  `RestoreState` 先验「存档与当前角色一致」，再逐子系统恢复（校验在各子系统自己的
  `RestoreState` 里）。
- **`domain/SavedGameUpgrades.cs`**（照搬 `saved-game.ts`）：四代升级链 33→34→35→36→37、
  升级在深拷贝副本上进行（`structuredClone` 用 JSON 往返等价）、`MigrateLegacyItems`
  把已删除道具（五种骰子、`stats-reset-spell`）丢弃并把扩容背包换成对应药水、同时清格位与快捷栏引用。
- **`scripts/Application/FileSaveStorage.cs`**：`ISaveStorage` 的文件实现，键落 `user://saves/` 下，
  对应原版 localStorage。
- **测试**：新增 8 条（名字清洗、槽键与保护、读槽三态、写读改擦、升级链去重、旧道具迁移、
  会话快照 JSON 往返、SaveSlots 全链路），共 125 条全绿。

**本轮的已知差异**（都源于 Godot 版会话只实现了部分子系统）：

- `SessionState` 没有 runtime／receipts／factSequences／resourceRecovery／combatClock／
  cooldowns／frenzyAnimations／questItemGeneration／partyItemChance——那些系统搬进来时逐个补字段。
  升级链里 33→34（runtime 版本）与 35→36（场景快照重复演员）只推进版本号，没有可迁移的状态；
  `MigrateLegacyItems` 只覆盖背包、快捷栏与货架，收据与地面掉落两处缺席。
- 原版 `SaveGame.World` 是场景快照（`StoryWorldViewSnapshot`）；Godot 版还没有世界快照系统，
  先用原始 JSON 原样透传，写进去什么读回来还是什么。
- 原版存档 JSON 是 camelCase，这里用 `SaveGameStore.JsonOptions`（camelCase）保持同形；
  但 Godot 版的档由 Godot 版写，还没有与原版 TS 存档互读的实测。
- `prepareSavedGame` 的完整版（职业校验之后的世界校验、场景快照一致性）待世界快照系统接上。

## 本轮：存档场景层接线（对照 `src/application/auto-save.ts` + `main.ts` 的 startAutoSave）

- **`domain/AutoSave.cs`**（逐条照搬 `auto-save.ts`）：`AutoSaver` 四种触发
  （进图／剧情事件完成／任务接取完成／定时）合并低频写入，去抖 1200ms、最小间隔 2000ms、
  重试 2000ms、定时默认 300 秒；`FlushForBackground` 跳过间隔同步写。原版用
  setTimeout/setInterval，这里把时间改成调用方喂进来的毫秒数（`Update(nowMs)` 每帧驱动），
  行为等价且能脱离引擎测试——因此这个类放在域层（原版在 application 层，但它本来就不碰 DOM）。
- **WorldScene 接线**（对照 `main.ts` 的 `startAutoSave` 端口组）：`Session` 现在挂上
  `Journal` 与 `Skills`；`SaveSlots` + `FileSaveStorage` 落 `user://saves/`；
  `AutoSavePorts.Capture` 是手动保存与自动存档共用的唯一捕获口（原版 `captureSaveRecord`），
  摘要在存档时就展开职业名与立绘键；`Locked` = 演出中或任一菜单页开着；
  `_Notification`（窗口关闭／Android 后台）触发同步写。触发点：`LoadMap` 完成后
  （map-entry）、`_journal.MarkEventDone` 后（story-event）、任务簿版本变化且任务接取/完成
  （quest，原版 `watchQuests` 的订阅改为每帧按版本号增量比较）、定时（timer）。
- **实测**：`--autoplay --hold` 跑 25 秒后 `user://saves/inotia4.story.v1.auto.json` 落盘，
  49KB：format 37、摘要（黑暗骑士／黑暗骑士团营地／立绘 kiyan）、session 八个子系统
  （背包 3 实例 + 2 件初始装备、505 条任务状态、技能/队伍/商店），world 记最小落点。

**本轮的已知差异**：

- 自动存档的 `World` 字段目前只记最小落点（`SaveWorldPlaceholder`），等世界快照系统接上后
  换成完整场景快照。
- 读档流程还没做：自动槽写了没人读。系统页（手动槽界面）与标题页读档是下一步。
- 原版 `enabled()` 里的 `debugFocusQuest`（GM 调试现场停写）没有对应物——Godot 版还没有
  GM 调试现场机制；竞技场演示局（`--arena`）不写。

## 本轮：系统页与存读档界面（对照 `src/ui/story-ui.ts` 的 system/save/load 三页 + `save-board.ts`）

- **`domain/SaveBoard.cs`**（逐条照搬 `ui/phaser/save-board.ts` 的纯逻辑部分，放进域层是为了
  能脱离引擎测试）：`SAVE_BOARD` 几何（668×530 面板、634×150 行、166 行距、17 内缩、668×184 行框）、
  `SaveBoardLayout`（自动槽 56 起、列表 222 起、滚动区 386 高）、`NewestFirstSlots`
  （按写入时间倒序、空槽与坏档按槽号垫底，每槽只读一次）、`RowTitle`、`FormatSavedAt`
  （本地时区手工补零）。立绘高 126、EMPTY 图 173×68、行内控件列宽 96+20 也照抄。
- **`domain/SavedGameUpgrades.PrepareSavedGame`**（照搬 `prepareSavedGame` 的可搬部分）：
  升级到当前版本 → 迁移旧道具 → 职业存在性校验 → 落点（地图存在、摘要地图一致、坐标有限、
  朝向四向）校验；原版的新建会话改由场景层做（Godot 会话由 WorldScene 装配后走
  `RestoreSaveGame`），场景快照两段校验缺席（世界 JSON 透传，等快照系统）。
- **`scripts/Ui/SystemPanel.cs`**：系统页（保存游戏／读取存档／设置／返回主菜单四项，
  间距按条数收缩）+ 存档槽/读取存档两页（自动槽置顶只读，手动槽滚动区 newest-first；
  行内画立绘、自定义名、地图名、LV·职业、存档时间；空槽画 EMPTY 图；有存档（含坏档）
  的行右上角画一枚删除叉，空槽与自动槽没有）。确认弹层三条（读取覆盖进度／覆盖存档／
  删除不可恢复）与提示弹层（保存成功/失败/当前地图无法存档）走 `PanelGfx.NativeMessage`。
  页签只在系统页画（save/load 两页没有页签，原版同）。存档板按 1024×640 整块画布定位
  （`saveBoardOrigin`：668 宽居中 x=178、自动槽 56 起、列表 222 起），不能套内容块的 (32,172)；
  顶部页签调的是场景层的 `ShowMenuPage`（原版全局 `show(page)`），不是面板自己的子页切换。
- **WorldScene 接线**：`ShowMenuPage` 增加 system/save/load 三页；捕获口收敛为
  `CaptureSaveGame()`（自动存档与手动保存共用，原版 `captureSaveRecord`）；`_currentSaveSlot`
  记最近一次手动保存的槽（删除时清掉，原版 `app.saveSlot`）；读档 `LoadFromSlot`：
  Inspect → PrepareSavedGame → 关全部面板 → RestoreSaveGame → 按存档落点 LoadMap。
- **实测**：`--autoplay --hold` 冒烟（临时旗标，验后已删）：写槽 0 后金币 +1234 再读档，
  金币回滚到存档值、按落点重新进图；132 条域测试全绿；exitcheck 回归通过。

**本轮的已知差异**：

- 游戏内读档是**原地恢复**：世界快照（敌人、宝箱、剧情现场、地面掉落）不在存档里，
  读档进图后地图是初始状态；原版是整个场景按快照重建。等世界快照系统接上后换 prepare/install 两段式。
- 系统页的「返回主菜单」当时还只是打印「未实现」（标题页链路后来接上了）；「设置」这一轮已落地。
- 原版改名用手机系统键盘（`prompt.show`）。**改名入口按用户要求去掉了**（2026-11-12）：
  存档行右上角只留一枚删除叉，不再有改名按钮与取名弹层；`SaveSlots.Rename` 与
  `SanitizeSaveName` 仍留在域层（旧档里的自定义名字照旧显示，读档、覆盖、迁移都不受影响）。
- 原版 `busy`/`request` 的读档中断保护（AbortController）属于场景替换管线，原地恢复用不上。

## 本轮：队伍页

- **对应原始文件**：`src/ui/phaser/party-panel.ts`（221 行整文件）＋ `story-ui.ts` 里
  `renderParty`／招募成功跳页（`confirmOperation` 的 `page='party'`）两处调用口。
- **产出**：`scripts/Ui/PartyPanel.cs`（面板）、`WorldScene` 的 `ToggleParty`／页签 case／
  Esc 与点击拦截、`BagPanelContext.Recruited`（招募成功关背包跳队伍页并选中新人）。
- **版面照搬**：左列主角与剧情伙伴（52×65 一格、阵亡压 45% 不透明度）、两页九宫格佣兵名册
  （127×114 一格、`party-frame` 外扩 7、`party-deployed` 角标、空槽 `party-empty`）、
  右侧 409 宽详情栏（`UI_DrawBorderRect` 不铺底、圆角带 (516,136,341,101) 强度 50）、
  三枚竖排页签（能力／装备／技能目录，无成员 40%、非当前 55%）、佣兵的
  「加入」「踢出」「放逐」三枚按钮（底图 225×78 压 197×52 命中区；**底图自带文字**，
  原版走 bare 只贴图，所以不要在上面再叠标签）。
- **人物能力页签**：等级／职业／姓名居中、五行两列五维（数值白色右对齐）、生命／魔法／经验三条槽
  （底板 243×37、填充按比例裁切、右侧百分比）。
- **装备页签**：立绘居中（见差异）、十个装备槽（`inventory-slot` 底、有物品 64 图／空槽 48 图）、
  点槽与「更换装备」都跳背包页。
- **技能目录页签**：三列标题、格子按 `skillPositions` 铺（列距 91、行距 89）、外圈 `skill-slot` 外扩 9、
  等级角标 `skill-rank`+数字、未开放格 `party-skill-unavailable`、未学习遮罩 `skill-locked`；
  佣兵另有「佣兵团」两格（273, 20+index*178）。滚动位置重绘后恢复（与技能页同一套 SetDeferred）。
- **三种弹层**（718×415 居中）：放逐确认（头像＋两句文案＋取消／确定，失败原因留在弹层里）、
  技能详情（成长档 `SkillForGrowth(id, companion: true)`，主角读本体；等级／上限按
  `skillCaps`）、佣兵团技能说明。弹层开着时 Esc 先收弹层（`PartyPanel.Escape`）。
- **上阵／候补／放逐的禁用条件照原版**：加入队伍要求上阵不满 3 且未阵亡；移出队伍要求未阵亡；
  放逐要求已上阵（上阵时不能放逐，先移出）。动作直接调 `PartyRoster.Reserve`／
  `DeployFirstAvailable`／`Dismiss`，被拒的原因原样显示在错误行 (70,434)。
- **调试旗标**：`--menupage party`（走页签同一条路）、`--partytab <info|equipment|skills>`、
  `--partydismiss`（照 `--status` 的模式，配 `--shot` 核版面）。
- **实测**：132 条域测试全绿；`--autoplay --exitcheck --menupage party` 无异常、切图成功；
  四张截图（能力／装备／技能目录／放逐弹层）版面逐项核对无误。

### 队伍页相关的差异

- **装备页签的人物预览没搬动画**。原版先试 3 倍的 `idle-south` 待机动画（`createCharacter`），
  纹理没就绪才退回立绘；Godot 版还没有角色动画预览这一层，直接画立绘（与原版的退回分支同款）。
- **`preparePartyMember`（选人时的异步立绘准备）没搬**。原版资源要后台补载，选中后等回调重绘、
  失败写错误行；Godot 的纹理是按需同步解码的（`TextureCache`），选人不需要等待，这条链路整段省略。
- **「更换装备」「技能与自动战斗设置」跳页还没带成员**。原版跳到背包／技能页并把
  `selectedMemberId` 换成这位成员；两页还没认 `selectedMemberId`（待办第 1 条），
  现在只切页。招募成功后的「跳队伍页并选中新人」已接（`BagPanelContext.Recruited`）。
- **队伍页没有过渡期快捷键**。原版菜单就没有队伍页的快捷键，只能从页签进；
  `I/K/C/Q` 是其他四页的过渡期替代，这一页不新增。
- **弹层正文的行高是 Godot Label 实测的**（`GetMinimumSize`），与原版 canvas 测量同口径；
  技能详情每行的间距（描述 15、条目 10）照原版数值。

## 本轮：人物页／背包页认 `selectedMemberId`

- **对应原始文件**：`story-ui.ts` 的 `member()／actor()／memberArt()／memberPartyIcon()／
  drawPartyColumn()／selectMember()`，`renderStatus` 与 `renderBag` 里按成员取数的各处，
  以及装备操作带 owner 的调用点。
- **产出**：`scripts/Ui/MenuMember.cs`（`PartyMemberView` 成员视图 + `PartyMembers` 取值工厂 +
  `MenuMemberColumn` 队员栏）、`StatusPanel` 与 `BagPanel` 的成员化、`WorldScene` 的
  `_menuMemberId` 与 `SelectMenuMember`。
- **队员栏照原版 `drawPartyColumn` 逐像素**：三个 104×113 的成员按钮（(8, 49+index×113)），
  头像 86×96 落在框内 +(9,9)；空上阵位只画框。点哪一格就切到那位成员身上，页面不变
  （原版 `selectMember` 不改操控）；人物页在加点视图里还挂着没写回的点数时，先按「勾」写回再切人
  （原版这里是一次确认框，见下面的差异节）。
- **人物页按成员读**：立绘（佣兵用职业图，原版 `memberArt`）、等级／职业／姓名、三条槽按
  成员当前生命魔法与经验（此前主角固定显示满值）、五行属性行按成员面板；
  加点圆钮 `disabled:!hero`、`toggleAllocation／resetAttributes` 对非主角直接返回、
  「能力点: 0」照画。主角总览的战斗数值仍按「已分配五维」现算。
- **背包页按成员读**：装备槽 `equipmentFor(owner)`、物品菜单的穿脱判定与动作带 owner
  （`equippableSlots／emptyEquipSlot／equipProblem／equip／unequip`）、仅主角可用的道具
  在非主角时拒绝（`BagMenu.Build` 的 `isPlayer`）、预览洞里主角用职业预览立绘、伙伴用小图、
  快捷栏按成员现算（主角仍走技能进度那份，页码跟着走）。
- **跳转口径**：队伍页「更换装备」「技能与自动战斗设置」现在把成员 id 带过去
  （`_menuMemberId`），背包页立即生效；技能页还没认（见待办第 1 条）。
- **实测**：132 条域测试全绿；`--autoplay --exitcheck` 回归通过；人物页／背包页截图核对
  （队员栏三格、主角数据不变、背包网格与金额正常）。

### 人物页／背包页相关的差异

- **加点的二次确认去掉了（2026-11-12 按用户要求）**。原版点那枚勾钮会先弹一个
  「确定按当前分配增加能力？」的确认框（`requestAllocationExit`），点「确定」才写回角色；
  现在勾钮点了就直接写回并回到属性总览，切队员栏也会先按同一条路写回。
  点数怎么记账、被角色拒绝时怎么还原，都还是原口径（`AttributeAllocation` 没动）——
  少的只是「再问一次」这一步。放弃这一轮增量只剩两条路：按「−」退回去，或按 Esc 收页。
- **战斗数值栏没有叠成员修正**。原版非主角（与主角）的战斗数值还要过
  `memberCombatModifiers`（技能被动、佣兵团加成、成长档），那层在 `party-combat.ts`，
  属于战斗系统重写范围；伙伴这一格暂按它缓存的面板现值显示。
- **背包页的人物预览没有动画**。原版先试按成员合成的待机动画，Godot 版还没有动画预览层，
  主角画职业预览立绘、伙伴画小图（即原版纹理未就绪时的退回分支）。
- **技能页还没成员化**（见待办第 1 条）：技能目录仍读主角、队伍列仍是「切换操控」；
  人物页与背包页已对齐。

## 本轮：技能页的成员化

- **对应原始文件**：`story-ui.ts` 的 `renderSkills`／`renderSkillDirectory`／`renderSkillAi`／
  `renderSkillSettings`／`renderSkillAside`／`renderSkillMenu`／`shortcutBar()` 里按
  `selectedMemberId` 取数的各处。
- **产出**：`SkillPanel` 全面改读 `SkillPanelContext.Member`（当前选中的队员，与人物页／
  背包页共用 `_menuMemberId`）；`PartyMemberView` 补 `Source` 与 `Companion` 两个字段。
- **队伍列换成人物页同款**（原版三页共用 `drawPartyColumn`）：104 宽三格、点格只换面板
  读谁不改操控（此前技能页是 52 宽小列且点了会 `SwitchControl`，那是过渡期的偏差，已纠正）。
- **技能目录按成员**：格子等级读成员的技能配置（主角 `session.skills`、伙伴它自己的成长表）、
  职业表按成员的 `classId`、说明区的技能定义按 `SkillForGrowth(id, companion: true)` 取成长档、
  描述截到伙伴自己的 `skillCaps` 上限、下一级预览按上限裁剪。
- **标题带三分支**（原版 763 行）：主角「技能点: n」、剧情伙伴「伙伴技能」、佣兵「佣兵技能」。
- **「学习」只对主角出现**（原版 `if(progression)`）；伙伴在说明区改看「学习级别： LV n」
  （下一级所需角色等级，原版 `companionLearningLevel`）。`SkillDetailLines` 的伙伴重载
  域层早就备好，这轮才接上。
- **「技能点初始化」只对主角**（原版 `selectedMemberId!=='player'` 时整段跳过）。
- **快捷键按成员**（原版 `shortcutBar()`）：主角走技能进度那份（页码持久），伙伴在背包里按
  owner 取一份（`ShortcutBar.For` 落盘持久）；登记屏与「取消快捷键」都写当前成员的栏。
- **实测**：132 条域测试全绿；`--autoplay --exitcheck` 回归通过；技能页截图核对
  （队员栏三格、标题带「技能点: 0」、目录与说明区、学习／快捷键按钮）。

### 技能页相关的差异

- **AI 频率与反击档位读写当前选中成员**（与原版同口径），但「谁在被操控」现在只由
  战斗侧的换组/登机改变——菜单里没有任何页面会改操控，这与原版一致
  （原版菜单同样不改操控，操控切换在操作区的换组钮，还没搬）。

## 本轮：读档开局（`--continue`）

- **对应原始文件**：`main.ts` 的 `resumeSlot`（经 `SavedGameLoader.load`）里
  prepare/install 两段的核心：`app.saves.inspect` → `prepareSavedGame` → 恢复会话 →
  按存档落点 `scene.start(SCENE_KEYS.world, …)`，以及 `app.saveSlot` 的记录规则。
- **产出**：`WorldScene` 的 `--continue <槽>` 启动参数与 `TryParseSlot`
  （`auto` 是自动槽、`0`–`9` 是手动槽）。读档核心复用游戏内读档的
  <see cref="LoadFromSlot"/>：inspect → `PrepareSavedGame`（升级链、迁移、落点校验）→
  `RestoreSaveGame` → `LoadMap(存档地图, 落点, 朝向)`；手动槽写入 `_currentSaveSlot`
  （自动槽不算，与原版 `app.saveSlot` 同规则）。
- **实测**：给自动存档做金币标记后 `--continue auto` 开局，背包页金额恢复为标记值、
  等级与地图为存档落点（黑暗骑士营地）；`--autoplay --exitcheck --continue auto` 全程
  走完剧情链路并切图成功——恢复后的任务簿状态正确，剧情不会重播已完成的演出。
- **失败路径**：槽号无效或读档失败时打印警告并**退回新开局**
  （原版失败会留在标题页保留入口——Godot 还没有标题页场景，见差异）。

### 读档开局相关的差异

- **入口是启动参数不是标题页**。原版入口在 menu scene 的存档列表（save-board 那一套），
  Godot 还没有场景切换体系与标题页；`--continue` 是这条通路的调试/启动入口，
  标题页等场景体系那轮一起做。
- **prepare/install 两段式没拆**。原版先准备候选会话、旧场景停稳后才安装，菜单取消信号
  只持有准备阶段（AbortController）；Godot 是单场景同步装配，没有可被取消的间隙，
  两段合为一段，中断保护（`busy`／`isCurrent`）无从谈起。
- **世界快照仍缺席**：存档里只有落点，敌人、宝箱与剧情现场进图后是初始状态
  （与游戏内读档同一条已知差异）。

## 本轮：操作区 HUD

**对应原始文件**：`src/ui/phaser/action-controls.ts`（控件本体）、
`src/ui/control-layout.ts`（默认键位与 resolver）、`src/rendering/action-controls.ts`
（handlers 语义）、`src/ui/phaser/control-layout-viewport.ts`（安全区视口）。

- **域层 `domain/Ui/ControlLayout.cs` 补全**：`ControlLayoutPreferences`（玩家拖过的键位，
  格式对齐原版 localStorage 版本 1，0–1 归一化坐标，非法整份弃用；存储走读写端口，
  Godot 侧落 `user://control-layout.json`）；`ControlLayoutResolver.Resolve` 完整版
  （安全区内缩、覆盖项 `Fit` 约束、`Normalize`）；`ControlIds`／`ControlViewport`／`ControlPlacement`。
- **`scripts/Ui/ActionControls.cs`（新建）**：普攻大钮 159×160（`button`／`button-pressed`）、
  六格快捷位 94×94（`slot-shadow`＋`slot-ring`／`slot-pressed`，技能内图 75、物品内图 64、
  物品数量角标 38×40 在 (32,23)）、换组钮 75×75（`swap`／`swap-pressed`）；按下叠层走
  叠加混合（原版 `pressedAdd`）；图标只在内容或尺寸变了才重建；未就绪的格子压暗 40% 且停点击。
- **WorldScene 接线**：attack → `PlayerAttack()`；item → 背包第一件实例走同一份 `Bag.Use`，
  失败原因即时弹在屏幕下方（原版 `ui.showInstant` 的 toast，2.5 秒收掉）；swap →
  `configuration.NextShortcutPage(classId)`（换快捷页，不是换操控）；每帧按当前操控成员
  重画六格（主角走技能进度那份快捷栏，伙伴按 owner 现取）；HUD 只在世界可操控时露出
  （面板／对话／选项／弹窗／剧情演出任一在前面就收起）。
- **面板打开时 HUD 收起**已实测（背包页右下角无残留）；世界画面的布局与图标/角标
  逐像素核对过（放大截图）。

### 操作区 HUD 相关的差异

- **技能格恒禁用**：战斗施法系统未迁，技能格 `enabled=false`——与原版「无战斗系统时」
  同款行为；施法迁入后按 `combat.skillSlotAvailable`＋蓝量接线。
- **物品冷却扇形还没画**：`session.recovery.cooldown()` 已经迁完（`RecoveryItems.Cooldown`），
  但快捷格上的深色扇形＋亮边（原版 `paintFan`）还没接；现在只有「还在冷却」的文字提示。
- **数量角标字号 15**（原版 18 号带按内容缩放，Godot Label 没有现成的自动缩字号）。
- **按下态的指针拖出**：原版有全局 `pointerup` 清理，Godot `ButtonUp` 只在按钮上释放时
  弹起；拖出再松开会留高亮到下一次按下。
- **普攻钮按下触发一次** `PlayerAttack()`（原版另有按住连击的 `BasicAttackRepeat`，属战斗系统）。
- ~~键位「拖动改键位」编辑器属设置页那轮~~：**已补上**，见「本轮：设置页、移动控制器与键位编辑器」。

## 本轮：标题页场景

**对应原始文件**：`src/scenes/menu-scene.ts`（标题页）、`src/main.ts` 的
`enterGame`／`returnToMenu`／MODE_SCENES（场景切换）、行画法此前已随 save-board 抽到域层。

- **根切换器 `scripts/Application/Main.cs`（新建）+ `scenes/Main.tscn`**：主场景从 World.tscn
  换成 Main.tscn。默认落标题页；带调试旗标启动时直接进世界（回归管线全部不动）。
  标题页点存档/空槽后整树换成世界场景（`TitleResume`／`TitleNewSlot` 两个入口属性）；
  世界系统页的「返回主菜单」经 `TitleRequest` 回调换回标题页（原版 `returnToMenu`）。
- **`scripts/Ui/TitleScene.cs`（新建）**：主页／存档槽／环境设置三页共用一块 1200×640
  设计画布（原版 `UiSurface(1200,640)` 等比缩放居中），背景图盖满窗口 cover 缩放。
  - 主页：logo、左右副标题、开始游戏（→存档槽页）、环境设置、挑战模式（原版就是禁用占位）、
	右下角版本号 v0.0.1 与同人声明。
  - 存档槽页：自动存档置顶（有存档即可读）、十个手动槽滚动区按写入时间倒序、
	有效档可读、空槽可开始新游戏、坏档与有效档右上角都有删除叉、**空槽点下去直接在那格开始新游戏**（原版 `enterGame(slot)`）、
	左上关闭钮。行画法抽到共用的 `SaveRowView`（原版 `drawSaveBoardRow` 本就两处共用），
	系统页同步改走它；立绘对旧档缺失容错（少一张画不让整页失败）。
  - 环境设置页：面板框与滚动区照原版；音乐／音效／暴击光效／全屏／移动方式五行都能用
	（音频两行是本轮补的）。
  - 删除确认弹层照游戏内系统页同一套流程；改名入口已按用户要求整块去掉。
- **存档摘要修正**：`SaveSummaryOf` 此前存的是立绘**键**（"kiyan"），原版
  `playerPortrait()` 存的是解析后的立绘**路径**——已改为经 MenuPanels portraits 表解析，
  游戏内存档的立绘从此能画出来；标题页顺带暴露并修掉了这个隐患。
- **调试旗标**：`--titlepage <home|slots|settings>`（看版面）、`--titleplay <auto|new|0-9>`
  （自动开局，配合 `--autoplay --exitcheck` 走「标题页→世界」完整链路）、Main 侧 `--shot`。
- **动态背景 `scripts/Ui/TitleBackdrop.cs`**：魔法阵是静态的 1200×640 整图
  （`assets/ui/title-menu/background.png`，盖满窗口 cover 缩放），活的只有六层烟雾——
  落点与贴图逐条照反汇编（`SO_REVERSE.md` §19.4 的表：左簇 162/197/237、右簇 730/750/785，
  A–D 用图集 80 的 idx 1、E/F 用 idx 2），透明度数值来自 `domain/Ui/TitleAnimation.cs`
  （六组振荡器，参数照 §19.2，6 条回归用例守着）。
  默认走一条 9 秒的慢波（同一侧上／中／下三档错 1/3 周期、右侧反相）；
  每层**原地自转**（8～13 度/秒，左右两簇反向）、整簇**慢漂移**（半径 42、24 秒一圈）、
  **缩放呼吸**（±5%）。这几项都是表现层的处理——背景图本身烘着静态烟，
  只做明暗等于静止（实测两帧全屏平均差只有 0.2/255）。
  `--plumeexact` 换回反汇编那六组逐格推进，`--noplumes` 关掉烟雾看魔法阵有没有接缝。
  哪些是逆向、哪些是观感补的，见 §19.9。
- **验证**：132 条域测试全绿；三条链路 exitcheck 全过——标题页读档开局、标题页新开局、
  调试直进世界（`切图成功：shadow-forest-west`）；主页／存档槽页／设置页截图逐项核对。

### 标题页相关的差异

- ~~环境设置只有「全屏」~~：**已补齐**暴击光效、移动方式（含十字键）与音乐／音效两行。
- **版本号点击切 GM 调试**未搬（Godot 版还没有 GM 面板）。
- **prepare/install 两段式依旧合一**：单树同步装配没有可取消的间隙（与前几轮同一条）。
- ~~职业选择场景（class-select）没搬~~、~~空槽开局不落职业选择~~：**都已补上**，
  见下面的「本轮：职业选择场景与开局装配」。

## 本轮：掉落域层

**对应原始文件**：`src/domain/drops.ts`（掉落目录与结算）、`src/domain/loot-pity.ts`（温和保底）、
`src/domain/ground-loot.ts`（地面掉落库）。

- **`domain/Drops.cs`（新建）**：目录类型与全量校验（任务掉落、装备池、敌人规则、宝箱与景物、
  随机池、v3 的章节带/稀有度/保底配置）+ 结算核心——槽位判定用原版公式
  `floor(floor(2×基础×怪物等级/(怪物等级+玩家等级))×(1000+itemChance)/1000)`，
  槽位次序照原表（money→equipment→consumable→…→unique→fixed）；装备等级窗口、
  固定掉落千分权表、unique 按等级上限筛选、容器（宝箱/景物）把参与结算的玩家等级封顶到容器等级、
  章节带稀有度缩放。`RollEnemyDrops`／`RollQuestDrops`（1..99 闭区间阈值）／
  `RollBreakableLoot`（box 有 49/1000 换幸运箱）／`RollEnemyLoot`（threat 分层 profile）／
  `RollChestLoot`／`FirstBossGuarantee`。
- **`domain/LootPity.cs`（新建）**：按成员与宝箱的连败计数、装备/稀有双计数、
  Boss 首杀一次性保底、快照往返与计数校验。
- **`domain/GroundLoot.cs`（新建）**：`GroundLootStore`——按图索引、每图 64 件封顶淘汰最旧、
  飞行抛物线状态按帧推进、附近 12px 拾取（飞行中的不掉）、剧情接管前全拾、
  快照往返。`DropReward` 的 JSON 转换器与原版同形（`{kind:"item"|"money", …}`），
  已挂进 `SaveGameStore.JsonOptions`；`DropRoll` 品级快照可序列化。
- **`Session` 挂上 `GroundLoot` 与 `LootPity`**，随 `SessionState`（`groundLoot`／`lootPity`
  两个新字段）进存档；旧档没有这两个字段就保持空库。
- **`DropChoice` 手动转换器**：池子里的选项「字段存在但为 null」（＝这一格什么都不掉）
  与「字段缺省」必须区分开，`JsonElement?` 做不到，用手动读对象。
- **`ContentLoader.Drops`**：读 `content/drops.json` 即做全量校验；真实目录
  （v3、550 个敌人、6 张池子、6 段章节带）整份通过。主线走查（`--mainline`）开头
  会先打掉落目录校验结果。
- **测试 +8**：目录校验正反例、金币金额公式（level 5 → MoneyGain(5)=50）、
  任务掉落阈值闭区间、景物掉落等级封顶、装备槽保底必中、保底连败/清零/首杀、
  地面库拾取/飞行/封顶/快照往返、奖励 JSON 往返。

### 掉落域层相关的差异

- **世界接线**（本轮已完成，见「本轮：掉落的世界接线」）。
- **`DropReward.ItemDrop.Instance`（成品实例直发）**：随存档保留；剧情直发成品实例的
  路径随宝箱/奖励系统补。

## 本轮：掉落的世界接线

**对应原始文件**：`src/scenes/world-scene.ts` 的 `spawnLoot`／`collectGroundLoot`／
`receiveGroundReward`／`lootLanding`、`src/scenes/world-combat.ts` 的击败结算分支、
`src/rendering/ground-loot.ts`（地面视图）。

- **击杀结算（`WorldScene.SettleDefeatDrops`）**：景物怪（草丛/罐子/箱子）按容器等级
  （`map.lootLevel` 优先，回退玩家等级）只掷一次；普通怪按名册存活成员逐个结算，
  落点连击偏移 0/5/−5，Boss 首杀走 `FirstBossGuarantee`，成员保底按等级窗口记账
  （出了带品级的装备清零、稀有度不足 2 只清装备计数）；任务掉落共享、每次击杀最多一件、
  不随队伍人数翻倍。佣兵团技能的掉率加成（`groupModifiers`）直接当 `DropModifiers` 用。
- **落装（`SpawnLootOnMap`）**：非堆叠物品在掉落时就地定数值（`bag.prepareDrop`，
  品级快照进 `BagRules`）；落点嵌墙或出界按 8×8 盒就近挪到可站格。
- **拾取（`CollectGroundLoot`）**：每帧查一次，附近 12px 内的落地掉落收进共享背包；
  金币入 `session.gainMoney`，带实例的走 `bag.receiveDrop`，普通物品走 `bag.add`；
  **拾取物（魔法宝石）暂留地上**——它们要进战斗资源（`combat.collectMana`），战斗系统未迁；
  拾取飘字走伤害文字通道（原版是独立的 PickupMessages 队列）。
- **地面视图（`scripts/Rendering/GroundLootView.cs`，新建）**：按掉落库 revision 差量重建；
  金币用 `money-ground.png`，物品用定义里的 `groundSprite`（`ItemDefinition` 补了这个字段），
  锚点按原图像素（原版 `setDisplayOrigin`）；挂在地图根节点人物层之下。
- **剧本 `item-drop` 命令**：`IWorldCommandSink.DropItem` → 逐件展开数量落地面，
  命令里的 `map` 可为别的图（掉落随库走，进图后出现）。
- **`Session.QuestDropRequirements()`**：运行中且按「目标全达成」结算的任务的物品目标
  （要什么/要几个/已持有几个），给 `RollQuestDrops` 用；`MapDefinition` 补 `lootLevel`。
- **验证**：临时探针连杀 12 只蝙蝠——7 件掉落落地（3 枚金币、cloth-hat 带数值实例、
  药草等），走近拾取后金币 90、物品全数入包，探针已删；窗口截图确认金币与药瓶
  地面贴图按锚点落在角色脚边；140 条域测试全绿；exitcheck 新开局与读档回归全过。

### 掉落接线相关的差异

- **飞行抛物线动画缺席**：原版飞行中的掉落播 `pickup.hitDrop` 特效片，Godot 还没有
  特效片段系统——飞行期间不画、落地后出现。
- **拾取物留在地上**：魔法宝石要进战斗的魔力结算，战斗系统未迁。
- **拾取飘字走伤害文字通道**：原版 PickupMessages 有自己的队列与锚点跟随，这里简化。

## 本轮：宝箱与景物系统

**对应原始文件**：`src/domain/chests.ts`（整文件：`CHEST_OPEN_MS`、`ChestVisits`、
`rollPlacement`、`nearInteractable`／`nearInteractive`／`canReachChest`／`facesTarget`）、
`src/scenes/world-scene.ts` 的 `openChest`／`chestOpened`／`updateInteractionTarget`／
`createActor` 里的宝箱分支、`src/scenes/world-combat.ts` 的景物怪分支与 `syncChestEnemies`。

- **`domain/World/Chests.cs`（新建）**：`ChestVisits` 逐条照搬——一次地图访问的 `map`／`visit`／
  `opened`／`consumed`／`enemies`／`revision`，`CaptureState`／`RestoreState`、`EnterMap`
  （换图才开新访问）、`IsOpened(map, entity, oneTime)`（一次性走「地图:实体」键）、
  `SpawnEnemy`（泉水）、`SpawnBreakableEnemies`（景物）、`Open`（先记后掷、掷错撤回、
  生成记录 id 形如 `chest:访问序号:地图:实体:序号`）。
- **出场判定**：`ChestPlacement.RollPlacement` 照原版掷原生 1..99 两次；降级只换角色，
  摆放 id 与坐标不变。地图 87 处宝箱摆放全部走这条。
- **距离与朝向（`ChestReach`）**：宝箱只认脚底曼哈顿 24 像素；其余对象在 24 像素外还有
  「两个 16×16 脚底矩形的间隙之和 ÷ 8 ≤ 6」的兜底。开箱要求正面朝着箱子
  （原版按攻击键那条 `CHAR_GetDirectionForCharacter` 判定）。
- **开箱（`WorldScene.OpenChest`）**：`chestLevel` → `lootLevel` → 1 级的等级口径、
  保底加成按宝箱档位记账（`LootPity.ChestEquipmentBonus` / `RecordChest`）、
  掉落落在箱脚、宝箱怪按落点上场、600 毫秒线性淡出后隐藏、开过的当场退出交互。
- **宝箱怪与景物怪**：`SpawnSummonedEnemies` 按生成记录放上地图；同图重建时
  `RestoreSummonedEnemies` 从 `session.chests.spawns` 重建（原版 `syncChestEnemies`）；
  景物怪死亡时把 `RollBreakableLoot` 开出的怪记进生成记录再上场。
- **战斗循环**：正式地图里一旦有敌人（宝箱怪／景物怪），`UpdateCombat` 就照常跑——
  此前只有 `--arena` 与遭遇战会驱动它。
- **内容与存档**：`MapDefinition.ChestLevel`、`ActorDefinition.Chest`、`MapEntity.Appear`／
  `Downgrade`（`WithActor` 浅拷贝）、`Session.Chests`、`SessionState.Chests`
  （旧档没有该字段按空记录处理，存档版本不动）。
- **调试旗标 `--chestcheck`**：站到本图第一个宝箱身旁（正南 24 像素，站不下就东侧）、
  正面朝向它按一次交互，打印开箱记录／地面掉落／宝箱怪；随后同图重进一次，
  核对「箱子不再出现、访问序号不变」。**实测**：`--map shadow-forest-west --chestcheck`
  连跑三次都是「开箱记录=已开，地面掉落 +1/+5/+10，重进图可开宝箱 0 个」，退出码 0；
  用临时探针放一只宝箱怪确认它 240 血、落在箱脚、同图重建后仍在（探针已删）。

### 宝箱相关的差异

- **交互键是 `E` 不是攻击键**：原版开箱挂在攻击键上（`interact()` 返回假才转普攻），
  这里世界交互统一走 `E`，所以朝向判定保留、普攻那条退路没有。
- **NPC 的交互距离跟着改用原版两级判定**：此前只认 24 像素，现在 24 像素外还有矩形间隙档；
  原版这一档的开关是 `!!actor.collision`，而内容里 693 个角色只有 7 个灯柱／出口标记／桥
  没有碰撞盒（它们本来也进不了候选），所以恒按「有碰撞盒」处理。
- **宝箱怪上场时是满血**：原版血量记在 `session.enemyStates`，同图重建按快照恢复；
  敌人状态表没迁，这里重建即满血。
- **战斗本体还是竞技场那套**（追击 + 普攻，没有技能、仇恨、刷怪计时），只是现在也会在
  正式地图里跑；倒下按 `RevivePlayer` 原地满血站起。
- ~~开箱音效缺席~~：**已补**（本轮音频系统，`_audio?.Ui("chestOpen")` 在 `OpenChest` 里）。
- ~~泉水~~：**已补**，见「本轮：泉水与恢复药」；灵魂治疗师与宝箱里的 `collectAll` 仍缺席，
  `collectAll` 属于剧情接管前的清理（见待办）。
- **`objective`／`hint` 字段仍没解析**：原版交互候选的优先级与商人的 `!objective` 判定
  都读它们，这一轮只补了宝箱需要的那几个字段。

## 本轮：职业选择场景与开局装配

**对应原始文件**：`src/scenes/story-class-scene.ts`（整文件）、`src/domain/story-class.ts` 的
外观合并（`newStorySession` 第一段）、`src/main.ts` 的 `MODE_SCENES`／`enterGame`／
`startStory`／`resumeSlot` 的职业取法。

- **职业表（`domain/Content/StoryClassCatalog.cs` 扩写）**：原来只取 id 与中文名，现在补上
  `background`、`assets`（九张版面素材）、每个职业的 `description`／`icon`／`attributes`／
  `previewActor`／`playerActor`／`player`（开局血魔法经验）。`Default` 取 `defaultClass`。
- **外观合并（`domain/Content/StoryClassAppearance.cs`，新建）**：照原版
  `{...hero, clips:{...hero.clips, ...selected.playerActor.clips}}`——主角定义打底，
  职业的四向待机／行走／攻击覆盖同名片段，剧情姿态（躺倒、哭、张望）原样保留。
- **职业选择场景（`scripts/Ui/ClassSelectScene.cs`，新建）**：960×640 画布内缩 8 等比缩放；
  背景 800×640 贴 x=80、标题条 434×56 在 (263,20)、职业名 28 号居中在 y=31、关闭钮 67×67
  在 (12,16)、六格 116×114 按原版坐标围成弧形、选中格叠一层叠加混合的加亮框、
  「开始游戏」292×77 在 (334,388)、说明面板 (42,464) 699×174（正文 23 号按 622 宽折行）、
  五行面板 (767,464) 151×174（名字 22 号在 782、数值右对齐到 894、行高 28）、
  预览人物站在 (480,290) 放大三倍。Esc 或关闭钮回标题页。
- **根场景切换（`Main`）**：标题页「开始游戏」→ 职业选择 →「开始游戏」才装配会话；
  点存档则直接进世界（原版 `resumeSlot` 不走职业选择）。`_pendingSlot` 记住新游戏落在哪个槽。
- **世界侧（`WorldScene`）**：`TitleClassId` 收职业选择结果；`ResolveClassId()` 按
  「存档里的职业 → 职业选择结果 → 内容默认职业」取值，**在建角色卡之前**就定下来；
  角色卡、存档摘要、商店与合成台的职业名、面板打印都读这一个字段。
  主角外观改用 `StoryClassAppearance.Merge(主角定义, 本局职业)`，舞台演员也用这一份
  （原版舞台同样取会话里的 appearance）。
- **调试旗标**：`--classselect [职业]` 直接看这一屏（配 `--shot` 截版面、配 `--classstart`
  立刻开局）；`--titleplay new` 现在会穿过职业选择并以默认职业开局，无头链路照旧。
- **验证**：149 条域测试全绿（新增 3 条：职业表内容与素材齐全、外观合并不改原定义、
  六个职业在数值表与初始装备表里都有条目）；`--classselect assassin --classstart --autoplay
  --exitcheck` 切图成功且面板是忍者（血 1592／攻 16／暴击 130‰）；读档后职业仍是忍者
  （存档记住了职业）；`--titleplay new` 与 `--continue auto` 两条链路都过；
  窗口截图核对职业选择页版面与忍者开局的世界画面；标题页存档槽显示「LV.1 · 忍者」。

### 职业选择相关的差异

- **没有加载进度与错误弹层**：原版 `ui.loading('正在准备职业…')` 与失败后的 `ui.error` 重试
  属于加载页那套，这里内容同步读、出错就是异常。
- **不做窗口尺寸变化时的重排**：与标题页同一处境（缩放系数在进场景时算一次）。
- **`effectAnchor` 没迁**：原版合并外观时还会带职业的特效锚点，Godot 没有这套锚点。
- **职业只影响角色卡与外观**：技能树、初始快捷栏按职业 id 从 `battle.json`／`items.json` 读，
  原版也是这样——但技能系统的其余部分（升级、学习）仍按上一轮的范围。

## 本轮：设置页、移动控制器与键位编辑器

**对应原始文件**：`src/ui/story-ui.ts` 的 `renderSettings`（游戏内系统页）、
`src/scenes/menu-scene.ts` 的设置页（标题页）、`src/application/display-settings.ts`、
`src/application/control-settings.ts`、`src/ui/phaser/move-stick.ts`（整文件）、
`src/ui/phaser/control-layout-editor.ts`（整文件）、`src/ui/phaser/control-layout-viewport.ts`。

- **两份偏好域层（新建）**：`domain/Ui/DisplaySettings.cs`（帧率显示、暴击光效，默认都开，
  只有显式 `false` 才算关）、`domain/Ui/ControlSettings.cs`（移动方式 `stick`／`dpad`，
  同值不重复通知）。都按原版「本机偏好、不进存档」的性质存 `user://` 的一个文件
  （`display-settings.json`／`control-settings.json`），读写端口与键位偏好同一套。
- **移动控制器（`scripts/Ui/VirtualStick.cs` 重写）**：照 `move-stick.ts` 逐项搬常量——
  摇杆底盘 210／摇杆头 70／限位 63／死区 8.75；十字键底盘放大 1.08、半透明 0.75、
  四箭头 ±73、常态 1.14／发光 1.25、死区 12。两套视图预挂在同一容器里，切换只改显隐与热区半径
  （摇杆 105、十字键 137）；键盘 WASD／方向键由摇杆自己记历史（最后按下的方向生效），
  按下时摇杆头与十字箭头同样跟着动。摆位走 `ControlLayoutResolver`，键位偏好一改就重摆。
- **安全区视口（`scripts/Ui/ControlViewports.cs`，新建）**：对应
  `control-layout-viewport.ts`。原版取 CSS `env(safe-area-inset-*)`；这里用
  `DisplayServer.GetDisplaySafeArea()` 减去屏幕范围，且只在窗口铺满整块屏幕（全屏／移动端）
  时才采用，窗口模式一律按 0——与浏览器窗口模式一致。
- **设置页（游戏内）**：系统页那枚「设置」不再打印占位，改开 `PageSettings`：标题居中于
  内容块 x=473、行距 90、条目挂在 960×431 的滚动区里（内容高 700）。四行实体条目
  （帧率显示、暴击光效、全屏、移动方式）＋「操作设置」按钮，位置与原版一致（x=260 标签、
  x=485 的 220×66 开关）。设置页沿用系统页签，高亮的是「系统」那一格（原版
  `(['settings','debug']).includes(this.page) && page==='system'`）。
- **设置页（标题页）**：按 `menu-scene.ts` 的条目与坐标（标签 x=38、按钮 x=270 的 190×67、
  行距 100）：暴击光效、全屏、移动方式。原版标题页本来就没有「帧率显示」与「操作设置」，
  这里保持同样的行集。
- **键位编辑器（`scripts/Ui/ControlLayoutEditor.cs`，新建）**：九个预览控件按实际落点铺开
  （move 按当前移动方式画摇杆或十字键；attack／swap 单张图；六个快捷位是底影＋环＋图标，
  物品再带数量角标与数量字），拖任意一枚即按 `normalizeControlPosition` 归一化、
  松手写入偏好；工具条是左上角关闭图与居中的「恢复默认」。编辑期间菜单本体不画
  （原版 `renderNow` 的 `if(ui.controlLayoutEditing){sync();return;}`，系统页整块藏起来，
  底下不会误点）。Esc 只取消本次拖动并重摆
  （原版 `cancelInput` → `cancel()`），关闭走关闭图，关掉后回到设置页。
- **帧率显示**：HUD 那行调试信息里的 `N fps` 现在受「帧率显示」开关控制（原版
  `updateFps` 的 `setVisible(displaySettings.fps)`）。
- **顺带修掉两个旧问题**：① 游戏内系统页的关闭钮在缺少 `close-pressed` 素材时按「一定有图」解引用，
  一开系统页就抛空引用（原版取到 undefined 就不画按下态）——改为缺图即跳过；
  ② 操作区六格快捷位此前把「控件下标」当「槽位下标」用，首格永远空着、物品格画不出来，
  点格子也读不到东西（`_slots` 从未被写入）——改为 `_slots[i] ⇄ _controls[i+1]`。
- **调试旗标**：`--settingscheck`（无头自检：开设置页、三项偏好各写一次并重读、
  键盘 W 的轴、编辑器开合与拖动）、`--movestyle <stick|dpad>`（直接换皮看版面）、
  `--layouteditor`（开局就开编辑器，配 `--shot`）。
- **验证**：155 条域测试全绿（新增 6 条：画面开关默认与坏档、写盘往返、移动方式通知与
  写盘、键位默认落点、安全区夹取与归一化往返、键位偏好非法点）；`--settingscheck` 退出码 0，
  日志逐项为 `设置页 open=True`／`fps=False 暴击光效=True`／`移动方式 Dpad，摇杆十字键=True`／
  `键盘 W → 轴 (0,-1)`／`编辑器 open=True 控件=9`／`拖动普攻=True`；窗口截图核对
  游戏内设置页、标题页设置页、摇杆与十字键两种皮、编辑器版面；
  `--autoplay --exitcheck`、`--continue auto`、`--titleplay new`、`--titleplay 0`、
  `--interactcheck`、`--craftcheck`、`--chestcheck` 全部照旧通过。

### 设置相关的差异

- ~~音乐／音效两行缺席~~：**已补**（本轮音频系统）。两行在 y=80／170，与原版位置一致；
  点击翻转开关并立刻重算对应循环轨（原版 `audio.setEnabled`）。
- **暴击光效只有开关，没有画面**：它控制的是战斗反馈素材（`battleCatalog.feedback` 的光环／
  爆闪），那套素材与战斗表现没迁，所以开关存得下、暂时没有可见效果。
- **操作设置的「待登记对象」没有预览**：原版编辑器只画九个可拖控件，登记屏的待登记位
  （`PENDING_OFFSET`）不在编辑范围，这里同样不画。
- **拖动没有触摸/鼠标区分**：原版统一走 Phaser pointer；这里触摸与鼠标都接受，
  同一次拖动只认一个指针。
- **改键位只在世界内生效**：标题页没有「操作设置」入口（原版也没有），所以编辑器只从
  游戏内系统页进。

## 本轮：敌人属性与世界敌人名册

**对应原始文件**：`src/domain/enemy-stats.ts`（整文件）、`src/domain/enemy-roster.ts`（整文件）、
`src/domain/world-enemies.ts`（整文件）、`src/domain/quest-enemies.ts`（整文件）、
`content.ts` 的 `EnemySpawn`／`map.enemySpawns`／`map.breakableSpawn`、
`session.ts` 的 `enemyStates`／`enterMap` 的敌人清理／`canSpawnEnemy`／`enemyDefeated`。

- **敌人数值（`domain/Combat/EnemyStats.cs`，新建）**：`calculateEnemy` 逐条照搬——精英（生命 ×3.6、
  攻魔 ×1.2）、队伍人数（100+20×(n−1)）、命中基值 `等级×4+40`、闪避基值 `等级+10`、命中率／闪避率／
  物理减伤的除式与 750 上限、基础经验与主角等级差修正（−8..+5），取整一律向零截断。
  `EnemyDefinition.ToFighter()` 改走这套公式，原先「命中基值固定 100／闪避固定 50」的临时口径删掉。
- **名册基类（`domain/Combat/EnemyRoster.cs`，新建）**：实例键 `enemy-N`、`placeEnemy`／`restoreEnemy`／
  `removeEnemy`／`moveEnemy`、带血魔的快照、改血改蓝、`setPartySize`（先算全部再一次性写入）、
  订阅与快照往返。
- **世界名册（`domain/World/WorldEnemies.cs`，新建）**：
  - `selectMapSpawns`：取不超过主角等级的最高档，低于全部档位用最低档；任务关键敌人无视档位保留；
	选中档在当前剧情下全不可生成时只回退更低的一档。
  - `WorldEnemyRoster`：地图刷怪点 + 宝箱／泉水／景物怪生成记录 + 任务关键敌人合成一份 `spawns`
	（按剧情版本、宝箱版本、任务簿版本缓存）；可破坏物替换（5% 换本图的罐子／树丛怪、再 2% 换箱子怪，
	替换结果按本次访问记账，槽位离场才重掷）；`refresh()` 给出该加谁、该撤谁。
  - 剧情世界留了 `IStoryEnemyWorld` 接口（`Revision`／`EnemyAvailable`／`Visible`／`EnemySpawns`），
	当前实现是**空剧情世界**（全可用、无剧情落点）——与新档没有任何剧情敌人标记时一致。
- **任务敌人（`domain/Story/QuestEnemyWatch.cs`，新建）**：进行中任务的击杀目标 + 任务物品在
  `drops.questItems` 里的掉落来源，按任务簿版本缓存。
- **会话（`Session`）**：`enemyStates`（血魔、复活到期、永久死亡）、`EnemyVitals`／`SetEnemyVitals`／
  `MarkEnemyDefeated`／`CanSpawnEnemy`；`EnterMap` 增加 `mapEnemySpawns` 参数，换图时按原版口径
  重置普通地图怪、清掉宝箱怪与所有非永久状态；快照进出 `SessionState.Enemies`（旧档缺字段按空表）。
- **内容**：`MapDefinition.EnemySpawns`（2553 个刷怪点）与 `MapDefinition.BreakableSpawn` 按原名解析。
- **世界接线（`WorldScene`）**：进图时 `RebuildMapEnemies()` 造名册并按成员立成 `EnemyNode`
  （外观取 `battle.json` 的 actor、血量取会话里记的当前值）；每帧 `SyncMapEnemies()` 对齐增删
  （原版战斗循环每帧调 `roster.refresh()`）；开箱与砸开景物之后也走同一条同步；
  击败时 `MarkEnemyDefeated` + 名册撤下，一次性生成点记永久死亡、其余按 60 秒复活。
  敌人 AI 只按内容里的 `behavior` 取舍：`none` 不动手（树丛／罐子／箱子）、`passive` 挨打才还手、
  `canMove` 为假的原地不挪。敌人不画头顶血条（原版也没有）：血量看屏幕正中的目标窗。
- **验证**：163 条域测试全绿（新增 8 条：数值公式、队伍与精英、越界报错、名册快照、档位选择与回退、
  可破坏物替换与宝箱怪入册、死亡与复活、会话存读档）；`--map training-dungeon-two --enemycheck`
  退出码 0（35 个刷怪点 → 1 级选中 11 个 → 上场 11 只，击败后名册剩 10、重建仍是 10）；
  窗口截图核对地面上的狼／粘液怪与血条位置；`--autoplay --exitcheck`、`--continue auto`、
  `--chestcheck`、`--interactcheck`、`--craftcheck`、`--settingscheck`、`--titleplay new` 全部照旧通过。

### 世界敌人相关的差异

- ~~剧情世界投影缺席~~：**已补上**（见「本轮：剧情世界投影」）。`enemySpawns`／`visible`／
  `enemyAvailability`／`activeEncounters` 现在都由 `StoryWorldState` 供数；遭遇战的刷怪与胜负回写
  在「本轮：剧情遭遇战落地」里接上。
- **敌人 AI 只做取舍不做本体**（见「本轮：基础攻击」）：出手的距离、周期与命中帧已是原版口径，
  但「什么时候打谁」还是简化决策——没有仇恨表、巡逻、搜索、回位、技能施放与反击判定；
  `passive` 的「挨打才还手」用一个 `Aggroed` 记号代替原版的目标/威胁系统；接近仍是直线走，
  原版按八像素网格 A* 追。
- **击杀不发经验**：原版击败按 `enemy-stats` 的 `experience` 结算并给队伍，这里击杀只掷掉落
  （经验公式已经搬好，等战斗结算那一轮接）。
- **任务 `targetChanges` 已解析并计入任务敌人汇总**：13 个任务 20 条转化目标现在会保护对应敌人。
  捕捉链已接上：`Session.WeakenQuestTarget` 把残血怪换成 `quest-target:<生成点>` 角色，
  `Session.Interact` 校验本次进图／可见性后记目标并按 `removeAfterInteraction` 撤下，
  `StoryDirector.HealthChanged` 提供 30% 血量门（含致死一击）。
  战斗回调已接：`WorldScene.DamageEnemy` 先把「拟扣后的血量」交给剧情，被接管就至少留 1 点生命，
  换人成功时撤下源怪并摆出可交互角色；`health-below-30` 事件分支会在本帧结算完后排演
  （领先记「已开演」，同一串多段伤害不会重复排），演出期间 `CanControl` 为假、战斗自动暂停。
- **强制的 `activeQuest` 生成点**：战役里的 `CampaignEnemyPlacement`（`campaign.json` 的敌人摆放）
  还没解析，世界名册的 `questSpawns` 现在恒为空表。
- **敌人不挡路**：原版敌人有碰撞体，这里只有外观，玩家可以从怪身上走过去。

## 本轮：剧情世界投影（对照 `src/domain/story-world.ts`）

**对应原始文件**：`src/domain/story-world.ts`（整文件）、`src/domain/actor-authority.ts`（整文件）、
`src/scenes/story-scene.ts` 的 world-object 分支、`src/domain/map-placement.ts`（整文件）、
`src/domain/scene-visit.ts` 的 `projectEntities` 那一段、`session.ts` 的 `enterMap`／`canSpawnEnemy`／
`removeStoryEnemy`／`movePlayer`、`campaign.json` 的 `mapEntryPlacements`。

- **状态机（`domain/Story/StoryWorld.cs`，新建）**：逐条照 `StoryWorldState` —— 物件表（含 `authority`／
  `mapVisit`／`visible`／`removed`／`hint`）、出口开关、旗标、选择、遭遇战、当前落点、访问号、
  敌人移除记录、敌人落点、外观替换、队伍状态；17 种命令各是一个类型，`Apply` 按类型分发，
  原版抛错的地方照旧抛（位置无效、遭遇重复、结果冲突、快照非法）。
- **投影（`ProjectEntities`）**：照原版两步——① 静态摆放先让位给「同人物的登记副本」，再套用剧情覆盖
  （位置、可见性、撤下、外观），并按 `actorVisible` 挡掉被撤下的角色；② 把只存在于剧情里的物件补进来，
  定义表提供外观与翻转。`Visible(id)`／`IsPlaced(id)`／`ActorAppearance(actor)` 一并搬。
- **地图人物生成（`WorldScene.SpawnMapActors` 重写）**：原来是「静态摆放 + 摆放表按条件各扫一遍」，
  现在改成原版三步：静态摆放掷出现判定（被当前有效剧情摆放顶掉的先剔掉）→ 加上条件成立的剧情摆放
  → 交给投影。可见性由「剧情可见 + 本图在场 + 宝箱已开」三条合成，一次性宝箱按 `IsPlaced` 判定。
- **世界命令（`domain/Story/WorldCommands.cs` 重写）**：`place`／`remove-character`／`actor-visibility`／
  `travel`／`remove-enemy`／`enemy-location`／`enemy-availability`／`actor-appearance`／`party-buff`／
  `exit`／`flag`／`choice`／`show`／`hide`／`remove` 全部解析成状态命令；`IWorldCommandSink` 收敛成
  `Apply(StoryWorldCommand)` + `DropItem`。场景侧先写状态再更新看得见的节点（同物件再次登记是覆盖，
  正式登记副本会顶掉同人物的静态副本）。
- **旗标与选择的归属**：原版这两样住在 `storyWorld` 里，Godot 版此前由任务簿自带一份且**不进存档**。
  本轮 `QuestJournal` 在有剧情世界时把 `Flag`／`SetFlag`／`ChoiceOf`／`RecordChoice` 全部转给它，
  于是旗标与选择第一次真正随存档往返（`Session.Journal` 赋值时自动接线）。
- **会话（`Session`）**：`StoryWorld`、`MapEntryPlacements`、`MovePlayer`（同图重定位）、
  `RemoveStoryEnemy`（撤下并记永久死亡，不发奖励）、`CanSpawnEnemy` 增加剧情可见性判定；
  `SessionState.StoryWorld` 随存档往返（旧档缺字段按「没有剧情改动」）。
- **敌人与出口**：世界名册改接 `StoryWorldEnemyWorld`（`EnemyAvailable`／`Visible`／`EnemySpawns`／
  `Revision`）；每帧结算 `pendingEnemyRemovals`（`ApplyStoryEnemyRemovals`，不算击杀、不掉落）；
  出口按 `ExitEnabled` 判定（内容里 3073 个出口都没有 id，所以按「地图:目标:格子」合成稳定身份）。
- **调试旗标**：`--storycheck`（登记物件／在场标记／敌人禁用与换位与按名移除／出口开关／存档往返）。
- **验证**：170 条域测试全绿（新增 7 条：投影与访问寿命、移除与在场标记、敌人三项、出口与旗标与选择、
  遭遇战与非法快照、快照 JSON 往返、进图条件摆放）；`--map training-dungeon-two --storycheck` 退出码 0；
  `--autoplay --exitcheck` 切图成功（10 条 `[world] place`，投影日志显示营地 12 人、森林 6 人）；
  `--continue auto`、`--chestcheck`、`--interactcheck`、`--craftcheck`、`--settingscheck`、
  `--enemycheck`、`--titleplay new`／`--titleplay 0`／`--classselect assassin --classstart` 全部照旧通过。

### 剧情世界相关的差异

- **快照形状**：原版 `exits`／`choices`／`appearances` 是二元组数组，这里用同内容的字典
  （顺序对玩法没有意义，顺带省掉「重复键」那条校验）。字段名保持一致。
- ~~遭遇战只存不开打~~：**已接上**（见「本轮：剧情遭遇战落地」）。`waitEncounter` 会把遭遇登记成
  `active` 交给名册布怪，全灭／倒下回填结果，剧情再从 `outcomes.won`／`lost` 续播。
- **队伍状态只存不发**：`party-buff` 进状态、能随存档往返，但战斗系统未迁，还没有人消费它。
- **外观替换只作用于地图人物**：`actor-appearance` 在进图投影时生效；舞台演员仍按原角色画。
- **`exitRules` 未解析**：`campaign.json` 的这条表在本作内容里是空的，解析留给真正需要它的那一轮。
- **`world` 条件键**：`quest`／`flag`／`choice` 都能求值，`world` 只实现了 `map` 一个键
  （原版还有一份由场景注入的 `worldContext`）。

## 本轮：剧情遭遇战落地（对照 `src/domain/story-runtime.ts` 的 `waitEncounter`、`src/domain/world-enemies.ts` 的遭遇分支、`src/scenes/world-scene.ts` 的胜负回填）

**对应原始文件**：`src/domain/story-runtime.ts` 的 `waitEncounter` 与 `encounterResult`、
`src/domain/story-director.ts` 的 `encounterResult`、`src/domain/world-enemies.ts` 的
`activeEncounters`／`completedEncounters`／`encounterSpawnId`、`src/scenes/world-scene.ts` 的
`handleCombatDefeat` 与每帧「打完的遭遇」循环、`src/debug/headless-story.ts` 的自动判胜。

- **遭遇不再是另开一个战斗场景**。原版 `waitEncounter` 做的事是：把内容里的 `encounter` 复制一份，
  `mapFromStage` 落到当前地图、`definitionId ??= id`、实例 id 改成 `${run}:${节点}:${内容 id}`、
  状态置 `active`，然后推一条 `encounter` 世界命令，自己转 waiting。本轮把这一整段照搬进
  `StoryDirector`（`BuildEncounter`）：`EncounterPlan` 增加 `DefinitionId`，导演多一个
  `CurrentMap`（场景在 `LoadMap` 里写）供 `mapFromStage` 用；命令经
  `StoryCommandExecutor.ApplyWorld` 走与 `world` 命令同一个接收端。
- **挂起与续播**。此前 `PlayStory` 是「遇到遭遇就 `await` 一个循环，赢了才继续」，玩家在全屏战斗里
  等剧情，跟原版不是一回事。现在照原版的 waiting 语义改成：遇到遭遇 → 记 `_waitingEncounter` →
  **跳出剧本循环**（`_storyPlaying=false`，操作权交回玩家），事件**不记完成**；清场或倒下后
  `ResolveStoryEncounter` 回填结果（`ResolveEncounter` 先写 `encounter-result` 再进结果节点），
  下一帧 `CallDeferred` 续播 `outcomes.won`／`lost`。剧本循环与续播共用 `RunStoryLoop`，
  真正走完才 `FinishStory`（记 `MarkEventDone`、放掉事件归属）。
- **名册（`WorldEnemyRoster`）**：`Spawns` 增加 `ActiveEncounters` 那一路——按 `instance:spawn`
  合成生成点 id（`EncounterSpawnId`），`Respawn` 恒为 false，同一张图上的两场遭遇各记各的血；
  `CompletedEncounters` 照原版判定「本图、active、有刷怪点、每个生成点都死了」。
- **胜负回写（`WorldScene`）**：新增 `UpdateStoryEncounter`（每帧、先于战斗循环）——遭遇在别的图
  就不判定（原版同样只在遭遇所在地图判胜）；本图全灭判胜，主角生命归零判负。旧占位
  `RunEncounterAsync`（换图 + 自建敌人 + 空格连打）整段删掉；`_encounterActive`／`_encounterWon`
  两个旗标随之消失，「剧情期间也要能走能打」的四处特判也一并去掉（挂起时本来就不算演出）。
- **自动链路**：无头／`--autoplay` 没有战斗输入，照原版 `headless-story` 的做法在遭遇那一步直接
  判胜（写 `encounter-result`，名册随即撤下这场怪）；刷怪点为空的遭遇也按胜利走，免得永远凑不齐
  清场条件。
- **调试旗标**：`--encountercheck`（直接登记一场两怪遭遇，验上场／判完成／撤场）、
  `--encounterplay <剧本>`（跑真实 `event-11`：挂起 → 代打清场 → 续播）。
- **验证**：173 条域测试全绿（新增 3 条：`waitEncounter` 落成遭遇实例并回填结果、没有结果分支时
  判负不卡住、名册按实例 id 上场与全灭判定；另修正旧用例「遭遇战把胜负分开续走」的实例 id 期望）；
  `--map shadow-forest-west --encountercheck` 退出码 0（上场 2/2、结算后残敌 0、刷怪点已清）；
  `--map shadow-forest-west --encounterplay event-11` 退出码 0（`停在 event-11:done:event-11-battle`
  → `上场 3/3` → `胜利` → `遭遇状态 won`，剧本 `Active=False`）；`--autoplay --exitcheck`、
  `--classselect assassin --classstart --autoplay --exitcheck`、`--continue auto`、`--settingscheck`、
  `--enemycheck`、`--storycheck`、`--chestcheck` 全部照旧通过。

### 剧情遭遇战相关的差异

- **实例 id 里的 run 段用剧本 id**：原版是 `${run.id}:${node.id}:${id}`，Godot 版没有运行实例表，
  用剧本 id 顶上。同一段剧本重播时 id 仍唯一，跨剧本也不会撞车；只是和原版的字符串不同。
- **不存运行态**：原版把「waiting 的 run + outcomes」写进 `StoryRuntimeSnapshot`，读档能接着等这场战斗。
  这里导演本身不进存档，所以**在遭遇战中存档再读档，剧情不会自己续上**（遭遇的怪还在场上，
  打完也不会接结果分支）。要修得先给导演补一份运行态快照。
- **判胜只看「死了且不是被接走」**：`WorldEnemyRoster.CompletedEncounters` 现在排除
  `EnemyState.Capture` 的生成点，与原版 `state.deadUntil !== undefined && !state.capture` 一致；
  被换成可交互目标的怪不算清场，遭遇战会继续等玩家去交互。
- ~~战败只有原地满血~~：**已补**（见「本轮：整队阵亡管线与检查点」）。`memberDefeated` 的死亡淡出、
  `playerDefeated` 的整队阵亡、`showDefeat` 的复活圣文／返回检查点都已接通，`RevivePlayer` 只剩
  `--arena` 调试场在用（改名 `ResetArena`）。
- **`mapFromStage` 用「当前地图」而不是舞台地图**：原版优先 `run.stage.map`。Godot 版导演没有
  舞台快照，取 `CurrentMap`（场景在 `LoadMap` 里写），而在 `waitEncounter` 那一刻舞台刚收尾、
  位置也已提交回正式世界，两者在实际内容里等价。


## 本轮：基础攻击（对照 `src/domain/basic-attack.ts`）

**对应原始文件**：`src/domain/basic-attack.ts`（整文件）、`src/domain/battle.ts` 的
`BasicAttackDefinition`／`BasicAttackBinding`／`ResolvedBasicAttack`、`resolveBasicAttack`、
`src/domain/combat.ts` 的 `CombatController`（普攻子集）、`src/domain/combat-clock.ts` 的时钟语义。

- **规则（`domain/Combat/BasicAttack.cs`，新建）**：`AttackSequence`（把源动画展开成逻辑帧序列，
  素材短就截取、长就压末帧）、`IdlePoseFrame`（素材播完后按原版 `CHAR_Draw` 画待机取模帧）、
  `StrikesAtFrame`／`Events`（单击按 `strikeFrame`，双持按 `strikes` 各自取）、
  `Resolve`（规则按绑定取配置、动画按绑定取角色素材，固定动画校验周期与素材帧数一致）、
  `TargetDistance`（八方向量化近似距离）、`TargetScore`（越近越高、正前 +8 / 侧前 +4）、
  `AttackDistance`（双方碰撞盒间隔的八像素数 + 2 格近身余量——射程、追近、起手共用的唯一口径）、
  `FaceTarget`、`ProjectileHeading`／`ProjectileStep`（投射物直线步进，十六方向素材的取整口径）。
- **内容（`BattleContent`）**：解析 `basicAttacks`（93 份规则）与 `classes[].basicAttack`／
  `enemies[].basicAttack`（绑定：规则 id + 四向攻击片段）；`EnemyBehavior` 补 `canTurn`／
  `engagement`／`wander`。伤害与派发字段按原始 JSON 保留不接——伤害仍由 `HitResolver` 按面板算。
- **控制器（`domain/Combat/CombatController.cs`，新建）**：原版 `CombatController` 的普攻子集——
  `RequestTarget`（已选目标优先，否则在 `searchRadiusPx` 内按评分选敌）、`Approach`（射程外走近，
  射程内停下出手）、`BeginPlayback`（按目标转身、把动作交给表现层、每逻辑帧补齐被跳过的帧，
  命中帧按 `strikes` 派发 contact）、`Cancel`／`TargetRemoved`。技能（`request(skill)`、units 派发、
  连射、冲锋、背后瞬移）留在技能系统那一轮补进同一个类。
- **场景接线（`WorldScene`）**：战斗按 **60 毫秒一逻辑帧** 推进（`CombatClock`，卡顿最多补 4 帧）；
  每只怪挂 `AttachEnemyCombat`（解析普攻 + `EnemyCombatPort`）；决策每逻辑帧跑：
  `aggression none` 不动手、`passive` 挨打才还手、射程外直线追（原版是网格 A*）、射程内交给控制器；
  命中结算挪进 `SettleEnemyContact`（暴击飘黄字）。动作播放器 `MeleePlayback` 按逻辑帧取素材帧，
  素材播完按待机取模帧画（`ActorNode.BeginAttack` 暂停引擎动画、`EndAttack` 交还）。
  击杀、剧情移除、名册撤场、切图都会收掉未完的动作。
- **敌人自检补一段**：`--enemycheck` 把一只主动怪贴到玩家身边推 90 逻辑帧，
  验证玩家真的按 `basicAttacks` 的周期与命中帧挨打（实测 `周期 15 帧、命中帧 7`，1672 → 790）。
- **验证**：182 条域测试全绿（新增 9 条：序列与待机帧、出手帧派发、真实内容解析与报错分支、
  距离/评分/射程口径、朝向与投射物、出手控制器两则）；`--enemycheck` 退出码 0（含普攻结算段）；
  `--autoplay --exitcheck`、`--encountercheck`、`--encounterplay event-11`、`--settingscheck`、
  `--storycheck`（连跑 15 次）、`--chestcheck`、`--continue auto`、`--storyaudit`（693 段全部正常结束）
  全部通过；窗口截图 fps 47、画面正常。

### 基础攻击相关的差异

- **玩家普攻还是占位**：420 毫秒固定冷却 + 40 像素找最近怪 + 立即结算，没走 `CombatController`；
  玩家侧牵涉目标选择 UI、自动接近与攻速加成（`getAttackSpeedRate`），留给战斗系统本体那一轮。
- **伤害与派发未接**：`damage`（`NumericCombatUnit` 的运算链）与 `dispatch.breaksStealth` 按原始 JSON
  留在内容里；命中数值仍由现有 `HitResolver` 按 `Fighter` 结算（原版是「先算进面板、结算再乘一次」，
  本实现的口径见 `HitResolver.RollPhysical` 注释）。
- **接近已经改走 A***（本轮「敌人 AI 本体」接上）：追近按八像素网格寻路，见下节；
  当时那条「直线 + 撞墙停」的占位实现已删除。
- **状态系统还没接到世界里**：`combatStateCapabilities`、状态施加判定与
  `CombatConditions` 容器（见「本轮：状态与增益容器」）都已迁好，但世界场景里没有实例，
  `Combatant.States` 也没有写入方，所以实际运行中恒为「什么都能做」。
- **多帧补齐的口径**：渲染帧率高于逻辑帧时，控制器一次补齐被跳过的逻辑帧（与原版一致）；
  卡顿超过 4 帧就丢弃（原版没有上限，但那是 requestAnimationFrame 的世界）。
  敌人 AI 的 `Step()` 也接在同一个循环里，所以掉帧时敌人决策会一起被限流。

## 本轮：敌人 AI 本体（对照 `src/domain/enemy-ai.ts`）

**对应原始文件**：`src/domain/enemy-ai.ts`（整文件，技能施放那一段除外）、
`src/domain/enemy-engagement.ts`、`src/domain/combat-threat.ts`、`src/domain/combat-threat-system.ts`、
`src/domain/combat-state.ts`、`src/domain/path-budget.ts`，
接线对照 `src/scenes/world-combat.ts` 的 `buildEnemy`／`updateEnemies` 与 `src/scenes/world-combat.ts` 的仇恨端口。

- **决策（`domain/Combat/EnemyAi.cs`，新建）**：`EnemyController` 的五态（idle／wandering／chasing／
  attacking／returning）、`Tick` 的全部判定次序、`ReturnHome`／`AwaitTarget`／`Disable`／`Cancel`／
  `Reset`／`Dispose`、`CaptureState`／`RestoreState`（含 `spentOnce` 与战斗快照）、
  `OnContact`／`OnThreatAdded`／`TargetRemoved` 三条外部事件。
- **寻路**：`Navigate` 的「换目标就丢搜索」「180 毫秒重算」「卡住判定」「搜索期间先直走」四条，
  `BeginSearch`／`AdvanceSearch`（每次 128 扩展，从离当前位置最近的点续上）、
  `ReachableNow`（施法前同步 1024 扩展）、闲逛的一次算完（512 扩展）。
  预算来自 `PathBudget`，由场景每渲染帧复位。
- **闲逛**：先累加待机时间，到点掷两次原生 1..100（要不要迈步、要不要转身），
  步数取两次 1..4 抽样的平均值向下取整再乘 8 像素。
- **仇恨**（`domain/Combat/ThreatLedger.cs`、`CombatThreatSystem.cs`，均新建）：伤害／治疗／状态
  三条算式、存在权重 `{玩家 10, 佣兵 6, 召唤 15, 敌人 10}`、召唤物登场抬到最高分 120%、
  换目标 110% 阈值、嘲讽压到 80%、越距 `(分数 >> 1) - 10`、256 条容量按最早更新淘汰、
  快照拒绝重复来源与超容量。
- **场景接线（`WorldScene`）**：`EnemyPort`（路径交给物理步、出生点、察觉边界、`canFinishApproach`
  看账本）、`EnemyThreatPort`（绑定到这只怪的四个方法）、`ThreatPort`（仇恨系统看的世界）。
  决策在逻辑帧（`Ai.Step()`），位移在物理步（`MoveEnemy`：剩余距离与速度取小，撞墙停）。
  主角打中怪、怪打中主角都按原版调 `threat.damage()`；击杀／剧情移除／名册撤场／切图各清一次账本。
- **验证**：域测试 182 → **198 条全绿**（新增 16 条：三条仇恨算式、账本切换与衰减与快照校验、
  仇恨系统的发现／伤害／召唤抬分、状态五项能力、察觉范围、AI 的主动接战／被动还手／察觉外不接战／
  `aggression none` 不动／无仇恨端口选最近／追丢回家／闲逛掷骰／释放条件）。
  `--enemycheck` 新增一行「仇恨接战：挨打前目标 无，挨打后 player」，其余判据不变。

### 敌人 AI 相关的差异

- **技能施放那一段没搬**：原版 `tick` 里「按冷却、可否选取与释放条件筛出可用技能 → `combat.request(skill)`」
  要战斗技能系统（`combat.ts` 的 `requestAction`、units 派发、连射、冲锋、背后瞬移），
  那套还没迁；`enemies[].skills` 也没解析。所以 `EnemyController` 目前只走普攻分支，
  带技能的怪在早期版本里只会普攻。**释放条件表（`hp-below-30/50/70/95/always`）与「每场一次」
  的门已经按原版写好并有测试**，等能施放时直接接上即可。
- **没有 `command()`**：原版那个方法给友方召唤物下达技能命令，召唤物系统整块没迁。
- **仇恨衰减按原版脉冲节拍手工驱动**：原版在 `recoverResources` 的资源脉冲里调 `threat.decay()`，
  脉冲本身（生命／魔法回复、再生药水）还没迁；这里用同一个 31 逻辑帧（1.86 秒）的节拍单独驱动衰减，
  否则挨过一次打的敌人会永远咬着主角不放。脉冲系统搬进来时这一行应当并到脉冲里。
- **`EnemySnapshot` 改名 `EnemyAiSnapshot`**：原版 `enemy-ai.ts` 与 `enemy-roster.ts` 各有一个同名类型，
  C# 同一命名空间不能重名，名册那一份先占用了原名。
- **`CombatSnapshot.cooldowns` 恒空**：冷却存储（`combat-cooldowns.ts`）属于技能系统，未迁。
- **普攻命中仍是 `HitResolver` 直接结算**，不走原版「先算进面板、结算再乘一次」的运算链；
  敌人之间的互相攻击（以及队友、召唤物）也没有实体可打——`candidates()` 里只有主角与同图敌人。
- **`sightBonusUnits`（狙击这类射程加成）、`threatGenerationRate`／`threatReductionRate`
  与 `normalDamage` 的伤害增幅**：都读战斗属性表，属性系统未迁，这里按原版默认值
  （加成 0、生成率 1000、减率 0、增幅 0）。
- **嘲讽（taunt）与状态仇恨没有触发点**：`tauntSource` 恒为「无来源限制」、`applyTaunt` 空实现，
  因为它们都来自状态系统与召唤物；算式与账本方法都已就绪。
- **全图参战（`engagement: map-wide`）的 Boss**：范围按原版公式取「(宽+高)÷8+2」，
  但进图即全图仇恨要靠 `notice` 的候选扫描，而扫描里 `isAlive` 的过滤（原版多一条）没接，
  目前按 `Actor()` 是否存在判断。

## 本轮：战斗资源脉冲与击杀经验（对照 `src/domain/combat-resources.ts` 与 `world-combat.ts` 的击败分支）

**对应原始文件**：`src/domain/combat-resources.ts`（整文件）、
`src/scenes/world-combat.ts` 的 `recoverResources`／`restoreHealth`／`restoreMana`，
以及 `settleHit` 的 `deferDefeat` 里那段经验结算与 `roster.setEnemyHealth` 回写。

- **资源（`domain/Combat/CombatResources.cs`，新建）**：`DefaultResourceAttributes`（成员每脉冲
  `trunc((960+36×等级)÷10)` 点生命、怪物 0；两者都 8 点魔力；法力系数成员 1000／怪物 0）、
  `CalculateManaCost`（两个千分率相减后向零截断，截断到 0 就是 0）、
  `CombatResourceRecovery`（31 帧一次、`deadlineTick < frame` 才算到点、一次跨多个脉冲保留相位、
  快照往返、帧倒退直接拒绝）。
- **场景接线**：`UpdateCombat` 每逻辑帧问一次 `PulseDueAtFrame`，到点就按「主角 + 场上活着的敌人」
  组一份 `ResourceRecoveryActor` 列表交给 `AdvanceToFrame`，逐条应用生命（主角写角色卡、
  敌人写节点并回写名册），每个脉冲末尾调 `threat.decay()`——上一轮那条手工的 31 帧衰减节拍随之删除。
- **主角生命改为读角色卡**：原来场景自己拿一个 `_playerHealth` 字段记，现在改成
  `_hero.Player.Health` 的只读转发 + `SetPlayerHealth` 写回（原版 `session.hero.player.health`
  就是唯一账）。受击、回复、升级回满、复活都写同一处，读档的血量也不会再被场景盖成满血。
- **敌人血量回写名册**：伤害与回复都经 `roster.setEnemyHealth`（原版同口径），同图重建沿用。
- **击杀经验（`GrantDefeatExperience`）**：按实例自己的等级与精英标记算
  `calculateEnemy(...).experience`，`party.addExperience` 分给全队（候补也吃、
  已上阵且等级高于主角的不吃）；升级当场重算面板并回满。景物怪、以及非玩家击杀（自检代打）不计。
- **验证**：域测试 203 条全绿（新增 5 条：默认恢复值、法力消耗截断、脉冲节拍到点与只给活人、
  跨多脉冲相位、快照往返与帧倒退报错）；`--enemycheck` 新增 `击杀经验：1 级 0 → 1 级 3561` 一行；
  `--autoplay --exitcheck`、`--encountercheck`、`--encounterplay event-11`、`--storycheck`、
  `--continue auto` 全部通过；窗口截图 165 fps，HUD 生命 1672/1672。

### 战斗资源与经验相关的差异

- **敌人没有魔力账**：脉冲里算出了怪物的 `manaRecoveryPerPulse`，但 `EnemyNode` 只跟踪生命，
  没有落点；玩家侧的魔力写回角色卡（`BattleCharacter.SetMana`）。等技能系统要扣蓝时再把
  敌人的魔力补上（`PlacedEnemy.Mana` 与 `Session.SetEnemyVitals` 都已就绪）。
- **恢复属性只取默认表**：装备、技能、Buff 对 `healthRecoveryPerPulse`／`manaRecoveryPerPulse`／
  `manaCostRate` 的修改要战斗属性表（未迁），所以伙伴的「再生药水」一类加成目前不生效。
- **`emergencyRecovery`（每脉冲多回 3×等级）恒为 false**：它来自 Buff（`monster-emergency-recovery`）。
- **升级只有数值与面板变化，没有表现**：原版 `outcomes.levelUp` 会播一圈光效、音效也一起，
  这两套（特效层／音频）都没迁；现在只打印一行 `[exp] … → 升到 n 级`。
- **经验只发给「主角打死」的情形**：原版还算队伍成员与队伍召唤物打死的（`earnsExperience`），
  世界里暂时只有主角一方，所以判据退化成 `killerId == "player"`。
- **掉落与经验仍然只走一条路径**：原版 `deferDefeat` 把「记死亡 → 掉落 → 任务掉落 → 撤场 → 经验」
  排成一条链，期间用 `CombatHitResolution` 挡住多段伤害的重复结算。这个门已在
  「技能动作表」那一轮迁过来并接在玩家普攻外（`WorldScene.PlayerAttack` 的 `_hits`），
  但多段伤害链本身还没有，所以还不存在需要它挡的场景。
- **`--level <n>` 调试参数**：它靠逐级喂经验把等级摆到某一档，现在会连带把生命回满（`AddExperience`
  的 `Refill`），与原版一致，只是这个参数本身是过渡期加的。

## 本轮：技能动作表与冷却（对照 `src/domain/battle.ts` 的 `SkillAction` 与 `src/domain/skill-action.ts`）

**对应原始文件**：`src/domain/battle.ts` 的 `SkillAction`／`SkillEvent`／`CombatUnit`／
`SkillTransition`／`SkillRepeat`／`SkillCharge`／`BattleBuffEffect`／`BuffReaction`、
`src/domain/skill-action.ts`（整文件）、`skill-action-compiler.ts`、`buff-effects.ts`、
`combat-cooldowns.ts`、`skill-unit-sequence.ts`、`skill-geometry.ts`、`combat-hit-resolution.ts`。

- **数据模型（`domain/Combat/SkillAction.cs`，新建）**：十一种技能事件、十二种结算单元
  （数值单元直接复用普攻那套 `NumericUnit`：`{effect, source, attributeWeights, ranks}`
  本来就是同一个类型）、过渡／连射／冲锋／残影／背后瞬移、增益效果体与六种增益反应。
  `BattleSemantics.cs` 收着属性／状态／增益三张键表（原版是字符串联合类型，
  在这里做运行期校验用）。
- **解析（`SkillActionJson.cs`）**：联合类型靠判别字段（`kind`／`effect`）派发，
  认不出的值直接抛错，和原版内容校验同一口径。`SkillCatalog.Action` 从 `JsonElement`
  换成 `SkillAction?`，`Prepare()` 里顺带编译派生字段（原版 build 期跑 `compileSkillAction`）。
- **规则（`SkillActionRules.cs`）**：`skillClipName`／`skillClips`、`actionCues`、
  特效／音效／召唤三份清单（含增益内部的递归收集）、`needsTarget`（显式声明优先，
  否则按「对敌 + 范围大于 0」的触发项推断）、`skillEvents`、`skillSequence`、
  `settleSkillRepeat`／`skillRepeatSkippedFrames`／`skillPlaybackEvents`（连射的整次施放口径）。
- **编译（`SkillActionCompiler`）**：非连射动作的「帧号 → 事件下标」索引，spawn 按
  `[frame, until)` 展开。原版产出一份新对象；这里目录只建一次，所以就地写入派生字段（幂等）。
- **冷却（`CombatCooldowns.cs`）**：绝对截止帧、`trunc(基础帧×千分率/1000)`、
  缩放成 0 帧就不记账、快照只留未到点的、GM 无冷却开关不入快照也不清开关。
- **单元序列（`SkillUnitSequence.cs`）**：单元→目标两层展开；某目标在一个单元里失败后，
  后续单元跳过它（`set-attribute`／`clear-attribute` 豁免，它们不是命中判定）；
  一次结算最多 16 个目标，重复命中同样占名额。
- **空间（`SkillGeometry.cs`）**：固定落点过渡按 `switchFrame` 强制抵达；
  召唤落点按朝向起手的「正前、左、右、后」顺序在八像素网格上搜第一个可站点。
- **命中结算门（`CombatHitResolution.cs`）**：死亡动作排队到最外层结算之后执行，
  同一目标重复登记只留最后一次。已接在玩家普攻的结算外（`WorldScene.PlayerAttack` 的 `_hits`）：
  伤害、仇恨记账、死亡现在共用同一个 `Run`，死亡走 `DeferDefeat`。
- **验证**：域测试 211 条全绿。其中「54 个动作与原版逐项一致」这条**不是手抄期望值**：
  `tools/export-skill-action-fixture.mjs` 用 `node --experimental-strip-types` 直接跑原版
  `skill-action.ts`／`skill-action-compiler.ts`，把每个技能的站位需求、三份资源清单、
  逐帧事件索引与序列长度导出成基准（`tests/data/skill-action-output.json`），C# 侧逐项比对；
  连射动作另外比对了每一帧的播放事件与「靶子第 3 帧倒下」的停止帧／跳过条数。
  `--skillcheck` 在真机内容上复核：`技能 90，主动动作 54，事件 102，结算单元 109，
  需要站位 21，连续施放 2，特效名 115`。

### 技能动作相关的差异

- **只有数据与规则，没有施放管道**：`CombatController` 仍只认普攻，`request(skill)`、
  动作派发（`combat-action-dispatcher.ts`）、单元执行（`combat-effect-executor.ts`）、
  状态与增益施加（`combat-conditions.ts`）都没迁。所以本轮新增的冷却库、单元序列、
  动作事件取用**都还没有调用方**——它们是下一段的现成零件，不是已经生效的行为。
- **`enemies[].skills` 与 `passiveUnits` 没解析**：敌人带哪几门技能、被动单元的修正表
  仍在内容里没取，所以敌人 AI 的技能筛选段还是恒空。
- **联合类型的 C# 形状**：原版是 TypeScript 字符串联合，这里用「抽象基类 + 每支一个派生类」，
  结算单元因为数值那支与普攻共用 `NumericUnit`，改用接口 `ICombatUnit` 表示。
- **`compileSkillAction` 就地写**：原版返回新对象、不改入参；这里目录只建一次，
  所以直接写入 `EffectNames`／`SoundNames`／`SummonNames`／`EventFrames`／`RequiresTarget`
  （重复调用幂等）。若将来要按伙伴成长再换一份动作，需要在 `WithGrowth` 之后再编译。
- **`PlanSummonSpot` 没有用例**：召唤落点搜索已按原版写出来（朝向起手的四向扫描），
  但世界里还没有召唤物，没有可对照的行为，等召唤单元接上再补。
- **连射的播放口径只验到域层**：`skillPlaybackEvents` 的每一帧都与原版一致，
  但「动画回到起手姿势」这件事要表现层配合，现在还没有播技能动画的地方。

## 本轮：状态与增益容器（对照 `src/domain/combat-conditions.ts`）

**对应原始文件**：`src/domain/combat-conditions.ts`（整文件）、`state-application.ts`、
`action-state.ts`、`passive-skills.ts`、`combat-periodic.ts`，以及
`combat-damage-source.ts` 的 `normalDamageForClass`。

- **准入判定（`StateApplication.cs`）**：动作单元先看来源（没有来源直接失败）与概率门槛，
  再看「全免疫／逐状态免疫／专项免疫值」，最后按敌对来源掷一次抵抗；通过后带出三个折算
  （状态时长、增益时长、帧龄）。`FrameStateDurationProfile` 是原版 15/10 换算与折半分支，
  `SelectStateDurationProfile` 按两个折算选分支并在缺分支时报错。
- **容器（`CombatConditions.cs`）**：增益与状态各一张表。同 id 增益只留最强的一份——
  新的一份强度不高于旧的就直接拒绝，否则层数 +1（上限 `maxStacks`）并重算时长；
  叠层不是叠运算次数，而是把运算的操作数乘上层数（`StackOperation`），百分比不会逐层连乘。
  时长有两种口径：毫秒计时按 `tickMs` 跳周期效果，帧计时按 60 毫秒边界推进年龄，
  `pulseAfterAgeIncrement` 决定「先加龄再判」还是「先判再加龄」。
- **属性与战斗视图**：`Attribute` 依次套被动、增益修正、逐段斜坡与「待执行一次」的临时运算；
  `FighterView` 就是原版 `fighter()`／GetAttr20 的产物——物攻先并物理增幅与隐身增幅，
  减伤按防御与等级重算，副手不是盾时盾挡清零。命中结算之后只读这一份。
- **被动（`PassiveSkills.cs`）**：按职业技能顺序遍历，条件有 `always`／`stealthed`／
  `weapon-two-handed`／`weapon-short-or-long-sword`／`weapon-mace` 五种；
  等级越界钳到两端。`SkillCatalog` 顺带解析了 `passiveUnits`，伙伴成长档按原版清空它。
- **周期效果（`CombatPeriodic.cs`）**：七种周期效果换算成命令——固定伤害按层数乘；
  血咒先算「魔攻+智力+精力×1.2」，再按吸血率决定恢复给自己还是全队，返回「先恢复、再伤害」两条；
  `normal-damage` 按职业走物理或魔法；`light-command` 的治疗额外加 `精力/10`。
- **验证**：域测试 224 条全绿。新增 13 条：被动修正（**168 组**，由
  `tools/export-passive-modifiers-fixture.mjs` 跑原版 `passive-skills.ts` 生成基准，
  覆盖六职业 × 七种主手 × 隐身 × 两级）、概率门槛与状态单元取值、状态施加的四个拒绝理由与
  三个折算、帧龄换算与分支选择、强度覆盖／叠层／临时属性、帧计时状态到期与状态门、
  毫秒增益的周期回调、显式解除连带母增益、快照往返与持续特效门槛、资源端口调用次序、
  周期效果四类、战斗视图的盾挡清零。
  `--conditioncheck` 在真机内容上复核：`被动 3 条（武器 longsword）：防御 24→25，减伤 230→238`、
  `挂上 dark-strike（强度 101）：skillDamageBonus=210，寿命 75 帧，剩余 4620 毫秒`、
  `推进 2 帧后持续特效 2 条`、`状态门：…=True`。

### 状态与增益相关的差异

- **还没有调用方**：世界场景里没有 `CombatConditions` 实例，所以本轮的东西**都没有接到游戏里**——
  `_playerFighter`／`enemy.Fighter` 仍是装配时算好的那一份，`Combatant.States` 也没有写入方。
  `state`／`buff` 单元的执行器已在「技能施放管道」那一轮补上（见下节），但场景侧仍未实例化。
- **无敌与回血端口没有实现**：`IInvincibilityPort`（GM 无敌、会话级开关）与 `IBuffResourcePort`
  （挂增益时按上限差额回血）只有接口和测试替身；场景侧还没接，所以调试无敌与
  `restore-health-from-max-health` 这类增益目前不产生效果。
- **快照形状**：原版是四组 `Map` 元组，这里用字典（C# 里的 Map 对应物），
  `StoredBuff`／`StoredState` 直接作为快照元素；原版靠 `structuredClone` 深拷贝，
  这里在 `CaptureState` 里复制一层字典与列表。两者都还没进存档，接入时按这个形状就好。
- **临时属性的两态**：原版是 `number | {operation}`，这里用一个
  `TemporaryAttribute { Value | Operation }` 表示——定值直接返回，待执行的一次运算算完就写回定值。
- **`combat-actor-lookup.ts` 没迁**：那 9 行只是「按 id 找角色」的查表口子，等服务端管道
  定了角色表形状再一起搬，避免现在造一个用不上的索引。

## 本轮：技能施放管道（对照 `src/domain/combat.ts` 与 `combat-effect-executor.ts`）

**对应原始文件**：`src/domain/combat.ts`（整文件，重写控制器）、`combat-unit-execution.ts`、
`combat-effect-executor.ts`、`attack-splash.ts`、`rect-distance.ts`、`heal-target.ts`、
`party-buff-targets.ts`、`party-slots.ts`、`target-charge.ts`、`rear-teleport.ts`、
`mana-drain.ts`、`action-healing.ts`、`combat-tempo.ts`。

- **控制器（`CombatController.cs`，整文件重写）**：从「只认普攻」扩到原版的全部入口——
  `request`／`requestManualSkill`／`requestTriggeredAction`（手动技能可以接管普攻，主动技能之间仍要等），
  扣蓝（先 `canSpendMana`、进入出手时再 `spendMana`）、冷却（起手即占）、
  射程加成同时放宽起手搜索与追近、`canAutoApproach` 与 `canFinishApproach`、
  冲锋（贴身的顶身段与抵达帧）、背后瞬移（找不到落点就摘掉 units 事件、动画照播）、
  捕获目标、连射的「整击边界」与「发射帧转身」、`units` 事件交给 `executeSkillUnits`、
  以及 `snapshot()` 里的真实冷却表。
- **单元执行（`CombatUnitExecution.cs`）**：`reuse-previous` 复用上一次目标、`target-area`
  先选点再改写当前目标、每个单元准备一次数值、失败目标穿透到后续单元、`resolved` 只对非跳过回报。
- **效果解释器（`CombatEffectExecutor.cs`）**：十二种单元分支。先过「目标在不在场 → 施法者在不在场 →
  单元存不存在 → 战斗视图拿不拿得到」，再过敌对伤害门（免伤）与无敌门（只挡 HP），
  然后按等级取档、按 `source` 读来源属性算数值。增益／状态吃概率门槛，状态还要走
  `StateApplication` 的三个折算；治疗按 `healingPowerRate` 放大并只把「实际回上去的量」记进仇恨；
  吸蓝按目标实际扣除、施法者拿满额；自伤先打自己再叠一层已学被动；
  物理／魔法单元走 `HitResolver`，带 `usesSkillDamageBuff` 时读 `skillDamageBonus` 并在命中后
  清掉 `dark-strike`。
- **选人与位移规则**：范围选点（当前目标／凝视目标／评分搜索）、按角色池收集（免伤目标占名额、
  16 上限）、治疗选人（13/10 放大评分、矩形格距 +2）、队伍增益（三槽、0 表示不限距离）、
  冲锋 A*（101 步上限、四邻接）、背后瞬移（四向按「背后→两侧→正面」逐格试）。
- **接口形状**：`ICombatPort` 补到原版的完整面子（冷却、法力、队伍槽、治疗候选、整盒定位、
  可达性、地图边界、`Frame` 派发、`Unit`／`PrepareUnit`／`UnitFeedback`／`RunUnitSequence`），
  能省的都用默认实现省掉了；`CombatSnapshot.Cooldowns` 从「恒空的帧数字典」改成真实的
  `Cooldown` 表，与原版对齐。
- **验证**：域测试 228 条全绿。新增 4 条，其中两条是**基准比对**：
  `tools/export-combat-rules-fixture.mjs` 直接跑原版 `attack-splash.ts`、`heal-target.ts`、
  `party-buff-targets.ts`、`target-charge.ts`、`rear-teleport.ts`、`mana-drain.ts`、
  `action-healing.ts`、`combat-tempo.ts` 与 `combat.ts` 的 `resolveCueTargets`，
  把 6 组选点、20 个范围目标、6 组治疗评分、3 组队伍增益、3 组冲锋、5 组瞬移、14 条公式与
  11 组触发项选人导出成 `tests/data/combat-rules-output.json`，C# 侧逐项比对；
  另一条拿真实 `battle.json` 把 **54 个动作的 109 个单元**全跑一遍（每个单元都必须给出结果，
  跳过数为 0）。剩下两条是控制器（扣蓝、起手占冷却、`units` 派发到目标）与
  效果解释器（物理单元命中 10 点、无敌只挡血量、离场跳过／施法者离场失败）。

### 技能施放相关的差异

- **表现层派发没迁**：`combat-action-dispatcher.ts` 管的是挥击槽、投射物、过渡、召唤落点、
  屏幕填充与震屏——全是表现层。本轮只在场景的敌人端口里实现了「普攻的命中回调」这一小段
  （`EnemyPort.Frame`），技能的事件派发**在场景里还没有落点**：域层算得出该放什么，
  但没人画。敌人的 `Frame` 分支因此对技能直接返回。
- **`combat-runtime.ts` 没迁**：动作时间轴、帧时长累加、在途投射物、定时任务与 `cancel(owner)`。
  场景仍用自己的 `MeleePlayback` + 逻辑帧时钟驱动动作；两者行为一致，但原版那份
  「`basicAttackWait` 等待动作」「攻速随帧重算」「`hasPendingBasicStrike`」都没有对应物。
- **反应系统没迁**：`skill-reactions.ts`（262 行）与 `combat-reaction-pipeline.ts`（100 行）
  都没搬，所以 `ICombatEffectPort` 的 `Reactions`／`LearnedBuff`／`RearBonus` 目前没有实现，
  灵魂之剑、血之剑、愤怒之盾这类「命中后追加效果」不会发生。测试替身把它们写成空操作。
- **世界里还没有人放技能**：玩家侧没有控制器（普攻仍是占位），技能页只读；敌人的
  `enemies[].skills` 与 `passiveUnits` 也没解析。所以这一轮接的是**管道**，
  不是「玩家已经能放技能」。
- **`selectBasicAttack`（双持／战栗的狂气）留空**：要靠装备与衣柜配方，装备系统那部分没迁，
  钩子保留成「原样返回普攻规则」。
- **`basicAttackWait` 与 `BasicAttackSelection` 没迁**：战栗的狂气带的那段等待动作没有对应类型，
  所以 `SelectBasicAttack` 直接返回普攻本体的类型。
- **冲锋的整盒判定**：`canPlaceBody` 只实现了地形判定，没有「身体压墙」的整盒查询；
  敌人也不会冲锋，所以暂时只影响将来的玩家侧。
- **类名带后缀**：`RearTeleport` 已被技能动作里的 `rearTeleport` 段占用，搜索函数叫
  `RearTeleportRules`（对照关系写在文件头）。

## 本轮：反应系统与战斗运行时（对照 `src/domain/skill-reactions.ts` 与 `combat-runtime.ts`）

**对应原始文件**：`src/domain/skill-reactions.ts`（整文件）、`buff-reactions.ts`、
`combat-reaction-pipeline.ts`、`combat-runtime.ts`（整文件），以及 `battle.json` 的 `reactionsByRank`。

- **技能反应（`SkillReactions.cs`）**：二十一种反应各一支类型（判别键 `kind`），
  十八个事件阶段、六种命令。`LearnedReactions` 按职业技能顺序取「等级那一档」，
  超出长度用最后一档；`Effects` 逐档收集特效名（灵魂之剑两串、血之剑的 `life-drain`、
  残影的烟雾与隐身增益、其余走增益内部的递归收集）。
  `Resolve` 逐阶段结算：概率门槛是「1000 以内且严格小于阈值」，
  残影那一段**即使没学也照抽骰子**（否则后面反伤扩散与痛苦火焰会拿到不同随机数），
  双手武器的本能阈值按 15/10 放大。`ExecuteBloodThirst` 单独一支：先恢复生命并播特效、
  再读当前回魔属性，顺序不能反。
- **增益反应（`BuffReactions.cs`）**：六种反应、六个事件、五种命令。非物理一律返回空；
  武器格挡的反晕排在反制减益之前；`mana-on-physical-success` 由 `physical-success` 事件触发；
  回避类只在落空／武器格挡／魔法盾挡时给防守方，成功队伍类只取前三槽。
- **反应链（`CombatReactionPipeline.cs`）**：十六步按原版次序走一遍，端口把
  「追击、反伤、转移、召唤物主人链」交回宿主。次序不能挪——骰子是按次序消耗的。
- **运行时（`CombatRuntime.cs`）**：控制器注册与请求（手动／触发／普通三条入口）、
  动作时间轴（动作帧数取「技能序列长度 → 普攻有效周期」，每帧按当前攻速重算周期）、
  定时任务（同帧按登记号排序、4096 上限、先移除再执行）、在途攻击（trace 跟人、position 朝发车点、
  目标消失就收尾）、过渡（原地／飞行／切换帧三种）、暂停主、`cancel(owner)`、快照与恢复。
- **内容**：`SkillCatalog.ReactionsByRank` 解析 22 门技能各八档（新增
  `SkillReactionConverter`，判别值认不出直接抛错）；伙伴成长档按原版清空。
- **验证**：域测试 237 条全绿（新增 9 条）。其中四条是**基准比对**：
  `tools/export-reactions-fixture.mjs` 直接跑原版 `skill-reactions.ts` 与 `buff-reactions.ts`，
  导出 22 门技能的特效清单、6 个职业的已学反应、**26 条事件用例**（覆盖全部十八个阶段）、
  4 条嗜血、**72 条增益反应**；骰子用同一个 mulberry32 序列，C# 侧逐条比对命令串。
  剩下五条是运行时：定时任务按帧到点与同帧次序、动作逐帧推进与周期末收尾、
  在途攻击逐段抵达与目标消失收尾、原地过渡到点落位、暂停冻结。
  `--reactioncheck` 在真机内容上复核：`已学反应 5 条（职业 dark-knight）`、
  `带反应的技能 22 门`、`soul-sword 物理命中：2 条命令`、
  `命中反应链 10 步：buff:physical-avoidance→…→proc`、`运行时定时任务：第 1 帧跑 0 次，第 2 帧跑 1 次`。

### 反应系统与运行时相关的差异

- **仍然没有接到世界里**：世界场景没有 `CombatConditions` 实例、`Combatant.States` 没有写入方、
  `ICombatEffectPort` 的 `Reactions`／`LearnedBuff`／`RearBonus` 也没有实现，
  所以这一轮的东西**只在域层与自检里跑**，真实命中还不会触发灵魂之剑、血之剑这类反应。
- **`combat-action-dispatcher.ts` 没迁**：它管的是挥击槽、投射物、过渡、召唤落点、屏幕填充与震屏，
  属于「事件 → 画面」，需要先补普攻定义的 `dispatch`／`projectile`／`transition`／`swingOrder` 解析。
  运行时的 `Fly`／`Transition` 已经在域层跑起来了，但世界里没有画它们的地方。
- **运行时没有替换场景的播放器**：世界仍用自己的 `MeleePlayback` 与逻辑帧时钟驱动普攻，
  行为一致，但没有 `basicAttackWait`（战栗的狂气）与「攻速随帧重算」的对应物。
  这两条要等运行时接进场景时一起换。
- **`learnedSkillReactions` 的伙伴分支**：原版按 `skillForGrowth` 取反应表，伙伴档没有
  `reactionsByRank`；这里 `SkillForGrowth(id, companion: true)` 已按原版清空，但世界里的
  伙伴技能还没接，所以只验证了主角那一档。
- **`SkillReactionBuff` 的形状**：它本来是「技能反应」与「增益反应」共用的，
  内容里以 `{key, rankPriority, effect}` 出现，本轮补上了 JSON 键名与反序列化。
- **`hitReactionPort` 的两个钩子没有实现**：`moltenReflection`（灼热反伤）与
  `holySacrificeTransfer`（圣徒之牺牲）在反应链里按次序调用了，但宿主侧要等增益系统接入才有动作。

## 本轮：音频系统（对照 `src/application/game-audio.ts`）

音频整块补齐。原版是 Phaser 的 SoundManager + 加载队列；Godot 侧改成「两条循环轨各一个
`AudioStreamPlayer`、音效走一个小播放器池」，语义与调用点逐条对齐。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `audio.json` 的 `AudioCatalog` | `domain/Audio/AudioCatalog.cs` | 13 首 BGM、170 条音效、10 种武器反馈、敌人三条、11 项界面音效、54 门技能音效 |
| `game-audio.ts` 的 `AudioPreferences`／`preferences()` | `domain/Audio/AudioSettings.cs` | 只有显式 `false` 才算关；缺字段与坏 JSON 按开；本机偏好落 `user://audio-settings.json` |
| `playerHit` 的选音次序 | `domain/Audio/AudioCueRules.cs` 的 `PlayerHit` | 落空 → 敌人受击声 → 暴击 → 被格挡 → 按权重抽普通命中；未知武器退回徒手 |
| `prepareCombat`／`prepareUi` | `AudioCueRules.PrepareCombatNames`／`PrepareUiNames` | 升级音、盾挡、持续伤害、全部武器四种反馈、全部敌人三条、参战技能与动作自带音 |
| `GameAudio` 本体 | `scripts/Application/GameAudio.cs` | `enterMenu`／`enterStory`／`enterMap`／`setStoryMusic`／`stopStoryAudio`／`captureStoryAudio`／`restoreStoryAudio`／`effect`／`ui`／`playerHit`／`shieldBlock`／`periodicDamage`／`playerLevelUp`／`playerSkill`／`monsterAttack`／`monsterDeath`／`prepare*` |
| 设置页的音乐／音效两行 | `Ui/SystemPanel.cs` 的 `RenderSettings` | 位置照原版：音乐 80、音效 170，帧率 260、暴击 350、全屏 440、移动方式 530、操作设置 620 |
| `UI_EVENTS.select` → `audio.ui('select')` | `Ui/PanelGfx.cs` 的 `UiSound` | 原版挂在 Phaser 全局事件总线，每个按钮都响；这里所有按钮都经 `PanelGfx.Hit` 建，接在那一个入口上 |
| 剧本 `sound`／`stop-audio`／`music` | `WorldScene.PlayPresentation` | 三种演出项从「未实现」变成真执行；`music` 的 `null` 表示停 |
| 剧本 `map-effect` | `Rendering/MapEffectTone.cs` + `StoryStage.SetMapEffect` | 原版 `0x32`／`0x33` 写 `MAP_nBaseEffect`，每帧走 `GRP_AddColorTone(2,0)`；这里把 `mapEffectTone` 那个 4×5 颜色矩阵写成 canvas_item 着色器 |
| 命中／击杀／升级／开箱／接交任务音效 | `WorldScene` 的 `PlayerAttack`／`SettleEnemyContact`／`KillEnemy`／`GrantDefeatExperience`／`OpenChest`／`InteractWithNpc` | 调用点照原版：`playerHit`、`monsterAttack`、`shieldBlock`、`monsterDeath`、`playerLevelUp`、`chestOpen`、`questStart`／`questComplete` |

新增测试 4 条（目录解析与引用完整性、选音次序与权重、预加载清单、偏好读写），
域测试从 237 条增至 **241 条，全部通过**；`--storyaudit 700` 仍是 **693 段全部正常结束**，
`--autoplay --exitcheck` 仍通过（`切图成功：shadow-forest-west`，零「找不到路」）。

两处与原版的实现差异（行为一致，机制不同）：

- **没有加载队列**。Phaser 要先把音频解码进 cache，所以原版有 `pending`／`queued`／`failedUntil`
  与「加载完再补播」的队列；Godot 的 `AudioStreamMP3.LoadFromFile` 是同步读盘，没有等待窗口，
  补播队列因此没有对象。原版的 `retainedMusic`（保留上一首 BGM 的解码缓存）同理退化成
  「按路径缓存解码结果」。
- **音效是固定 12 条播放器轮流复用**，不是每次 new 一个。原版没有上限（可无限叠加），
  这里池子够大时行为一致（同时叠放互不打断），只是省掉反复建节点。
- **退出时偶发的 ObjectDB 泄漏警告**：无头回归里大约一半的运行会在退出时打印
  `ObjectDB instances leaked at exit`，指向 `AudioStreamMP3` 与它的 playback。
  已确认是**引擎退出清理与音频线程的回收竞态**，不是代码持有的稳定引用：
  同样的运行有干净退出、也有告警退出；而把音频层整个关掉（`--noaudio`）后连跑 6 次全干净。
  已经做的缓解是 `GameAudio.Shutdown()` 在 `Quit()` 之前停播、摘节点、释放解码缓存；
  剩下的窗口在引擎内部，代码侧无法进一步收敛。**不影响功能与存档**，只是退出日志噪音。

## 本轮：剧情特效与世界物件（对照 `src/rendering/effects.ts` + `story-presenter.ts`）

剧本演出项最后两类补齐。至此 `--storyaudit 700` 的「未实现演出」稳定为 **0 类**。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `content.ts` 的 `EffectClip`／`EffectLayer`／`StoryEffects` | `domain/Content/WorldIndex.cs` | `world.json` 的 `storyEffects`（19 个特效）解析出片段、层、层位；`ActorDefinition` 补 `effectAnchor`／`headAnchor` |
| `rendering/effect-colors.ts` | `domain/Effects/EffectColors.cs` | 层怎么画（四种直接混合 + `backdrop`）、契约版本校验、`backdrop` 的近似规则、整份内容的问题清单 |
| `rendering/effects.ts` 的 `createEffect`／`setEffectClip` | `scripts/Rendering/EffectSprite.cs` | 横向片带切 `AtlasTexture` 帧、按 `frameRate` 推进、锚点比例换算、层混合材质、播完自毁 |
| `story-presenter` 的 `effect` 分支 | `StoryStage.Effect` | 挂在演员身上，锚点取 `effectAnchor`；演员不可见时不画（原版那条注释：别让感叹号单独浮在地图上） |
| `story-presenter` 的 `location-effect` 分支 | `StoryStage.LocationEffect` | 按地图像素坐标放置，按 `placement` 分到地面层（`ZIndex = -1`）或角色之上 |
| `story-presenter` 的 `world-object` 分支 | `WorldScene.PlayPresentation` + `WorldSink` | 内嵌的 `command` 走同一条 `WorldCommands.Apply`（原版两者调同一个 `StoryWorldPort`），786 处全部落地 |

新增测试 3 条（真实 `world.json` 的 19 个特效逐层校验、层绘制规则与版本/未知运算/未知方式、
角色锚点解析），域测试 241 → **244 条全绿**。

实现差异（行为对齐，机制不同）：

- **`backdrop` 层按最接近的混合画**。原版这两类运算要读背景像素（颜色减淡按背景截顶），
  导出阶段单独标出来；读背景的合成路径两边都还没有，所以按「有 multiply 就正片叠底、否则相加」
  处理——这条规则照抄 `backdropApproximation`，与参照原型完全一致。
- **特效不做图集合并**。原版把帧打进 `effect-atlas` 页；这里直接从横向片带切帧，
  省掉构建期的图集生成步骤，画面相同（同一批 PNG、同一组帧矩形）。
- **`refresh-appearance` 已接**（本轮）：它依赖 `actor-appearance` 世界命令（10 处），
  舞台按「角色 id → 当前外观」取素材重建演员，位置与朝向保留。
  与原版的差别：原版是丢弃舞台快照后整幕重放，这里只重建外观真的变了的演员——
  画面结果相同，代价更小。

## 本轮：动作派发器（对照 `src/domain/combat-action-dispatcher.ts`）

派发器是「这一帧该放什么特效、该结算哪一下」的唯一决策点，纯域层、不碰引擎。
本轮把它整份搬进来，并补齐它依赖的普攻定义解析。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `combat-action-dispatcher.ts` 的 `CombatActionDispatcher` | `domain/Combat/CombatActionDispatcher.cs` | 普攻与技能两条分支：普攻按挥击帧／命中帧派发，技能按十一种事件派发 |
| `CombatActionPort` | 同文件的 `ICombatActionPort` | 表现层要实现的回调：pose／effect／flight／screen／notify／召唤落点 |
| `ActionDispatchRunner` | 同文件的 `ActionDispatchRunner` | 派发的收尾：主体 + 「命中之后」那一步（`swingOrder: after-strike` 用它） |
| `battle.ts` 的 `BasicAttackDefinition` 表现字段 | `Content/BattleContent.cs` | 补 `dispatch`／`projectile`／`swingOrder`／`swingPlacement`／`projectilePlacement`／`impactPlacement`／`targetEffects`／`transition`（此前是原始 JSON） |
| `casterStrikes`／`summon`／`spawn` 三个子过程 | 同上 | 施法者多点特效、召唤落点复核与抖动、屏幕散布，逐条照搬 |
| `resolveCueTargets` 的 impact 分支 | 复用 `CueTargets.Resolve` | 命中特效按当前目标解析 |

新增测试 2 条（普攻派发次序与 `after-strike` 排序、投射物普攻「发出飞行 → 抵达才结算」），
域测试 244 → **246 条全绿**；`--autoplay --exitcheck` 仍通过。

**世界侧还没接线**：派发器需要一份常驻的 `CombatRuntime`、`CombatConditions`、
`ICombatEffectPort` 的三个钩子（反应／已学增益／背击加成）与「姿态播放」入口，
这些是世界战斗系统的一部分，不在本轮范围内。所以现在**派发器可用、但世界还没调它**——
玩家普攻仍走原来的简化路径。这是刻意的：先把纯逻辑搬对并验完，接线单独一轮。

## 本轮：战斗运行时与状态容器的世界接线（第一步）

派发器的宿主开始就位。这一步只建「常驻实例 + 时钟 + 两个端口」，不改任何现有战斗行为。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `world-combat.runtime`（`new CombatRuntime(()=>session.combatTick)`） | `WorldScene.CombatRuntime` | 逻辑帧循环里逐帧 `Step`，与敌人决策、动作播放同一个拍子 |
| `world-combat.conditions`（`createConditions`） | `WorldScene.Conditions` | 场景里唯一一份；资源容量与无敌两个端口接会话 |
| `captureResourceCapacities`／`onApply` | `SceneBuffResourcePort` | 容量读角色卡／名册实例；`onApply` 两条分支（按上限比例回血、立即加魔）照搬 |
| `session.isInvincible` 三个回调 | `SceneInvincibilityPort` | 记在场景的集合里，刻意不进存档（原版同） |
| `restoreHealth`／`setMana` | `WorldScene.RestoreHealth`／`RestoreMana` | 主角写角色卡、敌人写名册实例；数值夹在 0 与上限之间 |

`--reactioncheck` 增加一段守门：常驻运行时能排活、无敌读写来回、主角上限读得到（1672／200）。
域测试仍是 **247 条全绿**；`--autoplay --exitcheck` 通过。

**还没接的**：`ICombatActionPort` 的实现（pose／effect／flight／screen／召唤落点）与
`ICombatEffectPort` 的二十五个成员。后者的 `Attribute`／`StateRequest` 要先有「被动与增益求值」
接到世界，否则只能给半成品数值——宁可分开做，也不先用错的数跑起来。

## 本轮：主角普攻走真实动作链（对照 `src/scenes/world-combat.ts` 的 `attack`／`createPartyController` 与 `src/domain/combat.ts` 的 `CombatController`）

上一轮把派发器搬完、把常驻运行时与状态容器就位，但世界没调它——玩家普攻仍是「420 毫秒冷却 +
找 40 像素内最近的怪 + 直接结算」。本轮把这条占位路径换成原版那条：
**请求 → 控制器选目标/追近 → 运行时按逻辑帧推进 → 派发器逐帧派发 → 命中帧结算**。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `world-combat.attack()` 的无参分支 | `WorldScene.PlayerAttack` | 只做「交给控制器请求」；不再自己判冷却、不再自己找怪 |
| `runtime.request({actorId, mode:'normal'})` | `CombatRuntime.Request(PlayerCombatId)` | 拒绝时原样返回（忙/没目标），不再有隐式重试 |
| `new CombatController(id, attack, port)` | `WorldScene.EnsurePlayerCombat` | 首次出手时装配并 `RegisterActor` 登记到常驻运行时 |
| `createPartyController` 的玩家端口 | `scripts/Scenes/PlayerCombatPort.cs` | actor／candidates／isAlive／facing／moveToward／stop／canStand／play／frame／contact／clearEffects |
| `movement.toward` | `ApproachCombatTarget` + `FollowCombatApproach` | 每帧朝目标直线走一步，不走 A*；手动输入优先打断它 |
| `playAction` | `PlayPlayerAction` | 落朝向 → `BeginAttack` 接过取帧权 → `runtime.play` 按逻辑帧推到收尾 |
| `presentActionFrame`（`dispatcherFor(...).frame`） | `DispatchPlayerFrame` | 包在 `CombatHitResolution.run` 里，多段命中要等最外层收尾才拆目标 |
| `attackContact` 的物理部分 | `SettlePlayerContact` | 沿用原有掷骰／扣血／飘字／记仇恨／排死亡，只是触发时机改由命中帧给 |
| 派发器的 `pose`（`presenter.projectFrame`） | `PoseCombatFrame` | 普攻按逻辑帧取素材帧（`DrawAttackFrame`）；技能按 `skill-<id>-<朝向>` |
| `presenter.renderEffect`／`renderFlight`／`screenFill` | `SpawnAttackEffect`／`ApplyFlightEvent`／`FlashScreen` | `SceneActionPort` 的落点，特效按四向索引取素材 |
| `battleCatalog.attackEffects` | `BattleContent.AttackEffects` + `EffectClip()` | 158 条；按朝向取，缺朝向退回 `south`，查不到返回空 |
| `battleCatalog.feedback` | `BattleContent.Feedback` | `digits` 是五组（敌／敌暴击／我／我暴击／落空）、`shakeOffsets` 是 `{x,y}` 点表，照原类型解析 |

顺带修掉一个真实错误：特效层号原来写成 `ZIndex = 10000`，超出 Godot 的
`CANVAS_ITEM_Z_MAX`（4096），每放一次特效都会报一条引擎错误。现在按地图自己的三档
（地面 -1000／人物按 Y／树冠 1000）取「比树冠高一档」的 1001。

新增 `--attackcheck`（配 `--map <有怪的图>`）：贴一只怪到身边，按一次普攻键，断言
「请求后状态不是 idle」「派发器真的推过帧」「命中帧真的派生了接触」「怪物掉血」「动作回到 idle」。
因为它走的是真实输入之外的同一条 `PlayerAttack`，落空（掷骰不过）会连试最多四次。
实测 `training-dungeon-two`：派发 30 帧、接触 3 次、734 → 721。

域测试 **248 条全绿**（新增 1 条：`attackEffects` 158 条与 `feedback` 五组数字按真实内容解析）；
`--enemycheck`、`--autoplay --exitcheck` 均通过。

**已完成**：普攻的整条链（含挥击／命中特效、投射物普攻的飞行、`after-strike` 排序、在途攻击收尾）。

**仍待完成（同一块工作的下一段）**：

- **命中反馈的表现层**仍是旧的「飘字 + 音效」。原版 `showHit` 会按 `feedback` 出数字贴图、
  普通／技能／暴击三种冲击、暴击光环与爆闪、震屏——这些走 `ICombatEffectPort` 的二十五个成员，
  而其中的 `Attribute`／`StateRequest` 要先有「被动与增益求值接到世界」，所以整块留到下一轮。
- **技能分支没接**：法力、冷却、单元结算、归属判定都还没有，`Request` 目前只会发普攻。
- **敌人仍走旧的手写播放循环**（`MeleePlayback` + `AdvancePlaybacks`），没并到 `runtime.play`。
  两套并存是这一轮的取舍：先让主角走对，再把敌人挪过来，免得一次改两边、出问题分不清是谁的。
- 特效的落点只区分 `above-characters`／`ground`／其余，原版的 `attached`／相对受击者的落点还没做。
- `CanReach` 返回 `null`（不检查可达性），只影响尚未接入的技能位移。

## 本轮：敌人并入同一条动作运行时（对照 `src/scenes/world-combat.ts` 的 `buildEnemy` 里的 `play`／`frame`）

上一轮只把主角接上了派发器，敌人仍走场景手写的播放循环（`MeleePlayback` + `AdvancePlaybacks`），
于是场上并存两套「按帧推进动作」的机制。原版没有这个分叉：所有角色都由
`runtime.play(action, …)` 排帧、由 `CombatActionDispatcher` 逐帧派发。本轮把敌人挪过去。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `playAction`（主角与敌人共用） | `WorldScene.PlayCombatAction` | 按施法者身份解析节点；主角额外落朝向、清追近目标 |
| 敌人的 `frame` 端口 | `EnemyPort.Frame` → `DispatchCombatFrame` | 与主角同一个派发器：挥击特效、命中帧、投射物都同源 |
| `runtime.cancel(id)` | `CombatRuntime.Cancel(身份)` | 撤动作、死亡、切图都走它，不再维护场景自己的动作表 |
| — | 删除 `MeleePlayback`／`_playbacks`／`AdvancePlaybacks`／`PlayMeleeAction` | 一套机制就够，留着只会让两边行为漂移 |

顺带修掉上一轮埋下的一个冲突：`UpdateCombat` 原来「时钟按真实耗时跳 N 帧、循环只补 4 帧」，
而运行时要求帧号逐个加一，敌人一进运行时就抛「战斗运行实例必须逐逻辑帧推进」。
现在时钟本身也只走补帧的那 4 帧，两边拍子一致。`--enemycheck` 里推脉冲的那段也从
`UpdateCombat(2f)` 改成逐帧 60 毫秒（同样是因为有补帧上限）。

验证：`--enemycheck`（普攻结算 1672→862、资源脉冲 +198、仇恨接战、击败与重建全部通过）、
`--attackcheck`（派发 10 帧、接触 1 次、734→708）、`--autoplay --exitcheck`，三条都零 ERROR。

## 本轮：命中反馈画到屏幕上（对照 `src/rendering/combat-feedback.ts` 的 `CombatFeedback`）

上一轮把「这一下该画什么」的判定搬进了域层（`combat-feedback.ts`），但画面仍是飘字占位。
本轮把画的部分搬进来，替掉普攻与怪物命中两处的 `SpawnDamageText`。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `CombatFeedback`（渲染类，94 行） | `scripts/Rendering/CombatFeedbackView.cs` | 32 个数字槽、冲击的 attached 两种落法、暴击震屏 |
| `createEffect(...)` + `anims` 序列 | `EffectSprite.CreateSequenced` | 数字第 4 帧按停留帧数重复、每位延迟 60 毫秒起步，引擎动画表表达不了，改为逐帧步进 |
| `attackEffects[name].clips.default` | `EffectClip(name, "default")` | 冲击类素材按 `default` 取；数字素材按数字字符（`0`…`9`）取，不是朝向 |
| `camera.setFollowOffset` 震屏 | `Camera2D.Offset` 逐段推 | 按 `shakeOffsets` 每段 60 毫秒，收尾还原 |
| `world-combat.showHit` 的表现部分 | `WorldScene.ShowHitFeedback` | 域层判完交给视图；音效仍走原有那条 |
| `Array(32)` 数字槽 + `reusableDigit` | 同名同义 | 空槽优先，满了挑进度最大的复用；尚未过延迟的不参与 |

主角与怪物的命中结算现在都走 `ShowHitFeedback`；`SpawnDamageText` 只留给拾取提示
（捡钱、捡物品的原版提示也是同一种文字）。

`--attackcheck` 增加「画出了数字」断言：实测 13 点伤害出现 3 位数字（含怪物反击的一位）。
验证：`--attackcheck`、`--enemycheck`、`--autoplay --exitcheck` 全过，零 ERROR。

**这一块还欠的**：受击者的白闪（原版 `statusColors.flash`）与震动反馈（`navigator.vibrate`）；
暴击装饰开关（原版读 `displaySettings.criticalDecorations`，这里恒开）。

## 本轮：属性求值接到世界（对照 `world-combat.actorAttribute` 与 `resourceCapacityInputs`／`readResourceCapacity`）

原版所有战斗数值都过 `actorAttribute` 一条链：**容器临时修正 → 基础值（面板／敌人档／
默认表／装备词条）→ 被动与增益**，最后按名单钳非负。此前世界只有「角色卡直接读数」，
被动与增益两层是空的——这正是效果端口一直没接的原因。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `actorAttribute(id, key)` | `WorldScene.AttributeOf` | 分支次序照搬：缓存 → bestNormalDamage → 攻击附率六键 → 减仇恨 → 副手率 → 威胁生成 → 恢复四键（叠加装备词条）→ 面板／战斗档 → 叠被动增益 → 钳非负 |
| `equipment-attack-procs.ts`／`equipment-threat.ts`／`equipment-recovery.ts`／`dual-wield.ts` | `domain/Combat/EquipmentAttributes.cs` | 四个小文件合成一份：攻击附率、减仇恨、副手三件、恢复三词条 |
| `resourceCapacityInputs`／`readResourceCapacity` | `ResourceCapacityOf` | 容器按「基础值 + 被动」缓存；重算出的主角上限写回角色卡战斗期覆盖（`setCombatResourceCapacity`） |
| `partyPassives(id)` | `PassivesOf(id)` | 主角被动按当前技能配置与隐身状态取；**队伍光环一层没接**（队员还没有世界实体） |
| `play` 里的 `getAttackSpeedRate` | `PlayCombatAction` 给动作赋回调 | 基础 1000、每帧取当前值；主角与敌人都接。`CombatAction.GetAttackSpeedRate` 因此由 init 改 set |
| `rangeBonusUnits` | `PlayerCombatPort.RangeBonusUnits` | 狙击这类被动的射程加成 |

`--attackcheck` 补一段属性链观察（攻速／射程加成／生命上限／六附率）并守门
（攻速 ≥ 1000、上限 > 0）。实测暗黑骑士 1 级：攻速 1000、射程 +0 格、上限 1672、六附率全 0
（开局装备没有这类词条——数值合理）。

验证：域测试 **255 条全绿**（+1：四组装备词条函数）；`--attackcheck`、`--enemycheck`、
`--autoplay --exitcheck` 全过，零 ERROR。

## 本轮：命中反应链接到世界（对照 `world-combat` 的 `resolveHitReactions` 与各反应宿主函数）

原版每次命中之后有一条 16 步的有序反应链（域层 `CombatReactionPipeline` 早已搬好），
宿主端口一直空着——血之复仇、扰乱、魔焰反射、攻击附率这些「打中之后才会发生的事」全都没有。
本轮把宿主补齐并接进普攻接触结算。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `attackContact`（主体） | `SettleBasicAttackContact` | 伤害定义的基数（`actionDamage`）→ 背后渗透 → 物理/魔法掷骰 → 反应链 → 提交；主角与怪物共用 |
| `settleHit` | `SettleHit` | 扣血、清睡眠、排死亡、仇恨、命中反馈与音效；反应链的递归伤害也走它 |
| `react`／`reactToBuff` | `React`／`ReactToBuff` | 按已学等级解析命令（血之盛宴走专门执行序）；命令落到回血/回魔/特效/重置冷却/叠增益 |
| `applyActorBuff` | `ApplyActorBuff` | 主人侧寿命换算（亲和精灵的 `ownerRateFrames`）、深呼吸增量帧、状态准入判定、接受后的子增益（魔甲父子复制规则） |
| `stateApplicationRequest` | `StateApplicationRequestOf` | 来源关系、目标固有规则（141 只怪的 `stateRules`）、装备免疫、实时抵抗 |
| `attackProc`／`attackProcDamage` | `AttackProc`／`AttackProcDamage` | 六阶段掷骰（`attack-proc.ts` → `AttackProc.cs`），火附溅射按角色池收集 |
| `moltenReflection`／`holySacrificeTransfer` | 同名 | 魔焰反射按物攻或有效防御算基数再掷溅射；圣祭转嫁带物理的 1000 门槛 |
| `disturbanceReaction`／`partyRevengeReactions` | 同名 | 扰乱抽已学阈值后挑候选嘲讽（`disturbance.ts` → `Disturbance.cs`）；血之复仇逐槽判定 |
| `learnedReactionBuff` | 同名 | 六个被动读反应表「已学到的那一级」，口哨走动作单元 |
| `applyStateConsequences` | `ApplyStateConsequences` | 动不了的状态打断当前动作 |
| 普攻 `damage` 字段 | `BasicAttackDefinition.Damage` → `NumericUnit` | 基数按施法者属性解析（`bestNormalDamage` 等来源键），不再绕开伤害定义 |

内容补解析：敌人的 `acceptsBuffs`（3 只）与 `stateRules`（141 只）、`statusAttackBuffs`（14 条）、
技能的 `followUpAction`；`BattleBuffEffect` 补 `Copy`。

验证：域测试 **255 条全绿**（+3：附率执行器、魔焰装甲、扰乱候选）；
`--attackcheck`、`--enemycheck`、`--reactioncheck`、`--autoplay --exitcheck` 全过，零 ERROR。

**这一块还欠的**：召唤物的主人反应（召唤物还进不了世界，入口按原版守卫留空）；
魔力宝石掉落（`dropMana`，掉落那一轮）；私有追击（地狱之落雷／神之定义）的
技能单元执行——掷骰按原版消耗，触发后明确记警告。
（后两项与召唤进世界已在下一轮补上，见「本轮：技能单元结算与技能施放」。）

## 本轮：魔力宝石拾取与召唤物击杀经验（对照 `world-combat.collectMana`／`settleHit` 的 `earnsExperience`）

两处「数据已就位、世界没接线」的欠账：

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `world-combat.collectMana` | `WorldScene.CollectMana` | 按收集者上限的百分比给全队回蓝；收集者按「操控者 → 上阵顺序」取第一个活人（操控者倒下那一帧仍可能踩到宝石），全灭时返回失败、宝石留在地上 |
| 地面拾取分流 | `ReceiveGroundReward` 的 `IsPickup` 分支 | 拾取物不进背包，直接结算成战斗资源；收不了就留在原地（原来一律留在地上） |
| `settleHit` 的 `earnsExperience` | `GrantDefeatExperience` 的判定 | 队伍成员**或队伍成员的召唤物**打死都算战功；原来只认 `killerId == player`，召唤物打死不给经验 |

验证：域测试 **274 条全绿**（+1：宝石拾取的比例、满蓝跳过与全灭收不了）；`--attackcheck` 照常。

**还欠的**：~~原版拾取后给每个成员播一次「恢复」表现（`outcomes.recover`）~~ —— **已补**，
见「本轮：战斗表现层 CombatOutcomes」。

## 本轮：佣兵团修正式进被动链（对照 `party-combat.ts`／`world-combat.partyPassives`）

原版角色的常驻修正只有一个组装入口 `memberCombatModifiers`：**职业被动在前、佣兵团技能在后**。
Godot 侧此前只算了职业被动，佣兵团的群体技能（长剑增幅、板甲防御、低血抗性……）完全没有进链，
所以招募到带群体技能的佣兵之后，主角的数值不会跟着变。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `domain/party-combat.ts`（整文件） | `domain/Party/PartyCombat.cs` | `memberCombatModifiers`＋`partyCombatModifiers`＋`partyProcSucceeds`；低血阈值 `≤ floor(maxHealth×30/100)`、六条装备口径、通用三键，次序逐条照搬 |
| `world-combat.partyPassives` | `WorldScene.PartyPassives`（`PassivesOf` 转发到它） | 武器取主手物品类别、护甲取身体那件；`health` 用角色卡当前生命、`maxHealth` 用角色卡上限（原版读的也是 `member.player.maxHealth`，不走容量求值，所以没有递归）；不在队伍里的角色直接空表 |
| 群体技能数值 | `Session.GroupModifiers()` | 原版 `session.party?.groupModifiers() ?? {}`，这里同一来源 |

`party-buff-targets.ts` 与 `party-slots.ts` 此前已迁（`PartyBuffTargets.cs`），这一轮没有改动。

验证：域测试 **274 条全绿**（+1：佣兵团修正的六条装备口径、低血阈值与概率判定）；
`--attackcheck` 数值不变（没有招募佣兵时群体数值全零），零 ERROR。

**还欠的**：~~`party-placement.ts` 的 `choosePartyLanding`~~ —— **已补**（连同它要的 `NavigationWorld` 端口），
见「本轮：伙伴落点与通行世界」。

## 本轮：装备普攻、双持与战栗的狂气（对照 `wardrobe.ts`／`frenzy-animation.ts`／`world-combat.selectBasicAttack`）

主角的普攻原本直接取 battle.json 里职业绑定的规则；原版是**按当前装备**从换装配方取，
并在每次出手前掷一次双持、一次狂气。这一轮把这三样补齐。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `domain/wardrobe.ts`（整文件） | `domain/Character/Wardrobe.cs` | 目录类型（外观／姿态／装备外观／伙伴外观）＋`hasOffhandShield`＋`costumeRecipe`；姿态合并次序「这组武器 → 职业片段 → 职业在这组武器下」逐条照搬，缺外观或姿态按原版抛错 |
| `frenzy-animation.ts`（整文件） | `domain/Combat/FrenzyAnimation.cs` | 狂气动画记忆：首次用初值、之后记住、换装只更新已记过的角色；存档形状是原版的二元组数组 `[[角色,帧数]]` |
| `session.ts` 的 `frenzyAnimations` | `Session.FrenzyAnimations` | 归会话并随存档往返；旧档没有这一项按「没触发过狂气」处理 |
| `combat-assets.ts` 的 `equipmentAttackFor` | `WorldScene.EquipmentAttack` | 取这组武器的普攻规则，片段名是写死的四向攻击 |
| `world-combat.selectBasicAttack` | `WorldScene.SelectPlayerBasicAttack` | 先判双持（掷中就换副手动作，没配方退回普通普攻），再判狂气（掷中换狂气动作；动画缺失退成「只等这么多帧」） |
| `BasicAttackWait` | `BasicAttackSelection`／`Active.BasicAttackWait` | 控制器接受「动画缺失」这一支：普攻留空、只记等待帧数，因此不出手也不结算 |
| `world-combat.updateEquipment` | `WorldScene.UpdateEquipment` | 换装后更新狂气记忆、重算普攻、撤掉当前动作再换；由装备签名比对触发（原版 `projectEquipment` 的同一手法） |
| `dual-wield.ts` 的 `chooseDualWield` | `EquipmentAttributes.ChooseDualWield` | 改成惰性回调：没资格时**连骰子都不取**（原来的写法在调用点就把随机取走了，序列会偏） |

同时修正一处口径：`canSelectSkill` 的副手盾判定改用 `hasOffhandShield`（只看物品类别，退回目录的
`defaultShield`），不再借用面板上算好的 `offHandShield`。

过程中自查出两个真实问题：换装配方误用背包**条目 id**（`owned-2` 之类）当物品 id，
导致主角普攻解析失败、完全不能出手；`frenzyWaitFrames` 用 `GetValueOrDefault` 读缺键会得到 0，
把「没有等待帧数」误判成有值。两处都已修好并用自检验证。

验证：域测试 **273 条全绿**（+1：换装配方与狂气记忆）；`--attackcheck` 通过（2 次普攻、派发 20 帧、
734→720），零 ERROR、零「换装配方无法计算」。

**这一块还欠的**：外观侧（变体、姿态、多图层绘制）没有接——`costumeRecipe` 只被战斗取用普攻；
伙伴的外观与姿态同理，等伙伴战斗实体那一轮。

## 本轮：技能单元结算与技能施放（对照 `world-combat.skillUnit`／`attack(key)` 与 `combat-unit-execution.ts`）

效果端口（`ICombatEffectPort` 全部二十五名）与技能请求两条链都接上了。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `skillUnit` 的端口字面量 | `SceneEffectPort`（嵌套类） | 二十五名逐条对照：可用性、阵营、战斗视图、属性、`prepareSkillUnit`、`applyActorBuff`、状态请求、召唤受命、召唤、回血、写魔、治疗反应、已学增益、背后渗透、反应链、`settleHit`、`dropMana`、免疫提示 |
| `prepareSkillUnit`／`unitValueSourceId` | `PrepareSkillUnit`／`ValueSourceIdOf` | 五维取面板（召唤物 ownerValues 读主人）；敌人没有五维按原版给全零 |
| `commandOwnedSummons`／`summonFromUnit` | 同名 | 受命动作记账（AI 未迁，记警告）；召唤按主人等级派生属性（`summon-stats.ts` → `SummonStats.cs`），寿命在施放时按主人属性换算 |
| `dropMana` | `DropMana` | `mana-gems.ts` → `ManaGems.cs`：阈值分技能/武器两套、四向落点带抖动、不可达回退下一个方向；落进 `GroundLootStore.AddFlying` |
| `combatFollowUp` | `CombatFollowUps.Run`（域层整文件） | 掷骰、延迟与过渡排期在域层；单元结算走同一条 `ExecuteSkillUnits` |
| `runActionDispatch` | `ActionDispatch.Run`（域件 `action-dispatch.ts`） | 破隐在主体之后摘状态并触发反应，音效最后放；不破隐的动作短路到「不问隐身」 |
| `skillFeedback` | `Feedback` 回调 | 震屏与音效只给玩家阵营的施法者 |
| `attack(key)` 技能分支 | `PlayerCastSkill` | 已装配 + 有动作 + 起手资格（`canSelectSkill`：生命门槛严格大于、需要召唤、副手盾）+ 够蓝 + 不在冷却；失败原因给即时提示 |
| `skillSlotAvailable`／快捷栏 | `SkillSlotAvailable`／`RefreshShortcutPage` | HUD 技能格按「起手资格 + 够蓝」启用；`ActionControls` 加 `Skill` 回调 |
| `cooldowns` | `CombatCooldownStore` 接逻辑时钟 | 控制器在 play 时自动 `Start`，视角逐角色取 |
| `healScoreFor`／`healCandidates` | 同名 | 打出过伤害的角色评分放大 13/10（`dealtDamage` 集合挂在 `SettleHit`） |
| `attackContact` 的技能分流 | `Contact` 分支 | 带技能 id 的命中已由单元执行器结算，只做接战通知——不走普攻结算链（否则双倍伤害） |

召唤物现在会真的进世界：`SummonEvent` 落点找到就立实体（`SummonCreature` 带 `SummonStats` 覆盖）、
寿命逐帧递减到点消失（不走死亡结算）、治疗候选与扰乱候选都看得见它。

内容补解析：敌人的 `skills`／`commandAction`（`EnemyPlayableSkill`）；物品 `pickup` 按需解析成 `ManaPickupDefinition`。

验证：域测试 **256 条全绿**（+1：宝石掉落阈值/方向回退、派发破隐次序）；
`--attackcheck`、`--enemycheck`、`--reactioncheck`、`--autoplay --exitcheck` 全过，零 ERROR。

**这一块还欠的**：召唤物的受命动作执行（`FriendlySummonController` 482 行，AI 整块未迁——
受命记账后明确记警告）；召唤物攻击的「主人反应」入口（`summonOwnerReactions`）；
伙伴/佣兵槽（`partyBuffSlots` 只有主角一位）。

## 本轮：召唤物受命 AI（对照 `src/domain/friendly-summon-ai.ts` 482 行 + `summon-tactics.ts` + `stable-seed.ts`）

玩家侧召唤物有了自己的行为控制器，受命命令真正下发。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `stable-seed.ts` | `domain/Combat/StableSeed.cs` | 乘 31 累加 UTF-16 码元，无符号回绕；黄金值与原版逐字比对过 |
| `summon-tactics.ts` | `domain/Combat/SummonTactics.cs` | `SummonCombatAwareness`（接触/动作/观察三入口、1800 毫秒过期、战术形势与威胁表）+ `IsHostileAction`（普攻与指向敌人的提示算敌对） |
| `friendly-summon-ai.ts` | `domain/Combat/FriendlySummonAi.cs` | 五态控制器整文件：跟随/追击/回家/召回/受命、跨帧寻路（64 节点每帧、落点八向抽样、失败目标三张记忆表）、锁链 192、远距召回 5040 毫秒、快照与静止恢复 |
| `FriendlySummonPort`（字面量） | `WorldScene.FriendlySummonPort` | 继承场景 `EnemyPort`，只补战术四件：`tactics`（队伍只有主角一名）、冻结通行快照、`tryRecall`、`autonomousTarget` |
| `buildEnemy` 的控制器分流 | `AttachEnemyCombat` | 主人是你自己的召唤接 `FriendlySummonController`，其余照旧 `EnemyController`；beast 角色按 `enemy-beast-companion-1` 判（原版还有 `summonedBySkill`，召唤单元内容里没有这个字段，缺席） |
| `commandOwnedSummons` | 同名（重写） | 逐个下发 `command`（受命动作 + 等级），沿召唤物当前目标；没有可受命的召唤返回失败（资源不消耗）。原版按 `memberSkillGrowth==='companion'` 换 `companionAction` 的分支不成立——施法者只有主角 |
| `updateEnemies` 的两批步进 | `UpdateCombat` 逻辑帧 | 先普通敌人 → 记录一轮交战观察 → 再轮到召唤物 |
| `recordSummonContact` 三处 | `SettleBasicAttackContact`／`SettleHit`／`SkillUnit` | 场景阵营（player/enemy）在边界上映射成战斗世界阵营（party/hostile）；顺带补上了原版 `attackContact`/`settleHit` 里 `controller?.onContact` 的通知（此前 Godot 只在技能接触里做） |
| `threatActor` 的 friendly 判定 | `FindThreatActor` | 玩家侧召唤物归主人一侧：role=summon、tracksThreat 关；战斗视图（`EnemyCombatant`）同步改为玩家阵营，否则召唤物的控制器会把同类当目标 |
| `tryRecallSummon` | 同名 | 安静 3000 毫秒 + 无敌人追击队伍 + 主人与召唤物都不在敌人警戒圈内，才按 24/32/40/48 半径八向找落点（避开出口脚点与 16 像素内物件），过 `canTraverse` 后直接挪过去 |
| `destroyEnemy` 的 targetRemoved 广播 | `KillEnemy` | 全场控制器（含主角与召唤物）把死者从目标与记忆里摘掉 |

战术观察的「现在」用逻辑帧 × 60 毫秒（原版 combatTick × LOGIC_FRAME_MS），每次进图重建（原版 `restore` 里 `new SummonCombatAwareness`）。

验证：域测试 **265 条全绿**（+9：种子黄金值、战术观察过期、敌对动作判定、跟随/追击/回家/被控/受命/存档快照）；
`--autoplay --exitcheck`、`--enemycheck`、`--attackcheck`、`--reactioncheck`、`--continue auto --exitcheck` 全过。

**这一块还欠的**：召唤物状态随存档往返（世界快照系统缺席，召唤物换图即散）；`friendlySummonStationaryState`
与 `captureState`/`restoreState` 已就绪待接；`summonedBySkill` 字段缺席；`displayOnlyReason` 未解析（
`autonomousTarget` 按 aggression != none 判定）。

## 本轮：伙伴槽与加载页（对照 `world-combat.partyBuffSlots` 与 formal-ui 的 loadingState）

**伙伴槽**：`ICombatPort.PartySlots()`（固定三队伍槽的接收者，原版 `partyBuffSlots`）此前是缺省
null——「party／party-ally」的捕获目标因此永远落空。现在主角控制器与敌人端口都实现了它：
当前队伍只有主角一槽（`active = 生命 > 0 或命中结算正在等死`，`hasDisplay = true`），
召唤物不进这份名单（原版同，只进治疗候选）。TS 第 1310 行那份属于未迁的队伍 AI 端口，
等伙伴进战斗那轮一起接。固定三槽的上阵名单（`activePartySlots`）此前已就位。

**加载页**：新增 `Ui/LoadingOverlay.cs`——原版 formal-ui 里 `ui.loadingState` 的模态层：
全屏黑幕、说明文字 (480,476) 居中、560×5 进度条 (200,531)（轨道 `0xeee2cc` 30%、填充 `0xe2c88d`）。
三个玩家侧入口改走「先显示、下一帧再建图」：

| 参照原型 | 这里 |
|---|---|
| `changeMap` 的 `ui.loading('正在前往新的地方…')` | 走出口触发，`LoadMapWithLoading` 排进下一帧 |
| `gmTravel` 同上 | `TravelWorld`（剧情 travel 命令与 GM 传送共用） |
| 存读档的 `ui.loading('正在读取存档…')` | 游戏内系统页读档走加载页；开局读档（`--continue`／标题页）保持 `_Ready` 同步进图，回归链路依赖它立刻就绪 |

换图期间 `_loadingWorld` 挡住出口重入与再切图（原版 `loadingWorld` 同义）。
调试旗标 `--loadingshot` 把加载页摆出来配 `--shot` 截图核对。

**差异**：原版的进度来自异步素材加载的真实百分比（0.5 起步、逐段推进）；Godot 建图是同步的，
进度条只有起步一档，加载页停留的时间就是建图那一帧的实际时长。「重新加载／返回主菜单」按钮
没搬——失败重试的入口（`loadingState.retry`）在这条链路上还没有对应物。

验证：域测试 265 条全绿；`--autoplay --exitcheck`、`--continue auto --exitcheck`、`--storycheck`、
`--attackcheck`、`--enemycheck` 全过；窗口截图核对加载页版面（`--loadingshot --shot`）。

## 本轮：队伍 AI 域层（对照 `src/domain/party-ai.ts` 371 行整文件）

伙伴进战斗的第一步：行为域层先落位，世界接线（伙伴实体、跟随位移、操控切换）留给下几轮。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `CounterattackMode`／`counterattackReady` | 同名 | 0 未启用、1 延迟（挨满 3 下）、2 启用 |
| `partySkillThreshold` | `PartyAi.SkillThreshold` | 五种自动技能的阈值表（chance／combat-chance／heal／ally-combat／emergency-heal × 频率 × 是否跟随） |
| `PartyPort` | `IPartyPort : ICombatPort` | 队长、集火目标、队伍战斗中、反击档、受击计数、地图边界（收窄成非空 Rect）、寻路预算、收拢回调、技能表与分类、生命视图 |
| `PartyController` | 同名 | 跟随队长（4 格间隔、3 格重算、180ms 节流、跨帧寻路 384 预算）、反击记仇、目标优先级（集火 > 记仇 > 主角目标 > 上轮目标）、战斗中按阈值自动施法、追击与跟随两条无进展收拢兜底（1.5s 判卡、2.4s 恢复期）、快照往返 |

**差异**：TS 的 `port.regroup` 是可选成员，没有它的宿主会整个跳过收拢兜底（含取消动作与冷却）；
C# 的 `Regroup()` 是带缺省实现的接口成员（no-op），收拢兜底恒启用——真实宿主两版都提供 regroup，
行为一致，只有「故意不实现 regroup」的宿主会有区别。

验证：域测试 **270 条全绿**（+5：反击档位、阈值表、跟随与收拢、反击记仇、自动施法起手）；
`--autoplay --exitcheck`、`--enemycheck` 回归通过。世界侧尚无调用方。

## 本轮：伙伴实体上场与跟随（对照 `world-combat.syncAllies`／`createPartyController` 的移动一半）

伙伴进战斗的第一步（世界侧）：伙伴以世界实体上场并跟随主角。战斗结算与自动施法是下一步。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `MapAlly` 的视觉与移动 | `scripts/Scenes/PartyAllyNode.cs` | 人物节点 + 跟随移动意图（路径点由队伍 AI 给、物理步消费），速度与主角相同（PLAYER_MOVE_SPEED） |
| `syncAllies` | `WorldScene.SyncAllies` | 按上阵签名同步：新上阵立实体（落点走 `PartyPlacement.ChoosePartyLanding`，见「本轮：伙伴落点与通行世界」）、下场的撤掉；换图随图层重建；`_Process` 每帧对签名（剧情招募即时生效） |
| 伙伴外观 | 同上 | 伙伴本体 + 本职业战斗动作合并（与主角同一套规则）；**装备换装外观（wardrobe）未迁**，先用本体素材 |
| `createPartyController` 的移动一半 | `PartyWorldPort` | 队长/跟随路径/收拢/边界/可站判定；**技能表恒空（自动施法下一轮）、没有指挥目标** |
| `catchUpFollower` | 同名 | 收拢 = 整控制器取消 + 挪到主角身边最近合法落点 |
| 逻辑帧步进 | `UpdateCombat` | 伙伴 AI 在普通敌人之前步进（原版 advanceCombatFrames 的次序）；位移在物理步 |

**已知差异（这一步刻意的中间态）**：
- 伙伴**不在战斗候选里**——敌人还不会把他们当目标，伤害链（`settleHit` 的成员分支）下一轮接；
  所以反击记仇暂时没有触发点。
- 操控切换（`switchControl`）、指挥目标（focusTargetId）、头顶状态条（OverheadStatus）、
  伙伴战斗状态随存档往返（原版在 world 快照里）都未迁。
- 队伍 AI 域层（上一轮的 `PartyController`）从这里开始有调用方。

验证：域测试 270 条全绿；`--allycheck`（新增：剧情伙伴入队 → 上场 → 挪远 104px → 150 帧内跟到 25px，
配 `--hold --shot` 可截图核对）；`--autoplay --exitcheck`、`--enemycheck`、`--storycheck`、
`--attackcheck`、`--continue auto --exitcheck` 全过；窗口截图确认伙伴贴身站位与渲染层次正常。

## 本轮：伙伴战斗结算接线（对照 `combatant()`/`combatants()`/`threatActor`/`settleHit` 成员分支/`partySkillsFor`/`syncAiSkills`）

上一轮刻意留的中间态这一轮补完：伙伴正式进战斗。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `combatant(id)` 的成员分支 | `WorldScene.FindCombatant` | 伙伴战斗视图（team party）；**零生命的成员不返回**（敌人不能选倒下的伙伴当目标，原版同） |
| `combatants()` | `AllCombatants` | 上阵成员（主角在前）+ 全场敌人 |
| `threatActor` 的 member 分支 | `FindThreatActor` | role=Member、tracksThreat 关；主人判定按成员表（伙伴带出的召唤物也算友方） |
| `isActorAlive` | `IsCombatantAlive` | 成员看角色卡生命；`EnemyPort.IsAlive` 一并补上（原版有，此前缺省恒真） |
| `settleHit` 的成员分支 | `SettleHit` | 伙伴挨打直接改成员卡生命；`attackContact`/`settleHit` 的伙伴 `onContact` 通知（反击记仇入口） |
| `memberDefeated`/`reviveMember`/`markAlreadyFallen` | `MemberDefeated`/`ReviveMember`/`MarkAllyFallen` | 逻辑帧生死账：零生命收动作隐身、操控切到活人（`switchControl` 的最小实现）；生命恢复起身 |
| `partySkillsFor`+`syncAiSkills` | `PartySkillsFor` | 职业技能表 × 成员配置等级 × 伙伴成长块动作；频率按当前蓝量与 `aiFrequency` 每帧刷新；蓝耗走 `CalculateManaCost` 修正链 |
| `PartyPort` 完整化 | `PartyWorldPort` | Play/Frame 走通用动作播放器；Contact 分流普攻/技能；`Unit`/`PrepareUnit` 接技能单元执行器；`CanSpendMana`/`SpendMana` 真扣成员蓝；`Vitals`/`Attacking`/`IsAlive`/`HealScore`/`HealCandidates`/`PartySlots` 全部接真数据 |
| `actorAttributes` | `ActorAttributesOf` | 补成员分支（此前伙伴 id 返回 null → 伙伴打不出任何伤害，自检抓到） |
| `partyBuffSlots`/`healCandidates` | `PartyBuffSlots`/`HealCandidatesFor` | 上阵成员逐槽给（原版三队伍槽）；治疗候选含成员槽，同阵营召唤物判定按成员表 |

验证：`--allycheck` 扩到战斗段（伙伴放到活怪旁：敌人打伙伴 562→398 走成员卡生命；
伙伴反击让全场怪掉血、`dealtDamage` 记到伙伴 id——两条链都通）；
域测试 270 全绿；autoplay/enemy/story/attack/continue 回归全过。

**已知差异**：
- 操控切换只做了「成员倒下切活人」的最小实现；玩家主动 `switchControl`、被控成员的 heroAi（主角托管 AI）未迁。
- 头顶状态条（OverheadStatus）与伙伴战斗状态随存档往返（原版在 world 快照里）未迁。
- 伙伴普攻按职业绑定解析（原版 `equipmentAttack` 还有一层装备差异）。
- 成员死亡的完整管线（倒下动画、经验分摊）未迁，当前是静默隐身 + 切操控。

## 本轮：世界快照与存档（对照 `world-combat.captureState`/`restoreState`）

存档的 `World` 字段从「最小落点占位」升级为完整世界战斗快照；读档按原版顺序铺回。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `captureState()` | `CaptureWorldState` | location + `conditions.captureState()` + `threat.captureState()` + 成员位置/朝向/倒下 + 伙伴 AI 记忆（反击记仇、寻路余路）+ 场上敌人（朝向、召唤剩余寿命、普通怪/召唤物各自的 AI 状态）；成员生命/装备在会话持久态里不重复 |
| `restoreState()` | `ApplyWorldRestore` | 建图完成后铺回：条件与仇恨整份替换 → 伙伴归位（合法落点吸附）+ AI 恢复 + 倒下收起 → 场上敌人按场上键对齐恢复朝向与 AI；旧格式存档（只有 location）按无快照处理 |
| `canCheckpoint` 的空闲门 | 不做 | 自动存档已有去抖与到点落盘，快照随时可取；差异记录在案 |
| `prepareCombatRestore` 逐项校验 | 跳过 | 恢复时按场上实际实体对齐，多出的条目忽略 |

顺带修一个建图清理缺口：`LoadMap` 清 `_allies` 时先取消各伙伴的动作与运行时登记——
旧节点随图层释放后，挂着的播放回调下一帧会摸到已释放节点（自检抓到的 ObjectDisposedException）。

验证：新增 `--savecheck`（内存内往返，不碰真实存档槽）：招募伙伴 → 制造可核对状态
（反击记仇、嘲讽条件、怪朝向）→ 捕获 → 扰动 → 走读档同一条管线恢复 → 逐项比对全过；
域测试 270 全绿；autoplay/enemy/story/attack/continue/allycheck 回归全过。

**已知差异**：召唤物分组（`summonGroups`）与 `damageCount` 全队共享计数未进快照；
主角托管 AI 未迁，主角的 AI 状态恒为空；快照不校验版本（格式跟随会话升级器）。

## 本轮：演出状态不再可能卡死（修「站在出口上不传送」）

**症状**：演出卡在中间之后，人还在营地里，走到出口格上没有任何反应——出口全灭。

**根因链**（上一轮补了「演出期间冻结出口」之后才显形）：

1. `RunStoryLoop` 里任何一个演出项抛异常，`async void` 会把它吞掉并从循环里逃出去，
   `_storyPlaying` 永远停在 `true`；
2. 于是 `CheckExits` 的守卫一直在挡住出口，`UpdateTriggers`／`UpdateInteraction` 同样失效；
3. 之所以「还能走」，是因为 `StepPlayerMotion` 只挡了方向键（轴输入），
   **点地寻路的 `_route`／战斗追近／托管跟随都还在跑**——鼠标点地能走，看起来像"能动但出不去"。

**修复**：

| 位置 | 改动 |
|---|---|
| `RunStoryLoop` | 单个演出项用 try/catch 包住，失败只丢这一步并打警告，绝不逃出循环 |
| `RunStoryLoop` 收尾 | `CommitStage` 也包一层，失败时兜底 `_stage.Release()`（状态照样复位） |
| `PlayStory` | 演出中拒绝再起一段（两段并行会共用同一个导演，先结束的那条会提前提交、释放后一条的舞台） |
| `StepPlayerMotion` | 演出中清掉 `_route`／`_combatApproach`／`_heroFollow`，点地寻路同样冻结 |

**诊断**：新增 `--exitdiagnose`（配合 `--continue` 读玩家存档跑）：把玩家挪到最近出口前，
每 40 帧打印位置、距出口距离、演出中／出口锁／载图中／出口是否开启／是否压格／当前地图，
一眼看出是哪道闸门关着。

**验证**：`--storyflowcheck`（真实按键 `--autopress` 模式）演出 11.4 秒播完、世界切到
shadow-forest-west (216,168)；用玩家存档跑 `--exitdiagnose` 也在第一帧完成切图。
回归：storyblockcheck／autoplay／storycheck／enemy／attack／ally／save／switch／continue 全过，270 域测试全绿。

## 本轮：内容形状校验·战斗与换装（对照 `content-validation.ts` 的 `battle`／`wardrobe` 两张表）

**为什么是它们**：战斗与换装写错字段的表现都在「数值怪怪的」这一层——普攻缺 `cycleFrames`
就永不挥刀、增益的 `tickMs` 与 `simulationFrames` 对不上就早一拍结束、换装部件纹理写错一笔
满屏缺零件、范围普攻帧数与人物片段不匹配就动作僵一半。全都反查不到具体字段。

**修复**：

- `domain/Content/BattleActionShape.cs`（动作层）：技能事件表十一种、结算单元二十二个变体、
  增益效果（含帧计时一致性：斜坡／按主人比例的寿命／独立状态帧龄都要有 `simulationFrames`，
  且 `durationMs`/`tickMs` 与逻辑帧数对得上）、六种增益反应与二十种技能反应、状态规则。
  增益与反应互相引用，靠延迟绑定的委托断开环。
- `domain/Content/BattleShape.cs`（目录层）：职业、技能（成长字段＋随行技能）、普攻
  （固定动画必须包含出手与挥击帧、范围普攻只能一次直接出手）、敌人（免疫规则、行为、
  四向动画绑定）、特效目录、命中反馈；外加 `parseBattle` 的结构断言：技能展示模板含
  `{v}` 且每级数值行数覆盖、怪物等级上限 107、标识唯一、反馈素材逐档存在
  （数字档普通十档、未命中只有 `10`）、震屏固定六步、五种战斗结果特效必有 `default`。
- `domain/Content/WardrobeShape.cs`：复用普攻与动作的形状；`parseWardrobe` 的断言照搬——
  部件纹理存在、服装样式与动作引用逐条对得上、每个武器组合都要有普攻规则、
  双持出手顺序（主手→副手、第二击更晚）、范围普攻四向人物动作帧数等于 `cycleFrames`、
  同一组合只能声明范围普攻或无动画等待、部件缩放非零且透明度 0..1。
- 接线：`ValidateAll` 在八份目录之后跑这两份（战斗 4.6MB、换装 4.8MB，第二次解析约 0.6 秒）。

**验证**：

```bash
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj   # 306 通过 / 0 失败
Godot --headless --path godot -- --validatecontent                 # 通过，2609 ms
```

领域测试新增 10 条反证（改真实内容再跑）：普攻缺 `cycleFrames`、技能分类非法、动作字段敲错、
增益帧计时对不上、怪物等级越界、反馈素材缺失、部件纹理写错、普攻规则缺失、
双持出手顺序颠倒、部件透明度越界。回归 `--autoplay --exitcheck` 切图正常。

**剩余**：`shape()` 只剩 `campaign`（剧情目录）一份，以及不在重写范围的调试现场目录。

## 本轮：数值小项集中清理（`inventory`／`bag`／`items`／`loot-pity`／`crafting`／`party`／人物页被动）

七处「一行式语义差异」一次清掉，每条都有领域测试锁住：

- **数字感知排序**（`InventoryViews`）：原版 `Intl.Collator('zh-CN', {numeric:true})` 让
  「封印石2」排在「封印石10」前面。.NET 的 `CompareOptions` 没有数值排序开关，
  手工把名字拆成文字段／数字段交替比较：文字段走 zh-CN 大小写不敏感的 CompareInfo，
  数字段按数值比。
- **稳定整理**（`Bag.Organize`）：原版 `Array.prototype.sort` 是稳定排序，同 rank 的物品
  保持原格位次序；`List.Sort` 不保证，带上原下标做最后一层平局判定。
- **空职业表不可穿**（`ItemEquipment.Allows`）：原版 `classes.includes(classId)` 没有
  「空表全员」的例外。正式内容不存在这种装备，属脏内容兜底；测试夹具 `Def` 因此
  要显式写职业。
- **保底档读档校验**（`LootPity.RestoreState`）：版本必须是 1、三张表都在、计数非负。
  版本捕获时写 1；缺字段（旧 Godot 存档反序列化成 0）按 1 接受，不把现有档全拒掉——
  原版从第一版就写 version，无此兼容问题。
- **合成事务**（`Crafting.Commit`）：掷骰与两次复核之后的三步写（换装备、扣料、扣钱）
  包进 `Session.Transaction`，中途失败整体回滚。原版 transaction 只延迟通知、不回滚，
  这里沿用 Godot 会话事务已确立的更强语义。
- **伙伴升级停升**（`PartyRoster.CompanionMember.AddExperience`）：经验表缺项时原版
  是 `?? Infinity`（升不动），Godot 之前 `?? 0` 会一口气连升到满级。
- **人物页常驻被动**（`StatusPanel`＋`WorldScene.PartyPassives`）：战斗数值栏经
  `WithPassives` 叠上职业被动与佣兵团技能——只改显示用的派生字段，战斗仍从基础值
  重新叠加，不会算两次（原版 `effectiveCharacterPanel` 的口径）。

另核实 `combat-operation.multiply` 为等价：schema 限定因子是整数，整数×整数不产生
小数，C# 侧的截断不生效。

**验证**：域测试 309 通过 / 0 失败（新增 6 条断言）；`--savecheck`、`--continue auto
--exitcheck`、`--defeatcheck`、`--autoplay --exitcheck` 全部通过。

## 本轮：两个实机 bug（复活后不能普攻、受击时身边缺一块）

**① 读档／回检查点复活后不能普攻。** 战斗运行时在建图时整份重建（`Dispose` 后置空），
控制器表被清空，但主角的控制器与托管 AI 还挂在旧那份上，而 `EnsurePlayerCombat`
见字段非空就早退——新运行时里根本没有 player，按攻击键只会拿到 `no-target`。
重建时把 `_playerCombat`／`_playerAttack`／`_heroAi` 一起作废，由建图末尾重新装配登记，
顺带按回退后的装备重算普攻规则。`--defeatcheck` 补两条探针（复活圣文后、返回检查点后
各起一次普攻），并且先摆一只靶子——没有靶子时「找不到目标」与「控制器没登记」都是
`no-target`，分不出来；探针用完撤掉临时靶子，否则下一次建图释放地图层会让旧引用撞
`ObjectDisposedException`。

**② 被怪打的时候，主角和身边的阻挡物「缺一块」。** 挥击弧光／命中冲击这类特效的
`screen` 层挂着读屏着色器，而读屏要的屏幕拷贝在「出现几帧就销毁」的精灵上不稳，
拿到残缺的一份就把精灵整块矩形盖到画面上。`BlendMaterials.For` 增加 `transient`
参数：一次性特效的 `screen` 退回加法近似，常驻图层（人物、火把光晕、景物）继续读屏；
`EffectSprite` 一律按 `transient` 取材质；`ScreenBlend` 对全透明片元 `discard`。
`--layercheck` 断言 sword-swing 的 `screen` 层是加法近似。

**验证**：`--defeatcheck`（两条探针均 started、回检查点后透明度 1.00）、`--layercheck`、
`--autoplay --exitcheck`、`--continue auto --exitcheck`、`--map shadow-forest-east --savecheck`
全部通过；领域测试 324 通过 / 0 失败。

## 本轮：剧情现场一致性层（对照 `actor-census.ts`／`actor-ref.ts`／`scene-plan.ts`／`scene-delta.ts`）

**问题**：同一份舞台状态里出现两个「同一个人」时——世界状态 bug 或坏档——原来会静默
画出两份：宝箱开完又躺着一个、剧情替身和本体同时在场。没有任何报错，只在肉眼对不上时
才怀疑。原版在快照解析与舞台解析两个边界都有实例查重，Godot 缺这道闸。

**修复**：

- `Story/ActorCensus.cs`：实例键 `world:`→`member:`→`enemy:`→`story:` 按来源优先级取
  （`characterId` 只是外观编号——一张图可以有多盏同样的火把）；可见查重只数
  `visible && !removed && !stageHidden` 的演员。接线两个边界：`SceneSnapshotRules.Validate`
  末尾与 `RestoreSceneActors` 开头，报错带边界前缀。
- `Story/ActorRef.cs`：四种带作用域引用（world 带地图、combat 带遭遇、story 带运行）
  与来源适配（队员＞敌人＞摆放＞替身）。
- `Story/ScenePlan.cs`：只读演出计划（别名归组、可见分组、绑定断言）与
  appear/update/remove 差量——只比身份、站位、朝向与显隐，片段与透明度由表现层平滑；
  基线保插入序（原版 Map 的次序语义）。这两个纯函数暂无运行时消费
  （Godot 舞台仍按名字索引、直接铺快照），是后续「同一事件多实例＋节点级检查点」
  提交层的地基。
- 顺带核实两处已有等价物并更新状态：`actor-authority.ts` 的 `PlacementAuthority`
  早已逐条一致；`playback-checkpoint.ts` 的「存档前剥外观」在 Godot 是天然成立的
  （场景快照从不写 appearance）。

**验证**：域测试 311 通过 / 0 失败（新增 2 条共 25 项断言）；`--savecheck`、
`--continue auto --exitcheck`、`--defeatcheck`、`--autoplay --exitcheck` 全部通过。

## 本轮：内容形状校验整体收官（对照 `content-validation.ts` 的 `campaign` 表）

**为什么值得做**：剧情内容是三棵递归树（条件、命令、演出）加一张节点图，写错的表现是
「走到那一步没反应」「条件永远不成立」「剧本演到一半没有下一节点」——运行时多半静默
跳过，反查不到字段。原版在构建期全部拒掉。

**修复**（`domain/Content/CampaignShape.cs`）：

- 三棵递归树逐表搬：条件（复用 `WorldShape.Condition`）；世界命令 17 种、游戏命令 20 种、
  任务命令 5 种；演出 22 种动作——`parallel` 递归查重（并行动作不能重复控制同一个人或
  镜头）并拒绝内嵌切图（切图必须串行）。
- 摆放与刷怪点复用 `WorldShape` 的字段表：剧情摆放是地图摆放的身体前面拼 `map`／`facing`，
  任务敌人是刷怪点前面拼归属任务与奖励——地图与剧情共用一份定义，不重复维护。
- `parseCampaign` 断言：任务分组不重不空、目标唯一、`itemCompletion` 穿戴例外只用于物品
  目标、条件引用有来源（任务／事件／选择／标记／世界键 `region:<事件id>`）、区域事件带
  地图与矩形、交互对象存在、交互剧情存在、任务前置强依赖闭包无循环。
- `validateStoryGraph`：节点唯一、入口存在、出口目标可达、选择表现与分支出口一一对应
  （分支不能空、waitEncounter 的结果不能空）、事件脚本存在，最后是终止性闭包——
  每个节点都要能到达结束／延期／战斗等待，封死的循环剧情推不进。

**验证**：

```bash
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj   # 307 通过 / 0 失败
Godot --headless --path godot -- --validatecontent                 # 通过，3046 ms
```

领域测试新增 8 条反证（改真实剧情包再跑）：任务缺字段、提示任务不存在、演出动作类型
写错、并行动作重复控制、命令任务不存在、节点重复、入口缺失、分支出口错位。
回归：`--autoplay --exitcheck`、`--defeatcheck` 通过。

**至此内容形状校验全部完成**：`--validatecontent` 现在等于原版 `validate-content.mjs` 的
形状＋关系两道闸（唯 debugStory 调试现场表不校验，调试工具链不在重写范围）。

## 本轮：内容形状校验（对照 `content-validation.ts` 的 `shape()`／`object()`：世界、地图、八份目录）

**问题**：内容文件是直接反序列化成模型的。字段名敲错（`widht`）、必填项缺失、类型写反，
全都变成默认值：地图宽高成 0、人物的 `clips` 拼错就剩空动作、水格表乱序只是走上去怪怪的。
这类错原版在构建期就被 schema 拒掉，Godot 之前只有跨目录的**关系**校验，没有**形状**校验。

**修复**：

- 新增 `domain/Content/ContentShape.cs`：把原版的 schema 原语搬过来——`text`／`number`／
  `positive`／`integer`／`count`／`diceFace`／`offsetInteger`／`boolean`／`file`／`optional`／
  `nullable`／`oneOf`／`variant`／`array`／`record`／`object`／`unique`。
  两个关键语义：`object` **拒绝未定义字段**（这才是「敲错字段名」能被发现的原因），
  以及「缺键」与「显式 null」必须分开——`optional` 只跳过缺键、`nullable` 只跳过 null，
  而 `JsonObject[key]` 两种都返回 null，所以走 `TryGetPropertyValue` 判存在。
- 新增 `domain/Content/WorldShape.cs`：`world.json`（版本、地图索引、693 个人物的
  clips／layers、立绘、景物、`storyEffects` 特效片段）与 416 张地图（字段白名单、尺幅、
  水格索引严格递增、摆放／刷怪点／任务生成点标识唯一且落在图内、出口矩形与两侧朝向）的
  schema，外加 `parseWorld`／`parseMap` 里那几项数值检查（格数=列×行、宽高=列×格宽、
  掉落等级 0–255、宝箱等级 1–255）。
- 接线：`ContentLoader.ValidateAll` 先校验 `world.json`，再逐张读地图——同一份文本先过
  `WorldShape.ValidateMap` 再反序列化（`ReadMapForValidation`），不额外读一遍文件。
  形状校验只在 `--validatecontent` 里跑，**不进运行时加载路径**（原版也只在
  `npm run validate:content` 里跑）。
- 校验对象是**原始 JSON**：模型里已经没有「这个键存不存在」这个信息了。

- 第二批（`domain/Content/CatalogShape.cs`）：物品（998 件，装备槽／用途／药水两种回复模式／
  掉落动画四个方向）、商店（三类货架规则、随机池、装备品质与报价）、伙伴（定义、成长、
  招募生成、团技能）、职业表（九张界面图、六职业、预览与实战两套人物定义）。
  常量表（分类／装备槽／用途／定价方式）在 Godot 侧留一份并注明原版出处——枚举写错时
  报错里会列出允许值。
- 每份目录还补了 `parse*` 里的纯结构断言：初始装备六个职业、初始背包非空且快捷物品在包内、
  18 个商店与神灯商人、品质档位 15/5/5、伙伴 id 与定义键一致、六职业各不相同且默认职业存在、
  每人五项基础属性与头部锚点。

- 第三批（`domain/Content/UiShape.cs`）：数值表（装备生成范围、宝石词条、附魔规则、经验表）、
  菜单面板（十个装备槽、十五个技能位、十一项战斗属性标签）、状态条皮肤（面板矩形与留白、
  血条、等级色）、操作皮肤（十九个部件）、初始界面面板。这几份的错法是「格子空着」
  「血条画歪」，再加了布局断言：等级阈值严格降序、矩形与血条不出面板、队友槽位递增、
  初始生命／魔法／经验不超上限。
  素材长名单（菜单图、小地图图）没有逐项抄：它们与导出器一一对应，抄一份反而会脱节，
  缺键的表现是界面空白，验收时看得见；状态条与操作控件两份短清单是布局契约，照抄。

**验证**：

```bash
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj   # 305 通过 / 0 失败
Godot --headless --path godot -- --validatecontent                 # 通过，2016 ms
```

领域测试新增 27 条反证：世界与地图 12 条（缺必填字段、字段名敲错、类型写错、可选字段乱写、
格数与行列对不上、宽高不等于列×格宽、水格逆序、掉落等级越界、摆放 id 重复、刷怪点在图外、
出口缺落点），目录 15 条（物品缺 `stackable`／分类非法／字段名敲错、商店数量不足、
价格倍率写成 0、伙伴 id 不一致、职业缺头部锚点、经验表少一级／非满级缺经验、状态素材缺项、
等级色没降序、血条越界、装备槽少一个、技能位越界、操作素材缺项、初始血量超上限）；
另有两块真实内容抽查。`--validatecontent` 从 1458 ms 涨到 2016 ms。

**还没做**：战斗、剧情、换装三份（`battle`、`campaign`、`wardrobe`）。换装表要引用战斗的
动作 schema（`basicAttack`／`skillAction`），所以它跟战斗那一批一起做。

## 本轮：存档世界载荷（对照 `scene-snapshot.ts`、`world.scene`／`world.generatedEntities`／`world.audio`）

**症状**：读档后世界跟存档那一刻不是同一份。进图掷骰重来一次——宝箱可能换一批、优质宝箱
降级成普通或干脆没出现、泉水换一档；剧情摆过的 NPC 回到内容里的原位，显隐也丢；剧情音乐没了。

**根因**：世界载荷只存了落点、条件／仇恨与敌人。原版 `captureStoryWorld` 一次带走四样：
`location`、`world`（战斗快照）、`generatedEntities`（本次进图的整份掷骰结果）、`scene`
（场景快照）与 `audio`（剧情音轨）。Godot 版把后三样丢了，进图就按内容重新生成。

**修复**：

- 新增 `domain/SceneSnapshot.cs`：`SceneSnapshotSaved`／`SceneActorSaved`／`StoryAudioSaved`，
  以及 `SceneSnapshotRules.Validate`——逐条照 `validateSceneSnapshot`（id 唯一、x/y 有限、
  facing 四向、alpha 与 animationProgress 0..1、clip 必须以朝向结尾、authority 白名单、
  字符串字段非空），错误消息沿用原版「剧情场景快照格式无效：actors[i].字段」。
  原版写进存档的 `appearance` 这里不写（读档按角色 id 加会话里的外观覆盖重建），
  `visit` 也不写（名册在 `world.enemies`、掷骰在 `generatedEntities`）。
- `WorldSnapshotState` 补 `generatedEntities`／`scene`／`audio` 三项，`HasWorld` 一并认它们
  ——检查点也因此带上了场景（原版 checkpoint 存的就是同一份 `StoryWorldViewSnapshot`）。
- 捕获：`CaptureWorldState` 取 `_baseEntities`（本次进图掷出的整份摆放）与 `_mapActors`
  （含没通过可见性判定、不进交互表的角色），音轨取 `CaptureStoryAudio()`。
- 恢复：`SpawnMapActors` 看到待恢复快照就整份接收摆放，一个骰子都不再掷（原版
  `scene.restart({generatedEntities})`）；建完由 `RestoreSceneActors` 按场景铺位置／朝向／
  显隐／透明度，该露出来的 NPC 补进交互表；音轨在 `ApplyWorldRestore` 末尾恢复，
  名字失效只警告不中断（与剧情基线恢复同口径）。
- 读档校验补齐三层：摆放查重查存在（角色必须在 `world.actors` 里）、场景结构与主角落点
  一致、音轨名非空；坏档在换场景之前就被拒。
- 存档格式 **40 → 41**：旧档只推版本号，缺三项时按当前内容重新投影（和此前表现一致）。

**验证**：

```bash
dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj              # 301 通过 / 0 失败
Godot --headless --path godot -- --map shadow-forest-east --savecheck        # 通过
Godot --headless --path godot -- --defeatcheck                               # 回检查点通过
Godot --headless --path godot -- --continue auto --exitcheck                 # 旧档升级读档后切图通过
```

`--savecheck` 现在会：把存档里的摆放坐标故意 +7px、把一个可见 NPC 挪开并换朝向，再走
读档同一条管线，比对「摆放 id 与坐标逐条一致」「NPC 位置漂移 ≤1px、朝向复原」「音轨回到存档值」。
实测日志会打印场景人数与摆放条数（shadow-forest-east：场景 8～9 人、摆放 7～8 条，
条数随出现判定浮动）。

**已知差异**：`appearance` 不随场景写；落位不做 `placeAll` 式挤开（重叠按存档那一刻的
实际站位原样落）；`visit` 不写。

## 本轮：任务弹窗／选项框居中（修「确定」跑到屏幕左上角、卡住不能推进）

**症状**：接任务/交任务的弹窗只在屏幕左上角露出一小块（一个细边框小框，里面半个「确定」），
剧情停在那里等确认，演出收不了尾，玩家卡在营地里出不去。

**根因**：`QuestPopup._Ready` 用 `SetAnchorsPreset(LayoutPreset.Center)`——**只设锚点、不落偏移**，
控件 rect 还是 `(0,0)+(0,0)`；而 `Recenter()` 又按 `_panel.Position = -size/2` 摆面板，
于是整块面板被摆到 `(-254,-87.5)`，只剩右下角（「确定」按钮那一片）留在画面内。
`ChoiceBox`（剧情选项框）是同一份代码结构，问题完全一样——主线里的选项面板同样在屏幕外，
选项根本点不到。

**修复**：两处都改成 `SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect)`（顺带把整片视口都挡掉，
弹窗期间不会误点到下面的按键），`Recenter()` 改成按视口尺寸居中：
`_panel.Position = (GetViewportRect().Size - size) / 2f`。

**验证**：新增 `--popupcheck`（打印视口 / 控件 rect / 面板 global）：修前 `rect=(0,0)(0,0)`、
`panel=(-254,-87.5)`，修后 `rect=(0,0)(960,640)`、`panel=(226,232.5)`；截图核对弹窗居中完整。
新增 `--storyflowcheck` 端到端：从营地踩进剧情区 → 演出自动跑完 → 断言正式世界变成
`shadow-forest-west (216,168)`（修前这条会卡在弹窗上，玩家进不去下一张图）。
回归：`--storyblockcheck`／`--autoplay`／`--storycheck`／`--enemycheck`／`--attackcheck`／
`--allycheck`／`--savecheck`／`--switchcheck`／`--continue auto` 全过，域测试 270 全绿。

## 本轮：演出期间冻结出口／触发器／交互（修「卓拉德消失」）

**症状**（实际游玩复现）：从营地走进通往影子丛林的那个路口，event-1 起演后舞台上的人全部不见了
（卓拉德、黑暗教团士兵、贝勒塞士兵都不在场），对白照常往下播，调试 HUD 的地图名已经变成
「影子丛林1」、坐标是 `(40,168)`。

**根因**：营地东侧那段 16×64 的剧情区**压在出口瓦片上**。`_PhysicsProcess` 里触发器的顺序
刻意排在出口判定之前（注释里写着这件事），于是同一帧里：

1. `UpdateTriggers()` 起 event-1 → 舞台打开（shadow-forest-west）、`appear` 让卓拉德登场；
2. 紧接着 `CheckExits()` **没有「演出中」守卫** → 脚底还压在出口格上 → `LoadMapWithLoading`
   切到影子丛林；
3. `LoadMap` 开头有 `if (_stage.Active) _stage.Release();`（给遭遇战换图留的兜底）——
   舞台连同全部演员当场释放，而对白循环还在往下演。

于是「人已经在森林里、对白在播、一个演员都没有」，和 HUD 显示正式世界坐标完全对得上。

**修复**（原版演出期间整个世界冻结，这三样本来就该停）：

| 位置 | 改动 |
|---|---|
| `CheckExits` | 演出中直接 return（`_storyPlaying`） |
| `UpdateTriggers` | 演出中／停在遭遇战时不撒新剧本（两段演出并行会各自从同一个导演取步，先结束的那条会提前收尾提交） |
| `UpdateInteraction` | 演出中不选交互目标（免得对话框与演出对白抢焦点） |

**顺带修的 HUD 读数**：调试 HUD 的生命段原来读 `PartyMemberView.Player`，个别状态下是空值，
显示成「凯恩 生命 0/0」（真实是 1672）。改读战斗结算同一份账本 `VitalsOf(ControlledId)`。

**验证**：新增 `--storyblockcheck`——把玩家挪进营地那段剧情区，断言「剧情起演后舞台仍在、
舞台地图是 shadow-forest-west、正式世界仍是 shadow-camp、演员表里有 darius」。
A/B 过：去掉 `CheckExits` 的守卫即复现（舞台被释放、正式世界切到 shadow-forest-west、
演员 0 个、卓拉德缺席），装回守卫通过；窗口截图核对舞台站位正常。
回归：`--autoplay`／`--enemycheck`／`--attackcheck`／`--storycheck`／`--allycheck`／
`--savecheck`／`--switchcheck`／`--continue auto` 全过，域测试 270 全绿。

## 本轮：操控切换与状态 HUD（对照 `status-hud.ts`/`switchControl`/`syncControlled`/`heroAi`）

最后一块功能：世界内状态 HUD + 把操控切给伙伴 + 主角托管 AI。

| 参照原型 | 这里 | 说明 |
|---|---|---|
| `StatusHud`（268 行） | `scripts/Ui/StatusHud.cs` + `domain/Content/StatusHudSkin.cs` | 皮肤照 `status-hud.json` 逐字段解析；大面板（头像框/等级/三条槽）+ 队友面板；布局照原版 `layout()`：大面板右上角（右缘按 inset 对齐）、队友列在其下竖排（行距先压缩、面板后压缩，800×480 参考单位换算）；点队友面板切操控，倒下面板变暗且不可点 |
| `switchControl`/`syncControlled` | `WorldScene.SwitchControl` | 队伍换被控者 → 停旧被控者走位、取消全部成员 AI、防按住一帧 |
| `controlledId`/`controlledVisual` | `ControlledId`/`ControlledNode()` | 镜头、方向键、普攻/技能快捷位、调试 HUD 生命行都改读当前操控者（出口/触发/交互仍锚主角——原版就是主角位） |
| 手动普攻/技能路由 | `PlayerAttack`/`PlayerCastSkill` | `CombatRuntime.Request(ControlledId)`；伙伴控制器登记进常驻运行时（换图/离队注销） |
| `heroAi` | `HeroPartyPort` + `_heroAi` | 主角托管 AI 与手动操控共用同一份 `CombatController`（原版同构）；跟随路径经 `_heroFollow` 走 `Move` 的碰撞与落账管线；反击档读 `HeroCounterattack`；技能表走 `PartySkillsFor('player')`（会话技能配置 + heroAiFrequency 频率） |
| 步进次序 | `UpdateCombat` | 被控伙伴不跑 AI（原版 `id===controlledId` continue）；操控不在主角时 `heroAi.Step()` |
| 目标窗 `targetContainer` | `StatusHud.SetTarget` + `domain/Ui/StatusTarget.cs` | 屏幕正中偏上的「怪物名 (Lv.N) + 一条血槽」：名字按「目标等级 − 主角等级」取色（`levelColors` 从大到小第一条命中，按关卡带出等级的一律白色），血槽三段贴图 `target-start/fill/end`；目标来源照原版 `targetStatus()`：操控者选中的 → 队友控制器盯着的 → 最近交战的（`SummonTactics.EngagedTargetIds`）；签名没变不重画，没有目标整块收起，只在能操作时显示 |
| 敌人头顶血条 | ——（已删） | 原版不给敌人画头顶血条，早期自加的红色小条已移掉，血量只看目标窗 |

验证：新增 `--switchcheck`（切给伙伴 → 主角被托管 AI 拉着跟到 25px → 普攻键落在被控伙伴
身上（怪掉血）→ 切回主角）；`--allycheck` 截图核对状态 HUD 版面（大面板右上角、
队友面板竖排、无重影）；270 域测试全绿；autoplay/enemy/story/attack/continue 回归全过。
目标窗后来补齐：`--map training-dungeon-two --targetcheck` 断言普攻后窗口显示
「怪物名 (Lv.N)」、血槽按当前血量比例收起（734→720 时 212→208，掉一半后 104），
非无头模式存 `.shots/target.png` 供核对。

**已知差异**：
- 状态图标（`buffIcons`）未迁；大面板「找回焦点」点击是空操作（焦点指挥未迁）。
- 伙伴没有快捷栏装配表（`IsEquipped` 只在主角配置上）：学过的技能即可施放。
- 快捷位冷却仍读主角控制器；`UseShortcutItem` 的使用对象恒为主角（原版按 controlledId）。
- 安全区（`readSafeArea`）与切换按钮限位（`swap` 键位）未接：队友列下限取设计稿高。
- `--switchcheck` 偶发失败：主角托管 AI 可能在检查期间抢先击杀样本怪（竞态，重跑即可）。

## 本轮：整队阵亡管线与检查点（对照 `world-combat.memberDefeated`／`playerDefeated`／`reviveMember`／`revive`／`reviveAtHealer`，`world-scene.handleCombatDefeat`／`showCombatDefeat`／`captureCheckpoint`，`party-revival.ts`，`session-checkpoint.ts`）

原版「倒下」不是一个布尔量，而是一条有次序的收尾链：记倒 → 收动作 → 清状态 → 从所有目标表里摘掉 →
撤掉他召唤的东西 → 播死亡淡出 → 淡出结束后才判全灭。这一段此前是本实现最大的一处捷径
（主角死了就 `RevivePlayer` 原地满血站起来），本轮按原文件逐段补齐。

**域层**

| 原版 | 重写 | 内容 |
| --- | --- | --- |
| `party-revival.ts` `healerRevivalQuote`／`reviveAtHealer` | `domain/Party/PartyRevival.cs` `Quote`／`ReviveAtHealer` | 上阵阵亡统一报价（`10 + 2 × Σ等级`，基础费只收一次）、全队阵亡拒收、钱不够拒收、收钱后逐个 `Recover()` 并把操控交回主角 |
| `session.ts` `transaction`／`atomicPartyChange` | `Session.Transaction(Action)`／`Transaction<T>` | 快照 → 执行 → 抛错整份回滚；`ReviveAtHealer` 靠它保证「扣钱 + 扶人」要么全成要么全不成 |
| `session-checkpoint.ts` `SessionCheckpoint` | `domain/SessionCheckpoint.cs` | `Available`／`Peek`／`Capture`／`Restore`／`Clear`，深拷贝走存档那套 JSON 口径（原版是 `structuredClone`） |

**场景层**

| 原版 | 重写 |
| --- | --- |
| `memberDefeated(id)` | `MemberDefeated(string id)`：主角与伙伴同一条管线；倒下点记进 `_wipeoutPosition`；`PartyController.TargetRemoved`／`EnemyController.TargetRemoved`；`summonedBy` 相同的召唤物递归撤掉 |
| 死亡淡出 + `runtime.schedule('party-defeat:<id>', 10 + 帧数)` | `StartDeathFade`（有 `die-<朝向>` 就先放完，再 10 个逻辑帧收到 alpha 0）+ `CombatRuntime.Schedule("party-defeat:<id>", …)`；收尾里问 `party.OnDefeat(id)`，全灭且 `deathTweens` 空了才叫 `PlayerDefeated`，否则 `SyncControlled()` |
| `playerDefeated` | `PlayerDefeated`：置 `_defeated`、冻反馈层、`SetPaused("control", true)`、收所有控制器、`StopEnemies`、`HandleCombatDefeat` |
| `handleCombatDefeat` **等 `director.encounterResult`** | `HandleCombatDefeat`：剧本还在跑（`_storyPlaying`／`_waitingEncounter`）就先挂 `_defeatPending`，等 `FinishStory` 里 `SettlePendingDefeat` 再决定弹面板还是继续打 |
| `showCombatDefeat` | `ShowCombatDefeat` → `Ui/DefeatPanel.cs`：两段式（复活圣文／返回检查点 → 确认页），面板不重开、忙时禁用、失败把原话显示在提示行 |
| `reviveMember` | `ReviveMember(id, origin)`：撤定时任务与补间、清 `_fallen`／`_dealtDamage`、重置控制器、就近落位、恢复可见与待机 |
| `revive`／`reviveForDebug`／`reviveAtHealer` | `RevivePartyMember`／`ReviveForDebug`／`RevivePartyAtHealer` |
| `captureCheckpoint`／`checkpointStoryWorld` | `CaptureCheckpoint`（进图还没有检查点就记一份）／`CheckpointStoryWorld`（剧本提交时刷新） |
| `deathVisualsPaused` | `SyncDeathVisualPause`：用 `SpeedScale = 0` 冻帧（`Pause()/Play()` 会把一次性片段从首帧重放） |

**其它连带修正**

- 逐帧生死账从「只算伙伴」改成「伙伴 + 主角」：主角倒下不再等帧循环外的兜底，和原版同一个循环。
- `settleHit` 的成员分支补上 `deferDefeat`（原版 `memberOf(...)` 覆盖主角与伙伴两路），
  一击致死要在这一击结算完就地倒下，不能等下一帧。
- `LoadMap` 现在把 `_fallen`／死亡补间／`party-defeat` 任务／`_defeated` 一起清掉——
  换图等于新建一份世界战斗（原版就是这样），否则上一张图的倒下记录会跟着新图。
- `ApplyWorldRestore` 里「存档说已倒下」改走 `MarkAlreadyFallen(id)`，主角也补上了这一档。
- `StepPlayerMotion`／`StepControlledMember` 挡住倒下的人（原版 `movement.setEnabled(visual,false)`）。

**新增自检 `--defeatcheck`**：塞一张复活圣文 → 打死主角 → 核对面板弹出与 `_fallen` → 用圣文复活
（核对回满、扣一张、面板收起）→ 再死一次 → 返回检查点（核对整份会话回退、圣文回到记录时的 0 张、
地图重建）。输出：

```
[defeatcheck] 倒下：阵亡标记 True，倒下名单 player，面板 已弹
[defeatcheck] 复活圣文：生命 1672，剩余 0 张（原 1）
[checkpoint] 回退到 training-dungeon-two (320,264)
[defeatcheck] 返回检查点：地图 training-dungeon-two，生命 1672，圣文 0 张
[defeatcheck] 通过
```

**验证**：域测试 **277 条全绿**（+3：治疗师报价与收钱、检查点快照隔离、会话事务回滚）；
`--defeatcheck`／`--attackcheck`（10 帧、接触 1 次、734→720）／`--enemycheck`（击杀经验 0→3561、
资源脉冲 +198）／`--reactioncheck`／`--autoplay --exitcheck`（切图成功）全过，零 ERROR。

**仍存的差异**：~~复活时的 `outcomes.recover` 粒子表现只有音效~~（**已补**，见「本轮：战斗表现层 CombatOutcomes」）；`prepareCombatRestore` 的逐项校验
仍按原样跳过（回检查点与读档一样，靠 `ResetCombatRuntimeForRestore` 丢掉在途动作）；
`setPerformanceActive`（演出连世界一起藏）还没有对应实现，战败面板期间世界只是停帧。

## 本轮：战斗表现层 CombatOutcomes（对照 `src/rendering/combat-outcomes.ts` 71 行 + `domain/combat-outcomes.ts` 的常量）

原版这一层管三件与「攻击取消」无关的表现：敌人倒下怎么消失、升级怎么亮、恢复怎么冒光。
三段此前都只有音效（或干脆是一条 0.45 秒的匀速淡出），本轮按原文件补齐。

| 原版 | 重写（`scripts/Rendering/CombatOutcomeView.cs`） |
| --- | --- |
| `vanish(key,visual,complete)` | `Vanish`：停住死亡帧 → 尸体位置播 `enemy-vanish` → `ENEMY_DEFEAT_HOLD_MS`(60ms) → `ENEMY_DEFEAT_FADE_MS`(600ms) 里按 `floor(v*10)/10` **阶梯**淡到 0 → 收尾回调 |
| `cancelDeath(key)` | `CancelDeath`（读档、复活、重建时撤掉补间） |
| `levelUp(visual)` | `LevelUp`：`level-up-aura` + `level-up-light` 挂在 `effectAnchor`，`level-up-burst` 压在所有人物之上 |
| `recover(visual)` | `Recover`：`energy-column` 挂在 `effectAnchor` 脚下 |
| `setPaused` / `setVisible` | 同名两个方法：补间暂停用 `Tween.Pause()/Play()`，特效用 `SpeedScale = 0` 冻帧（`Pause()+Play()` 会把一次性片段从首帧重放） |
| `COMBAT_OUTCOME_EFFECTS` | `EffectNames` 常量（这五个名字都在 `battle.json` 的 `attackEffects` 里，无需新素材） |

**接线**

- `KillEnemy` 按 `EnemyDefinition.DefeatPresentation` 分两路（新增字段，照原版读 `defeatPresentation`）：
  `vanish` 走 `CombatOutcomeView.Vanish`，缺省的（树丛／罐子／箱子三只）直接 `QueueFree`。
  原来那条 0.45 秒匀速淡出是过渡期的近似，已删。
- 升级：`GrantDefeatExperience` 先记下上阵成员等级，`AddExperience` 之后逐个比对、升了的各播一次
  `LevelUp` + `playerLevelUp()`（原版就是在击败分支里循环播的）。主角另行刷面板与回满。
- 恢复：复活（`ReviveMember`）、喝恢复药、拾取魔力宝石三处按 `result.Effects` 逐个播 `Recover`。
- 显隐：`HideWorld`／`RevealWorld` 顺带 `SetVisible`——这是原版 `setPerformanceActive` 里
  `outcomes.setVisible` 的那一半（另一半是战斗反馈，早就跟着走了）。

**验证**：`--defeatcheck` 多打印「恢复特效 N 个」并断言 > 0；`--enemycheck` 在击败一只之后
打印「消失特效 N 个，淡出中 N 只」并断言两者都 > 0。

## 本轮：伙伴落点与通行世界（对照 `src/domain/party-placement.ts` + `navigation-world.ts` 的落点查询）

伙伴换图／收拢时的落点此前是「以主角为锚点的环形扩散」近似（`NearestSummonSpot`），
不认识人物占位、也不查地形连通性。原版这条规则是 22 行的 `choosePartyLanding`，
依赖一份 `NavigationWorld`：本轮把它和它要的查询一起搬了。

| 原版 | 重写（`domain/World/NavigationWorld.cs`） |
| --- | --- |
| `NavigationActor` | `INavigationActor`（键、形状、位置、开关、阵营、ghost、strictTerrain） |
| `collisionAt` / `overlaps` / `bodyFreeAt` | `BodyAt` / `Overlaps` / `CollisionGrid.CanStandInRect` |
| `blocksActor`（party 同阵营不互挡） | `CanPlaceBody` 里的 `ignore.Party && actor.Party` 短路 |
| `terrainFree` / `bodyTerrainFree` | `TerrainFree` / `BodyTerrainFree` |
| `canPlaceBody` / `canPlace` | `CanPlaceBody` / `CanPlace` |
| `nearestBody` / `nearestSettledBody` / `nearest` | 同名三个方法（环形扫描，半径 128） |
| `nearestReachableBody` + `PLACEMENT_SEARCH_BUDGET`(512) | 同名方法：首选点合法且连通就原样返回，否则 `PathSearch` 按路径长度找最近整盒点 |
| `terrainRoute` + `terrainComponents` | `TerrainRoute`：8 像素格点连通块编号，惰性建表（一张图只建一次） |

`PartyPlacement.ChoosePartyLanding` 逐行照原文：整盒候选 → 复核脚点 → 查连通性（走不到就按路径找）
→ 退回脚点口径 → 都没有返回 `null`。

**接线**

- `SyncAllies` 新立伙伴、`CatchUpFollower`（跟随掉队收拢）、`ReviveMember`（复活落位）改用真落点；
  `NearestSummonSpot` 保留给召唤物与自检里那些「就是要一个空白点」的地方。
- 场上占位实体每次查询现读（主角、伙伴、敌人、NPC）：Godot 这边人物会随地图／剧情增删，
  用回调读实时状态比到处补登记／注销更不容易漏。原版是 `register/unregister`，属于实现差别，行为同口径。
- 阵营照原版：只有敌人与**友好召唤物**写 faction（`party`），主角与 NPC 不写。
  所以伙伴之间互不占位，但主角会挡住伙伴、伙伴也会挡住主角——这一条此前弄反过一次
  （把主角也算成 party，结果伙伴被放在主角身上）。

**验证**：域测试 +3（`伙伴落点：不叠在主角身上`／`被墙围住的空地不算落点`／`同阵营不挡路`）；
`--allycheck` 上场落点由「与主角重合」变成对角 16 像素。

## 本轮：多层人物片段与共用混合表（对照 `src/rendering/characters.ts` 174 行 + `character-visibility.ts` + `blend-modes.ts`）

原版一个人物是一个容器，容器里每层一个 Sprite：片段的 `layers` 有几层就画几层，
换动作时整批重建图层（`replaceLayers`），攻击收尾改画待机时逐层改帧、把多出来的层藏起来
（`showIdlePose`）。此前 Godot 侧只有一张 `AnimatedSprite2D`，只取 `layers[0]`：
161 个多层片段（18 只怪、32 个角色）里的第二层从来没画过——发光、幽灵的半透明身体都没有。

| 原版 | 重写（`scripts/Rendering/CharacterVisual.cs`） |
| --- | --- |
| `CharacterVisual.container` + `layers[]` | `CharacterVisual`（Node2D）+ 每层一个 `AnimatedSprite2D` |
| `replaceLayers` | `ApplyClip`：层签名（片段名 + 每层贴图来源［文件，合成外观则是登记表里的 key］+ 混合方式 + 循环标志）变了就整批重建。只看文件会把所有换装合成片段算成同一套图层，换动作时人物停在上一套帧上 |
| `setCharacterClip` 的 `single`（动作播一次／行走待机循环） | `LoopFor`：`attack-`／`skill-`／`die-` 前缀与剧情姿态播一次，其余循环 |
| 走→走切换保留帧号与帧内进度 | `CarryFrame` + `_progress`（原版 `startFrame` 与 `accumulator`） |
| `clipMirrored` | `ActorDefinition.IsMirrored`（四向素材听片段的 `mirrorX`，单向素材听摆放点 `flip`）。**镜像绕脚点**：原版 `setScale(-1,1)+setOrigin(o)` 翻转后脚点不动；Godot 的 `FlipH` 只在帧矩形里翻图，镜像后脚点会从 `OriginX` 跳到 `1-OriginX`、整个人横移 `(1-2·OriginX)×帧宽`（双手姿态的大剑把包围盒撑向一侧，狂战士朝东时血蓝条明显跟人对不上）——翻转时把偏移按「镜像后的锚点」重算（`ApplyClip`；`EffectSprite` 的 9 条非对称锚点镜像特效同修） |
| `blendModeOf` | `scripts/Rendering/BlendMaterials.cs`（人物／景物／特效共用一张表） |
| `setCharacterStealth`（隐身半透明） | `CharacterVisual.SetStealth` + `WorldScene.SyncStealthVisuals`（每帧按状态同步） |
| `isCurrentLayers` | 不需要：Godot 侧图层是节点，销毁即失效 |

**结构上的差别**：原版一层是一个 Phaser Sprite，动画名就是片带 key，
全局动画表按 key 复用；Godot 这边每层是一条只有 `default` 的 `AnimatedSprite2D`，
动作名由 `CharacterVisual.Animation` 承担（对应原版的 `clipName`）。
切帧结果按「文件 + 帧数 + 帧率 + 循环」缓存，换动作不重复切帧。

**连带改动**

- `ActorNode.Sprite`（`AnimatedSprite2D`）换成 `ActorNode.Visual`（`CharacterVisual`）；
  `EnemyNode`、`StoryStage`、`WorldScene`、`CombatOutcomeView`、`ClassSelectScene` 的调用点一并改掉。
  `scripts/Rendering/CharacterSprite.cs` 随之删除（单层版），脚点偏移挪进 `CharacterVisual.FootOffset`。
- `BlendMaterials` 成为唯一的混合表：人物图层、场景景物（`MapLayerRenderer`）、
  战斗特效（`EffectSprite`）都走它。原来景物遇到 `screen` 会打警告并按普通画，
  现在与人物、特效一致按叠加近似。
- 剧情姿态名单落到域层 `domain/Content/StoryPoses.cs`（原版 `STORY_POSE_NAMES`，14 个），
  它同时决定「这个动作播一次还是循环」。

**已知差异**：Godot 没有内置的 SCREEN 混合，原版走 Phaser 的 SCREEN（`1-(1-s)(1-d)`）。
Godot 这边按叠加画（人物 519 层、景物 192 项），画面会比原版偏亮；
没有用读屏着色器补，因为 2D 下 `hint_screen_texture` 每帧只拷贝一次，
两个重叠的读屏件会取到同一份背景。

**验证**：新增 `--layercheck`（18 只多层怪里抽 4 只：层数与内容一致、各层用的是不同片带、
帧数与片段一致、帧号同步、锚点一致、混合档与内容一致）；域测试 +1（剧情姿态名单）。

## 本轮：增益着色与受击闪白（对照 `src/rendering/status-color.ts` + `src/domain/status-color.ts`）

原版给人物上色走「颜色矩阵滤镜」：每条增益可以带一串颜色（`appearanceColors`），
按逻辑帧循环取一项，给角色每一层挂一个 4×5 的颜色矩阵；
受击时再叠一次 `GRP_SetGamma(50)` 的闪白，只亮一帧。
此前 Godot 侧完全没有这套：`CombatConditions.AppearanceColors` 已在域层，却没人消费；
受击反馈是过渡期自己加的「闪红 0.18 秒」，原版并没有这一套。

| 原版 | 重写 |
| --- | --- |
| `domain/status-color.ts` 的 `statusColorMatrix` | `domain/Combat/StatusColor.cs`（`StatusColorRules.Matrix`，逐项照抄） |
| `StatusColorRenderer.paint` | `CharacterVisual.PaintStatus` + `WorldScene.SyncStatusColors`（每逻辑帧同步主角／伙伴／敌人） |
| `StatusColorRenderer.flash` | `CharacterVisual.FlashStatus`（亮一帧，下一帧恢复） |
| Phaser 的颜色矩阵滤镜 | `scripts/Rendering/StatusColorMaterial.cs`：`canvas_item` 着色器，矩阵三行系数与偏移当 uniform |
| 「动画换贴图后为新图层重新挂同一颜色规则」 | `ApplyClip` 重建图层后立刻重挂矩阵 |
| 叠加／滤色层用「保持 0→0」的那套矩阵 | `StatusColorMaterial.IsBlackBackdrop`（`add`／`screen` 层），矩阵偏移必须为 0 |

**实现上的取舍**：Godot 一个节点只能有一份材质，而着色既要颜色矩阵又要混合方式，
所以两者写在同一份 `ShaderMaterial` 里——`render_mode` 按这一层的混合挑
`blend_mix`／`blend_add`／`blend_mul`，与 `BlendMaterials` 那张表一一对应。

**顺带删掉的替身**：`EnemyNode.FlashHurt`（闪红 0.18 秒）是过渡期自己加的，原版只有
颜色矩阵这一种受击反馈，所以由 `FlashStatus` 接管；主角也因此第一次有了受击闪白
（原版的闪白对主角与敌人一视同仁）。

**验证**：域测试 +1（颜色矩阵：按帧取色、叠加层保持 0→0、闪白的 gamma、空颜色是恒等矩阵）；
新增 `--colorcheck`（普通层行系数 0.608／偏移 100，叠加层 1.392／偏移 0，闪白 0.304／177.8）。

## 本轮：换装外观合成（对照 `src/rendering/wardrobe.ts` 200 行 + `src/domain/wardrobe.ts` 的配方）

原版的人物外观不是一张图，而是按当前装备把「衣饰部件 + 武器」逐帧贴出来的一条片带：
`Wardrobe.prepare` 算配方（哪套姿态、哪套变体），`Wardrobe.compose` 把每个姿态的部件
盖到一张动态纹理上，拼成新的角色片段。此前 Godot 侧只有域层的配方
（`WardrobeRules.CostumeRecipe`），外观一直用的是职业 PNG（`story-classes.json` 的
`playerActor`）——所以换武器、换衣服在画面上没有任何反应。

| 原版 | 重写 |
| --- | --- |
| `Wardrobe.prepare`（配方 + 缓存 + 引用计数） | `scripts/Rendering/WardrobeOutfits.cs`：签名＝角色 id + 姿态表 + 变体表，缓存上限三套（原版同数），`Activate` 记引用 |
| `Wardrobe.compose`（把部件贴成动态纹理） | `scripts/Rendering/CostumeComposer.cs`：CPU 逐像素合成 |
| Phaser 的 `texture.stamp`（平移 → 旋转 → 缩放，按锚点对齐） | 同样的变换次序；反变换取样 + **最近邻**（原版开着 `pixelArt: true`，纹理过滤是 NEAREST、`imageSmoothing` 关掉；换装数据只有整数平移、±1 翻转和 90° 旋转，最近邻就是逐像素精确复制）。按双线性取会正好落在两格中间，把整个人物糊成 50/50 混色，且会把图集透明区的色键绿 `(33,146,33,0)` 平均到轮廓上 |
| 合成包围盒 | `left/top = floor(min) - 1`、`width/height = ceil(max) - left/top + 1`（原版公式，少这一格片带就比原始素材窄一号） |
| `addDynamicTexture` + `texture.add(index,...)` | 合成贴图按 key 登记在 `ComposedTextures`（对应 Phaser 的纹理管理器），片段的图层只带 key 不带文件 |
| `outfit.actor = {...base, clips:{...base.clips, ...composed}}` | 合成片段盖在底稿外观上：姿态片段换掉同名的，剧情姿态保留 |
| `world-scene` 的 `equippedActor` 与 `updateMemberAppearance` | `WorldScene.ApplyPlayerOutfit`（主角）＋ `SyncAllies` 里按成员自己的装备合成（伙伴） |

**合成算法**（照原版）：先按部件四角（考虑缩放与旋转）算整段动画的包围盒，
每帧把各部件按锚点贴进去，source-over 叠加；片段的锚点是 `-left/width`（人物原点在帧里的位置）。
原版把帧排成网格（每行 2048 像素以内），Godot 这边排成一条横带——
帧序与像素完全一样，只是排布不同（Godot 的纹理宽度上限高得多）。

**顺带修好的一处真实差异**：主角的攻击片段此前取自职业 PNG（8 帧），
现在取自合成外观里的姿态（同样是 8 帧，但带上了武器）。
两套素材的帧数一致（待机 14、攻击 8），动作节奏没有变化。

**验证**：新增 `--wardrobecheck`（合成 52 段片段、待机片带 50×42／14 帧／锚点 0.640,0.881、
主角身上确实换成合成外观）；并把合成出的待机片带存成 PNG 肉眼核对过
（戴盔的角色 + 长剑 + 盾牌，几何与原版一致）。

## 本轮：剧情舞台演员的换装外观（对照 `src/scenes/story-stage-scene.ts` 的 `showStage` 换装段）

原版的演出舞台会给每个登场的队员各合成一套换装外观：
`showStage` 遍历舞台演员，认到 `memberId` 的就按那名队员的本体素材 + 他自己的装备 + 职业
`wardrobe.prepare` 一套，替换掉原本的外观。此前 Godot 侧的舞台只换了主角，
点名的队员画的还是世界角色表里的本体素材（没有武器）。

| 原版 | 重写 |
| --- | --- |
| `showStage` 里按 `memberId` 给每个队员 prepare 一套 | `StoryStage.MemberAppearanceSource` + `WorldScene.StageMemberAppearance`（按成员 id 合成，底稿是本体素材） |
| 舞台上的 `Wardrobe` 按成员各建一份 | `WardrobeOutfits.ChannelFor("stage:<id>")`：每条渠道各有自己的当前外观与 LRU 次序 |
| `wardrobe.prepare(base, equipment, classId)` | 底稿＝本体素材，装备＝该成员自己的，职业＝该成员的 |
| 主角在舞台上也用换装外观 | `StoryStage.SetHeroAppearance`：换装后重建舞台上的玩家（位置／朝向／显隐保留） |
| `refresh-appearance` 整幕重画 | `StoryStage.RefreshAppearance` 按「当前该用哪份定义」逐个重建（新增 `DefinitionFor`） |

**顺带修好的两处偏差**

1. **伙伴的换装底稿**：原版 `preparePartyMember` 传的是 `world.actors[member.definition.actor]`
   （本体素材），职业只通过配方里的技能姿态覆盖同名片段。此前 Godot 侧把职业的人物片段
   也合并了进来，现在改回本体素材，与原版同口径。
2. **换装缓存按渠道隔离**：原版每个 `Wardrobe` 实例各有自己的三套缓存与「当前那套」，
   回收时只回收自己这份里没人用的。Godot 侧此前是全局一份缓存、一套「当前」，
   队员换装可能被主角换装顶掉、或正在显示的一套被提前回收。现在改成渠道制
   （`player`／`member:<id>`／`stage:<id>`），引用计数按渠道计。
   回收的纹理先「退休」（从登记表摘下但暂不释放），等节点换完外观再真正释放——
   否则这一帧里还在显示的节点会突然没图。

**验证**：新增 `--stageoutfit`（剧情佣兵入队 → cast 点名 → 台上画的是合成外观：
76 段片段里 52 段是合成的，贴图都在登记表里；本体素材那一段仍带文件路径，两者确实不同）。

## 本轮：world-object 的舞台实例与别名（原版 `src/domain/story-scene.ts` 的 world-object 分支）

剧情内容里 `world-object` 有 786 条，其中 563 条是 place、223 条是 remove-character。
原版这一支**只改舞台快照**，不写世界状态：物件在舞台上是独立的演员实例
（id 是 `entity:<实体 id>`），剧本里的 `face`／`pose` 通过 target 别名找到它；
正式世界的物件登记由节点命令里的 `world:place` 负责。

此前 Godot 侧把 `world-object` 当成普通 world 命令执行，结果有三处偏差：
① 物件被写进了正式世界（184 块巨石进了剧情世界状态）；
② 同一个 actor 多次 place 时共用一个节点——184 个巨石只剩最后一个；
③ target 别名没有绑定到实例，`face` 找不到对应物件。

| 原版 | 重写 |
| --- | --- |
| 演员 id 是 `entity:<实体 id>`，每次 place 都是新实例 | `StoryStage.EntityKey` + `PlaceFromWorld` 按实体建独立实例 |
| `bind(state, target, actor)` | `StoryStage.BindAlias`（别名 → 实例键），`Resolve` 先查别名 |
| world-object 只改舞台快照 | `StoryStage.ApplyWorldObject`：place 摆到台上、remove-character 撤掉，不写世界状态 |
| `mapFromStage`：落点取当前舞台那张图 | 同名字段 |
| 收尾按舞台快照提交回世界 | `CommitSnapshot` 按实体实例键取位置（原来按 actor 名找，会拿到错的实例） |

**顺带核对的**：`remove-character` 在原版是「匹配后隐藏并标记移除」，
`all` 决定是全部还是第一个——照此实现。

**验证**：新增 `--objectcheck`（同一 actor 连摆 3 个物件：3 个独立实例、位置各异、
别名指向最后摆的那个、正式世界没有这条记录）。

## 本轮：越界刷怪点折回图内（修「营地遭遇战一只怪都没有」）

营地那场哥布林遭遇战（`event-37`）开了却看不见怪：内容里四个生成点写成
x=504／536／536／568、y=136～200，而黑暗骑士团营地只有 **400×480**——
怪被立在图的右边外面，玩家既走不到也打不着，剧本于是永远停在「等清场」。
同一份内容在原版也是这么写的，只是那条路径没被走到；早期版本把它当硬故障处理。

| 原来 | 现在 |
| --- | --- |
| 按内容坐标直接 `TeleportTo` | 落点先 `PlaceOnMap`：夹回图内（留 16 像素边）→ `LootLanding` 找最近可站格 → 同侧折回的点朝图心退一格 |
| 界内坐标 | 照原版口径原样使用，不做二道加工 |
| 没有现场手段 | `--encounterplay <剧本> --encountershot`：遭遇怪上场后停 20 帧，打印每只怪的位置与可见性再截图 |

**验证**：`--map shadow-camp --encounterplay event-37` 从「0 只可见」变成 4 只在营地右上角
上场、清场后续播通过；`event-86`（屋内三只 y=296 落在 256 高的图外）同样折回；
`--encountercheck` 与域测试 324 项不回归。

## 本轮：打完没结算的遭遇战（影子丛林2 `event-13`）

影子丛林2 的遭遇战同样「一只怪都没有」，但原因不同：存档里这场遭遇停在 `active`，
三只怪却全是 `deadPermanently`——怪打完了、结果没写回。名册每次进图仍按 `active`
把它们算成「在场」，`CanSpawnEnemy` 又因永久死亡拒绝生成，于是场上永远是空的，
`UpdateStoryEncounter` 也再没有机会把结果交回剧本。

| 原来 | 现在 |
| --- | --- |
| 只有 `_waitingEncounter` 在的时候才判胜负，结果丢了就永远 `active` | `SettleFinishedEncounters`：进图时本图 `active` 遭遇的生成点全部倒下 → 补记 `won` |
| 导演已经不在这场遭遇上（等待期间被别的剧本 `Start` 顶掉、读档丢游标）→ 结果直接丢掉 | `ResolveStoryEncounter` 把结果直接写进剧情世界，状态不再悬空 |
| 探针一进图就被 map-entry 事件抢走演出 | `--encounterplay` 先等进图事件演完再起目标剧本 |

**验证**：新增 `--encounterrecover`（造「三只全灭、结果没写回」再重建地图，
断言 `active → won`、名册不再列点、场上 0 只）；`--map shadow-forest-east --encounterplay event-13`
三只上场、胜利、续播通过；域测试 324 项与 `--encountercheck` 不回归。

**病根**：遭遇战挂起期间，任何触发器都能起一段新剧本，而 `StoryDirector.Start` 一开头
就把 `_pendingEncounter` 清空——这场遭遇之后就算打赢也交不回结果分支。原版用 run 表让
等待中的 run 与别的 run 并存，单导演做不到，于是改成「暂缓」：`PlayStory` 见到
`_waitingEncounter` 就把剧本记进 `_encounterDeferredStory`，`FinishStory` 收尾后再接上。
`--encounterplay … --encounterdefer` 在等待期硬起 `event-14` 验证这条闸门。

**真凶（实机日志才看得见）**：上面那条 `active` 是「打过一次之后」的状态；
新档第一次走 `event-13`，剧本在巨石那批 `world-object` 之后抛
`ObjectDisposedException: ActorNode`——撤人时只在 `_npcs` 里删、把节点 `QueueFree` 了，
`_mapActors` 里还留着记录，剧情节点提交点上的世界快照读它的 `Position` 就炸，
异常顺着 `StoryDirector.Next()` 冒出去，整段演出在 69 项处收场，`waitEncounter` 一步没走到。
修法：撤人时 `ForgetMapActor` 同步摘记录、快照兜一层 `IsInstanceValid`，
并且 `CheckpointStoryWorld` 失败只记警告——回退点记不下来不该毁掉正在演的剧本。
`--actorremovecheck` 锁这条，`--encounterplay event-2,event-13` 复现真实前序。

## 本轮：普攻的三套动作（按武器／双持／战栗的狂气）

先回答「原版平A是不是不止一个动作」：是，一共有三层，全部由内容驱动。

| 层 | 内容 | 决定什么 |
| --- | --- | --- |
| 按武器 | `wardrobe.attacks` 31 组（`main:off`） | 周期 8～13 帧、出手帧、挥击特效（`sword-swing`／`dagger-swing`／`heavy-swing`），法系与远程是弹道（`magic-bolt`／`arrow`）；人物动作来自 `wardrobe.stances` 里那组武器的姿态（匕首 5 帧、长剑 8 帧、双手 12 帧、弓 10 帧） |
| 双持 | `wardrobe.dualWieldAttacks` 16 组 | 一周期里**两击**（主手在第 1～2 帧、副手在第 3～5 帧），动作换成 `dual-attack-*`／`dual-quick-attack-*`，刀光 `dual-blade-swing`／`dual-dagger-swing` |
| 狂气 | `wardrobe.frenzyAttacks` 27 组 | 掷中「战栗的狂气」时整套换成 `frenzy-*` 动作，`swingOrder: after-strike`（先结算再补刀光）；动画缺失时按 `frenzyWaitFrames` 只等帧数 |

这三层在本实现里的接线本来就分成两半：主角走 `EquipmentAttack` + `SelectPlayerBasicAttack`，
**伙伴却停在「按职业绑定」**——换武器不换动作、不换特效，双持与狂气也只对主角生效。
原版是反过来的：`equipmentAttackFor(wardrobe, items, hero, actor, memberId)` 与
`selectBasicAttack(id, actor, normal)` 对每名成员都装。

改动：

1. `EquipmentAttack`／`CostumeRecipeFor` 加成员参数：伙伴按**自己的装备 + 自己的职业**
   取普攻（`WardrobeRules.CostumeRecipe` 的职业只影响技能姿态覆盖，不能拿主角的职业顶替）；
   装备组合解析不出来时退回职业绑定并记警告，不让一个内容缺口让整支队伍停止出手。
2. `SelectBasicAttack(memberId, classId, normal)` 抽成主角与伙伴共用，`PartyWorldPort`
   实现 `ICombatPort.SelectBasicAttack`——双持与狂气对伙伴同样生效。
3. `ProjectMemberEquipment`：伙伴的装备签名变了就重算普攻、更新狂气记忆、撤掉当前动作换新规则
   （原版逐成员调 `updateEquipment(id)`）；`PartyWorldPort.Contact` 的 `BasicAttack` 缺省
   改读 `_memberAttacks`，不再每次命中都重算。
4. 顺手修一处次序错误：`ProjectPlayerEquipment` 原来是「先重算普攻、再合成外观」。
   帧序列是按**这组武器的动作片段**展开的（匕首 5 帧、长剑 8 帧），顺序反了会拿旧动作的帧数
   去切新动作，换武器之后攻击动画的尾巴卡在最后一帧。改成先 `ApplyPlayerOutfit` 再 `UpdateEquipment`。

**验证**：新增 `--basicvariantcheck`——按当前职业把 31 组武器逐组装上，核对配方能算、
四向动作片段在姿态表里、挥击／弹道特效取得到、双持恰好两击且主手/副手齐全、
狂气是 `after-strike` 且挥击帧不越周期；六个职业（dark-knight／assassin／warlock／priest／ranger／warrior）
全过，覆盖 31 组姿态（双持 16、狂气 27）：

```
[basicvariantcheck] 职业 dark-knight：31 组武器姿态、16 组双持动作、27 组狂气动作
[basicvariantcheck] longsword:dagger：动作 8 帧／周期 10，招式 sword-swing，双持 dual-attack-south×2击，狂气 frenzy-blade-south
[basicvariantcheck] dagger:empty：动作 5 帧／周期 8，招式 dagger-swing，双持 -，狂气 frenzy-dagger-south
[basicvariantcheck] bow:empty：动作 10 帧／周期 12，招式 arrow（弹道），双持 -，狂气 -
[basicvariantcheck] 通过：True（每组武器都有动作与特效）
```

战斗路径回归：`--map training-dungeon-two --allycheck` 通过（伙伴反击打到了怪，
说明伙伴那份装备普攻真的在结算）、`--attackcheck`、`--encountercheck`、
`--autoplay --exitcheck` 与域测试 324 项不回归。

**顺带核实：连打的每一下是不是「不一样的动作」**。内容里每组武器只有**一套**攻击动作
（`attack-<朝向>`，人物姿态 8～12 帧）：`wardrobe.attacks` 只换节奏与挥击／弹道特效，
`dual-*` 与 `frenzy-*` 是「双持」与「战栗的狂气」两套独立变体（各有触发条件），
都不是连击的第二段。原版表现层 `playCharacterSequence` 也是每击按 `attackSequence`
从第 0 帧重播。`--attackanimcheck` 把这件事量化了：站定连打、逐逻辑帧采样人物当前的
动画名与帧号，连打 20 击的结果是每击都播 `attack-<朝向>` 的 0..7 帧、再按原版口径
改画待机尾帧，**20 击画面完全一致**：

```
[attackanimcheck] 第 1 击：idle-east/attack-east，帧 1,2,3,4,5,6,7
[attackanimcheck] 人物素材 kiyan，attack-east 8 帧，有效周期 10，当前姿态 longsword:shield
[attackanimcheck] 每击画面一致：True（20 击取样）
```

想让连打的每一下看起来不同，只有两条路：换武器（31 组武器组各有各的动作与帧数）、
或者等双持／狂气掷中那一下（`dual-*` 两击、`frenzy-*` 另一套）。素材里没有第二套
普攻动作，凭空造一套就等于改内容了。

**再往上一层（原包）也核过了**（`inotia4/`：原版 APK 的解包与逆向资料）：

- 原始素材里每个角色每个朝向只有一套 `attack`：主角的文案素材 44 个 clip 的动作名只有
  attack／cry／fall-down／give／idle／lie-down／lie-side／look-around／pick-up／sway／walk；
  职业战斗素材是 `attack` + 各技能；人物换装体系（`i_player.dat`）只有
  attack／dual-attack／dual-quick-attack／frenzy-blade／frenzy-two-handed／frenzy-dagger／frenzy-staff。
- 引擎侧 `CHAR_GetDefaultAttack`（`0x957fa`）就是 `ldr r0,[r0,#0x264]` + `bx lr`——
  「默认攻击」是角色结构体里的**一个** action id，不是会轮换的一对；
  `CHAR_MakeDefaultAttack`（`0x9a000`）按当前武器姿态（`ldrh r1,[r4,#0xa]`）查一条 action 写回
  `+0x264`，也就是「一组武器一条普攻」，与 `wardrobe.attacks` 的 31 组一一对应；
  双击/副手是另一条路（`CHAR_IsDoubleAttackOn`／`CHAR_ProcessDoubleAttack`），与连打无关。

所以「连续平A 每一下动作不同」在原版三层（素材／参考实现／引擎）里都不存在，
`--attackanimcheck` 量到的「20 击画面一致」就是原版口径。

### 但「动作确实会变」——是另外两条路

用户接着说「原版普攻动作就是会变换，比如狂战士」。顺着狂战士查下去，答案不在连击上，
而在**两个掷骰驱动的变体**，两者都已经接线，只是在低等级看不到：

| 变体 | 内容 | 触发 | 表现 |
| --- | --- | --- | --- |
| 战栗的狂气 | `insanity-thrills`（狂战士被动，50 级起学，`passiveUnits` 给 `frenzyAttackChance` 170→370‰） | 每次出手掷骰 | 这一击整套换成 `frenzy-two-handed-*`（双手）等狂气动作，并按 `targeting: {target: area, targetRangePx: 32, octagonal-grid}` **同时打周围的敌人** |
| 双持 | `twin-blade`（二刀流）／`storm-of-frenzy` 给 `offhandAttackChance` | 副手有武器 + 职业允许 + 掷骰 | 一周期两击，动作换成 `dual-attack-*`／`dual-quick-attack-*` |

狂战士 50 级之后「打着打着动作变了」就是第一条：他每次出手都有约 1/3 的机会把这一击
换成狂气动作，观感上就是「连续平A 里混着另一套动作」。等级不到（`insanity-thrills` 0 级）
时 `frenzyAttackChance` 为 0，掷骰分支根本不会进——这就是新号看不到的原因。

**两个自检**：

1. `--attackanimcheck` 现在先打一行诊断，把三条入口的值摆出来：

```
[attackanimcheck] 换动作入口：狂气 0‰、副手 0‰、姿态 two-handed:empty、
				  狂气动作 有、双持动作 无、战栗的狂气 0 级
```

2. 新增 `--frenzycheck`：把狂气被动铺到 5 级（`SkillConfiguration.DebugInstallLevels`，
   正式流程只能靠 `Learn`／`Book` 改等级），站定连打，按「帧号回 0」切分每一击、
   统计这一击出现过哪些动画名，断言确实换过 `frenzy-*` 且片段与当前朝向一致：

```
$ --classselect warrior --classstart --map training-dungeon-two --frenzycheck
[frenzycheck] 战栗的狂气 5 级，狂气概率 310‰，姿态 two-handed:empty
[frenzycheck] 67 击里 14 击换成狂气动作、52 击是普通动作，狂气占比 20%（配置 310‰）
[frenzycheck] 通过：True（狂气动作 frenzy-two-handed-east）
```

### 2 级就能看到的那一套：左手一击（双持）

用户紧接着给了一段原版录屏：2 级狂战士的普攻里混着两种表现。2 级没有狂气（那要 50 级），
所以只可能是**双持**——副手带武器时，按副手出手率把这一击换成「左手一击」：

| 项 | 内容 |
| --- | --- |
| 资格 | `items.dualWieldClasses` 只有 `assassin`／`warrior`，且副手物品自身的 `dualWield` 必须为真 |
| 概率 | `BaseOffhandAttackChance`：短剑 140‰／长剑 100‰／斧锤 90‰，皮甲 +50‰；再叠被动（狂战士「武器专精」1 级 +61‰、「战栗的狂气」不给这一项） |
| 表现 | 动作换成 `dual-attack-*`（一周期两击，7 帧）或 `dual-quick-attack-*`（5 帧），刀光换成 `dual-blade-swing`／`dual-dagger-swing` |

**顺手修的一处口径偏差**：`SelectBasicAttack` 原来用 `Equipment.Slot == "main-hand"` 判断
「副手是不是一件武器」。可双手剑、弓、法杖同样占 `main-hand` 槽，却并不能双持——原版
（`bag.ts` 的 `slots.push('off-hand')`）看的是物品自己的 `dualWield` 标记。现在改成读
`Equipment.DualWield`，与装备槽位判定同一个口径。

**两个新工具**：

- `--dualcheck`：把主角换成「长剑 + 副手短剑」再站定连打，统计左手一击占比：

```
[dualcheck] 姿态 longsword:dagger，副手出手率 140‰
[dualcheck] 52 击里 7 击是左手一击、44 击是普通攻击，占比 13%（配置 140‰）
[dualcheck] 通过：True（双持动作 dual-attack-east）
```

- `--attackshot [帧]`：在普攻的指定动作帧截图，用来核对挥击刀光有没有画出来、
  落在哪一层。双手剑第 3 帧（挥击帧）能截到 `heavy-swing` 的蓝色月牙，
  与原版录屏里那一下是同一张图：

```
[attackshot] 动作 attack-east 第 5 帧，这套普攻的挥击 heavy-swing（above-characters），已命中 1 次
```

## 连打的「攻击模板」：三动作轮换（已按连击槽实现）

用户指出的「连续平 A 时平 A 动画不一样」在原包引擎里找到了确切实现，
在 `CHAR_SetAction`（libgame.so 0x9cd88）：

```
0009ce12  bl 0x95800   ; CHAR_IsDefaultAttack(char, 动作id) —— 是普攻才继续
0009ce7e  ldrh r3,[r4,#0x24c]   ; 上一次动作的 id
0009ce80  subs r3,#5
0009ce84  cmp  r3,#2            ; 上一次 ∈ {5,6,7}？
0009ce88  ldrsb r0,[r4,#8]      ; 连击槽（byte @8）
0009ce8e  bl  0x124100          ; 连击槽 = (连击槽+1) % 3
0009cea0  cmp  r3,#1 → 查动作 6 ; 槽 1
0009cea4  cmp  r3,#2 → 查动作 7 ; 槽 2
0009cea8  默认      → CHAR_GetDefaultAttack（动作 5，按武器查）
```

也就是说**连续普攻在三个攻击动作（5→6→7）之间轮换**，被打断（上一次动作不是
5/6/7）就归零回动作 5。三个动作在 ACTUNIT 表里是三条独立记录（[5]/[6]/[7]），
各有自己的参数与动画引用（动画对 [447,448]／[449,450]／[451,452]）。内容侧的旁证：
怪物普攻规则名 `monster-melee-cycle-11-strike-4`／`…-variant-2`（无刀光）／
`…-variant-3`（换 sword-swing 细弧）——同一形状的三份模板，正是连击槽 0/1/2。
另外同函数里还有两条覆盖分支：双持掷中 → 动作 0x13，属性 0x42 掷中 → 动作 0x70
（这两条已按 `--dualcheck`／`--frenzycheck` 的口径接过）。

**用户随后点破的关键**：原版不管你哪个朝向，挥砍动画只和**平 A 次数**有关系，
是一个循环。回头复核导出素材，实锤了这一点——五套近战挥击特效
（`sword-swing`／`heavy-swing`／`dagger-swing`／`dual-blade-swing`／`dual-dagger-swing`）
的 east 与 west 两份 PNG **逐字节相同**（md5 一致），加上 south、north 各一条，
每套挥击其实只有**三条不同的动画**——正是连击槽 0/1/2 的三条模板，
当初提取时把三条模板错标成了四个朝向（原版挥击本来就不随朝向镜像）。

**已实现**（`CombatController`＋`CombatActionDispatcher`，自检 `--attackcyclecheck`）：

- 连击槽：连续普攻时 `(slot+1)%3`，中间插了非普攻动作（技能）就归零回第 0 条，
  与原版「上次动作不是 5/6/7 就归零」同口径；普攻动作带上 `SwingVariant`。
- 普攻挥击按 `SwingVariant` 取片段，顺序 **east（横斩）→ south（下斩）→ north（上斩）**，
  与朝向无关；刀光落在**目标所在的那一格**（面朝下连打时三段都在角色下方，
  见 #93），没有目标时退回施法者位置；技能等非普攻路径仍按朝向取，不受影响。
- 实测 `--classselect warrior --classstart --map training-dungeon-two --attackcyclecheck`：
  7 击依次 east→south→north→east→south→north→east，退出码 0；
  回归 `--attackanimcheck`／`--frenzycheck`／`--attackcheck`／`--attackrepeatcheck`
  与领域测试 324 项全部通过。

**仍未还原**（不影响本次表现，记回差异清单）：

- 模板→片段的**顺序**（横斩→下斩→上斩）是按素材推的假设；要逐条对上原版，
  还得解 `game.dat` ACTDATABASE 里每条模板的特效字段。
- **人物动作**仍是每组武器一套（`attack-<朝向>`）：i_player.dat 里双手剑
  pose-4073/74/75 之后缺的 4076-4084（3 组×3 朝向）与长剑后缺的两组，
  仍是模板 2/3 人物动画的头号候选，没导出、没接。
- 怪物的三份模板（`monster-melee-*-variant-2` 无刀光／`-variant-3` 换细弧）
  没有按连击槽轮换规则——现在怪与玩家一样只轮挥击片段，不换规则、不消刀光。

另记：`CHAR_BeginAction`（0x9d458）里还有「动作起步按目标坐标 SetDirection」的
转向行为，曾短暂实现（#91）后按用户要求整体回退；当前实现与参考实现一致
（只在移动和带 `TurnToTarget` 的技能里转向），等模板轮换完全还原时一并定夺。

## 待办（按依赖顺序）

0. **多层人物片段、增益着色、换装外观、舞台演员换装、world-object 都已完成**
   （见「本轮：多层人物片段与共用混合表」、「本轮：增益着色与受击闪白」、
   「本轮：换装外观合成」、「本轮：剧情舞台演员的换装外观」与
   「本轮：world-object 的舞台实例与别名」）。
   渲染层至此收尾；剩下的是工程项（Android 导出）与跨引擎读档 JSON 同形。

0. **战斗表现层与伙伴落点已完成**（见「本轮：战斗表现层 CombatOutcomes」与「本轮：伙伴落点与通行世界」）。
   表现层还剩一处没接：`setPerformanceActive` 里「把敌人与召唤物也一起藏／收」的那半段
   （现在演出靠 `HideWorld` 整层隐藏，敌人节点跟着一起不可见，效果等价但没有单独的可暂停集合）。

0. **整队阵亡管线已完成**（见上面「本轮：整队阵亡管线与检查点」）。
   `outcomes.recover` 的粒子与 `setPerformanceActive` 的 `outcomes.setVisible` 已补（见「本轮：战斗表现层 CombatOutcomes」）。

0. **操控切换已完成**（见上面「本轮：操控切换与状态 HUD」）。
   代码重写到此收尾，剩工程项：**Android 导出**（导出预设 + 只复制被引用素材）。

0. **世界快照与存档收尾已完成**（见上面「本轮：世界快照与存档」）。
   剩下的小尾巴：`prepareCombatRestore` 的逐项校验（原版按上阵名单清成员、校验技能 id）
   按最接近原意的方式跳过——恢复时按场上实际实体对齐，多出的条目忽略。

0. **伙伴进战斗的结算接线已完成**（见上面「本轮：伙伴战斗结算接线」）。
   还剩操控切换（原版 `switchControl`／主角的 heroAi，成员倒下时已做最小切换）、
   头顶状态条、伙伴战斗状态随存档往返。

1. ~~技能分支与效果端口~~：**本轮已完成**（见上面「本轮：技能单元结算与技能施放」）。
   召唤物的受命 AI 与队伍槽接收者（`PartySlots`）也已接上（见「本轮：召唤物受命 AI」
   与「本轮：伙伴槽与加载页」）；队伍 AI 域层已落位（见「本轮：队伍 AI 域层」），
   伙伴实体上场与跟随已接通（见「本轮：伙伴实体上场与跟随」）；
   战斗候选、伤害链与自动施法已接上（见「本轮：伙伴战斗结算接线」）；还剩操控切换。
2. ~~音频系统~~：**本轮已完成**，见上面的「本轮：音频系统」。
3. ~~商店页剩下的两处~~：**本轮已补 `objective`**——`MapEntity`／`StoryEntityState` 都解析了它，
   商人判定按原版三条并列（商店 id + 没有 objective + 任务槽没压过来），交互候选也按它提优先级。
   拖动与长按连加仍按原版口径不做（原版 `count-left/right` 只认点击）。
4. ~~加载页~~：**本轮已完成**，见上面的「本轮：伙伴槽与加载页」。
   还欠的是异步素材加载的真实进度与失败重试按钮。
5. **存档的收尾**。域层、自动存档、系统页存／读／改名／删除、游戏内读档（原地恢复）
   都已搬完；**读档开局已通**，入口就是标题页（原版 menu scene 的存档列表）；
   `--continue <槽>` 与 `--titleplay <槽|new>` 保留为调试旗标。
   还欠：`saved-game-loader.ts` 的 prepare/install 两段式与中断保护属于场景替换管线
   （Godot 是单树切换、同步装配，没有可取消的间隙）；`prepareCombatRestore` 的逐项改写
   仍按「恢复时按场上实际实体对齐」处理。世界载荷（`generatedEntities`／`scene`／`audio`）
   与 `validateSceneSnapshot` 已在「本轮：存档世界载荷」补齐。
6. **Android 导出**。导出时只复制被引用的素材，否则 192MB 会整包进 APK。中文字体已用 `SystemFont` 解决，
   导出时确认系统字体可用。
7. **剧本演出项已全部接通**（`effect`／`location-effect`／`world-object`／`refresh-appearance`／
   `sound`／`stop-audio`／`music`／`map-effect`）。`--storyaudit 700` 的「未实现演出」稳定为 **0 类**，
   「演出缺类型」也不再出现。注：`skill` 与 `map-visible` 两种命令在 `campaign.json` 里
   **根本不存在**（逐类型统计过），此前把它们列进待办是过渡期的假设，已从清单撤掉。

## 已知差异与欠账

- **HUD 分三行显示**（调试信息 / 任务指引 / 操作提示）。原版没有这条常驻任务指引——
  任务是靠菜单里的「任务」页看的；这一行是过渡期的替代物，方便跑主线时看进度。
  早先挤成一行，任务标题跟在最后，超过 960 宽就被屏幕右缘切掉，看着像「任务标记卡在
  左上角显示不全」，现已拆成独立的可换行行。
- **台词翻过就收框**（照原版 `perform()` 的 `ui.closeDialogue()`）：原实现只在整段剧本收尾
  才关框，于是「那么，我就到野营地……」之后卓拉德走掉的那几秒里对话框一直挂着，看着像卡死。
- **任务窗空格 / 回车确认**（照原版 `quest-popup.key`）。之前只能点按钮，键盘玩家会停在这个窗上。
- **对话框不吃鼠标**：原版是点画面任意处翻页，这里把 Panel / RichTextLabel 的 `MouseFilter`
  全设成 Ignore，翻页统一由 `_UnhandledInput` 收；演出期间点地面也不再变成走路目标。
- **舞台演出期间 HUD 显示的地图名/坐标仍是正式世界的**（画面是舞台地图）——收尾提交后才一致。小瑕疵，做剧情 HUD 时一并处理。
- 演出中世界冻结是**设计行为**：世界被舞台盖住，出口/触发器/移动全部暂停，等玩家点对白翻页。
- 伤害增幅只乘一次。原版 `fighter()` 把增幅预先算进 `physicalAttack`，`rollPhysicalHit` 又乘一次，本实现统一成「传原始值、只乘一次」，见 `HitResolver.RollPhysical` 的注释。
  隐身影技能追加的那一份物攻（`skillPhysicalAttack`）按原版加在乘完增幅之后、只乘隐身增幅，这一项是本轮补上的。
- 战斗循环在「正式地图里有敌人」时照常跑。地图自带的 2553 个刷怪点这一轮接上了名册
  （按主角等级选档、可破坏物替换、击败后 60 秒复活/一次性生成点永久消失）；
  敌人出手按原版节奏，决策与追近走原版 AI（见「本轮：敌人 AI 本体」），击杀经验与资源恢复
  也已接上（见「本轮：战斗资源脉冲与击杀经验」），仍缺的是技能、状态、持续效果与召唤物。
  玩家普攻已走真实动作链（控制器选目标与追近、派发器按帧给挥击与命中），
  但命中反馈的表现仍是「飘字 + 音效」，没有原版那套数字贴图与冲击（见「本轮：主角普攻走真实动作链」）。
- 装备档位（`gradeVariants`）已解析并接入掷骰：`Roll` 接受档位播种，攻防、词条数、孔上限都按档走；开局装备仍走默认档（与职业默认档一致）。
- **强化与宝石链路已接**（本轮）：`CharacterBagRules` 实现了 `Enchant`／`TargetProblem`／`ApplyUse`，
  所以卷轴的概率判定（大成功 +2、混沌卷轴失败降一级且不耗耐久）、耐久上限、孔满拒绝、
  宝石词条并入面板、技能书效果都已经按原版跑。`ItemNumbers.EnhancementRule` 现在由卷轴写入。
  仍缺的是**地面掉落**：`PrepareDrop` 与档位掷骰都在，但没有 `drops.ts` 那张表与地面物件。
- 手动行走仍是轴分离的贴墙滑动，没有走 A*；只有「点地寻路」用完整搜索。
- 主角换图时代码只换朝向，不重建动画；其他人物每次切图重建。
- ~~角色片段只取第一层~~：**已补**（见「本轮：多层人物片段与共用混合表」）。
- ~~`screen` 混合模式未实现，会打印警告后按普通叠加绘制~~：**已补**——
  人物、景物、特效现在共用一张混合表；`screen` 按叠加近似（Godot 没有内置 SCREEN 混合，
  原版走 Phaser 的 SCREEN，这一处仍是已知差异）。
- **剧本演出项已全部接通**（`effect`／`location-effect`／`world-object`／`refresh-appearance`／
  `sound`／`stop-audio`／`music`／`map-effect`）。舞台走位与玩家共用 A*，撞墙会绕路。
- `near` 触发用事件表里的落点近似（半径 96 像素），原版按「靠近某个世界物件」判定——
  `world-object` 的摆放已经进世界状态，但「靠近判定」还没改成读那份状态。
- `battle` 触发（19 条，如敌人血量低于 30%）等仇恨与技能系统。
- 遭遇战的敌人出手已走原版节奏（`basicAttacks` 周期与命中帧），但没有技能、仇恨与刷怪计时；胜利判定是「清场」。
- **剧本命令已实现**：任务状态、旗标、物品给收、金钱给收、世界可见性（`world`）、
  队伍加入／离队、切换操控、改生命魔法、穿脱装备与「卸下并销毁」（本轮补）。
  仍记进跳过清单的是 `item-drop`（要地面掉落）、`skill`（要技能系统）、`map-visible`（要地图可见性系统）。
- 地图人物是静止的，没有巡逻；交互已接（按 E）：任务与闲话、商人开店、融合器开合成台、开宝箱、
  喝泉水（正向朝着才喝得到，喝空变水井）；灵魂治疗师还没挂。
- 颜色减淡用 CPU 合成，只影响全项目 3 处使用它的景物；如果以后用量变大，应改成着色器。

### 任务与主线相关的差异

- **`completion: talk` 在接取时直接转「可交付」**（原版 `quest-book.ts` accept 分支末行）。
  之前接取后一直停在「进行中」，交付 NPC 只会念进度文本，主线在第一个 talk 任务
  `quest-12 再找雷曼` 处断掉——它后面挂着 16 个事件和 quest-134/135。
- **`interact` / `recruit` 目标仍缺触发点**。上报入口已在（`QuestTracker.ReportInteract` /
  `ReportRecruit`），但世界物件交互系统与伙伴招募还没接，所以主线里
  quest-150、quest-168、quest-248、quest-494 这几条在这个环节之前走不完。
  逻辑走查里报的「第一个硬缺陷」现在是 quest-168（recruit），就是这一条。
- **剧本里一条任务命令失败只丢这一条**。原版整批事务回滚；这里记进跳过清单后继续演，
  免得一段剧情因为一个已经交付过的任务整段停演。
- **`completion: story` 的任务靠剧本命令推进**，走查里停在「等待剧情结算」是正常状态，不是缺陷。
- **任务日志分组排序、隐藏任务标记**都还没做，现在 HUD 只显示运行池里第一条指引任务。
- **逻辑走查现在：391 个主线里完成 59，被接上过 77 个里完成 46，提前接取 0 次**。
  锁定生效后，之前「能接到但其实前置没做完」的任务不再被递出来（那 9 次提前接取消失了）；
  `talk` / `interact` 两类事实接上后又补回一部分，净结果是 62 → 53 → 59。
  剩下的 332 条「卡住」绝大多数是走查器没有真实走位、到不了剧本接取点，不是规则缺陷。

### 背包相关的差异

- **整理的中文排序靠 `CompareInfo`**。原版用 `Intl.Collator('zh-CN', {numeric:true})`，数字按数值大小排；
  .NET 的中文比较器没有「数字当数」这一档，所以名称里带数字的物品（如「恢复药水（中）」之外的编号名）
  在「整理」后可能与原版次序不同。分类与名称的先后次序一致，只是数字段的比较口径有差。
- **强化卷轴的概率与规则已接**（本轮）。`CharacterBagRules.Enchant` 按原版判两次：混沌卷轴先判
  成败（`50000/(10+等级²)`，失败降一级且不耗耐久），普通卷轴再判一次「大成功」
  （`1500/(等级+1+5)`，特级卷轴阈值 +300），通过则总 +2。`TargetProblem` 与 `ApplyUse` 也一起接上了。
- **宝石词条现在会进面板**：`ApplyUse` 把宝石的词条并进 `gemModifiers`，`calculateCharacter` 会读它。
- **档位已解析，但地面掉落系统没接**。`EquipmentGrade.RollGrade` / `StaticGrade` 已就绪，
  `PrepareDrop` 也接受 `DropRoll.Grade`；缺的是 `drops.ts` 那张掉落表与地面物件。
- **商店的等级与队伍加成已接真数据**。原版读 `session.player.level` 与 `session.party.groupModifiers()`；
  现在 `Session.PlayerLevel` 读角色卡、`Session.GroupModifiers()` 优先读名册，
  所以伙伴的买价折扣／售价加成会真的反映在报价与成交上。
- **背包页是「同一批素材 + Godot 控件」，不是 Phaser 图集**。版面数值逐条照 `bag-layout.ts`，
  格子、图框、按钮都贴 `menu-panels.json` 里同一批 PNG，所以画面应当一模一样；
  差别在实现：没有图集合并、没有 Phaser 的容器树，滚动条是 Godot 自带的样式。
- **背包页的拖放**：格子上按住 350 毫秒才变拖动（动超过 8 像素算点击），跟手的图标 72×72、不透明度 .8；
  落点按控件当前全局矩形判命中，所以滚动与画布缩放都自动跟着。松手后的处理次序照原版 `endDrag`：
  丢在另一件物品上（`Bag.CanApply` 成立）就先「用掉」，否则落格（`PlaceInCell` 搬走／交换），
  再否则落到装备槽（`EquipProblem` 判过才穿）。装备槽只作落点，不能从身上往下拖——原版亦然。
- **丢弃操作面板**是原版那块 450×350 的弹层（`tradeLayout.quantity`）：标题、物品名、说明、确定行
  依次排在黑底里，数量大于一件时才出「−／＋／全部」一行，底部确定在左、取消在右。
  差别只有一处：原版把这一行画在**滚动区内容**里（正文长时整块一起滚），这里正文用 RichTextLabel
  自己滚、数量行固定贴在正文下方，所以超长说明时两者滚动范围略有不同。
- **「使用」还没有独立操作面板**。原版 `renderOperation` 不只处理丢弃：技能书选技能、礼盒/宝箱的
  奖励清单、配方、复活目标、洗点确认都在同一块弹层里。这些依赖技能、队伍与战斗目录，等那几块接上再补；
  现在点「使用」直接执行并显示结果（`ItemResult`）。
- **物品侧的快捷键登记已接**：说明面板上的「快捷键／取消快捷键」按原版判断（已登记就改成取消），
  点「快捷键」进登记屏，点「取消」把该物品从两组里一次清掉（`PLAYER_RemoveShortcutAll`）。
  登记屏与技能侧共用 `Ui/ShortcutScreen.cs`（原版两处也调同一个 `openShortcutScreen`），
  进来时先把页面的拖动收掉（原版 `cancelDrag()`）；`Esc` 与左上角圆钮先退登记屏、再关页。
- **菜单还是「一个页一块面板」，不是一个 surface 上的页集合**。原版所有页共用一个
  `story-ui`（`this.page` 决定画哪一页），所以切页只重画、不重建，滚动位置靠
  `scrollOffsets` 按「页名:滚动区名」跨切页保留。这里背包与技能各是一个 `Control`，
  点页签走 `WorldScene.ShowMenuPage`：关掉当前页、开目标页。因此**切页会重开面板**，
  技能列表的滚动位置回到顶部（原版会记住）。
- **背包翻页是新增的，原版没有**（用户要求）：原版背包是一块可滚动网格，格位多了只能靠
  拖动／滚轮找，也看不出共有几页。现在按**原版网格本来的四列 × 四行**切页（一页 16 格，
  正好铺满网格区、不用滚动）。
  **翻页有三个入口**（不必把指针精确放到小按钮上）：在网格上**横向滑**（左滑下一页、
  右滑上一页，阈值 60 像素；纵向为主的滑动仍交给「拖动格子」那一套）、**滚轮**（网格上
  滚一格翻一页）、**键盘 A/← 与 D/→**（背包页开着时）。
  页眉那条指示器（「◀ 第 n / m 页 ▶」）只当读数、翻页时闪一下做反馈，两枚箭头仍可点作备用，
  到头那一侧压到 35%。**只有一页时也照画**（写「第 1 / 1 页」）——这是玩家知道「包里一共几页」
  的唯一入口，早先版本在一页时整条隐藏，玩家物品少就完全看不到这个功能。
  位置：**取代了原来背包里那一行金币／银币／铜币**（用户要求）——币值在商店页与合成页都看得到，
  背包里那一行给翻页更实用；按用户要求**不放黄色底板**，只有文字与两枚箭头，横向对齐网格中轴、
  纵向取原金额行的落点。说明面板盖住背包栏时这一行也一起让位。
  页数按**真正用到第几格**算（`InventoryViews.UsedCells`），但格子照样画满一整页——
  照 `Layout` 补足后的 16 格算的话，包里 5 瓶药水也会显示两页、第二页全是空槽。
  分页只换「显示哪一段格位」，**格号仍是全局格号**——拖动落格、整理、堆叠都还落在原来的格上
  （`domain/Character/InventoryPaging.cs`）。换分类时页号回到第一页。
- **队伍／系统两页还没画**，点它们的页签只打印一行提示（人物页 `C`、任务页 `Q` 或页签进入）。
- **合成台的右栏比外框窄 12 像素**：原版 `crafting-panel.render` 画的外框在 484，却直接拿背包页的
  `bagLayout()`（497 那套）摆网格、分类列与金额，所以分类列有 6 像素探到框外。这是原版就有的错位，
  照搬不改；真要修的话得连外框一起挪，属于改版面而不是重写。
- **合成页的顶部只画 NPC 名**（`story-ui.ts` 里 `const v=this.surface`），它在屏幕 (512,25)。
  五类合成不是顶上的横排页签，而是左栏里一列竖排满宽行——见 `UIMix_CreateMainControl`：
  442×343 的滚动组建在内容块 (10,55)，每行 442 宽、行高 = 字高 + 41；
  `UIMix_ButtonMenuListDraw` 把每行画成「整行 em 底 + 居中文字」，选中行换高亮色。
  本实现行宽、组原点是实数，行高与字号是按现有版面推的（原版按字模算），
  写在 `CraftingLayouts.Menus` 的注释里。
- **提示横带按字体量高**：原版读 Phaser 文本的 `height`，这里问 `Font.GetMultilineStringSize`，
  中文单行约 29 像素，与原版一致到像素级；横带高 = 文本高 + 150。
- **说明正文由 RichTextLabel 断行**（按字符宽度逐字折行），原版是自己量每一段的宽度再切；
  中文等宽时两者一致，混排数字／英文时断点可能差一个字。
- **商店页同样只共享版面、不共享绘制栈**。原版是 Phaser 的容器树，这里是 Godot 控件；
  版面数值、绘制次序、按钮落点逐条照 `shop-layout.ts`，所以画面一致，但说明正文的换行由
  RichTextLabel 决定（见上一条）。
- ~~商人的 `objective` 字段还没搬~~：**已补**（本轮）。原版开店的判定是
  「actor id 是商店 id + 没有 objective + 没有任务槽」，三条现在都在；`campaign.json` 里
  299 处 `objective` 会随剧本 place 命令进世界状态，交互候选也按它提优先级。
- **商店页不暂停世界**。原版菜单只是盖一层遮罩，人物照常动；这里同样只吃掉输入，没有停帧。
- **六个菜单页统一压一层 65% 黑遮罩**。原版 `story-ui.ts` 的 `backdrop`（0x000000 / .65）在菜单
  开着时一律显示，各页 `_backdrop` 都与它一致；队伍页重写时漏了，本轮补上
  （技能页的快捷键登记屏同样盖在这层遮罩上）。
- **`equipmentPower` 补上了混沌数值百分比**。原版对混沌过的装备按 `valuePercent` 缩放攻击／防御（攻击保底 1），
  此前漏乘；商店估价与面板因此对混沌装备一致，未混沌的装备数值不变。

### 技能页与快捷键登记相关的差异

- **技能页现在三个分区都能进**（本轮）：技能目录、AI 设置、设置。AI 设置页按原版排
  两列主动技能 + 每格右侧的频率按钮（0／1／2 回绕），设置页是自动反击三档 +
  主角专属的「技能点初始化」+ 原生确认弹窗。
- **「AI 设置」「设置」仍按 `session.party` 是否存在决定可用**：名册在场景开局就建好，
  所以正常游戏里两页都可用；只有构造技能页时没传名册才会灰掉（与原版无队伍时同口径）。
- **技能点初始化弹窗已接**：确认后调 `StorySkillProgression.Reset()`——清等级表、页码归零、
  快捷栏退回默认、`hero.resetSkillPoints()` 清零药水点与已花点。Esc 先关这个弹窗。
- **伙伴技能成长已接**：`SkillCatalog.SkillForGrowth(id, companion: true)` 用 `skill.companion`
  覆盖 `ranks`／`action`／`requiredInvestedSkillPoints`，并清掉只属于主角的后续动作、被动单元
  与逐级反应表。九十门技能都有伙伴档，八级一一对应。
- **队伍列按上阵名单铺格、可切换操控**：佣兵用职业图（`party-class-<职业>`），
  主角与剧情同伴用人物立绘的小图。原版 `drawPartyColumn` 就是这个取法。
- **登记屏的圆槽是「照着原图摆位」而不是 HUD 实体**：右下角那排普攻／快捷位／换组按钮本体没搬
  （见待办第 3 条），所以 `ShortcutScreen` 里的六个槽按 `control-layout.ts` 的偏移
  相对屏幕中心摆出来，只在登记这一屏可见。等操作区 HUD 接上，这一屏应当改成读真实按钮的位置。
- **登记屏是技能页与背包页共用的一份绘制**（`Ui/ShortcutScreen.cs`）。原版两处入口调的都是同一个
  `openShortcutScreen`，绘制也只有一个 `renderShortcutScreen`，所以这里没有各写一份；
  `ShortcutEdit` 对应原版的 `this.shortcutEdit`（`{kind, id, page}`），页码进屏时归零。
- **拖动改键位没搬**：原版在登记屏里可以把技能格拖到圆槽上换位，这里只做「点技能格 → 点圆槽」，
  落格判定与背包页同一套 `HasPoint`；`ControlLayoutPreferences` 的存档与可视化编辑器也还没做，
  换过的键位只在本次会话里有效。
- **换组钮只显示当前页码**：原版换组会翻到第二页技能并换图标组，这里能翻页、能显示页码，
  但第二页的技能没有实体 HUD 可挂，所以只在登记屏里体现。
- **技能页选中的是「当前操控成员」的职业技能表**：队伍列切换操控后，`MemberId` 跟着变，
  AI 频率与反击档位也按这位成员读写。但说明区仍只画主角的技能进度——伙伴的技能等级
  要等人物页/背包页也认 `MemberId` 那轮一起对齐。

### 任务页相关的差异

- **GM 调试焦点没接**：原版 `session.debugFocusQuest` 只显示某一条任务、无视隐藏规则，
  是 GM 面板用的；这里分组函数留了 `focus` 参数但界面没传，等 GM 面板那轮一起接。
- **开局日志为空是正常态**：任务日志只显示已接取的任务（进行中／可交付／已完成），
  没接任务前两栏就是空的——与原版同口径；调试用 `--questaccept <id>` 先接一个。
- **详情正文的换行与着色都走域层**（`QuestTextLayout`）：控制符 `$A/$R/$S/$G/$B/&N/&C`
  与原版 `quest-text.ts` 逐条对照，逐字断行的合法断点规则（行尾不留起始标点）也在黄金值里验过。

### 人物页相关的差异

- **立绘与队伍列**：左栏立绘取职业表的 `previewActor`，与原版 `memberArt` 的取法一致；
  队位列三格现在按上阵名单铺格（本轮接上），坐标与技能页共用 `PartyColumnLayout`。
  但人物页本身仍只画主角——切换操控后这一页不会跟着换人，见「待办清单」第 2 条。
- **三条槽的数值来自战斗面板**：生命/魔法按 `CharacterPanel`（等级 + 换装）算，
  换装后经 `RefreshCharacterFromBag` 重算；经验槽读角色卡。与原版同源。
- **加点只影响五维显示，不重算战斗数值**：原版确认加点后也不会立刻重算攻击/防御
  （那要等下次重算面板时生效），这里保持同一口径；`PlayerAttributes` 只管五维与点数。
- **`I` / `K` / `C` / `Q` 是过渡期加的键**：原版菜单只有 HUD 上的两枚按钮（存档、菜单），
  没有字母快捷键；操作区 HUD（待办第 4 条）没搬之前，先用这四个键进出四个已搬的页。
- **加点视图的长按连点**：按住步进钮先延迟后连发，节奏对齐原版的 `hold` 计时；
  超额时域层抛错、界面把原话显示出来（「没有可分配的能力点」等），与原版一致。

## 本轮：落点就近扫描对齐原版 + 移动/归位两份域对拍（规格票 03 收尾）

队伍归位落点对拍抓出一个真差异：`NavigationWorld` 的就近扫描（`Scan`）此前按
8 像素环形扩散、取环内第一个命中点；原版 `scanNearest` 是**全图半格步长栅格、
按欧氏距离取最近、同距行优先**。差别不是平局细节——同一环里斜角排在正交之前、
左上排在右下之前，空地上伙伴的落点会系统性偏向主角左上方（主角正上方的合法点
会输给更远的左上斜角）。本轮把 `Scan` 改成原版口径（删掉 128 半径上限，
`nearestBody`／`nearestSettledBody`／`nearest` 三个调用方语义随之全部对齐）。

| 原版 | 这里 | 说明 |
| --- | --- | --- |
| `navigation-world.ts` 的 `scanNearest` | `NavigationWorld.Scan`（重写） | 全图半格步长、欧氏最近、行优先平局；起点可站先返回 |
| `domain/party-placement.ts` 的 `choosePartyLanding` | `PartyPlacement.ChoosePartyLanding` | 新增对拍：六场景逐例同点，含走不进口袋按路径绕行的 Dijkstra 场景 |
| `arcade-movement.ts` 的口径选择 + `constrain` 分轴推进 | `MovementSolver.Step` | 新增对拍：窄足底 13 例 + 整盒 9 例逐例同位移 |
| `navigation-world.ts` 的 `canStand`（地形 + 占位） | `NavigationWorld.CanStandAt` | 新增对拍：逐点判定，覆盖同队互不挡、ghost 双向不挡、停用不挡、ghost 仍受地形 |
| `terrainRoute` 的「标签为空退回精确搜索」分支 | `NavigationWorld.TerrainRoute` | 对齐原版兜底（16 像素瓦片下正常点总能挂上格点，此分支为防御性口径） |

新增 `tests/godot-party-landing.test.ts`（队伍归位落点 + 动态身体占位）与
`tests/godot-movement-solver.test.ts`（移动求解：窄足底/整盒两种口径）。
对拍里的 TS 整盒口径用 `bodyTerrainFree`（同一份 `canStandInRect`）；「身体不压别人」
那一半不进移动求解器、由物理分离负责，但占位规则本身（同队/ghost/停用）有逐点对拍，
两边域内合成方式一致（推进循环 × 可站谓词）。
共用对拍支架（地图折叠、C# 输入 record 与地图重建）抽在 `tests/support/godot-domain.ts`。

验证：两份新对拍全绿；C# 域自检 324 条全绿（伙伴落点两条用例走的就是新 `Scan`）；
`tsc --noEmit` 通过；`godot-collision-boundary`／`godot-movement-speed`／`godot-water-tile` 复跑全绿。

## 本轮：战斗续存收尾——锁定目标与受击计数入世界快照（规格票04）

差异组 2 评审记录里「仍未接」的世界快照 JSON 形状，这一轮收口：

| 原版 | 这里 | 说明 |
| --- | --- | --- |
| `WorldCombatState.focusTargetId` | `WorldSnapshotState.FocusTargetId` + `WorldScene._focusTargetId` | 按下攻击锁定当前选中目标（原版 focusSelected）；目标死亡／剧情移除／召唤到期／不可瞄准／团灭与复活收尾时清空；伙伴 AI 端口与召唤战术传入真值；校验对「不在场上的目标」静默丢弃（原版 prepareCombatRestore 同款） |
| `WorldCombatState.damageCount` | `WorldSnapshotState.DamageCount` + `WorldScene._damageCount` | 队员被非队伍单位命中 +1（普攻与技能接触都在派发前累加）；全队打出过伤害（PARTY_IsCombatAll）后清零；AI 端口返回真值——延迟档自动反击（PartyAi.CounterattackReady）此前恒读 0 |
| `settleFriendlyUnitsAroundHero` 的 focusTargetId 早退 | `SettleFriendlyUnitsAroundHero` | 锁定目标期间不收拢 |

此前已接（2026-11-03 两轮）：时钟／冷却／恢复相位进会话并存档往返、召唤物重建与实时站位、frenzyAnimations 进存档。本轮之后差异组 2 的「部分 JSON 形状也不同」收口：世界快照的战斗部分与原版逐字段同义（summonGroups 在 Godot 侧按 summonedBy 现推，属实现差别）。

验证：新增 `tests/godot-combat-snapshot.test.ts`（prepareCombatRestore ↔ Validate+Stationaryize 判定与静止化效果逐例一致，9 场景；JSON 键名与原版同名）；2026-11-03 写毕但漏提交的 `tests/godot-combat-clock.test.ts` 入库（时钟逐帧／冷却形状／非法状态 3 用例）；C# 域自检 324 条全绿；`tsc --noEmit` 通过；`godot build` 0 错误。

**为什么没动存档版本号**：`focusTargetId`／`damageCount` 是 TS 侧 `WorldCombatState` 早已定义、Godot 侧此前漏写的两个字段，
不是新结构；旧档缺这两项时反序列化为 `null`，恢复成「没锁定任何人、受击计数 0」——正是旧档应有的语义。
`SaveFormat` 保持不动，与 2026-11-03 那批（`combatClock`／`cooldowns`／`resourceRecovery` 加账不加版）同一口径。
若将来真正新增「旧档无法解释」的结构，才按 AGENTS.md 双侧加版并补升级链。

**复审后补的一条语义**：按下攻击走 `FocusSelected`（原版 `focusSelected`）——有选中目标就锁定，
否则解除锁定并把被控者的动作撤掉但不撤特效（`cancel(false)` = `cancel(clearEffects:false, clearTarget:true)`）。
运行时为此补了 `CombatRuntime.CancelAndClearTarget`；原有的 `CancelAttack` 是 `cancel(false,false)`（保留目标），
两者语义不同，不要混用。

## 本轮：队伍战斗剩余规则收尾（规格票 05）

差异组 3 的代码在 2026-11-03 那轮基本接完（PartyCombat／FrenzyAnimation／双持与狂气选择／collectMana），
这一轮补对拍并修掉一个真缺口：

- **伙伴击杀经验**（真缺口，已修）：`GrantDefeatExperience` 的战功判定原本只认
  `killerId == PlayerCombatId`，而原版 `earnsExperience` 就是 `partySide(casterId)`——
  主角一方（任意成员及其召唤物，含多层）打的都算。伙伴打死怪不升级、一场下来白打。
  现直接复用既有的 `PartySideOf`，不再另写一份判定。**这条在场景层，只有引擎内验证，没有对拍。**
- **对拍沉淀**：`tests/godot-party-combat.test.ts`
  （`partyCombatModifiers` ↔ `PartyCombat.PartyCombatModifiers` 15 例：六条装备口径、
  低血阈值 `floor(30%)` 临界两侧、0 与缺省不加、负值照加；`partyProcSucceeds` ↔
  `PartyProcSucceeds` 逐点：1..999、严格小于、阈值 0／1000 两端）与
  `tests/godot-frenzy-animation.test.ts`（`FrenzyAnimationMemory` 12 步：取值优先级、
  换装只改已记过的、移除后可重新起算、快照裸二元组形状）。

验证：`godot-party-combat` 2 用例、`godot-frenzy-animation` 1 用例全绿；C# 域自检 324 条全绿；
`tsc --noEmit` 通过；godot 工程 0 错误。

## 本轮：技能双侧接线（规格票 06）

技能的动作表、施放管道、反应系统与战斗运行时在更早的批次就已就位（54 个主动动作、
102 个时间轴事件、109 个结算单元）；这一轮确认两侧的**接线**都已到位并补上验收手段：

- **主角与伙伴**：`PlayerCastSkill`（技能页与快捷栏起手）→ `CombatController.RequestManualSkill`；
  被控者是伙伴时走他自己的技能配置与控制器。失败原因逐条给即时提示（缺武器／蓝不够／冷却／没目标）。
- **敌人**：`EnemyController` 按 battle.json 的绑定选技——先按 `!cooldowns && CanSelectSkill &&
  ReleaseAllowed`（血量释放条件 + 每场一次）筛可用，再按需站位过滤，取最后一个（原版
  `MONSTERAI_RunAIProc` 覆盖式取末项），`Request` 起手后失败的按原版回家。63 只怪带技能、
  34 门技能 id。
- **新增自检 `--skillplaycheck`**（配 `--map <有怪的图>` 与 `--class <职业>`）：把该职业每门
  主动技能走真实起手路径、只喂渲染帧推到动作结束。判据是「要么受理并跑完、要么以明确原因
  被拒」，**异常与卡死才算失败**。六职业实测各 9/9 受理、零失败，合计覆盖全部 54 门。
  技能按职业归属（`classes[].skills`），角色卡的职业只读，所以 `--class` 必须在建卡之前生效——
  这也是把它接进 `ResolveClassId` 而不是场景运行期改 `_classId` 的原因。

验证：六职业 `--skillplaycheck` 全通过（54 门主动技能实放零失败）；`--skillcheck` 数据统计不变；
C# 域自检 324 条全绿；godot 工程 0 错误。
