# -*- coding: utf-8 -*-
import glob, os, re, sys

root = sys.argv[1] if len(sys.argv) > 1 else '.'
rows = []
for f in glob.glob(os.path.join(root, 'Handlers', '*.cs')):
    t = open(f, encoding='utf-8-sig', errors='ignore').read()
    for m in re.finditer(r'internal sealed class ([A-Za-z0-9_]+)[^{]*\{(.*?)\n\}', t, re.S):
        name, body = m.group(1), m.group(2)
        if 'IDataHandler' not in t[m.start():m.start()+400]:
            continue
        sql = len(re.findall(r'CommandText|EXEC |SELECT |INSERT |UPDATE |DELETE ', body))
        rows.append((os.path.basename(f), name, sql, len(body.split('\n'))))
rows.sort(key=lambda r: (r[2], -r[3]))
for r in rows:
    print(f'{r[2]:3d} sqlrefs  {r[3]:4d} lines  {r[0]} :: {r[1]}')
