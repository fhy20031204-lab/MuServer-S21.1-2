# JS-D: scan S21 JoinServer pseudocode shards -> function inventory + string literals per function
import json, re, io, sys, os

SHARD_DIR = r"E:\MU单机\S20S21服务端逆向\ida_pseudo\JoinServer_pseudo"
OUT = r"E:\MU单机\S20S21服务端逆向\_功能面对照\build\js-multiseason-20261103\jsd_shard_index.json"

str_re = re.compile(r'(L?)"((?:[^"\\\n]|\\.)*)"')

funcs = {}
for i in range(9):
    p = os.path.join(SHARD_DIR, f"shard_{i:03d}.json")
    with open(p, encoding="utf-8") as f:
        d = json.load(f)
    for k, v in d.items():
        funcs[k] = v

print("functions:", len(funcs))
total_lines = sum(v.count("\n") for v in funcs.values())
print("total pseudocode lines:", total_lines)

index = {}
for addr, body in funcs.items():
    strs = []
    for m in str_re.finditer(body):
        s = m.group(2)
        if len(s) >= 3:
            strs.append(("W" if m.group(1) else "A") + s)
    # crude line count
    index[addr] = {"lines": body.count("\n"), "strings": strs}

with open(OUT, "w", encoding="utf-8") as f:
    json.dump(index, f, ensure_ascii=False)

# quick finds
def find(sub):
    hits = [a for a, v in funcs.items() if sub in v]
    print(f"{sub!r}: {len(hits)} funcs -> {hits[:12]}")
    return hits

for probe in ["TEST %X", "ServerManager", "WZ_CONNECT_MEMB", "WZ_DISCONNECT_MEMB",
              "WZ_GetAccountLevel", "WZ_SetAccountLevel", "BanMacInfo", "MEMB_STAT",
              "AccountCharacter", "MEMB_INFO", "MakeAccountKey", "WZMD5"]:
    find(probe)
