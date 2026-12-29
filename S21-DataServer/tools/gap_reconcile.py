#!/usr/bin/env python3
# 账实一致的 DataServer 缺口重盘：从当前源码推导真实注册表 × 296 分发表主档
import csv, re, glob, os, sys
from collections import OrderedDict

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
print("[历史296主档] 此脚本仅复算旧库存；当前路由请用 dispatcher_reconcile.py + --dispatch-inventory，不能将本脚本百分比当作功能完成率。")
SRC = os.path.join(ROOT, "S21-DataServer", "src")
PROFILE = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs", "ds_dispatcher_profile.tsv")

def hx(t):
    t = t.strip()
    m = re.match(r"0[xX]([0-9A-Fa-f]+)", t)
    return int(m.group(1), 16) if m else None

# ---- 1) 解析每个 handler 类: name -> {head, sub} 模板 ----
#  head: int | 'CTOR'  ;  sub: int | 'CTOR' | 'WILD'(null通配) | 'FRAME'
classes = {}
for f in glob.glob(os.path.join(SRC, "Handlers", "*.cs")):
    txt = open(f, encoding="utf-8-sig", errors="replace").read()
    # 按 class 声明切块
    parts = re.split(r"internal\s+(?:sealed\s+)?class\s+(\w+)", txt)
    # parts: [pre, name1, body1, name2, body2, ...]
    for i in range(1, len(parts), 2):
        name = parts[i]; body = parts[i+1] if i+1 < len(parts) else ""
        hm = re.search(r"\bHead\s*=>\s*([^;]+);", body)
        sm = re.search(r"\bSubHead\s*=>\s*([^;]+);", body)
        head = 'CTOR'
        if hm:
            v = hm.group(1).strip()
            mh = re.match(r"0[xX][0-9A-Fa-f]+", v)
            if mh: head = hx(v)
            elif '_head' in v: head = 'CTOR'
            elif '_frame.Head' in v: head = 'CTOR'
        sub = 'CTOR'
        if sm:
            v = sm.group(1).strip()
            if v == 'null': sub = 'WILD'
            elif re.match(r"0[xX][0-9A-Fa-f]+", v): sub = hx(v)
            elif '_sub' in v: sub = 'CTOR'
            elif '_frame' in v: sub = 'CTOR'
        # Siege 写族: 类体无 Head/SubHead, 但有 `protected override byte SubCode => 0xNN`，基类 Head=0x80/SubHead=SubCode
        scm = re.search(r"SubCode\s*=>\s*(0[xX][0-9A-Fa-f]+)", body)
        if head == 'CTOR' and scm:
            head = 0x80; sub = hx(scm.group(1))
        classes[name] = (head, sub)

# ctor(head,sub) 型类
CTOR_HEAD = {'CEchoFrameHandler','CLoginNotifyHandler'}
CTOR_HEAD_WILD = {'CGenericStubHandler','SqlTemplateHandler','CCastleNpcHandler'}
CTOR_HEAD_SUB = {'SqlSubTemplateHandler'}   # head=args0, sub=args1（均字面量，B 档精确注册）

# ---- 2) 解析 DataServerHost.cs 的 Register 调用(跳过注释行) ----
host = open(os.path.join(SRC, "DataServerHost.cs"), encoding="utf-8-sig", errors="replace").read()
host = re.sub(r"//[^\n]*", "", host)   # 去行注释：被注释掉的 Register 随之消失，多行调用也能连贯
registry = OrderedDict()   # (head, sub|None) -> handler name
unresolved = []
# 抓 class 名 + 紧随其后的前两个实参 token（可能是 0xNN / null / _log…）
for m in re.finditer(r"_dispatcher\.Register\(\s*new\s+(\w+)\s*\(\s*([^,)]*)\s*(?:,\s*([^,)]*))?", host):
    cls = m.group(1)
    args = [t.strip() for t in (m.group(2), m.group(3)) if t and t.strip() != ""]
    # 只保留前导 hex/null 实参，遇到 _log/_dbFactory/_options/ServerLog 即止
    lead = []
    for t in args:
        if t.startswith("_log") or "ServerLog" in t or t.startswith("_options") or t.startswith("_dbFactory") or ":" in t:
            break
        lead.append(t)
    args = lead
    head, sub = classes.get(cls, (None, None))
    if cls in CTOR_HEAD:      # head=args0, sub=args1(maybe null)
        h = hx(args[0]) if args else None
        sb = None if (len(args)<2 or args[1].strip()=='null') else hx(args[1])
    elif cls in CTOR_HEAD_WILD:  # head=args0, head级通配
        h = hx(args[0]) if args else None; sb = None
    elif cls in CTOR_HEAD_SUB:   # head=args0, sub=args1 精确注册
        h = hx(args[0]) if args else None
        sb = hx(args[1]) if len(args) > 1 else None
    elif head == 'CTOR':
        unresolved.append((cls, m.group(0)[:80], "head-from-ctor 未归类")); h=sb=None
    else:
        h = head
        if sub == 'WILD': sb = None
        elif sub == 'CTOR': sb = hx(args[0]) if args else None
        else: sb = sub
    if h is None:
        unresolved.append((cls, m.group(0)[:80], "head 解析为空")); continue
    registry[(h, sb)] = cls

print(f"[当前源码推导] 注册键(唯一,含head通配) = {len(registry)}   无法解析 = {len(unresolved)}")
for u in unresolved: print("   未解析:", u)

# ---- 3) 判定 master 行是否被覆盖 (dispatch: exact 或 head通配) ----
# head 级画像 × 精确 sub 实装、真帧对拍已定案等价的 head（C 类口径白名单, 2026-09-15）
covered_head_level = {0x0D, 0x24, 0x26, 0x6F, 0xE5, 0xF0, 0xF1}

def covered(head, substr):
    if substr == '-':
        # C 类口径（2026-09-15）: 画像仅到 head 级、重写版按精确 sub 实装且真帧对拍定案等价的
        # head（0x0D/0x24/0x26/0x6F/0xE5/0xF0/0xF1），视为已覆盖——语义账 7 head 全 YES。
        # 这些 head 的原版 case 体按 pkt[6] 内部分支或注册多 sub，与 head 级画像行为一致。
        if head in covered_head_level:
            return (head, None) in registry or any(h == head for (h, s) in registry)
        return (head, None) in registry
    sub = hx(substr)
    return (head, sub) in registry or (head, None) in registry

rows = list(csv.DictReader(open(PROFILE, encoding="utf-8-sig"), delimiter='\t'))
master = []
for r in rows:
    head = hx(r['head']); sub = r['sub']
    cov = covered(head, sub)
    master.append(dict(head=head, sub=sub, observed=r['observed']=='True',
                       cov=cov, old_rew=r['rewritten']=='True',
                       sql=r.get('recovered','') or '', grp=r.get('sqlgrp',''), size=r.get('size','')))

def slot(head, sub): return f"0x{head:02X}/{'--' if sub=='-' else '0x'+hx(sub) if False else sub}"
def fslot(head, sub):
    return f"0x{head:02X}/{sub}" if sub=='-' else f"0x{head:02X}/{sub}"

ncov = sum(m['cov'] for m in master)
print(f"\n主档 {len(master)} 行 → 当前覆盖 {ncov} ({ncov*100//len(master)}%)   未覆盖 {len(master)-ncov}")
print(f"对比: profile 快照(旧)标 rewritten=True 仅 {sum(m['old_rew'] for m in master)}  →  本轮较旧快照新覆盖 {ncov - sum(m['old_rew'] for m in master)} 项")

# 未覆盖分类：有真帧可验 vs 零样本只能合成
unc = [m for m in master if not m['cov']]
obs_true = [m for m in unc if m['observed']]
obs_false = [m for m in unc if not m['observed']]

# 关键判别：未覆盖项的 head 是否在别处注册过（粒度不一致 vs 真·空白）
heads_registered = set(h for (h, s) in registry)          # 出现过任意 key 的 head
heads_wild = set(h for (h, s) in registry if s is None)    # 已注册为 head 级通配的 head
def subs_of(h): return sorted(s for (hh, s) in registry if hh == h and s is not None)

cat_A, cat_B, cat_C = [], [], []
for m in unc:
    h = m['head']
    if h not in heads_registered:
        cat_A.append(m)                                   # 真·空白：该 head 任何 handler 都没有
    elif m['sub'] != '-':
        cat_B.append(m)                                   # head 在但此 sub 未命中（漏分 sub）
    else:
        cat_C.append(m)                                   # sub='-' 但重写版按具体 sub 注册（粒度存疑）

sql_like = [m for m in unc if m['grp'] or m['sql'].startswith(('select','exec','insert','update','delete','S_Query','WZ'))]
print(f"\n未覆盖 {len(unc)} 项分解:")
print(f"  有真帧可交叉验证 (observed=True): {len(obs_true)}   ← 最该做, 能打 A/B 证伪")
print(f"  零样本只能合成帧 (observed=False): {len(obs_false)}   ← 无独立验证, 风险最高")
print(f"\n按'差在哪'再切一刀:")
print(f"  A 真·空白(head 完全没注册): {len(cat_A)}")
print(f"  B head 在、此项 sub 未命中  : {len(cat_B)}")
print(f"  C 粒度存疑(profile 记 head 级、重写按具体 sub 注册): {len(cat_C)}")
print("     C 明细(需人判 byte[6] 是真 sub 还是协议数据):")
for m in sorted(cat_C, key=lambda x: x['head']):
    print(f"       0x{m['head']:02X}/-  →  重写版已注册 sub: {[('0x%02X'%s) for s in subs_of(m['head'])]}  observed={m['observed']}")

# 写出 TSV (含分类列)
with open(os.path.join(ROOT,"_gap_recon.tsv"),"w",encoding="utf-8",newline="") as w:
    wr=csv.writer(w,delimiter='\t'); wr.writerow(["cat","head","sub","observed","sqlgrp","recovered","size"])
    for tag,lst in (("A",cat_A),("B",cat_B),("C",cat_C)):
        for m in sorted(lst,key=lambda x:(x['head'],x['sub'])):
            wr.writerow([tag, f"0x{m['head']:02X}", m['sub'], m['observed'], m['grp'], m['sql'][:60], m['size']])
print("\n未覆盖明细已写 _gap_recon.tsv (A/B/C 分类)")

print("\n=== A 真·空白 · 有真帧可验 (第一优先) ===")
for m in sorted([x for x in cat_A if x['observed']],key=lambda x:x['head']):
    print(f"  0x{m['head']:02X}/{m['sub']:<6} {m['sql'][:50]}")
print("\n=== A 真·空白 · 零样本 (第二优先, 只能合成帧) ===")
for m in sorted([x for x in cat_A if not x['observed']],key=lambda x:x['head']):
    print(f"  0x{m['head']:02X}/{m['sub']:<6} grp={m['grp'][:20]:<20} {m['sql'][:40]}")


print("\n=== 有真帧可验的未覆盖项 (优先) ===")
for m in sorted(obs_true,key=lambda x:(x['head'],x['sub'])):
    print(f"  0x{m['head']:02X}/{m['sub']:<6} grp={m['grp']:<22} {m['sql'][:40]}")
