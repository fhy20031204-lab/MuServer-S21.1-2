import json, glob, os, re

base = os.path.join(os.path.dirname(__file__), '..', '..', '..')
src_dir = os.path.join(base, 'S21-ChatServer', 'src')
pseudo = os.path.join(base, 'ida_pseudo', 'ChatServer_pseudo')

bundle = ''
for f in glob.glob(os.path.join(src_dir, '*.cs')):
    bundle += open(f, encoding='utf-8').read()
low = bundle.lower()

pat = re.compile(r'"([ -~]{3,})"')
seen = {}
for f in sorted(glob.glob(os.path.join(pseudo, 'shard_*.json'))):
    d = json.load(open(f, encoding='utf-8'))
    for addr, code in d.items():
        if not isinstance(code, str):
            continue
        for s in pat.findall(code):
            seen.setdefault(s, addr)

def tokens(s):
    # split on non-alnum, keep chunks, return candidates longest-first
    chunks = [c for c in re.split(r'[^A-Za-z0-9_]+', s) if len(c) >= 4]
    return sorted(chunks, key=len, reverse=True)

matched, unmatched = [], []
for s, addr in sorted(seen.items()):
    hit = None
    for t in tokens(s):
        if t.lower() in low:
            hit = t
            break
    if hit:
        matched.append((s, addr, hit))
    else:
        unmatched.append((s, addr))

print(f'NATIVE_STRINGS={len(seen)}  MATCHED={len(matched)}  UNMATCHED={len(unmatched)}')
print()
print('--- UNMATCHED (no token found in rewrite sources) ---')
for s, addr in unmatched:
    print(f'{addr}\t{s}')
