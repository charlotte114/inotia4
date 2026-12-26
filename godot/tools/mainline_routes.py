"""对照主线走查、全任务走查、三条选择分支与静态任务通路。只运行测试项目。"""
import argparse
import csv
import os
from pathlib import Path
import subprocess
import sys
import tempfile

import quest_path_audit as paths


PROJECT = Path(__file__).resolve().parents[1] / "tests" / "Inotia4.Domain.Tests.csproj"
COMMON = (
    "choice-6=option-0,choice-12=option-0,choice-13=option-1,choice-20=option-0,"
    "choice-30=option-2,choice-31=option-1,choice-32=option-2,choice-33=option-2"
)


def walk(folder, name, scope, choices=""):
    dump = folder / name
    env = dict(os.environ, INOTIA_AUDIT_DUMP=str(dump), INOTIA_AUDIT_CHOICES=choices)
    args = ["dotnet", "run", "--project", str(PROJECT)]
    if name != "main":
        args.append("--no-build")
    print(f"\n运行 {name}", flush=True)
    result = subprocess.run([*args, "--", "--mainline", scope], env=env)
    progress = folder / (name + ".progress.tsv")
    if result.returncode not in (0, 1) or not progress.is_file():
        raise RuntimeError(f"{name} 未生成完整走查结果，退出码 {result.returncode}")
    with progress.open(encoding="utf-8-sig", newline="") as source:
        rows = {row["quest"]: row for row in csv.DictReader(source, delimiter="\t")}
    return result.returncode, rows


def compare(runs):
    camp, quests, kinds = paths.load()
    static = {r["quest"]: r for r in paths.build(quests, kinds, *paths.index_scripts(camp))}
    main = runs["main"]
    if set(main) != {k for k in static if kinds[k] == "main"}:
        raise RuntimeError("走查与通路检查的主线范围不一致")
    other = [run for key, run in runs.items() if key != "main"]
    for name, run in runs.items():
        if not main.keys() <= run.keys():
            raise RuntimeError(f"{name} 的任务对照表缺少主线记录")
        for quest, row in run.items():
            finished = row["finishedOnce"] == "True"
            if bool(row["reason"]) == finished or (row["completed"] == "True" and not finished):
                raise RuntimeError(f"{name} 的 {quest} 完成记录与未推进原因冲突")
    baseline = {k for k, row in main.items() if row["finishedOnce"] != "True"}
    pending = baseline.copy()
    groups = {}

    def take(label, test):
        selected = {k for k in pending if test(k)}
        groups[label] = selected
        pending.difference_update(selected)

    take("静态通路清单内", lambda k: static[k]["verdict"] != paths.VERDICT_OK)
    take("只接取不结算", lambda k: paths.quest_number(k) in paths.ORIGINAL_ACCEPT_ONLY
         and not static[k]["delivery"] and not static[k]["settle"])
    take("其他路线走通", lambda k: any(run[k]["completed"] == "True" for run in other))
    take("其他路线完成后回退", lambda k: any(run[k]["finishedOnce"] == "True" for run in other))
    groups["待跟进"] = pending
    print(f"\n默认主线未走通 {len(baseline)} 项，按任务编号去重")
    for label, ids in groups.items():
        print(f"{label} {len(ids)} 项", " ".join(k for k in main if k in ids))

    hidden = sum(static[k]["hidden"] for k in pending)
    print(f"待跟进中可见 {len(pending) - hidden} 项，隐藏 {hidden} 项")
    for key, row in main.items():
        group = next((label for label, ids in groups.items() if key in ids), None)
        if group is None:
            group = "走通" if row["completed"] == "True" else "完成后回退"
        visibility = "隐藏" if static[key]["hidden"] else "可见"
        yield [key, static[key]["title"], visibility, group, row["reason"],
               *(run[key]["status"] for run in runs.values())]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, help="新建对照表文件（TSV），已有文件不会覆盖")
    args = parser.parse_args()
    if args.out and args.out.exists():
        parser.error(f"文件已存在，请另选路径 {args.out}")
    routes = [("main", "main", ""), ("all", "all", ""), ("choices", "main", COMMON)]
    for i in range(3):
        routes.append((f"branch-{i}", "all", f"{COMMON},choice-21=option-{i}"))

    runs = {}
    code = 0
    with tempfile.TemporaryDirectory(prefix="inotia-audit-") as temp:
        for name, scope, choices in routes:
            status, runs[name] = walk(Path(temp), name, scope, choices)
            code = max(code, status)

    rows = list(compare(runs))
    if args.out:
        with args.out.open("x", encoding="utf-8-sig", newline="") as out:
            writer = csv.writer(out, delimiter="\t")
            writer.writerow(["任务", "标题", "显示", "默认走查分类", "默认走查原因", *runs])
            writer.writerows(rows)
        print(f"已写入 {args.out}")
    # 不把多条路线见过的完成记录合并成一次成功，保留走查的失败信号。
    return code


if __name__ == "__main__":
    sys.exit(main())
