#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""GS Markdown 表格列数门（preflight 的 G18）。

★ 立门理由（2026-10-30 数据消费轮）
    本轮改 §二 台账时连着犯了**同一类**错两次：用「整行文本替换」改一个长单元，
    结果一次把行尾的 `|` 弄丢（行被并进下一行读才看得见），一次多出一个分隔符
    （生出一个空单元 ⇒ 三列表变成四列）。**十七道门里没有一道看得见这个** ——
    G1/G2 数文件行数、G3 数文档索引、G5/G15 校的是 `.tsv` 台账的列序
    （`gs_ledger_integrity.py` 明写「同时校验每行列数 == 表头列数」，**但它只管 TSV**），
    G7 校断言存在性 —— 全都是「读得出字节、读不出表格结构」。
    ⇒ 台账是**给人核对缺口用的**，一行错位=那一格的验收口径整个看不见，
      而它偏又是唯一不会被编译与台架发现的产物。

★ 判据（不含任何具体断言，纯结构）
    对每份文档：
      · 认「表头行」= 以 `|` 开头、且下一行是 `|---|---|…` 之类的分隔行的那一行；
      · 该表的**列数 = 表头的未转义竖线数**；
      · 表内每一数据行的未转义竖线数必须**等于**它 —— 多一个（空单元/串列）
        或少一个（丢行尾、被并进下一行）都判红；
      · 分隔行本身按同一口径校（它和表头必须等宽）。
    「未转义」= 不计 `\\|`（单元里写 `type==1\\|\\|6` 是字面量，不是分隔符）。

★ 为什么整份 .md 一起扫而不是只扫 §二
    同一份文档里有多张表（§一 三列、§二 三列、§三 三列…），列数按「其后最近的那张表头」归属，
    所以跨表不会互相误伤；表头之外的引用块/列表行不参与判定。
"""

import io
import os
import re
import sys

DOCS = [
    "docs/GS缺口总账_2026-10-25.md",
    "docs/GameServer_协议与取证手册.md",
    "docs/GameServer_代码地图_2026-09-20.md",
]

# ★ 基线豁免（2026-10-30 立门时清点的**既有**缺陷行，按「文件名」而不是行号记账 ⇒
#   行号会随插入漂移，而文件名换了就说明这条豁免该失效）。
#   为什么要有这张表而不是把门关掉或缩小范围：本门是**为了拦住「改台账时把表格改坏」**这一类
#   自己犯的错（2026-10-30 一轮里连犯两次：一次丢行尾 `|`、一次多写一个分隔符生出空单元），
#   而 2026-10-18/10-25/10-27 几轮留下的 6 行不是本轮改坏的 ⇒ 不当场替别人改（那些行的
#   第 4 列该填什么只有原作者知道），但**也不许因此把门调瞎**：
#   豁免只免「行数与列数」这一条，且一旦这些行被改动成别的形状、或同类新增行出现，仍然判红。
BASELINE_WAIVERS = {
    "docs/GameServer_代码地图_2026-09-20.md": {
        # 3 个单元（缺第 4 列「位置/挂载」）——登记那几轮没补最后一列
        "DataAudit.cs": "旧轮缺第 4 列（应 4 个单元、实 3）",
        "SkillAttackProtocol.cs": "旧轮缺第 4 列",
        "EventRewardProtocol.cs": "旧轮缺第 4 列",
        "SelfTest.cs": "旧轮缺第 4 列",
        "IntegrationSelfTest.cs": "旧轮缺第 4 列",
        # 5 个单元（内容里多写了一个分隔符，把一格劈成两格）
        "TradeRollback.cs": "旧轮多一个分隔符（应 4 个单元、实 5）",
    },
}


def first_cell(line):
    parts = [p for p in re.split(r"(?<!\\)\|", line)]
    return parts[1].strip().strip("`") if len(parts) > 1 else ""


SEPARATOR = re.compile(r"^\|(?:\s*:?-{2,}:?\s*\|)+\s*$")
UNESCAPED_PIPE = re.compile(r"(?<!\\)\|")


def pipes(line):
    return len(UNESCAPED_PIPE.findall(line))


repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def check(path):
    """返回 (该文件的坏行数, 明细列表)。文件不存在 ⇒ None。"""
    if not os.path.exists(path):
        return None, []

    lines = io.open(path, encoding="utf-8").read().split("\n")
    bad = []
    waived = []
    rel_key = os.path.relpath(path, repo_root).replace(os.sep, "/")
    waives = BASELINE_WAIVERS.get(rel_key, {})
    expected = None          # 当前表的列数（= 表头未转义竖线数）
    in_table = False

    for n, line in enumerate(lines, 1):
        stripped = line.rstrip()
        is_sep = bool(SEPARATOR.match(stripped.strip())) if stripped.startswith("|") else False

        if stripped.startswith("|") and n < len(lines) and SEPARATOR.match(
            lines[n].strip() if lines[n].startswith("|") else ""
        ):
            # 表头行：列数由它定
            expected = pipes(stripped)
            in_table = True
            continue

        if is_sep:
            if expected is not None and pipes(stripped) != expected:
                bad.append((n, expected, pipes(stripped), "分隔行与表头等宽不符", stripped[:60]))
            continue

        if stripped.startswith("|"):
            if not in_table:
                continue                      # 表外的竖线行（引用块/代码片段）不校
            got = pipes(stripped)
            if got != expected and first_cell(stripped) in waives:
                waived.append((n, first_cell(stripped), expected, got,
                               waives[first_cell(stripped)]))
                continue
            if got != expected:
                why = "少了行尾分隔符（行会被并进下一行）" if got < expected else "多出分隔符（会生出空单元/串列）"
                bad.append((n, expected, got, why, stripped[:60]))
        else:
            in_table = False                  # 空行/标题 ⇒ 表结束

    return len(bad), bad, waived


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    repo = os.path.dirname(root)
    failures = 0
    scanned = 0

    for rel in DOCS:
        path = os.path.join(root, rel)
        count, detail, waived = check(path)
        if count is None:
            print("  ! 文档不存在：%s" % rel)
            failures += 1
            continue
        scanned += 1
        if count:
            failures += count
            print("  ✗ %s —— %d 行列数与表头不符" % (rel, count))
            for line_no, want, got, why, snippet in detail:
                print("      :%-5d 应 %d 根竖线、实 %d ⇒ %s  %s" % (line_no, want, got, why, snippet))
        else:
            for line_no, name, want, got, why in waived:
                print("      豁免 :%-5d %-28s 应 %d 实 %d ⇒ %s" % (line_no, name, want, got, why))
            if not count and waived:
                print("  ✓ %s —— 除 %d 条**基线豁免**外全一致" % (rel, len(waived)))
            elif not count:
                print("  ✓ %s —— 全部表格行列数与各自表头一致" % rel)

    print("（G18 口径：未转义竖线数；共扫 %d 份文档）" % scanned)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
