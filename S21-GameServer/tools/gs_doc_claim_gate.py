#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""GS 文档断言存在性门（preflight 的 G7）。

★ 立门理由（2026-09-23 第七十七轮梳理轮）
    第七十五轮实证了一条规律：**门锁「数」，不锁「话」** —— G1~G6 六道门盯的全是
    规模数 / 零引用数 / 索引差集 / 覆盖阶梯 / 台账新鲜度 / README 承载行，
    **无一道读 §四（缺陷登记）与 §十（挂账）里的「结论 / 仍开 / 指针」三类断言**
    ⇒ 那三类断言不是「回改后又漂」，而是**按轮次稳定腐烂**（第七十五轮查出 9 处、
    第七十七轮查出 20 余处，病灶同一个）。

    本门落的是第七十五轮留下的**候选判据 ②**（原文：「§四 的『仍开』条可加一个
    **存在性判据** —— 例如『文档说某处仍写着 X，则 X 必须真在该处』」），
    并把它**反过来也用一遍**：既锁「仍开的缺陷必须还开着」，也锁「已修的修复必须还在」。

★ 判据（主档 = docs/gs_doc_claims.tsv，本脚本不含任何具体断言）
    kind = contains      目标语料里 needle 出现次数 >= expect
    kind = not-contains  出现次数必须 == 0
    kind = count         出现次数必须 == expect（**精确**，多一处也红）
    kind = exists        needle 是仓库相对路径，该文件必须存在（expect 忽略）

    scope = src            S21-GameServer/src/*.cs 全量
    scope = src-prod       同上，**剔掉三套台架**（SelfTest.cs / IntegrationSelfTest.cs / FrameGolden.cs）
                           ⇒ 用于「生产零调用」这类判定：台架里的命中不算接线
    scope = file:<名>.cs   只扫 src/ 下那一个文件 ⇒ 用于「某符号只在 A 文件有、B 文件没有」这类判定
                           （★ 第七十七轮加：只有 src/src-prod 两档时，「hardwareId 在 GameServerHost
                            里 0 次」这条**表达不出来** —— 它在 JoinAuthProtocol 里合法地出现 3 次）
    （kind=exists 时 scope 忽略，写 repo 即可）

★ 为什么「生产零调用」要写成 count == 1 而不是 == 0
    定义处本身算一次命中。写成 0 会立刻红，写成 1 才是「仅定义处、无调用者」。
    ⇒ 读 TSV 时请记住：**count 的期望值是「含定义处」的总命中数**。

★ 双向语义（本门最要紧的一点）
    C 系列（编号 C01 起、**中间有洞**，条数以主档为准 —— ★ 2026-10-17 订正：此处原写
    「C01..C21」「R01..R05」，而主档实为 20 条 C + 51 条 R ⇒ 工具的编号范围没有门，写一次腐一次）
    锁的是**仍开缺陷的现状** ⇒ 谁把缺陷修好了，本门**报红**，
    逼他同轮回改 §四/§十 那条登记 —— 这正是本仓反复吃的亏（代码自我订正了、地图没跟，
    见 §四-12/13 的教训）。**红不是故障，红是门在干活。**
    R 系列（条数同样以主档为准）锁的是**已落地的修复与部署件** ⇒ 谁回退了修复或删了部署件，本门报红。

★ 本门**不判**什么（诚实登记）
    ① `carrier` 列只做**锚点存在性**校验（见 check_carrier），不校「该锚点下的正文是否还在说这件事」；
    ② needle 是**字面子串**，不做语法/语义分析 ⇒ 等价改写（换名、拆行、加括号）会让门红，
       那时应**同轮改 TSV**，不要为了让门绿而放宽判据；
    ③ 不覆盖 §十 的**开账项是否已被后续轮次结案**（那是「话」的语义，本门只判「在不在」）——
       第七十七轮手工结掉 12 条、加注 4 条，那类腐烂**本门抓不到**，仍是盲区。

用法：
    python S21-GameServer/tools/gs_doc_claim_gate.py            # 跑门，退出码即结论
    python S21-GameServer/tools/gs_doc_claim_gate.py --list     # 只列主档，不判
"""
import io
import os
import sys

for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GS = os.path.join(ROOT, "S21-GameServer")
SRC = os.path.join(GS, "src")
TSV = os.path.join(GS, "docs", "gs_doc_claims.tsv")
CODEMAP = os.path.join(GS, "docs", "GameServer_代码地图_2026-09-20.md")
LEDGER = os.path.join(GS, "docs", "GameServer_现状总账_2026-09-15.md")
# ★ 2026-09-27 第一百一十六轮：两份主档的**逐轮流水**已移出到流水归档卷宗
#   （总账 §七 起 + 代码地图 §八）。**节号不变** ⇒ carrier 锚点改为「先主档、后卷宗」两处查，
#   否则主档里用 §一百二十三 等做 carrier 的 11 行会整批报红（门对、但锚点搬了家）。
ARCHIVE = os.path.join(GS, "docs", "GameServer_流水归档_2026-09-27.md")

BENCH = {"CharacterSaveIntegrationTest.cs", "FrameGolden.cs"}


def is_bench(name):
    """Keep src-prod aligned with the size census' complete group-(6) harness set."""
    return name in BENCH or name.startswith("SelfTest") or name.startswith("IntegrationSelfTest")


def read(path):
    with io.open(path, encoding="utf-8", errors="replace") as fh:
        return fh.read()


def corpus(scope):
    """按 scope 拼出语料（一次性读完并缓存，避免每行断言各扫一遍）。"""
    if scope.startswith("file:"):
        name = scope[len("file:"):]
        path = os.path.join(SRC, name)
        if not os.path.exists(path):
            raise SystemExit(f"scope {scope!r} 指向的文件不存在：{name}")
        return read(path)
    names = sorted(n for n in os.listdir(SRC) if n.endswith(".cs"))
    if scope == "src-prod":
        names = [n for n in names if not is_bench(n)]
    elif scope != "src":
        raise SystemExit(f"未知 scope: {scope!r}（只认 src / src-prod / file:<名>.cs）")
    return "\n".join(read(os.path.join(SRC, n)) for n in names)


def check_carrier(carrier):
    """锚点存在性：carrier 指的那节/那条必须真在文档里（承 §四-12/13 的教训 ——
    文档记着代码里的一句话，而代码自己改了那句话；反过来同样要防）。

    ★ 2026-09-27 第一百一十六轮：返回值从 `(token, 单个文件)` 改成 `(token, [候选文件…])` ——
      因为两份主档的逐轮流水已移出到**流水归档卷宗**（节号不变）⇒ 锚点须「先主档、后卷宗」两处查。
    """
    if carrier.startswith("代码地图 §四-"):
        num = carrier.split("§四-")[1].strip()
        return (f"**{num}.", [CODEMAP])
    if carrier.startswith("代码地图 §"):
        sec = carrier.split("§")[1].split("(")[0].split("（")[0].strip()
        cn = {"二": "二", "七": "七", "十": "十"}.get(sec[:1], sec[:1])
        return (f"## {cn}、", [CODEMAP, ARCHIVE])
    if carrier.startswith("流水归档 §"):
        return (f"## {carrier.split('§')[1].strip()}", [ARCHIVE])
    if carrier.startswith("总账 §"):
        return (f"## {carrier.split('§')[1].strip()}", [LEDGER, ARCHIVE])
    return None


def main():
    if not os.path.exists(TSV):
        print(f"⛔ 主档不存在：{os.path.relpath(TSV, ROOT)}")
        print("   ★ 读不到依据就返回成功 = 没有门（与本仓 §42.7 同族）⇒ 判失败。")
        return 1

    rows = [ln.split("\t") for ln in read(TSV).splitlines()[1:] if ln.strip()]
    bad = [r for r in rows if len(r) != 7]
    if bad:
        print(f"⛔ 主档有 {len(bad)} 行列数 != 7（首行 id={bad[0][0]!r}）⇒ 判失败。")
        return 1

    if "--list" in sys.argv:
        for r in rows:
            print("  ".join(r[:6]))
        return 0

    cache = {}
    fails = []
    for cid, carrier, kind, scope, needle, expect, note in rows:
        anchor = check_carrier(carrier)
        if anchor:
            token, docs = anchor
            if not any(os.path.exists(d) and token in read(d) for d in docs):
                where = " 也不在 ".join(os.path.relpath(d, ROOT) for d in docs)
                fails.append((cid, carrier, f"锚点 {token!r} 不在 {where}"))
                continue

        if kind == "exists":
            ok = os.path.exists(os.path.join(ROOT, needle.replace("/", os.sep)))
            got = "存在" if ok else "缺失"
            if not ok:
                fails.append((cid, carrier, f"{needle} 应存在，实{got}"))
            continue

        if scope not in cache:
            cache[scope] = corpus(scope)
        got = cache[scope].count(needle)

        if kind == "count":
            ok = got == int(expect)
            want = f"== {expect}"
        elif kind == "contains":
            ok = got >= int(expect)
            want = f">= {expect}"
        elif kind == "not-contains":
            ok = got == 0
            want = "== 0"
        else:
            fails.append((cid, carrier, f"未知 kind {kind!r}"))
            continue

        if not ok:
            fails.append((cid, carrier, f"[{scope}] {needle[:48]!r} 应 {want}，实得 {got}"))

    print(f"GS 文档断言存在性门（G7）—— 主档 {len(rows)} 条（C 系列锁仍开缺陷 / R 系列锁已落地修复）")
    for cid, carrier, why in fails:
        print(f"  ⛔ {cid} [{carrier}] {why}")
    if fails:
        print(f"\nDOC-CLAIM-GATE FAIL —— {len(fails)} 条不符")
        print("  ★ 若你刚**修好**了某条缺陷：这是门在干活，请同轮回改它指的那节登记，")
        print("    再把该行的期望值改成新现状（**不要删行** —— 删行等于把账抹掉）。")
        print("  ★ 若你刚**改写**了代码（等价重构）：请同轮更新 needle，不要放宽判据。")
        return 1
    print(f"\nDOC-CLAIM-GATE OK —— {len(rows)} 条全部与代码现状相符")
    return 0


if __name__ == "__main__":
    sys.exit(main())
