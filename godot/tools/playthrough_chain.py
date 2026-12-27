"""从新局或手动存档副本开始，按顺序用独立的 Godot 进程连续走查。"""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time


PROJECT = Path(__file__).resolve().parents[1]
CHECKS = PROJECT / "scripts/Debug/WorldScene.PlaythroughCheck.cs"
SAVE = "inotia4.story.v1.slot0.json"


def run(engine, source, routes, output, boost):
    output.mkdir(parents=True, exist_ok=True)
    root = Path(tempfile.mkdtemp(prefix="playthrough-", dir=output)).resolve()
    print(f"走查目录 {root}", flush=True)
    for route in routes:
        folder = root / route
        data = folder / "profile"
        game = data / "Godot/app_userdata/inoita4"
        saves = game / "saves"
        saves.mkdir(parents=True)
        if source is not None:
            shutil.copyfile(source, saves / "inotia4.story.v1.auto.json")
        log = folder / "run.log"
        print(f"开始 {route}，日志 {log}", flush=True)
        args = [engine, "--path", str(PROJECT), "--headless", "--fixed-fps", "20",
                "--quit-after", "500000", "--", "--playthroughcheck", f"--{route}check", "--keepcheck"]
        args.extend(["--autoplay"] if source is None else ["--continue", "auto"])
        if boost and source is not None:
            args.append("--boostcheck")
        for attempt in range(2):
            with log.open("wb") as stream:
                result = subprocess.run(args, env=dict(os.environ, APPDATA=str(data)),
                                        stdout=stream, stderr=subprocess.STDOUT)
            lines = log.read_text(encoding="utf-8", errors="replace").splitlines()
            missing = any("Cannot instantiate C# script" in line and
                          "res://scripts/Application/Main.cs" in line for line in lines)
            if attempt or not missing or any(line.startswith("[playthrough]") for line in lines):
                break
            # 编译期间入口程序集可能短暂缺失。只重试还没有进入游戏的启动错误。
            log.rename(folder / "startup-error.log")
            print(f"{route} 未能加载 C# 入口，等待 5 秒后重试一次", flush=True)
            time.sleep(5)
        passed = [line for line in lines if line.startswith("[playthrough] 通过，")]
        copies = list((game / "playthrough").glob(f"*/{SAVE}"))
        issues = [line for line in lines if line.startswith(("ERROR:", "WARNING:", "[playthrough] 失败"))]
        if result.returncode or not passed or len(copies) != 1 or issues:
            reason = issues[0] if issues else f"退出码 {result.returncode}，通过记录 {len(passed)}，存档 {len(copies)}"
            raise SystemExit(f"{route} 未通过，{reason}。请检查 {log}")
        source = folder / SAVE
        shutil.copyfile(copies[0], source)
        print(f"{route} {passed[-1]}，存档 {source}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--engine", required=True, help="Godot mono 控制台程序")
    start = parser.add_mutually_exclusive_group(required=True)
    start.add_argument("--save", type=Path, help="首段起点的存档文件")
    start.add_argument("--new-game", action="store_true", help="从新局开始，按剧情顺序走完主线")
    parser.add_argument("--memory", action="store_true", help="从通关档进入记忆地下城，或在新局主线结束后接着走完全程")
    parser.add_argument("--output", type=Path, default=PROJECT / "build")
    parser.add_argument("--boost", action="store_true", help="仅走查期间临时增强主角物理攻击")
    names = re.findall(r'"--([a-z]+)check" => Run\w+Route,', CHECKS.read_text(encoding="utf-8"))
    parser.add_argument("routes", nargs="*", metavar="ROUTE", help="读档后的路线名，按空格分开。如 " + " ".join(names))
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("此脚本使用 Windows 的 APPDATA 隔离游戏存档")
    if args.save is not None and not args.save.is_file():
        parser.error("找不到起点存档")
    if (args.new_game or args.memory) and args.routes:
        parser.error("--new-game 和 --memory 自动安排路线，无需另填路线名")
    if args.new_game:
        args.routes = ["rescue", *(name for name in names if not name.startswith("memory"))]
    if args.memory:
        args.routes.extend(name for name in names if name.startswith("memory"))
    if not args.new_game and (not args.routes or any(name not in names for name in args.routes)):
        parser.error("请为存档指定有效的续跑路线，可选 " + " ".join(names))
    if len(set(args.routes)) != len(args.routes):
        parser.error("请勿重复指定同一段路线")
    run(args.engine, args.save, args.routes, args.output, args.boost)
