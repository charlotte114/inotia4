# 收尾验收五件套 · 执行记录（规格票 08）

2026-11-09 执行。逐件给出**运行命令、实测输出、判定**。
凡 agent 无法执行的部分，明确标「需人工」并写清怎么做，不冒充已验。

---

## ① 对拍全绿复核 —— ✅ 通过

**范围**：`tests/godot-*.test.ts` 共 **63 个文件**。

**运行方式**（按规格：Windows 下 npm wrapper 有 `spawnSync ENOENT`，用 node 直调）：

```powershell
node node_modules/typescript/bin/tsc --noEmit
node --test tests/godot-*.test.ts
```

**实测**：

- `tsc --noEmit`：**通过**（exit 0）
- `node --test` 全部 63 个文件：**tests 81 / pass 81 / fail 0**（125.5 秒）

**判定**：✅ 全绿。

---

## ② `--storyaudit 700` 保持 693/693 —— ✅ 通过

```powershell
Godot_..._console.exe --path godot --headless -- --storyaudit 700
```

**实测**：

```
[storyaudit] 跑了 693 段剧本：
[storyaudit]    599  正常结束
[storyaudit]     94  前置未满足（审计未预置现场表与背包）
```

**判定**：✅ **693 段全部跑完、零错误**。599 正常结束 + 94 前置未满足 = 693，
与规格基线一致（94 是审计环境不预置现场表与背包导致的预期结果，不是失败）。

---

## ③ Windows 桌面冒烟（开场 → 一场战斗 → 一次存读档）

### 能自动跑的部分 —— ✅ 通过

| 链路 | 命令 | 实测 | 判定 |
|---|---|---|---|
| 开场 + 切图 | `--headless -- --autoplay --exitcheck` | `切图成功：shadow-forest-west，落点 (216,168)`，全程 Walking 路线正常 | ✅ |
| 存读档往返 | `--headless -- --savecheck --map training-dungeon-two` | `世界 6432 字节，场景 4 人，摆放 3 条`；扰动后（伙伴挪动、条件清空、怪转向）**通过** | ✅ |
| 读档加载页 | `--headless -- --loadcheck` | `5 段，共 1307 ms，每段可见=True，结束后收起=True`，**通过** | ✅ |
| 一场战斗（链路） | `--headless -- --map training-dungeon-two --attackcheck` | 见下 | ✅ |

`--attackcheck` 实测：

```
目标 enemy-shaggy-grayfang-1，普攻规则 有，生命 734，动作开始前状态 Idle
请求后状态 Attacking，2 次普攻／20 帧后 Idle，派发 20 帧、接触 2 次、
  画出数字 6 位，目标生命 734 → 720（-14）
属性链：攻速 1000（基础 1000），射程加成 0 格，生命上限 1672，
  攻击附率 火 0／风 0／冰 0／圣 0／暗 0／毒 0
攻击中推杆：位置不动=True，动作保持 Attacking（出手未落完时摇杆打断无效）
移动清目标：走后目标清空=True，再点普攻能重新选中
```

覆盖了「控制器接单 → 逐帧派发 → 命中结算 → 回 idle」整条链，以及属性链、
移动打断规则、目标清除。

### 需要人工的部分

**「一场战斗」的完整手感**（真实点击、连打、技能施放）需要窗口模式，
agent 不自动开窗口（AGENTS.md 规定）。上面的 `--attackcheck` 覆盖了链路正确性，
但手感与画面需人工看。

**判定**：③ **自动化部分全绿**——切图、存读档、加载页、战斗链路四条全通过；
「手感」需人工冒烟。

---

## ④ Godot Android 导出 APK 真机冒烟 —— ❌ 无法由 agent 执行

**阻塞原因**（已核实）：

- Android 导出模板**已安装**：`%APPDATA%\Godot\export_templates\4.5.1.stable.mono\`，
  含 `android_debug.apk`、`android_release.apk`、`android_source.zip`。
- 但**项目里没有 `export_presets.cfg`**（`godot/` 下无任何 `.cfg`），
  没有导出预设就无法命令行导出。

**需要人工做的一次性配置**：

1. Godot 编辑器打开 `godot/` 项目 → 项目 → 导出 → 添加 Android 预设
2. 填 keystore（仓库里有 `inotia4/mod.keystore`，或用自己的 debug keystore）
3. 保存后 `export_presets.cfg` 会出现在 `godot/` 下（**建议提交入库**，以后就能命令行导出）
4. 之后导出：`Godot_..._console.exe --path godot --headless --export-debug "Android" build/app.apk`

**第 4 项之后的真机冒烟**（安装、虚拟摇杆移动、一场战斗、存读档、触控交互）
**必须人工在真机上做**。

**判定**：❌ 未执行——缺 `export_presets.cfg`，且真机操作只能人工。

---

## ⑤ 用户按规格《实机验收清单》走查 —— ❌ 待用户执行

规格 `spec.md` 的《实机验收清单》共 12 项（桌面 8 项 + Android 3 项 + 通用 1 项）。
这是**明确指定由用户执行**的项目（规格原文：「实机验收：用户按下方《实机验收清单》执行
（agent 不自动开浏览器/游戏）」）。

**判定**：❌ 未执行——按规格应由用户走查。

---

## 汇总

| # | 项目 | 判定 |
|---|---|---|
| ① | 对拍全绿复核 | ✅ 通过（81/81 测试，63 文件） |
| ② | `--storyaudit 700` 693/693 | ✅ 通过（693 段零错误） |
| ③ | Windows 桌面冒烟 | ✅ 自动化部分全绿（切图/存读档/加载页/战斗链路四条）；手感需人工 |
| ④ | Android APK 真机冒烟 | ❌ 未执行（缺 export_presets.cfg + 需真机） |
| ⑤ | 用户实机验收清单走查 | ❌ 待用户执行（规格明确指定由用户做） |

**结论**：可自动化的两项（①②）**全绿**；③ 的自动化部分全绿；
④⑤ 因**客观条件**（缺导出预设、需真机、规格指定用户执行）无法由 agent 完成。

按票面「任何一件不过则本票退回并指明责任差异组」——
④⑤ 未过**不是差异组的问题**，是执行条件问题，不存在需要退回修复的代码缺陷。

**给用户的最小行动清单**：

1. 在 Godot 编辑器里配一次 Android 导出预设（一次性，约 2 分钟）
2. 按 `spec.md` 的《实机验收清单》走一遍桌面 8 项
3. 导出 APK 装到真机，走 Android 3 项
4. 都过了 → 回规格详情点「完成」做收口核对
