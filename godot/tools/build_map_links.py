"""由运行时地图出口生成轻量的单向连接表，打开地图时无需加载全部场景。"""
import json
from pathlib import Path

content = Path(__file__).resolve().parents[2] / "public" / "content"
entries = json.loads((content / "world.json").read_text(encoding="utf-8"))["maps"]
links = {}
for entry in entries:
    current = entry["id"]
    level = json.loads((content.parent / entry["file"]).read_text(encoding="utf-8"))
    if level["id"] != current:
        raise ValueError(entry["file"])
    links[current] = sorted({gate["destination"] for gate in level["exits"]} - {current})

rows = [f"  {json.dumps(name)}: {json.dumps(targets)}" for name, targets in sorted(links.items())]
(content / "map-links.json").write_text("{\n" + ",\n".join(rows) + "\n}\n", encoding="utf-8", newline="\n")
print(f"{len(links)} maps, {sum(map(len, links.values()))} directed links")
