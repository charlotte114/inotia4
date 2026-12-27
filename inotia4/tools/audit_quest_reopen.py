"""复核 1.2.9 cat 包的任务状态变化、剧情条件和九组走查记录。默认只读。"""
import argparse
from collections import Counter, defaultdict
import csv
import json
from pathlib import Path
import struct
import zipfile

from inotia_dat import split_container, unpack


ROOT = Path(__file__).resolve().parents[2]
APK = ROOT / "inotia4" / "艾诺迪亚4_1.2.9_cat.apk"
ALIASES = {"grafton-mission": 2, "cardinal-summons": 5, "meet-portia": 6, "knight-uniform": 7}
COMMANDS = {0x0009: "reset", 0x0109: "accept", 0x0209: "script-ready",
            0x0309: "script-complete", 0x004A: "reset-side-quests"}
STATES = {1: "not-accepted", 2: "active", 4: "ready", 8: "completed"}
NO_ENTRY = {3, 4, 27, 101, 147, 451, 488}
INTERNAL = {8, 13, 14, 15, 16, 17}
OPEN_ONLY = {178, 296, 297, 459, 472}
MARKERS = {504, 505, 506}
SIDE = {19, 20}


def require(ok, note):
    if not ok:
        raise ValueError(note)


def number(key):
    if key in ALIASES:
        return ALIASES[key]
    require(key.startswith("quest-"), key)
    return int(key[6:])


def rows(blob):
    count, stride = struct.unpack_from("<IH", blob)
    require(6 + count * stride == len(blob), "表记录数量或长度不符")
    return [blob[i:i+stride] for i in range(6, len(blob), stride)]


def read_tables():
    with zipfile.ZipFile(APK) as archive:
        def data(name):
            return unpack(archive.read(f"assets/common/game_res/{name}.dat.jpg"))
        tables = split_container(data("game"))
        commands = [struct.unpack("<5H", record) for record in rows(data("eventdata"))]
    return {i: rows(tables[i]) for i in [59, 60, 64, 65, 66, 67, 69]}, commands


def task_conditions(condition):
    kind = condition.get("type")
    if kind == "quest":
        yield number(condition["quest"]), condition["status"]
    elif kind == "not":
        for task, status in task_conditions(condition["condition"]):
            yield task, "not-" + status
    else:
        for part in condition.get("conditions", []):
            yield from task_conditions(part)


def verify_events(campaign, tables, commands):
    triggers = {entry["script"]: entry for entry in campaign["events"]}
    writes = defaultdict(list)
    checks = defaultdict(list)
    totals = Counter()
    covered = set()
    for event, record in enumerate(tables[59]):
        key = f"event-{event}"
        cond_start, cond_count, start, count, flags = struct.unpack("<HBHHB", record)
        native = []
        for index in range(start, start + count):
            require(index not in covered, f"{key} 与其他事件重用指令 {index}")
            covered.add(index)
            op, task, _, _, _ = commands[index]
            if op in COMMANDS:
                action = COMMANDS[op]
                totals[action] += 1
                native.append((action, task))
                writes[task].append((event, action))
        exported = []
        script = campaign["scripts"].get(key, {})
        for node in script.get("nodes", []):
            for item in node["commands"]:
                if item["type"] == "quest":
                    cmd = item["command"]
                    exported.append((cmd["type"], number(cmd["quest"]) if "quest" in cmd else 0))
        require(native == exported, f"{key} 任务命令顺序有差异，原包 {native}，项目 {exported}")

        tests = []
        for index in range(cond_start, cond_start + cond_count):
            kind, mask, task = struct.unpack("<BHI", tables[60][index])
            if kind == 2:
                tests.append((task, STATES[mask]))
                checks[task].append((event, STATES[mask]))
        trigger = triggers.get(key, {})
        if trigger:
            require(bool(flags & 4) == trigger.get("repeat", False), f"{key} 可重复标志")
        if event == 263:
            # 猎手尸体的接近事件加了一条接取前置，详见 QUEST_REOPEN_AUDIT.md。
            tests.append((223, "available"))
        exported_tests = list(task_conditions(trigger.get("condition", {})))
        require(tests == exported_tests, f"{key} 任务条件有差异，预期 {tests}，项目 {exported_tests}")

    require(len(triggers) == len(campaign["events"]) == 593 and len(tables[59]) == 608,
            "事件和触发器数量")
    require(all(triggers[f"event-{n}"]["repeat"] for n in range(595, 604)), "重复剧情触发器")
    require(all(i in covered or record[0] not in COMMANDS for i, record in enumerate(commands)),
            "事件区间外还有任务指令")
    require(totals == {"accept": 397, "script-complete": 279, "script-ready": 1,
                      "reset": 8, "reset-side-quests": 13}, str(totals))
    require(Counter(status for tests in checks.values() for _, status in tests) ==
            {"not-accepted": 3, "active": 162, "ready": 119, "completed": 172}, "任务条件总数")
    print("原包事件的任务指令", dict(totals))
    print(f"原包 456 条任务条件均对应，项目另给事件 263 加了接取前置。核对可重复标志 {len(triggers)} 条。")
    return writes, checks


def verify_quests(campaign, tables):
    tasks = {number(q["id"]): q for q in campaign["quests"]}
    groups = {number(qid): (group["id"], group["kind"])
              for group in campaign["questGroups"] for qid in group["questIds"]}
    require(tasks.keys() == set(range(2, len(tables[65]))), "任务号范围")
    require(groups.keys() == tasks.keys(), "任务分组缺失")
    double = set()
    for task, quest in tasks.items():
        record = tables[65][task]
        group, _, giver, delivery = struct.unpack_from("<HHhh", record)
        kind = "main" if tables[64][group][2] & 1 else "side"
        require(groups[task] == (f"native-group-{group}", kind), f"{task} 分组")
        for field, value in (("giverCharacterId", giver), ("deliveryCharacterId", delivery)):
            require(quest.get(field) == (f"npc-{value}" if value >= 0 else None), f"{task} {field}")
        require(quest["hidden"] == bool(record[13] & 32), f"{task} 隐藏标志")
        require(quest["repeat"] == bool(record[13] & 1), f"{task} 重复标志")
        require((record[12] == 6) == (quest["completion"] == "internal"), f"{task} 内部任务")
        link, size = struct.unpack_from("<HB", record, 20)
        required = {(target, {1: "accepted", 3: "completed"}[status]) for _, target, status in
                    (struct.unpack("<HHB", v) for v in tables[66][link:link+size])}
        require(required == set(task_conditions(quest.get("availableWhen", {}))), f"{task} 前置任务")
        need, qty = struct.unpack_from("<HB", record, 23)
        prepare, size = struct.unpack_from("<HB", record, 29)
        if size and record[12] == 2 and qty:
            require(tables[69][prepare:prepare+size] == tables[67][need:need+qty], f"{task} 接取物品")
            items = quest["onAcceptItems"]
            _, quantity = struct.unpack("<HH", tables[69][prepare])
            require(size == 1 and len(items) == 2 and items[0] == items[1] and
                    items[0]["quantity"] == quantity == 1, f"{task} 接取数量")
            double.add(task)
    require(double == {64, 70, 71, 95, 172, 174, 250, 304}, "双份接取物品范围")
    require(sum(q["hidden"] for q in tasks.values()) == 144 and
            sum(q["hidden"] or q["completion"] == "internal" for q in tasks.values()) == 149, "隐藏任务")
    require({task for task, q in tasks.items() if q["completion"] == "internal"} == INTERNAL, "内部任务")
    require({task for task, q in tasks.items() if q["repeat"]} ==
            set(range(353, 359)) | set(range(362, 367)), "可重复任务")
    print(f"核对 {len(tasks)} 项，隐藏标志 {sum(q['hidden'] for q in tasks.values())}，"
          f"内部任务 {len(INTERNAL)}，两条发放路径指向同一物品 {len(double)} 项。")
    return tasks, groups


def verify_review(tasks, groups, writes, checks, details):
    with (ROOT / "docs/mainline-review.tsv").open(encoding="utf-8-sig") as source:
        reader = csv.DictReader(source, delimiter="\t")
        routes = reader.fieldnames[5:-1]
        report = {number(row["任务"]): row for row in reader}
    require(len(routes) == 9 and len(report) == 391, "需要九组完整的主线走查结果")
    require(report.keys() == {task for task, (_, kind) in groups.items() if kind == "main"}, "主线范围")
    complete = {task for task, row in report.items() if any(row[r] == "Completed" for r in routes)}
    reopened = {task for task, row in report.items() if row["曾完成后回退的路线"] != "-"} - complete
    never = report.keys() - complete - reopened
    memory = {399, 400, 401, 402, 404, 405, 406, 407, 425, 426, 427, 442, 443, 444, 445, 452}
    require(reopened == memory | MARKERS | {40, 298, 453, 473, 499}, f"仅结算后重开 {sorted(reopened)}")
    require(never == NO_ENTRY | INTERNAL | OPEN_ONLY, f"无结算记录 {sorted(never)}")
    # 模拟会在这些击杀任务已可交付时再次接取。检验事件没有区分进行中和可交付。
    for task, event in [(399, 453), (405, 470), (406, 471), (425, 494), (426, 495), (442, 513), (443, 514)]:
        require(tasks[task]["hidden"] and [goal["kind"] for goal in tasks[task]["goals"]] == ["defeat"] and
                checks[task] == [(event, "completed")], f"{task} 重接影响范围发生变化")
    for task in NO_ENTRY | SIDE:
        require(not tasks[task].get("giverCharacterId") and not writes[task], f"{task} 入口变化")
    for task in OPEN_ONLY:
        require(not tasks[task].get("deliveryCharacterId") and
                [action for _, action in writes[task]] == ["accept"], f"{task} 结算通路变化")
    for marker, event, prerequisite, reset in [(504, 595, 492, 601), (505, 597, 494, 602), (506, 599, 498, 603)]:
        require(tasks[marker]["hidden"] and not tasks[marker].get("giverCharacterId"), f"{marker} 隐藏开关")
        require(checks[marker] == [(event, "not-accepted")] and
                (event, "completed") in checks[prerequisite], f"{marker} 开启条件")
        require(writes[marker] == [(event + 1, "script-complete"), (reset, "reset")],
                f"{marker} 标记与重置")
    print(f"主线 {len(report)} 项，至少一组收尾完成 {len(complete)}，"
          f"只见结算后重开或清除 {len(reopened)}，无结算记录 {len(never)}。")
    if details:
        def describe(events):
            return " ".join(f"{event}:{action}" for event, action in events) or "-"
        print("任务\t分组\t发布人\t交付人\t按事件号列出的操作\t按事件号列出的条件")
        for task in sorted(reopened | never | SIDE):
            q = tasks[task]
            print(task, groups[task][1], q.get("giverCharacterId") or "-", q.get("deliveryCharacterId") or "-",
                  describe(writes[task]), describe(checks[task]), sep="\t")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--details", action="store_true", help="列出 42 项主线与 2 项支线的原包操作、条件和交付对象")
    args = parser.parse_args()
    tables, commands = read_tables()
    campaign = json.loads((ROOT / "public/content/campaign.json").read_text(encoding="utf-8"))
    tasks, groups = verify_quests(campaign, tables)
    writes, checks = verify_events(campaign, tables, commands)
    verify_review(tasks, groups, writes, checks, args.details)


if __name__ == "__main__":
    main()
