"""从原包 m*.dat 和 i_efx 导出地图天气坐标与六种天气贴图。只供离线导出。"""
from pathlib import Path
import json
import struct
import zipfile

import inotia_dat
import pngtool
import re_pack

ROOT = Path(__file__).resolve().parents[2]
PUBLIC = ROOT / "public"
NAMES = ("drifting-light", "sunbeam", "glow", "haze", "shimmer", "cloud")


def objects(data):
    pos = 14 + 2 * data[2] * data[3]
    count = data[pos]
    pos += 1
    for _ in range(count):
        layer, size = struct.unpack_from("<BH", data, pos)
        pos += 3
        for _ in range(size):
            x, y, flags, number = data[pos:pos + 4]
            pos += 4
            yield layer, x, y, flags >> 4, number + 256 * (flags & 7), bool(flags & 8)


def segments(data):
    # 未压缩段的计数在偏移本身，压缩段先跳一个字节才是 LZMA 头。
    _, _, offsets = re_pack.find_table(data)
    for start, end in zip(offsets, offsets[1:]):
        raw = data[start & re_pack.MASK:end & re_pack.MASK]
        if start & re_pack.FLAG:
            size = struct.unpack_from("<I", raw, 6)[0]
            yield re_pack.unpack_segment(raw[1:])[:size]
        else:
            yield raw


def sprite(data):
    flags, w, h, ox, oy, last = struct.unpack_from("<BHHhhB", data)
    assert flags in (1, 129) and 4 < last < 16
    colors = []
    for color in struct.unpack_from(f"<{last + 1}H", data, 10):
        colors.append(bytes(((color >> 11) * 255 // 31, (color >> 5 & 63) * 255 // 63,
                             (color & 31) * 255 // 31, 0 if color == 0x2484 else 255)))
    indices = data[12 + 2 * last:]
    stride = (w + 1) // 2
    assert len(indices) >= h * stride
    for y in range(h):
        for x in range(w):
            value = indices[y * stride + x // 2]
            yield x - ox, y - oy, colors[value & 15 if x % 2 else value >> 4]


def export_weather(pack):
    parts = list(segments(pack))
    output = PUBLIC / "assets/weather"
    output.mkdir(exist_ok=True)
    for index, name in enumerate(NAMES):
        clip = parts[36 + index]
        frame = parts[struct.unpack_from("<H", clip, 3)[0]]
        pixels = {}
        for layer in range(frame[0]):
            piece, x, y, blend = struct.unpack_from("<HhhB", frame, 5 + layer * 11)
            assert blend == (8, 32, 4, 64, 32, 2)[index]
            for dx, dy, color in sprite(parts[piece]):
                if color[3]:
                    pixels[x + dx, y + dy] = color
        # 以动画原点为中心保留透明边缘，运行时可直接用地图坐标。
        w = max(abs(x) for x, y in pixels) + 1
        h = max(abs(y) for x, y in pixels) + 1
        rgba = bytearray(16 * w * h)
        for (x, y), color in pixels.items():
            pos = 4 * ((y + h) * 2 * w + x + w)
            rgba[pos:pos + 4] = color
        pngtool.write_png(output / (name + ".png"), 2*w, 2*h, 4, rgba)


def main():
    with zipfile.ZipFile(ROOT / "inotia4/艾诺迪亚4_1.2.9_cat.apk") as apk:
        def unpack(name):
            return inotia_dat.unpack(apk.read(f"assets/common/game_res/{name}.dat.jpg"))

        export_weather(unpack("i_efx"))
        maps = json.loads((PUBLIC / "content/world.json").read_bytes())["maps"]
        changed = {}
        for index, entry in enumerate(maps):
            points = [{"x": x * 16, "y": y * 16, "kind": NAMES[number]}
                      for _, x, y, kind, number, flip in objects(unpack(f"m{index}")) if kind == 5]
            if points:
                changed[PUBLIC / entry["file"]] = points
        assert len(changed) == 129 and sum(map(len, changed.values())) == 465
        for path, points in changed.items():
            doc = json.loads(path.read_bytes())
            doc["weather"] = points
            path.write_bytes(json.dumps(doc, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))
        print("已核对 129 张地图、465 个天气点和 6 种天气素材")


if __name__ == "__main__":
    main()
