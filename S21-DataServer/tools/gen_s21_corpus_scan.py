#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""步骤 A / 共两步：从 **S21** 的 DataServer 镜像里抽取"有语义的"字符串（SQL + 日志前缀）。

为什么需要这一步（2026-09-13 事故）
------------------------------------
`semantic_reconcile.py` 原先读 `reference/MU-S20.2-3-server_re/decompiled/DataServer/`
下的语料 —— 那是 **S20.2-3** 的 DataServer，与 `dump/unpacked_dataserver.exe`（S21.1-2）
**是两份不同的二进制**。实测把 S20 串表的 11,963 条地址映射到 S21 镜像上逐字节比对：
**只有 3 条偶然命中（0%）**。于是"函数→串→子系统"整条归属链都算在了错误的地址空间上，
而它**不报错、不少读**，只安静地给出一份"看着合理、实则来自另一个版本"的账。

本脚本 + `gen_s21_corpus_xref.py` 重建同版本语料；`semantic_reconcile.py` 启动时会做
地址命中率自检（应 ≈100%），不符即中止。

为什么不用 `idautils.Strings()`
-------------------------------
IDA 的字符串列表按默认选项只认 3,006 条；而本工具需要的是**全量 ASCII 串**里
带 SQL/日志前缀的那批。两者口径不同会让账无法对比，故这里自己做原始扫描。

用法
----
    python S21-DataServer/tools/gen_s21_corpus_scan.py
    # 再用 IDA 跑步骤 B：
    #   $env:IDADIR='D:\\ida93sp2'
    #   & 'D:\\ida93sp2\\idat.exe' -A -S"<repo>\\S21-DataServer\\tools\\gen_s21_corpus_xref.py" `
    #       -L"<log>" 'D:\\ida93sp2\\test_ds.i64'

输出：`reverse-artifacts/analysis_outputs/ds21_strings.json`（供步骤 B 与对账工具使用）
"""

import json
import os
import re
import struct

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
EXE = os.path.join(ROOT, "dump", "unpacked_dataserver.exe")
OUT = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs", "ds21_strings.json")

MINLEN = 8
SQL = re.compile(rb"(SELECT|INSERT\s+INTO|UPDATE|DELETE\s+FROM|EXEC|EXECUTE|\{\s*CALL)\s", re.I)
PREFIX = re.compile(rb"^\[[A-Za-z][A-Za-z0-9 _/-]{1,30}\]")


def pe_meta(data):
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    nsec = struct.unpack_from("<H", data, pe + 6)[0]
    optsz = struct.unpack_from("<H", data, pe + 20)[0]
    opt = pe + 24
    imagebase = struct.unpack_from("<Q", data, opt + 24)[0]
    st = opt + optsz
    secs = []
    for i in range(nsec):
        o = st + i * 40
        vs, va, rs, raw = struct.unpack_from("<IIII", data, o + 8)
        secs.append((va, rs, raw))
    return imagebase, secs


def main():
    data = open(EXE, "rb").read()
    imagebase, secs = pe_meta(data)

    def off2rva(off):
        for va, rs, raw in secs:
            if raw <= off < raw + rs:
                return va + (off - raw)
        return None

    runs, cur, start = [], bytearray(), 0
    for i, b in enumerate(data):
        if 0x20 <= b < 0x7F or b == 9:
            if not cur:
                start = i
            cur.append(b)
        else:
            if len(cur) >= MINLEN:
                runs.append((start, bytes(cur)))
            cur = bytearray()
    if len(cur) >= MINLEN:
        runs.append((start, bytes(cur)))

    out = []
    for off, raw in runs:
        if not (SQL.search(raw) or PREFIX.match(raw)):
            continue
        rva = off2rva(off)
        if rva is None:
            continue
        out.append({"va": imagebase + rva, "text": raw.decode("latin1")})

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, indent=0)
    print(f"[步骤 A] ASCII 串 {len(runs)} 条 -> 有语义 {len(out)} 条  imagebase=0x{imagebase:X}")
    print(f"[步骤 A] 输出 {os.path.relpath(OUT, ROOT)}（接着用 IDA 跑 gen_s21_corpus_xref.py）")


if __name__ == "__main__":
    main()
