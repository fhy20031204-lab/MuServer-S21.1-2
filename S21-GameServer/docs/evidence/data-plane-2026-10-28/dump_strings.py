# -*- coding: utf-8 -*-
"""Persistent dumps from unpacked GameServerU.exe string table:
 - all_ascii.txt : every printable ASCII run (evidence base for later greps)
 - hardpaths.txt : every string that looks like a file path (.\Data, ..\Data, .\LANG, *.txt/.xml/.dat/.lua/.ini/.bmd...)
"""
import re

UNPACKED = r"E:\MU单机\S20S21服务端逆向\dump\GameServerU.exe"
OUTDIR = r"E:\MU单机\S20S21服务端逆向\.tmp_data_gap\gs_strings"

data = open(UNPACKED, "rb").read()
ascii_list = [s.decode("ascii", "ignore") for s in re.findall(rb"[\x20-\x7e]{4,}", data)]
utf16_list = []
for start in (0, 1):
    for m in re.finditer(rb"(?:[\x20-\x7e]\x00){4,}", data[start:]):
        utf16_list.append(m.group().decode("utf-16-le"))

import os
os.makedirs(OUTDIR, exist_ok=True)
with open(os.path.join(OUTDIR, "all_ascii.txt"), "w", encoding="utf-8") as f:
    f.write("\n".join(ascii_list))
with open(os.path.join(OUTDIR, "all_utf16.txt"), "w", encoding="utf-8") as f:
    f.write("\n".join(utf16_list))

exts = (".txt", ".xml", ".dat", ".ini", ".lua", ".bmd", ".att", ".oxl", ".csv", ".json", ".hit", ".db", ".log", ".exe", ".dll")
pathish = []
seen = set()
for s in ascii_list + utf16_list:
    low = s.lower()
    if any(e in low for e in exts) or "\\data\\" in low or "/data/" in low or low.startswith("lang"):
        if s not in seen:
            seen.add(s)
            pathish.append(s)
with open(os.path.join(OUTDIR, "hardpaths.txt"), "w", encoding="utf-8") as f:
    f.write("\n".join(pathish))
print("ascii", len(ascii_list), "utf16", len(utf16_list), "pathish", len(pathish))
