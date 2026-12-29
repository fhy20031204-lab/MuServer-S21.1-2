import io, os, re, subprocess, sys, itertools, collections

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # 仓库根（2026-09-24 换机订正：随本文件位置推导，原为写死旧机 C 盘桌面路径）
files = subprocess.run(["git", "ls-files", "*.md"], cwd=REPO, capture_output=True, text=True,
                       encoding="utf-8").stdout.split("\n")
files = [f for f in files if f.strip() and not f.startswith("reference/")]

def load(f):
    return io.open(os.path.join(REPO, f), encoding="utf-8").read().split("\n")

def norm(ln):
    s = ln.strip()
    if len(s) < 12:
        return None
    if s.startswith("|---") or set(s) <= set("-|: "):
        return None
    if s in ("```", "---", "***"):
        return None
    s = re.sub(r"\s+", " ", s)
    return s

docs = {f: load(f) for f in files}
normlines = {f: set(x for x in (norm(l) for l in ls) if x) for f, ls in docs.items()}

print("=" * 72)
print("A. 文档两两相似度（行集合 Jaccard，去表格线/短行）")
print("=" * 72)
pairs = []
for a, b in itertools.combinations(files, 2):
    A, B = normlines[a], normlines[b]
    if not A or not B:
        continue
    inter = len(A & B)
    if inter < 3:
        continue
    j = inter / len(A | B)
    cov = inter / min(len(A), len(B))
    pairs.append((cov, j, inter, a, b))
pairs.sort(reverse=True)
for cov, j, inter, a, b in pairs[:22]:
    print(f"  重叠{inter:4d}行  J={j:.2f}  小者覆盖率={cov:.0%}  {a}")
    print(f"{'':34s}  <->  {b}")

print()
print("=" * 72)
print("B. 跨文档重复段落（连续 >=4 行的规范化块，出现在 >=2 份文档）")
print("=" * 72)
blocks = collections.defaultdict(set)
for f, ls in docs.items():
    nl = [norm(l) for l in ls]
    n = len(nl)
    for i in range(n):
        if not nl[i]:
            continue
        for w in (4,):
            if i + w <= n and all(nl[i:i + w]):
                blocks[tuple(nl[i:i + w])].add(f)
dups = {k: v for k, v in blocks.items() if len(v) >= 2}
seen = set()
out = []
for k, v in dups.items():
    key = k[0][:40]
    if key in seen:
        continue
    seen.add(key)
    out.append((len(v), v, k))
out.sort(key=lambda x: -x[0])
for nf, v, k in out[:20]:
    print(f"  [{nf} 份] {k[0][:78]}")
    for f in sorted(v):
        print(f"        - {f}")
print()
print(f"合计：{len(files)} 份文档；高度重复对(小者覆盖>=40%) {sum(1 for c,_,_,_,_ in pairs if c>=0.4)} 对；"
      f"跨文档重复块 {len(dups)} 处")
