"""把 public/ 下的剧情内容与素材打成一个内容包，供导出时随 APK 分发。

为什么需要这一步：运行时是「进这张图才加载这张图要的素材」，所以一万多张 PNG
走 Godot 的导入管线会把编辑器和首包都拖垮（见 AGENTS.md 第 4 节）。这里改成
打一个普通的 zip，导出时作为一个非资源文件原样进包；首次启动只写版本标记，文件第一次被读到时才从包里解到应用私有目录。

用法：
    python godot/tools/pack_game_data.py

产物：
    godot/game_data.zip   （已被 .gitignore 忽略，不入库）

条目路径保持 content/… 与 assets/…，与仓库 public/ 下的布局一致，
运行时解压出来的目录结构就和开发时读到的一样。

PNG 在打包时转成无损 WebP（像素不变，只是压缩方式更高效），包里的路径改成
同名 .webp；如果转完反而更大（极小的图），就保留原 PNG。内容与代码仍按 .png
引用，运行时由 ContentRoot.Resolve 在缺文件时改找 .webp。

重复素材只存一份：按内容哈希找出一模一样的文件，包里只留先遇到的那份，其余
写进根目录的 pack_aliases.json（包内路径 → 保留的那份）。运行时仍按原路径请求，
PackedContent 查这张表读到保留的那份，APK 里就不必再存 6,600 多份相同的图片。
"""

from __future__ import annotations

import hashlib
import io
import json
import os
import sys
import time
import zipfile

try:
    from PIL import Image
except ImportError:  # pragma: no cover - 取决于本机环境
    sys.exit("缺少 Pillow，请先安装：pip install pillow")

# 已压缩过的格式不再压一遍：PNG/MP3 用存储，纯文本类用 deflate。
STORED_SUFFIXES = {".png", ".jpg", ".jpeg", ".webp", ".mp3", ".ogg", ".wav"}

# 重复素材表放在包根目录。它只给运行时用，不是 public/ 里的内容文件。
ALIAS_MANIFEST = "pack_aliases.json"

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PUBLIC = os.path.join(REPO_ROOT, "public")
OUTPUT = os.path.join(REPO_ROOT, "godot", "game_data.zip")
SOURCE_DIRS = ("content", "assets")

# Godot 的 Android 构建模板。安装模板时生成，重装会覆盖，所以每次打包都检查一遍。
ANDROID_GRADLE = os.path.join(REPO_ROOT, "godot", "android", "build", "build.gradle")


def ignore_dotnet_outputs() -> None:
    """预设可以排除文件，但只有阻止扫描才能避免把临时脚本的编号写进资源索引。"""
    for folder in ("bin", "obj"):
        directory = os.path.join(REPO_ROOT, "godot", "domain", folder)
        os.makedirs(directory, exist_ok=True)
        marker = os.path.join(directory, ".gdignore")
        if not os.path.exists(marker):
            with open(marker, "xb"):
                pass


def ensure_android_template() -> None:
    """让 APK 别把内容包再压一遍。

    Android 上被压缩过的 asset 不能按偏移随机定位，而运行时自己的读取器
    （PackedContent）会按中央目录和各条目偏移直接读取，压过就打不开。
    这行配置只能写在构建模板里。
    """
    if not os.path.isfile(ANDROID_GRADLE):
        print("提示：还没安装 Android 构建模板，导出前请在 Godot 的「项目」菜单里装一次。")
        return

    with open(ANDROID_GRADLE, encoding="utf-8") as handle:
        text = handle.read()

    if 'noCompress "zip"' in text:
        print("构建模板：已配置 zip 不压缩")
        return

    lines = text.splitlines()
    for index, line in enumerate(lines):
        if line.strip().startswith("aaptOptions"):
            indent = line[: len(line) - len(line.lstrip())] + "    "
            lines.insert(index + 1, indent + 'noCompress "zip"')
            break
    else:
        print("警告：构建模板里找不到 aaptOptions，请手工加上 noCompress \"zip\"")
        return

    with open(ANDROID_GRADLE, "w", encoding="utf-8", newline="\n") as handle:
        handle.write("\n".join(lines) + "\n")

    print("构建模板：已补上 noCompress \"zip\"")



def webp_bytes(path: str) -> bytes | None:
    """把 PNG 转成无损 WebP，返回字节；读不出就返回 None。"""
    try:
        with Image.open(path) as image:
            # 全不透明的图去掉 alpha 通道，体积能再小一点，视觉完全一样。
            if image.mode == "RGBA" and image.getchannel("A").getextrema()[0] == 255:
                image = image.convert("RGB")
            elif image.mode not in ("RGB", "RGBA"):
                image = image.convert("RGBA")
            buffer = io.BytesIO()
            # exact=True 保留透明像素的 RGB，解码出来与源 PNG 逐像素一致。
            image.save(buffer, "WEBP", lossless=True, quality=100, exact=True)
            return buffer.getvalue()
    except OSError:
        return None


def file_digest(path: str) -> str:
    """按内容算 SHA-256，用来找一模一样的重复文件。"""
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def collect() -> list[tuple[str, str]]:
    """返回 (磁盘绝对路径, 包内相对路径) 的列表。"""
    entries: list[tuple[str, str]] = []
    for name in SOURCE_DIRS:
        base = os.path.join(PUBLIC, name)
        if not os.path.isdir(base):
            sys.exit(f"找不到目录：{base}")
        for current, _dirs, files in os.walk(base):
            for file_name in files:
                absolute = os.path.join(current, file_name)
                relative = os.path.relpath(absolute, PUBLIC).replace(os.sep, "/")
                entries.append((absolute, relative))
    entries.sort(key=lambda item: item[1])
    return entries


def main() -> None:
    ignore_dotnet_outputs()
    ensure_android_template()

    entries = collect()
    if not entries:
        sys.exit("没有任何文件可打包")

    print(f"源目录：{PUBLIC}")
    print(f"待打包：{len(entries)} 个文件")

    started = time.time()
    stored = 0
    compressed = 0
    converted = 0
    kept_png = 0
    saved = 0
    deduped = 0
    deduped_saved = 0
    aliases: dict[str, str] = {}
    by_source: dict[str, str] = {}
    by_payload: dict[str, tuple[str, int]] = {}
    by_name: dict[str, int] = {}

    with zipfile.ZipFile(OUTPUT, "w", allowZip64=True) as archive:
        for index, (absolute, relative) in enumerate(entries, start=1):
            suffix = os.path.splitext(absolute)[1].lower()
            source_hash = file_digest(absolute)

            # 源文件逐字节相同：PNG 不必再转一遍 WebP，直接记别名。
            if source_hash in by_source:
                canonical = by_source[source_hash]
                packed_relative = (
                    relative[: -len(".png")] + os.path.splitext(canonical)[1]
                    if suffix == ".png"
                    else relative
                )
                aliases[packed_relative] = canonical
                deduped += 1
                deduped_saved += by_name[canonical]
                if index % 500 == 0:
                    print(f"  {index}/{len(entries)}")
                continue

            webp_saved = 0
            if suffix == ".png":
                original_size = os.path.getsize(absolute)
                encoded = webp_bytes(absolute)
                if encoded is not None and len(encoded) < original_size:
                    packed_relative = relative[: -len(suffix)] + ".webp"
                    payload = encoded
                    kind = "converted"
                    webp_saved = original_size - len(encoded)
                else:
                    packed_relative = relative
                    with open(absolute, "rb") as handle:
                        payload = handle.read()
                    kind = "kept_png"
            elif suffix in STORED_SUFFIXES:
                packed_relative = relative
                with open(absolute, "rb") as handle:
                    payload = handle.read()
                kind = "stored"
            else:
                packed_relative = relative
                with open(absolute, "rb") as handle:
                    payload = handle.read()
                kind = "compressed"

            # 源文件编码不同、但打包后字节一样（比如同一张图用了两种 PNG 压缩），
            # 也在真正写入前按打包后的内容再查一次重。
            payload_hash = hashlib.sha256(payload).hexdigest()
            if payload_hash in by_payload:
                canonical, canonical_size = by_payload[payload_hash]
                aliases[packed_relative] = canonical
                deduped += 1
                deduped_saved += canonical_size
            else:
                if kind == "compressed":
                    archive.writestr(packed_relative, payload, zipfile.ZIP_DEFLATED, compresslevel=6)
                    compressed += 1
                else:
                    archive.writestr(packed_relative, payload, zipfile.ZIP_STORED)
                    stored += 1

                if kind == "converted":
                    converted += 1
                    saved += webp_saved
                elif kind == "kept_png":
                    kept_png += 1

                by_source[source_hash] = packed_relative
                by_payload[payload_hash] = (packed_relative, len(payload))
                by_name[packed_relative] = len(payload)

            if index % 500 == 0:
                print(f"  {index}/{len(entries)}")

        if aliases:
            manifest = json.dumps(
                aliases, ensure_ascii=False, separators=(",", ":"), sort_keys=True
            ).encode("utf-8")
            archive.writestr(ALIAS_MANIFEST, manifest, zipfile.ZIP_DEFLATED, compresslevel=6)

    size = os.path.getsize(OUTPUT)
    elapsed = time.time() - started
    print()
    print(f"产物：{OUTPUT}")
    print(f"大小：{size / 1024 / 1024:.1f} MB")
    print(f"条目：源文件 {len(entries)}，实际写 {len(entries) - deduped}（存储 {stored}、压缩 {compressed}）")
    print(f"PNG：转 WebP {converted} 张（省 {saved / 1024 / 1024:.1f} MB），保留 {kept_png} 张")
    print(f"重复素材：{deduped} 个别名指向保留的那一份（省 {deduped_saved / 1024 / 1024:.1f} MB）")
    print(f"耗时：{elapsed:.1f} 秒")


if __name__ == "__main__":
    main()
