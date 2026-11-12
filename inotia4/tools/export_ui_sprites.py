# -*- coding: utf-8 -*-
"""从原版图集里裁出界面用的小贴图，写到 public/assets/ui/ 下。

原版界面按钮大多不是独立 PNG，而是烘在大图集里的一块（见 data/imgtable.txt）。
项目里那些 `public/assets/ui/*.png` 就是这样裁出来的；本脚本把「裁哪一块」写成表，
让每个裁出来的图都能追溯回「哪张图集的哪个矩形」，不用靠记忆。

用法：
    python inotia4/tools/export_ui_sprites.py

表里每一项：(图集文件名, x, y, 宽, 高, 输出相对路径, 说明)
坐标是图集内像素、左上角为原点，取自非透明包围盒（alpha > 16 的最小矩形）。
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pngtool

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
APK = os.path.join(ROOT, "inotia4", "_apk", "assets", "common", "game_res")
OUT = os.path.join(ROOT, "public", "assets", "ui")

# 存档槽界面（UI_TITLESLOT_01）右上角那枚「删除」叉：55×55，实测包围盒 (957,179)-(1011,233)。
# 把它单独裁出来是因为存档行要按行放一枚，而不是整页只放一枚。
SPRITES = [
    ("UI_TITLESLOT_01.png.jpg", 956, 178, 57, 57,
     "title-menu/cancel.png", "存档槽行的删除叉（原版图集 88 的右上角按钮）"),
]


def main():
    for source, x, y, width, height, target, note in SPRITES:
        src = os.path.join(APK, source)
        if not os.path.exists(src):
            raise SystemExit("找不到图集：%s" % src)
        dst = os.path.join(OUT, target)
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        pngtool.crop_scale(src, dst, x, y, width, height, 1)
        print("  %-28s <- %s (%d,%d,%d,%d)  %s" % (target, source, x, y, width, height, note))


if __name__ == "__main__":
    main()
