# 剧情与任务创作

> **说明**：本文记录 `public/content/campaign.json` 的字段定义、校验口径与当前运行行为。内容形状与跨文件引用的校验器是 `godot/domain/Content/CampaignShape.cs`，规则消费入口在 `godot/domain/`；改内容后跑 `dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj` 校验。

修改 `public/content/campaign.json` 后跑域自测：`dotnet run --project godot/tests/Inotia4.Domain.Tests.csproj`。内容形状、跨文件引用与素材引用的校验都在那里；任务条件、剧情分支或演出行为有变化时，另跑对应的无头自检（清单见 `godot/ARCHITECTURE.md`）。

## 先定义任务与触发

任务 `id`、目标 `goals[].id`、事件 `id`、剧情名称和节点 `id` 都是存档和检查点里的恢复引用。调整对白或顺序时保留引用的一致性，新增内容使用新标识；改写任务标识、完成规则或恢复校验时，同时更新引用并增加存档格式号，见下文「版本与恢复」。`contentVersion` 是这份内容的创作版本号。

每个目标声明 `kind`、`target` 和 `quantity`：物品使用物品 ID；击杀使用敌人定义 ID；招募使用徽章物品 ID；对话和调查使用内容中的人物或目标 ID。各目标独立计数，物品目标随真实背包数量变化；数量下降可以使 ready 回到 active。

| 字段 | 游戏含义 |
|---|---|
| `availableWhen` | 开放条件；quest 的 accepted 表示已接取，completed 表示当前周期结算，settled 表示曾结算 |
| `completion: talk` | 接取后等待交付，不需要额外目标 |
| `completion: all` | 全部目标达成后等待交付 |
| `completion: story` | 由 `script-ready` 提交达成，随后交付 |
| `completion: internal` | 剧情内部进度，可由 `script-complete` 直接推进 |
| `hidden` | 保存任务状态，同时从任务日志和普通任务列表隐藏 |
| `repeat` | 每次接取开启新周期；每个周期独立记录目标及奖励 |
| `onAcceptItems` | 接取时交给玩家的物品 |
| `handoverItems` | 完成时交回物品；`quantity` 扣固定数量，`all-matching` 扣当前所有匹配物品 |
| `itemCompletion: equipped-item-shortcut` | 该任务采用有序目标的穿戴例外；通常物品任务按全部目标判断 |

`QuestBook.plan` 预备接取、交付或事实更新，`Session` 负责实际物品、经验及金币提交。接取物品和交回物品分别配置；奖励按主角职业选择，实际结算记录供完成窗口使用。体验版把任务奖励里的金币和敌人/宝箱掉落的金币统一按 10 倍发放；剧情里的 `money-give`、商店出售价格和 GM 加金币不受影响。

`events` 统一声明 `source`、`script`、`condition`、可选 `priority` 与 `repeat`。格式校验允许 start、map-entry、region、near、interaction、quest、inventory、choice、battle、event 十种来源；当前 593 条事件实际用到其中八种，interaction 和 inventory 都是 0。区域需要 `map` 和 `region`，省略 key 时按事件 ID 触发；交互可限定 `entity`，任务及物品可用 `key` 限定对象。一般事件成功后播放一次；`repeat` 允许新发生再次触发。

运行时由 `WorldScene.UpdateTriggers` 每物理帧按内容顺序遍历事件：先满足者先演，`priority` 目前只参与格式校验，尚未参与排序。`start` 只在新开游戏时由开场流程消费；`map-entry` 匹配当前地图；`battle` 当前只匹配 `defeat:<敌人>` 击杀待办；`region`、`near`、`quest`、`choice`、`event` 各有自己的占用或边沿判定；`interaction`、`inventory` 没有专门接线，当前内容也未使用。演出进行中不会起新剧本，`region`、`near`、`quest`、`choice`、`event` 候选取入待办，收尾后重新核对当前条件再补演。

条件可以使用 all、any、not 组合任务、事件、选择、标记和世界谓词。角色摆放 `condition`、事件 `condition`、任务 `availableWhen` 与出口 `exitRules[].condition` 共享这些规则。**角色摆放的 `condition` 是必填项**：常显写 `{"type":"always","value":true}`，漏写会在校验与构建阶段报错。区域触发保留条件表中的地图与矩形，包括覆盖进图落点和部分越界的有效区域。世界谓词包括 map、near-actor、near-entity、interaction 和 `region:<事件ID>`；对应资源和标记来源必须能够校验。

## 用稳定节点编排

节点分为三部分：`presentation` 负责表现，`commands` 改变游戏状态，`exit` 决定接着去哪里。状态需要在两句对白之间改变时，把它们放进两个节点。

```json
{
  "entry": "report",
  "nodes": [
    {
      "id": "report",
      "presentation": [{ "type": "dialogue", "actor": "darius", "speaker": "卓拉德", "text": "辛苦了。" }],
      "commands": [{ "type": "quest", "command": { "type": "complete", "quest": "grafton-mission" } }],
      "exit": { "type": "next", "target": { "script": "example-report", "node": "reward" } }
    },
    {
      "id": "reward",
      "presentation": [{ "type": "quest-popup", "kind": "complete", "quest": "grafton-mission" }],
      "commands": [],
      "exit": { "type": "end" }
    }
  ]
}
```

这个示例应作为 `scripts["example-report"]` 使用，并由已经 ready 的任务交付入口调用。第一节点的对白与表现收尾成功后，奖励和 reward 游标一起提交。窗口关闭失败时，恢复会重开窗口，奖励保留一次。

格式校验允许 next、branch、choice、call、waitEncounter、defer 和 end 七种出口；`StoryDirector` 当前只实现 next、branch、choice、waitEncounter 和 end，遇到 `call`、`defer` 或其他未实现类型会结束并返回「出口 X 还未实现」。branch 检查包含本节点命令结果的条件；choice 保存选择并进入对应节点；waitEncounter 把遭遇交给世界名册并挂起，胜负回填后走 outcomes 对应分支。运行时没有调用栈，只有连续节点跳转上限 `MaxNodeHops = 512`，超过时停止并报疑似自环。资源校验分别检查各分支的演员状态。

游戏命令实际支持 quest、flag、item-give、item-take、item-drop、money-give、money-take、world、party-join、party-leave、party-control、equip、unequip-destroy、health 和 mana。health/mana 使用 `member` 与 `value`，后者是整数或 full；equip 使用 `member`、物品定义 `item` 和装备 `slot`，由现有穿戴规则选择背包中的实例。主角成员名是 player，剧情成员实例名是 `story-<伙伴定义ID>`。`skill` 与 `map-visible` 目前直接记进跳过清单（`Skipped`，表示没执行，不是执行失败）；格式校验里还保留着 talk、interaction、choice、travel、encounter 这些旧命令形状，运行时执行器不处理它们，写进内容会作为未知命令跳过。`money-give`、`health`、`mana` 已有实现但当前内容没有使用；当前内容只用到其余受支持命令，`skill`、`map-visible` 也没有出现。

`world` 命令支持 17 种 kind：place、remove-character、actor-visibility、travel、remove-enemy、enemy-location、enemy-availability、actor-appearance、party-buff、exit、flag、choice、show、hide、remove、encounter、encounter-result。

同一节点的 `world` 命令在演出开始前执行，其余命令按声明顺序在演出结束后整批执行；所以先给装备再穿戴、先入队再切控都可以表达。整批命令先拍下任务簿、剧情世界、背包与会话的基线，任何一条真正失败（物品或金币不足、任务状态非法等）就整批回滚并保持原游标，不会留下半份状态。异步加载、对白、走位和弹窗在同步事务之外执行。

## 正式世界与电影舞台

演出 `stage.cast[].id` 是临时演员标识。需要永久改变某个角色时同时填写 `worldEntityId`，精确绑定世界实例；同一舞台一个世界实例只绑定一次。普通临时演员不参与正式世界保存。

地图人物的 `characterId` 表示稳定人物身份，`actor` 表示外观。任务的 `giverCharacterId`、`deliveryCharacterId`、目标的 `characterId` 和近身事件的 `nearCharacterId` 使用同一身份；不同人物可以共用素材。

地图实体和剧情摆放可以写 `authority` 标明来源：`registered` 是剧情位置登记，代表角色在本图的正式副本；`npc` 是普通任务 NPC；`story` 是演出临时实例；`static` 是地图自带对象。旧内容没写时，加载阶段按 ID 解码一次；运行期只读这个字段来决定位置登记是否接管地图副本，不再各处判断前缀。

电影 stage 可以任意跨图；正式访问与宝箱、泉水、库存保持原状态。真正转场使用 `world` 命令的 `travel` kind。`world` 命令可以放置、隐藏、显示、移除永久实例，以及改变出口状态；完整 kind 见上文。出口使用显式地图出口 ID，或 `storyExitId(map,exit)` 的稳定默认值。

`waitEncounter` 声明地图、敌人实例和 outcomes。等待会释放输入锁；每个敌人完成死亡结算之后才能走 won。存在 lost 时先播放该分支，仍全灭则进入原有败北恢复。遭遇 ID 在运行时加上剧情运行和节点身份，同一次结果回调只接受一次。恢复战后节点保留已经获得的经验和掉落。

任务接取、完成先提交状态，再显示任务面板；隐藏任务省略面板，同态重放跳过已结算操作。

事件594是费罗赛普妮介绍付费商店（小推车、旅行家礼盒、GEM）的演出。体验版不接入这条付费商店教学，该演出不发布。

临时场景物件使用 `world.place` 的 `scope: "visit"`，保留到离开当前地图。`mapFromStage` 从实际演出地图解析位置归属。`instant-message` 通过游戏提示条显示教学文字。

## 版本与恢复

会话快照（`SessionState`）保存职业、任务簿、金币、游戏时间、背包、主角战斗角色、技能配置、队伍、商店与宝箱／泉水／场景物件访问记录、地面掉落与保底、恢复物品、任务物品生成、战斗时钟与冷却等战斗资源，以及剧情世界（`StoryWorld`）、事件状态（`StoryEvents`）、稳定游标（`StoryCursor`）和剧情运行表（`Runtime`）。剧情运行表保存 `Runs`、`CompletedEvents` 与 `Sequence`；稳定游标保存 `Script`、`Node`、`EventId` 与 `EncounterId`，用于恢复演到一半的剧本和等待中的遭遇。世界视图（`WorldSnapshotState`）另存地点、战斗条件、仇恨、队伍、敌人、焦点目标、伤害计数、生成实体、场景快照和持续音频（`StoryAudioSaved`）；恢复同图直接还原，跨图重建时沿用生成结果。

正式世界可以随时把这份快照写进存档槽，读档时再灌回一个新会话。存档用的就是这份快照加世界视图，所以读档和「返回检查点」走同一条校验路径：`Session.RestoreState` 逐项验背包、技能、任务、队伍和奖励记录，内容对不上就停在读档阶段，不让半份状态进世界。存档里的舞台检查点（`SceneSnapshotSaved`）只保存地图与演员列表，每条演员记录保留位置、朝向、显隐、`stageHidden`、跟随、`removed`、`flip`、动作 `clip` 与播放进度、`unpositioned`、`alpha` 以及身份和绑定 ID，不保存可重建的演员外观，也没有镜头字段；读档恢复舞台时按世界角色、队伍装备和剧情外观覆盖重新解析。

发版前跑全量校验：`--validatecontent`（入口与耗时见 `godot/ARCHITECTURE.md`）。它一次过完内容形状、跨文件引用、416 张地图的关系校验，以及剧情的引用与演出两层（693 段剧本按出口走一遍，含落位与走位）。

任务、目标、奖励和恢复引用都随存档一起保存。改变存档结构、内容引用或校验口径时，把 `SAVE_FORMAT` 加一，并在升级链里补上迁移和旧档用例（Godot 侧在 `godot/domain/` 的存档类里，配套用例在 `godot/tests`）。当前 `SAVE_FORMAT = 45`，升级链覆盖 44～33；升级链覆盖的旧格式正常读取，不在可读范围的槽显示 EMPTY，下一次保存覆盖。当前格式损坏或引用校验失败时显示不可读取。`campaign.contentVersion` 是创作版本信息，不能代替存档格式校验。
