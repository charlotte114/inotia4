"""按任务逐条判「有没有合法完成通路」，输出内容缺口清单。

为什么不模拟「一遍通关」：游戏里有只能二选一的选择点（同一选择点只记一个值），
一周目本来就不可能把所有任务做完。拿「一遍全通」当标准，报出来的绝大多是
分支独占而非缺陷，工具会永远报错、永远修不完。

这里改为逐条判：只看内容本身——接取条件、接取剧本、交付对象、剧本结算——
判这条任务自己这条路通不通，不通时断在哪一环。结论稳定、可复现，
不随「这一遍走了哪条岔路」抖动。

用法：py -3 godot/tools/quest_path_audit.py [--out 报告.md]
"""
import argparse
import collections
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CAMP = ROOT / "public" / "content" / "campaign.json"

VERDICT_OK = "有通路"
VERDICT_NO_ENTRY = "内容没写接取入口（原版就没这项）"
VERDICT_NO_OPENER = "有落点但没人给任务，也没有剧本接取"
VERDICT_NO_SETTLE = "接得到，但没有交付对象，也没有剧本结算"
VERDICT_STORY_STUCK = "等剧本推进，但没有任何剧本推进它"
VERDICT_INTERNAL = "内部任务（剧本内部记账，不对玩家开放）"
VERDICT_MARKER = "控制重复剧情的隐藏开关（不单独接取）"

# 原版 `eventdata` 里「有接取指令、到末尾都没有结算指令」的任务下标。
#
# 依据 `inotia4/docs/APK_FILES.md` §4.2.6 与 `SO_REVERSE.md` §20：
# 原版带 `0x0109`（接取）的任务 364 条，带 `0x0309`（结算）的 257 条，
# 差集 112 条。还要排除有交付对象的任务，才能判断没有结算路径。
#
# 其中有两类，工具都不要求它们有交付/结算：
# - 459/472：`completion=story`、`goals=[]`，连完成记录都没有；
#   原版只给了一段接取剧情，游戏里一直停在「进行中」。
# - 178/296/297：`completion=all`、有击杀目标，打完会按自动路径进入
#   状态 2「可交付」，但原版没有 `0x0309`，不会发奖；它们是隐藏记账项，
#   后续剧情以「可交付」为条件接上（event-203 ← quest-178 ready、
#   event-336 ← quest-296 ready）。依据 `SO_REVERSE.md` §20.6：
#   自动路径 0xbdb04–0xbdb22 只调用 ChangeQuestState(id, 2)，
#   状态 3 的奖励链只在显式结算时进入。
#
# 504–506 有直接结算指令和重置指令，另见 REPEAT_MARKERS。
#
# 本工具不读 APK（`inotia4/` 是逆资料、不是运行时依赖），所以这里是一份
# 人工核对过的快照；复核方法见 `SO_REVERSE.md` §20.3。
ORIGINAL_ACCEPT_ONLY = frozenset({
    178, 296, 297, 459, 472,
})

# 任务号 → 未接取条件事件、清除事件，详见 inotia4/docs/QUEST_REOPEN_AUDIT.md。
REPEAT_MARKERS = {504: (595, 601), 505: (597, 602), 506: (599, 603)}


def load():
    camp = json.loads(CAMP.read_text(encoding="utf-8"))
    quests = {q["id"]: q for q in camp["quests"]}
    kind = {}
    for group in camp["questGroups"]:
        for qid in group.get("questIds", []):
            kind[qid] = group.get("kind")
    return camp, quests, kind


def index_scripts(camp):
    """剧本对任务做过哪些命令：接取与结算两张表。"""
    accept, settle = collections.defaultdict(set), collections.defaultdict(set)
    for sid, script in camp["scripts"].items():
        for node in script.get("nodes", []):
            for cmd in node.get("commands", []):
                if cmd.get("type") != "quest":
                    continue
                body = cmd.get("command", {})
                qid, verb = body.get("quest"), body.get("type")
                if not qid:
                    continue
                if verb == "accept":
                    accept[qid].add(sid)
                elif verb in ("script-complete", "script-ready", "complete"):
                    settle[qid].add(sid)
    return accept, settle


def slot(quest, name):
    return (quest.get("places") or {}).get(name) or {}


def sources_of(place):
    """一个落点槽里出现过的所有 source。

    `fixed` 直接给 source，`alternatives` 把每个候选点放在 spots[] 里，
    只看顶层会把一半入口漏掉——这一条在统计 458 个 alternatives 落点时踩过。
    """
    out = set()
    if place.get("source"):
        out.add(place["source"])
    for spot in place.get("spots") or []:
        if spot.get("source"):
            out.add(spot["source"])
    return out


def place_sources(quest):
    return {name: sorted(sources_of(slot(quest, name)))
            for name in ("available", "active", "ready")
            if sources_of(slot(quest, name))}


def cond_quests(node, out):
    """条件树里提到的任务：这条任务要等它们先有结果。"""
    if isinstance(node, dict):
        if node.get("type") == "quest" and node.get("quest"):
            out.add(node["quest"])
        for value in node.values():
            cond_quests(value, out)
    elif isinstance(node, list):
        for value in node:
            cond_quests(value, out)


def quest_number(qid):
    """"quest-459" → 459；不是数字编号时给 None。"""
    tail = qid.rsplit("-", 1)[-1]
    return int(tail) if tail.isdigit() else None


def analyse(qid, quest, accept, settle):
    completion = quest.get("completion")
    places = place_sources(quest)
    entries = sorted(accept.get(qid, ()))
    settlements = sorted(settle.get(qid, ()))
    delivery = quest.get("delivery")

    prereq = set()
    cond_quests(quest.get("availableWhen"), prereq)

    if completion == "internal":
        return VERDICT_INTERNAL, prereq

    number = quest_number(qid)
    if number in REPEAT_MARKERS:
        return VERDICT_MARKER, prereq

    # 接取这一环：要么有「走到就能接」的落点，要么有剧本 accept。
    # available 槽写成 unavailable 是明确表示"原版没有入口"，不算入口。
    openable = bool(places.get("available")) and \
        slot(quest, "available").get("type") != "unavailable"
    if not (openable or entries):
        if slot(quest, "available").get("type") == "unavailable" or not places:
            return VERDICT_NO_ENTRY, prereq
        return VERDICT_NO_OPENER, prereq

    # 原版本身就只有接取、没有结算的，内容侧照原样还原，不算缺口。
    if number in ORIGINAL_ACCEPT_ONLY and not delivery and not settlements:
        return VERDICT_OK, prereq

    # 结算这一环：玩家交付（delivery）或剧本结算（script-complete 等），二选一。
    if delivery or settlements:
        return VERDICT_OK, prereq
    if completion in ("all", "talk"):
        return VERDICT_NO_SETTLE, prereq
    return VERDICT_STORY_STUCK, prereq


def build(quests, kind, accept, settle):
    rows = []
    for qid, quest in quests.items():
        if kind.get(qid) is None:
            continue
        verdict, prereq = analyse(qid, quest, accept, settle)
        rows.append({
            "quest": qid,
            "kind": kind[qid],
            "title": quest.get("title") or "",
            "completion": quest.get("completion"),
            "goals": len(quest.get("goals") or []),
            "hidden": bool(quest.get("hidden")),
            "verdict": verdict,
            "prereq": sorted(prereq),
            "accept": sorted(accept.get(qid, ())),
            "settle": sorted(settle.get(qid, ())),
            "delivery": quest.get("delivery"),
            "places": place_sources(quest),
        })
    return rows


def render(rows):
    lines = []
    kinds = (("main", "主线"), ("side", "支线"))
    total = len(rows)
    gaps = [r for r in rows if r["verdict"] != VERDICT_OK]

    lines.append("# 任务通路检查")
    lines.append("")
    lines.append(f"共 {total} 条有归属的任务，其中 {total - len(gaps)} 条没有缺口，"
                 f"{len(gaps)} 条存在缺口。")
    lines.append("")
    lines.append("检查玩家能否接取并交付任务，或由剧本结算。分支独占和下文列出的 5 项只接不结均按原包处理。")
    lines.append("缺口沿用原有统计，包含内部任务和[控制重复剧情的隐藏开关](../inotia4/docs/QUEST_REOPEN_AUDIT.md)。"
                 "这些任务没有独立的玩家接取入口。")
    lines.append("")

    for kind, label in kinds:
        group = [r for r in rows if r["kind"] == kind]
        group_gaps = [r for r in group if r["verdict"] != VERDICT_OK]
        lines.append(f"## {label}：{len(group)} 条，无缺口 {len(group) - len(group_gaps)}，"
                     f"缺口 {len(group_gaps)}")
        lines.append("")
        if not group_gaps:
            lines.append("没有缺口。")
            lines.append("")
            continue
        for reason, items in sorted_by_reason(group_gaps):
            lines.append(f"### {reason}（{len(items)} 条）")
            lines.append("")
            lines.append("| 任务 | 标题 | 完成方式 | 说明 |")
            lines.append("|---|---|---|---|")
            for row in items:
                lines.append(f"| `{row['quest']}` | {row['title']} | {row['completion']} "
                             f"| {describe(row)} |")
            lines.append("")

    others = [r for r in gaps if r["kind"] not in ("main", "side")]
    if others:
        lines.append(f"另有 {len(others)} 条未归入主线／支线的任务存在缺口。")
        lines.append("")

    # 这些任务在原版里也只有接取、没有结算，内容侧照原样还原。
    # 不列出来会让人以为它们能正常完成，所以单独说明。
    accept_only = [r for r in rows
                   if quest_number(r["quest"]) in ORIGINAL_ACCEPT_ONLY
                   and not r["delivery"] and not r["settle"]]
    if accept_only:
        lines.append("## 原版就只开不结、不算缺口")
        lines.append("")
        lines.append("原版剧本里给这些任务写了接取，但全篇没有任何地方结算它们"
                     "（依据见 `inotia4/docs/SO_REVERSE.md` §20.4、§20.6）。"
                     "内容侧照原样还原，不补结算。")
        lines.append("")
        lines.append("| 任务 | 标题 | 完成方式 | 原版停在哪 | 剧本接取 |")
        lines.append("|---|---|---|---|---|")
        for row in accept_only:
            scripts_text = "、".join(f"`{s}`" for s in row["accept"]) or "—"
            if row["goals"]:
                stop = "打完目标停在「可交付」（隐藏，原版不发奖）" if row["hidden"]                     else "打完目标停在「可交付」（原版不发奖）"
            else:
                stop = "一直停在「进行中」（没有目标）"
            lines.append(f"| `{row['quest']}` | {row['title']} | {row['completion']} "
                         f"| {stop} | {scripts_text} |")
        lines.append("")
        lines.append("`quest-178`、`quest-296` 的后续剧情正是以「可交付」为触发条件"
                     "（`event-203`、`event-336`）；`quest-297` 没有后续触发，"
                     "但它同样是隐藏记账项，原版也没有结算。")
        lines.append("")

    return "\n".join(lines)


def sorted_by_reason(gaps):
    buckets = collections.defaultdict(list)
    for row in gaps:
        buckets[row["verdict"]].append(row)
    return sorted(buckets.items(), key=lambda kv: -len(kv[1]))


def describe(row):
    bits = []
    if row["verdict"] == VERDICT_NO_ENTRY:
        bits.append("接取点标记为「原版未找到入口」")
    elif row["verdict"] == VERDICT_NO_OPENER:
        bits.append("有落点但没有发布人")
    elif row["verdict"] == VERDICT_NO_SETTLE:
        bits.append("没有交付对象，也没有剧本结算")
    elif row["verdict"] == VERDICT_STORY_STUCK:
        bits.append("没有剧本调用 script-complete")
    elif row["verdict"] == VERDICT_MARKER:
        trigger, reset = REPEAT_MARKERS[quest_number(row["quest"])]
        scripts = "、".join(f"`{s}`" for s in row["settle"]) or "未找到设置事件"
        bits.append(f"`event-{trigger}` 需要未接取，{scripts} 直接标为完成，`event-{reset}` 清除")
    else:
        bits.append("—")

    if row["accept"]:
        bits.append("剧本接取：" + "、".join(f"`{s}`" for s in row["accept"][:3]))
    if row["delivery"]:
        bits.append(f"交付给 `{row['delivery']}`")
    return "；".join(bits)


def main():
    parser = argparse.ArgumentParser(description="按任务逐条判通路，列出内容缺口")
    parser.add_argument("--out", help="把报告写到这个文件（UTF-8）")
    args = parser.parse_args()

    camp, quests, kind = load()
    accept, settle = index_scripts(camp)
    rows = build(quests, kind, accept, settle)
    text = render(rows)

    if args.out:
        Path(args.out).write_text(text, encoding="utf-8")
        print(f"已写入 {args.out}")

    gaps = [r for r in rows if r["verdict"] != VERDICT_OK]
    for kind_name, label in (("main", "主线"), ("side", "支线")):
        group = [r for r in rows if r["kind"] == kind_name]
        missing = [r for r in group if r["verdict"] != VERDICT_OK]
        print(f"{label} {len(group)} 条：无缺口 {len(group) - len(missing)}，缺口 {len(missing)}")
    print(f"合计 {len(rows)} 条：无缺口 {len(rows) - len(gaps)}，缺口 {len(gaps)}")

    # 有缺口时返回非零，方便挂在验收里当守门检查。
    return 1 if gaps else 0


if __name__ == "__main__":
    sys.exit(main())
