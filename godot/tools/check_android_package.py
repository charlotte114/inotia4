"""核对同一版本的 Android APK 与 public/，包括打包资源、脚本索引和运行库。

在仓库根目录运行 py -X utf8 godot/tools/check_android_package.py <APK>。
签名和对齐另用 Android SDK 的 apksigner verify、zipalign -c 核验。
"""
from __future__ import annotations

import argparse
import io
from collections import Counter
import json
from pathlib import Path
import struct
from zipfile import BadZipFile, ZIP_STORED, ZipFile

from PIL import Image

import pack_game_data as pack


GAME = Path(pack.REPO_ROOT) / "godot"
CONTENT = "assets/game_data.zip"
IGNORED = ("tests/", "tools/", "bin/", "obj/", "build/", "android/", "domain/bin/", "domain/obj/")


def check(condition: bool, problem: str) -> None:
    if not condition:
        raise ValueError(problem)


def entries(archive: ZipFile) -> set[str]:
    paths = archive.namelist()
    check(len(paths) == len(set(paths)), "压缩包中存在同名条目")
    damaged = archive.testzip()
    check(damaged is None, f"损坏的条目 {damaged}")
    return set(paths)


def verify_content(payload: bytes) -> None:
    with ZipFile(io.BytesIO(payload)) as archive:
        paths = entries(archive)
        aliases = {}
        if pack.ALIAS_MANIFEST in paths:
            aliases = json.loads(archive.read(pack.ALIAS_MANIFEST))
            paths.remove(pack.ALIAS_MANIFEST)
        check(not paths.intersection(aliases), "同一路径同时存在实体和别名")
        check(set(aliases.values()) <= paths, "别名指向不存在的文件")
        remaining = paths.union(aliases)
        totals: Counter[str] = Counter()
        for source, relative in pack.collect():
            path = Path(source)
            key = relative
            if key.endswith(".png") and key not in remaining:
                key = relative[:-4] + ".webp"
            check(key in remaining, f"缺失或重复映射 {relative}")
            remaining.remove(key)
            stored = aliases.get(key, key)
            data = archive.read(stored)
            if relative.endswith(".png") and stored.endswith(".webp"):
                with Image.open(path) as original, Image.open(io.BytesIO(data)) as image:
                    check(original.size == image.size and
                          original.convert("RGBA").tobytes() == image.convert("RGBA").tobytes(),
                          f"图片像素与原图不同 {relative}")
            else:
                check(path.read_bytes() == data, f"内容与源文件不同 {relative}")
            totals[path.suffix] += 1
        check(not remaining, f"多余文件 {sorted(remaining)[:3]}")
        print(f"内容包 {len(payload):,} 字节，{len(paths):,} 个实体，{len(aliases):,} 个别名。"
              f"核对 {totals.total():,} 个文件，其中 {totals['.png']:,} 张图片。")


def verify_scripts(cache: bytes, paths: set[str]) -> None:
    # Godot 4.5 的 uid_cache.bin 依次记录条目数，以及每项的编号、路径长度和 UTF-8 路径。
    expected = {"res://" + file.relative_to(GAME).as_posix()
                for source in ("domain", "scripts") for file in (GAME / source).rglob("*.cs")
                if not file.relative_to(GAME).as_posix().startswith(IGNORED)}
    ids: set[int] = set()
    indexed: set[str] = set()
    offset = 4
    for _ in range(struct.unpack_from("<I", cache)[0]):
        uid, length = struct.unpack_from("<QI", cache, offset)
        offset += 12
        path = cache[offset:offset + length].decode()
        offset += length
        check(uid not in ids and path not in indexed, f"重复的资源编号或路径 {path}")
        check(not path.removeprefix("res://").startswith(IGNORED), f"资源索引残留临时路径 {path}")
        ids.add(uid)
        indexed.add(path)
    check(offset == len(cache), "资源索引长度与声明不符")
    scripts = {"res://" + path.removeprefix("assets/") for path in paths
               if path.startswith("assets/") and path.endswith(".cs")}
    check(scripts == expected, f"包内脚本与源码不符 {sorted(expected ^ scripts)[:3]}")
    registered = {name for name in indexed if name.endswith(".cs")}
    check(registered == expected, f"脚本编号与源码不符 {sorted(expected ^ registered)[:3]}")
    print(f"{len(expected)} 个运行脚本均有独立的资源编号。")


def verify_apk(path: Path) -> None:
    with ZipFile(path) as apk:
        paths = entries(apk)
        for name in paths:
            if name.startswith("assets/"):
                check(not name.removeprefix("assets/").startswith(IGNORED), f"不应打包的文件 {name}")
                if name.endswith((".tmp", ".zip", ".apk", ".keystore")):
                    check(name == CONTENT, f"意外的附加文件 {name}")
        check("lib/arm64-v8a/libgodot_android.so" in paths, "缺少 arm64-v8a 引擎")
        for assembly in ("Inotia4", "Inotia4.Domain"):
            dll = f"assets/.godot/mono/publish/arm64/{assembly}.dll"
            check(apk.read(dll).startswith(b"MZ"), f"程序集无效 {dll}")
        verify_scripts(apk.read("assets/.godot/uid_cache.bin"), paths)
        info = apk.getinfo(CONTENT)
        check(info.compress_type == ZIP_STORED and info.file_size == info.compress_size,
              "APK 二次压缩了 game_data.zip，运行时不能按偏移读取")
        verify_content(apk.read(CONTENT))
    sha = pack.file_digest(str(path))
    print(f"APK 核对通过，{path.stat().st_size:,} 字节，SHA-256 {sha}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    try:
        verify_apk(parser.parse_args().apk)
    except (ValueError, KeyError, OSError, BadZipFile, struct.error) as error:
        parser.exit(1, f"APK 核对失败，{error}\n")
