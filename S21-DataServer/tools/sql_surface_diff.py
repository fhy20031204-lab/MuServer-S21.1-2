#!/usr/bin/env python3
"""DS SQL 面覆盖对差 —— 原版二进制里的 SQL 对象 vs 我方源码，**机器对**。

为什么有它（2026-10-17 审计轮立）：

  本仓的 DS 覆盖账（`semantic_reconcile_*.tsv` / `gap_reconcile.py`）是按**分发表 head/sub**
  记账的，回答的是「这个码有没有 handler」。它**不回答另一个问题**：
  「原版碰过的表/存储过程，我方是不是一个都没碰」。
  这两件事会分叉 —— 一个 head 可以有 handler、handler 也有 SQL，但**表不一样**。

  本轮实测：原版二进制里有 **504 条**不同 SQL、**167 个**不同表/过程对象；
  用本工具对差后，我方源码里**完全没出现过**的对象只剩 4 个、只在注释里的 1 个。
  没有这个工具时，这个结论只能靠人肉 grep。

口径（写死在这里，文档不复制）：

  原版侧  = 扫 `dump/unpacked_dataserver.exe` 的 ASCII 串，取以 SELECT/INSERT/UPDATE/DELETE/EXEC/MERGE
            开头的（≥16 字节）。★ 这是**反汇编之外的第二种一手源**：SQL 是编译期常量，不会被优化掉。
  我方侧  = 扫 `S21-DataServer/src/**/*.cs`，**三种写法都要认**（这是本工具的第一个教训）：
            ① `CommandText = "…"`（含 `+` 拼接）· ② 任何以动词开头的字符串字面量
            ③ **声明式 proc 名**：`ProcName => "WZ_…"` / 构造函数实参里的 `"WZ_…"`（如
              `new CResetInfoHandler(0x00, "WZ_GetResetInfo", …)`）
  对象抽取 = `(FROM|INTO|UPDATE|JOIN|EXEC|DELETE)\\s+(名字)`
  归一化  = `%d/%I64d/%s` 与 `?` 与 `@name` 等价；`DELETE FROM X` == `DELETE X`；大写；压空白。

判据分两级（**硬**优先）：

  L1 **符号级**：原版对象名在我方源码（含字符串与注释）里**是否出现过**。
     ⇒ 没出现 = 真缺口（我方压根不知道有这个东西）。
     ⚠ 已知假阴性：**表名与类名撞车**（`BattlePassSchedule` 既是表也是我方类名）⇒ L1 会误判为已覆盖。
  L2 **SQL 级**：归一化后逐条比对 ⇒ 只能看「有多少条写法一致」，**不判对错**（写法差异不是缺陷）。

用法：
  python S21-DataServer/tools/sql_surface_diff.py            # 人读
  python S21-DataServer/tools/sql_surface_diff.py --list     # 逐条列真缺口对象
  python S21-DataServer/tools/sql_surface_diff.py --json out.json

退出码：0 = 跑完（本工具是**面**不是门：没有可辩护阈值）；2 = 缺原版二进制，无法判定。
"""
import glob
import io
import json
import os
import re
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
BINARY_REL = "dump/unpacked_dataserver.exe"
SRC_GLOB = "S21-DataServer/src/**/*.cs"

VERB = r'(?:SELECT|INSERT|UPDATE|DELETE|EXEC|MERGE)'
PLACEHOLDER = re.compile(r'%[-0-9.]*(?:I64d|I64u|I64|ld|d|s|u|x|X|f)')
CALL_FORM = re.compile(r'^\{\s*CALL\s+([A-Za-z_]\w*)\s*\(([^)]*)\)\s*\}$', re.I)
OBJECT_RE = re.compile(r'(?:FROM|INTO|UPDATE|JOIN|EXEC|DELETE)\s+([A-Za-z_][\w\.]*)')
PROC_DECL = re.compile(r'"([A-Z][A-Z0-9_]{5,})"')          # 形如 WZ_GETRESETINFO 的大写过程名
NOISE = {'SELECT', 'VALUES', 'SET', 'WHERE', 'AND', 'OR', 'TOP', 'FROM', 'BY', 'AS'}


def normalize(sql):
    text = sql.strip()
    call = CALL_FORM.match(text)
    if call:
        params = [p for p in call.group(2).split(',') if p.strip()]
        text = 'EXEC %s %s' % (call.group(1), ','.join('?' * len(params)) if params else '')
    text = PLACEHOLDER.sub('?', text)
    text = re.sub(r"'\s*\?\s*'", '?', text)
    text = re.sub(r'"\s*\?\s*"', '?', text)
    text = re.sub(r'@\w+', '?', text)
    text = re.sub(r'\?{2,}', '?', text)
    text = re.sub(r'\s+', ' ', text).strip().rstrip(';')
    text = re.sub(r'\s*([(),=<>])\s*', r'\1', text).upper()
    return re.sub(r'^DELETE FROM ', 'DELETE ', text)


def original_surface():
    path = os.path.join(ROOT, BINARY_REL)
    if not os.path.exists(path):
        print("⛔ 找不到原版二进制：%s ⇒ **无法判定**（不猜）" % BINARY_REL)
        raise SystemExit(2)
    data = open(path, 'rb').read()
    found = set()
    for m in re.finditer(rb'[\x20-\x7E]{16,}', data):
        raw = m.group()
        if re.match(rb'\s*' + VERB.encode(), raw, re.I):
            found.add(normalize(raw.decode('ascii', 'replace')))
    return found


def our_surface():
    statements = set()
    literals = []
    for path in glob.glob(os.path.join(ROOT, SRC_GLOB), recursive=True):
        text = io.open(path, encoding='utf-8', errors='replace').read()
        literals.extend(re.findall(r'"([^"]*)"', text))
        for m in re.finditer(r'CommandText\s*=\s*((?:"[^"]*"\s*(?:\+\s*)?)+)', text):
            joined = ''.join(re.findall(r'"([^"]*)"', m.group(1)))
            if re.match(r'\s*(\{|' + VERB + r')', joined, re.I):
                statements.add(normalize(joined))
        for m in re.finditer(r'"(\{[^"]{6,120}\}|' + VERB + r'\b[^"]{10,400})"', text):
            statements.add(normalize(m.group(1)))
    # ③ 声明式 proc 名（`ProcName =>` / 构造函数实参）：只记「这个名字被用过」
    procs = {p.upper() for p in PROC_DECL.findall('\n'.join(literals))}
    return statements, literals, procs


def objects_of(statements):
    result = set()
    for sql in statements:
        for name in OBJECT_RE.findall(sql):
            upper = name.upper()
            if upper not in NOISE:
                result.add(upper)
    return result


def main(argv):
    want_list = '--list' in argv
    orig_statements = original_surface()
    ours_statements, ours_literals, ours_procs = our_surface()

    orig_objects = objects_of(orig_statements)
    our_objects = objects_of(ours_statements) | ours_procs

    literal_blob = '\n'.join(ours_literals).upper()
    source_blob = literal_blob          # 注释不参与：只认字符串字面量，避免「注释里提过」冒充覆盖
    for path in glob.glob(os.path.join(ROOT, SRC_GLOB), recursive=True):
        source_blob += '\n' + io.open(path, encoding='utf-8', errors='replace').read().upper()

    hard_missing = []
    comment_only = []
    for name in sorted(orig_objects):
        pattern = re.compile(r'(?<![A-Z0-9_])' + re.escape(name) + r'(?![A-Z0-9_])')
        if not pattern.search(source_blob):
            hard_missing.append(name)
        elif not pattern.search(literal_blob):
            comment_only.append(name)

    print("DS SQL 面覆盖对差（口径见本脚本 docstring）")
    print()
    print("  原版 SQL 语句      %d 条（去重）" % len(orig_statements))
    print("  原版表/过程对象    %d 个" % len(orig_objects))
    print("  我方 SQL 语句      %d 条（三种写法合并）" % len(ours_statements))
    print("  我方对象           %d 个" % len(our_objects))
    print()
    print("  L1 符号级：原版对象在**我方源码里完全没出现** = %d 个" % len(hard_missing))
    for name in hard_missing:
        print("      ⛔ %s" % name)
    print("      只在注释里出现、不在任何字符串字面量里 = %d 个" % len(comment_only))
    for name in comment_only:
        print("      ⚠ %s" % name)
    print()
    common = orig_statements & ours_statements
    print("  L2 SQL 级：归一化后逐条相等 = %d 条（这只是写法一致数，**不判对错**）" % len(common))
    print()
    if want_list:
        print("  ---- 原版独有语句（前 40；写法差异也会落这里）----")
        for sql in sorted(orig_statements - ours_statements)[:40]:
            print("    ", sql[:140])

    if '--json' in argv:
        out = argv[argv.index('--json') + 1]
        json.dump({
            "original_statements": len(orig_statements),
            "original_objects": sorted(orig_objects),
            "hard_missing": hard_missing,
            "comment_only": comment_only,
            "ours_statements": len(ours_statements),
        }, open(out, 'w', encoding='utf-8'), ensure_ascii=False, indent=2)
        print("\n  JSON 已写 %s" % out)
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
