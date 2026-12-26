"""核对原包景物分层。默认只查，--write 导出未合并进地面和顶盖的景物。"""
import argparse
from collections import Counter
from hashlib import sha256
import json
import struct
import zipfile

import inotia_dat
import pngtool
from export_weather import PUBLIC, ROOT, objects, segments


def row(table, i):
    count, size = struct.unpack_from("<IH", table)
    assert 0 <= i < count
    return table[6 + size*i:6 + size*(i+1)]


def texture(part, palette):
    flags, w, h, _, _, last = struct.unpack_from("<BHHhhB", part)
    if flags == 0x81:
        assert last == 3
        palette = part[9:18]
        stride = (w + 3) // 4
        indices = [(part[18 + y*stride + x//4] >> (6 - 2*(x % 4))) & 3
                   for y in range(h) for x in range(w)]
    else:
        assert flags == 0x83
        indices = part[10:10 + w*h]
    assert palette[0] == last
    colors = []
    for c in struct.unpack_from(f"<{last + 1}H", palette, 1):
        colors.append(bytes(((c >> 11) * 255 // 31, (c >> 5 & 63) * 255 // 63,
                             (c & 31) * 255 // 31, 0 if c == 0x2484 else 255)))
    return w, h, b"".join(colors[index] for index in indices)


def save_json(path, doc):
    path.write_bytes(json.dumps(doc, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))


def main(write):
    world_path = PUBLIC / "content/world.json"
    world = json.loads(world_path.read_bytes())
    paths = {prop["key"]: prop["file"] for prop in world["props"]}
    stats = Counter()
    textures = {}
    with zipfile.ZipFile(ROOT / "inotia4/艾诺迪亚4_1.2.9_cat.apk") as apk:
        def data(name):
            return inotia_dat.unpack(apk.read(f"assets/common/game_res/{name}.dat.jpg"))
        tables = inotia_dat.split_container(data("game"))
        pack = list(segments(data("i_mapfeature")))
        # 表 57 的九个景物调色板按精灵组号重排。
        columns = (0, 2, 4, 1, 3, 5, 6, 7, 8)
        group = {v: columns[j] for j, p in enumerate(pack[165:174])
                 for v in struct.unpack_from(f"<{p[0]}H", p, 2)}
        for i, entry in enumerate(world["maps"]):
            path = PUBLIC / entry["file"]
            doc = json.loads(path.read_bytes())
            raw = list(objects(data(f"m{i}")))
            base = [f for f in doc["features"] if "layer" not in f]
            existing = Counter((f["x"], f["y"], f["width"], f["offsetX"], f["offsetY"], f["flip"]) for f in base)
            has_lower_tiles = any(layer == 17 and kind == 0 for layer, _, _, kind, _, _ in raw)
            palettes = struct.unpack_from("<9h", row(tables[57], row(tables[58], i)[3]), 16)
            added = []
            for layer, tx, ty, kind, sprite, flip in raw:
                if kind != 4:
                    continue
                part = pack[sprite]
                w, h, ox, oy = struct.unpack_from("<HHhh", part, 1)
                x, y = tx*16 + 8, ty*16 + 8
                if layer < 16:
                    existing[x, y, w, ox, oy, flip] -= 1
                    stats["actors"] += 1
                    continue
                if layer == 35 or (layer == 17 and has_lower_tiles):
                    stats["ground"] += 1
                    continue
                assert layer in (17, 53, 54, 55)
                placement = "floor" if layer == 17 else "overhead"
                stats[placement] += 1
                blend = {0: "normal", 1: "multiply"}[row(tables[56], sprite)[4]]
                palette = palettes[group[sprite]] if sprite in group else None
                if (sprite, palette) not in textures:
                    width, height, rgba = texture(part, pack[palette] if palette is not None else None)
                    key = "scenery-" + sha256(part[:5] + rgba).hexdigest()[:12]
                    textures[sprite, palette] = key
                    file = f"assets/props/{key}.png"
                    if write and key not in paths:
                        pngtool.write_png(PUBLIC / file, width, height, 4, rgba)
                        paths[key] = file
                        world["props"].append(dict(key=key, file=file))
                    assert paths[key] == file and pngtool.read_png(PUBLIC / file) == (width, height, 4, rgba)
                added.append(dict(texture=textures[sprite, palette], x=x, y=y, offsetX=ox, offsetY=oy,
                                  width=w, flip=flip, blend=blend, layer=placement))
            assert not any(existing.values()), entry["id"]
            if write and added:
                doc["features"] = base + added
                save_json(path, doc)
            assert doc["features"] == base + added, path
    assert stats == dict(actors=17535, ground=4276, floor=273, overhead=67)
    if write:
        save_json(world_path, world)
    print(dict(stats), sum(stats.values()), "景物核对通过")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--write", action="store_true")
    main(parser.parse_args().write)
