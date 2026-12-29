#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Rebuild the slot table of ``GameServerInfo - Character.dat`` from in-repo pseudo code.

Evidence chain (all in-repo, no IDA MCP needed):

  * loader            ``sub_140446410``  -> ida_pseudo/GameServer_pseudo/shard_016.json, key 0x140446410
  * orchestrator call ``sub_14043B140``  -> same shard, key 0x14043b140
                      ``sub_140446410(a1, "GameServerInfo", ".\\\\Data\\\\GameServerInfo - Character.dat")``
  * master load order ``sub_14035DF70``  -> shard_014.json, key 0x14035df70
                      calls sub_14043B140 (3rd) before sub_14043F1B0 (16th, Skill.dat)
  * class suffix table ``sub_1404B5130`` -> shard_018.json, key 0x1404b5130
                      case 0..15 = DW DK FE MG DL SU RF GL RW SL GC KM LM IK AL CS
  * per-class key glue ``sub_14017B850`` -> shard_009.json, key 0x14017b850
                      std::string::insert(pos = 0, ...)  => class is a *prefix*
                        ``sub_14017B310`` -> append (used by the A x B matrices)

Usage (from repository root):

    python S21-GameServer/docs/evidence/data-plane-2026-10-28/extract_character_dat.py
    python .../extract_character_dat.py --tsv        # machine readable slot table

Output columns: slot, key, kind(int/float/nova), default, correction, origin
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys

SHARD = os.path.join("ida_pseudo", "GameServer_pseudo", "shard_016.json")
LOADER = "0x140446410"
KEYS_FILE = os.path.join(
    "S21-GameServer", "docs", "evidence", "data-plane-2026-10-28", "keys",
    "GameServerInfo_-_Character.dat.keys",
)

CLASSES = ["DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL", "RW", "SL",
           "GC", "KM", "LM", "IK", "AL", "CS"]

# (prefix, base slot, kind, default, correction, evidence)
#   prefix + class          -> per-class family   (sub_14017B850 insert at 0)
#   prefix + classA + classB-> 16 x 16 matrix     (insert + sub_14017B310 append)
LOOPS = [
    ("DamageRatePvP", 16347, "int", 0, 0, 'sub_14017B5C0(Src, aDamageratepvp) // "DamageRatePvP"'),
    ("DamageRatePvM", 16363, "int", 0, 0, 'sub_14017B5C0(Src, aDamageratepvm) // "DamageRatePvM"'),
    ("DamageRateTo", 16379, "matrix", 0, 0, "Src[0] = qword_1407E6E78 (12 B literal) + append class"),
    ("DamageStuckRate", 16635, "int", 0, 0, 'qmemcpy(lpKeyName, "DamageStuckRat", 14) + byte_1407E6E76'),
    ("DamageStuckRateWithFenrir", 16651, "int", 0, 0, 'strcpy(lpKeyName[0], "DamageStuckRateWithFenrir")'),
    ("NovaDamageConstA", 16727, "nova", 1, 27, 'strcpy(..., "NovaDamageConstA"); if (!(int)v40) a1[...] = 27'),
    ("NovaDamageConstB", 16743, "nova", 1, 6, 'strcpy(..., "NovaDamageConstB"); if (!(int)v46) a1[...] = 6'),
    ("NovaDamageConstC", 16759, "nova", 1, 2, 'strcpy(..., "NovaDamageConstC"); if (!(int)v52) a1[...] = 2'),
    ("HPRecoveryRate", 16775, "float", 0x3F800000, 0, 'qmemcpy(Src, "HPRecoveryRa", 12) + word_1407E7254'),
    ("MPRecoveryRate", 16791, "float", 0x3F800000, 0, 'qmemcpy(Src, "MPRecoveryRa", 12) + word_1407E7244'),
    ("BPRecoveryRate", 16807, "float", 0x3F800000, 0, 'qmemcpy(lpKeyName, "BPRecoveryRa", 12) + word_1407E7274'),
    ("SDRecoveryRate", 16823, "float", 0x3F800000, 0, 'qmemcpy(Src, "SDRecoveryRa", 12) + word_1407E7264'),
    ("ElementalDamageRatePvP", 17155, "int", 0, 0, 'strcpy(Src[0], "ElementalDamageRatePvP")'),
    ("ElementalDamageRatePvM", 17171, "int", 0, 0, 'strcpy(lpKeyName[0], "ElementalDamageRatePvM")'),
    ("ElementalDamageRateTo", 17187, "matrix", 0, 0, 'strcpy(lpKeyName[0], "ElementalDamageRateTo") + append class'),
]

LITERAL_INT = re.compile(
    r'a1\[(\d+)\]\s*=\s*GetPrivateProfileIntA\(\s*'
    r'aGameserverinfo_5,\s*//\s*"GameServerInfo"\s*\n?\s*\w+,\s*//\s*"([^"]*)"\s*\n?\s*(-?\d+),'
)
RESULT_INT = re.compile(
    r'result\s*=\s*GetPrivateProfileIntA\(\s*'
    r'aGameserverinfo_5,\s*//\s*"GameServerInfo"\s*\n?\s*\w+,\s*//\s*"([^"]*)"\s*\n?\s*(-?\d+),'
)


def load_loader_text(root: str) -> str:
    path = os.path.join(root, SHARD)
    if not os.path.exists(path):
        sys.exit("missing pseudo shard: " + path)
    with open(path, encoding="utf-8") as handle:
        shard = json.load(handle)
    if LOADER not in shard:
        sys.exit("loader %s not found in %s" % (LOADER, path))
    return shard[LOADER]


def build_sites(text: str):
    sites = []  # (slot, key, kind, default, correction, origin)
    for slot, key, default in LITERAL_INT.findall(text):
        sites.append((int(slot), key, "int", int(default), 0, "literal"))
    for key, default in RESULT_INT.findall(text):
        sites.append((17542, key, "int", int(default), 0, "result"))

    for prefix, base, kind, default, correction, _ in LOOPS:
        if kind == "matrix":
            for a, ca in enumerate(CLASSES):
                for b, cb in enumerate(CLASSES):
                    sites.append((base + 16 * a + b, ca + prefix + cb, "int", default, correction, "matrix"))
        else:
            for index, suffix in enumerate(CLASSES):
                sites.append((base + index, suffix + prefix, kind, default, correction, "loop"))

    for prefix, _, _, _, _, evidence in LOOPS:
        literal = re.search(r'"([^"]+)"', evidence)
        if literal:
            probe = literal.group(1)
        else:
            symbol = re.search(r'\b(?:qword|dword|word|byte)_[0-9A-Fa-f]+\b', evidence)
            probe = symbol.group(0) if symbol else prefix
        if probe not in text:
            sys.exit("loop evidence missing from pseudo: " + evidence)

    sites.sort(key=lambda row: row[0])
    seen = {}
    for row in sites:
        if row[0] in seen:
            sys.exit("duplicate slot %d: %s vs %s" % (row[0], seen[row[0]][1], row[1]))
        seen[row[0]] = row
    return sites


def read_file_keys(root: str):
    path = os.path.join(root, KEYS_FILE)
    raw = []
    with open(path, encoding="utf-8") as handle:
        for line in handle:
            line = line.strip()
            if line:
                raw.append(line)
    commented = [line for line in raw if line.startswith("//")]
    keys = [line for line in raw if not line.startswith("//")]
    return raw, commented, keys


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--tsv", action="store_true", help="emit slot<TAB>key<TAB>kind<TAB>default<TAB>correction<TAB>origin")
    parser.add_argument("--root", default=".", help="repository root (default: cwd)")
    args = parser.parse_args()

    text = load_loader_text(args.root)
    sites = build_sites(text)
    raw, commented, file_keys = read_file_keys(args.root)

    slots = [row[0] for row in sites]
    holes = [slot for slot in range(min(slots), max(slots) + 1) if slot not in set(slots)]
    mapped = {row[1] for row in sites}
    file_set = set(file_keys)

    kinds = {}
    for row in sites:
        kinds[row[2]] = kinds.get(row[2], 0) + 1

    print("loader              : sub_140446410 (shard_016.json 0x140446410, %d chars)" % len(text))
    print("GetPrivateProfileIntA sites : %d" % text.count("GetPrivateProfileIntA("))
    print("GetPrivateProfileStringA    : %d (all followed by atof)" % text.count("GetPrivateProfileStringA("))
    print("slots               : %d..%d, %d sites (%s)" % (slots[0], slots[-1], len(sites),
          ", ".join("%s=%d" % (k, v) for k, v in sorted(kinds.items()))))
    print("slot holes          : %d %s" % (len(holes), holes))
    print("file keys           : %d raw lines (%d commented out) => %d keys" %
          (len(raw), len(commented), len(file_keys)))
    print("file keys never read: %d %s" % (len(file_set - mapped), sorted(file_set - mapped)))
    print("loader keys absent  : %d" % len(mapped - file_set))

    if args.tsv:
        for slot, key, kind, default, correction, origin in sites:
            print("\t".join([str(slot), key, kind, str(default), str(correction), origin]))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
