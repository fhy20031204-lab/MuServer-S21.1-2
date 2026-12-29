import json, glob, sys, os
base = os.path.join(os.path.dirname(__file__), '..', '..', '..', 'ida_pseudo', 'ChatServer_pseudo')
want = [w.lower().replace('0x', '') for w in sys.argv[1:]]
found = {}
for f in sorted(glob.glob(os.path.join(base, 'shard_*.json'))):
    d = json.load(open(f, encoding='utf-8'))
    for addr, code in d.items():
        key = addr.lower().replace('0x', '')
        for w in want:
            if key.endswith(w) or key == w:
                found[w] = (addr, code)
for w in want:
    if w in found:
        addr, code = found[w]
        print('=' * 20, addr, '=' * 20)
        print(code)
    else:
        print('MISSING', w)
