"""Recover config-field references hidden behind IDA absolute global names.

Run from any working directory. Output is references, not a claim that every
referencing function is a consumer. Indexed array matches identify the base slot.
"""
import csv
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "S21-GameServer/docs/evidence/numeric-consumers-2026-10-29"
BASE = 0x1444C54F0
LOADERS = {"0x140446410", "0x140454cb0", "0x140442e40", "0x140453e80", "0x140453a80"}
EXCERPTS = {
    "0x1402bd460": [(982, 997), (1047, 1062)],
    "0x1404629e0": [(25, 44)],
    "0x140462bf0": [(13, 39)],
}


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    slots = {}
    for family in ("Character", "Skill", "ChaosMix", "Custom", "Event"):
        source = (ROOT / f"S21-GameServer/src/{family}InfoTable.cs").read_text(encoding="utf-8-sig")
        for slot, key in re.findall(r'new\((\d+), "([^"]+)"', source):
            slots[int(slot)] = (family, key)
    rows = []
    for shard in sorted((ROOT / "ida_pseudo/GameServer_pseudo").glob("shard_*.json")):
        for address, body in json.loads(shard.read_text(encoding="utf-8-sig")).items():
            if address in EXCERPTS:
                lines = body.splitlines()
                text = f"{shard.name} {address}\nbody sha256={hashlib.sha256(body.encode()).hexdigest()}\n"
                for first, last in EXCERPTS[address]:
                    text += "\n" + "\n".join(f"{i+1}: {lines[i]}" for i in range(first-1, min(last, len(lines)))) + "\n"
                (OUT / f"{address}.txt").write_text(text, encoding="utf-8")
            if address in LOADERS:
                continue
            for line_number, line in enumerate(body.splitlines(), 1):
                for match in re.finditer(r"\b(?:dword|qword|word|byte|unk)_([0-9A-Fa-f]{9})\b", line):
                    delta = int(match[1], 16) - BASE
                    if delta < 0 or delta % 4 or delta // 4 not in slots:
                        continue
                    slot = delta // 4
                    family, key = slots[slot]
                    rows.append([family, key, slot, match[0], address, shard.name, line_number, line.strip()])
    with (OUT / "config_global_references.tsv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream, delimiter="\t")
        writer.writerow(["family", "base_key", "base_slot", "global", "function", "shard", "line", "reference"])
        writer.writerows(rows)
    print(f"{len(rows)} absolute-global references written to {OUT}")


if __name__ == "__main__":
    main()
