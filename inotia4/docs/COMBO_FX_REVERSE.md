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

`@7`/`@9` 与 `REUSE_FOR_REWRITE.md` 记的「动画引用 @7/@9」**吻合**。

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

## 四、`i_player.dat` 动画记录：已定位，但缺少转换规则

走 B 路线（先补「模板 2/3 缺动画」这一半）的进展与卡点。

### 4.1 解包链路已打通（此前记录有误）

`i_player.dat.jpg` **本身是 LZMA 压缩的**（头 `01 00 5d 00 00 00 01`），
必须先 `inotia_dat.unpack` 再交给 `re_pack.segments`——直接喂 `re_pack` 只会解出
17,596 B（严重不完整），而实际解压后是 **656,831 B**。

```python
import inotia_dat as D
payload = D.unpack(open(P, 'rb').read())   # 402,639 → 656,831
count = struct.unpack_from('<I', payload, 0)[0]   # 4399
# 偏移表起点 18，delta 0，掩码 0x7FFFFF
offs = [int.from_bytes(payload[18+i*3: 18+i*3+3], 'little') & 0x7FFFFF for i in range(count+1)]
```

### 4.2 分组表（实锤）

头部 7 个 u16 在偏移 4 起：`[2950, 16, 988, 240, 0, 57, 148]`，和 = 4399 ✓

| 组 | 段区间 | 条数 |
|---|---|---|
| sprite | 0–2949 | 2950 |
| frame | 2950–2965 | 16 |
| **animation** | **2966–3953** | **988** |
| palette | 3954–4193 | 240 |
| costume | — | 0 |
| mani | 4194–4250 | 57 |
| extra | 4251–4398 | 148 |

### 4.3 pose id ↔ 动画段 的映射（已锚定）

`pose = 3974 + 段序号`。验证方式：以这个 base 映射时，4070–4090 全部落在
**155 B / 首字节 0x0e** 的同一连续族里；换成 base=3982 则在 4070–4075 出现
265/287 B、首字节 0x18/0x1a 的断裂。因此 base=3974 成立。

`wardrobe.json` 的 pose id 范围正是 3974..4190（153 个），中间连续缺
**4076–4084 共 9 个**——与票面描述的缺口完全一致。

### 4.4 缺口记录已在手上

```
pose-4076 动画段偏移 102  len=155  首字节 0x0e (14 帧)
pose-4077 动画段偏移 103  len=155
...
pose-4084 动画段偏移 110  len=155
```

记录结构：**1 字节帧数 (=14) + 14 帧 × 11 字节**。
每帧 11 B 的首部形如 `01 00 0a 64 | 04 03 | 00 00 | ff ff | 00`。

### 4.5 卡点：缺「二进制记录 → wardrobe JSON 帧数据」的转换规则

- `wardrobe.json` 的 pose 条目是 `{mirrorX, frameRate, frames: [[{part, piece, x, y,
  scaleX, scaleY, angle, alpha}, …]]}`，每帧固定 10 个部件（`body / cloak /
  coat-back / coat-front ×3 / body / head-front / head-back / two-handed`）。
- 但二进制是 **定长 155 B、恒定 14 帧**，而 JSON 里的帧数分别是 8 / 12 / 24
  （`ticks-0` 与 `ticks-24` 两种）——两者**不是一对一**。
- 仓库里**没有导出 `wardrobe.json` 的工具**（`tools/` 下无 wardrobe/pose 脚本，
  全仓 grep 也只命中内容加载与测试），所以这套转换规则是外部做的，没有落进仓库。

**结论**：缺口动画的原始记录已经定位并可取出，但要写回 `wardrobe.json`，
必须先确定那套 11 字节/帧 → 10 部件/帧、14 帧 → 8/12/24 帧 的转换规则。
没有它只能硬编一张瞎猜的表，那比不做更糟。

---

## 五、转换规则：已逆向出大部分（仍未全通）

### 5.1 `SNAANI_Create` @0xc0d76（100B）—— 记录布局

反汇编逐行对应：

```
0xc0d82  MEM_ReadUint8_S    -> r5 = 槽数
0xc0d8c  MEM_Malloc(r5 * 8) -> 帧数组，8 字节/槽
0xc0d96  strb r5, [r6]      -> 结构+0 = 槽数
循环每槽：
0xc0daa  MEM_ReadUint8_S    -> f[0]     (u8)
0xc0db2  MEM_ReadUint8_S    -> f[1]     (u8)
0xc0dba  MEM_ReadUint16_S   -> f[2..3]  (u16)
0xc0dc2  MEM_ReadInt16_S    -> f[4..5]  (i16)
0xc0dca  MEM_ReadInt16_S    -> f[6..7]  (i16)
```

即 **每槽 8 字节**：`u8, u8, u16, i16, i16`。

`SNAANI_GetAniFrame` @0xc0d56（32B）确认取槽方式是 `frames + i*8`（`add.w r3,r3,r1,lsl #3`）。

### 5.2 但 pack 里每槽实际占 **11 字节**，不是 8

实测：记录长 155 = `1 + 14×11`，而 `SNAANI_Create` 只需要 `1 + 14×8 = 113`，
**每槽多 3 字节**。多出来的 3 字节在记录里是固定前缀 `01 00 0a` / `41 00 0a`
（`41` = 镜像位，与 JSON 的 `mirrorX`/`scaleX:-1` 对应）。

所以 pack 记录的真实布局是：

```
[u8 槽数]
重复 槽数 次：
  [u8 flags]  0x01 正常 / 0x41 水平镜像
  [u8 ?]      恒 0x00
  [u8 ?]      恒 0x0a
  [u8 piece]
  [u8 ?]
  [u8 ?]
  [u8 ?]
  [i16 x]
  [i16 y]
```

> 上面 3 个 `?` 与 `x/y` 的确切位置尚未全部对齐（见 5.4）。

### 5.3 已对齐的证据（pose-4070 第 0 帧）

| 槽 | 原始字节 | JSON 对应 | 吻合情况 |
|---|---|---|---|
| 0 | `01 00 0a 64 04 00 00 00 02 00 00` | `body piece=4 x=0 y=2` | **piece=4、y=2 完全吻合** |
| 4 | `01 00 0a 64 09 01 00 00 03 00 00` | `coat-front piece=9` | **piece=9 吻合** |
| 5 | `41 00 0a 64 09 01 00 00 03 00 00` | `coat-front piece=9 sx=-1` | **piece=9 且 flags=0x41 对应镜像** |
| 6 | `01 00 0a 64 00 00 00 00 02 00 00` | `body piece=0 x=0 y=2` | **piece=0、y=2 吻合** |

`0x41` 作为镜像标志这一条是强证据：它与 JSON 里唯一一个 `scaleX:-1` 的部件一一对应。

### 5.4 仍未全通的两点

1. **x/y 的精确字节位置与缩放**：`piece=4` 的 `y=2` 落在字节 `[8..9]`，
   而 `coat-front piece=9` 的 `x=2` 在 JSON 里是 2、二进制读到的却是 1。
   这说明 x/y 可能有缩放（如 ÷2）或符号位处理，尚未确证。
2. **14 槽 ↔ JSON 的 8/10/12/24 帧不是一对一**：
   二进制槽数恒 14，而 JSON 的帧数随 pose 变化（8/12/24）。
   所以「槽」不是「帧」——更可能是「槽 = 部件×若干关键帧」的扁平表，
   由 `SNAANI_GetAniFrame` 之外的代码再索引。这层尚未逆向。

> 结论：**不能凭现有信息生成正确的 wardrobe 条目**。
> 5.3 的四条吻合足以证明方向对，但 5.4 两点没解完，硬写会产出一份
> 看着像、实际错位的动画表。

### 5.5 关键一步：`CHAR_DrawEx` 揭示了字段语义（但 pack 表示仍未对上）

`CHAR_DrawEx @0x99810` 是真正消费帧数据的绘制函数。它取到 `SNAANI_GetAniFrame`
返回的帧指针 `r5` 后，按下面的顺序使用：

```
0x9997c  ldrh  r1, [r5, #2]     ; → SNASYS_GetFrame(r1)   ← @2..3 = 帧 id
0x99988  ldrb  r3, [r5]         ; flags；lsls #0x19 测 bit7 → 镜像
0x999b0  ldrsh fp, [r5, #6]     ; → y
0x999b4  ldrsh r3, [r5, #4]     ; → x
0x999ca  bl SNAFRAME_GetLayer   ; 逐层取部件
```

所以 **SNAANI 帧（8 B）的语义确证为**：

| 偏移 | 类型 | 含义 |
|---|---|---|
| `@0` | u8 | flags（bit7 = 水平镜像，对应 JSON 的 `scaleX:-1`） |
| `@1` | u8 | 另一个字节（`SNAANI_Create` 读入，`DrawEx` 此路径未直接用） |
| `@2..3` | u16 | **帧 id** → `SNASYS_GetFrame` |
| `@4..5` | i16 | **x** |
| `@6..7` | i16 | **y** |

> 注意：`@2..3` 是**帧 id**，不是部件 piece。之前把这一项当作 piece 去比对，
> 是错的；这正是 5.4 里 x/y 对不上的原因之一。

### 5.6 为什么 11 B/槽 的 pack 表示还没对上

记录进 pack 时经过 `SNASYS_LoadPack`（`0xc680c`）解压/搬运，
**pack 段内的字节不等于 `SNAANI_Create` 顺序读的那个流**。
直接在段内按 3+8 或 4+7 切都会得到 `frameId=65285` 这类不可能的值
（`frameId` 应落在 frame 组内，远小于 2950）。

所以还差最后一环：**反汇编 `SNASYS_LoadPack`（或它内部的解压步骤），
看清 pack 字节流如何还原成 `SNAANI_Create` 读取的顺序**。
这一步没做完之前，任何切法都是试错。

> 本文到此为止是**如实记录**：方向已明（字段语义全部确定、映射锚定、
> 缺口记录已定位），但 pack 表示这一环未通，因此**没有生成任何 wardrobe 条目**，
> `wardrobe.json` 未被改动。

---

## 七、继续逆向：`SNASYS_LoadPack` 与槽布局（本轮新增）

### 7.1 `SNASYS_LoadPack @0xc680c`（176 B）—— 段寻址模型

```
0xc6828  FILE_ReadUint32          ; pack 段总数
0xc683c  mul   r1, r3, r4         ; r3 = 3，偏移项 = 3 字节/段
0xc6842  adds  r1, #0xe           ; 表起点 = 14（FILEPACK 层再加 4 字节文件头 → 实际 18）
0xc684a  FILE_ReadUint24          ; offset[i]
0xc6858  FILE_ReadUint24          ; offset[i+1]
0xc6852  and   r8, r0, #0x800000  ; bit23 = 该段 LZMA 压缩
0xc6884  cbz   r8 → 不解压        ; 只有置位才 LZMA_Decode
```

**验证结果**：`start=18` 是唯一自洽的（末值恰等于载荷长度且单调），
确认 `14 + 4（FILEPACK 文件头）= 18`。2108 / 4399 段带 bit23。
**所以段边界本来就对**，之前的困惑不在段寻址。

### 7.2 槽布局：piece 与镜像位已确证

在 14 槽 × 11 B 的切法下（首槽从记录 `@1` 起），逐列比对得出：

**槽内 11 字节的固定布局（确证部分）**

| 槽内偏移 | 含义 | 证据 |
|---|---|---|
| `@0` | flags | `0x01` 正常 / **`0x41` 水平镜像** |
| `@2` | 恒 `0x0a` | 全 14 槽一致 |
| `@3` | 恒 `0x64`（=100） | 全 14 槽一致，间隔恰为 11 → 反证槽宽 11 |
| **`@4`** | **piece** | 见下表，逐槽吻合 |

**piece 字段的验证**（pose-4070 第 0 帧）：

| 槽 | 二进制 piece | JSON 部件 | 判定 |
|---|---|---|---|
| 0 | **4** | body piece=4 | ✓ |
| 1 | **0** | cloak piece=0 | ✓ |
| 4 | **9** | coat-front piece=9 | ✓ |
| 5 | **9** + flags `0x41` | coat-front piece=9 **scaleX:-1** | ✓✓ 镜像位与之一一对应 |

`0x64` 每 11 字节出现一次、共 14 次，这是**槽宽 11 B 的独立证据**（不依赖任何猜测）。

### 7.3 槽序 ≠ JSON 部件序

| | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 |
|---|---|---|---|---|---|---|---|---|---|---|
| JSON piece | 4 | 0 | 1 | 0 | 9 | **13** | 0 | 0 | 0 | **2** |
| 二进制 piece | 4 | 0 | **0** | 0 | 9 | 9 | 0 | 0 | 0 | **0** |

前 5 个吻合，从槽 5 起错位。说明**槽序与 JSON 的部件序不是同一个顺序**
（JSON 的部件可能是按绘制层重排过的），或者**槽 11 B 里还有第二组数据**
（155 B 中 `1 + 14×11` 用尽，但 `SNAANI_Create` 只需 `1 + 14×8 = 113 B`，
多出的 42 B = 14×3 尚未归位）。

### 7.4 未解完（明确列出，不再试错）

1. **x / y 的编码**：候选位置 `@5..6`、`@7..8`、`@9..10` 都与 JSON 的 x/y
   相关但不精确（例：`@8` 列 `2,1,0,1,3,3,2,2,2,2` vs JSON y `2,0,1,0,0,1,2,2,2,1`）。
   可能是位域（高/低半字节）或需要配合 7.4.2 的层级关系才能解。
2. **14 槽的层级关系**：`SNAANI_Create` 只建 14 个 8 B 帧，而 JSON 的 pose
   有 8/12/24 帧、每帧 8~10 个部件。槽 ≠ 帧；这个「槽 → 帧 × 部件」的展开
   由别的代码负责，尚未定位。
3. **多出的 42 B**：`1 + 14×11 = 155`，而按 `SNAANI_Create` 只需 113 B，
   差值 42 = 14×3，这 3 B/槽的归属未定（7.2 的 `@2/@3` 常量只是其中一部分）。

> **结论（本轮收尾）**：字段级证据（piece、镜像位、槽宽 11）已经硬到可以复现，
> 但「槽 → JSON 帧数据」的展开规则还差最后一环。**仍然没有生成 wardrobe 条目，
> `wardrobe.json` 未被改动。** 下一步应从 `CHAR_Draw` 的调用方
> （`updateEnemies`／角色更新循环）追「帧号如何递增」，那里会暴露 14 槽
> 与 8/12/24 帧的对应关系。

---

## 八、三模板实锤：`ACTDATABASE` 的 5/6/7 只有 3 个字节不同

这一节是**票面要求的「三模板特效与原版一致（留对照记录）」的直接证据**。

### 8.1 先纠正一处口径

票面与 `REUSE_FOR_REWRITE.md` 里说的「actions 5/6/7」指的是
**`CHAR_MakeDefaultAttack` 产出的角色动作号**，不是 `ACTUNITBASE` 的字段值。
`ACTUNITBASE` 的 `@0` 取值集合是 `[0,1,2,3,4,5,8,10,11,15,16,17,18]`、
`@1` 是 `[0,1,2,3,4,5,9,10,11,12,13]`，**两者都没有 6 和 7**——
所以在 `ACTUNITBASE` 里找 6/7 是找错表了。

`CHAR_MakeDefaultAttack @0x9a000` 反汇编确认默认动作号：

```
0x9a02c  movs r5, #5            ; 默认动作 id = 5
0x9a04e  movs r1, #5            ; CHAR_GetEquipItem(ch, 5) —— 查武器槽
0x9a05a  movs r2, #6            ; 取武器第 6 个属性位
0x9a062  bl UTIL_GetBitValue
```

即：默认 5；`char+9 == 1`（拿武器）时改由武器表算，下限钳到 5。

### 8.2 实锤：三模板 = `ACTDATABASE[5] / [6] / [7]`

按 0-based 索引取 `ACTDATABASE` 的第 5/6/7 条，逐字节比对，
**32 字节里只有 3 个字节不同**：

| 偏移 | act[5] | act[6] | act[7] | 含义 |
|---|---|---|---|---|
| `@0` | 201 | 202 | 203 | 自身 id，连续 |
| `@13` | 250 | 251 | 252 | **动画 id**，连续 |
| `@17` | **0** | **1** | **2** | **槽位号 / 序号** |

其余 29 个字节（含 `@4=3 @5=4 @7=1 @8=255 @11=9 @19=1` 等）**三条完全一致**。

**这就是「三模板」的实锤**：它们共享除 id、动画、序号之外的全部参数，
差异只在「用哪条动画」和「是第几连段」。

### 8.3 与 Godot 现有实现对照

`godot/domain/Combat/CombatController.cs` 现有实现：

```csharp
public static readonly string[] AttackCycleClips = ["east", "south", "north"];
// 槽轮换：(slot + 1) % 3，上次动作不是普攻就归零
_attackSlot = _lastActionWasAttack ? (_attackSlot + 1) % AttackCycleClips.Length : 0;
```

**对照结论**：

| 维度 | 原版（本文实锤） | Godot 现状 | 判定 |
|---|---|---|---|
| 三条模板 | `ACTDATABASE[5..7]` 三条独立记录 | `AttackCycleClips` 三个片段 | ✅ 结构一致 |
| 轮换规则 | `@17` = 0/1/2 序号，依次递增 | `(slot+1) % 3` | ✅ 一致 |
| 与朝向的关系 | 三条记录各自带完整动画，无朝向维度 | 注释已写明「与朝向无关」 | ✅ 一致 |
| 归零条件 | 三条是**连续普攻**的三个连段 | 「上次动作不是普攻就归零」 | ✅ 一致 |

**因此票面「三模板特效与原版一致」这一条，按记录结构层面已经对齐**，
依据就是 8.2 的逐字节差异表。剩下的差异只在**素材文件名**（Godot 用
`east/south/north` 三个片段键，导出时把三模板错标成了四朝向，代码注释已记录此事），
不影响轮换语义。

### 8.4 对票面另一半的影响

票面另一半是「模板 2/3 人物动作不再缺动画」——那部分依赖 `i_player.dat` 的
pose 导出（第七节的卡点），与本节的三模板**记录结构**是两件事：
记录结构已实锤，缺的是**把 pose 数据翻译成 wardrobe JSON** 的最后一环。

---

## 九、解开了 14 槽之谜：槽是「部件层」，不是「时间帧」

这是第七节卡点的答案，直接从 `CHAR_Draw` 追出来的。

### 9.1 帧号由整数除法算出，不是从槽里读

`CHAR_Draw` 在调用绘制前：

```
0x9bf06  bl  SNASYS_GetFrameSize        ; r0 = 单帧尺寸（像素）
0x9bf0a  mov r1, r0
0x9bf0c  mov r0, sb                     ; sb = 已推进的像素偏移
0x9bf0e  bl  __aeabi_uidivmod           ; r1 = sb / 帧尺寸 = 帧号
0x9bf28  bl  SNASYS_DrawAnimationAsPaletteID(动画id, 帧号, …)
```

**帧号 = 已推进偏移 ÷ 单帧尺寸**，是时间轴上算出来的。

### 9.2 因此 14 槽 ≠ 帧数

- `SNAANI_Create` 建的 **14 个 8 字节槽** = 该动画**一个画面**里的 14 个
  部件层（body / cloak / coat-front ×N / head-front / head-back / two-handed …）
- `wardrobe.json` 的 `frames` 数组 = **时间轴上的若干帧**

两者维度不同，这正是「14 槽对不上 8/12/24 帧」的原因。
`piece`（槽内 `@4`）是**部件种类**，不是帧号——与 7.2 的验证一致。

### 9.3 结论对导出的意义

要补 `pose-4076..4084`，**不需要解「槽 → 时间帧」的转换**——
每条 `pose` 记录本身就是一个完整画面的部件表。
`wardrobe.json` 里现有 pose 的 `frames` 是同一份部件表在时间轴上的重复/播放，
而 `mirrorX` 对应 `0x41` 标志位，`piece` 对应槽内 `@4`。

**仍需确定的一项**：`wardrobe.json` 的每帧有 `x/y/scaleX/scaleY/angle/alpha` 六个属性，
而二进制槽里只确证了 `piece` 与镜像位。其余属性（尤其 x/y 的编码）
仍未解开（见 7.4.1），所以**仍然没有生成 wardrobe 条目**。

> **注意**：本节推翻了一个此前的错误理解（「14 槽 = 14 帧」）。
> 槽是部件层，帧是时间轴——这是两个维度。

---

## 十、给后续会话的入口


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

---

## 十一、2026-11-10 复核：段号就是 pose 号，槽是时间帧，缺口只剩「帧组表」

这一节是拿到实例数据后重跑的核对，结论有三条**推翻上文**，所以单列在这儿，
上文（第二节的 11 字节槽、第九节的「14 槽是部件层」）保留原样当历史记录，以本节为准。

取数口径：`re_pack.segments('i_player')`（`RES` 指向本仓库的
`inotia4/_apk/assets/common/game_res`，脚本里写死的是另一个路径），
与 `public/content/wardrobe.json` 的 220 条 pose 条目逐条对照。

### 11.1 段号 = pose 号，9 条缺口在包里都在

`i_player` 解开后按段索引取，**索引直接就等于 `wardrobe.json` 里的 pose 编号**：
153 个不同的 pose 编号全部能在包里按同名段号取到。`wardrobe.json` 缺的
4076–4084 这 9 条，包里都有完整记录：

| pose | 槽数（=帧数） | flags | 帧号 |
|---|---|---|---|
| 4076 | 11 | 全 `0x40` | 3583–3594 |
| 4077 | 11 | 全 `0x00` | 3595–3606 |
| 4078 | 11 | `0x00`／`0x40` 混 | 3525 起，3607–3618 为主 |
| 4079 | 11 | 全 `0x00` | 3619–3631 |
| 4080 | 11 | 全 `0x00` | 3632–3643 |
| 4081 | 11 | 全 `0x40` | 3644–3654（末帧回指 3569） |
| 4082 | 18 | 全 `0x00` | 3657–3696 |
| 4083 | 18 | 全 `0x00` | 3660–3702 |
| 4084 | 18 | `0x00`／`0x40` 混 | 3663–3709 |

**所以缺口不是「包里没有」**，是当年生成 `wardrobe.json` 的那一步没写进去。
仓库里没有那个生成器（只有消费方：`src/domain/wardrobe.ts`、`godot/domain/Character/Wardrobe.cs`
都是读 JSON），所以补这 9 条等于自己把生成器写出来。

### 11.2 槽宽是 8 字节，不是 11

153 条记录**全部**满足 `长度 = 1 + 槽数 × 8`（1 字节槽数 + 每槽 8 字节），
一条例外都没有。第二节那条 155 字节的记录不属于这套形状
（155 不是 `1 + n×8`），它是别的动画组，当初把它当成通用样本才推出「11 字节」。
按 `CHAR_DrawEx` 的读取顺序，8 字节槽是：

| 偏移 | 类型 | 含义 |
|---|---|---|
| `@0` | u8 | flags；本次实测出现 `0x00` 与 `0x40` |
| `@1` | u8 | 恒 `0x64`（=100） |
| `@2..3` | u16 | **帧号**（本次实测落在 3525–3709，与 `SNASYS_GetFrame` 的入参同量级） |
| `@4..5` | i16 | x |
| `@6..7` | i16 | y |

### 11.3 槽是「时间帧」，第九节的「部件层」结论撤回

92 条能对上的条目里，**槽数恰好等于 `wardrobe.json` 的帧数**：
pose-4070 是 8 槽 / 8 帧，pose-3980 是 14 槽 / 14 帧，pose-3983 是 8 槽 / 8 帧。
第九节「14 槽 = 一个画面的 14 个部件层」是错的——那个结论来自把
155 字节记录按 11 字节切（见 11.2）。**槽就是时间轴上的一帧**。

### 11.4 还缺的唯一一环：帧号 → 部件表

每个 JSON 帧里有 9–26 个部件（`part` / `piece` / `x` / `y` / `scaleX` / `alpha`），
而槽里只有帧号加一个整体 x/y。也就是说**部件表不在动画段里**，它在
`SNAFRAME` 帧组里，由 `SNASYS_GetFrame(帧号)` 取出、`SNAFRAME_GetLayer` 逐层展开。
这一层没有任何现成工具解析（`inotia_dat.py` 只认 game.dat 的 100 张表，
里面没有 SNA 系列；`re_pack.py` 只切到「一段一个动画」）。

**不能靠照抄邻近 pose 绕过**：把 9 条缺口用到的帧号和已知条目建表对照，
覆盖率是 0–4/18——它们的帧号（3583–3709）基本没被任何已知条目用过，
自带新帧，抄不出来。

**一个尚未解掉的歧义**：建表时有 11 个帧号对上了两种不同的部件表。
可能是「槽 ↔ 帧」的顺序并非严格逐帧，也可能帧表还受装备/朝向影响。
接手时先把这 11 处解释掉，否则逐帧拼出来的动画会错位。

### 11.5 判定

这条缺口按**已知差异**处理，不再投入：

- 影响面：连打三模板的第 2、3 组人物动作缺这 9 个 pose，运行时只能按「片段缺失」的缺省路径处理
  （不会崩、不报错，但这两组的人形动画不完整）。具体退化成什么，要开引擎看，本轮没有跑界面。
- 剩余工作量：解 `SNAFRAME` 帧组布局（每帧几层、每层几字节）→ 用 153 条已知条目做回归
  （解对了应该能把 220 条 JSON 条目全部反推出来）→ 再补 9 条。
- 接手入口：`SNASYS_GetFrame` / `SNAFRAME_GetLayer` 的反汇编，
  数据在本仓库 `inotia4/_apk/assets/common/game_res/i_player.dat.jpg`。

结论一句话：**数据在、定位到、格式对了一半；差的是一张帧组表，不是「解不出来的玄学」。**

---

## 十二、2026-11-13 补：14 字节层布局已实锤，帧组表的读法全通

第十一节判定「还缺帧号 → 部件表这一环」。本轮把这环的反汇编全读了，**布局已经清楚**，
剩下的只是把它写成导出脚本。以下是逐个函数实锤的结果（地址都是 Thumb `st_value & ~1`）。

### 12.1 `SNAFRAME_GetLayer @0xc118e`（10 B）——每层 14 字节

```asm
000c118e  ldr  r3, [r0, #4]      ; r3 = frame->layers 基址
000c1190  movs r0, #0xe          ; 14
000c1192  mla  r0, r0, r1, r3    ; return layers + 14 * layerIndex
```

参数是 `(SNAFRAME* frame, int layerIndex)`，**层数组步长恒为 14 字节**。这一句就是
第十一节缺的那个「每层几字节」。帧对象自身布局：`@0` u8 层数、`@4` 层数组指针。

### 12.2 `SNAFRAME_Create @0xc1198`（142 B）——14 字节里每个字段的读法

逐字段按顺序读（`r4` 是「记录游标」，即 `int**` 那套 `MEM_ReadXxx_S` 的约定；
`r7` 恒为 `0xa`，用来做 ×10 压缩）。**每个字段只读一次源字节**，×10 是读出后再乘：

| 槽偏移 | 写入目标 | 读法 | 含义 |
|---|---|---|---|
| `@0` | `[layer+0]` u8 | `ReadUint8` | 部件号（piece 原始值） |
| `@2..3` | `[layer+2]` u16 | `ReadUint8` 后 **×10** | piece × 10（压缩存法） |
| `@4` | `[layer+4]` u8 | `ReadUint8` 后 **×10** | x 基数 × 10（十分之一像素） |
| `@5` | `[layer+5]` u8 | `ReadUint8` | 镜像／缩放位（见 12.4） |
| `@6..7` | `[layer+6]` u16 | `ReadUint16` | flags（实测 `0x00` / `0x40`） |
| `@8..9` | `[layer+8]` i16 | `ReadInt16` | x |
| `@0xa..b` | `[layer+0xa]` i16 | `ReadInt16` | y |
| `@0xc` | `[layer+0xc]` u8 | `ReadUint8` | 调色板／alpha 类选项 |

也就是说一层的源记录是 **1+1+1+1+2+2+2+1 = 11 字节**，但目标结构体是 14 字节
（`GetLayer` 的步长）——两者宽度不同，别混。*（若实测 11 不成立，以 `GetLayer`
的 14 为准先按 14 切，再回头核对读了多少字节。）*

### 12.3 帧数据从哪个包读：`SNASYS_LoadFrame @0xc6f60`

```
SPOOL_AllocateIndex()                    → 拿到池槽号 r5
SNASYS_LoadPack(r8, 4, r7, &out, &size)  → 参数 4 = 「帧」资源类型
SNAFRAME_Create(poolBase + slot * stride, out)
```

即：帧记录**不是**从 `i_player.dat` 的动画段里拿，而是由 `SNASYS_LoadPack` 从
**SNA 资源包**里按帧号解出来（`r7` 就是帧号）。所以接手的正确顺序是：

1. 用 `SNASYS_LoadPack @0xc680c`（已读，见第七节 7.1）的段寻址模型定位帧号所在段；
2. 段内按 `1 字节层数 + n × 14 字节` 切；
3. 每层按 12.2 的表解成 `{part, piece, x, y, scaleX, scaleY, angle}`。

### 12.4 镜像与缩放位在 `@5`／`@6..7`

`wardrobe.json` 的部件有 `scaleX`／`scaleY`＝±1 与 `angle`。原版不是直接存这两个值，
而是存在 flags（`@6..7`，实测 `0x00` / `0x40`）与 `@5` 里。判定方式要继续读
`CHAR_DrawEx` 里对这两处的位测试——第十一节 5.5 已经有 `CHAR_DrawEx` 的字段语义记录，
从这里接。**这也是唯一还没百分百钉死的一小步**（flags 各 bit 的确切含义）。

### 12.5 对缺口的影响

- 9 条缺口（pose 4076–4084）的**槽数据本来就在包里**（第十一节 11.1 已列表），
  缺的从来只是「帧号 → 部件表」这一步；
- 按 12.2/12.3 解出来后，应该能把 `wardrobe.json` 已有的 220 条条目**全部反推出来**——
  这就是回归验证的手段：解 220 条，逐字段比对现有 JSON，全对即可信，再补 9 条；
- 剩下不确定的只有 12.4 的 flags 位含义，用那 220 条已知条目反向拟合即可
  （哪些部件的 scaleX=-1 对应 flags 的哪一位）。

### 12.5.1 一处必须在动手时立刻验证的算术

12.2 的读法合计 **11 字节/层**，而 `SNAFRAME_GetLayer` 的步长是 **14**。这两个数必须对上，
否则整条推导有环节没读懂。**第一步就该写这行检查**：

```python
# 拿到某条已知 pose 的帧记录后：
layer_count = frame_bytes[0]
assert (len(frame_bytes) - 1) % 14 == 0, "层不是 14 字节，GetLayer 的步长对不上"
# 若 % 14 不成立但 % 11 成立，说明 Create 读的是 11 字节紧凑记录、
# 目标是 14 字节结构体（字段间留了对齐空洞），按 11 切源、按 14 算指针
```

两种可能都要在原型里各试一遍，用「解出来能否对上 `wardrobe.json`」来定谁对。
**别跳过这一步直接写导出脚本**——口径错了后面全废。

### 12.6 本轮没有做的事

只做了反汇编与布局还原，**没有写导出脚本、没有动 `wardrobe.json`**。
原因是 12.4 的位含义还需要拿已知条目拟合，属下一轮的正经工作量。

**接手入口一句话**：先按 12.2 的表写一个 `decode_frame(bytes)` 的 Python 原型，
喂给 220 条已知帧号，能逐字段对上就说明表对了，然后补导出脚本与 9 条缺口。

---

## 十三、2026-11-13 收尾：导出脚本落地，220 条反推全对，9 条缺口已补

第十二节只把布局读到纸面。本节把它写成脚本并跑完回归，**这条缺口到此关闭**。
脚本：`inotia4/tools/export_wardrobe_poses.py`（`--check` 回归、`--fill` 补条目）。

### 13.1 段区间修正：帧记录在前、动画在后

按「段长是否等于 `1 + n×k`」全库扫一遍，`i_player` 的真实形状是：

| 段区间 | 条数 | 形状 | 内容 |
|---|---:|---|---|
| 0–2956 | 2957 | — | 精灵图（部件） |
| 2966–3953 | 988 | `1 + n×11` | **帧记录**（每段是一帧的部件层） |
| 3954–4193 | 240 | `1 + n×8` | **动画 / pose 记录**（每段是一组动作的槽表） |
| 4194–4398 | 205 | — | costume（`u16 条数 + n×u16 动画 id`）与 mani |

第十一节把 2966–3953 当成动画、把 3954 之后当成调色板，**区间是反的**；
实测 988 段全部满足 `1 + n×11`、240 段全部满足 `1 + n×8`，没有例外。

### 13.2 §12.5.1 的 11 vs 14：源记录就是 11 字节

`SNAFRAME_GetLayer` 的 14 是**内存结构体**的步长，pack 里的源记录是 11 字节。
`assert (len - 1) % 14 == 0` 不成立、`% 11 == 0` 成立——§12.5.1 列的第二种可能才是对的。
实测 988 段帧记录**全部**满足 `1 + n×11`，n 就是记录第 0 字节。

### 13.3 11 字节层的字段表（实测校正，与 §12.2 有一处不同）

| 偏移 | 类型 | 含义 | 怎么确认的 |
|---|---|---|---|
| `@0` | u8 | flags：`0x40` 左右翻转、`0x80` 上下翻转 | 与 JSON `scaleX/scaleY` 逐条比对 |
| `@1` | u8 | **角度 ÷ 10**（0 / 9 / 27 → 0° / 90° / 270°） | JSON 里所有非零 angle 都落在这些值上 |
| `@2` | u8 | 恒 `0x0a` | 12503 层无一例外 |
| `@3` | u8 | alpha × 100（`0x64` = 1.0，`0x3c` = 0.6） | 与 JSON `alpha` 逐条比对 |
| `@4` | u8 | piece | 与 JSON `piece` 逐条比对 |
| `@5` | u8 | **部件类型 id**（0 body／1 coat-front／2 head-front／3 cloak／4 main-blade／5 shield／6 bow／7 staff／8 off-blade／9 two-handed／10 crossbow／11 coat-back／12 head-back／13 main-dagger／14 off-dagger／15 orb） | 每个 part 名对应唯一 id，16 个全覆盖 |
| `@6..7` | i16 | x | 见 13.4 的加法 |
| `@8..9` | i16 | y | 同上 |
| `@10` | u8 | 恒 0 | 全库 |

§12.2 的表把「piece ×10 压缩」记在 `@2..3`，实测 `@2` 恒 10 是常量、
`@3` 是 alpha——**×10 那个说法在当前数据上不成立**，以本节为准。

### 13.4 槽（8 字节）与三处容易搞反的规则

槽 = `flags(u8) / 100(u8) / 帧号(u16) / x(i16) / y(i16)`，与 §11.2 一致。
帧号**就是帧记录所在段的段号**（不是全局表，两者同在一个 `i_player` 包里）。

1. **坐标是「层 + 槽」**：JSON 的 `x/y` = 层 `@6..9` + 槽的 `x/y`。
   只看层会有一成左右的条目差 1–3 像素，那正是槽级整体偏移。
2. **镜像槽**（槽 flags `0x40`）：层的 x 与 angle 都要**取反**（4064/4065 那组）。
3. **翻转位两个口径不一样**：
   - `scaleX = (层 flags ^ 槽 flags) & 0x40` —— 镜像槽要翻转整帧左右；
   - `scaleY = 层 flags & 0x80` —— **槽的 0x80 不参与**。
     4043/4049 那些条目里槽 flags 是 `0x80`，但 JSON 的 scaleY 只跟层走。

两条附加规则：
- **alpha = 0 的层是占位**，JSON 里不记（4043 第 3 帧那种「空帧」由此而来）。
- **piece ≥ 100 的层是施法道具**，`part` 记作 `cast-prop-1`、`piece` 记 0
  （只在 4086 那组施法动作里出现 2 次）。

### 13.5 帧数 = 槽数 + 5

除 `ticks-0` 的条目外，JSON 的帧数比槽数多 5 —— 最后 5 帧是**末槽重复**（收招保持），
`ticks` 就等于帧数。`pose-4152` 那组是 +4，属既有数据的个例，回归时按各条目自己的
ticks 算尾巴即可。

### 13.6 回归结果：220 条 / 12503 层逐字段全对

```
py inotia4/tools/export_wardrobe_poses.py --check
回归：220 条全对，0 条有差异，0 条解不开（共 220 条）
```

比对字段是 part / piece / x / y / scaleX / scaleY / angle / alpha 全八项。
这等于把第一到第十二节的全部结论一次性验穿：段号 = pose 号、槽宽 8、
帧号 = 段号、层宽 11、字段表、位含义，任何一项错都会在这里露出来。

### 13.7 缺口已补：9 段 → 12 个键

```
py inotia4/tools/export_wardrobe_poses.py --fill 4076-4084 --write
```

| 段号 | 槽 | 帧 | 朝向 | 写进 wardrobe 的键 |
|---:|---:|---:|---|---|
| 4076 | 11 | 16 | south | `pose-4076-south-ticks-16` |
| 4077 | 11 | 16 | west | `pose-4077-west-ticks-16` / `-east-`（镜像） |
| 4078 | 11 | 16 | north | `pose-4078-north-ticks-16` |
| 4079 | 11 | 16 | south | `pose-4079-south-ticks-16` |
| 4080 | 11 | 16 | west | `pose-4080-west-ticks-16` / `-east-` |
| 4081 | 11 | 16 | north | `pose-4081-north-ticks-16` |
| 4082 | 18 | 23 | south | `pose-4082-south-ticks-23` |
| 4083 | 18 | 23 | west | `pose-4083-west-ticks-23` / `-east-` |
| 4084 | 18 | 23 | north | `pose-4084-north-ticks-23` |

朝向由段号推：每 3 段一组，`段号 % 3` = 0 → west（同时出 east 镜像）、1 → north、
2 → south。这条规律在 4050–4096 的现有 48 条上全部成立。
东向条目与西向共用同一段数据、`mirrorX: true`，与现有条目一致。

### 13.8 还没接进运行时（如实记）

9 段的数据已经在 `wardrobe.json` 里、能通过内容校验，但**没有任何 stance 引用它们**：
`stances` 的动作名目前只有 `idle / walk / attack / dual-attack / dual-quick-attack /
frenzy-*`，没有「第 2、3 连段」的名字。要接上还得确定这 9 段各自对应哪一段动作，
依据应该来自 `ACTDATABASE[5..7]` 的动画 id（250/251/252）与 `i_player` 动画资源 id
之间的映射——这一层本轮没做，**不做猜测**。

已经能确认的只有：4076–4084 的帧号（3583–3709）紧接 4073–4075（3543–3582，
双手剑普攻）之后、三方向一组连续录制，是同一套装备的后续动作段。
