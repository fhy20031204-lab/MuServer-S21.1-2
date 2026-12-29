#!/usr/bin/env python3
"""仓库根 README 的「全仓 `.cs` 数」承载行门 —— 校**它自己声明的成员级闭合**。

为什么有这个工具（2026-09-22 梳理轮，GS 代码地图 §十 本轮新开账之一）：

  根 `README.md`「核心成果」那一行是全仓 `.cs` 文件数的**自订唯一承载点**（它 `:252` 自己写的：
  「全仓文件数只在「核心成果」节承载一次」）。而它**已连坏三次**：自称值链
  `298 → 304 → 316`，每一档在当时都精确、隔一到七轮必漂（`README.md:31-38` 那段诊断原文）。
  本轮梳理实测到更糟的不止是**数**漂，是**那句闭合断言本身**塌了：

    · 「S21 六服 + `Common/Protocol` = 238、S20 六服 = 66，相加 = 304 **无残差**」
      ⇒ 实测残差 **4**（根 `Program.cs` 1 + `.ida-mcp/_*.cs` 3），四份都在 `444d55f` 入库；
    · 「根目录那份**未跟踪**的 `Program.cs` … 故不计」
      ⇒ 该文件**已跟踪**，排除口径的前提直接不成立。

  ⇒ 所以本工具**不只校一个总数**，而是校那一行**自己承诺的成员级闭合**：
    四个分项各自 == git 直出，且**分项之和 == 总数**。
    「无残差」以前是一句人写的断言，现在是**算式**。

判据与口径（★ 与 `README.md:17` 那行的措辞逐字对齐，改格式必须同时改这里）：

  承载行 = 全文中第一条匹配 `^- ✅ **全仓 N 个 \`.cs\`` 的行；★ **读不到即判失败**，
           不走「跳过即通过」（沿 GS 代码地图 §九 对 G1 的同一规矩 —— 一扇门读不到依据
           却返回成功，等于没门）。
  分项   = 同一行内 `S21 六服 = A` · `Common/Protocol` = B` · `S20 六服 = C`
           · `D 份不属于任何服务的已跟踪件`。
  直出   = `git ls-files "*.cs"`（★ 只取**已跟踪** —— 与该行自称的口径一致；
           刻意**不并** `--others`，因为那一行的排除口径就是「已跟踪」；
           ⚠ 这与 `doc_index_diff.py` 的 md 口径**不同**，那边并了未跟踪，因为文档面要抓
           「刚写完还没 add 的新档」。两边口径不同是**有意的**，别互相"修正"。）
           的按路径前缀分桶：
             S21 六服          = 以 `S21-` 开头
             Common/Protocol   = 以 `Common/Protocol/` 开头
             S20 六服          = 以 `S20-` 开头
             服务外残差        = 其余（根 `Program.cs`、`.ida-mcp/_*.cs` …）

用法：
  python 文档/tools/carrier_sync.py
  python 文档/tools/carrier_sync.py --json out.json
退出码：0 = 承载行四个分项 + 总数 + 闭合等式**全部**与 git 直出相等，且两服规模承载行相等；
        1 = 任一不符，**或读不到承载行 / 读不到任一分项**。

★ 2026-10-17 第二段（UDP 心跳刀）：README 的 ConnectServer / EXDataServer 两行自称
  「**无总账** ⇒ 源码规模以本行承载」，却**没有任何门读它**（G1 只管 GS、本门原本只管 .cs 计数）
  ⇒ 实测 1,471 vs 1,758、1,704 vs 1,802，两处都烂了。现并入本门：凡「源码规模以本行承载」
  的行都按 `SERVICE_ROW_RE` 抓到，件数与行数逐位对 `git ls-files <dir>/src/*.cs` 直出。
"""
import json
import os
import re
import subprocess
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
README_REL = "README.md"

# 承载行本身（第一条命中即为承载点；该行是 bullet，物理上是一整行）。
CARRIER_RE = re.compile(r"^- ✅ \*\*全仓 (\d+) 个 `\.cs`")

# 同一行内的四个分项 —— 措辞与 README 那行逐字对齐。
PART_RE = {
    "S21 六服": re.compile(r"S21 六服 = \*{0,2}(\d+)"),
    "Common/Protocol": re.compile(r"`Common/Protocol` = \*{0,2}(\d+)"),
    "S20 六服": re.compile(r"S20 六服 = \*{0,2}(\d+)"),
    "服务外残差": re.compile(r"\*\*(\d+) 份不属于任何服务的已跟踪件"),
}

PREFIX = {
    "S21 六服": ("S21-",),
    "Common/Protocol": ("Common/Protocol/",),
    "S20 六服": ("S20-",),
}

# ★ 2026-10-17（UDP 心跳刀）：第二段判据 —— **两服源码规模的承载行**。
#
# 为什么加这段：README 自己在那两行里写着「**无总账** ⇒ 源码规模以本行承载」——
# 即它**自称是唯一承载点**，而当时**没有任何门读它**（G1 只管 GS、G6 只管 .cs 计数）。
# 实测：ConnectServer 写 1,471 / 实 1,758（差 287），EXDataServer 写 1,704 / 实 1,802（差 98）。
# ⇒ 「自称唯一承载」却不被任何门读 = 必然腐烂，与 §八-22「承载点自己漂」同一病。
SERVICE_ROW_RE = re.compile(
    r"\[(?P<name>[A-Za-z]+)\]\((?P<dir>S21-[A-Za-z]+)/\).*?"
    r"源码规模以本行承载：\*\*(?P<files>\d+) 个 \.cs / (?P<lines>[\d,]+) 行\*\*"
)


def service_size(rel_dir):
    """该服务 src/ 下已跟踪 .cs 的（件数, 行数）。

    ★ 行数口径 = **总行数**（含空行与注释，逐文件 `sum(1 for _ in fh)`，末行无换行也算一行）。
      ⚠ 本仓同一批文件另有一个「非空行」口径（CS 1,548 / EXDS 1,583），两个数都对、
      **引时必须带口径** —— 2026-10-17 就是因为「1,471 / 1,548 / 1,758」三个数并存才查了半天。
    """
    out = subprocess.run(["git", "ls-files", "%s/src/*.cs" % rel_dir], cwd=ROOT,
                         capture_output=True, text=True, encoding="utf-8", errors="replace")
    files = [p.strip() for p in out.stdout.splitlines() if p.strip()]
    lines = 0
    for rel in files:
        try:
            with open(os.path.join(ROOT, rel.replace("/", os.sep)), encoding="utf-8", errors="replace") as fh:
                lines += sum(1 for _ in fh)
        except OSError:
            return len(files), -1
    return len(files), lines


def tracked_cs():
    out = subprocess.run(["git", "ls-files", "*.cs"], cwd=ROOT,
                         capture_output=True, text=True, encoding="utf-8", errors="replace")
    return [p.replace("\\", "/") for p in out.stdout.split("\n") if p.strip()]


def bucket(paths):
    truth = {k: 0 for k in PART_RE}
    for p in paths:
        for name, prefixes in PREFIX.items():
            if p.startswith(prefixes):
                truth[name] += 1
                break
        else:
            truth["服务外残差"] += 1
    return truth


def main():
    paths = tracked_cs()
    total = len(paths)
    truth = bucket(paths)
    stray_list = sorted(p for p in paths
                        if not any(p.startswith(px) for px in PREFIX.values()))

    readme = os.path.join(ROOT, README_REL)
    print("仓库根 README「全仓 .cs」承载行门（判据 = 它自己承诺的**成员级闭合**）")
    print()
    print("  git 直出：全仓 %d = S21 六服 %d + Common/Protocol %d + S20 六服 %d + 服务外 %d"
          % (total, truth["S21 六服"], truth["Common/Protocol"],
             truth["S20 六服"], truth["服务外残差"]))
    if truth["服务外残差"]:
        print("      服务外那几份逐名：")
        for p in stray_list:
            print("        %s" % p)

    if not os.path.exists(readme):
        print("\n  ⛔ 找不到 %s ⇒ **判失败，不跳过**" % README_REL)
        return 1
    body = open(readme, encoding="utf-8", errors="replace").read().splitlines()

    hit = next(((i + 1, CARRIER_RE.match(l)) for i, l in enumerate(body)
                if CARRIER_RE.match(l)), (None, None))
    if hit[1] is None:
        print("\n  ⛔ 读不到承载行（应形如 `- ✅ **全仓 N 个 \`.cs\`**`）⇒ **判失败，不走「跳过即通过」**")
        print("     ⇒ 承载行被改格式 = 本门失明，必须显式失败，不能静默放过。")
        return 1

    ln, m = hit
    doc_total = int(m.group(1))
    print("\n★ 承载行 %s:%d" % (README_REL, ln))
    ok = True

    parts = {}
    for name, rx in PART_RE.items():
        pm = rx.search(body[ln - 1])
        if pm is None:
            ok = False
            print("    ⛔ 分项「%s」：读不到（格式被改？）⇒ 判失败，不猜" % name)
            continue
        parts[name] = int(pm.group(1))
        flag = "✅" if parts[name] == truth[name] else "⛔"
        if parts[name] != truth[name]:
            ok = False
        print("    %s %-16s 文中 %-4d  直出 %-4d  差 %+d"
              % (flag, name, parts[name], truth[name], truth[name] - parts[name]))

    if len(parts) == len(PART_RE):
        s = sum(parts.values())
        flag = "✅" if s == doc_total == total else "⛔"
        if not (s == doc_total == total):
            ok = False
        print("    %s 闭合等式        分项之和 %d  ·  文中总数 %d  ·  git 直出 %d"
              % (flag, s, doc_total, total))
        if s != doc_total:
            print("      ⇒ **它自己写的「成员级闭合」不成立**（分项加起来 ≠ 总数）—— "
                  "这正是旧版那句「相加 = 304 无残差」的失败模式。")
    else:
        print("    ⛔ 闭合等式：分项读不全，无法校（上面已判失败）")

    # ── 第二段：两服源码规模承载行（README 自称「无总账 ⇒ 以本行承载」）──────────────
    print("\n★ 服务规模承载行（README 自认的唯一承载点）")
    size_rows = []
    for idx, line in enumerate(body, start=1):
        m2 = SERVICE_ROW_RE.search(line)
        if m2:
            size_rows.append((idx, m2))
    if not size_rows:
        ok = False
        print("    ⛔ 读不到任何「源码规模以本行承载」行（格式被改？）⇒ 判失败，不猜")
    for idx, m2 in size_rows:
        name = m2.group("name")
        rel_dir = m2.group("dir")
        doc_files = int(m2.group("files"))
        doc_lines = int(m2.group("lines").replace(",", ""))
        real_files, real_lines = service_size(rel_dir)
        flag = "✅" if (doc_files, doc_lines) == (real_files, real_lines) else "⛔"
        if flag == "⛔":
            ok = False
        print("    %s %-15s 文中 %d / %s   直出 %d / %d  (%s:%d)"
              % (flag, name, doc_files, format(doc_lines, ","), real_files, real_lines,
                 README_REL, idx))

    print("\nDOC-CARRIER-SYNC %s" % ("OK —— 四个分项 + 总数 + 闭合等式 + 两服规模逐位相等"
                                     if ok else
                                     "FAILED —— 承载行陈旧，改 README（判据本身不要改）"))
    if "--json" in sys.argv:
        out = sys.argv[sys.argv.index("--json") + 1]
        with open(out, "w", encoding="utf-8") as fh:
            json.dump({"total": total, "truth": truth, "doc_total": doc_total,
                       "doc_parts": parts, "carrier_line": ln, "ok": ok},
                      fh, ensure_ascii=False, indent=2)
        print("  JSON 已写 %s" % out)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
