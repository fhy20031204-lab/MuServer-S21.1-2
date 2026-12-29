import io,json,collections,os
mj=json.load(io.open('index/merged.json',encoding='utf-8'))
merged=mj['merged']
BENCH=('DSMBENCH','SelfTest','CrossServerTest','IntegrationSelfTest','LiveSqlSchemaClone','CrossServerSelfTest')
def isbench(k): return any(b in k for b in BENCH)
prod={k:v for k,v in merged.items() if not isbench(k)}
bench={k:v for k,v in merged.items() if isbench(k)}
print('total',len(merged),'prod',len(prod),'bench',len(bench))
for name,d in (('PROD',prod),('BENCH',bench),('ALL',merged)):
    print(name,'overall',dict(collections.Counter(v.get('overall') for v in d.values())))
print()
for side in ('s95','s12','s13','s16','native'):
    c=collections.Counter()
    for v in prod.values():
        s=v.get(side) or {}
        c[s.get('verdict')]+=1
    print('PROD side',side,dict(c))
print()
# 生产侧：旧季任一侧找到对手(一致或证据不足) 的比例
found={s:collections.Counter() for s in ('s95','s12','s13','s16','native')}
for v in prod.values():
    for s in found:
        found[s][ (v.get(s) or {}).get('verdict') ]+=1
# 生产侧 four-season union: 至少一季判 一致
atleast=0
for k,v in prod.items():
    if any((v.get(s) or {}).get('verdict')=='一致' for s in ('s95','s12','s13','s16')): atleast+=1
print('生产侧 至少一季一致:',atleast,'/',len(prod))
# 有差 list
print()
for k,v in prod.items():
    if v.get('overall')=='有差':
        print('有差',v.get('severity'),k,'|',(v.get('note') or '')[:90])
print()
print('证据不足:')
for k,v in prod.items():
    if v.get('overall')=='证据不足': print('  ',k)
print()
print('我们多实现:')
for k,v in prod.items():
    if v.get('overall')=='我们多实现': print('  ',k)
