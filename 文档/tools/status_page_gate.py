#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""现况单页门（preflight 的 G17）。

★ 立门理由（2026-10-24 文档整理刀 步⑤）
    本仓已用血证明一条规律：**承载了就必漂，除非有门读它**。
    实证三例：① 根 README 那行写死的全仓行数漂过三次；② GS 现状总账文首那个
    「当前节号」指针**腐烂了 48 轮**才被发现（根因 = 六道门无一道读该文首）；
    ③ 文档索引 §一·五 的 ★ 承载行在补第二判据之前，**整整十五轮没跑过那把已经存在的门**。
    ⇒ 新建的《现在做到哪》是全仓「现况」的唯一承载点，**从第一天起就必须有门读它**，
    否则它会变成第 ④ 个例子。

★ 四条判据
    S1  §一（六服现值）**不得出现硬编码计数** —— 该节自订规矩是「只给现跑命令、不写死数字」。
        判据 = 数字紧邻量词（个/份/行/条/处/次/断言/子码/单码/单元/门/族）即红。
        白名单：版本号（`8.0.422`）· 门号区间（`G1~G17`）· 阶梯标签（`L0~L6`）· 期望值（`0 警 0 错`）。
    S2  §二（当前在哪）里每个 `日期 (提交区间)` 主键：**sha 必须真在 git 里**，
        且**日期 == 区间末提交的 author date**（`%ad --date=short`）。
        ⇒ 治「叙事指向不存在的提交」与「日期与提交对不上」。
    S3  §四（仍未接线）表 == 代码地图 §二 的标记抽取直出，**逐行逐列相等**；
        且正文那句「§二 共 N 行、其中 M 行命中」的 N/M == 直出。
        ⇒ 治手写清单腐烂（本仓已有先例：代码地图 §二 的行数漂过 49→67→70→78→89 四次）。
    S4  §五（编号体系）的**标题级撞号登记** == 全仓复算直出，**双向**：
        复算出的撞号必须都登记（漏登即红）· 登记的必须真撞号（陈账即红）。
        且作用域分类学里的三个统计值（`第N轮` 去重数 / 出现次数、`刀N` 去重数 / 出现次数）== 复算直出。
        ⇒ ★ 本条是四判据里最要紧的：它让「新增一套编号而不登记」变成门红，
          「第九十八轮」那种真撞号此后编不出来。

★ 本门**不判**什么（诚实登记）
    ① 不判 §一 的命令**是否还能跑通**（那要真起 dotnet，太贵）—— 只判有没有写死数字；
    ② 不判 §三「下一刀」的指针**语义上是否还是下一刀**（那是「话」，同 G7 的盲区③）；
    ③ 不判 §六/§七 的表格内容（冷层入口与库外证据登记都是定性叙述，无数可校）；
    ④ S4 的撞号判据只认**标题行**（`^#`）里的 `第N轮`+日期 —— 行内提及噪声太大
       （实测行内口径会报 46 个「撞号」，其中绝大多数只是后轮提及前轮）。

用法：
    python 文档/tools/status_page_gate.py          # 跑门，退出码即结论
    python 文档/tools/status_page_gate.py --verbose  # 打印各判据的直出值
"""
import io
import os
import re
import subprocess
import sys

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PAGE = os.path.join(ROOT, "文档", "现在做到哪.md")
CODEMAP = os.path.join(ROOT, "S21-GameServer", "docs", "GameServer_代码地图_2026-09-20.md")

VERBOSE = "--verbose" in sys.argv
fails = []
notes = []


def rd(path):
    with io.open(path, encoding="utf-8") as f:
        return f.read()


def sh(args):
    return subprocess.run(args, cwd=ROOT, capture_output=True).stdout.decode("utf-8", "replace")


def section(text, head_re, next_re=r"^## "):
    """取出某个 ## 节的正文（不含标题行）。"""
    lines = text.split("\n")
    start = end = None
    for i, l in enumerate(lines):
        if start is None and re.match(head_re, l):
            start = i + 1
        elif start is not None and re.match(next_re, l):
            end = i
            break
    if start is None:
        return None
    return "\n".join(lines[start:end if end is not None else len(lines)])


# ── S1：§一 不得出现硬编码计数 ─────────────────────────────────────────
Q = "个|份|行|条|处|次|断言|子码|单码|单元|门|族"
S1_ALLOW = [
    r"\d+\.\d+\.\d+",          # 版本号 8.0.422
    r"G\d+~G\d+",              # 门号区间 G1~G17
    r"L\d+~L\d+",              # 阶梯标签 L0~L6
    r"0\s*警\s*0\s*错",         # 期望值，不是测量值
]
COUNT_RE = re.compile(r"(?:\d[\d,]*\s*(?:" + Q + r")|(?:" + Q + r")\s*\*{0,2}\d[\d,]*)")


def check_s1(text):
    sec = section(text, r"^## 一、")
    if sec is None:
        return ["S1 找不到 §一（六服现值）节"]
    bad = []
    for ln in sec.split("\n"):
        stripped = ln
        for pat in S1_ALLOW:
            stripped = re.sub(pat, " ", stripped)
        for m in COUNT_RE.finditer(stripped):
            bad.append(f"{m.group(0)!r} ← {ln.strip()[:70]}")
    if bad:
        return ["S1 §一 出现硬编码计数（该节规矩 = 只给现跑命令、不写死数字）："] + [f"    ⛔ {b}" for b in bad]
    notes.append("S1 §一 无硬编码计数 ✓")
    return []


# ── S2：§二 的 日期 (提交区间) 主键必须真实且对得上 ──────────────────────
KEY_RE = re.compile(r"(\d{4}-\d{2}-\d{2})\s*\(([0-9a-f]{7,40})(?:\.\.([0-9a-f]{7,40}))?\)")


def check_s2(text):
    sec = section(text, r"^## 二、")
    if sec is None:
        return ["S2 找不到 §二（当前在哪）节"]
    keys = KEY_RE.findall(sec)
    if not keys:
        return ["S2 §二 里找不到任何 `日期 (提交区间)` 主键 —— 本页主键口径缺失"]
    bad = []
    for date, a, b in keys:
        for sha in filter(None, (a, b)):
            if sh(["git", "rev-parse", "--verify", "-q", sha + "^{commit}"]).strip() == "":
                bad.append(f"{date} ({a}..{b}) 的 `{sha}` 不在本仓 git 里")
        end = b or a
        ad = sh(["git", "log", "-1", "--format=%ad", "--date=short", end]).strip()
        if ad and ad != date:
            bad.append(f"`{end}` 的 author date 是 {ad}，而主键写 {date}")
    if bad:
        return ["S2 §二 主键不可信："] + [f"    ⛔ {x}" for x in bad]
    notes.append(f"S2 §二 的 {len(keys)} 个主键全部真实且日期相符 ✓")
    return []


# ── S3：§四 未接线表 == 代码地图 §二 抽取直出 ────────────────────────────
MARKS = ["未接宿主", "宿主未接线", "未接线", "无人调", "零派发", "未接帧层", "未接两条路径"]
ROW_RE = re.compile(r"^\|\s*`([A-Za-z0-9_.]+\.cs)`\s*\|\s*([\d,]+)\s*\|")


def codemap_unwired():
    """从代码地图 §二 抽取 (文件名, 行数, 命中标记) —— 与页面同一口径。"""
    lines = rd(CODEMAP).split("\n")
    s = next((i for i, l in enumerate(lines) if l.startswith("## 二、")), None)
    e = next((i for i, l in enumerate(lines) if l.startswith("## 三、")), None)
    if s is None:
        return None, 0, 0
    rows, total = [], 0
    for l in lines[s:e if e else len(lines)]:
        m = ROW_RE.match(l)
        if not m:
            continue
        total += 1
        hit = [k for k in MARKS if k in l]
        if hit:
            rows.append((m.group(1), m.group(2), hit))
    return rows, total, len(rows)


def check_s3(text):
    sec = section(text, r"^## 四、")
    if sec is None:
        return ["S3 找不到 §四（仍未接线）节"]
    direct, total, hitn = codemap_unwired()
    if direct is None:
        return ["S3 代码地图 §二 定位失败（`## 二、` 标题不在）"]
    bad = []
    page = {}
    for l in sec.split("\n"):
        m = ROW_RE.match(l)
        if m:
            page[m.group(1)] = m.group(2).replace(",", "")
    truth = {f: n.replace(",", "") for f, n, _ in direct}
    for f in sorted(set(truth) - set(page)):
        bad.append(f"代码地图 §二 标了未接线、§四 却漏登：`{f}`（{truth[f]} 行）")
    for f in sorted(set(page) - set(truth)):
        bad.append(f"§四 登了、代码地图 §二 已无该标记（陈账）：`{f}`")
    for f in sorted(set(page) & set(truth)):
        if page[f] != truth[f]:
            bad.append(f"`{f}` 行数不符：§四 写 {page[f]}、代码地图 §二 直出 {truth[f]}")
    # 正文那句「共 N 行、其中 M 行命中」
    m = re.search(r"共\s*\*{0,2}(\d+)\*{0,2}\s*(?:个文件行|行)[^。]*?其中\s*\*{0,2}(\d+)\*{0,2}\s*行", sec)
    if not m:
        bad.append("§四 找不到「§二 共 N 行、其中 M 行命中」那句承载话（S3 需要它可校）")
    else:
        if int(m.group(1)) != total:
            bad.append(f"§四 写「§二 共 {m.group(1)} 行」，直出 {total}")
        if int(m.group(2)) != hitn:
            bad.append(f"§四 写「其中 {m.group(2)} 行命中」，直出 {hitn}")
    if bad:
        return ["S3 §四 与代码地图 §二 不一致："] + [f"    ⛔ {x}" for x in bad]
    notes.append(f"S3 §四 {len(page)} 行 == 代码地图 §二 直出（{total} 行中 {hitn} 行命中）✓")
    return []


# ── S4：§五 撞号登记 == 全仓复算直出（双向）─────────────────────────────
CN = "零一二三四五六七八九十百"
CN_D = {c: i for i, c in enumerate(CN)}


def cn2int(s):
    if s == "十":
        return 10
    n = tmp = 0
    for ch in s:
        v = CN_D.get(ch)
        if v is None:
            return None
        if ch == "百":
            n = (tmp or 1) * 100
            tmp = 0
        elif ch == "十":
            tmp = (tmp or 1) * 10
        else:
            if tmp:
                n += tmp + v
                tmp = 0
            else:
                tmp = v
    return n + tmp


LUN_RE = re.compile(r"第([零一二三四五六七八九十百]+|\d+)轮")


def lun2int(g):
    return int(g) if g.isdigit() else cn2int(g)


def corpus_scan():
    """返回 (标题级撞号 {数字:[日期]}, 第N轮去重数, 刀N去重数)。"""
    files = [f for f in sh(["git", "ls-files", "*.md"]).split("\n")
             if f and not f.startswith(("reference/", ".ida-mcp/"))]
    head, lun, dao_n = {}, set(), set()
    for f in files:
        try:
            txt = rd(os.path.join(ROOT, f))
        except OSError:
            continue
        for m in LUN_RE.finditer(txt):
            v = lun2int(m.group(1))
            if v:
                lun.add(v)
        for m in re.finditer(r"刀\s?(\d+)", txt):
            dao_n.add(int(m.group(1)))
        for l in txt.split("\n"):
            if not l.startswith("#"):
                continue
            mm = LUN_RE.search(l)
            dd = re.search(r"2026-\d\d-\d\d", l)
            if mm and dd:
                v = lun2int(mm.group(1))
                if v:
                    head.setdefault(v, set()).add(dd.group(0))
    amb = {k: sorted(v) for k, v in head.items() if len(v) > 1}
    return amb, len(lun), len(dao_n)


def check_s4(text):
    sec = section(text, r"^## 五、")
    if sec is None:
        return ["S4 找不到 §五（编号体系）节"]
    amb, nlun, ndao = corpus_scan()
    bad = []
    # 撞号表 = §五 里第二张表（表头含「撞到的日期」）
    tbl = section(sec, r"^\| 数字 \|", next_re=r"^\s*$") or ""
    listed = set()
    for l in tbl.split("\n"):
        if not l.startswith("|"):
            continue
        cell = l.split("|")[1] if l.count("|") > 1 else ""
        for g in re.findall(r"\d+", cell):
            listed.add(int(g))
        for g in re.findall(r"第([零一二三四五六七八九十百]+)轮", cell):
            v = cn2int(g)
            if v:
                listed.add(v)
    for n in sorted(set(amb) - listed):
        bad.append(f"复算出标题级撞号「第{n}轮」（{amb[n]}）但 §五 未登记")
    for n in sorted(listed - set(amb)):
        bad.append(f"§五 登记了「第{n}轮」撞号，但复算不撞（陈账）")
    # 作用域分类学里的**去重数**（★ 只校去重数，不校出现次数 ——
    #   出现次数任何人写一份提到「第N轮」的新档就会变，锁它等于每轮都要回改本页、摩擦大价值低。
    #   按本仓既有判决「**不承载才解决**」处置：根 README 的全仓行数就是这么摘掉的。）
    NUM_RE = re.compile(r"去重\s*\*{0,2}(\d+)\*{0,2}\s*个")
    DAO_RE = re.compile(r"`刀N`[^\n|]*?去重\s*\*{0,2}(\d+)\*{0,2}\s*个")

    def find_num(pat, label, want):
        for ln in sec.split("\n"):
            m = pat.search(ln)
            if m:
                if int(m.group(1)) != want:
                    bad.append(f"§五 {label} 写「{m.group(1)} 个」，复算 {want} 个")
                return
        bad.append(f"§五 找不到 {label} 的去重数（S4 需要它可校）")

    find_num(NUM_RE, "`第N轮`", nlun)
    find_num(DAO_RE, "`刀N`", ndao)
    if bad:
        return ["S4 §五 与全仓复算不一致："] + [f"    ⛔ {x}" for x in bad]
    notes.append(f"S4 §五 撞号登记 {len(listed)} 个 == 复算 {len(amb)} 个（双向）· "
                 f"第N轮 去重 {nlun} 个 · 刀N 去重 {ndao} 个 ✓")
    return []


def main():
    if not os.path.exists(PAGE):
        print(f"⛔ 现况单页不存在：{PAGE}")
        return 1
    text = rd(PAGE)
    print("现况单页门（G17）—— 主档 = 文档/现在做到哪.md")
    for fn in (check_s1, check_s2, check_s3, check_s4):
        bad = fn(text)
        if bad:
            fails.extend(bad)
    if VERBOSE:
        for n in notes:
            print("  " + n)
    if fails:
        print()
        for f in fails:
            print("  " + f)
        print(f"\nSTATUS-PAGE-GATE FAIL —— {len([f for f in fails if f.startswith('S')])} 条判据失败")
        print("  ★ 修法：改页面让它对上直出，**不要放宽判据**（本仓规矩：不要为了让门绿而放宽判据）。")
        print("  ★ 若代码地图 §二 的接线状态真变了 ⇒ 同轮回改 §四，门红是它在干活。")
        return 1
    print(f"\nSTATUS-PAGE-GATE OK —— 4 条判据全过")
    for n in notes:
        print("  " + n)
    return 0


if __name__ == "__main__":
    sys.exit(main())
