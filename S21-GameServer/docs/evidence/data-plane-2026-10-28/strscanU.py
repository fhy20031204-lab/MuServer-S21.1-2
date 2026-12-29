# -*- coding: utf-8 -*-
"""Scan unpacked GameServerU.exe (ASCII + UTF-16LE) for the 231 Path.dat key names."""
import re, os, json

UNPACKED = r"E:\MU单机\S20S21服务端逆向\dump\GameServerU.exe"
PATHDAT = r"E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER\GameServer\DATA\GameServerInfo - Path.dat"
OUT = r"E:\MU单机\S20S21服务端逆向\.tmp_data_gap"

data = open(UNPACKED, "rb").read()
ascii_list = [s.decode("ascii", "ignore") for s in re.findall(rb"[\x20-\x7e]{4,}", data)]
utf16_list = []
for start in (0, 1):
    for m in re.finditer(rb"(?:[\x20-\x7e]\x00){4,}", data[start:]):
        utf16_list.append(m.group().decode("utf-16-le"))
print("ascii runs", len(ascii_list), "utf16 runs", len(utf16_list))

ascii_set = set(ascii_list)
key_index = {}   # token -> list of strings containing it as a word
wordre = re.compile(r"[A-Za-z0-9_]+")
for s in ascii_list + utf16_list:
    for w in set(wordre.findall(s)):
        key_index.setdefault(w, []).append(s)

entries = []
for line in open(PATHDAT, encoding="latin-1"):
    line = line.strip()
    if not line or line.startswith(";") or line.startswith("[") or "=" not in line:
        continue
    k, v = line.split("=", 1)
    entries.append((k.strip(), v.strip().strip('"')))

report = []
n_hit = 0
misses = []
for k, v in entries:
    fname = re.split(r"[\\/]+", v.replace("\\\\", "/").replace("//", "/"))[-1].replace("%s", "").strip()
    exact = (k in ascii_set) or (k in set(utf16_list))
    cands = key_index.get(k, [])
    n_file = sum(1 for s in cands if s != k)
    file_hits = []
    if len(fname) >= 5:
        low = fname.lower()
        file_hits = [s for s in ascii_list if low in s.lower()][:8]
        file_hits += [s for s in utf16_list if low in s.lower()][:4]
    hit = exact or n_file > 0
    if hit:
        n_hit += 1
    else:
        misses.append((k, v, fname))
    report.append({"key": k, "val": v, "fname": fname, "exact": exact,
                   "keytok_ctx": [s for s in cands if s != k][:4],
                   "file_hits": file_hits})

json.dump(report, open(os.path.join(OUT, "strhitsU.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)

lines = []
for r in report:
    tag = "HIT-EXACT" if r["exact"] else ("HIT-CTX" if r["keytok_ctx"] else "MISS")
    lines.append(f"{tag:<10} {r['key']:<36} {r['val']}")
    for s in r["keytok_ctx"][:3]:
        lines.append(f"      ctx : {s[:160]}")
    for s in r["file_hits"][:6]:
        lines.append(f"      FILE: {s[:160]}")
lines.append(f"\n== key hits={n_hit}/{len(entries)} ==")
lines.append("\n== MISSES ==")
for k, v, f in misses:
    lines.append(f"MISS {k:<36} {v}")
open(os.path.join(OUT, "strhitsU.txt"), "w", encoding="utf-8").write("\n".join(lines))

with open(os.path.join(OUT, "loader_strings.txt"), "w", encoding="utf-8") as f:
    for s in ascii_list:
        if "GameServerInfo" in s or "Path.dat" in s or ".\\Data" in s or "..\\Data" in s:
            f.write("STR: " + s + "\n")
    for s in utf16_list:
        if "Data" in s:
            f.write("U16: " + s + "\n")
print("hits", n_hit, "of", len(entries), "; misses", len(misses))
