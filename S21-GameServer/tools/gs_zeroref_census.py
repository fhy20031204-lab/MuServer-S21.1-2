#!/usr/bin/env python3
"""GameServer 零引用成员账 —— 把「代码地图 §六」那笔**不可复算**的账变成机器账。

为什么有这个工具（代码地图 §十 的挂账）：

  §六 标题自称「**114 项**（实测）」，但**没有任何在册工具能重生成它** ——
  口径只写在标题行的一句话里（「`-w` 全 src 匹配，每名字须恰好出现 1 次」），从未落成脚本。
  于是同一节里三个数并存且**互不相符**：

    标题 114  ·  明细逐项求和 126  ·  第廿五轮按该句自实现复算落在 59 ~ 65

  而且两次自实现的结果相差 6 项 ⇒ **口径本身没定死**（「哪些声明形态算成员」没写明）。
  第廿五轮的处置是「不回填任何新值，只改判为不可复算并挂账要工具」——
  本脚本就是那笔账的机器门：**口径从此写在这里，不写在文档里**。

口径（本脚本即定义，逐条可审）：

  扫描范围 = `git ls-files 'S21-GameServer/src/*.cs'`
             ∪ `git ls-files --others --exclude-standard 'S21-GameServer/src/*.cs'`
             （已跟踪 + 未跟踪未忽略；第三十五轮补盲区，不含 bin/obj）。
  预处理   = 先**剥离注释与字符串字面量**（本仓铁律：注释剥离时不能把字符串当注释、
             也不能把注释里的名字当成引用）。插值串 `$"{X}"` 的花括号内容**保留**为代码。
  成员声明 = 行首经属性标注后，出现 **≥1 个修饰符**（public/private/.../static/const/readonly…）
             的那一行；取该行**第一个**后接声明符（`(` `{` `=` `;` `=>` `[`）的标识符为成员名。
             ⇒ 要求「有显式修饰符」是为了排除局部变量（局部变量没有修饰符）。
             ★ **首个修饰符不得为 `new`**（2026-09-23 第七十三轮修正）：`new` 是合法修饰符
               （`public new void Foo()`），但**构造表达式** `new X(` 会被整段误抓成成员声明 ——
               实测本仓 **32 处**（`new byte[` / `new ServerLog(` / `new Random(` …），
               其中 `ServerLog.cs` 的 `new UTF8Encoding(` 恰好整词唯一 ⇒ 显形为零引用**假项**
               （旧值 133 含 1 假，真值 **132**）。修正见 `MOD_HEAD` / `MOD_REST` 处注文。
  零引用   = 该标识符在**全部 src 源码（已剥离后）里整词出现恰好 1 次**（= 只有声明处）。

  ⚠ 已知边界（诚实地写在代码里，不假装完美）：
    · 多声明符一行（`int A, B;`）只取到末一个；本例在本仓极少。
    · 不统计嵌套类型名、枚举成员（`enum { A, B }` 的成员无修饰符）。
    · 名字若只在**另一处的字符串/注释**里出现，按本口径**不算引用** —— 这是刻意的，
      与「注释与实现相反」那类缺陷的判据一致。

用法：
  python S21-GameServer/tools/gs_zeroref_census.py             # 汇总 + 逐项清单
  python S21-GameServer/tools/gs_zeroref_census.py --by-file   # 另附按文件小计
  python S21-GameServer/tools/gs_zeroref_census.py --json out.json
退出码：~~恒为 0~~ ⇒ **2026-09-22 梳理轮起分两半**：
  ① 「**有多少项**」仍是**面**，不是门 —— 零引用项数没有可辩护的阈值（第三十一轮原文：
     「无可辩护阈值 ⇒ 不硬编」），本工具**绝不因数值大小判失败**，是否合格由人判；
  ② 「**代码地图 §六 写的数 == 本工具直出**」是**门** ⇒ 承载行陈旧（或有承载行读不到）即 `exit=1`。
  ★ 这条界线是精确的：**没有阈值的量不能当门，但「文档 == 工具」永远有阈值（相等 or 不等）**。
     同治法见 `doc_index_diff.py` 第二条判据 与 `gs_size_census.py` 的 §二 标题/小计比对。
"""
import json
import os
import re
import subprocess
import sys
from collections import Counter, defaultdict

# ── 输出编码兜底（沿用 gs_gap_reconcile.py 第十五轮先例）──────────────────────
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SRC_REL = "S21-GameServer/src"

MODIFIERS = (
    "public", "private", "protected", "internal", "static", "readonly", "const",
    "sealed", "override", "virtual", "abstract", "async", "partial", "unsafe",
    "extern", "new", "volatile", "event", "required",
)

# 不是成员名的词（关键字 + 内建类型 + 常见泛型形参）
NOT_NAMES = set(MODIFIERS) | {
    "void", "string", "int", "bool", "byte", "short", "long", "float", "double",
    "char", "object", "decimal", "uint", "ulong", "ushort", "sbyte", "nint",
    "nuint", "dynamic", "var", "this", "base", "class", "struct", "interface",
    "enum", "record", "namespace", "using", "if", "for", "foreach", "while",
    "switch", "case", "default", "break", "continue", "else", "try", "catch",
    "finally", "throw", "return", "in", "out", "ref", "params", "null", "true",
    "false", "is", "as", "not", "and", "or", "when", "where", "yield", "await",
    "delegate", "operator", "implicit", "explicit", "get", "set", "init",
    "value", "T", "TKey", "TValue", "TResult",
}

DECL_TAIL = r"(?:\(|\{|\s*=>|\s*=|;|\[)"

# ★ 2026-09-23 第七十三轮修正：`new` **不得作为第一个修饰符**。
#   起因：`new` 是合法修饰符（`public new void Foo()`），但它也在**构造表达式**里出现 ——
#   行首的 `new X(` 会被「修饰符 new + 成员名 X + 声明符 (」整段匹配 ⇒ **误抓为成员声明**。
#   实测本仓 **32 处** `new X(` 被误抓（`new byte[` · `new ServerLog(` · `new Random(` …），
#   其中 `ServerLog.cs` 的 `new UTF8Encoding(` 恰好**整词唯一** ⇒ 显形为零引用**假项**
#   （旧值 133 里含 1 个假项，真值 132）。其余 31 处因名字在别处也出现，被「整词计数 ≥2」掩盖。
#   ⇒ 修正：首个修饰符取**非 new** 的那批，其余修饰符仍可含 `new`（保住 `public new` 写法）。
#   ★ 本仓 `grep -rnE "\b(public|private|internal|static|override|virtual)\s+new\s+"` = **0 命中**
#   ⇒ 本修正对现值**零影响**（只把假项摘掉）。
MOD_HEAD = r"(?:%s)\s+" % "|".join(m for m in MODIFIERS if m != "new")
MOD_REST = r"(?:(?:%s)\s+)*" % "|".join(MODIFIERS)

DECL_RE = re.compile(
    r"(?m)^[ \t]*"
    r"(?:\[[^\]\n]*\][ \t]*)*"          # 属性标注（可多个）
    + MOD_HEAD +                         # ← 首个修饰符（**不得为 new**，见上方修正说明）
    MOD_REST +                           # 其余修饰符（可含 new）
    r"[^;=\n{]*?"                        # 类型段（惰性）
    r"([A-Za-z_]\w*)[ \t]*"              # ← 成员名
    + DECL_TAIL,
)


def strip_noncode(src: str) -> str:
    """剥离注释与字符串字面量；保留换行以维持行结构；插值串的 {...} 保留为代码。"""
    out = []
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        nxt = src[i + 1] if i + 1 < n else ""

        if c == "/" and nxt == "/":
            j = src.find("\n", i)
            j = n if j == -1 else j
            out.append(" " * (j - i))
            i = j

        elif c == "/" and nxt == "*":
            j = src.find("*/", i + 2)
            j = n if j == -1 else j + 2
            out.append("".join("\n" if ch == "\n" else " " for ch in src[i:j]))
            i = j

        elif c == "@" and nxt == '"':
            j = i + 2
            while j < n:
                if src[j] == '"':
                    if j + 1 < n and src[j + 1] == '"':
                        j += 2
                        continue
                    j += 1
                    break
                j += 1
            out.append("".join("\n" if ch == "\n" else " " for ch in src[i:j]))
            i = j

        elif c == "$" and nxt in ('"', "@") and (nxt == '"' or (i + 2 < n and src[i + 2] == '"')):
            # 插值串：逐段走，{...} 保留
            j = i + (2 if nxt == '"' else 3)
            depth = 0
            seg = []
            while j < n:
                ch = src[j]
                if ch == "\\" and nxt == '"':
                    seg.append("  ")
                    j += 2
                    continue
                if ch == '"' and depth == 0:
                    j += 1
                    break
                if ch == "{":
                    depth += 1
                    seg.append(ch)
                    j += 1
                    continue
                if ch == "}":
                    depth -= 1
                    seg.append(ch)
                    j += 1
                    continue
                if depth > 0:
                    seg.append(ch)
                else:
                    seg.append("\n" if ch == "\n" else " ")
                j += 1
            out.append("".join(seg))
            i = j

        elif c in ('"', "'"):
            quote = c
            j = i + 1
            while j < n:
                if src[j] == "\\":
                    j += 2
                    continue
                if src[j] == quote:
                    j += 1
                    break
                if src[j] == "\n":
                    break
                j += 1
            out.append("".join("\n" if ch == "\n" else " " for ch in src[i:j]))
            i = j

        else:
            out.append(c)
            i += 1
    return "".join(out)


def tracked_files():
    try:
        tracked = subprocess.run(
            ["git", "ls-files", f"{SRC_REL}/*.cs"],
            cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        untracked = subprocess.run(
            ["git", "ls-files", "--others", "--exclude-standard", f"{SRC_REL}/*.cs"],
            cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        if tracked.returncode == 0 and untracked.returncode == 0:
            paths = tracked.stdout.split("\n") + untracked.stdout.split("\n")
            if any(p.strip() for p in paths):
                return sorted({os.path.basename(p) for p in paths if p.strip()})
    except Exception:
        pass
    d = os.path.join(ROOT, SRC_REL)
    return sorted(f for f in os.listdir(d) if f.endswith(".cs"))


def main():
    files = tracked_files()
    code = {}
    for name in files:
        path = os.path.join(ROOT, SRC_REL, name)
        with open(path, encoding="utf-8", errors="replace") as fh:
            code[name] = strip_noncode(fh.read())

    corpus = "\n".join(code.values())

    # 提取成员声明：name -> 首次出现的文件
    declared = {}
    for name in files:
        for m in DECL_RE.finditer(code[name]):
            ident = m.group(1)
            if ident in NOT_NAMES or len(ident) < 2:
                continue
            declared.setdefault(ident, name)

    # 整词计数
    # ⚠ 判据只能用 \b 式词边界：**不能**把 `.` 排除在引用之外 ——
    #   `session.SummonRefs.ClearReferenceForSlot(...)` 里的 `.` 后面**正是**一次真引用。
    #   （本工具第一版误加 `(?<![\w.])` 想"避免部分匹配"，结果把全部成员访问都判成零引用，
    #     实测虚高到 454 项。这类错误与 §八-23「口径写错就得到另一个错数」同族，留档防复发。）
    #
    # ★ 2026-09-21 第三十轮：**只改算法，不改判据**。
    #   原实现对**每个**成员各扫一遍整个语料（1,314 成员 × ~900 KB ≈ 1.2 GB 正则扫描）
    #   ⇒ 实测 **41.5 s**。挂进提交前门后没人会等它，等于把门废掉（本轮的立项理由正是
    #   「工具建了没人跑，等于没建」）⇒ 改为**一次分词 + Counter**。
    #   等价性：`(?<!\w)X(?!\w)` 就是「X 是一个完整 `\w` 词元」—— X 自身只含词字符，
    #   若前后还有词字符，X 必是更长词元的一部分而被排除。故
    #   `Counter(re.findall(r"\w+", corpus))[X]` 与原式**逐项等值**。
    #   改后复跑：总数仍 **122 项**、逐项清单逐行相同；耗时 41.5 s → **0.1 s 量级**。
    tokens = Counter(re.findall(r"\w+", corpus))

    zeroref = []
    for ident, home in declared.items():
        if tokens.get(ident, 0) == 1:
            zeroref.append((home, ident))

    zeroref.sort()
    by_file = defaultdict(list)
    for home, ident in zeroref:
        by_file[home].append(ident)

    print("GS 零引用成员账（口径见本脚本 docstring —— 口径在此，不在文档）")
    print("  扫描文件 %d 个 · 提取到具名成员 %d 个" % (len(files), len(declared)))
    print()
    print("  ★ 零引用（整词在全部 src 里恰好出现 1 次 = 只有声明处）：**%d 项**"
          % len(zeroref))
    print()
    print("  ⚠ 与代码地图 §六 的关系：该节标题 114 / 明细 126 / 第廿五轮自实现 59~65，")
    print("    三个数互不相符且都不可复算。本行是**该口径的第一份机器账**，")
    print("    与旧值不同属预期（旧口径未定义「哪些声明形态算成员」）。")
    print()
    print("  逐项清单（文件 → 成员）：")
    for name in sorted(by_file):
        print("    %s" % name)
        for ident in sorted(by_file[name]):
            print("        %s" % ident)

    if "--by-file" in sys.argv:
        print()
        print("  按文件小计（降序）：")
        for name, items in sorted(by_file.items(), key=lambda kv: -len(kv[1])):
            print("    %-32s %3d" % (name, len(items)))

    # ── ★ 2026-09-22 梳理轮：§六 承载行比对 ──────────────────────────────────────
    # 「面 vs 门」的界线在此被**精确化**：零引用有多少项**没有可辩护的阈值** ⇒ 那是面，本工具
    # 绝不因数值大小判失败；但「代码地图 §六 **写的数** 等不等于本工具直出」**有**可辩护判据 ⇒ 那是门。
    # ★ 两处承载（标题行 + 正文现值行）都要等 —— 本节实测出现过「标题写 122 / 正文写 129」两个
    #   自称"工具直出"的现值互差 7 项的形态 ⇒ 单点比对抓不到，必须两点都校。
    print()
    print("★ 代码地图 §六 承载行比对（2026-09-22 梳理轮新增；★ 计数是面、**账实相符是门**）")
    carrier_ok = True
    _mpath = os.path.join(ROOT, "S21-GameServer/docs/GameServer_代码地图_2026-09-20.md")
    _body = ([] if not os.path.exists(_mpath)
             else open(_mpath, encoding="utf-8", errors="replace").read().splitlines())
    for _label, _rx in (
        ("§六 标题行", re.compile(r"^## 六、零引用成员（.*?直出 = \*\*(\d+) 项\*\*")),
        ("§六 正文现值行", re.compile(r"复跑现值 = (\d+) 项")),
    ):
        _hit = (None, None)
        for _i, _l in enumerate(_body):
            _m = _rx.search(_l)
            if _m:
                _hit = (_i + 1, _m)
                break
        if _hit[1] is None:
            carrier_ok = False
            print("    ⛔ %s：读不到（格式被改？）⇒ **判失败，不走「跳过即通过」**" % _label)
        elif int(_hit[1].group(1)) != len(zeroref):
            carrier_ok = False
            print("    ⛔ %s :%d 写 %s 项，本工具直出 %d 项（差 %+d）"
                  % (_label, _hit[0], _hit[1].group(1), len(zeroref),
                     len(zeroref) - int(_hit[1].group(1))))
        else:
            print("    ✅ %s :%d = %d 项，与直出相等" % (_label, _hit[0], len(zeroref)))
    if not carrier_ok:
        print("    ⇒ **承载行陈旧** —— 该改文档，不是改本工具的判据。")

    if "--json" in sys.argv:
        out = sys.argv[sys.argv.index("--json") + 1]
        with open(out, "w", encoding="utf-8") as fh:
            json.dump(
                {
                    "scanned_files": len(files),
                    "declared_members": len(declared),
                    "zero_ref_count": len(zeroref),
                    "items": [{"file": f, "name": n} for f, n in zeroref],
                },
                fh, ensure_ascii=False, indent=2,
            )
        print("  JSON 已写 %s" % out)

    return 0 if carrier_ok else 1


if __name__ == "__main__":
    sys.exit(main())
