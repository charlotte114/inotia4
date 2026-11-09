# 技能双侧接线验收记录（规格票 06）

票面验收三条，逐条给出**可复现**的运行方式与实测结果。

## 前置

```powershell
# Godot 可执行文件（本机）
$godot = "D:\Godot\Godot_v4.5.1-stable_mono_win64\Godot_v4.5.1-stable_mono_win64_console.exe"
```

## 1. 54 个主动技能全量冒烟（每技能实放一次不报错）

技能按职业归属，一次进程只跑一个职业（角色卡的 `ClassId` 只读，`--class` 必须建卡前生效）。
六个职业各 9 门，合计 54 门。

```powershell
foreach ($cls in @("dark-knight","assassin","warlock","priest","ranger","warrior")) {
  & $godot --path godot --headless -- --skillplaycheck --map training-dungeon-two --class $cls
}
```

判据（2026-11-09 收紧）：**每一门都必须被受理并跑完**。被拒（哪怕理由是 `no-target`）
说明这一门没验到，算失败——否则「9 门全被拒」也会打印通过。

实测（2026-11-09）：

```
职业 dark-knight：主动技能 9/54，受理并跑完 9，拒绝 0，失败 0 → 通过
职业 assassin  ：主动技能 9/54，受理并跑完 9，拒绝 0，失败 0 → 通过
职业 warlock   ：主动技能 9/54，受理并跑完 9，拒绝 0，失败 0 → 通过
职业 priest    ：主动技能 9/54，受理并跑完 9，拒绝 0，失败 0 → 通过
职业 ranger    ：主动技能 9/54，受理并跑完 9，拒绝 0，失败 0 → 通过
职业 warrior   ：主动技能 9/54，受理并跑完 9，拒绝 0，失败 0 → 通过
```

## 2. 抽样对拍

```powershell
node --test tests/godot-skill-cast-gate.test.ts
```

- `canSelectSkill`（端口优先、缺省看副手需求）↔ `CombatController.CanSelectSkill`，6 例。
- 既有对拍：`tests/godot-enemy-skills.test.ts`（敌人选技：取最后一个可用、每场一次的门、
  血量释放条件、要站位时先追近）、`tests/godot-skill-growth.test.ts`（技能成长）。

已知边界：真正的 `PlayerCombatPort.CanSelectSkill`（血量门槛、活动召唤、副手盾）两侧都没进对拍，
它由 `--skillplaycheck` 的实放覆盖——那条路径会经过真实端口。

## 3. 敌人会放技能的实战对局可复现

```powershell
& $godot --path godot --headless -- --enemycastcheck --map training-dungeon-two
```

逐只把带技能的怪召到主角身边（清场后单只、把有血量门槛的压到阈值以下），只喂渲染帧，
看它有没有真的进入出手态。

实测（2026-11-09）：`带技能敌人 12，放出技能 12，没放 0，失败 0`。

判据：技能**已受理并起手**即算放出——`IsCastingSkill && (Attacking || Approaching)`。
只看 `Attacking` 会把「技能已选中、正带着接近目标」的 `Approaching` 误判成没放
（正是原版 `request` 成功后的状态）。

## 4. 命中反应链

`--skillplaycheck` 只看「能不能放、放完不炸」，**不看命中与反应**。反应链的对拍在
既有文件里：`tests/godot-reaction-random.test.ts`、`tests/skill-reactions.test.ts`、
`tests/skill-reaction-runtime.test.ts`。

## 相关提交

- `c09969c` `--skillplaycheck` + `focusSelected` 接线（混合提交，已记）
- `624cd1b` 技能「能不能选」门槛对拍
- `2820999` `--enemycastcheck`
- `8543d64` 面板点击真生效 + 文档/常量修正（规范轴复审）
- 收紧 `--skillplaycheck` 判据（规格轴复审）
