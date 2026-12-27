# 1.2.9 cat 西部森林伏击人数

开场伏击有三名士兵转入战斗。原包后续又登记了他们所在的地图和位置。这次登记没有立即再造三个人。

## 原包定位

取 `inotia4/艾诺迪亚4_1.2.9_cat.apk` 里的 `assets/common/game_res/game.dat.jpg`、同目录的 `eventdata.dat.jpg` 和 `lib/armeabi-v7a/libgame.so`。前两份用 `inotia4/tools/inotia_dat.py` 的 `unpack` 解包。以下表号和记录号从 0 起算，指令地址按 Thumb 代码地址记录。

用 `split_container` 拆出 game 表 59，在 `6 + 11 × 8 + 3` 读取两个无符号小端短整数，得起始记录 2097、共 67 条。eventdata 跳过 6 字节头，每条按 5 个无符号小端短整数读取。首字段低字节是指令号，见 `EVTSYSTEM_Process` 的 `0xa85de–0xa85f0`。格坐标换为像素中心的方式是高低字节分别乘 16 再加 8。

| 记录 | 首字段 | 操作与代码依据 |
|---|---|---|
| 2098–2101 | 0x012a | 由 `0xa87b4 CHARSYSTEM_Produce` 创建角色 57、58、59、60。后三名在 (504,488)、(456,440)、(552,440)。 |
| 2146 | 0x0118 | 对角色 57 走退场处理。见 `0xa880e–0xa8832` 的 `CHARSYSTEM_Find`、`CHAR_SetSituation` 或 `CHARSYSTEM_Remove`。 |
| 2152–2157 | 0x0121、0x0022 交替 | `0xa9200–0xa920e` 依次选中 58、59、60，再由 `0xa91da–0xa91f8 CHARLOCSYSTEM_Add` 登记在地图 30，坐标字段 7961、7195、8731。首人的登记位置 (504,408) 与战斗位置相差五格。 |
| 2158–2160 | 0x0019 | 坐标字段 7966、7195、8731 对应先前三名角色的实际位置。`0xa9166 CHARSYSTEM_FindByLocation` 与 `0xa9176 CHARSYSTEM_Find` 查找现有双方，`0xa9184–0xa9186 HATESYSTEM_Add` 增加 100 点仇恨。 |

地点表用于装载地图时查找并生成角色，见 `CHARLOCSYSTEM_Load` 的 `0xa3454` 地图判断和 `0xa34ba GENSYSTEM_Add`。这段证据只确认当场参战人数，无法单独判定胜利后重进地图是否重刷。

## 项目改动与验证

`public/content/campaign.json` 的 `event-11` 原先把三份地点登记转换为立即在地图上刷怪，同时又让三名士兵作为剧情战斗敌人上场。保留战斗里的三个原位置，去掉该事件三次额外生成。旧存档若已存入重复地点，本次没有修改其数据。

在 Godot 4.5.1 mono 用 `--headless --fixed-fps 60 --path godot -- --map shadow-forest-west --encounterplay event-11 --encounterretry` 验证。自检统计三种士兵的在场总数，修复前实测 6，修复后 3。模拟死亡回退后重新结算，三人均退场，恢复控制。使用完整新局走查验证实际战斗的步骤见 `docs/mainline-playthrough.md`。
