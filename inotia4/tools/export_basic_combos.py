"""从 cat 1.2.9 的动画定义表导出近战后两击，默认只核对，--write 写回项目内容。

CHAR_SetAction 0x9ce78..0x9cecc 在上一个动作属于 5..7 时推进三段循环。
CHAR_FindAnimationDefine 0x99c2e..0x99c80 按动作和两组条件查表 43。
CHAR_UpdateActionInfo 0x99cd4..0x99cf0 取 +6 包号、+7 南向段号。
CHAR_Process 0xa2cd0..0xa2d98 取 +9 命中帧、+18 挥击帧、+10 起四个特效号，
按当下方向调用 EFFECTSYSTEM_AddEffectEx。这条路径独立于动作表 28 的两个槽。
"""
import argparse
import copy
import json
import struct
from pathlib import Path

import export_wardrobe_poses as poses
import inotia_dat
import pngtool
import re_pack

PUBLIC = Path(poses.WARDROBE).parents[1]
DIRECTIONS = ("south", "west", "north")
FAMILIES = {
    "dagger-swing": (31, 40, 47),
    "sword-swing": (32, 41, 48),
    "heavy-swing": (33, 42, 49),
}


def color(word):
    r, g, b = word >> 11, word >> 5 & 63, word & 31
    return bytes((r << 3 | r >> 2, g << 2 | g >> 4, b << 3 | b >> 2))


def picture(data):
    kind, w, h, ox, oy, last = struct.unpack_from("<BHHhhB", data)
    if kind != 0x81:
        raise ValueError("刀光图块格式变化")
    palette = [word for word, in struct.iter_unpack("<H", data[10:12 + 2 * last])]
    transparent = palette.index(0x2484)
    colors = [color(word) for word in palette]
    pixels = data[12 + 2 * last:]
    if last < 16:
        pixels = [pixels[y * ((w + 1) // 2) + x // 2] >> (0 if x % 2 else 4) & 15
                  for y in range(h) for x in range(w)]
    return w, h, ox, oy, [(colors[i], i == transparent) for i in pixels[:w * h]]


def animation(segments, number):
    # 与项目已有首击刀光同一导出格式。每个槽一层，图块只需处理水平、垂直翻转和直角旋转。
    raw = segments[number][2]
    for flags, opacity, frame, sx, sy in struct.iter_unpack("<BBHhh", raw[1:]):
        layer = segments[frame][2]
        flip, rot, scale, alpha, pic, dx, dy, mode = struct.unpack_from("<BBBBHhhB", layer, 1)
        if layer[0] != 1 or rot not in (0, 9) or scale != 10 or alpha != 100 or flags & 63:
            raise ValueError(f"刀光层变换未覆盖 {number}/{frame}")
        w, h, ox, oy, colors = picture(segments[pic][2])
        if flip & 64:
            ox = w - ox
        if flip & 128:
            oy = h - oy
        if rot:
            ox, oy = h - oy, ox
        pixels = []
        for index, (rgb, transparent) in enumerate(colors):
            if transparent:
                continue
            x, y = index % w, index // w
            if flip & 64:
                x = w - x - 1
            if flip & 128:
                y = h - y - 1
            if rot:
                x, y = h - y - 1, x
            pixels.append((sx + dx + x - ox, sy + dy + y - oy, rgb + bytes([round(255 * opacity / 100)])))
        yield pixels, {4: "add", 8: "screen"}[mode]


def sheet(segments, number):
    frames = list(animation(segments, number))
    blend, = {mode for _, mode in frames}
    all_pixels = [point for frame, _ in frames for point in frame]
    left = min(p[0] for p in all_pixels) - 1
    top = min(p[1] for p in all_pixels) - 1
    width = max(p[0] for p in all_pixels) - left + 2
    height = max(p[1] for p in all_pixels) - top + 2
    length = len(frames)
    pixels = bytearray(width * length * height * 4)
    for step, (frame, _) in enumerate(frames):
        for x, y, rgba in frame:
            index = ((y - top) * width * length + step * width + x - left) * 4
            pixels[index:index + 4] = rgba
    return width, height, length, -left, -top, blend, pixels


def check_first(segments, number, clip):
    # 旧图预留的边框可能多一格。按脚点对齐，比较所有可见像素和不透明度。
    width, height, length, ox, oy, _, pixels = sheet(segments, number)
    layer, = clip["layers"]
    w, h, channels, old = pngtool.read_png(PUBLIC / layer["file"])
    old_width = w // length
    x0 = round(clip["originX"] * old_width)
    y0 = round(clip["originY"] * h)
    def visible(data, stride, cols, rows, x, y):
        result = {}
        for index in range(cols * length * rows):
            sample = data[stride * index:stride * (index + 1)]
            rgba = bytes(sample) if stride == 4 else sample + b"\xff"
            if not rgba[3] or rgba[:3] == bytes(3):
                continue
            row, column = divmod(index, cols * length)
            result[(column // cols, column % cols - x, row - y)] = rgba
        return result
    expected = visible(old, channels, old_width, h, x0, y0)
    actual = visible(pixels, 4, width, height, ox, oy)
    if expected != actual:
        raise ValueError(f"首击刀光 {number} 回归失败，原图 {len(expected)} 像素，导出 {len(actual)} 像素，"
                         f"差异 {len(set(expected.items()) - set(actual.items()))} 像素")


def effect(segments, base, name, write):
    clips = {}
    for index, facing in enumerate(DIRECTIONS):
        width, height, length, ox, oy, blend, pixels = sheet(segments, base + index)
        file = f"assets/battle-effects/{name}/{facing}-{blend}.png"
        path = PUBLIC / file
        if write:
            path.parent.mkdir(parents=True, exist_ok=True)
            pngtool.write_png(path, width * length, height, 4, pixels)
        elif pngtool.read_png(path) != (width * length, height, 4, pixels):
            raise ValueError(f"连击刀光不匹配 {file}")
        layer = dict(key=f"{name}-{facing}-{blend}", file=file, blend=blend, operations=[blend])
        clips[facing] = dict(version=1, frameWidth=width, frameHeight=height, frames=length,
                             originX=ox / width, originY=oy / height, frameRate=poses.FRAME_RATE,
                             mirrorX=False, layers=[layer])
    clips["east"] = dict(clips["west"], mirrorX=True)
    return dict(clips=clips)


def main(write):
    tables = inotia_dat.split_container(inotia_dat.load(Path(poses.RES) / "game.dat.jpg"))
    player = poses.Pack()
    effects = re_pack.segments("i_effect2")[5]
    wardrobe = poses.read_wardrobe()
    battle_path = PUBLIC / "content/battle.json"
    battle = json.loads(battle_path.read_text(encoding="utf8"))
    combos = {}
    for first, family in FAMILIES.items():
        stances = [k for k, v in wardrobe["attacks"].items() if v["swings"] == [first]]
        for step, row in enumerate(family):
            record = tables[43][6 + row * 25:6 + (row + 1) * 25]
            action, condition, extra, pack, pose, strike, fx, fx2, fx3, fx4, swing = struct.unpack_from(
                "<HHHBHbhhhhb", record)
            if (action, extra, pack, fx2, fx3, fx4) != (5 + step, 0, 6, -1, -1, -1):
                raise ValueError(f"动画定义行 {row} 结构变化")
            segment = struct.unpack_from("<H", tables[62], 6 + fx * 7)[0]
            if not step:
                mask = condition
                for index, face in enumerate(DIRECTIONS):
                    check_first(effects, segment + index, battle["attackEffects"][first]["clips"][face])
                for key in stances:
                    if wardrobe["stances"][key]["attack-south"] != f"pose-{pose}-south-ticks-0":
                        raise ValueError(f"首击姿态不匹配 {key}")
                continue
            if mask != condition:
                raise ValueError("同套连击的武器条件不同")
            name = f"{first}-{step + 1}"
            battle["attackEffects"][name] = effect(effects, segment, name, write)
            clips = {}
            bindings = {}
            for number in range(pose, pose + 3):
                for key, value in poses.build(player, number, 0).items():
                    wardrobe["poses"][key] = value
                    facing = key.split("-")[2]
                    clips[facing] = f"attack-{step + 1}-{facing}"
                    bindings[clips[facing]] = key
            for key in stances:
                wardrobe["stances"][key].update(bindings)
                part = copy.copy(wardrobe["attacks"][key])
                part.update(clips=clips, strikeFrame=strike, swingFrame=swing, swings=[name])
                combos.setdefault(key, []).append(part)
    wardrobe["attackFollowUps"] = combos
    for path, data in [(Path(poses.WARDROBE), wardrobe), (battle_path, battle)]:
        content = json.dumps(data, ensure_ascii=False, separators=(",", ":")) + "\n"
        if write:
            path.write_bytes(content.encode("utf8"))
        elif path.read_text(encoding="utf8") != content:
            raise ValueError(f"导出内容有变化 {path.name}")
    print(f"三种首击刀光核对通过，{len(combos)} 套近战装备，{len(wardrobe['poses'])} 个姿态")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true")
    main(parser.parse_args().write)
