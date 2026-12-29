import os

ORIG_DATA = r"E:/MU单机/S21/奇迹 S21-1-2/MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版/MUPAK/MUS2026/SERVER/Data"
OUR_DATA = r"E:/MU单机/S20S21服务端逆向/S21-GameServer/Data"
SRC = r"E:/MU单机/S20S21服务端逆向/S21-GameServer/src"

corpus = {}
for root, dirs, files in os.walk(SRC):
    dirs[:] = [d for d in dirs if d not in ("bin", "bin_l1", "binx", "obj", "build")]
    for f in files:
        if f.rsplit(".", 1)[-1].lower() in ("cs", "ini", "example", "props", "csproj"):
            p = os.path.join(root, f)
            try:
                corpus[p] = open(p, "rb").read().decode("utf8", "ignore").lower()
            except Exception:
                pass


def src_hits(fname):
    low = fname.lower()
    out = []
    for p, t in corpus.items():
        if low in t and os.path.basename(p).lower() != "path.dat":
            out.append(os.path.basename(p))
    return sorted(set(out))


entries = []
for ln in open(os.path.join(OUR_DATA, "GameServerInfo - Path.dat"), "rb").read().decode("utf8", "ignore").splitlines():
    ln = ln.strip()
    if not ln or ln[0] in ";[" or "=" not in ln:
        continue
    k, v = ln.split("=", 1)
    entries.append((k.strip(), v.strip().strip('"')))

print("Path.dat keys:", len(entries))
no_orig = []
no_ours = []
no_src = []
for k, v in entries:
    rel = v.replace("\\", "/")
    while rel.startswith("./"):
        rel = rel[2:]
    fname = os.path.basename(rel)
    o = os.path.exists(os.path.join(ORIG_DATA, rel.replace("/", os.sep)))
    u = os.path.exists(os.path.join(OUR_DATA, rel.replace("/", os.sep)))
    h = src_hits(fname) if fname.lower().endswith((".txt", ".xml", ".dat")) else ["<binary/other>"]
    if not o:
        no_orig.append(rel)
    if not u:
        no_ours.append(rel)
    if not h:
        no_src.append((k, rel))
    print(f"{k:<32} {rel:<54} ORIG={'Y' if o else '-'} OUR={'Y' if u else '-'} SRC={len(h)} {','.join(h)[:110]}")

print()
print("== keys whose file is absent in ORIGINAL Data (path relative/other root) ==", len(no_orig))
for x in no_orig:
    print("   ", x)
print("== keys whose file is absent in OUR Data ==", len(no_ours))
print("== keys with NO source reference ==", len(no_src))
