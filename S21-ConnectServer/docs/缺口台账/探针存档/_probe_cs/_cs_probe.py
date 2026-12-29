import json, glob, re, sys, os

ROOT = os.getcwd()
DB = {}
for f in sorted(glob.glob(os.path.join(ROOT, 'ida_pseudo/ConnectServer_pseudo/shard_*.json'))):
    DB.update(json.load(open(f, encoding='utf-8')))

def find(pattern, flags=re.I):
    rx = re.compile(pattern, flags)
    out = []
    for a, src in DB.items():
        lines = src.split('\n')
        hits = [(i+1, l) for i, l in enumerate(lines) if rx.search(l)]
        if hits:
            out.append((a, hits))
    return out

def show(pattern, ctx=0, limit=None):
    hits = find(pattern)
    print('=== pattern %r : %d funcs ===' % (pattern, len(hits)))
    n = 0
    for a, hs in sorted(hits):
        print('--- %s (%d hits)' % (a, len(hs)))
        src = DB[a].split('\n')
        shown = set()
        for ln, txt in hs:
            for j in range(max(0, ln-1-ctx), min(len(src), ln+ctx)):
                if j in shown: continue
                shown.add(j)
                print('  %5d| %s' % (j+1, src[j]))
            if ctx:
                print('  ...')
        n += 1
        if limit and n >= limit:
            break

if __name__ == '__main__':
    pat = sys.argv[1]
    ctx = int(sys.argv[2]) if len(sys.argv) > 2 else 0
    lim = int(sys.argv[3]) if len(sys.argv) > 3 else None
    show(pat, ctx, lim)
