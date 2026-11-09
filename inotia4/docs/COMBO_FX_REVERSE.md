# 连打三模板特效：反汇编实锤记录（规格票 07）

2026-11-09。本文记录**已实锤**的二进制事实，与**尚未确定**的部分分开写，
避免把推断当结论。

对象：`inotia4/_apk/lib/armeabi-v7a/libgame.orig.so`（1,725,020 B，未 strip）
工具：系统 `py`（capstone 5 + pyelftools）+ `inotia4/tools/inotia_dat.py`

---

## 一、已实锤

### 1.1 关键函数地址（`.dynsym`，Thumb `st_value & ~1`）

| 符号 | 地址 | 大小 |
|---|---|---|
| `ACTDATA_GetActUnit` | `0x940c0` | 68 B |
| `CHAR_MakeDefaultAttack` | `0x9a000` | 280 B |
| `CHAR_Draw` | `0x9bbc0` | 2016 B |

### 1.2 `ACTDATA_GetActUnit` 的记录定位（反汇编确认）

```
0x940d0  adds  r0, #0x13        ; 字段区基址 = char + 0x13
0x940e6  bl    #0x77f72         ; MEM_ReadUint8（读全局记录大小）
0x940f0  add   r0, r4           ; + unit 序号
0x940f2  ldrb  r4, [r3]         ; r4 = 记录大小（全局表）
0x940f4  mla   r0, r4, r0, r6   ; 地址 = 记录区基址 + 记录大小 × (char@0x13 + 序号)
```

即：**ACTUNIT 记录 = `char+0x13` 起的索引 + 全局记录大小（21B）**，与
`data/survey_game_dat.txt` 的 `ACTUNITBASE 267 x 21B` 一致。

### 1.3 `CHAR_Draw` 不调用 `ACTDATA_GetActUnit`

扫 `.text` 全段 `bl` 目标 `0x940c0`，7 个调用点全在**非渲染**路径：

| 调用点 | 所在函数 |
|---|---|
| `0x79dde` | `MONSTERAI_RunAIProc` |
| `0x957d4` | `CHAR_ResetAttrFromActData` |
| `0x96582` | `CHAR_InitializeFromSkill` |
| `0x98188` | `CHAR_UpdateAttrFromActID` |
| `0x985fc` | `CHAR_CalculateStatusFromSkillDetail` |
| `0xa1972` | `CHAR_ProcessActionDirectByActTrans` |
| `0xa1cfe` | `CHAR_ProcessActionDirect` |

**结论**：绘制时读的是角色结构体里**已缓存好的字段**，不是现查 ACTUNIT。
所以特效槽要从 `CHAR_Draw` 直接访问的偏移里找。

### 1.4 `CHAR_Draw` 的结构体访问

```
0x9bbd0  ldr   r6, [r0, #0x24c]   ; r6 = 动画/帧状态子结构指针
0x9bbe4  ldrb  r3, [r6, #6]
0x9bbe6  ldrh  sl, [r6]           ; [r6+0]
0x9bbec  ldrsh r8, [r6, #4]       ; [r6+4]
0x9bf42  ldrsh r7, [r6, #2]       ; [r6+2]
0x9bf9a  ldrh  r3, [r6, #8]       ; [r6+8]
0x9bfba  ldrh  r3, [r6, #0xa]     ; [r6+0xa]
0x9bfe8  ldrsb r2, [r6, #6]
```

`[r6+8]` 与 `[r6+0xa]` 都是 **u16 位域**，按 `sbfx #4,#0xc`（高 12 位）+
`and #0xf`（低 4 位）拆分——是渲染坐标/帧位置，不是特效槽。

另有 `char+6`（`ldrb sb,[r0,#6]`）与 `char+0x258`（`ldrsb`）两处角色字段。

### 1.5 `CHAR_Draw` 的 `bl` 目标（含绘制与特效相关）

```
0x9bbf4 CHAR_FindAction      0x9bd1a SNASYS_DrawAnimationAsPaletteID(0x9bf28)
0x9bc10 CHAR_GetAnimationFrame 0x9bf58 MEM_ReadInt8
0x9bdae CHAR_GetFaceOffset   0x9bf60 MEM_ReadInt16
0x9bdbc SNASYS_GetSprite     0x9bf68 SNASYS_GetAnimation
0x9bdc4 SPR_Draw             0x9bf78 MEM_ReadUint8
0x9be28 CHAR_GetAttr         0x9c028 EFFECTLIST_RemoveNode
```

### 1.6 `ACTUNITBASE` 实际布局（从 `game.dat.orig.jpg` 解出）

21 B/条，267 条。按偏移拆（`@n` = 字节偏移）：

| 偏移 | 含义（已验证的观察） |
|---|---|
| `@0` | 单元类型（取值 0/1/2/3/4/5/8/10/11/15/16/17/18） |
| `@1` | **动作 id**（取值 0–5、9–13；**没有 6、7**） |
| `@2` | u16，帧数/时长一类 |
| `@4` | u16，段/部位 key（0、1、2、3、4、8、22、34、69、113…） |
| `@7` | u16，**动画/精灵 id**（437、439、441…严格递增） |
| `@9` | u16，紧接 `@7` 的下一个 id（438、440、442…） |
| `@11` | u16，0 或 10/12 |
| `@15` | u16，`0xff00`、`0x1b00`、`0x2700` 一类哨兵 |
| `@17` | u16，`0xffff` 或 `0x0100`/`0x1c00` 一类 |

`@7`/`@9` 与 `REUSE_FOR_MIGRATION.md` 记的「动画引用 @7/@9」**吻合**。

### 1.7 `ACTDATABASE` 布局（192 条 × 32 B）

`@0` = u16 动画 id，从 **1220** 起逐条 +1（`c4 04` → `c8 04` → …）。
这批 id 与 `wardrobe.json` 里 pose id 的量级（4067/4073…）同族。

---

## 二、尚未确定（原「假设」项仍未消除）

1. **「三模板 = actions 5/6/7」这个前提本身没被证实**：
   `ACTUNITBASE` 里动作 id 有 **5 但没有 6、7**。所以「模板 2/3」对应哪两个
   action id，需要先确定（可能是 9–13 里的某几个，或 6/7 在别处定义）。
2. **挥击特效槽的偏移仍未定位**：`CHAR_Draw` 里看到的 u16 位域是渲染坐标，
   不是特效 id。特效消费点更可能在 `EFFECTLIST_RemoveNode` 附近或
   `CHAR_DrawEx` 内部，需要继续追。
3. **「模板 2/3 人物动作缺动画」** 的缺口组（pose 4076–4084、长剑组）尚未导出：
   需要先按 `SNASYS_LoadAnimation` 的记录布局解 `i_player.dat` 的 988 段动画。

---

## 三、给后续会话的入口

```python
import sys; sys.path.insert(0, r'<repo>/inotia4/tools')
import inotia_dat as D
payload = D.load(r'<repo>/inotia4/_apk/assets/common/game_res/game.dat.orig.jpg')
units, usize, ucount = D.sub_table(payload, 'ACTUNITBASE')   # (records, 21, 267)
acts,  asize, acount = D.sub_table(payload, 'ACTDATABASE')   # (records, 32, 192)
```

反汇编（用系统 `py`，bundled Python 没 capstone）：

```python
from elftools.elf.elffile import ELFFile
import capstone
```
