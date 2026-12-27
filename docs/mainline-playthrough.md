# 主线连续走查，从新局到卡姆兰荒野

2026-12-27 用 Godot 4.5.1 mono 的无头模式连续跑了三次。默认职业黑暗骑士，从新局出发，完成森林伏击、路障、格里普顿伯爵、回营复命、首都会面、礼堂接任务、存档读档、训练场打怪拾取和制服交付。三次都经过 11 张不同的地图，并到达 `event-10` 结束。后续另用主角免伤模式走到哥布林监狱，详见下文。

## 怎么复跑

从仓库根目录执行，使用 .NET 9 SDK。把第二行的引擎路径换成本机安装位置。

```powershell
dotnet build godot/Inotia4.csproj
$engine = 'D:\Godot\Godot_v4.5.1-stable_mono_win64\Godot_v4.5.1-stable_mono_win64_console.exe'
$env:APPDATA = Join-Path $env:TEMP "inotia-route-$PID"
& $engine --headless --fixed-fps 60 --path godot -- --autoplay --playthroughcheck
```

在单独的 PowerShell 窗口运行，上面的应用数据目录只对这个窗口和它的子进程生效。核对退出码为 0 且末尾包含 `[playthrough] 通过`。只看到游戏启动或提前退出不算通过。普通步骤最多等待 30,000 个物理帧，免伤路线的剧情战斗最多允许 240,000 个物理帧，超时日志包含目标、地图、坐标及当前遭遇。引擎用固定的物理步长运行，暴击、闪避、掉落和复活次数仍会波动。

## 普通模式的三次结果

| 运行 | 物理步 | 伯爵战回退 | 击倒试验用精灵 | 训练场升级 | 交付 |
|---|---:|---:|---:|---|---|
| 1 | 23,949 | 3 次 | 8 只 | 1 → 2 级 | 扣除 5 个灵魂物质 |
| 2 | 20,459 | 2 次 | 6 只 | 1 → 2 级 | 扣除 5 个灵魂物质 |
| 3 | 27,605 | 0 次 | 11 只 | 1 → 2 级 | 扣除 5 个灵魂物质 |

- 从营地出发，经西、东两片森林过路障，进入洞口和深处，三次均打赢 `event-11`、`event-13` 和 `event-4`。击败伯爵后经洞口、森林返回营地，交付 `grafton-mission`。
- 向卓拉德复命后点“现在没事了。”，由 `event-411` 转入凯恩的房间。经礼堂、首都进入教会，见贝伦多后回礼堂找费罗赛普妮，完成 `cardinal-summons` 和 `meet-portia`。
- 在礼堂接到 `knight-uniform`，保存到独立临时目录的手动槽，用正式读档入口重建地图，确认任务仍进行中且灵魂物质为 0。随后走过地下训练场一层和二层，收集够 5 个后原路返回并交付，检查任务完成、扣除数量及后续剧情结束。

## 走查方法与边界

`godot/scripts/Debug/WorldScene.PlaythroughCheck.cs` 每个物理帧观察场景。移动使用与点击地面相同的寻路和移动速度，过门要求出口开启，靠近人物后走正式交互。战斗由自检选敌、请求普攻、释放初始技能和使用背包里的恢复物品。训练场优先处理靠近的敌人、安全时等待自然回血、走到掉落处拾取。走查没有添加物品、修改任务、跳转地图、直接杀怪或开启剧情战自动获胜。地图切换包括正常剧情安排的转场。

演出快放、自动翻页、选项和战败后的默认回退由程序操作。存档往返在同一进程内完成，未覆盖重启应用、触屏操作和后续章节。这里的结果不能替代通关测试。全剧本和任务条件的独立核查见 [主线审计](mainline-audit.md)。

## 修复和专项验证

1. 之前在伯爵战阵亡，检查点能恢复敌人，却遗失了剧情等待战斗结算的位置。现在保存检查点时同时保留该位置。前两次走查均在阵亡后自动回退并重新获胜、续播。另用 `--map room-of-resurrection-394abb48 --encounterplay event-359 --encounterphase --encounterretry` 覆盖复活室二阶段。这个专项会模拟死亡并清场，只验证恢复与后续结算。
2. 西部森林伏击原有三名士兵，却额外按地点登记又生成三名。现场计数从 6 降到 3，专项复测命令和原包依据见 [伏击人数核对](../inotia4/docs/CAT_129_EVENT_11.md)。改动没有迁移已保存的旧地点。
3. 训练场曾因直接穿过蚊群追精灵而阵亡。更换战斗顺序并等待自然回血后可继续，没有调整怪物伤害、掉率或任务条件。

## 开启主角免伤，继续到哥布林监狱

沿用上面的独立应用数据目录和引擎路径，执行以下命令。

```powershell
& $engine --path godot --headless --fixed-fps 20 -- --autoplay --playthroughcheck --rescuecheck --keepcheck
```

本次从新局经过 27 张地图，共 170,407 个物理步。主角免伤只在这条自检路线生效，敌人仍需逐个击倒，掉落仍需拾取。佣兵通过队伍接口招募，未验证招募界面。本次可核对任务衔接，无法判断正常难度下能否通关。

- 交付制服后招募佣兵、送推荐信、找到格鲁曼，击败 5 只狼和 8 名哨兵。任务 40 先由 `event-51` 接取，再触发 `event-52` 解救圣女，最后由 `event-53` 完成。本路线没有重开任务 40。
- 进入沙漠和哥布林洞穴，向厨师交付两种材料各 5 份，击败蜘蛛女王。修复前，开门演出把占位坐标当作玩家位置，落点被调整到出口，导致跳过任务 32。现在要求保留位置的当前地图演出从玩家实际位置和朝向开始。走查检查进监狱时 `event-29` 已触发且任务 32 已接取，再击倒看守、拾取钥匙、打开牢门。
- `event-32` 结束后任务 32 完成，任务 35、151 进行中。关闭免伤后保存并读回，检查地图、任务 35 和免伤状态。加 `--keepcheck` 时日志给出独立副本位置。另将副本放入全新应用数据目录的自动存档槽，启动新进程用 `--continue auto` 成功回到哥布林监狱一层。后续章节、任务 298 和 473 仍待连续走查。

## 从救援存档继续到矮人矿山

沿用上文的独立应用数据目录，在刚完成救援走查的窗口运行。下面的命令将最新的救援副本放进一个全新的测试目录，保留源文件。只在救出俘虏的进度使用 `--captaincheck`。

```powershell
$source = Get-ChildItem "$env:APPDATA/Godot/app_userdata/inoita4/playthrough/*/inotia4.story.v1.slot0.json" |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $source) { throw '找不到救援存档' }
$env:APPDATA = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$saves = New-Item -ItemType Directory -Force "$env:APPDATA/Godot/app_userdata/inoita4/saves"
Copy-Item -LiteralPath $source.FullName -Destination "$saves/inotia4.story.v1.auto.json"
& $engine --path godot --headless --fixed-fps 20 -- --continue auto --playthroughcheck --captaincheck --keepcheck
```

- 根据地二层的两条通道隔着墙。看到机关提示后折回一层，经仓库进入北侧，启动第一个开关完成任务 151。再经仓库和一层返回南侧，打开第二个开关，前往队长之屋。地图出口和墙体见 `public/content/maps/goblin-s-lair-2-49c1710f.json`，机关对应 `campaign.json` 的事件 35、36、38。
- 击败哥布林队长后，事件 42 完成任务 35、36。离开绿洲，经哈坎沙漠和卡姆兰荒野前往次元之门，找莱曼，再进村找尼罗妮蒂。向矮人警卫交付任务 44 时，任务 45 会直接变为可交付，下一步去村长家。
- 进入矿山地下二层和狼人巢穴，击败狼人头领后沿原路回村长家。事件 62 后回到矮人村，任务 46、47 已完成，48、50 可交付。关闭免伤后保存再读回，核对任务 48、矿山西区钥匙和所在地图。

本段经过 19 张不同地图（包括起点），共 146,741 个物理步。另用新进程正常速度读回副本，确认从矮人村继续。用固定帧率加速后立即退出时曾出现 MP3 音频对象未释放警告，正常速度复测未出现。任务 298、473 在跳地图模拟中仍有结算后重开的情况，尚未走到对应地点。

## 从矮人村经过西区矿山，返回卡姆兰

从上段保留的矮人村副本开始。把 `$source` 设为副本的完整路径，每段都创建独立目录，不覆盖游戏存档。

```powershell
function Invoke-StoryRoute([string]$source, [string]$route) {
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw '找不到续跑存档' }
    $env:APPDATA = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
    $saves = New-Item -ItemType Directory -Force "$env:APPDATA/Godot/app_userdata/inoita4/saves"
    Copy-Item -LiteralPath $source -Destination "$saves/inotia4.story.v1.auto.json"
    & $engine --path godot --headless --fixed-fps 20 -- --continue auto --playthroughcheck $route --keepcheck
    if ($LASTEXITCODE -ne 0) { throw '走查失败，请查看最后一项任务' }
}
Invoke-StoryRoute $source '--minecheck'
```

从矮人村到荒野洞穴经过 17 张地图，共 136,608 个物理步。西区开门前背包有两把钥匙，交付任务 50 消耗一把。事件 62 有直接发放，任务 50 接取也发放一把，见 `public/content/campaign.json`。此处检查交付前后数量差，不据此推断原版背包最终数量。

在西部二区捡到至少 5 个铜块、击倒粘液怪收集 10 个铅块后交给多普。经地下三、四层到达最底层，击败 5 只守护灵，将净化石带给沃特。回村领取魔法石、找尼罗妮蒂，前往次元之门遇伏后进入荒野洞穴。任务 48 至 57 完成，关闭免伤并读回任务 58 进行中的存档。批量收集掉落的步骤最多等待 120,000 个物理帧。

## 从洞穴突入军用仓库并返回

将 `$source` 换成上一段输出目录内的 `inotia4.story.v1.slot0.json`，在同一窗口执行 `Invoke-StoryRoute $source '--warehousecheck'`。本段经过洞穴、卡姆兰荒野、荒野东部三张地图，共 46,121 个物理步。

击倒毒刺仙人掌并捡够 10 滴油，回洞穴交给尼罗妮蒂。前往东部击退警卫，与路障、仓库草堆依次交互，点燃仓库后回洞穴触发事件 84。任务 58、59、61、62、63 完成，60「逃出卡姆兰」进行中，154「修复次元之门」可交付。关闭免伤后留下独立副本，新进程正常速度读档回到了洞穴。

首次收集到 8 滴油时，自动战斗追击同一目标直到超时。现在收集掉落时若连续 180 个物理帧没有打掉目标生命，走查角色会再靠近，超过 1,200 帧优先换目标。只影响走查操作，普通游戏的攻击距离、伤害和掉率保持原值。
