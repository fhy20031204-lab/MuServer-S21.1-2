import json, glob, re, sys, os
base = os.path.join(os.path.dirname(__file__), '..', '..', '..', 'ida_pseudo', 'ChatServer_pseudo')
strs = {}
pat = re.compile(r'"([ -~]{3,})"')
for f in sorted(glob.glob(os.path.join(base, 'shard_*.json'))):
    d = json.load(open(f, encoding='utf-8'))
    for addr, code in d.items():
        if not isinstance(code, str):
            continue
        for m in pat.findall(code):
            strs.setdefault(m, addr)
print(len(strs))
for s in sorted(strs):
    print(f"{strs[s]}\t{s}")
