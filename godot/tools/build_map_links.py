"""由地图文件生成单向出口和各等级怪物分布，打开地图和查看掉落时无需逐图加载。"""
import json
from pathlib import Path

content = Path(__file__).resolve().parents[2] / "public" / "content"
entries = json.loads((content / "world.json").read_text(encoding="utf-8"))["maps"]
links = {}
enemies = {}
for entry in entries:
    current = entry["id"]
    level = json.loads((content.parent / entry["file"]).read_text(encoding="utf-8"))
    if level["id"] != current:
        raise ValueError(entry["file"])
    # 同图同档的怪物只保留一种，保留不同档位供游戏按角色等级选择。
    spawns = {(s["enemyId"], s.get("tierLevel")) for s in level.get("enemySpawns", [])}
    if spawns:
        enemies[current] = [
            {"enemyId": enemy, "tierLevel": tier}
            for enemy, tier in sorted(spawns, key=lambda pair: (pair[0], pair[1] or 0, pair[1] is None))
        ]
    links[current] = sorted({gate["destination"] for gate in level["exits"]} - {current})

rows = [f"  {json.dumps(name)}: {json.dumps(targets)}" for name, targets in sorted(links.items())]
(content / "map-links.json").write_text("{\n" + ",\n".join(rows) + "\n}\n", encoding="utf-8", newline="\n")
rows = [f"  {json.dumps(name)}: {json.dumps(groups)}" for name, groups in sorted(enemies.items())]
(content / "map-enemies.json").write_text("{\n" + ",\n".join(rows) + "\n}\n", encoding="utf-8", newline="\n")
print(f"{len(links)} maps, {sum(map(len, links.values()))} directed links")
