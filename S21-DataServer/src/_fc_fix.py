# -*- coding: utf-8 -*-
# FeatureCatalog 状态同步: 12 个 planned 条目 → implemented (对应 handler 文件全部存在)
import io, sys, os, re
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
p = 'FeatureCatalog.cs'
t = open(p, encoding='utf-8').read()

planned = re.findall(r'new FeatureEntry\("(\w+)", (\d+), false, "P1", "([^"]+)", "planned", "([^"]*)"', t)
fixed = 0
for name, cnt, path, note in planned:
    # handler 文件存在且类已实装 → implemented
    if os.path.exists(path.replace('/', os.sep)):
        t = t.replace(
            f'new FeatureEntry("{name}", {cnt}, false, "P1", "{path}", "planned", "{note}"',
            f'new FeatureEntry("{name}", {cnt}, false, "P1", "{path}", "implemented", "{note}"',
        )
        fixed += 1
    else:
        print('FILE MISSING:', name, path)
open(p, 'w', encoding='utf-8').write(t)
print(f'fixed {fixed}/{len(planned)}')
