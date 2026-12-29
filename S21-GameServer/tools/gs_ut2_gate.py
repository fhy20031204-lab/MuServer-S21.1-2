#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_ut2_gate.py —— U-T2「原版不回帧」判据门（刀21）。

## 它守什么

`docs/gs_sub_overlay.tsv` 里每一条 `U-T2` 都必须**同时**满足三条（口径见
`docs/U-T2_原版不回帧_2026-10-19.md` §一）：

  ① **handler 体内零发送调用**（`sub_14048E280` / `sub_1404DF4C0`）
  ② **直接调用图 ≤6 跳到不了任何发送器**
  ③ **调用子树里没有可能到达发送器的间接调用** ——
     子树零间接站点，或每个站点都是 `mem` 且槽落在 **PE 导入地址表（IAT）** 内
     （IAT 槽 = 外部 DLL 函数，不可能是本进程的发送器）

## 为什么要有这道门

`gs_unit_ledger.py` **只信 overlay**：谁写一行 `U-T2`，它就记一条终态。
本门是那张表的**唯一机检**——把「不回帧」从人工断言变成可复算的判据。

## 数据源

| 源 | 用途 |
|---|---|
| `docs/gs_unit_ledger.tsv` | U-T2 单元清单 + handler 地址 |
| `ida_pseudo/GameServer_pseudo` | ① 判据（handler 体内发送调用） |
| `.ida-mcp/_r117_callgraph_edges.tsv` | ② ③ 判据（调用图） |
| `.ida-mcp/_vtable_export.json` | ③ 判据（间接调用站点） |
| `dump/unpacked_GameServer.exe` | ③ 判据（IAT 精确范围；缺件时退化为段级近似） |

用法：
    python S21-GameServer/tools/gs_ut2_gate.py            # 门：全过 0 / 有失败 1
    python S21-GameServer/tools/gs_ut2_gate.py --probe 0xBF/0D   # 单查（不改任何东西）
    python S21-GameServer/tools/gs_ut2_gate.py --quiet    # 只打结论

退出码：0 全过 · 1 有 U-T2 行不达标 · 2 数据源缺失
"""
from __future__ import annotations

import argparse
import csv
import io
import json
import os
import struct
import sys
from collections import defaultdict, deque

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
GS = os.path.join(ROOT, "S21-GameServer")
DOCS = os.path.join(GS, "docs")
LEDGER = os.path.join(DOCS, "gs_unit_ledger.tsv")
PSEUDO = os.path.join(ROOT, "ida_pseudo", "GameServer_pseudo")
EDGES = os.path.join(ROOT, ".ida-mcp", "_r117_callgraph_edges.tsv")
EXPORT = os.path.join(ROOT, ".ida-mcp", "_vtable_export.json")
EXE = os.path.join(ROOT, "dump", "unpacked_GameServer.exe")

SENDERS = {0x14048E280, 0x1404DF4C0}
MAXDEPTH = 6
# 缺 dump/ 时的退化范围：重建 PE 里 .text 之后那段（RVA 0x515000 起）的前 0x1000 字节。
# ⚠ 这只是**段级近似**，门会在输出里标明「近似」；有 dump/ 时一律走 IDT 精确解析。
IAT_FALLBACK = [(0x140515000, 0x140516000)]

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(errors="replace")
    except (AttributeError, ValueError):
        pass


# ── 数据源 ────────────────────────────────────────────────────────────
def load_lib():
    lib = {}
    if not os.path.isdir(PSEUDO):
        return lib
    for p in sorted(os.listdir(PSEUDO)):
        if not p.endswith(".json"):
            continue
        with io.open(os.path.join(PSEUDO, p), encoding="utf-8", errors="replace") as fh:
            lib.update({int(k, 16): v for k, v in json.load(fh).items() if isinstance(v, str)})
    return lib


def load_adj():
    adj = defaultdict(set)
    if not os.path.exists(EDGES):
        return adj
    with io.open(EDGES, encoding="utf-8-sig") as fh:
        r = csv.reader(fh, delimiter="\t")
        next(r, None)
        for row in r:
            if len(row) >= 2:
                adj[int(row[0], 16)].add(int(row[1], 16))
    return adj


def _ea_of(s):
    """台账 handler 列有两种写法：`sub_1403bc970`（小写 hex）与 `0x1403BC970`。"""
    s = (s or "").strip()
    if s.startswith("sub_"):
        return int(s[4:], 16)
    if s.startswith("0x") or s.startswith("0X"):
        return int(s, 16)
    return 0


def load_ut2(ledger=LEDGER):
    """→ [(unit, handler_ea)]，只取 stage 以 U-T2 开头的行。"""
    out = []
    with io.open(ledger, encoding="utf-8-sig") as fh:
        for row in csv.reader(fh, delimiter="\t"):
            if not row or row[0].startswith("#") or row[0] == "unit":
                continue
            if len(row) < 9 or not row[8].startswith("U-T2"):
                continue
            out.append((row[0], _ea_of(row[7] if len(row) > 7 else "")))
    return out


# ── PE 导入表（IAT 精确范围）──────────────────────────────────────────
def iat_ranges(path):
    """解析 PE 的 Import Directory，返回 (image_base, [(start_va, end_va)])。"""
    with open(path, "rb") as fh:
        d = fh.read()
    e = struct.unpack_from("<I", d, 0x3C)[0]
    if d[e:e + 4] != b"PE\0\0":
        raise ValueError("不是 PE")
    coff = e + 4
    nsec = struct.unpack_from("<H", d, coff + 2)[0]
    optsz = struct.unpack_from("<H", d, coff + 16)[0]
    opt = coff + 20
    magic = struct.unpack_from("<H", d, opt)[0]
    if magic == 0x20B:
        base = struct.unpack_from("<Q", d, opt + 24)[0]
        dd = opt + 112
    else:
        base = struct.unpack_from("<I", d, opt + 28)[0]
        dd = opt + 96
    imp_rva, imp_sz = struct.unpack_from("<II", d, dd + 8)
    sec = opt + optsz
    secs = []
    for i in range(nsec):
        o = sec + i * 40
        vsz, va, rsz, rp = struct.unpack_from("<IIII", d, o + 8)
        secs.append((va, max(vsz, rsz), rp))

    def rva2off(rva):
        for va, vsz, rp in secs:
            if va <= rva < va + vsz:
                return rp + (rva - va)
        return -1

    off = rva2off(imp_rva)
    if off < 0:
        return base, []
    out = []
    for _ in range(4096):
        if off + 20 > len(d):
            break
        oft, tds, fc, name_rva, ft = struct.unpack_from("<IIIII", d, off)
        if oft == 0 and ft == 0 and name_rva == 0:
            break
        n = 0
        src = oft or ft
        p = rva2off(src) if src else -1
        if p > 0:
            while n < 4096 and p + 8 * n + 8 <= len(d):
                if struct.unpack_from("<Q", d, p + 8 * n)[0] == 0:
                    break
                n += 1
        if ft:
            start = base + ft
            out.append((start, start + 8 * max(n, 1)))
        off += 20
    return base, out


# ── 图工具 ────────────────────────────────────────────────────────────
def min_depth(adj, start, maxd=MAXDEPTH):
    q, seen = deque([(start, 0)]), {start}
    while q:
        node, d = q.popleft()
        if d >= maxd:
            continue
        for nx in adj.get(node, ()):
            if nx in SENDERS:
                return d + 1
            if nx not in seen:
                seen.add(nx)
                q.append((nx, d + 1))
    return None


def subtree(adj, start, maxd=MAXDEPTH):
    q, seen = deque([(start, 0)]), {start}
    while q:
        node, d = q.popleft()
        if d >= maxd:
            continue
        for nx in adj.get(node, ()):
            if nx not in seen:
                seen.add(nx)
                q.append((nx, d + 1))
    return seen


def in_ranges(ea, rs):
    return any(a <= ea < b for a, b in rs)


# ── 判据 ──────────────────────────────────────────────────────────────
def check_unit(unit, handler, lib, adj, byfunc, iat):
    """→ (ok, [失败原因], 明细 dict)"""
    reasons, det = [], {"subtree": 0, "sites": 0, "iat_sites": 0, "non_iat": []}
    code = lib.get(handler, "")
    # ① 体内零发送
    if not code:
        reasons.append("① handler 不在伪码库（无法核）")
    elif "sub_14048E280" in code or "sub_1404DF4C0" in code:
        reasons.append("① handler 体内**有发送调用**")
    # ② 直接图 ≤6 跳
    d = min_depth(adj, handler) if handler else None
    if d:
        reasons.append("② 直接图 %d 跳可达发送器" % d)
    # ③ 子树无「可能到达发送器的」间接调用
    if handler:
        sub = subtree(adj, handler)
        det["subtree"] = len(sub)
        for f in sub:
            for row in byfunc.get(f, ()):
                det["sites"] += 1
                kind, slot = row[2], int(row[4], 16) if row[4] else 0
                if kind == "mem" and slot and in_ranges(slot, iat):
                    det["iat_sites"] += 1
                else:
                    det["non_iat"].append((f, kind, row[4]))
    if det["non_iat"]:
        reasons.append("③ 子树有 %d 个非 IAT 的间接调用点（首例 0x%X %s %s）"
                       % (len(det["non_iat"]), det["non_iat"][0][0],
                          det["non_iat"][0][1], det["non_iat"][0][2]))
    return (not reasons), reasons, det


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--probe", default=None, help="单查一个单元（如 0xBF/0D），不改任何东西")
    ap.add_argument("--quiet", action="store_true")
    args = ap.parse_args(argv)

    lib = load_lib()
    adj = load_adj()
    if not lib or not adj:
        print("✗ 数据源缺失：伪码库或调用图边表（先跑 gs_ida.py funcs / 检查 .ida-mcp）")
        return 2
    if not os.path.exists(EXPORT):
        print("✗ 缺 %s（先跑 tools/ida_scripts/export_vtable.py）"
              % os.path.relpath(EXPORT, ROOT))
        return 2
    exp = json.load(io.open(EXPORT, encoding="utf-8"))
    byfunc = defaultdict(list)
    for row in exp.get("indirect") or []:
        byfunc[int(row[0], 16)].append(row)

    if os.path.exists(EXE):
        base, iat = iat_ranges(EXE)
        mode = "IDT 精确（%d 段）" % len(iat)
    else:
        base, iat = 0x140000000, IAT_FALLBACK
        mode = "段级近似（缺 dump/unpacked_GameServer.exe）"
    if not args.quiet:
        print("U-T2 判据门 —— IAT 口径：%s" % mode)
        print("  发送器 %d 个 · 调用图 %d caller · 间接站点 %d"
              % (len(SENDERS), len(adj), len(exp.get("indirect") or [])))

    if args.probe:
        u = args.probe.upper()
        h = None
        for unit, ea in load_ut2():
            if unit.upper() == u:
                h = ea
        if h is None:                      # 不在 U-T2 里也能查：从台账全表找
            with io.open(LEDGER, encoding="utf-8-sig") as fh:
                for row in csv.reader(fh, delimiter="\t"):
                    if row and row[0].upper() == u and len(row) > 7:
                        h = _ea_of(row[7]) or None
        if h is None:
            print("✗ 台账里找不到 %s" % u)
            return 2
        ok, reasons, det = check_unit(u, h, lib, adj, byfunc, iat)
        print("  %s handler=0x%X 子树=%d 站点=%d IAT=%d"
              % (u, h, det["subtree"], det["sites"], det["iat_sites"]))
        print("  判决：%s%s" % ("PASS" if ok else "FAIL",
                               "" if ok else " —— " + "；".join(reasons)))
        return 0 if ok else 1

    units = load_ut2()
    if not units:
        print("  没有 U-T2 行 —— 门空过")
        return 0
    bad = 0
    for unit, h in units:
        ok, reasons, det = check_unit(unit, h, lib, adj, byfunc, iat)
        if not ok:
            bad += 1
            print("  [FAIL] %-9s 0x%-10X %s" % (unit, h, "；".join(reasons)))
        elif not args.quiet:
            print("  [ OK ] %-9s 0x%-10X 子树 %-3d 站点 %-2d（IAT %d）"
                  % (unit, h, det["subtree"], det["sites"], det["iat_sites"]))
    if bad:
        print("\nUT2-GATE FAILED —— %d/%d 条 U-T2 不满足判据" % (bad, len(units)))
        return 1
    print("\nUT2-GATE OK —— %d 条 U-T2 全部满足三条判据" % len(units))
    return 0


if __name__ == "__main__":
    sys.exit(main())
