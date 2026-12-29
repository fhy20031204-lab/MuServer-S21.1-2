#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_unit_ledger.py —— **协议单元**账（刀3）：把 136 个一级码里的多路复用码展开成 `(code, sub)`。

## 为什么要有这张账

`gs_coverage_ledger.tsv` 一行 = 一个**一级码**。但分发器里 29 个码的 case 体内还有一层
`switch ( pkt[3] / pkt[4] )`，每个子码走不同的 handler —— 一个 `0xBF` 就盖住 35 个子协议。
按一级码记进度 ⇒ 分母 136，实际协议单元 **427**，其中 320 个是被盖住的那个。

## 单元阶梯（**故意与码级不同口径**，别混用）

  U-L0 无名无 handler      —— 厂商映射器无名 + 子码段里没有 `sub_` 调用
  U-L1 有名                —— 厂商映射器（`gs_vendor_names.tsv`）或 v2 表 level-2 给了名
  U-L2 有专属 handler      —— 子码段里有 `sub_XXXX(` 调用（`goto LABEL` 会回溯解析）
  U-L2f 部分帧取证         —— ★ 2026-10-18 刀11：**只解出通用帧 / 只有帧头没有字段**。
                              够不上 U-L3（实质回帧的布局仍未知），但比 U-L2 多证了一层
                              —— 已知「它确实会回帧、且回的是哪一条」。
                              ⚠ 立这一档的动因：`0xEC/80` 只解出跨族通用 ack 帧 `C1 05 28`，
                              按「U-L3 = 有帧布局」的字面口径它够格，但那等于把
                              「只证明了它会点个头」记成「帧已取证」⇒ 稀释 U-L3 的含金量。
  U-L3 帧取证              —— 需**子码级**证据（overlay 是码级的，**不向子码传播**），
                              且**实质回帧的字段偏移已落地**（不只是帧头）
  U-L4 注册                —— `src/*.cs`（**排除台架**）里出现该 `0xNN/0xNN` 对（2026-10-27 起自动判）
  U-L5 实装                —— 任一**台架**（`SelfTest*` / `IntegrationSelfTest*`）点名该对（2026-10-27 起自动判）
  U-T  原版空实现（终态）  —— ★ 2026-10-18 刀5：体内裸 `return;` / 只调 `retn 0` 空桩 /
                              `break;` 落 PacketUnk 日志。**已读透，不是没查**
  U-T2 原版不回帧（终态）  —— ★ 2026-10-19 刀20：**有 handler、确实执行**（改状态/写日志/
                              调业务），但**从不产生回帧**。判据三条同时成立：
                              ① handler 体内零发送调用 ② 直接图 ≤6 跳到不了发送器
                              ③ 调用子树里没有可能到达发送器的间接调用
                              （子树零间接，或间接点全是 IAT 外部导入）。
                              ⚠ 与 U-T 的区别是「有没有干活」：U-T 什么都没做，U-T2 做了但不回话。
                              ⚠ 两个终态**互斥**，overlay 不会把其中一个改成另一个。

⚠ **U-L2f 不是「U-L3 的候补席」**：它承载的是一个**确定结论**（「只有通用帧」），
   不是「还没做完」。做完之后要么抬 U-L3（实质帧解出了）、要么留在 U-L2f（确认只有通用帧）。
⚠ 2026-10-27 之前 U-L4/U-L5 **恒为 0**：没有子码级证据源，纪律是「不许把码级 L4/L5 摊到子码上」。
   本条纪律保住的不虚高，代价是 278 个有 handler 的子码**无一能证「实装」** —— 连已经用
   socket 端到端跑通的 `0xE0/50` 也停在 U-L3，账面于是永远显示「子码进度为零」。
   现改为**子码级字符串证据**自动判，见 `scan_sub_mentions()` 头注。
   **仍不许把码级 L4/L5 摊到子码上** —— 两个判据各按自己的证据判，只是判据本身下沉到子码。
   U-T / U-T2 是**出口不是台阶**：它们表示「原版就这样」，与 U-L0「还没查」是两回事。
   判据与实测见 `docs/L0_空实现终态_2026-10-18.md` 与 `docs/U-T2_原版不回帧_2026-10-19.md`。

⚠ 切段口径（刀5 修）：子码段**切在 `default:` 之前**。此前只认下一个 `case`，
   最后一个子码的段会吞掉 `default:` 分支，把 PacketUnk 日志器 `sub_1404B48B0`
   当成 handler ⇒ 23 个单元被误记为「U-L2 有专属 handler」。

## 判据来源（全部一手）
  · 分发器 `sub_1404162C0` 的伪码（`ida_pseudo/GameServer_pseudo`）
  · 厂商名映射器 `sub_140280270` → `docs/gs_vendor_names.tsv`
  · v2 码表 `_gs_cg_table_v2.tsv` 的 level==2 行

用法：python S21-GameServer/tools/gs_unit_ledger.py [--tsv <输出>] [--check]
"""
import csv
import glob
import io
import json
import os
import re
import sys
from collections import Counter, OrderedDict, defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GS = os.path.join(ROOT, "S21-GameServer")
DOCS = os.path.join(GS, "docs")
IDA = os.path.join(ROOT, ".ida-mcp")
PSEUDO = os.path.join(ROOT, "ida_pseudo", "GameServer_pseudo")
DISPATCHER = 0x1404162C0
OUT = os.path.join(DOCS, "gs_unit_ledger.tsv")
# ★ 2026-10-18 刀3 续：子码级证据表（人工维护）。码级 overlay 管不到子码，
#   于是「0xBF 一个 L5」能盖住 35 个子协议 —— 本表就是给单元账供料的。
SUB_OVERLAY = os.path.join(DOCS, "gs_sub_overlay.tsv")

STAGES = ["U-L0 无名无handler", "U-L1 有名", "U-L2 有专属handler",
          # ★ 2026-10-18 刀11：中间档「部分帧取证」。插在 U-L2 与 U-L3 之间 ⇒
          #   **其后所有档的下标都 +1**，故下方一律走 STAGE_IDX 取名，禁止再写死下标。
          "U-L2f 部分帧取证",
          "U-L3 帧取证", "U-L4 注册", "U-L5 实装",
          # ★ 2026-10-18 刀5：**终态档**（T = Terminal）。不是台阶，是出口：
          #   这些单元已经被逐个体读过，结论是「原版自己就不处理」，再往上抬没有意义。
          #   与码级先例同构：第八十八轮的「吞掉组」(0x89..0xB5) 记的就是「原版 case 体为空」。
          "U-T 原版空实现（终态）",
          # ★ 2026-10-19 刀20：**第二个终态档**。与 U-T 的区别是「有没有干活」：
          #   U-T  = case 体空 / 空桩 ⇒ **什么都没做**；
          #   U-T2 = 有 handler、**确实执行**（改状态/写日志/调业务），但**从不产生回帧**。
          #   判据（三条同时成立，见 docs/U-T2_原版不回帧_2026-10-19.md）：
          #     ① handler 体内零发送调用（`sub_14048E280` / `sub_1404DF4C0`）
          #     ② 直接调用图 ≤6 跳到不了任何发送器
          #     ③ 调用子树里**没有**可能到达发送器的间接调用
          #        （子树零间接，或间接点全是 IAT 外部导入）
          #   ⚠ 两个终态**互斥**：overlay 不会把 U-T 改成 U-T2（反之亦然），见下方 TERMINALS。
          "U-T2 原版不回帧（终态）"]

# 短码 → STAGES 下标。
# ★ **不能再拿短码里的数字当下标**：原写法是 `re.fullmatch(r"U-L(\d)")` 后直接
#   `want = int(m.group(1))`，靠「U-L3 的下标正好是 3」这个巧合工作。插入 U-L2f 之后
#   该巧合失效 —— `U-L3` 会静默映射到 `U-L2f`，而且不报错、只是账错。
STAGE_IDX = {s.split()[0]: i for i, s in enumerate(STAGES)}
# ★ 刀20：`U-T2` 必须能被 `fullmatch` 认出来。旧正则 `U-L\d+f?|U-T` 会把 `U-T2`
#   匹配成 `U-T` + 尾巴 `2` ⇒ fullmatch 失败 ⇒ **整行档位被静默忽略**（本仓已踩过同款坑）。
STAGE_SHORT_RE = re.compile(r"U-L\d+f?|U-T2?")
# 终态之间互斥：不允许用 overlay 把一个终态「抬」成另一个终态。
TERMINALS = {"U-T", "U-T2"}

# 终态子型（写进 note；evidence 由 gs_sub_overlay.tsv 补）
TERM_STUB = "空桩"            # case 体只调一个 `retn 0` 的空函数（7 个）
TERM_RETURN = "空实现·return"  # case 体裸 `return;`（吞包，不记日志）
TERM_DEFAULT = "空实现·default"  # case 体空/`break;` ⇒ 落到 switch 之后（PacketUnk 日志后丢弃）
# 终态单元的唯一证据档（45 个单元共用；逐单元原始 case 体在该文档 §二 全表）
TERMINAL_DOC = "docs/L0_空实现终态_2026-10-18.md"

# ★ 2026-10-18 刀6：**指令级订正**。9.3 伪码把这两处渲染成 `break;`（看着像落 default），
#   但 9.5 伪码 + 跳表实测都是**静默 return** —— 出口是公共尾声 loc_14041A187
#   （`add rsp,0xD0; pop rdi/rsi/rbx; retn`），不经过 PacketUnk 日志：
#     · 0xDB/case 219：`cmp ecx,6` 命中 ⇒ sub==9 ⇒ loc_14041A187（0x140418E38）
#     · 0xF1/case 241：`cmp ecx,1` 命中 ⇒ sub==3 ⇒ loc_14041A187（0x1404198A6）
#   ⇒ 子型从「default」改判「return」。证据见该文档 §五。
TERM_OVERRIDE = {"0xDB/09": TERM_RETURN, "0xF1/03": TERM_RETURN}

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(errors="replace")
    except (AttributeError, ValueError):
        pass


# ★ 2026-10-27：子码级「注册 / 点名」两个自动判据（补上 U-L4/U-L5 自 2026-10-18 立档起恒为 0 的空档）。
#   动因：旧纪律「注册与用例都是码级的、不向子码传播」防住了虚高，代价是 278 个有 handler
#   的子码**无一能证实装** —— 连已用真实 socket 端到端跑通的 `0xE0/50` 也停在 U-L3，
#   账面于是永远显示「子码进度为零」。这条纪律要保的是「不虚高」，不是「不许有证据」。
#   现改为**子码级字符串证据**，两个判据与码级 L4/L5 的语义一一对齐：
#     U-L4 注册 —— `src/*.cs`（**排除台架**）里出现该 `0xNN/0xNN` 对
#     U-L5 实装 —— 任一**台架**（`SelfTest*` / `IntegrationSelfTest*`）点名该对
#   ⚠ 边界：这是**字符串级**证据，只证明「有人按这个 (code, sub) 写过程序 / 断言过」，
#     **不证明帧布局等价、不证明客户端可达**。强度等同码级 L4「源码里有该码的常量」，
#     不越级到 U-L3 要求的「实质回帧字段偏移已落地」之上 —— 后者仍只由 overlay 给。
#   ⚠ 只认父码**真实拥有**的子码：`0xD1/0xEB`、`0x85/0x86` 这类「两个一级码并列」的写法
#     会被合法子码集过滤掉（0xD1 只有 00/01）。
SUB_MENTION_RE = re.compile(r"0x([0-9A-Fa-f]{2})/0x([0-9A-Fa-f]{2})")


def scan_sub_mentions():
    """扫 src 下 `.cs`，返回 (src_hits, test_hits)，元素为 (code_int, sub_int)。

    `src_hits` 排除台架文件（`SelfTest*` / `IntegrationSelfTest*`）⇒ 供 U-L4；
    `test_hits` 只收台架文件 ⇒ 供 U-L5。
    """
    src_hits, test_hits = set(), set()
    src_dir = os.path.join(GS, "src")
    if not os.path.isdir(src_dir):
        return src_hits, test_hits
    for name in sorted(os.listdir(src_dir)):
        if not name.endswith(".cs"):
            continue
        is_test = name.startswith("SelfTest") or name.startswith("IntegrationSelfTest")
        try:
            with io.open(os.path.join(src_dir, name), encoding="utf-8", errors="replace") as fh:
                text = fh.read()
        except OSError:
            continue
        for m in SUB_MENTION_RE.finditer(text):
            pair = (int(m.group(1), 16), int(m.group(2), 16))
            (test_hits if is_test else src_hits).add(pair)
    return src_hits, test_hits


def read_tsv(path):
    if not os.path.exists(path):
        return []
    with io.open(path, encoding="utf-8-sig", errors="replace") as fh:
        return [r for r in csv.reader(fh, delimiter="\t")
                if r and r[0].strip() and not r[0].startswith("#")]


def load_dispatcher():
    lib = {}
    for p in sorted(glob.glob(os.path.join(PSEUDO, "shard_*.json"))):
        with io.open(p, encoding="utf-8", errors="replace") as fh:
            lib.update({int(k, 16): v for k, v in json.load(fh).items() if isinstance(v, str)})
    return lib[DISPATCHER]


def case_bodies(text):
    marks = list(re.finditer(r"^      case (\d+)LL\s*:\s*$", text, re.M))
    out = {}
    for i, m in enumerate(marks):
        end = marks[i + 1].start() if i + 1 < len(marks) else len(text)
        out[int(m.group(1))] = text[m.end():end]
    return out


def first_switch_block(body):
    """取 case 体内**第一个** `switch ( ... [3]/[4] )` 的花括号块；没有则返回 None。"""
    m = re.search(r"switch \( [^)]*\[\s*([34])\s*\] \)", body)
    if not m:
        return None, None
    bi = body.find("{", m.end())
    if bi < 0:
        return None, None
    depth, j = 0, bi
    while j < len(body):
        if body[j] == "{":
            depth += 1
        elif body[j] == "}":
            depth -= 1
            if depth == 0:
                return body[bi + 1:j], m.group(1)
        j += 1
    return None, None


SUB_CASE = re.compile(r"^\s*case\s+(0x[0-9A-Fa-f]+|\d+)u?\s*:\s*$", re.M)


def resolve_handler(body, seg):
    """子码段里的 handler：直接 `sub_` 优先；`goto LABEL_xx` 回溯到标签后的第一个 `sub_`。"""
    m = re.search(r"\b(sub_[0-9A-Fa-f]{6,})\s*\(", seg)
    if m:
        return m.group(1).lower()
    g = re.search(r"goto (LABEL_\d+)", seg)
    if g:
        lm = re.search(r"^\s*%s:\s*$" % re.escape(g.group(1)), body, re.M)
        if lm:
            tail = body[lm.end():]
            m2 = re.search(r"\b(sub_[0-9A-Fa-f]{6,})\s*\(", tail)
            if m2:
                return m2.group(1).lower()
    return ""


def classify_terminal(h, seg):
    """判定「原版自己不处理」的子码终态。返回终态子型字符串，或 ""（不是终态）。

    判据全部来自 case 体原文，不做语义猜测：
      · 空桩      —— 体内只调一个 `retn 0` 的空函数（IDA 里名字是 pfnAPC /
                     _initialize_denormal_control；7 个）
      · return    —— 体内裸 `return;`：吞包且**不记日志**
      · default   —— 体内 `break;` 或空体：出 switch 后落到 PacketUnk 日志分支
    """
    if h:
        return ""
    if "pfnAPC(" in seg or "initialize_denormal_control(" in seg:
        return TERM_STUB
    if re.search(r"\breturn\b", seg):
        return TERM_RETURN
    if seg.strip().startswith("break") or not seg.strip():
        return TERM_DEFAULT
    return ""


def parse_subs(body):
    """返回 {sub: (handler, 是否空子码)}；分组标签（`case 0u:` 紧跟 `case 0xBu:`）合并处理。"""
    block, idx = first_switch_block(body)
    if block is None:
        return {}, idx
    # ★ 2026-10-18 刀5：**先切在 `default:` 之前**。
    #   此前段切分只认下一个 `case`，于是最后一个子码的段一路吞到 `default:` 分支，
    #   `resolve_handler` 抓到的第一个 `sub_` 就是 PacketUnk 日志器 `sub_1404B48B0`
    #   ⇒ 23 个单元被误记为「U-L2 有专属 handler」（0xB2×16 · 0x3E/A7·A9·AF ·
    #   0xD2/10 · 0xDB/09 · 0xE7/03 · 0xF1/03）。码级台账在 0648e36 修过同一个病，
    #   刀3 新立的单元账又犯了一次。`goto LABEL` 的回溯仍走完整 body，不受影响。
    dm = re.search(r"^\s*default\s*:\s*$", block, re.M)
    if dm:
        block = block[:dm.start()]
    marks = list(SUB_CASE.finditer(block))
    out, pending = {}, []
    for i, m in enumerate(marks):
        end = marks[i + 1].start() if i + 1 < len(marks) else len(block)
        seg = block[m.end():end]
        code = int(m.group(1), 0)
        if not seg.strip():
            pending.append(code)
            continue
        h = resolve_handler(body, seg)
        for c in pending + [code]:
            out[c] = (h, classify_terminal(h, seg))
        pending = []
    for c in pending:
        out[c] = ("", TERM_DEFAULT)
    return out, idx


def load_vendor():
    """{code: {sub: name}}（只取非 `- Unk` 的）。"""
    out = defaultdict(dict)
    for r in read_tsv(os.path.join(DOCS, "gs_vendor_names.tsv")):
        if len(r) < 5:
            continue
        m = re.match(r"0[xX]([0-9A-Fa-f]{1,2})$", r[0].strip())
        if not m:
            continue
        c = int(m.group(1), 16)
        for kv in r[3].split(";"):
            if "=" not in kv:
                continue
            k, v = kv.split("=", 1)
            if v and not v.endswith("- Unk"):
                out[c][int(k, 0)] = v.strip()
    return out


def load_v2():
    """{code: {sub: name}} —— `_gs_cg_table_v2.tsv` 的 level==2 行。"""
    out = defaultdict(dict)
    for r in read_tsv(os.path.join(IDA, "_gs_cg_table_v2.tsv")):
        if len(r) < 5 or r[0].strip() != "2":
            continue
        m = re.match(r"0[xX]([0-9A-Fa-f]+)", r[1].strip())
        mm = re.search(r"==\s*(0[xX][0-9A-Fa-f]+|\d+)", r[2])
        if m and mm:
            out[int(m.group(1), 16)][int(mm.group(1), 0)] = r[3].strip()
    return out


def load_sub_overlay():
    """UNIT → (stage, family, evidence, note, optional native handler); reject missing evidence."""
    out, bad = {}, []
    for r in read_tsv(SUB_OVERLAY):
        if len(r) < 4:
            continue
        unit = r[0].strip().upper()
        if not re.fullmatch(r"0X[0-9A-F]{2}/[0-9A-F]{2}", unit):
            continue
        ev = r[3].strip()
        if ev and ev != "-" and not os.path.exists(os.path.join(GS, ev)) \
                and not os.path.exists(os.path.join(ROOT, ev)):
            bad.append((unit, ev))
            continue
        out[unit] = (r[1].strip(), r[2].strip(), ev,
                     r[4].strip() if len(r) > 4 else "",
                     r[5].strip() if len(r) > 5 else "")
    return out, bad


def main():
    text = load_dispatcher()
    bodies = case_bodies(text)
    vendor, v2 = load_vendor(), load_v2()

    units = []
    fam_stat = []
    for code in sorted(bodies):
        body = bodies[code]
        subs, idx = parse_subs(body)
        if not subs:
            units.append(OrderedDict([
                ("unit", "0x%02X" % code), ("code", "0x%02X" % code), ("sub", "-"),
                ("kind", "单码"), ("name", ""), ("name_src", "-"), ("family", "-"),
                ("handler", ""), ("stage", ""), ("evidence", "-"), ("note", ""),
            ]))
            continue
        named = sum(1 for s in subs if vendor.get(code, {}).get(s) or v2.get(code, {}).get(s))
        withh = sum(1 for s, (h, _) in subs.items() if h)
        fam_stat.append((code, idx, len(subs), named, withh))
        for s in sorted(subs):
            h, term = subs[s]
            term = TERM_OVERRIDE.get("0x%02X/%02X" % (code, s), term)
            nm = vendor.get(code, {}).get(s) or v2.get(code, {}).get(s) or ""
            src = "A-厂商" if vendor.get(code, {}).get(s) else ("A-v2表" if v2.get(code, {}).get(s) else "-")
            # ★ 终态优先于一切台阶：已经读透了，就没有「无名」可言。
            #   名字照样保留（0x3E/A7·A9·AF 有厂商名），只是不再占 U-L1。
            stage = (STAGES[STAGE_IDX["U-T"]] if term else
                     (STAGES[STAGE_IDX["U-L2"]] if h else
                      (STAGES[STAGE_IDX["U-L1"]] if nm else STAGES[STAGE_IDX["U-L0"]])))
            note = ("原版空实现（%s）⇒ 我方正确行为 = 吞包不回帧" % term) if term else ""
            units.append(OrderedDict([
                ("unit", "0x%02X/%02X" % (code, s)), ("code", "0x%02X" % code),
                ("sub", "0x%02X" % s), ("kind", "码族"), ("name", nm or "-"),
                ("name_src", src), ("family", "-"), ("handler", h or "-"),
                ("stage", stage), ("evidence", TERMINAL_DOC if term else "-"), ("note", note),
            ]))

    # 单码的 name/handler 从码级台账继承（口径一致，便于对照）
    ledger = {r[0]: r for r in read_tsv(os.path.join(DOCS, "gs_coverage_ledger.tsv")) if r[0].startswith("0x")}
    for u in units:
        if u["kind"] != "单码":
            continue
        row = ledger.get(u["code"])
        if row and len(row) > 8:
            u["name"] = row[2]
            u["handler"] = row[6]
            u["stage"] = row[7]
            # 单码的 name_src 取码级台账**末列**（刀2 加的；列只追加，索引 12 是现值）
            u["name_src"] = row[12] if len(row) > 12 else "-"

    # ★ 子码级 overlay：族属 / 证据 / 可以抬的台阶（只抬不降）
    subov, bad_sub = load_sub_overlay()
    # Explicit child evidence turns a parser's single-code placeholder into a
    # family. Do not count the parent both as a single unit and as its children.
    overlay_parents = {unit.split('/')[0] for unit in subov}
    promoted = {int(u["code"], 16) for u in units
                if u["kind"] == "单码" and u["code"].upper() in overlay_parents}
    units = [u for u in units if not (u["kind"] == "单码" and int(u["code"], 16) in promoted)]
    for code in sorted(promoted):
        children = [value for unit, value in subov.items() if unit.startswith('0X%02X/' % code)]
        fam_stat.append((code, '3', len(children), 0, sum(bool(value[4]) for value in children)))
    # A few recovered subcode handlers live behind calls in the primary dispatcher,
    # so parse_subs() cannot see their inner switch. Keep explicit overlay units in
    # the unit ledger anyway; the overlay is the source of truth for those entries.
    existing_units = {u["unit"].upper() for u in units}
    for overlay_unit in sorted(subov):
        if overlay_unit in existing_units:
            continue
        code, sub = overlay_unit.split("/")
        unit = "0x%02X/%02X" % (int(code, 16), int(sub, 16))
        code = "0x%02X" % int(code, 16)
        sub = "0x%02X" % int(sub, 16)
        units.append(OrderedDict([
            ("unit", unit), ("code", code), ("sub", sub), ("kind", "码族"),
            ("name", "-"), ("name_src", "-"), ("family", "-"),
            ("handler", "-"), ("stage", STAGES[STAGE_IDX["U-L0"]]),
            ("evidence", "-"), ("note", ""),
        ]))
    for u in units:
        ov = subov.get(u["unit"].upper())
        if not ov:
            continue
        stage, fam, ev, n2, handler = ov
        if handler:
            u["handler"] = handler
        # overlay 里允许写短码 `U-L3` / `U-L2f` / `U-T`，或整串 `U-L3 帧取证` —— 都认
        # （踩过：只认整串时写短码的行会被**静默忽略**，U-L3 一直是 0）。
        # ★ 短码一律经 STAGE_IDX 查表，**不用短码里的数字当下标**（见 STAGE_IDX 处注释）。
        want = None
        m = STAGE_SHORT_RE.fullmatch(stage.strip())
        if m:
            want = STAGE_IDX.get(m.group(0))
            if want is None:
                print("⚠ overlay 的 stage %r 不在阶梯里（%s）—— 该行档位被忽略"
                      % (stage, u["unit"]))
        elif stage in STAGES:
            want = STAGES.index(stage)
        if want is not None:
            cur = u["stage"] if u["stage"] in STAGES else STAGES[0]
            cur_short = cur.split()[0]
            want_short = STAGES[want].split()[0]
            # ★ 刀20：终态互斥 —— U-T 与 U-T2 都是出口，不许互相「抬」。
            if cur_short in TERMINALS and want_short in TERMINALS and cur_short != want_short:
                pass
            else:
                u["stage"] = STAGES[max(STAGES.index(cur), want)]
        u["family"] = fam or "-"
        if ev and ev != "-":
            u["evidence"] = ev
        if n2:
            u["note"] = (u["note"] + " | " + n2).strip(" |")

    # ── U-L4 / U-L5：子码级字符串证据（判据与边界见 scan_sub_mentions 头注）──
    #   终态（U-T/U-T2）不参与：已经读透的单元没有「进度」可言，抬档只会污染分母。
    src_hits, test_hits = scan_sub_mentions()
    valid = {(int(u["code"], 16), int(u["sub"], 16))
             for u in units if u["kind"] == "码族" and u["sub"] != "-"}
    registered = {p for p in src_hits if p in valid}
    exercised = {p for p in test_hits if p in valid}
    for u in units:
        if u["kind"] != "码族" or u["sub"] == "-":
            continue
        key = (int(u["code"], 16), int(u["sub"], 16))
        cur = u["stage"]
        if cur.split()[0] in TERMINALS:
            continue
        want = STAGE_IDX["U-L5"] if key in exercised else (
            STAGE_IDX["U-L4"] if key in registered else None)
        if want is None:
            continue
        have = STAGES.index(cur) if cur in STAGES else 0
        u["stage"] = STAGES[max(have, want)]
        tag = "台架点名" if key in exercised else "源码登记"
        u["note"] = (u["note"] + " | %s（0x%02X/0x%02X）" % ((tag,) + key)).strip(" |")

    by_stage = Counter(u["stage"] for u in units)
    fam_only = [u for u in units if u["kind"] == "码族"]

    if "--tsv" in sys.argv:
        path = sys.argv[sys.argv.index("--tsv") + 1]
    else:
        path = OUT
    if bad_sub:
        print("⚠ 子码 overlay 有 %d 行证据文档不存在（已拒收，不计入账）：" % len(bad_sub))
        for unit, ev in bad_sub[:8]:
            print("    %s  → %s" % (unit, ev))
        if "--check" in sys.argv:
            print("FAIL 子码 overlay 引用了不存在的证据文档 —— 补文档或删行，不许留悬空引用")
            return 1

    buf = io.StringIO()
    buf.write("# 协议单元账（刀3 · 2026-10-18 立；刀5 加终态档 U-T；刀11 加中间档 U-L2f；刀20 加终态档 U-T2）—— 一行 = 一个 (code, sub) 或一个单码\n")
    buf.write("# 口径见 S21-GameServer/tools/gs_unit_ledger.py 头注；U-L4 = 源码（排除台架）出现该 0xNN/0xNN 对，U-L5 = 台架点名该对（2026-10-27 起自动判，字符串级证据）；\n")
    buf.write("#   U-L2f = 只解出通用帧/只有帧头没有字段（**不算 U-L3**）；U-T = 「原版空实现」终态；U-T2 = 「原版不回帧」终态（都是出口不是台阶，且互斥）\n")
    w = csv.DictWriter(buf, fieldnames=list(units[0].keys()), delimiter="\t", lineterminator="\n")
    w.writeheader()
    w.writerows(units)
    content = buf.getvalue()

    if "--check" in sys.argv:
        if not os.path.exists(OUT):
            print("FAIL 单元账不存在：%s" % os.path.relpath(OUT, ROOT))
            return 1
        with io.open(OUT, encoding="utf-8", errors="replace") as fh:
            have = fh.read()
        if have != content:
            fresh, repo = content.splitlines(), have.splitlines()
            print("FAIL 单元账与直出不符：直出 %d 行 / 仓内 %d 行" % (len(fresh), len(repo)))
            for i in range(min(len(fresh), len(repo))):
                if fresh[i] != repo[i]:
                    print("  首个差异 @第 %d 行\n    直出: %s\n    仓内: %s"
                          % (i + 1, fresh[i][:120], repo[i][:120]))
                    break
            return 1
        print("OK 单元账与直出逐行一致（%d 行）" % (len(content.splitlines())))
        return 0

    with io.open(path, "w", encoding="utf-8", newline="") as fh:
        fh.write(content)

    print("== 协议单元账（刀3）==")
    print(f"  一级码 {len(bodies)} ⇒ 单元 {len(units)} = 单码 {len(bodies) - len(fam_stat)} + 子码 {len(fam_only)}")
    print(f"  码族 {len(fam_stat)} 个（判别字节 帧[3] {sum(1 for f in fam_stat if f[1] == '3')} · 帧[4] "
          f"{sum(1 for f in fam_stat if f[1] == '4')}）")
    print()
    single_stat = Counter(u["stage"] for u in units if u["kind"] == "单码")
    print(f"  ① 单码 {sum(single_stat.values())}（沿用**码级**阶梯，与 gs_coverage_ledger 一致）：")
    for s in ("L0 无名", "L1 有名", "L2 有handler", "L3 帧取证", "L4 注册", "L5 实装", "L6 真机"):
        if single_stat.get(s):
            print(f"    {s:<16} {single_stat[s]:>4}")
    print()
    print(f"  ② 子码 {len(fam_only)}（用**单元**阶梯，口径见本工具头注）：")
    for s in STAGES:
        print(f"    {s:<20} {by_stage.get(s, 0):>4}")
    named = sum(1 for u in fam_only if u["name"] not in ("-", ""))
    withh = sum(1 for u in fam_only if u["handler"] != "-")
    terms = [u for u in fam_only if u["stage"] == STAGES[STAGE_IDX["U-T"]]]
    tstat = Counter("空桩" if "空桩" in u["note"] else
                    ("return" if "return" in u["note"] else "default")
                    for u in terms)
    print(f"\n  子码维度：有名 {named}/{len(fam_only)} · 有专属 handler {withh}/{len(fam_only)}"
          f" · 终态 {len(terms)}（空桩 {tstat['空桩']} · return {tstat['return']} · default {tstat['default']}）")
    nt2 = by_stage.get(STAGES[STAGE_IDX["U-T2"]], 0)
    print(f"  ★ U-T2 原版不回帧：{nt2} 条（有 handler、确实执行、从不回帧；与 U-T 互斥）")
    fam = sum(1 for u in fam_only if u["family"] not in ("-", ""))
    print(f"  族属：已定族 {fam}/{len(fam_only)}（只认 handler 串直接写明的；猜的不填）")
    up = [by_stage.get(STAGES[STAGE_IDX[k]], 0) for k in ("U-L3", "U-L4", "U-L5")]
    n2f = by_stage.get(STAGES[STAGE_IDX["U-L2f"]], 0)
    if sum(up) == 0:
        print("  ⚠ U-L3/L4/L5 全 0 是**实情**：overlay / 常量 / 用例都是码级的，不向子码传播。")
    else:
        print("  ✓ 已有 %d 条子码到 U-L3+（U-L3 %d / U-L4 %d / U-L5 %d）；"
              "另 U-L2f 部分帧取证 %d 条（**不计入 U-L3+**）。"
              % (sum(up), up[0], up[1], up[2], n2f))
    print("\n  子码最多的 8 个码族：")
    for code, idx, n, nm, wh in sorted(fam_stat, key=lambda x: -x[2])[:8]:
        print(f"    0x{code:02X}  帧[{idx}]  {n:>2} 子码  有名 {nm:>2}  handler {wh:>2}")
    print(f"\n写出：{os.path.relpath(path, ROOT)}")

    if "--check" in sys.argv:
        return 0
    return 0


if __name__ == "__main__":
    sys.exit(main())
