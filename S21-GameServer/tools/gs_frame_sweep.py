#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_frame_sweep.py —— **全族回帧横扫**：把每个多路复用码的子码逐个摊到字节级。

## 为什么有这个工具

刀10~12 在 `0xEC` 一族上跑了三轮，每轮都因为**工具的覆盖面不够**而推翻上一轮的一部分
（详见 `docs/EC族_29子码取证_2026-10-18.md` §十一/§十二：11 处缺陷，无一例外都是尺子的问题）。
那三轮得到的结论是：

> ★ **负面结论必须怀疑工具，正面结论才可以直接信。**
> 「解不出 / 未初始化 / 不在本层」有三种可能：原版真没有、尺子看不见、判据写错了；
> 而「解出了 `C1 10 55 04` 且长度自洽」只有一种可能。

台账里 **230 个子码停在 U-L2**，而 U-L2 的含义是「有专属 handler」—— 那是一个**负面结论**
（「还没取到帧」）。本工具就是把那 230 个用**修好的尺子**重测一遍。

## 它做什么

对每个多路复用码（码族）：
1. 从主分发器 `sub_1404162C0` 的 `case <code>:` 体里取出子码 `switch`（**内联或跟一层**都认）；
2. 逐子码定位 handler，摊开其**所有发送调用**；
3. 对每个发送点求「**该时刻缓冲区的字节状态**」，解出帧头（型/长/码）与逐字节来源；
4. 分档：`SOLVED`（帧头+字段）/ `PARTIAL`（只有通用帧）/ `NOSEND`（零发送，子树纯直接）/
   `NOSEND-IND`（零发送但子树含函数指针调用 ⇒ 图不完整）/ `CALLEE`（本层无发送，帧在下一层）/
   `UNRESOLVED`。

## 它不做什么

· **不写台账**。产出机读件，抬档由人工判读后写 `docs/gs_sub_overlay.tsv`（规矩：
  名字串 ≠ 帧取证；U-L3 必须有帧布局）。
· **不猜**。缓冲区非栈变量 ⇒ 标 `GLOBAL-BUF`；帧头解不出 ⇒ 标 `HDR-UNRESOLVED`；
  字节没写入点 ⇒ 标 `UNINIT`，不拿相邻变量去补。
· 不起 IDA。数据源全部是仓内既有件（见下）。

## 数据源（全部仓内既有件）

| 源 | 内容 |
|---|---|
| `ida_pseudo/GameServer_pseudo/shard_*.json` | 逐函数伪码 |
| `.ida-mcp/_r117_callgraph_edges.tsv` | 直接调用边（⚠ 不覆盖函数指针分发） |
| `docs/gs_cg_master_rebuilt.tsv` | CG 主档（码族清单与子码声明，用于对账） |

## 已内建的 22 处修正（逐个的病例见 EC 档 §十一/§十二；#12~#22 的注释写在各自代码处）

1. 帧头也认「命名常量的地址」`&n130094273`，不只字面量
2. 写入点按**文本位置序 + 按发送点截断**（同一缓冲被不同分支复用成不同帧）
3. 「未初始化」如实报，不当缺口去补
4. `DECL` 收**数组**声明 `name[N];`
5. 元素宽度认 `_DWORD`/`_WORD`/`_QWORD`
6. 写入前缀用**零宽断言**（原写法吃掉分号 ⇒ 紧邻同类写入只收第一条）
7. `DECL` 收**指针型**声明 `_BYTE *v42;`（`*` 与名之间无空格）
8. IDA 命名常量若**会被改写**则是变量，不当常量
9. 帧型 **C2/C4 的长度是 16 位在 [1..2]**、码在 [3]（C1/C3 才是 8 位长度、码在 [2]）
10. **函数参数**一律当运行期值（IDA 会按边界检查里的常量给参数起名）
11. 认无下划线的 Windows typedef（`DWORD`/`WORD`/`BYTE`）
12. **发送点是 `goto` 的目标标签时，认回跳区间里的写**（修正 #21）—— 病例 `0xF3/06`：
    唯一发送点在 `LABEL_21:`，主路径 47 字节的写排在它文本之后、靠 `goto LABEL_21` 跳回；
    旧规则全判 UNINIT，实际是满帧（早退分支才是发栈垃圾那条）
13. **间接调用点用括号配对判，不用宽松正则**（修正 #22）—— `(*(_BYTE *)(v5 + 1164) & 3) != 0`
    是解引用不是调用；宽松正则会把 85 个里的 28 个误报成「有间接调用」，真值是 **0**
14. **零发送分两档**（修正 #22）：子树纯直接 = `NOSEND`；子树含函数指针调用 = `NOSEND-IND`
    （图不完整 ⇒ 结论只对直接调用图成立）。刀16 实测 32 个里 **23 个属后者**

用法：
    python S21-GameServer/tools/gs_frame_sweep.py                 # 全 29 族
    python S21-GameServer/tools/gs_frame_sweep.py --code 0x4D     # 单族（可重复）
    python S21-GameServer/tools/gs_frame_sweep.py --tsv out.tsv   # 机读件另存
    python S21-GameServer/tools/gs_frame_sweep.py --quiet         # 只打汇总

退出码：0 成功 · 2 数据源缺失
"""

from __future__ import annotations

import csv
import glob
import io
import json
import os
import re
import sys
from collections import Counter, defaultdict, deque

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
GS = os.path.join(ROOT, "S21-GameServer")
DOCS = os.path.join(GS, "docs")
PSEUDO = os.path.join(ROOT, "ida_pseudo", "GameServer_pseudo")
EDGES = os.path.join(ROOT, ".ida-mcp", "_r117_callgraph_edges.tsv")
MASTER = os.path.join(DOCS, "gs_cg_master_rebuilt.tsv")
OUT_TSV = os.path.join(DOCS, "gs_frame_sweep.tsv")
OUT_JSON = os.path.join(ROOT, ".ida-mcp", "_frame_sweep.json")

DISPATCHER = 0x1404162C0
SENDERS = {0x14048E280: "SendFrame", 0x1404DF4C0: "Send/Broadcast20"}
MAXDEPTH = 3
# ★ 跟层深度（修正 #16）。1 = 只跟直接 callee。
#   ★ 2026-10-19 刀16：1 → **2**。判据不是「更深更好」，而是先量过：
#     85 个 U-L2 的 handler 里**间接调用点 = 0**（括号配对普查，见原
#     `UL2跟层与指针普查_2026-10-19.md` §二 —— 该档 2026-10-31 整理刀退役、原文见 git 历史）
#     ⇒ 「帧藏在函数指针后面」这条假设**被证伪**；
#     剩下的唯一机械手段是沿**直接**调用链多跟一层。跟层仍受 SHARED_FANIN 与
#     「只在本层零帧时才跟」两条约束，且跟出来的帧一律标 VIA、**不自动抬档**。
FOLLOW_DEPTH = 2
# ★ **共享 callee 防护**：被超过这么多函数调用的，是通用件（发送器/日志器/工具函数），
#   它发的帧**不能归属给某一个子码** ⇒ 只标记不采信。阈值取 12：实测真 handler 的
#   fan-in 最大 15、日志器 3,259（见 G11 的 S1 判据），12 卡在两者之间偏低的一侧，
#   宁可漏跟也不误归属。
SHARED_FANIN = 12
REV = {}          # 反向调用图（callee → callers），main() 里建

# ── 正则 ──────────────────────────────────────────────────────────────
DECL = re.compile(
    r"^\s*(?P<t>[\w\s\*]+?)\s*(?P<n>\w+)\s*(?:\[\s*(?P<cnt>\d+)\s*\])?\s*;\s*"
    r"//\s*\[rsp\+(?P<off>[0-9A-Fa-f]+)h\]", re.M)
SEND = re.compile(r"\b(sub_14048E280|sub_1404DF4C0)\s*\(([^;]{0,240})")
# ★ 修正 #20：**两个发送器的签名不同，实参个数也不同**。
#   `sub_14048E280(target, sess, buf, len)` = **4 参**（全库 2,429 次，无一例外）
#   `sub_1404DF4C0(conn, buf, len)`         = **3 参**（全库 58 次，**零次 4 参**）——
#   它本体是裸连接发送 `send(*(a1+24), &a2[v7], len, 0)`，**根本没有 session 实参**。
#   旧代码一律 `if len(args) < 4: continue` ⇒ 那 58 个发送点**整条被静默跳过**。
#   病例 `0xBF/52`：`sub_1404DF4C0(&unk_1493C47F0, &n1512129, 18)`，
#   `1512129 = 0x001712C1` ⇒ 小端 `C1 12 17 00`，即 **18B `C1 12 17` 帧**、
#   缓冲 4+2+11+1 = 18 字节零缺口 —— 而它此前被判 CALLEE，还被 §九·4 归因成
#   「帧型 0x01 不是 C1~C4 的结构性限制」（**那个归因是错的**）。
#   连接对象只有两个全局单例：`&unk_1493C47F0`(43 次) · `&unk_1492C4770`(15 次)。
SENDER_NARG = {"sub_14048E280": 4, "sub_1404DF4C0": 3}
CALL = re.compile(r"\b(sub_[0-9A-Fa-f]{6,})\s*\(")
CASE = re.compile(r"^\s*case\s+(0x[0-9A-Fa-f]+|\d+)u?\s*:\s*$", re.M)
# ★ 命名常量有**两种形式**：`n89458113`（十进制）与 `n0x5ABF10C1`（十六进制）。
#   全库实测 n0xHEX **13,187 次** vs nDEC 12,137 次 ⇒ 只认十进制会漏掉那一类的 **52%**
#   （修正 #15）。病例：`0xBF/5A` 发送 `&n0x5ABF10C1`（= `C1 10 BF 5A`，16B）被判成
#   PTR-BUF ⇒ 整个子码掉到 CALLEE。
NAMED = re.compile(r"\bn(0x[0-9A-Fa-f]{3,}|\d{3,})\b")
# ★ 整数字面量的**后缀**（`0x5ABF10C1u` / `12LL` / `7ui64`）要先剥掉再 int()
#   （修正 #17）。病例：`0xBF/5A` 的 `n0x5ABF10C1 = 0x5ABF10C1u;` 因 `u` 后缀解析失败
#   ⇒ 整条 16B 帧 `C1 10 BF 5A` 解不出，子码掉到 CALLEE。
INT_SUFFIX = re.compile(r"[uUlL]+$")
NAMED_CONST = re.compile(r"^-?n(0x[0-9A-Fa-f]+|\d+)$")
READ = re.compile(r"\ba2\s*\+\s*(\d+)")
STR = re.compile(r'"([^"\\\n]{3,})"')
# 零宽前缀：不吃掉前一条语句的分号（修正 #6）
PRE = r"(?:^|(?<=[;\{\}]))\s*"
# ★ 修正 #21：回跳标签与 goto —— 发送点常是 `goto` 的目标，主路径的写排在它文本之后。
SEND_LABEL = re.compile(r"^\s*(LABEL_\d+):\s*$", re.M)
GOTO = re.compile(r"^\s*goto\s+(LABEL_\d+)\s*;\s*$", re.M)

WIDTH = {"__int128": 16, "__int64": 8, "__int32": 4, "int": 4, "unsigned int": 4,
         "__int16": 2, "short": 2, "unsigned __int16": 2, "__int8": 1, "char": 1,
         "unsigned __int8": 1, "_BYTE": 1, "float": 4, "double": 8, "bool": 1,
         "_OWORD": 16, "__m128": 16}
TSZ = {"_BYTE": 1, "_WORD": 2, "_DWORD": 4, "_QWORD": 8, "_OWORD": 16,
       "BYTE": 1, "WORD": 2, "DWORD": 4, "QWORD": 8,          # 修正 #11
       "char": 1, "int": 4, "__int8": 1, "__int16": 2, "__int32": 4, "__int64": 8,
       "unsigned int": 4, "unsigned __int8": 1, "unsigned __int16": 2,
       "unsigned __int32": 4, "unsigned __int64": 8, "float": 4, "double": 8}
MACRO = {"LOBYTE": (0, 1), "BYTE1": (1, 1), "BYTE2": (2, 1), "BYTE3": (3, 1),
         "BYTE4": (4, 1), "BYTE5": (5, 1), "BYTE6": (6, 1), "BYTE7": (7, 1),
         "LOWORD": (0, 2), "WORD1": (2, 2), "WORD2": (4, 2), "WORD3": (6, 2),
         "LODWORD": (0, 4), "DWORD1": (4, 4), "DWORD2": (8, 4)}
HI_REL = {"HIBYTE": 1, "HIWORD": 2, "HIDWORD": 4}              # 相对变量宽度
MACRO_RE = ("LOBYTE|BYTE[1-7]|LOWORD|WORD[1-3]|HIWORD|"
            "LODWORD|DWORD[1-2]|HIDWORD|HIBYTE")

# 通用/次级 ack 帧的码（判 PARTIAL 用）：`C1 05 28` 在 0xBF 与 0xEC 两族都出现过
GENERIC_CODES = {"0x28"}


# ── 数据源 ────────────────────────────────────────────────────────────
def load_lib():
    lib = {}
    for p in sorted(glob.glob(os.path.join(PSEUDO, "shard_*.json"))):
        with io.open(p, encoding="utf-8", errors="replace") as fh:
            lib.update({int(k, 16): v for k, v in json.load(fh).items()
                        if isinstance(v, str)})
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


def load_master():
    """主档 → {code: {"subs": [...], "handler":..., "wire":...}}（只取码族）。"""
    out = {}
    with io.open(MASTER, encoding="utf-8-sig") as fh:
        r = csv.reader(fh, delimiter="\t")
        next(r, None)
        for row in r:
            if len(row) < 6 or row[1] != "码族":
                continue
            out[row[0]] = {"subs": row[3].split(), "handler": row[4], "wire": row[5]}
    return out


# ── 伪码解析原语 ──────────────────────────────────────────────────────
def split_args(s):
    out, depth, cur = [], 0, []
    for ch in s:
        if ch in "([":
            depth += 1
        elif ch in ")]":
            if depth == 0:
                break
            depth -= 1
        if ch == "," and depth == 0:
            out.append("".join(cur).strip())
            cur = []
        else:
            cur.append(ch)
    if "".join(cur).strip():
        out.append("".join(cur).strip())
    return out


def var_width(t):
    t = t.strip()
    if t.endswith("*"):                      # 修正 #7：指针 = 8 字节
        return 8
    if t in WIDTH:
        return WIDTH[t]
    if t in TSZ:                             # 修正 #5：_DWORD 等
        return TSZ[t]
    m = re.search(r"\b(__int\d+|unsigned int|int|char|short|float|double|bool)\b", t)
    return WIDTH.get(m.group(1), 0) if m else 0


def declarations(code):
    """name -> (rsp_off, 总宽度, 类型, 是否数组, 元素宽度)。修正 #4/#7。"""
    out = {}
    for m in DECL.finditer(code):
        t = m.group("t").strip()
        ew = var_width(t) or 1
        cnt = m.group("cnt")
        out[m.group("n")] = (int(m.group("off"), 16),
                             ew * int(cnt) if cnt else ew, t, bool(cnt), ew)
    return out


def runtime_idents(code):
    """不能当常量看的标识符：被赋值/自增过的 + 函数参数。修正 #8/#10。"""
    out = {m.group(1) for m in re.finditer(
        PRE + r"(?:\+\+|--)?(\w+)\s*(?:\[\s*\d+\s*\])?\s*"
              r"(?:=(?!=)|\+=|-=|\*=|/=|\|=|&=|\^=|<<=|>>=|\+\+|--)", code, re.M)}
    sig = code[:code.find("{")] if "{" in code else ""
    for m in re.finditer(r"[*\s](\w+)\s*(?:\[\s*\])?\s*[,)]", sig):
        out.add(m.group(1))
    return out


def byte_writes(code, name, dflt_w, elem=1):
    """→ [(文本位置, 变量内偏移, 宽度, 表达式)]。宽度 -1 = 批量填充。"""
    out, e = [], re.escape(name)
    for m in re.finditer(PRE + r"%s\s*=(?!=)\s*([^;]{1,150});" % e, code, re.M):
        out.append((m.start(), 0, dflt_w, m.group(1)))
    for m in re.finditer(r"\b(%s)\s*\(\s*%s\s*\)\s*=\s*([^;]{1,150});" % (MACRO_RE, e), code):
        mac = m.group(1)
        off, w = (max(dflt_w - HI_REL[mac], 0), HI_REL[mac]) if mac in HI_REL else MACRO[mac]
        out.append((m.start(), off, w, "%s = %s" % (mac, m.group(2))))
    for m in re.finditer(r"\*\s*\(\s*([\w ]+?)\s*\*\s*\)\s*\(\s*%s\s*\+\s*(\d+)\s*\)\s*=\s*([^;]{1,150});" % e, code):
        out.append((m.start(), int(m.group(2)), TSZ.get(m.group(1).strip(), 0),
                    "*(%s*)(%s+%s) = %s" % (m.group(1).strip(), name, m.group(2), m.group(3))))
    for m in re.finditer(r"\*\s*\(\s*([\w ]+?)\s*\*\s*\)\s*\(\s*\(\s*char\s*\*\s*\)\s*&?%s\s*\+\s*(\d+)\s*\)\s*=\s*([^;]{1,150});" % e, code):
        out.append((m.start(), int(m.group(2)), TSZ.get(m.group(1).strip(), 0),
                    "*(%s*)(&%s+%s) = %s" % (m.group(1).strip(), name, m.group(2), m.group(3))))
    for m in re.finditer(r"\*\s*\(\s*([\w ]+?)\s*\*\s*\)\s*%s\s*=\s*([^;]{1,150});" % e, code):
        out.append((m.start(), 0, TSZ.get(m.group(1).strip(), 0),
                    "*(%s*)%s = %s" % (m.group(1).strip(), name, m.group(2))))
    for m in re.finditer(r"\*\s*\(\s*([\w ]+?)\s*\*\s*\)\s*&%s\s*\[\s*(\d+)\s*\]\s*=\s*([^;]{1,150});" % e, code):
        out.append((m.start(), int(m.group(2)) * elem, TSZ.get(m.group(1).strip(), 0),
                    "*(%s*)&%s[%s] = %s" % (m.group(1).strip(), name, m.group(2), m.group(3))))
    for m in re.finditer(PRE + r"%s\s*\[\s*(\d+)\s*\]\s*=(?!=)\s*([^;]{1,150});" % e, code, re.M):
        out.append((m.start(), int(m.group(1)) * elem, elem,
                    "%s[%s] = %s" % (name, m.group(1), m.group(2))))
    for m in re.finditer(r"\b(memset|memcpy|memmove|strcpy|sprintf_s?)\s*\(\s*&?%s\b\s*,([^;]{0,120});" % e, code):
        out.append((m.start(), 0, -1, "%s(&%s, %s)" % (m.group(1), name, m.group(2))))
    out.sort(key=lambda x: x[0])
    return out


def parse_const(expr, mutated=frozenset()):
    t = expr.split("=")[-1].strip().rstrip(";").strip()
    m = NAMED_CONST.fullmatch(t)
    if m:
        if t.lstrip("-") in mutated:          # 修正 #8
            return None
        t = m.group(1)
    t = INT_SUFFIX.sub("", t.strip())          # 修正 #17：剥 u/L/LL/ui64 后缀
    try:
        # ★ 修正 #18：**不许 `& 0xFFFFFFFF`**。原写法把负常量的 64 位符号扩展截掉了 ——
        #   `v18 = -4128307007LL`（`__int64`，8B 帧缓冲）真值是 `0xFFFFFFFF09EF08C1`，
        #   即 `[4..7] = FF FF FF FF`；截断后 state_at 按 `(c >> 8i) & 0xFF` 取字节会得到
        #   `00 00 00 00`。帧头（[0..3]）两法相同 ⇒ 刀13/14 的帧头与 HARD/SOFT 判定都没被它带偏，
        #   但**字段级**（[4..]）会错。Python 的 `>>` 是算术移位、`& 0xFF` 补码取字节，
        #   保留负值即可自动正确。病例 = `0xF8/34`（刀14 唯一抬档那个）。
        return int(t, 0)
    except ValueError:
        return None


def state_range(writes, lo, hi, nbytes, mutated=frozenset()):
    """[lo, hi) 文本区间内的写 → 字节状态（`state_at` 的区间版，供修正 #21 用）。"""
    val, src, bulk = [None] * nbytes, [None] * nbytes, False
    for wpos, off, w, expr in writes:
        if wpos < lo:
            continue
        if wpos >= hi:
            break
        if w == -1:
            bulk = True
            continue
        c = parse_const(expr, mutated)
        for i in range(max(w, 1)):
            if 0 <= off + i < nbytes:
                val[off + i] = (c >> (8 * i)) & 0xFF if c is not None else "?"
                src[off + i] = expr.strip()[:90]
    return val, src, bulk


def state_at(writes, pos, nbytes, mutated=frozenset()):
    """发送点之前的字节状态（文本序截断）。保留旧名，供既有调用/回归使用。"""
    return state_range(writes, 0, pos, nbytes, mutated)


def send_state(code, writes, pos, nbytes, mutated=frozenset()):
    """发送点处的字节状态 —— ★ 修正 #21：认「回跳标签链」的主路径写。

    旧规则只看 `wpos < pos`（文本在发送点之前的写）。但 IDA 的渲染顺序里，
    **主路径的写可能排在发送点文本之后、靠 `goto LABEL_x` 跳回**：

        病例 `0xF3/06`（加点 52B `C1 34 A0 11`）——
        函数只有**一个**发送调用，位于 `LABEL_21:`；
        v21..v32 的写排在它文本之后、`goto LABEL_21` 跳回；
        v20 又更远：`LABEL_12 →(goto) LABEL_11 → 写 v20 →(goto) LABEL_12`。
        旧规则 ⇒ 47 字节全判 UNINIT（错），真相是满帧（只有 [5] 是结构填充）；
        早退分支才是发栈垃圾那条。

    ⇒ 规则：从发送点所在的标签出发做**标签级不动点**——
      ① 对每个目标已可达的 `goto`，把它 `(标签定义处, goto)` 区间内的写并入状态；
      ② 该区间内**定义的标签**一并标为可达（它们是通向发送点的块入口）；
      ③ 重复到不动点（处理 LABEL_12 → LABEL_11 → LABEL_12 这类链）。
      前向 `goto` 不贡献写（区间为空，控制流是跳过而非穿过）。

    ⚠ 这是**并集近似**：多条路径写同一字节时取文本序最后一条，
      **不区分分支可达性**。因此它回答「这条帧**能**写成什么样」，
      不回答「哪条分支写了什么」—— 逐分支明细仍需读伪码（本条不假装能替代）。
    """
    val, src, bulk = state_range(writes, 0, pos, nbytes, mutated)
    lab = None
    for lm in SEND_LABEL.finditer(code, 0, pos):
        lab = lm                                  # 取发送点前**最后一个**标签
    if not lab:
        return val, src, bulk

    labels = {m.group(1): m.start() for m in SEND_LABEL.finditer(code)}
    gotos = [(m.group(1), m.start()) for m in GOTO.finditer(code)]
    sends = [s.start() for s in SEND.finditer(code)]
    reach = {lab.group(1)}
    done = set()
    changed = True
    while changed:
        changed = False
        for tgt, gpos in gotos:
            if tgt not in reach or gpos in done:
                continue
            done.add(gpos)
            start = labels.get(tgt, 0)
            if start >= gpos:                     # 前向 goto：跳过区间，不贡献写
                continue
            # ★ 修正 #21 的第二条约束：**区间里若夹着另一个发送点，这条回跳不是
            #   本发送点的前驱** —— 它属于那条帧的执行路径（病例 `0x8B/23`：
            #   `goto LABEL_118` 在第二个发送点之后，把第二帧的头字节 0x18 写进了
            #   第一帧，头长 0x18 与实参 12 打架 ⇒ 已入库的 U-L3 被判成 SOFT）。
            #   发送点自身不算（`0x8B/23` 的第一条回跳就在它后面紧邻处）。
            if any(start < s < gpos for s in sends if s != pos):
                continue
            v2, s2, b2 = state_range(writes, start, gpos, nbytes, mutated)
            for i in range(nbytes):
                if v2[i] is None:
                    continue
                if val[i] is None:
                    val[i], src[i] = v2[i], s2[i]
                elif val[i] != v2[i]:
                    # 两条路径写同一字节但取值不同 ⇒ **如实记冲突**，不拿最后一条冒充
                    val[i], src[i] = "?", "conflict(%s | %s)" % (src[i] or "", s2[i] or "")
            bulk |= b2
            for name, lpos in labels.items():     # 区间内的标签 = 路径上的块入口
                if start < lpos < gpos and name not in reach:
                    reach.add(name)
                    changed = True
            changed = True
    return val, src, bulk


def _match_paren(code, i):
    """`code[i] == '('` ⇒ 返回配对 `)` 的下标；失败 -1。跳过字符串字面量。"""
    depth, j, n = 0, i, len(code)
    while j < n:
        c = code[j]
        if c == "(":
            depth += 1
        elif c == ")":
            depth -= 1
            if depth == 0:
                return j
        elif c in "\"'":
            q = c
            j += 1
            while j < n and code[j] != q:
                j += 2 if code[j] == "\\" else 1
        j += 1
    return -1


def indirect_calls(code):
    """★ 修正 #22：**精确**的间接调用点 —— `( * ( … ) … )` 之后紧跟 `(`。

    不能用宽松正则：`(*(_BYTE *)(v5 + 1164) & 3) != 0` 这类**解引用**会被误判成调用
    （刀16 首版普查就是这么错的，85 个里报了 28 个「有间接」，实际 **0 个**）。
    """
    out, i, n = [], 0, len(code)
    while True:
        i = code.find("(*", i)
        if i < 0:
            break
        end = _match_paren(code, i)
        if end < 0:
            i += 2
            continue
        k = end + 1
        while k < n and code[k] in " \t\r\n":
            k += 1
        if k < n and code[k] == "(":
            out.append(code[i:end + 1].replace("\n", " ")[:90])
            i = end + 1
        else:
            i += 2
    return out


def subtree_scan(adj, lib, start, maxd=6):
    """调用子树（≤ maxd 跳）里含间接调用的函数列表。"""
    q, seen = deque([(start, 0)]), {start}
    hits = []
    while q:
        node, d = q.popleft()
        if indirect_calls(lib.get(node, "")):
            hits.append(node)
        if d >= maxd:
            continue
        for nx in adj.get(node, ()):
            if nx not in seen:
                seen.add(nx)
                q.append((nx, d + 1))
    return hits


def hdr_from(val):
    """字节状态 → 帧头。★ C2/C4 是 16 位长度（修正 #9）。"""
    if not val or val[0] is None or isinstance(val[0], str):
        return None
    if val[0] not in (0xC1, 0xC2, 0xC3, 0xC4):
        return None
    wide = val[0] in (0xC2, 0xC4)
    ci = 3 if wide else 2
    if len(val) <= ci or val[ci] is None or isinstance(val[ci], str):
        return None
    fmt = lambda x: ("%02X" % x) if isinstance(x, int) else "??"
    if wide:
        ln = (val[1] << 8) | val[2] if (isinstance(val[1], int) and isinstance(val[2], int)) else None
    else:
        ln = val[1] if isinstance(val[1], int) else None
    nxt = val[ci + 1] if len(val) > ci + 1 else None
    return {"type": "%02X" % val[0], "len": ln, "code": "0x%02X" % val[ci],
            "payload0": ("0x%02X" % nxt) if isinstance(nxt, int) else "?",
            "bytes": " ".join(fmt(b) for b in val[:ci + 1])}


def switch_block(body):
    sw = re.search(r"switch\s*\(", body)
    if not sw:
        return None
    bi = body.find("{", sw.end())
    if bi < 0:
        return None
    depth, j = 0, bi
    while j < len(body):
        if body[j] == "{":
            depth += 1
        elif body[j] == "}":
            depth -= 1
            if depth == 0:
                return body[bi:j + 1]
        j += 1
    return None


def paths_to_sender(adj, start, maxdepth=MAXDEPTH):
    out, q, seen = [], deque([(start, [])]), {start}
    while q:
        node, path = q.popleft()
        if len(path) > maxdepth:
            continue
        for nxt in sorted(adj.get(node, ())):
            p = path + [nxt]
            if nxt in SENDERS:
                out.append({"sender": SENDERS[nxt], "via": [hex(x) for x in p],
                            "depth": len(p)})
            elif nxt not in seen and len(p) < maxdepth:
                seen.add(nxt)
                q.append((nxt, p))
    return out


# ── 族 → 子码 handler 表 ──────────────────────────────────────────────
def resolve_handler(body, seg):
    """子码段里的 handler：直接 `sub_` 优先；`goto LABEL_xx` 回溯到标签后的第一个 `sub_`。

    ★ 与 `gs_unit_ledger.py:resolve_handler` **同语义**（修正 #12）：不回溯 goto 时
      `0x3E/20 21 22` 会被判成 EMPTY，而台账（会回溯）记它们有专属 handler ⇒ 两把尺子打架。
    """
    m = re.search(r"\b(sub_[0-9A-Fa-f]{6,})\s*\(", seg)
    if m:
        return int(m.group(1)[4:], 16)
    g = re.search(r"goto (LABEL_\d+)", seg)
    if g:
        lm = re.search(r"^\s*%s:\s*$" % re.escape(g.group(1)), body, re.M)
        if lm:
            m2 = re.search(r"\b(sub_[0-9A-Fa-f]{6,})\s*\(", body[lm.end():])
            if m2:
                return int(m2.group(1)[4:], 16)
    return None


def load_ledger_units():
    """单元台账 → (族→子码表, (code,sub)→handler, unit→stage, (code,sub)→unit)。

    ★ 横扫**以台账为分母**（修正 #13）：主档 `gs_cg_master_rebuilt.tsv` 把 `0x7C`
      记成「单码」，而台账按分发器实测展开成 **11 个子码**（`0x7C` 是全仓唯一用
      **帧[4]** 判别的码族，主档的码族检测只看帧[3] ⇒ 漏判）。
      以主档驱动会整整漏掉一族；以台账驱动分母恒等于 320。
    ⚠ 台账 `unit` 列的格式是 `0xEC/00`（子码两位 hex、**无 `0x` 前缀**），
      而 `sub` 列是 `0x00`。拼键时必须用 `unit` 列本身，否则对不上（修正 #14）。
    """
    p = os.path.join(DOCS, "gs_unit_ledger.tsv")
    fam, hmap, stage, unitof = defaultdict(list), {}, {}, {}
    with io.open(p, encoding="utf-8") as fh:
        r = csv.reader(fh, delimiter="\t")
        hdr = None
        for row in r:
            if not row or row[0].startswith("#"):
                continue
            if hdr is None:
                hdr = row
                iU, iC, iSub, iSt, iK, iH = (hdr.index("unit"), hdr.index("code"),
                                             hdr.index("sub"), hdr.index("stage"),
                                             hdr.index("kind"), hdr.index("handler"))
                continue
            if row[iK] != "码族":
                continue
            c, s = row[iC], row[iSub]
            fam[c].append(s)
            unitof[(c, s)] = row[iU]
            hmap[(c, s)] = (int(row[iH][4:], 16) if row[iH].startswith("sub_") else None)
            stage[row[iU]] = row[iSt].split()[0]
    return fam, hmap, stage, unitof


def family_subs(lib, code):
    """**独立**从分发器抽子码表（不读台账）—— 只用作与台账的交叉对账。"""
    disp = lib.get(DISPATCHER, "")
    if not disp:
        return None, "NO-DISPATCHER"
    m = re.search(r"^      case %dLL\s*:\s*$" % int(code, 16), disp, re.M)
    if not m:
        return None, "NO-CASE"
    tail = disp[m.end():]
    nxt = re.search(r"^      case \d+LL\s*:\s*$", tail, re.M)
    body = tail[:nxt.start()] if nxt else tail

    blk, how = switch_block(body), "inline"
    if not blk:                              # 子码 switch 可能在下一层
        cm = CALL.search(body)
        if cm:
            blk = switch_block(lib.get(int(cm.group(1)[4:], 16), ""))
            how = "via %s" % cm.group(1)
    if not blk:
        return None, "NO-SUBSWITCH"

    marks = list(CASE.finditer(blk))
    out = []
    for i, sm in enumerate(marks):
        end = marks[i + 1].start() if i + 1 < len(marks) else len(blk)
        seg = blk[sm.end():end]
        h = resolve_handler(blk, seg)
        if h:
            out.append((int(sm.group(1), 0), h, ""))
        elif not seg.strip():
            out.append((int(sm.group(1), 0), None, "空标签（并入下一子码）"))
        elif "return" in seg:
            out.append((int(sm.group(1), 0), None, "空（return）"))
        else:
            out.append((int(sm.group(1), 0), None, "无 sub_ 调用"))
    return out, how


# ── 单子码：摊到字节级 ────────────────────────────────────────────────
def sweep_handler(lib, adj, addr, depth=FOLLOW_DEPTH, via=None):
    """摊开一个函数的所有发送点。`depth>0` 且本层解不出帧时，跟一层 callee（修正 #16）。"""
    code = lib.get(addr, "")
    if not code:
        return {"verdict": "NO-PSEUDO", "frames": [], "reads": [], "names": [],
                "hard": 0, "soft": 0, "table": 0, "tails": []}
    decls = declarations(code)
    mutated = runtime_idents(code)
    reads = sorted({int(x) for x in READ.findall(code)})
    strs = list(dict.fromkeys(STR.findall(code)))
    names = [s for s in strs if "::" in s or re.match(r"^\[?C[A-Z]\w+", s)][:3]

    frames, seen = [], set()
    sends = list(SEND.finditer(code))
    for m in sends:
        args = split_args(m.group(2))
        need = SENDER_NARG.get(m.group(1), 4)      # 修正 #20
        if len(args) < need:
            continue
        buf, lenarg = args[need - 2], args[need - 1]
        tgt, sess = args[0], (args[1] if need == 4 else None)
        try:
            flen = int(lenarg, 0)
        except ValueError:
            flen = None
        bn = buf.lstrip("&")
        d = decls.get(bn)
        is_stack = bool(d) and (buf.startswith("&") or d[3])

        if not is_stack:
            hd = None
            nm = NAMED.search(bn)
            if nm:
                # ★ base 0：`n0x5ABF10C1` 与 `n89458113` 都要能解（修正 #15）
                hd = hdr_from(list((int(nm.group(1), 0) & 0xFFFFFFFF).to_bytes(4, "little")))
            note = "GLOBAL-BUF" if hd else "PTR-BUF"
            k = (note, (hd or {}).get("bytes"), flen)
            if k in seen:
                continue
            seen.add(k)
            frames.append({"buf": buf, "len_arg": flen, "hdr": hd, "note": note,
                           "layout": [], "uninit": [], "bytes": [], "src": []})
            continue

        base = decls[bn][0]
        nbytes = flen or 8
        inside = sorted([(off - base, n, w, t, isarr, ew)
                         for n, (off, w, t, isarr, ew) in decls.items()
                         if base <= off < base + nbytes])
        fval, fsrc, bulk = [None] * nbytes, [None] * nbytes, False
        layout = []
        for fo, n, w, t, isarr, ew in inside:
            ws = byte_writes(code, n, w, ew)
            v, s, bk = send_state(code, ws, m.start(), max(w, 1), mutated)
            bulk |= bk
            for i in range(max(w, 1)):
                if 0 <= fo + i < nbytes:
                    fval[fo + i], fsrc[fo + i] = v[i], s[i]
            layout.append({"off": fo, "width": w, "var": n,
                           "type": t + ("[]" if isarr else ""),
                           "state": [("%02X" % x) if isinstance(x, int) else
                                     ("??" if x == "?" else "--") for x in v[:max(w, 1)]],
                           "src": [x for x in s[:max(w, 1)] if x][:3]})
        hd = hdr_from(fval)
        uninit = [i for i in range(nbytes) if fval[i] is None]
        residue = [i for i in range(nbytes)
                   if (fsrc[i] or "").strip() in ("a1", "a2", "a3")]
        full = tuple(("%02X" % x) if isinstance(x, int) else ("?" if x == "?" else "--")
                     for x in fval[:nbytes])
        k = (full, flen, (hd or {}).get("bytes"))
        if k in seen:
            continue
        seen.add(k)
        frames.append({"buf": buf, "len_arg": flen, "hdr": hd,
                       "note": None if hd else "HDR-UNRESOLVED",
                       "layout": layout, "uninit": uninit, "residue": residue,
                       "bulk": bulk, "bytes": list(full),
                       "src": fsrc[:nbytes],
                       "target": tgt, "sess": sess})

    solved = [f for f in frames if f.get("hdr")]
    ind_hits = []
    if not sends:
        walk = paths_to_sender(adj, addr)
        if walk:
            verdict = "CALLEE"
        else:
            # ★ 修正 #22：**「零发送」有两种，别混成一种**。
            #   子树纯直接 ⇒ NOSEND（在可见代码上确实不通发送器）；
            #   子树里有函数指针调用 ⇒ **NOSEND-IND**（图不完整，结论只能降级为
            #   「在直接调用图上不通」）。刀16 实测：32 个 NOSEND 里 **23 个属后者**，
            #   其间接调用全在共享工具件里（每子树 11 处），不在 handler 自己身上。
            ind_hits = subtree_scan(adj, lib, addr)
            verdict = "NOSEND-IND" if ind_hits else "NOSEND"
    elif solved:
        # 只有通用 ack 帧 ⇒ PARTIAL（U-L2f 的判据）
        real = [f for f in solved if f["hdr"]["code"] not in GENERIC_CODES]
        verdict = "SOLVED" if real else "PARTIAL"
    else:
        verdict = "CALLEE" if paths_to_sender(adj, addr) else "UNRESOLVED"

    # ── 跟一层 callee（修正 #16）──
    # ★ 只在**本层没解出任何帧**时才跟：本层已有帧就说明这个子码自己会回帧，
    #   callee 的帧归属不明，不该混进来。
    # ★ **共享 callee 防护**：fan-in > SHARED_FANIN 的一律不采信（通用发送器/日志器
    #   给几十个码干活，把它的帧记到某一个子码头上就是假账）。
    # ★ 跟出来的帧一律标 `via`，判 `SOLVED-VIA` —— **不与本层 SOLVED 同权**，
    #   本轮不自动抬档（归属证据比本层弱一档（原「全族回帧横扫」档 2026-10-31 重写轮退役，自我限制见 git 历史；机读 = docs/gs_frame_sweep.tsv））。
    via_frames, skipped_shared = [], []
    if not solved and depth > 0:
        for nx in sorted(adj.get(addr, ())):
            if nx in SENDERS or nx == addr:
                continue
            if not re.search(r"sub_14048E280|sub_1404DF4C0", lib.get(nx, "")):
                continue
            fin = len(REV.get(nx, ()))
            if fin > SHARED_FANIN:
                skipped_shared.append((nx, fin))
                continue
            sub = sweep_handler(lib, adj, nx, depth - 1, via=nx)
            for f in sub["frames"]:
                if f.get("hdr"):
                    f = dict(f)
                    f["via"] = "0x%X" % nx
                    f["via_fanin"] = fin
                    via_frames.append(f)
    if via_frames and verdict in ("CALLEE", "UNRESOLVED"):
        verdict = "SOLVED-VIA"
    frames = frames + via_frames

    # ── 覆盖度分档（★ 抬 U-L3 的硬判据）──
    # 「SOLVED」只说明**帧头**解出来了，不说明整帧字段都落地。实测 `0xF3/0x01` 报
    # `C1 2E A0 len=46` 却有 **31 字节无写入点** —— 那可能是真未初始化，也可能是 callee
    # 填的，工具分不清。⇒ 覆盖度必须显式分档，不许一律当 SOLVED 抬档。
    #
    # ★ 判据是**拿 45 个手工核定的 U-L3 反验出来的**（第一版「每字节都要有来源表达式」
    #   太严，把 15 个已入库的 U-L3 判成软证据）。两类合法情形必须放过：
    #   ① **未初始化字节本身就是确定结论** —— 「没有写入点」是查出来的事实，不是没查。
    #      ★ 判据方向曾写反（第 2 版要求未初始化字节必须落在已声明变量内才算硬），
    #        结果把 `0xEC/28`（`[4..10]` 区间**连栈变量都没有** ⇒ 恰恰证明没人能写它）
    #        和 `0xEC/05` 判成软证据。这两个都是人工读过原文核定的 U-L3。
    #      ⇒ 未初始化一律算已确定；另立 `TAIL-PAST-BUFFER` 标记交人工复核（见 ②）。
    #   ② **帧长越出缓冲区变量本身**时才需人工判（如 `0xEC/61`：`_DWORD v9[2]`+`v10` 只有
    #      9B 而帧长 12 ⇒ 尾部 3B 可能由 callee 填）。这类打标记，不降级。
    #   ③ **C2/C4 变长表帧**的长度天生不是字面量 ⇒ 单列 TABLE 档，码字节解出即算硬。
    hard = soft = table = 0
    tails = []
    for f in solved:
        hh = f["hdr"]
        la, hl = f["len_arg"], hh.get("len")
        if hh["type"] in ("C2", "C4"):
            if la is None:
                table += 1                      # 变长帧：码已解 ⇒ 记 TABLE
            elif hl is not None and hl != la:
                soft += 1
            else:
                hard += 1
            continue
        if la is None or (hl is not None and hl != la):
            continue                            # 长度非字面量或与帧头不符 ⇒ 不算硬
        src = f.get("src") or []
        un = set(f.get("uninit") or [])
        if all((i < len(src) and src[i]) or i in un for i in range(la)):
            hard += 1
            # 帧长越出缓冲区变量本身 ⇒ 打标记（不降级）
            lay = f.get("layout") or []
            ext = max((fv["off"] + max(fv.get("width") or 1, 1) for fv in lay), default=0)
            if ext and la > ext:
                tails.append((hh["bytes"], la, ext))
        else:
            soft += 1
    return {"verdict": verdict, "frames": frames, "reads": reads, "names": names,
            "size": len(code), "hard": hard, "soft": soft, "table": table,
            "tails": tails, "via": via_frames, "skipped_shared": skipped_shared,
            "indirect_subtree": ind_hits}


# ── 主流程 ────────────────────────────────────────────────────────────
def main(argv):
    quiet = "--quiet" in argv
    codes = [argv[i + 1] for i, a in enumerate(argv) if a == "--code"]
    tsv = argv[argv.index("--tsv") + 1] if "--tsv" in argv else OUT_TSV

    lib = load_lib()
    if not lib:
        print("✗ 伪码库为空：%s" % PSEUDO)
        return 2
    adj = load_adj()
    global REV
    REV = defaultdict(set)                      # 反向图：算 fan-in 用（共享 callee 防护）
    for a, bs in adj.items():
        for b in bs:
            REV[b].add(a)
    master = load_master()
    fam, hmap, ledstage, unitof = load_ledger_units()
    targets = codes or sorted(fam, key=lambda c: -len(fam[c]))
    print("伪码库 %d 函数 · 调用图 %d caller" % (len(lib), len(adj)))
    print("分母取自**单元台账**：%d 个码族 / %d 个子码（主档码族 %d 个 ⇒ 差 %d，见 --xcheck）"
          % (len(fam), sum(len(v) for v in fam.values()), len(master),
             len(fam) - len(master)))

    # ── 交叉对账：独立从分发器抽一遍，与台账比 ──
    if "--xcheck" in argv or not quiet:
        print("\n★ 交叉对账（分发器独立抽取 vs 单元台账）")
        for code in sorted(fam):
            subs, how = family_subs(lib, code)
            led = {int(s, 16) for s in fam[code]}
            if subs is None:
                print("   %-6s ✗ %-14s 台账 %d 子码 ⇒ 分发器侧抽不出（%s 判别的族？）"
                      % (code, how, len(led), "帧[4]" if code == "0x7C" else "?"))
                continue
            got = {s for s, _, _ in subs}
            dh = [("%02X" % s) for s, h, _ in subs
                  if h and hmap.get((code, "%02X" % s)) and h != hmap[(code, "%02X" % s)]]
            if got == led and not dh:
                if not quiet:
                    print("   %-6s ✓ %d 子码逐个吻合、handler 逐个相同（%s）" % (code, len(got), how))
            else:
                print("   %-6s ⚠ 台账多:%s 探针多:%s handler不同:%s"
                      % (code,
                         " ".join("%02X" % x for x in sorted(led - got)) or "-",
                         " ".join("%02X" % x for x in sorted(got - led)) or "-",
                         " ".join(dh) or "-"))

    rows, allv = [], Counter()
    for code in targets:
        subs_led = fam[code]
        if not quiet:
            print("\n" + "=" * 100)
            print("== %s  %d 子码（台账口径）" % (code, len(subs_led)))
        vcnt = Counter()
        for sh in subs_led:
            h = hmap.get((code, sh))
            note = ""
            if not h:
                v = "EMPTY"
                res = {"verdict": v, "frames": [], "reads": [], "names": [],
                       "note": "台账 handler = -（stage %s）" % ledstage.get("%s/%s" % (code, sh), "?")}
            else:
                res = sweep_handler(lib, adj, h)
                v = res["verdict"]
            vcnt[v] += 1
            allv[v] += 1
            fr = [f for f in res["frames"] if f.get("hdr")]
            # ★ 帧文本口径：`<帧头字节> len=<实参长度|变量> [码]`。
            #   长度实参不是字面量时写 `len=变量`，**不许印成 0B**（此前印 `0B` 会被读成「零长帧」）。
            #   帧头自带的长度字节与实参不符时打 `!`（C2/C4 变长帧的长度是运行期写的，属正常）。
            def fdesc(f):
                hh = f["hdr"]
                la = f["len_arg"]
                s = "%s len=%s" % (hh["bytes"], la if la is not None else "变量")
                if la is not None and hh["len"] is not None and la != hh["len"]:
                    s += " !头述%d" % hh["len"]
                if f.get("uninit"):
                    s += " UNINIT%d" % len(f["uninit"])
                if f.get("residue"):
                    s += " 残留%d" % len(f["residue"])
                return s
            ftxt = " ; ".join(fdesc(f) for f in fr) or (res.get("note") or "-")
            codeset = sorted({f["hdr"]["code"] for f in fr})
            un = sorted({i for f in fr for i in f.get("uninit") or []})
            rs = sorted({i for f in fr for i in f.get("residue") or []})
            unit = unitof.get((code, sh), "%s/%s" % (code, sh[2:]))
            hard, soft = res.get("hard", 0), res.get("soft", 0)
            table = res.get("table", 0)
            vial = res.get("via") or []
            viatxt = " ".join(sorted({f.get("via", "?") for f in vial}))
            shared = " ".join("0x%X(fan-in %d)" % (a, n)
                              for a, n in (res.get("skipped_shared") or [])[:4])
            # 抬档建议：有硬证据（定长全落地 或 变长表帧）且无软帧 ⇒ 可直接抬 U-L3
            if v == "SOLVED":
                lift = "U-L3" if (hard or table) and not soft else \
                       ("MIXED" if (hard or table) else "SOFT")
            elif v == "SOLVED-VIA":
                # 帧在 callee 里解出 ⇒ 归属证据弱一档，**本轮不自动抬**，单列 VIA 待人工
                lift = "VIA"
            elif v == "PARTIAL":
                lift = "U-L2f"
            else:
                lift = "-"
            rows.append({"code": code, "sub": sh, "unit": unit,
                         "handler": ("0x%X" % h) if h else "-",
                         "verdict": v, "lift": lift,
                         "hard": hard, "soft": soft,
                         "reply_codes": " ".join(codeset),
                         "frames": ftxt,
                         "ledger_stage": ledstage.get(unit, "?"),
                         "via": viatxt, "shared_callee": shared,
                         # 帧长越出缓冲区变量本身 ⇒ 尾部字节可能由 callee 填，UNINIT 不可直接采信
                         "tail_past_buf": " ".join("%s:%d>%d" % (h, la, ext)
                                                   for h, la, ext in (res.get("tails") or [])),
                         "uninit": " ".join(str(x) for x in un),
                         "residue": " ".join(str(x) for x in rs),
                         "reads": " ".join(str(x) for x in res["reads"][:8]),
                         "names": " | ".join(res["names"])[:120],
                         # ★ 修正 #22：子树里含间接调用的函数（`NOSEND-IND` 的依据）。
                         #   非空 ⇒ 「零发送」这个判决只对**直接调用图**成立。
                         "indirect_subtree": " ".join("0x%X" % a for a in
                                                      (res.get("indirect_subtree") or [])[:6]),
                         # ★ 逐字节来源**只落 JSON**（TSV 走 extrasaction="ignore" 不带这一列）。
                         #   台账 overlay 的 84 行都写着「逐字节来源在 _frame_sweep.json」——
                         #   刀13/14 前半这句话是**假的**（JSON 与 TSV 同 18 列，没有字节级信息），
                         #   修正 #19 才让它成真。别再把它退回成扁平表。
                         "detail": [{"hdr": f["hdr"]["bytes"], "type": f["hdr"]["type"],
                                     "code": f["hdr"]["code"],
                                     "hdr_len": f["hdr"]["len"], "len_arg": f["len_arg"],
                                     "target": f.get("target"), "sess": f.get("sess"),
                                     "via": f.get("via"), "via_fanin": f.get("via_fanin"),
                                     "note": f.get("note"), "bulk": f.get("bulk", False),
                                     "bytes": f.get("bytes") or [],
                                     "src": f.get("src") or [],
                                     "uninit": f.get("uninit") or [],
                                     "residue": f.get("residue") or [],
                                     "layout": f.get("layout") or []}
                                    for f in fr]})
            if not quiet:
                flag = ""
                if un:
                    flag += " UNINIT[%s]" % ",".join(str(x) for x in un[:6])
                if rs:
                    flag += " 指针残留[%s]" % ",".join(str(x) for x in rs[:4])
                print("  %s/%-4s %-13s %-11s %-22s%s%s"
                      % (code, sh, ("0x%X" % h) if h else "-", v,
                         " ".join(codeset) or "-", flag,
                         ("  ★" + res["names"][0][:40]) if res["names"] else ""))
        if not quiet:
            print("  ── %s 小计：%s" % (code, " · ".join("%s %d" % kv for kv in sorted(vcnt.items()))))

    # ── 落盘 ──
    cols = ["code", "sub", "unit", "handler", "verdict", "lift", "hard", "soft",
            "ledger_stage", "reply_codes", "frames", "via", "shared_callee", "tail_past_buf",
            "uninit", "residue", "reads", "names", "indirect_subtree"]
    os.makedirs(os.path.dirname(tsv), exist_ok=True)
    with io.open(tsv, "w", encoding="utf-8", newline="") as fh:
        fh.write("# 全族回帧横扫（gs_frame_sweep.py 直出）—— 一行 = 一个 (code, sub)\n")
        fh.write("# verdict: SOLVED 帧头+字段已解 · PARTIAL 只有通用帧 · NOSEND 本层零发送（子树纯直接）·\n")
        fh.write("#          NOSEND-IND 零发送但**子树含函数指针调用**（图不完整，结论只对直接图成立）·\n")
        fh.write("#          CALLEE 有发送但帧头不在本层 · EMPTY 空标签/裸return · UNRESOLVED 其它\n")
        fh.write("# ⚠ 本表是**机读直出**，不是台账；抬档要人工判读后写 gs_sub_overlay.tsv\n")
        w = csv.DictWriter(fh, fieldnames=cols, delimiter="\t", lineterminator="\n",
                           extrasaction="ignore")
        w.writeheader()
        for r in rows:
            w.writerow({c: r.get(c, "") for c in cols})
    with io.open(OUT_JSON, "w", encoding="utf-8") as fh:
        json.dump(rows, fh, ensure_ascii=False, indent=1)

    print("\n" + "=" * 100)
    print("★ 横扫汇总（%d 族 / %d 个子码）" % (len(targets), len(rows)))
    for v, n in allv.most_common():
        print("   %-12s %d" % (v, n))
    sol = [r for r in rows if r["verdict"] == "SOLVED"]
    print("\n   SOLVED %d 个 ⇒ 这些是**可抬 U-L3 的候选**（仍需人工核帧布局完整性）" % len(sol))
    # ── 抬档三分（★ 不许把 SOLVED 一律当可抬）──
    tri = Counter(r.get("lift", "-") for r in rows)
    todo = [r for r in rows if r.get("lift") == "U-L3" and r["ledger_stage"] != "U-L3"]
    mixed = [r for r in rows if r.get("lift") == "MIXED"]
    soft = [r for r in rows if r.get("lift") == "SOFT"]
    print("\n   ★ 抬档三分（判据见 sweep_handler 的 HARD/SOFT 注）：")
    print("     U-L3  硬证据（长度字面量+自洽+每字节有来源）：%d 个，其中台账尚未 U-L3 的 **%d 个**"
          % (tri.get("U-L3", 0), len(todo)))
    print("     MIXED 同族内既有硬帧也有软帧 ⇒ 逐帧人工判      ：%d 个" % len(mixed))
    print("     SOFT  只有软帧（有字节无写入点）⇒ **不许直接抬**：%d 个" % len(soft))
    print("     U-L2f 只有通用 ack 帧                        ：%d 个" % tri.get("U-L2f", 0))
    if todo:
        pc = Counter(r["code"] for r in todo)
        print("\n     可直接抬的 %d 个逐族：%s"
              % (len(todo), " ".join("%s×%d" % kv for kv in pc.most_common())))
    part = [r for r in rows if r["verdict"] == "PARTIAL"]
    if part:
        print("   PARTIAL %d 个 ⇒ 只有通用帧，判 U-L2f：%s"
              % (len(part), " ".join("%s/%s" % (r["code"], r["sub"]) for r in part[:20])))
    rc = Counter()
    for r in rows:
        for c in (r.get("reply_codes") or "").split():
            rc[c] += 1
    print("\n   出现过的回帧码：%s" % " ".join("%s×%d" % kv for kv in sorted(rc.items())))
    echo = [r for r in rows if r["code"].lower() in (r.get("reply_codes") or "").lower().split()]
    print("   ★ 回显自己码的子码：%d 个 %s"
          % (len(echo), " ".join("%s/%s" % (r["code"], r["sub"]) for r in echo[:14]) or "（无）"))
    def rel(p):
        try:
            return os.path.relpath(p, ROOT)
        except ValueError:                  # --tsv 指到别的盘符时 relpath 会抛
            return p
    print("\n写出：%s\n      %s" % (rel(tsv), rel(OUT_JSON)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
