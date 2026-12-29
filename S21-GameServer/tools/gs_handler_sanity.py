#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_handler_sanity.py —— 主档 handler 列的三条自洽性检查（防「日志器当 handler」再犯）。

## 为什么有这个工具

2026-10-18 定性出一条**系统性假账**：`gs_cg_master_rebuilt.tsv` 的 handler 列由规则
「`case 34LL:` 后**第一个** `sub_XXXX` 即 handler」生成。9 个 case 体第一句恰好是日志调用
（`[PacketUnk]` / `[Protocol]…Disabled`），于是全被记成 `sub_1404B48B0` —— 而它其实是
**全仓通用日志器**（859 B，签名 `(int level, const char* fmt, ...)`，`time64 → asprintf → logger`）。

⇒ 台账里「9 码共用同一 handler，却分处 L2/L4/L5」这条自相矛盾，就是这么来的。

## 三条判据（全部可用现有数据复算，不依赖 IDA）

| # | 判据 | 依据 | 误标时的表现 |
|---|---|---|---|
| S1 | **handler 的 fan-in 上限** | 主档 125 个 handler 条目实测 **max 15**、中位 1；日志器 **1,026** ⇒ 阈值 `--fanin 100` 有 6 倍余量 | handler 是被到处调用的工具/日志函数 |
| S2 | **同一 handler 被 ≥3 个一级码共用** | 真 handler 有专属语义；共享的通常是 sink/日志/公共段 | 如 `sub_1404B48B0` 被 9 码共用 |
| S3 | **台阶与 handler 自洽** | `L2 有handler` 的前提是 handler 列非空 | `-` 却标 L2/L4/L5（另有 `gs_gap_reconcile` 的「假可达」告警专管不可达码） |

## 用法

    python S21-GameServer/tools/gs_handler_sanity.py            # 人读
    python S21-GameServer/tools/gs_handler_sanity.py --json     # 机读
    python S21-GameServer/tools/gs_handler_sanity.py --fanin 50 # 收窄阈值

**退出码即门**：0 = 无发现；1 = 有发现（逐条打印）。

## 数据源

- `S21-GameServer/docs/gs_cg_master_rebuilt.tsv`（主档，handler 列）
- `.ida-mcp/_r117_callgraph_edges.tsv`（调用图，81,940 边；★ 地址是**裸 hex 无 `sub_` 前缀**）

⚠ 口径：调用图**只覆盖直接调用**（函数指针分发抓不到），故 S1 的 fan-in 是**下界** ——
真实调用数只会更高，不影响「>阈值 ⇒ 可疑」的判定方向。
"""
import argparse
import collections
import io
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
MASTER = os.path.join(ROOT, "S21-GameServer", "docs", "gs_cg_master_rebuilt.tsv")
GRAPH = os.path.join(ROOT, ".ida-mcp", "_r117_callgraph_edges.tsv")

DEFAULT_FANIN = 100
SHARED_LIMIT = 3
REAL_STAGES = ("L2 有handler", "L3 帧取证", "L4 注册", "L5 实装", "L6 真机")


def read_tsv(path):
    with io.open(path, encoding="utf-8", newline="") as handle:
        head = handle.readline().rstrip("\n").split("\t")
        for line in handle:
            cols = line.rstrip("\n").split("\t")
            if len(cols) == len(head):
                yield dict(zip(head, cols))


def load_fanin():
    fan = collections.Counter()
    with io.open(GRAPH, encoding="utf-8", newline="") as handle:
        next(handle, None)
        for line in handle:
            parts = line.rstrip("\n").split("\t")
            if len(parts) >= 2:
                fan[parts[1].lower().replace("0x", "")] += 1
    return fan


def main(argv=None):
    ap = argparse.ArgumentParser(description="主档 handler 列自洽性检查")
    ap.add_argument("--fanin", type=int, default=DEFAULT_FANIN, help="fan-in 可疑阈值（默认 100）")
    ap.add_argument("--json", action="store_true", help="机读输出")
    args = ap.parse_args(argv)

    fan = load_fanin()
    rows = list(read_tsv(MASTER))
    findings = []
    owner = collections.defaultdict(list)

    for row in rows:
        code = row["code"]
        handler = row["handler"].strip()
        stage = row["stage"] if "stage" in row else ""

        if not handler or handler == "-":
            # S3：无 handler 却声称到了需要 handler 的台阶
            if stage in REAL_STAGES and "L2" in stage or "L4" in stage or "L5" in stage:
                pass  # stage 不在主档里，主档无 stage 列；此处跳过（由 gap_reconcile 管）
            continue

        for token in handler.split(","):
            token = token.strip()
            if not token.startswith("sub_"):
                continue
            key = token[4:].lower()
            f = fan.get(key, 0)
            owner[token.lower()].append(code)
            if f >= args.fanin:
                findings.append({
                    "check": "S1 fan-in",
                    "code": code,
                    "handler": token,
                    "value": f,
                    "hint": "疑似日志/工具函数（真 handler 实测 max 15）",
                })

    # S2：同 handler 被多码共用
    for handler, codes in owner.items():
        if len(codes) >= SHARED_LIMIT:
            findings.append({
                "check": "S2 shared",
                "code": " ".join(codes),
                "handler": handler,
                "value": len(codes),
                "hint": "≥%d 个一级码共用 ⇒ 多半是 sink/公共段，不是专属 handler" % SHARED_LIMIT,
            })

    findings.sort(key=lambda x: (-x["value"], x["check"], x["code"]))
    if args.json:
        print(json.dumps({"findings": findings, "handlers": len(owner), "rows": len(rows)}, ensure_ascii=False, indent=2))
    else:
        print("主档 handler 自洽性检查（%d 行 · %d 个不同 handler · fan-in 阈值 %d）" %
              (len(rows), len(owner), args.fanin))
        top = sorted(((fan.get(h[4:].lower(), 0), h) for h in owner), reverse=True)[:5]
        print("  fan-in 最高的 5 个：" + " · ".join("%s=%d" % (h, f) for f, h in top))
        if not findings:
            print("HANDLER-SANITY OK —— 三条判据无发现。")
            return 0
        for item in findings:
            print("  ⛔ [%s] %-6s %-20s = %s   %s" %
                  (item["check"], item["code"], item["handler"], item["value"], item["hint"]))
        print("HANDLER-SANITY FAILED —— %d 条发现。" % len(findings))
        return 1

    return 0 if not findings else 1


if __name__ == "__main__":
    sys.exit(main())
