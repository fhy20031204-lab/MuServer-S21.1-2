# -*- coding: utf-8 -*-
"""
extract_functions.py
====================
IGCN S12 游戏服务端源码 —— C/C++ 函数全量抽取器。

对 .cpp / .h / .hpp 逐文件做字符级扫描，正确跳过：
  - 行注释 //  与 块注释 /* */
  - 字符串字面量 "..." 与字符字面量 '...'
  - 预处理指令 (#include / #define / #if ...) 所在的行
  - 预处理续行宏体内的伪函数声明

对每个函数定义 / 声明记录：
  server, module, path, file, kind(def/decl), class, owner, function,
  return_type, params, signature, line, end_line, body_lines, access,
  ctor/dtor/operator/static/inline/virtual/const-marker

输出: functions.json  (中间产物，供 md 生成器使用)
"""

import os
import re
import sys
import json
from collections import defaultdict

ROOT = r"E:\IGCN S21\IGCN-S9.5-完整版\zSources"
OUT_JSON = os.path.join(os.path.dirname(os.path.abspath(__file__)), "index", "s95_functions.json")

SRC_EXT = (".cpp", ".c", ".h", ".hpp", ".hxx", ".inl")

COMPONENTS = ("DataServer",)

# ---------------------------------------------------------------- 编码

def read_text(path):
    raw = open(path, "rb").read()
    for enc in ("utf-8-sig", "utf-8", "cp1252", "latin-1"):
        try:
            return raw.decode(enc), enc
        except UnicodeDecodeError:
            continue
    return raw.decode("latin-1", "replace"), "latin-1"


# ---------------------------------------------------------------- 掩码
# 把注释 / 字符串 / 预处理行替换成空格，保持长度与换行不变，
# 这样后续所有基于位置/正则的扫描都不会被干扰，且行号绝对准确。

def mask(text):
    """返回与 text 等长的掩码串：代码=原字符，注释/字符串/宏=空格(换行保留)。"""
    n = len(text)
    out = list(text)
    i = 0
    in_block = False
    at_line_start = True   # 用于识别预处理指令

    while i < n:
        c = text[i]

        if c == "\n":
            at_line_start = True
            i += 1
            continue
        if c in " \t\r\f\v":
            i += 1
            continue

        # ---- 预处理指令整行掩码 ----
        if at_line_start and c == "#":
            j = i
            # 吃掉整行（含续行）
            while j < n:
                if text[j] == "\\" and j + 1 < n and text[j + 1] == "\n":
                    j += 2
                    continue
                if text[j] == "\n":
                    break
                j += 1
            for k in range(i, j):
                if out[k] != "\n":
                    out[k] = " "
            i = j
            continue

        at_line_start = False

        # ---- 块注释 ----
        if in_block:
            if c == "*" and i + 1 < n and text[i + 1] == "/":
                out[i] = out[i + 1] = " "
                i += 2
                in_block = False
                continue
            if c != "\n":
                out[i] = " "
            i += 1
            continue

        if c == "/" and i + 1 < n:
            if text[i + 1] == "/":
                j = text.find("\n", i)
                if j == -1:
                    j = n
                for k in range(i, j):
                    out[k] = " "
                i = j
                continue
            if text[i + 1] == "*":
                out[i] = out[i + 1] = " "
                i += 2
                in_block = True
                continue

        # ---- 字符串 / 字符字面量 ----
        if c == '"' or c == "'":
            quote = c
            out[i] = " "
            i += 1
            while i < n:
                if text[i] == "\\":
                    if i + 1 < n:
                        out[i] = " "
                        if text[i + 1] != "\n":
                            out[i + 1] = " "
                        i += 2
                        continue
                    i += 1
                    continue
                if text[i] == quote:
                    out[i] = " "
                    i += 1
                    break
                if text[i] == "\n":          # 未闭合，保守退出
                    i += 1
                    break
                out[i] = " "
                i += 1
            continue

        i += 1

    return "".join(out)


# ---------------------------------------------------------------- 行号

def line_starts(text):
    idx = [0]
    for i, ch in enumerate(text):
        if ch == "\n":
            idx.append(i + 1)
    return idx


def line_of(starts, pos):
    lo, hi = 0, len(starts) - 1
    while lo < hi:
        mid = (lo + hi + 1) // 2
        if starts[mid] <= pos:
            lo = mid
        else:
            hi = mid - 1
    return lo + 1


# ---------------------------------------------------------------- 词法

RE_CLASSDEF = re.compile(r"\b(class|struct|union|namespace)\s+([A-Za-z_]\w*)")
RE_ACCESS = re.compile(r"\b(public|private|protected)\s*:")
RE_TAILWORD = re.compile(r"[A-Za-z_]\w*")
RE_SPECIAL = re.compile(r"(?:\b(?:static|inline|virtual|extern|friend|CALLBACK|WINAPI|APIENTRY|EXPORT)\b|__declspec\([^)]*\))")
IDENT = re.compile(r"[A-Za-z_~][A-Za-z0-9_]*")
KEYWORDS_NOT_FN = {
    "if", "for", "while", "switch", "catch", "return", "sizeof", "defined",
    "throw", "new", "delete", "case", "do", "else", "goto", "static_cast",
    "dynamic_cast", "reinterpret_cast", "const_cast", "decltype", "noexcept",
    "and", "or", "not", "typeid", "asm", "__asm", "alignof",
}
TYPE_TAIL_WORDS = {"const", "volatile", "override", "final", "noexcept"}

# 源码里大量使用「字段声明宏」，它们展开后虽生成 getter/setter，但源码行本身不是函数；
# 若按函数行列出来会得到上千条同名 DECLARE_ENUM(...) 噪声，故整体排除。
MACRO_NOT_FN = {
    "DECLARE", "DECLARE_ENUM", "DECLARE_BOOL", "DECLARE_FLAG", "DECLARE_FLOAT",
    "DECLARE_PROPERTY", "DECLARE_PROPERTY_STRING", "DECLARE_PROPERTY_PTR",
    "DECLARE_PROPERTY_ARRAY", "DECLARE_PROPERTY_ARRAY_PTR", "DECLARE_PROPERTY_ARRAY_ENUM",
    "DECLARE_STRUCT", "DECLARE_STRUCT_PTR", "DECLARE_PTR",
    "DECLARE_STRING_FIXED", "DECLARE_RANGE",
    "DECLARE_ARRAY_STRUCT", "DECLARE_ARRAY_STRUCT_SAFE", "DECLARE_ARRAY_STRUCT_PTR",
    "DECLARE_ARRAY_PTR", "DECLARE_ARRAY_ENUM", "DECLARE_ARRAY_BOOL",
    "INDEX_DATA", "CREATE_STATE", "CREATE_STATE_VIRTUAL", "ATTR_PRINTF",
    "SingletonInstance", "non_copyable", "EventCastTo", "ObjectCastTo",
    "WPAssert", "SafeRAssert", "MoveItem", "MoveItemSuccess",
}


def match_paren(masked, open_pos):
    """返回与 masked[open_pos]=='(' 匹配的 ')' 位置；-1 表示未匹配。"""
    depth = 0
    n = len(masked)
    i = open_pos
    while i < n:
        c = masked[i]
        if c == "(":
            depth += 1
        elif c == ")":
            depth -= 1
            if depth == 0:
                return i
        elif c == "{":
            return -1          # 参数未闭合就遇到 { → 误判
        i += 1
    return -1


def match_brace(masked, open_pos):
    depth = 0
    n = len(masked)
    i = open_pos
    while i < n:
        c = masked[i]
        if c == "{":
            depth += 1
        elif c == "}":
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return -1


def split_params(param_str):
    """按顶层逗号切分参数列表（忽略括号 / 尖括号 / 方括号内的逗号）。"""
    params, buf, depth_a, depth_p, depth_s = [], [], 0, 0, 0
    for ch in param_str:
        if ch == "<":
            depth_a += 1
        elif ch == ">":
            depth_a = max(0, depth_a - 1)
        elif ch == "(":
            depth_p += 1
        elif ch == ")":
            depth_p = max(0, depth_p - 1)
        elif ch == "[":
            depth_s += 1
        elif ch == "]":
            depth_s = max(0, depth_s - 1)
        if ch == "," and depth_a == 0 and depth_p == 0 and depth_s == 0:
            params.append("".join(buf).strip())
            buf = []
        else:
            buf.append(ch)
    tail = "".join(buf).strip()
    if tail:
        params.append(tail)
    return [p for p in params if p]


def clean_decl(text):
    return re.sub(r"\s+", " ", text).strip()


def parse_file(abs_path, rel_path, server):
    text, enc = read_text(abs_path)
    masked = mask(text)
    starts = line_starts(text)
    n = len(masked)

    raw_lines = text.split("\n")

    functions = []
    types = []          # 记录 class/struct 名，便于标注嵌套归属

    # 当前作用域上下文
    cls_stack = []        # [[class_name, open_brace_depth], ...]
    pending_class = None  # 刚读到 class X，等待它的 {
    access = "public"
    pending_access = None
    depth_stack = []      # 花括号深度栈

    brace_depth = 0
    i = 0
    last_i = -1
    guard = 0

    while i < n:
        # 防死循环兜底：保证每轮 i 严格前进
        if i <= last_i:
            i = last_i + 1
        last_i = i
        guard += 1
        if guard > 8 * n + 1000:      # 理论上界，正常文件远达不到
            print("!! guard tripped in %s at %d" % (rel_path, i), file=sys.stderr)
            break

        c = masked[i]

        if c == "{":
            brace_depth += 1
            depth_stack.append("brace")
            if pending_class is not None:
                cls_stack.append([pending_class, brace_depth])
                pending_class = None
                access = "public"          # 进入新类，访问修饰符复位
            i += 1
            continue
        if c == "}":
            brace_depth -= 1
            if depth_stack and depth_stack[-1] == "brace":
                depth_stack.pop()
            while cls_stack and cls_stack[-1][1] > brace_depth:
                cls_stack.pop()
                access = "public"
            i += 1
            continue

        # ---- 前置声明里的分号：丢弃尚未开体的 class/struct ----
        if c == ";" and pending_class is not None:
            pending_class = None
            i += 1
            continue

        # ---- class / struct / namespace 声明 ----
        m = RE_CLASSDEF.match(masked, i)
        if m and (i == 0 or not (masked[i - 1].isalnum() or masked[i - 1] == "_")):
            types.append({"kind": m.group(1), "name": m.group(2),
                          "line": line_of(starts, i)})
            pending_class = m.group(2)
            i = m.end()
            continue

        # ---- 访问修饰符 ----
        m = RE_ACCESS.match(masked, i)
        if m and (i == 0 or not (masked[i - 1].isalnum() or masked[i - 1] == "_")):
            pending_access = access = m.group(1)
            i = m.end()
            continue

        # ---- 检测函数：标识符 + ( ----
        # 注意：必须允许前面是 "::"（限定成员函数 CIOCP::Foo），
        #       否则真正的成员函数会被跳过，反而把函数体内的调用误判成声明。
        if (c.isalpha() or c == "_" or c == "~") and (i == 0 or not (masked[i - 1].isalnum() or masked[i - 1] == "_")):
            m = IDENT.match(masked, i)
            if not m:
                i += 1
                continue
            name = m.group(0)
            j = m.end()

            # 跳过可能的模板实参后缀：  Name<T>::Foo  / operator<
            # 直接跳过空白看下一个非空字符
            k = j
            while k < n and masked[k] in " \t\r\n":
                k += 1
            if k >= n or masked[k] != "(":
                # 可能前面是 ::/->/ 修饰
                i = j
                continue
            if name in KEYWORDS_NOT_FN or name in MACRO_NOT_FN:
                i = j
                continue

            close = match_paren(masked, k)
            if close == -1:
                i = j
                continue

            # 参数表之后：跳过 const/noexcept/override 等，再看 { ; : =
            p = close + 1
            tail_flags = []
            while True:
                while p < n and masked[p] in " \t\r\n":
                    p += 1
                mt = RE_TAILWORD.match(masked, p)
                if mt and mt.group(0) in TYPE_TAIL_WORDS:
                    tail_flags.append(mt.group(0))
                    p = mt.end()
                    # 允许 noexcept(...)
                    while p < n and masked[p] in " \t\r\n":
                        p += 1
                    if p < n and masked[p] == "(":
                        c2 = match_paren(masked, p)
                        if c2 == -1:
                            break
                        p = c2 + 1
                    continue
                if p < n and masked[p] == "&" or (p < n and masked[p] == "&&"):
                    p += 1
                    while p < n and masked[p] in " \t\r\n":
                        p += 1
                    continue
                break

            if p >= n:
                break
            nxt = masked[p]

            kind = None
            body_open = -1
            if nxt == "{":
                kind = "def"
                body_open = p
            elif nxt == ":":
                # 构造函数初始化列表 → 找后续的 {
                q = p
                while q < n and masked[q] != "{" and masked[q] != ";" and masked[q] != "}":
                    q += 1
                if q < n and masked[q] == "{":
                    kind = "def"
                    body_open = q
            elif nxt == ";":
                kind = "decl"
            elif nxt == ",":
                i = close + 1
                continue

            if kind is None:
                i = j
                continue

            # ---- 回溯取完整限定名 Class::method ----
            # 从 name 往前找 "A::B::" 链
            left = i
            qual = ""
            while True:
                p2 = left - 1
                while p2 >= 0 and masked[p2] in " \t\r\n":
                    p2 -= 1
                if p2 >= 1 and masked[p2] == ":" and masked[p2 - 1] == ":":
                    p3 = p2 - 2
                    while p3 >= 0 and masked[p3] in " \t\r\n":
                        p3 -= 1
                    end = p3 + 1
                    while p3 >= 0 and (masked[p3].isalnum() or masked[p3] == "_"):
                        p3 -= 1
                    seg = masked[p3 + 1:end]
                    if not seg:
                        break
                    qual = seg + "::" + qual
                    left = p3 + 1
                    continue
                break

            owner = qual[:-2] if qual.endswith("::") else qual
            # 类体内的声明（头文件里的 inline 成员）没有 "::"，
            # 用作用域栈补出所属类
            if not owner:
                if cls_stack:
                    owner = cls_stack[-1][0]
                elif pending_class:
                    owner = pending_class

            # ---- 返回类型：从声明行起点取到函数名之前 ----
            decl_start = left
            ls = masked.rfind("\n", 0, decl_start)
            seg_start = ls + 1
            prefix = masked[seg_start:decl_start]
            # prefix 可能包含上一条语句残留的 ; { } 等
            cut = max(prefix.rfind(";"), prefix.rfind("{"), prefix.rfind("}"))
            if cut != -1:
                seg_start += cut + 1
            # 同一行可能有多条语句
            # 向前再找一个未被括号包裹的分隔符
            depth_p = 0
            depth_a = 0
            s2 = seg_start
            while s2 < decl_start:
                ch = masked[s2]
                if ch == "(":
                    depth_p += 1
                elif ch == ")":
                    depth_p -= 1
                elif ch == "<":
                    depth_a += 1
                elif ch == ">":
                    depth_a = max(0, depth_a - 1)
                elif depth_p == 0 and ch == "," and depth_a == 0:
                    seg_start = s2 + 1
                s2 += 1
            ret_txt = masked[seg_start:left]
            ret_txt = ret_txt.strip()

            # ---- false-positive filter: variable init / call expr / ctor init list ----
            if "=" in ret_txt or "return" in ret_txt:
                i = j
                continue
            pv = left - 1
            while pv >= 0 and masked[pv].isspace():
                pv -= 1
            if pv >= 0 and masked[pv] in ":,":
                i = j
                continue

            static_flag = bool(re.search(r"\bstatic\b", ret_txt))
            inline_flag = bool(re.search(r"\binline\b", ret_txt))
            virt_flag = bool(re.search(r"\bvirtual\b", ret_txt))
            template_flag = bool(re.search(r"\btemplate\b", masked[max(0, ls):ls + 200]))

            ret_type = ret_txt.replace("explicit", "")
            ret_type = RE_SPECIAL.sub("", ret_type)
            ret_type = re.sub(r"\s+", " ", ret_type).strip()

            # ============ 误报剔除 ============
            # 1) 成员访问调用  obj.Foo(  /  p->Foo(
            prev = decl_start - 1
            while prev >= 0 and masked[prev] in " \t\r\n":
                prev -= 1
            if prev >= 0 and masked[prev] == ".":
                i = j; continue
            if prev >= 1 and masked[prev] == ">" and masked[prev - 1] == "-":
                i = j; continue
            # 2) 赋值右端 / 实参位置的裸调用： 没有返回类型也没有所属类
            if not owner and not ret_type:
                i = j; continue
            # 3) 全局变量带初值构造： CQueue g_Queue(100);
            if (not owner and re.match(r"^[A-Z]\w*$", ret_type or "")
                    and re.match(r"^(g_|s_|m_|m_s|m_lp|gs_)", name)):
                i = j; continue
            # 4) 控制流关键字后面（理论上已被 KEYWORDS_NOT_FN 覆盖，这里兜底）

            params_raw = masked[k + 1:close]
            params = split_params(params_raw)

            line = line_of(starts, left)
            end_line = line
            body_lines = 0
            if kind == "def" and body_open != -1:
                body_close = match_brace(masked, body_open)
                if body_close != -1:
                    end_line = line_of(starts, body_close)
                    body_lines = end_line - line + 1

            is_ctor = False
            is_dtor = False
            is_op = name.startswith("operator")
            if owner:
                base = name
                if base == owner.split("::")[-1]:
                    is_ctor = True
                if base == "~" + owner.split("::")[-1]:
                    is_dtor = True
            else:
                if name == text[:0] or False:
                    pass
                # 无 owner 的构造/析构无法可靠判定，跳过

            sig = clean_decl(masked[seg_start:close + 1]) if body_open == -1 else clean_decl(masked[seg_start:close + 1])

            functions.append({
                "server": server,
                "path": rel_path.replace("\\", "/"),
                "file": os.path.basename(rel_path),
                "ext": os.path.splitext(rel_path)[1].lower(),
                "kind": kind,
                "owner": owner,
                "func": name,
                "return_type": ret_type,
                "params": params,
                "param_str": clean_decl(params_raw),
                "signature": sig,
                "line": line,
                "end_line": end_line,
                "body_lines": body_lines,
                "access": access if owner else "",
                "static": static_flag,
                "inline": inline_flag,
                "virtual": virt_flag,
                "template": template_flag,
                "is_ctor": is_ctor,
                "is_dtor": is_dtor,
                "is_operator": is_op,
                "const": "const" in tail_flags,
                "brace_depth": brace_depth,
                "enc": enc,
                "total_lines": len(raw_lines),
            })

            if kind == "def" and body_open != -1:
                # 跳过函数体（直接跳到匹配的 }）
                bc = match_brace(masked, body_open)
                if bc != -1:
                    i = bc + 1
                    brace_depth = max(0, brace_depth - 1)
                    if depth_stack and depth_stack[-1] == "brace":
                        depth_stack.pop()
                    continue

            i = close + 1
            continue

        i += 1

    return functions, types


# ---------------------------------------------------------------- 模块归类

SUBSYSTEM_RULES = [
    # (关键字正则, 分类中文名)
    (r"(?i)^(IOCP|MyWinsockBase|WzQueue|CQueue|TQueue|WSASocket|socket|net)", "网络与IOCP"),
    (r"(?i)(protocol|Protocol|Packet|packet|opcode|Opcode)", "网络协议与封包"),
    (r"(?i)(encrypt|decrypt|crypt|SimpleModulus|modulus|hash|md5|sha|crc|cipher)", "加解密与摘要"),
    (r"(?i)(log|TLog|Notice|Console)", "日志与控制台"),
    (r"(?i)(sql|database|db_|DB_|DataServer|Database|Cache|Mem)", "数据与缓存"),
    (r"(?i)(script|readscript|WZScript|MemScript|WzMemScript)", "脚本引擎"),
    (r"(?i)(item|Item|zzzitem|Inventory|warehouse|Warehouse|Vault)", "道具与仓库"),
    (r"(?i)(skill|Skill|ObjUseSkill|Magic|Buff|BuffManager)", "技能与状态"),
    (r"(?i)(attack|Attack|ObjAttack|Damage|ObjHit|Combat|Battle)", "战斗与攻击"),
    (r"(?i)(monster|Monster|AI|Boss|Agro|Automata)", "怪物与AI"),
    (r"(?i)(user|User|player|Player|character|Character|CharInfo)", "角色与玩家"),
    (r"(?i)(guild|Guild|clan|Clan|union|Union|Party|crew|Crew)", "公会与组队"),
    (r"(?i)(castle|Castle|siege|Siege|guildwar)", "城堡与攻城战"),
    (r"(?i)(event|Event|Eventos|BloodCastle|Invasion|AttackEvent|Christmas|XMas|Arca|chaos|Chaos)", "活动副本"),
    (r"(?i)(map|Map|zone|Zone|world|World|move|Move|path|Path|gate|Gate)", "地图与传送"),
    (r"(?i)(quest|Quest|mission|Mission|denju)", "任务与脚本"),
    (r"(?i)(vip|VIP|rank|Rank|guild)", "VIP与排行"),
    (r"(?i)(cabal|coin|medal|Coin|Medal|event)", "货币与奖励"),
    (r"(?i)(obj|Obj|object|Object|Base|Common|Util|Util|Math|math|malloc|Heap|new)", "基础对象与工具"),
    (r"(?i)(crash|dump|Dump|exception|MiniDump|WinConsole|winutil)", "崩溃与系统工具"),
    (r"(?i)(udp|Udp|UDP|wsJoinServerCli|JoinServerCli|tss)", "服务器间通信"),
    (r"(?i)(Mail|mail|Notice|notice|Whisper|Chat|chat)", "邮件与聊天"),
]

DIR_RULES = [
    (r"(?i)^Eventos[\\/]", "活动副本"),
    (r"(?i)^Custom", "自定义系统"),
]


def classify_module(rel_path):
    rel = rel_path.replace("\\", "/")
    name = os.path.basename(rel_path)
    for pat, label in DIR_RULES:
        if re.search(pat, rel):
            return label
    base = os.path.splitext(name)[0]
    for pat, label in SUBSYSTEM_RULES:
        if re.search(pat, base):
            return label
    return "未分类"


# ---------------------------------------------------------------- main

def main():
    rows = []
    type_rows = []
    per_server = defaultdict(int)

    for server in COMPONENTS:
        sroot = os.path.join(ROOT, server)
        if not os.path.isdir(sroot):
            continue
        for dp, dn, fn in os.walk(sroot):
            dn[:] = [d for d in dn if d not in (".git", ".vs", "ipch", "Debug", "Release", "x64", "Win32", "Libraries", "Dependencies")]
            for f in fn:
                if not f.lower().endswith(SRC_EXT):
                    continue
                if f.lower() in ("dbghelp.h", "freeimage.h"):
                    continue
                ap = os.path.join(dp, f)
                rel = os.path.relpath(ap, ROOT)
                try:
                    funcs, types = parse_file(ap, rel, server)
                except Exception as e:
                    print("!! FAIL", rel, e, file=sys.stderr)
                    continue
                for t in types:
                    t["server"] = server
                    t["path"] = rel.replace("\\", "/")
                    t["module"] = classify_module(rel)
                    type_rows.append(t)
                rows.extend(funcs)
                per_server[server] += len(funcs)

    # 去重（同一 行号+函数名 视为同一条）
    seen = set()
    dedup = []
    for r in rows:
        key = (r["path"], r["line"], r["func"], r["kind"])
        if key in seen:
            continue
        seen.add(key)
        r["module"] = classify_module(r["path"])
        dedup.append(r)

    for r in dedup:
        per_server[r["server"]] = 0  # ensure key
    per_server = defaultdict(int)
    for r in dedup:
        per_server[r["server"]] += 1

    os.makedirs(os.path.dirname(OUT_JSON), exist_ok=True)
    with open(OUT_JSON, "w", encoding="utf-8") as fh:
        json.dump({"root": ROOT, "functions": dedup, "types": type_rows},
                  fh, ensure_ascii=False, indent=1)

    print("functions: %d" % len(dedup))
    print("types:     %d" % len(type_rows))
    for k, v in sorted(per_server.items()):
        print("  %-14s %d" % (k, v))

    mod = defaultdict(int)
    for r in dedup:
        mod[r["module"]] += 1
    print("\nmodules:")
    for k, v in sorted(mod.items(), key=lambda x: -x[1]):
        print("  %-18s %d" % (k, v))


if __name__ == "__main__":
    main()
