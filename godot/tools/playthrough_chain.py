"""从一份手动存档副本开始，按顺序用独立的 Godot 进程连续走查。"""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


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
        shutil.copyfile(source, saves / "inotia4.story.v1.auto.json")
        log = folder / "run.log"
        print(f"开始 {route}，日志 {log}", flush=True)
        args = [engine, "--path", str(PROJECT), "--headless", "--fixed-fps", "20",
                "--quit-after", "500000", "--", "--continue", "auto", "--playthroughcheck",
                f"--{route}check", "--keepcheck"]
        if boost:
            args.append("--boostcheck")
        with log.open("wb") as stream:
            result = subprocess.run(args, env=dict(os.environ, APPDATA=str(data)),
                                    stdout=stream, stderr=subprocess.STDOUT)
        lines = log.read_text(encoding="utf-8", errors="replace").splitlines()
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
    parser.add_argument("--save", type=Path, required=True, help="首段起点的存档文件")
    parser.add_argument("--output", type=Path, default=PROJECT / "build")
    parser.add_argument("--boost", action="store_true", help="仅走查期间临时增强主角物理攻击")
    names = re.findall(r'"--([a-z]+)check" => Run\w+Route,', CHECKS.read_text(encoding="utf-8"))
    parser.add_argument("routes", nargs="+", choices=names)
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("此脚本使用 Windows 的 APPDATA 隔离游戏存档")
    if not args.save.is_file():
        parser.error("找不到起点存档")
    if len(set(args.routes)) != len(args.routes):
        parser.error("请勿重复指定同一段路线")
    run(args.engine, args.save, args.routes, args.output, args.boost)
