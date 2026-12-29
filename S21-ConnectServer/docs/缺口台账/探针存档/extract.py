import json, glob, os, sys, re

ROOT = r"E:\MU单机\S20S21服务端逆向"
SHARDS = os.path.join(ROOT, "ida_pseudo", "ConnectServer_pseudo")

_cache = None

def load_all():
    global _cache
    if _cache is not None:
        return _cache
    d = {}
    for p in sorted(glob.glob(os.path.join(SHARDS, "shard_*.json"))):
        with open(p, encoding="utf-8") as f:
            d.update(json.load(f))
    _cache = d
    return d

def norm(addr):
    a = addr.lower()
    if a.startswith("0x"):
        a = a[2:]
    return "0x" + a.lstrip("0")

def get(addr):
    d = load_all()
    a = norm(addr)
    if a in d:
        return d[a]
    for k in d:
        if norm(k) == a:
            return d[k]
    return None

def find(pattern, limit=40):
    """search pseudo bodies for a regex, print addr + matching lines"""
    d = load_all()
    rx = re.compile(pattern, re.I)
    n = 0
    for k, v in sorted(d.items(), key=lambda kv: int(kv[0], 16)):
        if not isinstance(v, str):
            continue
        hits = [ln for ln in v.splitlines() if rx.search(ln)]
        if hits:
            print("=== %s (%d hits, %d lines)" % (k, len(hits), len(v.splitlines())))
            for h in hits[:6]:
                print("   ", h.strip()[:200])
            n += 1
            if n >= limit:
                break

def callers(target, limit=60):
    d = load_all()
    a = norm(target)
    rx = re.compile(re.escape(a[2:]) , re.I)
    out = []
    for k, v in sorted(d.items(), key=lambda kv: int(kv[0], 16)):
        if not isinstance(v, str):
            continue
        if k == a:
            continue
        if re.search(r"sub_" + a[2:], v, re.I):
            out.append(k)
    print("callers of", a, "=>", len(out))
    for c in out[:limit]:
        print("  ", c)

if __name__ == "__main__":
    cmd = sys.argv[1]
    if cmd == "get":
        for a in sys.argv[2:]:
            v = get(a)
            print("########## %s ##########" % a)
            print(v if v else "<MISSING>")
    elif cmd == "find":
        find(sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 40)
    elif cmd == "callers":
        callers(sys.argv[2])
    elif cmd == "count":
        print(len(load_all()))
