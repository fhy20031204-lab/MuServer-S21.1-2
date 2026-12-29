"""Write a reproducible inventory of the recorded S21 MonsterSetBase assets."""
import argparse
import hashlib
from pathlib import Path
import re
import xml.etree.ElementTree as ET


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("source_data", type=Path, help="S21 package Data directory")
    parser.add_argument("--output", type=Path,
                        default=Path(__file__).resolve().parents[1] / "docs" /
                        "MonsterSetBase_地图配置地形数量清单_2026-10-25.md")
    parser.add_argument("--deployed-data", type=Path,
                        default=Path(__file__).resolve().parents[1] / "Data")
    args = parser.parse_args()

    maps = {}
    for row in ET.parse(args.source_data / "Move" / "MapAttribute.xml").getroot().findall("Map"):
        maps[int(row.attrib["MapNumber"])] = (row.attrib.get("Name", ""), row.attrib["FileName"])
    terrain_dir = args.source_data / "Terrain"
    deployed_terrain = args.deployed_data / "Terrain"
    deployed_spawns = args.deployed_data / "Monster" / "MonsterSetBase"
    classes = set()
    try:
        definitions = ET.parse(args.deployed_data / "Monster" / "Monster.xml").getroot()
        classes = {int(row.attrib["Index"]) for row in definitions.findall("Monster")}
    except (OSError, ET.ParseError, KeyError, ValueError):
        pass

    rows = []
    for source in sorted((args.source_data / "Monster" / "MonsterSetBase").glob("*.xml")):
        match = re.match(r"^(\d{3}) - (.*)\.xml$", source.name)
        map_id = int(match.group(1)) if match else -1
        name, terrain_file = maps.get(map_id, ("", ""))
        source_terrain = terrain_dir / terrain_file if terrain_file else None
        deployed_terrain_file = deployed_terrain / terrain_file if terrain_file else None
        deployed = deployed_spawns / source.name
        fields = dict(file=source.name, map=map_id, map_name=name, source_bytes=source.stat().st_size,
                      source_sha256=sha256(source), deployed=deployed.exists(),
                      terrain=terrain_file, source_terrain=bool(source_terrain and source_terrain.exists()),
                      deployed_terrain=bool(deployed_terrain_file and deployed_terrain_file.exists()),
                      npc_rows="", monster_rows="", spot_rows="", event_rows="",
                      ordinary_capacity="", missing_monster_classes="", parse_status="ok", parse_error="")
        try:
            root = ET.parse(source).getroot()
            counts = {tag: len(root.findall(tag + "/Config")) for tag in ("NPC", "MONSTER", "SPOT", "EVENT")}
            capacity = counts["NPC"] + counts["MONSTER"]
            for config in root.findall("SPOT/Config"):
                capacity += int(config.attrib["Quantity"])
            used_classes = {int(config.attrib["Class"])
                            for tag in ("NPC", "MONSTER", "SPOT") for config in root.findall(tag + "/Config")}
            fields.update(npc_rows=counts["NPC"], monster_rows=counts["MONSTER"], spot_rows=counts["SPOT"],
                          event_rows=counts["EVENT"], ordinary_capacity=capacity,
                          missing_monster_classes=";".join(map(str, sorted(used_classes - classes))))
        except (OSError, ET.ParseError, KeyError, ValueError) as exc:
            fields.update(parse_status="invalid", parse_error=str(exc))
        rows.append(fields)

    args.output.parent.mkdir(parents=True, exist_ok=True)
    columns = list(rows[0])

    def cell(value):
        return str(value).replace("|", "\\|").replace("\r", " ").replace("\n", " ")

    with args.output.open("w", encoding="utf-8", newline="") as stream:
        stream.write("# S21 MonsterSetBase 地图、配置、地形与数量清单\n\n")
        stream.write("由 `tools/audit_monster_setbase.py` 生成。来源为传入的 S21 包 `Data` 目录；")
        stream.write("部署状态和地形状态按仓库内部署数据检查。严格 XML 解析失败的文件保留在表中，数量留空。\n\n")
        stream.write(f"文件数：{len(rows)}；严格 XML 可解析：{sum(row['parse_status'] == 'ok' for row in rows)}；")
        stream.write(f"解析失败：{sum(row['parse_status'] != 'ok' for row in rows)}。\n\n")
        stream.write("| " + " | ".join(columns) + " |\n")
        stream.write("| " + " | ".join("---" for _ in columns) + " |\n")
        for row in rows:
            stream.write("| " + " | ".join(cell(row[column]) for column in columns) + " |\n")
    print(f"rows={len(rows)} output={args.output}")
    print(f"strict_xml_ok={sum(row['parse_status'] == 'ok' for row in rows)} "
          f"invalid={sum(row['parse_status'] != 'ok' for row in rows)}")


if __name__ == "__main__":
    main()
