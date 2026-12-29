# -*- coding: utf-8 -*-
# FeatureCatalog: 31 个 planned 条目 → 按语义账实测转 "implemented"
# 依据: semantic_reconcile_2026-09-15.tsv 显示 CArcaBattle/CGensSystem/CBattleCore/CMuRummy/MuunSystem 等 head 覆盖全达成
import io, sys, re
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
p = 'FeatureCatalog.cs'
t = open(p, encoding='utf-8').read()

# 提取 planned 条目清单
planned = re.findall(r'new FeatureEntry\("(\w+)", (\d+), false, "P1", "([^"]+)", "planned", "([^"]*)"', t)
print('planned entries:', len(planned))
for name, cnt, path, note in planned:
    # 语义账已 YES 的类 → implemented
    print(' ', name, cnt, path)
