"""扫描 S21-JoinServer/src 的零生产调用者方法（排除 SelfTest* 文件）。

用途：找出"已实装但没有任何生产路径调用"的代码 —— 这是 JoinServer
这类重写工程里最常见的隐性缺口（编译过、台架绿、线上永不触发）。
"""
import glob
import os
import re

SRC = os.path.join("S21-JoinServer", "src")

files = sorted(glob.glob(os.path.join(SRC, "*.cs")))
texts = {f: open(f, encoding="utf-8", errors="replace").read() for f in files}

METH_RE = re.compile(
    r"^\s*(?:public|private|internal|protected)\s+"
    r"(?:static\s+|async\s+|sealed\s+|override\s+|virtual\s+|readonly\s+|partial\s+|extern\s+)*"
    r"([A-Za-z_][\w<>\[\],\.\? ]*?)\s+([A-Za-z_]\w*)\s*[(<]",
    re.M,
)

SKIP_NAMES = {"Main", "Dispose", "DisposeAsync", "GetHashCode", "Equals", "ToString",
              "ConfigureAwait", "GetAwaiter", "GetResult", "MoveNext", "Deconstruct"}

defs = []
for f, t in texts.items():
    for m in METH_RE.finditer(t):
        rt, name = m.group(1).strip(), m.group(2)
        line = t[: m.start()].count("\n") + 1
        defs.append((f, name, line, rt))

prod_text = {f: t for f, t in texts.items() if "SelfTest" not in os.path.basename(f)}
prod_all = "\n".join(prod_text.values())

rows = []
for f, name, line, rt in defs:
    if name in SKIP_NAMES:
        continue
    hits = len(re.findall(r"(?<![\w])" + re.escape(name) + r"\s*[(<]", prod_all))
    ndef = sum(1 for ff, nn, _l, _r in defs if nn == name)
    if hits - ndef <= 0:
        rows.append((os.path.basename(f), name, line, rt))

rows = sorted(set(rows))
print(f"方法定义总数 {len(defs)}，零生产调用者 {len(rows)} 条")
print(f"{'文件':32s} {'方法':40s} {'行':>6s}  返回类型")
for f, name, line, rt in rows:
    print(f"{f:32s} {name:40s} {line:6d}  {rt}")
