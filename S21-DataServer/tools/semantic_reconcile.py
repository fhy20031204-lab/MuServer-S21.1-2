#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
DataServer 语义覆盖对账（原版类/子系统 × 数据库表 × 重写版 handler）

为什么需要这个工具
------------------
`gap_reconcile.py` 回答的是**报文级**问题："296 个 (head,sub) 里哪些没有 handler？"
它答不了**语义级**问题："原版的哪个业务子系统、哪张表，重写版从来没碰过？"

本工具从三个**互相独立**的锚点重建语义账：

  ① 原版 RTTI（unpacked_dataserver.exe）
     MSVC RTTI 未剥离 → 31 个业务类名（CArcaBattle / CMuunSystem / CWarehouse ...）
     = 原版自己的模块划分，不依赖任何反编译推断。

  ② 原版自带日志前缀（同一 exe 的字符串）
     `[ArcaBattle] DBSelectArcaBattleProc #1 ...` —— 原版给自己的每个 DB 操作打了子系统标签。
     这是**严格锚点**：字符串 → 函数 由 function_string_map.json 给出，无相邻猜测。

  ③ 原版 SQL 语句本身（同一 exe 的字符串）
     `SELECT ... FROM <表>` / `INSERT INTO <表>` / `UPDATE <表>` / `EXEC WZ_xxx`
     → 表级清单，与 ds_dispatcher_profile.tsv 的 sqlgrp 列交叉。

重写版一侧从 handler 源码抽取同样的表名，两侧对撞即得语义缺口。

【不做什么】不使用"vtable 后面紧跟的字符串"这类相邻启发式 ——
实测该方法会错位（CPentagramSystem 与 CPersonalShop 的 vtable 仅相距 0x10，
读到的是同一段字符串），故一律弃用。

用法
----
    python S21-DataServer/tools/semantic_reconcile.py              # 打印摘要
    python S21-DataServer/tools/semantic_reconcile.py --tsv OUT    # 另存机读明细

输出：S21-DataServer/docs/semantic_reconcile_<日期>.tsv（机读）+ 终端摘要。
纯读文件，不需要数据库、不需要起服务端。
"""

import argparse
import collections
import datetime
import json
import os
import re
import struct
import sys

# 仓库根：本脚本位于 <root>/S21-DataServer/tools/ 下三层
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

EXE      = os.path.join(ROOT, "dump", "unpacked_dataserver.exe")
# 语料必须是**与 EXE 同一版本**的。2026-09-13 事故：这里原先指向
# reference/MU-S20.2-3-server_re/decompiled/DataServer/（**S20.2-3**），
# 而 EXE 是 S21.1-2 —— 两份不同二进制，地址对齐 0% 命中。
# 现用从 S21 的 test_ds.i64 重建的语料，并由 verify_corpus() 启动自检。
ANALYSIS = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs")
FSMAP    = os.path.join(ANALYSIS, "ds21_function_strings.json")   # 函数 -> 串（S21）
RSTR     = os.path.join(ANALYSIS, "ds21_strings.json")            # 串表（S21）
DISPATCH = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs", "ds_dispatcher_profile.tsv")
# 分发器伪码：用于补判"case 体内联 SQL"（sqlgrp 列覆盖不到那一类，见 orig_has_sql）
DISP     = os.path.join(ROOT, "S21", "_s21_re", "_dispatcher_296e0.txt")
ALLIDX   = os.path.join(ROOT, "reverse-artifacts", "analysis_outputs", "ds_all_index_named.tsv")
HANDLERS = os.path.join(ROOT, "S21-DataServer", "src", "Handlers")
HOST     = os.path.join(ROOT, "S21-DataServer", "src", "DataServerHost.cs")

# ---------------------------------------------------------------- SQL 解析

# 表名：允许 dbo. 前缀与 [方括号]
IDENT = r"(?:\[?dbo\]?\.)?\[?([A-Za-z_][A-Za-z0-9_]{2,60})\]?"
SQL_TABLE_PATTERNS = [
    ("select", re.compile(r"\bFROM\s+" + IDENT, re.I)),
    ("insert", re.compile(r"\bINSERT\s+INTO\s+" + IDENT, re.I)),
    ("update", re.compile(r"\bUPDATE\s+" + IDENT, re.I)),
    ("delete", re.compile(r"\bDELETE\s+FROM\s+" + IDENT, re.I)),
    ("join",   re.compile(r"\bJOIN\s+" + IDENT, re.I)),
    # 存储过程三种调用写法都要认：
    #   EXEC WZ_X        (原版 T-SQL 字面量)
    #   { CALL WZ_X(?) } (重写版 ODBC 转义语法)
    #   ProcName => "WZ_X" / FillProcInt(conn, "WZ_X", ...) (重写版裸过程名常量)
    ("exec",   re.compile(r"\b(?:EXEC(?:UTE)?|CALL)\s+" + IDENT, re.I)),
    ("proc",   re.compile(r'"\s*' + IDENT + r'\s*"')),
]
# SQL 关键字/伪表名，避免误收
NOT_A_TABLE = {
    "SELECT", "WHERE", "VALUES", "SET", "INTO", "FROM", "TABLE", "AND", "OR",
    "ORDER", "GROUP", "BY", "AS", "ON", "LEFT", "RIGHT", "INNER", "OUTER",
    "TOP", "DISTINCT", "NOT", "NULL", "COUNT", "MAX", "MIN", "SUM", "GETDATE",
    "SYSDATE", "DUAL", "SP_", "SYS", "INFORMATION_SCHEMA", "CALL",
}
def is_table(name):
    if not name:
        return False
    if name.upper() in NOT_A_TABLE:
        return False
    return not name.upper().startswith(("SP_", "SYS", "XP_"))

def is_proc(name):
    """WZ_* 是存储过程名，不是表名。"""
    return name.upper().startswith("WZ_")

# ---------------------------------------------------------------- 插值表名（判据 ④，2026-10-23）

# 盲区病根（docs/semantic_reconcile_2026-10-23.tsv 把 BanChatInfo/BanPostInfo 误标
# rewritten=NO 的成因）：CBanChatPostHandler.cs:39 用
#     string table = _sub == 0x08 ? "BanChatInfo" : "BanPostInfo";
# 再以 $"DELETE FROM {table} …" / $"INSERT INTO {table} …" 组 SQL ——
# SQL_TABLE_PATTERNS 的 FROM/INTO/UPDATE 后面跟的是 `{var}` 而非标识符，整类静默漏收。
# 判据覆盖不到的地方不会报错，只会让"从未碰表"的假行留在账上（本工具 docstring 同款教训）。
#
# 口径：只对**同一段类体**内的插值表名做三级溯源（保守，宁缺勿错）：
#   a) 直接赋值     `table = cond ? "A" : "B";`（CBanChatPostHandler / CharacterHandler）
#   b) foreach 集合 `foreach (var t in Tables)` + `Tables = { "A", "B" }`（CEventInventoryHandler）
#   c) 方法入参     签名里 `string table`，取同段调用实参里的字面量
#                   （CCharacterSelectHandler.SendBanFrame(conn, "BanChatInfo", …)）
# 跨类/动态拼接（查表、配置项）仍解不出 —— 那属于"承认覆盖不到"，不放宽到全文件乱扫。
RE_INTERP_TABLE = re.compile(
    r'\b(DELETE\s+FROM|INSERT\s+INTO|UPDATE|FROM|JOIN)\s+(?:[^{}";]*?\.)?\{(\w+)\}', re.I)
INTERP_KIND = {"delete from": "delete", "insert into": "insert",
               "update": "update", "from": "select", "join": "join"}
RE_SQL_LITERAL = re.compile(r'"([A-Za-z_][A-Za-z0-9_]{2,60})"')


def interp_table_candidates(seg, var):
    """变量名 -> 同段可证字面量表名集合（判据 a/b/c 并集）。解不出就返回空，不猜。"""
    cands = set()
    v = re.escape(var)
    # a) 赋值右侧的字面量
    for m in re.finditer(r'(?<![\w.])' + v + r'\s*=\s*([^;{}]+);', seg):
        for t in RE_SQL_LITERAL.findall(m.group(1)):
            if is_table(t) and not is_proc(t):
                cands.add(t)
    # b) foreach (var v in COLL) + COLL = { "A", "B" }
    for m in re.finditer(r'foreach\s*\(\s*(?:var|string)\s+' + v + r'\s+in\s+([A-Za-z_]\w*)\s*\)', seg):
        coll = re.escape(m.group(1))
        for am in re.finditer(r'\b' + coll + r'\s*=\s*(?:new\s+[\w\[\]]*\s*)?\{([^}]*)\}', seg):
            for t in RE_SQL_LITERAL.findall(am.group(1)):
                if is_table(t) and not is_proc(t):
                    cands.add(t)
    # c) 方法入参：找带该参数的方法名，再取同段调用实参里的字面量
    for sm in re.finditer(r'\b([A-Za-z_]\w*)\s*\([^)]*\bstring\s+' + v + r'\b[^)]*\)', seg):
        meth = re.escape(sm.group(1))
        for cm in re.finditer(meth + r'\s*\(([^;]*)\)\s*;', seg):
            for t in RE_SQL_LITERAL.findall(cm.group(1)):
                if is_table(t) and not is_proc(t):
                    cands.add(t)
    return cands


def resolve_interp_tables(seg, tables):
    """在 extract_tables 的结果上就地补齐插值表名（判据 ④）。"""
    for m in RE_INTERP_TABLE.finditer(seg):
        verb = re.sub(r"\s+", " ", m.group(1).lower())
        kind = INTERP_KIND[verb]
        for t in interp_table_candidates(seg, m.group(2)):
            tables[kind].add(t)
    return tables


def extract_tables(text):
    """从一段文本里抽 SQL 对象名 -> {kind:set()}。'proc' 一类单独归一为存储过程。"""
    out = collections.defaultdict(set)
    for kind, rx in SQL_TABLE_PATTERNS:
        for m in rx.finditer(text):
            t = m.group(1)
            if not is_table(t):
                continue
            if is_proc(t):
                out["proc"].add(t)
            elif kind == "proc":
                continue          # 裸引号常量只认 WZ_ 前缀的过程名
            else:
                out[kind].add(t)
    return out

def looks_like_sql(text):
    if len(text) < 12:
        return False
    u = text.upper()
    if "SELECT " in u or "INSERT INTO" in u or "UPDATE " in u or "DELETE FROM" in u:
        return True
    return bool(re.search(r"\bEXEC(UTE)?\s+(WZ_|SP_|DBO\.)", u))

# ---------------------------------------------------------------- RTTI

def pe_sections(data):
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    nsec = struct.unpack_from("<H", data, pe + 6)[0]
    optsz = struct.unpack_from("<H", data, pe + 20)[0]
    opt = pe + 24
    imagebase = struct.unpack_from("<Q", data, opt + 24)[0]
    sectab = opt + optsz
    secs = []
    for i in range(nsec):
        o = sectab + i * 40
        name = data[o:o + 8].split(b"\0")[0].decode("latin1")
        vsize, va, rsize, raw = struct.unpack_from("<IIII", data, o + 8)
        secs.append(dict(name=name, va=va, vsize=vsize, rsize=rsize, raw=raw))
    return imagebase, secs

def rtti_classes(data, imagebase, secs):
    """返回 {类名: vtable RVA}。COL signature 校验，无相邻启发式。"""
    def off2rva(off):
        for s in secs:
            if s["raw"] <= off < s["raw"] + s["rsize"]:
                return s["va"] + (off - s["raw"])
        return None

    # 候选名：MSVC 业务类形如 .?AVCxxxx@@（排除模板/标准库）
    names = set()
    for m in re.finditer(rb"\.\?AV([A-Za-z_][A-Za-z0-9_]{2,60})@@", data):
        n = m.group(1).decode("latin1")
        if n.startswith("C") and not n.startswith(("CAtl", "CWin")):
            names.add(n)

    td_rva = {}
    for n in names:
        i = data.find((".?AV" + n + "@@").encode())
        if i < 0:
            continue
        r = off2rva(i)
        if r is not None:
            td_rva[n] = r - 16               # TypeDescriptor 结构起点

    tdset = {v: k for k, v in td_rva.items()}
    if not tdset:
        return {}
    u32 = memoryview(data).cast("I")
    col = {}
    for i in range(len(u32) - 1):
        v = u32[i]
        if v in tdset:
            r = off2rva(i * 4)
            if r is None:
                continue
            crva = r - 12
            coff = None
            for s in secs:
                if s["va"] <= crva < s["va"] + s["rsize"]:
                    coff = s["raw"] + (crva - s["va"]); break
            if coff is None:
                continue
            if struct.unpack_from("<I", data, coff)[0] == 1:   # COL signature
                col.setdefault(tdset[v], crva)

    colset = {imagebase + v: k for k, v in col.items()}
    u64 = memoryview(data).cast("Q")
    vt = {}
    for i in range(len(u64) - 1):
        v = u64[i]
        if v in colset:
            r = off2rva(i * 8)
            if r is None:
                continue
            vt.setdefault(colset[v], r + 8)
    return dict(sorted(vt.items(), key=lambda kv: kv[1]))

# ---------------------------------------------------------------- 载入

def load_dispatch():
    rows = []
    with open(DISPATCH, encoding="utf-8-sig") as f:
        hdr = [h.strip('"') for h in f.readline().rstrip("\n").split("\t")]
        for line in f:
            c = [x.strip('"') for x in line.rstrip("\n").split("\t")]
            if len(c) != len(hdr):
                continue
            rows.append(dict(zip(hdr, c)))
    return rows

def load_allindex():
    """addr(int) -> dict(name, head, sub, nsql)"""
    out = {}
    with open(ALLIDX, encoding="utf-8-sig") as f:
        f.readline()
        for line in f:
            c = [x.strip('"') for x in line.rstrip("\n").split("\t")]
            if len(c) < 11:
                continue
            try:
                a = int(c[0], 16)
            except ValueError:
                continue
            out[a] = dict(name=c[2], head=c[4], sub=c[5], nstr=c[9], nsql=c[10])
    return out

def load_fsmap():
    """function va(int) -> {str_va(int): text}，取自 **S21** 口径语料。

    ⚠ 2026-09-13 事故：本工具原先读 reference/MU-S20.2-3-server_re/decompiled/DataServer/
    下那份语料 —— 那是 **S20.2-3** 的 DataServer，与 dump/unpacked_dataserver.exe（S21.1-2）
    是两份不同二进制，**地址对齐实测 0% 命中**（11,963 条串里只有 3 条偶然相同）。
    于是"函数→串→子系统"整条归属链算在了错误的地址空间上。
    现改用 IDA 从 S21 的 test_ds.i64 重建的语料，并由 verify_corpus() 在启动时自检。
    """
    with open(RSTR, encoding="utf-8") as f:
        strtext = {int(e["va"]): e["text"] for e in json.load(f)}
    out = {}
    with open(FSMAP, encoding="utf-8") as f:
        for k, vas in json.load(f).items():
            out[int(k)] = {va: strtext.get(va, "") for va in vas}
    return out

def load_strings():
    with open(RSTR, encoding="utf-8") as f:
        return [(int(e["va"]), e["text"]) for e in json.load(f)]

def verify_corpus(data, imagebase, secs, strings, sample=300):
    """语料版本自检：抽查若干条串，核对 exe 对应地址上确有该文本。

    为什么必须有：D5 那次事故不报错、不少读，只是安静地给出一份"看着合理、
    实则来自另一个版本"的账。缺了这道护栏，同类错误下次还会发生。
    返回 (命中率, 是否通过)。
    """
    import random
    def rva2off(rva):
        for s in secs:
            if s["va"] <= rva < s["va"] + s["rsize"]:
                return s["raw"] + (rva - s["va"])
        return None
    pool = [x for x in strings if 6 <= len(x[1]) <= 64 and x[1].isascii()]
    if not pool:
        return 0.0, False
    pick = random.Random(20260913).sample(pool, min(sample, len(pool)))
    ok = 0
    for va, txt in pick:
        off = rva2off(va - imagebase)
        if off is None:
            continue
        raw = txt.encode("latin-1", "ignore")
        if data[off:off + len(raw)] == raw:
            ok += 1
    rate = ok / max(1, len(pick))
    return rate, rate >= 0.9

# ---------------------------------------------------------------- 重写版一侧

RE_HEAD = re.compile(r"public\s+byte\s+Head\s*=>\s*(0x[0-9A-Fa-f]+|\d+)")
RE_SUBH = re.compile(r"public\s+byte\?\s+SubHead\s*=>\s*(null|0x[0-9A-Fa-f]+|\d+)")


def strip_comments(src):
    """去掉 C# 注释，**但跳过字符串/字符字面量**。

    为什么不能直接用 `re.sub(r"/\\*.*?\\*/", ...)`：本仓 handler 的 `Name` 属性里
    有 `"CSiege81(0x81/*)"` 这种写法 —— 字面量里的 `/*` 会被朴素正则当成块注释起点，
    一路吃到文件末尾的 `*/`，把整个类体抹掉，于是该类被判成"无 SQL"。
    2026-09-13 实测踩到：`CSiege81Handler.cs` 剥离后只剩 575/10978 字符、`CommandText` 计数 0。
    影响面已量化：全仓仅 2 个文件受影响（另一个无 CommandText，未改判）。
    """
    out = []
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        if c == '"':                                  # 普通字符串
            j = i + 1
            while j < n:
                if src[j] == "\\":
                    j += 2
                    continue
                if src[j] == '"':
                    break
                j += 1
            out.append(src[i:j + 1])
            i = j + 1
            continue
        if c == "'":                                  # 字符字面量
            j = i + 1
            while j < n:
                if src[j] == "\\":
                    j += 2
                    continue
                if src[j] == "'":
                    break
                j += 1
            out.append(src[i:j + 1])
            i = j + 1
            continue
        if src.startswith("//", i):
            j = src.find("\n", i)
            j = n if j < 0 else j
            out.append(" ")
            i = j
            continue
        if src.startswith("/*", i):
            j = src.find("*/", i)
            j = n if j < 0 else j + 2
            out.append(" ")
            i = j
            continue
        out.append(c)
        i += 1
    return "".join(out)


def top_level_classes(body):
    """切分"顶层类"片段（第四处判据盲点修复，2026-09-14）。

    类体里嵌套定义的类（如 SqlTemplateHandler 里定义 TParam/TStmt）会让
    "下一个 class 声明"截断外层类的片段——外层类只剩类头，
    CommandText 全落在嵌套类的片段里 → 整类被误判 logonly（实测踩到：
    SqlTemplate 17 键全部被判纯日志，语义有效覆盖不涨）。
    按大括号深度判定：只有深度 0 处的 class 声明才开新片段。
    """
    marks = list(re.finditer(
        r"(?:internal|public)\s+(?:sealed\s+|abstract\s+|static\s+)*class\s+(\w+)\s*(?::\s*([\w<>, .]+))?",
        body))
    def depth_at(pos):
        d = 0
        for ch in body[:pos]:
            if ch == '{':
                d += 1
            elif ch == '}':
                d = max(0, d - 1)
        return d
    tops = [m for m in marks if depth_at(m.start()) == 0]
    out = []
    for i, m in enumerate(tops):
        seg = body[m.start(): tops[i + 1].start() if i + 1 < len(tops) else len(body)]
        out.append((m, seg))
    return out

def load_rewrite():
    """返回 handlers: [ {file, cls, head, sub, tables:set} ]

    扫描 S21-DataServer/src 下全部 .cs（不只 Handlers/），因为注册与部分 SQL
    也出现在 DataServerHost.cs、Repositories/ 等处。
    """
    srcroot = os.path.join(ROOT, "S21-DataServer", "src")
    candidates = []
    for dirpath, dirnames, filenames in os.walk(srcroot):
        dirnames[:] = [d for d in dirnames if d not in ("bin", "obj")]
        for fn in filenames:
            if fn.endswith(".cs"):
                candidates.append(os.path.join(dirpath, fn))

    handlers = []
    for path in sorted(candidates):
        rel = os.path.relpath(path, srcroot).replace("\\", "/")
        src = open(path, encoding="utf-8", errors="replace").read()
        # 去掉注释，避免把注释里的 SQL 当成实现；必须走 strip_comments（跳过字符串字面量）
        body = strip_comments(src)
        # 逐 class 切开：以 class 声明为界
        marks = list(re.finditer(r"(?:internal|public)\s+(?:sealed\s+|abstract\s+|static\s+)*class\s+(\w+)", body))
        if not marks:
            continue
        for i, m in enumerate(marks):
            seg = body[m.start(): marks[i + 1].start() if i + 1 < len(marks) else len(body)]
            cls = m.group(1)
            h = RE_HEAD.search(seg)
            s = RE_SUBH.search(seg)
            handlers.append(dict(
                file=rel, cls=cls,
                head=int(h.group(1), 0) if h else None,
                sub=(None if (not s or s.group(1) == "null") else int(s.group(1), 0)),
                tables=resolve_interp_tables(seg, extract_tables(seg)),   # 判据④：插值表名（2026-10-23）
            ))
    return handlers

def registered_keys():
    """复用 gap_reconcile.py 里**已验证**的注册表解析（183 键 / 0 未解析）。

    为什么不在这里再写一套：两套解析一旦漂移，两份文档就会给出互相矛盾的数字，
    违反本仓"每个数字只有一处承载"的纪律。这里直接把 gap_reconcile 当模块加载，
    静音它的终端输出，取它的 `registry`。
    返回 {(head, sub|None): class_name}
    """
    import contextlib
    import importlib.util
    import io
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "gap_reconcile.py")
    spec = importlib.util.spec_from_file_location("_gap_reconcile_reused", path)
    mod = importlib.util.module_from_spec(spec)
    with contextlib.redirect_stdout(io.StringIO()):
        spec.loader.exec_module(mod)
    return dict(mod.registry)


def handler_quality():
    """class -> 'real' | 'placeholder' | 'logonly'

    判据（去注释后）：
      real        : 类体（或它继承的基类）里出现 CommandText —— 真执行 SQL
      placeholder : 只 `_db.Create()` 开连接 + 记日志，从不执行任何 SQL
      logonly     : 连库都不开

    必须带继承：CSiege80Handlers*.cs 里的写侧子类自己没有 CommandText，
    SQL 在基类 CSiegeWriteHandlerBase 里；只看文件会误判成"没实现"（实测踩到）。
    """
    srcroot = os.path.join(ROOT, "S21-DataServer", "src")
    info = {}                       # cls -> dict(base, has_sql, has_db)
    for dirpath, dirnames, filenames in os.walk(srcroot):
        dirnames[:] = [d for d in dirnames if d not in ("bin", "obj")]
        for fn in filenames:
            if not fn.endswith(".cs"):
                continue
            src = open(os.path.join(dirpath, fn), encoding="utf-8", errors="replace").read()
            body = strip_comments(src)
            for m, seg in top_level_classes(body):
                base = (m.group(2) or "").split(",")[0].strip()
                info[m.group(1)] = dict(
                    base=base,
                    has_sql=("CommandText" in seg),
                    has_db=("_db.Create(" in seg),
                    seg=seg,
                )
    # 继承展开（基类先算，深度有限，迭代到收敛）
    for _ in range(8):
        changed = False
        for cls, d in info.items():
            b = info.get(d["base"])
            if not b:
                continue
            if b["has_sql"] and not d["has_sql"]:
                d["has_sql"] = True; changed = True
            if b["has_db"] and not d["has_db"]:
                d["has_db"] = True; changed = True
        if not changed:
            break
    # 组合展开（2026-09-14 新增，第三处判据盲点）：SQL 藏在同文件的静态/仓储 helper 类里、
    # handler 以 `Helper.` 成员访问或 `new Helper(` 委托 —— 只展开继承会漏读。
    # 实测踩到：CMuRummySave32/35Handler 的 SQL 全在同文件 MuRummyStore（真执行），
    # 类体无 CommandText → 被误判 placeholder，计入了"假覆盖·真缺口"。
    # 引用判据取 `类名.` / `new 类名(` 两种形态，注释已被 strip_comments 剥除，
    # 字符串字面量里的类名不带成员访问点，不会误传播。
    for _ in range(8):
        changed = False
        for cls, d in info.items():
            seg = d.get("seg", "")
            for name, od in info.items():
                if name == cls or name == d["base"]:
                    continue
                if (name + "." in seg) or (("new " + name + "(") in seg):
                    if od["has_sql"] and not d["has_sql"]:
                        d["has_sql"] = True; changed = True
                    if od["has_db"] and not d["has_db"]:
                        d["has_db"] = True; changed = True
        if not changed:
            break
    out = {}
    for cls, d in info.items():
        out[cls] = "real" if d["has_sql"] else ("placeholder" if d["has_db"] else "logonly")
    return out, branch_quality()


def branch_quality():
    """(cls, head) -> 质量。针对"一个类扛多个 head"的写法。

    为什么需要（2026-09-13 由 IDA 深挖暴露）：`CLoginNotifyHandler` 一个类注册了
    **8 个键**（0x70 · 0xE0 · 0xE2 · 0xFB/AC · 0xFE/00 · 0xFE/02 · 0xBC/11 · 0xBC/12），
    类体内有 6 处 `CommandText` —— 但**全部属于 0xFE/0xBC/0xE2 那几支**，
    `if (Head == 0xE0)` 分支里一行 SQL 都没有。
    按"类"整体判质量会把该类判成 real，从而把 **0xE0 也算作有效覆盖**，
    实测正是这样漏掉了 **0xE0 公会族**（19 条 SQL 分布在 Guild/GuildMember/GuildWarLog）。
    故对多 head 分支写法按 `Head == 0xNN` 守卫切分支后再判。

    单 head 的类不适用（守卫数 < 2 时跳过），仍走类级判据。
    """
    srcroot = os.path.join(ROOT, "S21-DataServer", "src")
    br = {}
    for dirpath, dirnames, filenames in os.walk(srcroot):
        dirnames[:] = [d for d in dirnames if d not in ("bin", "obj")]
        for fn in filenames:
            if not fn.endswith(".cs"):
                continue
            src = open(os.path.join(dirpath, fn), encoding="utf-8", errors="replace").read()
            body = strip_comments(src)
            for m, seg in top_level_classes(body):
                cls = m.group(1)
                guards = list(re.finditer(
                    r"(?:else\s+)?if\s*\(\s*Head\s*==\s*(0x[0-9A-Fa-f]+)", seg))
                if len(guards) < 2:
                    continue                      # 不是多 head 分支写法
                for j, g in enumerate(guards):
                    end = guards[j + 1].start() if j + 1 < len(guards) else len(seg)
                    part = seg[g.start():end]
                    br[(cls, int(g.group(1), 16))] = (
                        "real" if "CommandText" in part
                        else "placeholder" if "_db.Create(" in part
                        else "logonly")
    return br

# ---------------------------------------------------------------- 主流程

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--tsv", default=None, help="机读明细输出路径")
    args = ap.parse_args()

    for p in (EXE, FSMAP, RSTR, DISPATCH, ALLIDX, HANDLERS, HOST):
        if not os.path.exists(p):
            print(f"[致命] 缺少输入: {p}")
            return 2

    data = open(EXE, "rb").read()
    imagebase, secs = pe_sections(data)
    classes = rtti_classes(data, imagebase, secs)

    dispatch = load_dispatch()
    allidx = load_allindex()
    fsmap = load_fsmap()
    strings = load_strings()
    rewrite = load_rewrite()
    registry = registered_keys()          # {(head, sub|None): class}
    quality, bquality = handler_quality()  # class -> 质量； (class, head) -> 分支质量

    # ---- 版本自检（护栏）----
    rate, ok = verify_corpus(data, imagebase, secs, strings)
    print(f"[自检] 语料 ↔ EXE 地址命中率 = {rate*100:.1f}%  "
          f"{'✅ 同版本' if ok else '❌ 版本不符，中止'}")
    if not ok:
        print("       语料与 dump/unpacked_dataserver.exe 不是同一份二进制 —— "
              "继续算下去只会得到一份'看着合理、实则来自另一个版本'的账。")
        print("       重建方法：reverse-artifacts/analysis_outputs/ds21_*.json "
              "（由 test_ds.i64 + 原始扫描生成，见本工具 docstring）。")
        return 3

    print(f"[输入] RTTI 业务类          = {len(classes)}")
    print(f"[输入] 分发表项             = {len(dispatch)}")
    print(f"[输入] 索引函数             = {len(allidx)}")
    print(f"[输入] 函数→串 映射         = {len(fsmap)}")
    print(f"[输入] 语义字符串（S21）    = {len(strings)}")
    print(f"[输入] 重写版 handler 类    = {len(rewrite)}   注册键 = {len(registry)}")

    # ---- ① 原版 SQL 串 → 表 ----
    sql_strings = [(va, t) for va, t in strings if looks_like_sql(t)]
    orig_tables = collections.defaultdict(lambda: collections.defaultdict(set))
    sql_by_va = {}
    for va, t in sql_strings:
        tabs = extract_tables(t)
        sql_by_va[va] = t
        for kind, names in tabs.items():
            for n in names:
                orig_tables[n][kind].add(va)
    print(f"[原版] SQL 语句串           = {len(sql_strings)}   涉及表 = {len(orig_tables)}")

    # ---- ② 串 → 函数 → (head,sub) ----
    str2funcs = collections.defaultdict(set)
    for fva, sm in fsmap.items():
        for sva in sm:
            str2funcs[sva].add(fva)

    table_heads = collections.defaultdict(set)     # 表 -> {(head,sub)}
    for tab in orig_tables:
        for kind, vas in orig_tables[tab].items():
            for sva in vas:
                for fva in str2funcs.get(sva, ()):
                    e = allidx.get(fva)
                    if e and e["head"]:
                        table_heads[tab].add((e["head"], e["sub"] or "-"))
    # 分发表 sqlgrp 列（原版权威表名）
    for r in dispatch:
        g = (r.get("sqlgrp") or "").strip()
        for n in re.split(r"[,\s]+", g):
            if is_table(n):
                table_heads[n].add((r["head"], r["sub"]))

    # ---- ③ 子系统归属：同函数内"地址上最近的 [前缀]"（严格锚点） ----
    # 规则：一条 SQL 属于哪个子系统，取决于**同一函数内、地址上距它最近的日志前缀串**。
    # 为什么不用"函数里第一个前缀"：主分发器之类的大函数会引用上百条串，
    #   取首个前缀会把半个二进制都归到同一个子系统名下（实测出现过 29 张表
    #   被错误归入 [GDGlobalNoticeRecv]）。
    # 为什么不用"vtable 后面紧邻的字符串"：实测错位（CPentagramSystem 与
    #   CPersonalShop 的 vtable 仅相距 0x10，读到同一段串），故一律弃用。
    RE_PREFIX = re.compile(r"^\[([A-Za-z][A-Za-z0-9 _/-]{1,30})\]")
    # 护栏：巨型函数（实测有一个 40 KB / 346 串 / 160 条 SQL 的，疑为分发器或
    # SQL 模板装载器）内部的前缀归属不可信 —— 它会把上百条 SQL 全算到某个前缀名下。
    # 超过该阈值就不做前缀归属，宁可留空，也不给错标。
    MEGA_SQL = 25
    subsystem_of_table = collections.defaultdict(collections.Counter)
    for fva, sm in fsmap.items():
        if not sm:
            continue
        items = sorted(sm.items())                     # 按字符串地址升序
        n_sql = sum(1 for _, t in items if looks_like_sql(t))
        if n_sql > MEGA_SQL:
            continue                                   # 巨型函数：放弃前缀归属
        prefixes = [(a, RE_PREFIX.match(t).group(1))
                    for a, t in items if RE_PREFIX.match(t)]
        if not prefixes:
            continue
        for sva, txt in items:
            if not looks_like_sql(txt):
                continue
            # 最近的"前一个"前缀；没有前一个则取最近的后一个
            before = [p for p in prefixes if p[0] <= sva]
            anchor = before[-1] if before else prefixes[0]
            for kind, names in extract_tables(txt).items():
                for n in names:
                    subsystem_of_table[n][anchor[1]] += 1
    # 兜底：字符串自身就带 [前缀] 与表名（一行写完的那种）
    for va, t in strings:
        m = RE_PREFIX.match(t)
        if not m:
            continue
        for kind, names in extract_tables(t).items():
            for n in names:
                subsystem_of_table[n][m.group(1)] += 1

    # ---- ④ 重写版表清单 ----
    rw_tables = collections.defaultdict(set)
    for h in rewrite:
        for kind, names in h["tables"].items():
            for n in names:
                rw_tables[n].add(h["file"])

    # ---- ⑤ 三方对撞 ----
    rows = []
    for tab in sorted(orig_tables, key=lambda x: (-len(orig_tables[x]), x)):
        kinds = "+".join(sorted(orig_tables[tab]))
        sub = subsystem_of_table[tab].most_common(1)
        sub = sub[0][0] if sub else ""
        heads = sorted(table_heads.get(tab, ()))
        rw = sorted(rw_tables.get(tab, ()))
        rows.append(dict(
            table=tab, kinds=kinds, subsystem=sub,
            n_sql=sum(len(v) for v in orig_tables[tab].values()),
            heads=",".join(f"{h}/{s}" for h, s in heads[:6]) + ("..." if len(heads) > 6 else ""),
            n_heads=len(heads),
            rewritten="YES" if rw else "NO",
            rw_files=";".join(rw[:3]),
        ))

    covered = [r for r in rows if r["rewritten"] == "YES"]
    missing = [r for r in rows if r["rewritten"] == "NO"]
    print()
    print(f"[对账] 原版涉及表 = {len(rows)}   重写版已碰 = {len(covered)}   从未碰 = {len(missing)}")

    # ---- ⑤b 报文级覆盖 vs 实现质量：把"假覆盖"揪出来 ----
    # 分发规则与 HeadDispatcher 一致：先精确 (head,sub)，再 head 级通配。
    def effective(head_int, sub_int):
        return registry.get((head_int, sub_int)) or registry.get((head_int, None))

    def q(cls, head=None):
        """分支质量优先于类质量：一个类扛多个 head 时，按 `Head == 0xNN` 那一支判。"""
        if head is not None:
            b = bquality.get((cls, head))
            if b:
                return b
        return quality.get(cls, "unknown")

    real_keys = {k for k, c in registry.items() if q(c, k[0]) == "real"}
    ph_keys = {k for k, c in registry.items() if q(c, k[0]) == "placeholder"}
    lo_keys = {k for k, c in registry.items() if q(c, k[0]) == "logonly"}
    print()
    print("=== 注册表实现质量（去注释后按类体判据，带继承展开）===")
    print(f"  注册键 {len(registry)}：真执行 SQL {len(real_keys)} · "
          f"占位符(开库不执行) {len(ph_keys)} · 纯日志 {len(lo_keys)}")

    def hx(t):
        m = re.match(r"0[xX]([0-9A-Fa-f]+)", str(t).strip())
        return int(m.group(1), 16) if m else None

    cov_real, cov_fake, cov_none = [], [], []
    for r in dispatch:
        h = hx(r["head"]); s = r["sub"]
        si = None if s == "-" else hx(s)
        if si is None and s != "-":
            continue
        cls = registry.get((h, si)) or registry.get((h, None))
        if cls is None:
            cov_none.append(r)
        elif q(cls, h) == "real":
            cov_real.append((r, cls))
        else:
            cov_fake.append((r, cls, q(cls, h)))
    tot = len(cov_real) + len(cov_fake) + len(cov_none)

    # 假覆盖再切一刀：原版这一项**本身有没有 SQL**。
    #   原版有 SQL → 重写版却派发到不执行 SQL 的 handler = 真缺口（静默不落库）
    #   原版也无 SQL → 中继/握手/心跳类，不执行 SQL 是**正确**的
    #
    # 判据三样取或：① sqlgrp 非空；② recovered 以真实 SQL 动词开头；
    #              ③ **case 体内联 SQL**（2026-09-13 新增，见下）。
    #
    # ⚠ 不能把 recovered 里的 `S_QueryManager__State___s___D` 当 SQL ——
    #   那是原版函数符号名（S_QueryManager::State(...)），是"没恢复出 SQL"的占位，
    #   0x10/* 与 0xE4/01..05 共 12 项会因此被误判成真缺口（实测踩到）。
    #
    # ⚠⚠ 判据 ③ 是 2026-09-13 由**出站帧清算**倒逼出来的补丁：
    #   `0xFB` 是 12 个 sub 的家族（0xA1–0xAC，幻影寺院联赛），SQL 全写在**内联 case 体**里
    #   （WZ_ITL_UpdateGuildPoint / GiveReward / GetGuildRank …），而主档该 head 的
    #   `sqlgrp` 全是空、`recovered` 是占位符号 —— 于是整族被误判成"无 SQL，合理"，
    #   塞进了"假覆盖·合理"档，**11 项真缺口被藏起来**。
    #   教训与 §五 各条同源：**判据覆盖不到的地方，不会报错，只会让缺口消失。**
    SQL_VERB = re.compile(r"^(select|exec|insert|update|delete)_", re.I)

    # case 体内联 SQL：**已废弃，不要重新启用**（2026-09-13 试过一版，撤了）。
    #
    # 起因：出站帧清算时发现 `0xFB` 是 12 个 sub 的家族（0xA1–0xAC 幻影寺院联赛），
    #       SQL 写在**内联 case 体**里（WZ_ITL_UpdateGuildPoint / GiveReward …），
    #       而主档该 head 的 `sqlgrp` 为空、`recovered` 是占位符号，于是怀疑整族被误判。
    #
    # 实测结论：**怀疑不成立，撤除是对的**。
    #   · `0xFB/0xA1..0xAB` 重写版**根本没注册** → 走 `get((h,s))→None`、`get((h,None))→None`
    #     → 落在「未覆盖 114」桶里，**本来就计入了**，没有被藏起来。
    #   · `0xFB/0xAC` 虽注册成占位符，但**它自己名下没有 SQL** → 归「合理」是正确的。
    #   · 而按 head 级补判会**凭空造出 12 个假阳性**：head 0x10 / 0xE4 的 case 体里有 SQL
    #     （属于它们各自的某些 sub），却被摊到该 head 的**每一个** sub 上
    #     （0x10/* 七项 + 0xE4/01..05 五项 —— 正是先前已排除的那批）。
    #   · 按 sub 归因（认内层 `switch(*(_BYTE*)(v3+6))`，全库 20 处）也没救回来：
    #     0x10 / 0xE4 体内没有内层 switch（子分派在别处），只能回退 head 级 → 假阳性照旧。
    #
    # 教训：**判据覆盖不到时，宁可承认覆盖不到，也不要放宽到 head 级** ——
    #       放宽出来的不是"找到了缺口"，是"把不属于该项的 SQL 算到了它头上"。
    SQL_VERB = re.compile(r"^(select|exec|insert|update|delete)_", re.I)

    def orig_has_sql(r):
        if (r.get("sqlgrp") or "").strip():
            return True
        return bool(SQL_VERB.match((r.get("recovered") or "").strip()))

    fake_gap = [(r, c, k) for (r, c, k) in cov_fake if orig_has_sql(r)]
    fake_ok = [(r, c, k) for (r, c, k) in cov_fake if not orig_has_sql(r)]

    print()
    print("=== 296 主档：报文级覆盖 × 实现质量 ===")
    print(f"  有效覆盖（派发到的 handler 真执行 SQL） = {len(cov_real)}")
    print(f"  假覆盖-真缺口（原版有 SQL，重写版派发到占位/日志） = {len(fake_gap)}")
    print(f"  假覆盖-合理（原版本项也无 SQL，中继/握手/心跳）   = {len(fake_ok)}")
    print(f"  未覆盖                                          = {len(cov_none)}")
    print(f"  合计 {tot}")
    print()
    print(f"  ★ 语义有效覆盖 = {len(cov_real)}/{tot} = "
          f"{100*len(cov_real)//tot}%     （现行口径的'报文级覆盖'是 "
          f"{100*(len(cov_real)+len(cov_fake)+0)//tot}%… 见下）")
    print(f"    报文级覆盖(注册键命中) = {len(cov_real)+len(cov_fake)}/{tot} = "
          f"{100*(len(cov_real)+len(cov_fake))//tot}%")
    print(f"    差值 {len(cov_fake)} 项 = 已注册但没真干活的键")

    if fake_gap:
        print()
        print("  --- ★ 假覆盖·真缺口（原版此项有 SQL，重写版静默不落库）---")
        for r, cls, k in sorted(fake_gap, key=lambda x: (hx(x[0]["head"]), str(x[0]["sub"]))):
            print(f"    0x{hx(r['head']):02X}/{r['sub']:<6} → {cls:32s} [{k:11s}] "
                  f"原版表={(r.get('sqlgrp') or '')[:30]}")
    if fake_ok:
        print()
        print("  --- 假覆盖·合理（原版此项亦无 SQL，属中继/握手/心跳）---")
        for r, cls, k in sorted(fake_ok, key=lambda x: (hx(x[0]["head"]), str(x[0]["sub"]))):
            print(f"    0x{hx(r['head']):02X}/{r['sub']:<6} → {cls}")

    # ---- ⑥ 类级覆盖：三个判据，并区分"框架类"与"业务类" ----
    # 判据 a) 类名去掉前导 C 后出现在 handler 文件名里
    # 判据 b) 同义别名（原版类名与重写版命名习惯不同，如 CCharacterManager→CCharacterXxxHandler）
    # 判据 c) 该类的子系统标签下的表，重写版是否碰过
    FRAMEWORK = {
        "CAllowableIpList", "CBadSyntax", "CConnection", "CCriticalSection", "CLog",
        "CMemScript", "CProtect", "CQueryManager", "CServerDisplayer",
        "CAtlException", "CAtlStringMgr", "CWin32Heap",
    }
    ALIAS = {
        "CCharacterManager": ["CCharacter", "CLoginChain", "CharacterCore"],
        "CGuildManager":     ["Guild"],
        "CGuildMatching":    ["GuildMatch"],
        "CCastleDBSet":      ["Siege", "Castle"],
        "CCommandManager":   ["Command", "CCommand"],
        "CServerManager":    ["Registration", "CServer"],
        "CArcaBattle":       ["ArcaBattle"],
        "CPartyMatching":    ["PartyMatch", "Party"],
        "CPcPoint":          ["PcPoint", "PCPoint"],
        "CQuestWorld":       ["QuestWorld", "Quest"],
        "CNpcTalk":          ["NpcTalk", "Npc"],
        "CLuckyItem":        ["LuckyItem", "Lucky"],
    }
    print()
    print("=== 原版业务类 × 重写版覆盖（判据：文件名 / 同义别名 / 表命中）===")
    cls_rows = []
    biz_total = biz_ok = 0
    for c in sorted(classes):
        if c in FRAMEWORK:
            continue
        biz_total += 1
        stem = c[1:] if c.startswith("C") else c
        pats = [stem.lower()] + [a.lower() for a in ALIAS.get(c, [])]
        name_hit = sorted({h["file"] for h in rewrite
                           if any(p in h["file"].lower() for p in pats)})
        subs = {s for s, _ in subsystem_of_table.get(stem, {}).items()}
        tbl_hit = sorted({r["table"] for r in rows
                          if r["subsystem"] and r["subsystem"].lower() in
                          {x.lower() for x in subs} and r["rewritten"] == "YES"})
        if name_hit and tbl_hit:
            verdict = "已覆盖(名+表)"
        elif name_hit:
            verdict = "已覆盖(仅名)"
        elif tbl_hit:
            verdict = "疑似覆盖(仅表)"
        else:
            verdict = "★ 零覆盖"
        if verdict != "★ 零覆盖":
            biz_ok += 1
        cls_rows.append(dict(cls=c, verdict=verdict,
                             files=";".join(name_hit[:4]),
                             tables=";".join(tbl_hit[:4])))
        print(f"  {verdict:16s} {c:22s} {('|'.join(name_hit[:3]))[:64]}")
    print(f"  —— 业务类覆盖 {biz_ok}/{biz_total}（框架类 {len(classes)-biz_total} 个不计）")

    # ---- ⑦ 逐子系统汇总 ----
    print()
    print("=== 按子系统（原版日志前缀）汇总：重写版从未碰过的表 ===")
    by_sub = collections.defaultdict(lambda: [[], []])
    for r in rows:
        if not r["subsystem"]:
            continue
        by_sub[r["subsystem"]][0 if r["rewritten"] == "YES" else 1].append(r["table"])
    for k in sorted(by_sub, key=lambda x: -len(by_sub[x][1])):
        ok, miss = by_sub[k][0], by_sub[k][1]
        if not ok and not miss:
            continue
        print(f"  {k:26s} 已覆盖 {len(ok):3d} / 缺 {len(miss):3d}"
              + (f"   缺: {', '.join(miss[:5])}" if miss else ""))

    # ---- ⑧ 从未碰过的表逐条列出（本工具的正文） ----
    print()
    print(f"=== 原版会碰、重写版从未碰的 {len(missing)} 张表 ===")
    for r in sorted(missing, key=lambda x: (-x["n_sql"], x["table"])):
        tag = f"[{r['subsystem']}]" if r["subsystem"] else ""
        print(f"  {r['table']:34s} {r['kinds']:22s} sql×{r['n_sql']:<3d} "
              f"heads={r['n_heads']:<3d} {tag}")

    # ---- 输出 ----
    out = args.tsv or os.path.join(
        ROOT, "S21-DataServer", "docs",
        f"semantic_reconcile_{datetime.date.today().isoformat()}.tsv")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("table\tkinds\tsubsystem\tn_sql\tn_heads\theads\trewritten\trw_files\n")
        for r in rows:
            f.write("\t".join(str(r[k]) for k in
                    ("table", "kinds", "subsystem", "n_sql", "n_heads",
                     "heads", "rewritten", "rw_files")) + "\n")
    print()
    print(f"[输出] 机读明细 → {os.path.relpath(out, ROOT)}")
    return 0

if __name__ == "__main__":
    sys.exit(main())
