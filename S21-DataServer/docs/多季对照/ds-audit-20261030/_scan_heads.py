# -*- coding: utf-8 -*-
import glob, os, re, sys

root = sys.argv[1] if len(sys.argv) > 1 else '.'

# 1) collect class -> body
classes = {}
for f in glob.glob(os.path.join(root, 'Handlers', '*.cs')):
    t = open(f, encoding='utf-8-sig', errors='ignore').read()
    for m in re.finditer(r'\bclass\s+([A-Za-z0-9_]+)', t):
        name = m.group(1)
        # body = next 6000 chars (enough for head props)
        classes.setdefault(name, (f, t[m.start():m.start() + 6000]))

host = open(os.path.join(root, 'DataServerHost.cs'), encoding='utf-8-sig', errors='ignore').read()
chunks = host.split('_dispatcher.Register(new ')[1:]
rows = []
for ch in chunks:
    m = re.match(r'([A-Za-z0-9_]+)\s*\((.*?)\)\s*;', ch, re.S)
    if not m:
        continue
    cls, args = m.group(1), m.group(2)
    line = host[:host.find('_dispatcher.Register(new ' + cls)].count('\n') + 1
    head = None
    if cls in classes:
        f, body = classes[cls]
        hm = re.search(r'public\s+byte\s+Head\s*=>\s*0x([0-9A-Fa-f]+)', body)
        if hm:
            head = int(hm.group(1), 16)
        else:
            am = re.match(r'\s*0x([0-9A-Fa-f]+)', args)
            if am:
                head = int(am.group(1), 16)
    rows.append((head, cls, args.strip().replace('\n', ' ')[:55], line))

heads = sorted({h for h, _, _, _ in rows if h is not None})
print('registrations=', len(rows), 'distinct_heads=', len(heads))
print('HEADSET=' + ' '.join(f'{h:02X}' for h in heads))
print('--- head unknown ---')
for h, c, a, l in rows:
    if h is None:
        print(f'  L{l} {c} ({a})')
