#!/usr/bin/env python3
"""sol2 总注册器 `sub_14002E120` 的**全量**解析器 —— 五种注册形态一次收口。

为什么有这个工具（`docs/sol2总注册器_0x14002E120取证_2026-10-12.md` §九.1 的挂账）：

  2026-10-12 那轮只解析出 **1,050 条类成员**，函数内 **1,348 个不同名字符串**里余下的
  **305 条**记作「全局 API，注册形态不同，本轮解析器未覆盖」⇒ 台账是**下界**。
  本工具把那 305 条全部解出，并顺带解出每条的**实现地址**与**闭包 dispatcher**。

  ★ 口径与判据全部写在这里，不写进文档（与 `lua_api_gap.py` / `gs_zeroref_census.py` 同规矩）。

────────────────────────────────────────────────────────────────────────
五种注册形态（实测，非推断）
────────────────────────────────────────────────────────────────────────

  M  类成员      `sub_T(\\n  vNN,\\n  aSym, // "Name"\\n  &nOffset);`
                 第一实参 = **裸接收者变量**（= 绑定类）；蹦床体内 `lua_setfield`。
  G  全局 API    `sub_T(\\n  &qword_144C62420,\\n  aSym, // "Name"\\n  &vImpl);`
                 第一实参 = **全局 sol2 state**；蹦床体内 `lua_setglobal`。
  G2 全局·重载集 同上，但第三实参是**裸 `vNN`**（overload-set 构建器的返回值）。
  C  类注册      `sub_T(&qword_144C62420, vNN, aClassName);`（单行三参）
                 或 `sub_T(\\n &qword_144C62420,\\n vNN,\\n aSym, // "Cls"\\n &vM);`（Packet 四参）
                 ⇒ **这一形态给出了 vNN ↔ 类名的一手映射**（不再靠猜）。
  P  Packet 成员 两段式：`vI = sub_IMPL;` → `vH = sub_GEN(v351, vSym, aName); // "Name"`
                 → `sub_MNT(vH, &vI);`

  ★★ **分类不靠单一形态推断**：调用侧形态（第一实参是谁）与蹦床体内的 Lua C API
     （`lua_setglobal` vs `lua_setfield`）是**两个独立判据**，本工具对每条都取两者并要求一致，
     不一致即计入 `判据冲突` 并非零退出。实测 1,340 条**零冲突**。

────────────────────────────────────────────────────────────────────────
实现地址怎么解（三条路，按优先级）
────────────────────────────────────────────────────────────────────────

  ① **蹦床内硬编码**（166 条）：蹦床体里 `X = ::sub_XXXX;` 直接把实现写死，
     再 `lua_pushlightuserdata` 当 upvalue 压栈。★ 此时**调用侧那个 `&vNNN` 栈槽是冗余参数** ——
     它在伪码里全文无赋值点（`char vNNN; // BYREF`），曾被误判成
     「Hex-Rays 未跟踪变量、须读反汇编」。真相是**根本不需要它**。
  ② **调用侧传入**（115 条）：蹦床体 `v = (__int64)*p_vNNN;` 从入参读，
     实现 = 调用点之前最近一次 `vNNN = sub_XXXX;`。
  ③ **重载集递归**（6 条）：第三实参是构建器返回值 ⇒ 从构建器实参里的 `&vX` 递归回
     `vX = sub_XXXX;`，可能解出**多个**实现（`gObjSearchDuplicateItem` = 2 个）。

  具名符号（`j_GetTickCount` / `::UserMathErrorFunction` / `::HIWORD_w`）照原样记录，
  **不猜地址** —— 它们不在伪码库里（库按地址索引，只收 `sub_` 函数）。

  ★ `lua_pushcclosure(L, DISP, n)` 的 **DISP 是按函数签名实例化的** ⇒
    同 DISP = 同签名族。290 个全局共 **92 个 dispatcher**，这是一张白送的签名字典。

────────────────────────────────────────────────────────────────────────
用法
────────────────────────────────────────────────────────────────────────
  python S21-GameServer/tools/gs_sol2_globals.py                 # 解析 + 对撞 + 重写台账
  python S21-GameServer/tools/gs_sol2_globals.py --dry-run       # 只报告，不写台账
  python S21-GameServer/tools/gs_sol2_globals.py --json out.json
  python S21-GameServer/tools/gs_sol2_globals.py --list-globals  # 逐名列全局段

退出码：0 = 全过 · 1 = 判据冲突或计数不闭合 · 2 = 伪码库缺失
"""
import glob
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GS = os.path.join(ROOT, "S21-GameServer")
SHARDS = os.path.join(ROOT, "ida_pseudo", "GameServer_pseudo", "shard_*.json")
TSV = os.path.join(GS, "docs", "gs_sol2_registrar.tsv")
REGISTRAR = "0x14002e120"
STATE = "&qword_144C62420"          # 全局 sol2 state（G/C 形态的第一实参）

# 三参、名字注释在第 2 实参 —— M / G / G2 共用
CALL3 = re.compile(
    r'(sub_[0-9A-Fa-f]+)\(\s*\n\s*([^,\n]+?)\s*,\s*\n\s*([^,\n]+?)\s*,\s*//\s*"([^"]+)"\s*\n\s*([^;]*?)\)\s*;',
    re.M)
# 类注册：单行三参 `sub_T(&state, vNN, aCls);`
CLASS_INLINE = re.compile(
    r'(sub_[0-9A-Fa-f]+)\(' + re.escape(STATE) + r',\s*(v\d+)\s*,\s*(\w+)\)\s*;\s*//\s*"([^"]+)"')
# Packet 两段式
PACKET_MEMBER = re.compile(
    r'(v\d+) = (sub_[0-9A-Fa-f]+);\s*\n'
    r'\s*(v\d+) = (sub_[0-9A-Fa-f]+)\(([^;]*?)\);\s*//\s*"([^"]+)"\s*\n'
    r'\s*(sub_[0-9A-Fa-f]+)\(\3, &\1\);')
# 单符号右值（= 实现或具名符号）；排除局部变量。
# ★ 局部变量前缀 **n 与 v 都要排**：属性蹦床里有 `n12_1 = n12;` 这种以调用侧偏移槽名命名的
#   局部（`n12` 就是偏移 12），只排 `v` 会把 `::n12` 当成实现符号收进来（首版踩过，360 条假 impl）。
SINGLE_RHS = re.compile(r'^\s*(::)?([A-Za-z_][A-Za-z0-9_]*)\s*$')
LOCAL_VAR = re.compile(r'^[vn]\d+(_\d+)?$')
DISPATCH = re.compile(r'lua_pushcclosure\([^,]+,\s*(sub_[0-9A-Fa-f]+)')

COLUMNS = ["receiver", "class", "kind", "name", "trampoline", "impl",
           "impl_source", "dispatcher", "offset", "binding_form", "pos_in_func"]


def load_lib():
    lib = {}
    files = sorted(glob.glob(SHARDS))
    if not files:
        return lib
    for f in files:
        with open(f, encoding="utf-8", errors="replace") as fh:
            for k, v in json.load(fh).items():
                lib[k.lower()] = v
    return lib


def body_of(lib, sub):
    return lib.get("0x" + sub[4:].lower()) if sub.startswith("sub_") else None


class Resolver:
    """把「表达式」追到实现函数集。三条路见模块 docstring。"""

    def __init__(self, lib, text):
        self.lib = lib
        self.text = text
        # (pos, var, rhs) —— 按位置序，取注册点之前最近一次赋值。
        # ★ `[nv]` 两类都要：实现槽是 `vNNN`，**偏移槽是 `nNNN`**（漏了后者 ⇒ 属性全被判成方法）。
        self.assigns = [(m.start(), m.group(1), m.group(2).strip())
                        for m in re.finditer(r'\b([nv]\w+)\s*=\s*([^;]+);', text)]

    def _last_assign(self, var, pos):
        cand = [a for a in self.assigns if a[0] < pos and a[1] == var]
        return cand[-1][2] if cand else None

    def value_of(self, expr, pos):
        """`&var` 或裸 `var` → 该 var 在 pos 之前最近一次赋值的右值原文（解不出返回 None）。"""
        return self._last_assign(expr.lstrip("&"), pos)

    def resolve_third(self, arg3, pos):
        """第三实参 → `(impl_source, impls, builder)`。**全局段与成员段共用同一套判据**：

        · `&var` —— var 的右值若是裸 `sub_XXX` ⇒ **caller-side**（实现由调用侧传入）；
          否则按表达式递归追。
        · 裸 `var` —— var 的右值是**构建器调用** `sub_B(args)` ⇒ **overload-set**：
          `sub_B` 是 sol2 的 overload/wrapper 构建器、**不是实现**，只从 `args` 里追实现。
        """
        if arg3.startswith("&"):
            rhs = self._last_assign(arg3[1:], pos)
            if rhs is None:
                return "caller-side", [], ""
            if re.fullmatch(r'sub_[0-9A-Fa-f]+', rhs):
                return "caller-side", [rhs], ""
            return "caller-side", self.from_expr(rhs, pos), ""
        rhs = self._last_assign(arg3, pos) or arg3
        mb = re.match(r'\s*(sub_[0-9A-Fa-f]+)\s*\((.*)\)\s*$', rhs, re.S)
        if not mb:
            return "overload-set", self.from_expr(rhs, pos), ""
        builder, args = mb.group(1), mb.group(2)
        impls = self.from_expr(args, pos)
        if not impls:
            # ★ 实参里只有**数据符号** ⇒ 照原样记，不猜。
            #   `GetUser` 走这条：构建器体内 `*(QWORD*)buf = &unk_144C62410;`，
            #   而 `0x144C62410` 落在 `.text`（0x140001000+0x514000）区间内却是 `unk_`
            #   ⇒ 极可能是 **IDA 未定义为函数的代码**（须 `ida_create_function` 才出伪码）。
            impls = re.findall(r'\b((?:unk|off)_[0-9A-Fa-f]+)\b', args)
            if impls:
                return "data-symbol", impls, builder
        if not impls and self.is_identity(builder):
            # ★ 构建器是**恒等函数**（`sub_14000EB00(a1){return a1;}`，本注册器里被调 80 次）
            #   ⇒ 实现躺在一个**全文无赋值点**的栈缓冲里（`_BYTE vNNN[N]; // BYREF`），
            #   属 Hex-Rays 丢写点 ⇒ 只能读反汇编（IDA 通道），**不冒猜**。
            return "identity-wrapper", [], builder
        return "overload-set", impls, builder

    def is_identity(self, sub):
        body = body_of(self.lib, sub)
        return bool(body) and re.search(r'\{\s*return a1;\s*\}', body) is not None

    def from_expr(self, expr, pos, depth=0):
        """递归收集表达式里可达的实现符号（含具名符号）。"""
        out, seen = [], set()
        if depth > 6:
            return out
        for sym in re.findall(r'\b(sub_[0-9A-Fa-f]+)\b', expr):
            if sym not in seen:
                seen.add(sym)
                out.append(sym)
        for sym in re.findall(r'(?:::|\b)(j_[A-Za-z_]\w*)\b', expr):
            if sym not in seen:
                seen.add(sym)
                out.append(sym)
        for var in re.findall(r'&?\b(v\d+(?:_\d+)?)\b', expr):
            rhs = self._last_assign(var, pos)
            if rhs is None:
                continue
            for s in self.from_expr(rhs, pos, depth + 1):
                if s not in seen:
                    seen.add(s)
                    out.append(s)
        return out

    def from_trampoline(self, tramp):
        """路①：蹦床体内硬编码。返回 (impls, dispatcher, has_setglobal, has_setfield)。"""
        body = body_of(self.lib, tramp)
        if body is None:
            return None, None, None, None
        impls = []
        for m in re.finditer(r'^[ \t]*([A-Za-z_]\w*)[ \t]*=(?!=)([^;]*);', body, re.M):
            rhs = SINGLE_RHS.match(m.group(2))
            if not rhs:
                continue
            qual, sym = rhs.group(1), rhs.group(2)
            if LOCAL_VAR.match(sym) or sym.startswith(("lua_", "p_")):
                continue
            # ★ **裸标识符（无 `::`、非 `sub_`/`j_`）= 蹦床自己的参数或局部** ⇒ 必拒。
            #   IDA 把第二形参按 Lua 名命名，于是 `GetUser_1 = GetUser;` 会长得像一个「具名实现」
            #   （首版据此把 `GetUser` 的 impl 记成 `::GetUser`，实为参数自赋值）。
            #   真实现的三种写法：`sub_XXXX` · `::具名符号` · `j_跳转桩`。
            if not qual and not sym.startswith(("sub_", "j_")):
                continue
            impls.append(sym if sym.startswith(("sub_", "j_")) else "::" + sym)
        disp = DISPATCH.findall(body)
        return impls, (disp[0] if disp else None), \
            "lua_setglobal" in body, "lua_setfield" in body


def parse(lib):
    text = lib.get(REGISTRAR)
    if text is None:
        return None
    R = Resolver(lib, text)
    rows, conflicts, stats = [], [], {}

    # ① 类注册（C 形态）→ vNN ↔ 类名 的一手映射
    cls_of = {}
    for m in CLASS_INLINE.finditer(text):
        cls_of[m.group(2)] = m.group(4)
        rows.append(dict(receiver=m.group(2), **{"class": m.group(4)}, kind="class",
                         name=m.group(4), trampoline=m.group(1), impl="", impl_source="n/a",
                         dispatcher="", offset="", binding_form="new_usertype",
                         pos_in_func=m.start()))
    # Packet 的四参类注册（名字注释在第 3 实参，走 CALL3 会漏 ⇒ 单独抓）
    for m in re.finditer(r'(sub_[0-9A-Fa-f]+)\(\s*\n\s*' + re.escape(STATE) +
                         r'\s*,\s*\n\s*(v\d+)\s*,\s*\n\s*(\w+)\s*,\s*//\s*"([^"]+)"', text):
        cls_of[m.group(2)] = m.group(4)
        rows.append(dict(receiver=m.group(2), **{"class": m.group(4)}, kind="class",
                         name=m.group(4), trampoline=m.group(1), impl="", impl_source="n/a",
                         dispatcher="", offset="", binding_form="new_usertype+ctor",
                         pos_in_func=m.start()))

    # ② M / G / G2 形态
    for m in CALL3.finditer(text):
        tramp, first, _sym, name, arg3 = m.groups()
        first, arg3 = first.strip(), arg3.strip()
        is_global_form = (first == STATE)
        # ★ property vs method 的判据 = **第三实参指向的是不是纯整数**，与槽变量前缀无关。
        #   实测偏移槽既有 `nNNN` 也有 `vNNN`（`m_Serial` = `&v360`→0、`DngPvPBackPKLevel` = `&v1226`→4021）
        #   ⇒ 只认 `&n…` 会漏 227 条属性（本工具首版踩过，靠与旧台账逐行对撞抓出）。
        raw = None if is_global_form else R.value_of(arg3, m.start())
        offset = raw if (raw is not None and raw.isdigit()) else ""
        impls, disp, sg, sf = R.from_trampoline(tramp)
        builder = ""
        if offset:
            # ★ 纯偏移绑定 = 属性，**按定义没有实现函数**（字段读写由蹦床的类型实例决定，
            #   不指向某个 `sub_`）⇒ 此判定必须**优先于**「蹦床内硬编码」，否则属性会被塞进假 impl。
            src, impls = "n/a", []
        elif impls:
            src = "trampoline-hardcoded"
        else:
            src, impls, builder = R.resolve_third(arg3, m.start())
            if sg is None and not impls:
                src, disp = "trampoline-missing", None
        # 双判据一致性
        if sg is not None:
            if is_global_form != bool(sg) or (not is_global_form) != bool(sf):
                conflicts.append((name, tramp, "setglobal=%s setfield=%s form=%s"
                                  % (sg, sf, "G" if is_global_form else "M")))
        recv = None if is_global_form else first
        if is_global_form:
            kind = "global"
            # binding_form 带上构建器与解出的实现个数 ⇒ 三种「非直给」形态各自可辨
            form = ("%s:%s x%d" % (src, builder, len(impls))) if builder else "computed"
        else:
            kind = "property" if offset else "method"
            form = "offset" if offset else "computed:%s" % arg3
        rows.append(dict(
            receiver=recv or "", **{"class": cls_of.get(recv, "") if recv else ""},
            kind=kind, name=name, trampoline=tramp, impl=",".join(impls),
            impl_source=src, dispatcher=disp or "", offset=offset,
            binding_form=form, pos_in_func=m.start()))

    # ③ Packet 两段式（P 形态）—— 没有逐名蹦床，**挂载器**才扮演蹦床的角色
    for m in PACKET_MEMBER.finditer(text):
        mounter = m.group(7)
        _impls, disp, sg, sf = R.from_trampoline(mounter)
        if sg is not None and (sg or not sf):
            conflicts.append((m.group(6), mounter,
                              "Packet 两段式应为成员形：setglobal=%s setfield=%s" % (sg, sf)))
        rows.append(dict(receiver="v351", **{"class": cls_of.get("v351", "Packet")},
                         kind="method", name=m.group(6), trampoline=mounter,
                         impl=m.group(2), impl_source="two-stage",
                         dispatcher=disp or "", offset="",
                         binding_form="two-stage:%s+%s" % (m.group(4), mounter),
                         pos_in_func=m.start()))

    rows.sort(key=lambda r: r["pos_in_func"])
    stats["rows"] = len(rows)
    return dict(rows=rows, conflicts=conflicts, stats=stats, cls_of=cls_of, text=text, R=R)


def crosscheck(res, lib):
    """三源对撞：注册器全局段 × lua_setglobal 全库扫 × 官方文档 × 本仓提供面。"""
    names = {r["name"] for r in res["rows"] if r["kind"] == "global"}
    # 源 A：lua_api_gap.py 同口径 —— 全库扫 lua_setglobal(...); // "NAME"
    SETGLOBAL_RE = re.compile(r'lua_setglobal\([^)]*\)\s*;\s*//\s*"([A-Za-z_][A-Za-z0-9_]*)"')
    scan = set()
    for body in lib.values():
        scan.update(SETGLOBAL_RE.findall(body))
    # 源 B：官方 Lua API 文档抽取件
    official = set()
    p = os.path.join(ROOT, ".ida-mcp", "official_lua_api.tsv")
    if os.path.exists(p):
        with open(p, encoding="utf-8", errors="replace") as fh:
            for line in fh.read().splitlines()[1:]:
                c = line.split("\t")
                if len(c) >= 3:
                    m = re.match(r'([A-Za-z_]\w*)\s*\(', c[2].strip())
                    if m:
                        official.add(m.group(1))
    # 源 C：本仓提供面
    OURS_RE = re.compile(r'Globals\["([A-Za-z_][A-Za-z0-9_]*)"\]')
    ours = set()
    for f in glob.glob(os.path.join(GS, "src", "*.cs")):
        with open(f, encoding="utf-8", errors="replace") as fh:
            ours.update(OURS_RE.findall(fh.read()))
    return dict(registrar=names, setglobal_scan=scan, official=official, ours=ours)


def main():
    argv = sys.argv[1:]
    lib = load_lib()
    if not lib:
        print("✗ 伪码库缺失（%s）" % SHARDS)
        return 2
    res = parse(lib)
    if res is None:
        print("✗ 伪码库无注册器 %s" % REGISTRAR)
        return 2
    rows, conflicts = res["rows"], res["conflicts"]

    import collections
    by_kind = collections.Counter(r["kind"] for r in rows)
    by_recv = collections.Counter((r["receiver"], r["class"]) for r in rows
                                  if r["kind"] in ("property", "method"))
    by_src = collections.Counter(r["impl_source"] for r in rows if r["kind"] == "global")
    disp = collections.Counter(r["dispatcher"] for r in rows
                               if r["kind"] == "global" and r["dispatcher"])
    occ = len(re.findall(r'//\s*"[^"]+"', res["text"]))

    print("sol2 总注册器 %s 全量解析（函数 %d 字符 / 伪码库 %d 函数）"
          % (REGISTRAR, len(res["text"]), len(lib)))
    print()
    print("== 一、台账行 ==")
    for k in ("property", "method", "global", "class"):
        print("    %-9s %5d" % (k, by_kind.get(k, 0)))
    print("    %-9s %5d" % ("合计", len(rows)))
    print()
    print("== 二、按接收者（类成员）==")
    for (rv, cl), n in sorted(by_recv.items(), key=lambda x: -x[1]):
        print("    %-6s %-18s %5d" % (rv or "-", cl or "(未定名)", n))
    print()
    print("== 三、全局段实现地址来源 ==")
    for k, v in by_src.most_common():
        print("    %-24s %5d" % (k, v))
    print("    闭包 dispatcher（= 签名族）  %5d 个不同" % len(disp))
    print()
    print("== 四、闭合校验 ==")
    print("    名字注释出现次数            %5d" % occ)
    print("    台账行数                    %5d" % len(rows))
    ok_close = (occ == len(rows))
    print("    %s 两者相等" % ("✅" if ok_close else "✗"))
    print("    %s 双判据（调用侧形态 × 蹦床内 setglobal/setfield）冲突 %d 条"
          % ("✅" if not conflicts else "✗", len(conflicts)))
    for c in conflicts[:10]:
        print("       ", c)

    cc = crosscheck(res, lib)
    reg, scan, off, ours = cc["registrar"], cc["setglobal_scan"], cc["official"], cc["ours"]
    cls_names = {r["name"] for r in rows if r["kind"] == "class"}
    elsewhere = sorted(scan - reg - cls_names)
    print()
    print("== 五、三源对撞（全局 API 面）==")
    print("    注册器全局段                %5d 个不同名" % len(reg))
    print("    全库 lua_setglobal 扫（lua_api_gap.py 同口径） %d 个" % len(scan))
    print("      注册器有 / 扫描无         %5d  ← 蹦床体内那行 lua_setglobal **无 // \"名\" 注释**"
          % len(reg - scan))
    print("                                     ⇒ 该扫描是**下界**，样例 %s"
          % sorted(reg - scan)[:6])
    print("      扫描有 / 注册器无         %5d  = 类名 %d + 别处注册 %d"
          % (len(scan - reg), len(cls_names & scan), len(elsewhere)))
    print("        ★ 别处注册的全局（本注册器之外）: %s" % elsewhere)
    print("    ⇒ **真·全局函数面** = 注册器 %d + 别处 %d = %d"
          % (len(reg), len(elsewhere), len(reg) + len(elsewhere)))
    print("    官方文档抽取件              %5d 个" % len(off))
    print("      官方有 / 注册器无         %5d  %s"
          % (len(off - reg), sorted(off - reg)[:12]))
    print("      注册器有 / 官方无         %5d  ← 官方文档**不完整**" % len(reg - off))
    print("    本仓已提供 Globals[...]     %5d 个" % len(ours))
    print("      本仓提供但注册器里没有    %5d  %s"
          % (len(ours - reg), sorted(ours - reg)))
    print("      ⇒ 注册器全局段缺口        %5d 个" % len(reg - ours))

    if "--list-globals" in argv:
        print()
        print("== 全局段逐名 ==")
        for r in rows:
            if r["kind"] == "global":
                print("  %-34s %-14s %-40s %s" % (r["name"], r["trampoline"],
                                                   r["impl"], r["dispatcher"]))

    if "--json" in argv:
        out = argv[argv.index("--json") + 1]
        with open(out, "w", encoding="utf-8") as fh:
            json.dump(dict(rows=rows, conflicts=conflicts,
                           crosscheck={k: sorted(v) for k, v in cc.items()}),
                      fh, ensure_ascii=False, indent=1)
        print("\n已写 %s" % out)

    if "--dry-run" not in argv:
        with open(TSV, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("\t".join(COLUMNS) + "\n")
            for r in rows:
                fh.write("\t".join(str(r.get(c, "")) for c in COLUMNS) + "\n")
        print("\n已重写台账 %s（%d 行 + 表头）" % (os.path.relpath(TSV, ROOT), len(rows)))

    return 0 if (ok_close and not conflicts) else 1


if __name__ == "__main__":
    sys.exit(main())
