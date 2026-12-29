#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""生成每个 head 的档案：head → 函数 → SQL → 表（三层链 BFS 展开）。

回答的问题：**"第 N 号 head 到底碰哪些表、由哪几个函数经手"** ——
把"一个一个 case 去读反编译"的手工活变成可复跑的生成物。

数据源（全部 S21 口径，理由见 DataServer_语义覆盖对账 §五）：
  S21/_s21_re/_dispatcher_296e0.txt          分发器伪码
  <IDA 目录>\ds_dispatch.json                  23 个中间层函数（sqls / sql_children / upstream）
  <IDA 目录>\ds_decomp.json                    195 个含 SQL 的函数（sql / callers）
  reverse-artifacts/.../ds_dispatcher_profile.tsv   296 项主档（交叉核对）

输出：S21-DataServer/docs/head_dossier.tsv

⚠ 两个已踩过的坑（都属"解析器静默丢数据"，不报错）：
  1) **case 标签是十进制与十六进制混排的** —— IDA 把 `case 0:`…`case 9:` 按十进制打印，
     `case 0xA:` 起才是十六进制。只匹配 `0x` 的正则会**静默丢掉 head 0x00–0x09 共 10 个**。
  2) **必须 BFS 到底，不能只取一层** —— case 常常只调一个枢纽，真正的 SQL 在枢纽的下游
     （`0xE0` 只取一层会从 22 条 SQL 掉到 5 条）。

用法：仓库根执行 `python S21-DataServer/tools/gen_head_dossier.py`

依赖 IDA 目录（自动探测，见 `_find_ida_dir`）下的两份 JSON。它们由 IDA 会话产出；若缺失，可用
`gen_s21_corpus_*.py` 的同类思路重建（本脚本会在缺失时明确报错，不会静默降级）。
"""

import collections
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
ANALYSIS = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs")
DISP = os.path.join(ROOT, "S21", "_s21_re", "_dispatcher_296e0.txt")
PROF = os.path.join(ANALYSIS, "ds_dispatcher_profile.tsv")
OUT = os.path.join(ROOT, "S21-DataServer", "docs", "head_dossier.tsv")


def _find_json_dir():
    """定位 ds_dispatch.json / ds_decomp.json 所在目录。

    2026-09-13 起这两份**已并入仓库**（`reverse-artifacts/analysis_outputs/`），
    所以正常情况下**不需要 IDA 安装** —— 本工具对仓库已自洽。
    保留对旧 IDA 目录的回退，只为兼容尚未搬迁的环境。

    ⚠ 路径必须**纯 ASCII**。放在含中文的目录下（例如 `…\\MU单机\\ida93sp2`）
    会让 IDA 启动即报 "IDADIR ... broken or incomplete installation"。
    """
    env = os.environ.get("MU_IDA_DIR")
    for c in ([ANALYSIS] if not env else [env, ANALYSIS]) + [r"D:\ida93sp2", r"C:\IDA93sp2"]:
        if c and os.path.exists(os.path.join(c, "ds_dispatch.json")):
            return c
    return None


IDA = _find_json_dir()

# 十进制或十六进制都认（坑 1）
RE_CASE = re.compile(r"^    case (?:0x([0-9A-Fa-f]+)|(\d+)):")
RE_SUB = re.compile(r"\b(sub_[0-9A-Fa-f]{6,})\b")
RE_SQL_LIT = re.compile(r'"((?:SELECT|INSERT|UPDATE|DELETE|EXEC)[^"]{4,200})"')
RE_TABLE = re.compile(
    r"(?:FROM|INTO|UPDATE|JOIN|EXEC)\s+(?:\[?dbo\]?\.)?\[?([A-Za-z_][A-Za-z0-9_]{2,60})\]?",
    re.I)
NOT_TABLE = {"SELECT", "WHERE", "VALUES", "SET", "INTO", "FROM"}


def main():
    if IDA is None:
        print("[致命] 找不到 ds_dispatch.json / ds_decomp.json。")
        print("       已并入仓库: reverse-artifacts/analysis_outputs/；也可用 $MU_IDA_DIR 指定")
        print("       这两份 JSON 是仓库资产，随仓库一起走，不该缺失。")
        
        return 2
    for p in (DISP, PROF,
              os.path.join(IDA, "ds_dispatch.json"),
              os.path.join(IDA, "ds_decomp.json")):
        if not os.path.exists(p):
            print(f"[致命] 缺少输入: {p}")
            return 2

    dec = {int(x["ea"], 16): x for x in
           json.load(open(os.path.join(IDA, "ds_decomp.json"), encoding="utf-8"))["funcs"]}
    mid = {int(x["ea"], 16): x for x in
           json.load(open(os.path.join(IDA, "ds_dispatch.json"), encoding="utf-8"))["mid"]}

    # callee 图：由 callers 反演（坑 2 —— BFS 要用它走到底）
    callees = collections.defaultdict(set)
    for ea, x in dec.items():
        for c in (x.get("callers") or []):
            callees[int(c, 16)].add(ea)
    for ea, x in mid.items():
        for ch in (x.get("sql_children") or []):
            callees[ea].add(int(ch, 16))

    def sql_of(ea):
        out = list(dec.get(ea, {}).get("sql") or [])
        out += list(mid.get(ea, {}).get("sqls") or [])
        return out

    lines = open(DISP, encoding="utf-8", errors="replace").read().split("\n")
    cases = []
    for i, l in enumerate(lines):
        m = RE_CASE.match(l)
        if m:
            cases.append((i, int(m.group(1), 16) if m.group(1) else int(m.group(2), 10)))
    print(f"[1] 分发器外层 case {len(cases)} 个（含十进制标签）")

    rows = []
    for n, (li, h) in enumerate(cases):
        e = cases[n + 1][0] if n + 1 < len(cases) else len(lines)
        body = "\n".join(lines[li:e])
        roots = sorted({int(x[4:], 16) for x in RE_SUB.findall(body)})
        seen, stack, sqls = set(roots), list(roots), []
        while stack:
            cur = stack.pop()
            sqls += sql_of(cur)
            for nx in callees.get(cur, ()):
                if nx not in seen and (nx in dec or nx in mid):
                    seen.add(nx)
                    stack.append(nx)
        inline = [m.group(1) for m in RE_SQL_LIT.finditer(body)]
        tables = set()
        for s in sqls + inline:
            for mm in RE_TABLE.finditer(s):
                t = mm.group(1)
                if t.upper() not in NOT_TABLE:
                    tables.add(t)
        rows.append(dict(head=h, n_sql=len(sqls) + len(inline), tables=sorted(tables)))

    prof = collections.defaultdict(lambda: dict(n=0, grp=set(), obs=0))
    with open(PROF, encoding="utf-8-sig") as f:
        f.readline()
        for line in f:
            c = [x.strip('"') for x in line.rstrip("\n").split("\t")]
            if len(c) < 10:
                continue
            hh = int(c[0], 16)
            prof[hh]["n"] += 1
            if c[5]:
                prof[hh]["grp"].add(c[5])
            if c[9] == "True":
                prof[hh]["obs"] += 1

    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("head\tsub_count\tobserved_subs\tn_sql\ttables\tsqlgrp_profile\n")
        for r in rows:
            p = prof[r["head"]]
            f.write(f"0x{r['head']:02X}\t{p['n']}\t{p['obs']}\t{r['n_sql']}\t"
                    f"{';'.join(r['tables'])}\t{';'.join(sorted(p['grp']))}\n")

    print(f"[2] 写出 {os.path.relpath(OUT, ROOT)}")
    print(f"[3] 覆盖 head {len(rows)}；主档有而此处无: "
          f"{sorted(set(prof) - {r['head'] for r in rows}) or '无'}")
    bad = [r for r in rows if r["n_sql"] == 0 and prof[r["head"]]["grp"]]
    print(f"[4] 断链（主档标了 sqlgrp 但收不到 SQL）: {len(bad)}"
          + ("" if not bad else "  -> " + ", ".join(f"0x{r['head']:02X}" for r in bad)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
