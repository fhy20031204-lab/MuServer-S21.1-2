#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_domain_audit.py —— 采集账「wire 域 / 内码域」口径审计（2026-10-17 刀 0 立）。

背景（为什么需要这把尺子）
--------------------------
`docs/gs_client_upstream_observed.tsv` 的 `code` 列是**真客户端 wire 码**（帧[2] 原值），
而台账 `gs_coverage_ledger.tsv` 与分发器 `sub_1404162C0` 的 case 集都是**内码域**。
`src/ClientCodeRemap.cs` 复刻了原版 `sub_1401A4420` 的 123 对重映射（wire → internal），
所以正确读法是：

    wire 0x00 --Normalize--> 内码 0x22 = CGItemGetRecv（拾取），**不是** CGChatRecv；
    wire 0x0E --Normalize--> 内码 0x00 = CGChatRecv（聊天）；
    wire 0x3C --Normalize--> 内码 0xEC = Kin:GuildMaster，**不是** CGTradeOkButtonRecv。

★ 2026-10-17 之前，采集账的 `our_name`/`our_stage` 是照**同数字的内码**去台账抄的
（15 行里 9 行名不符）。聚合器 `_r132_aggregate.py` 已改为输出 `internal_code` 列并按内码取值；
本工具是它的**独立复核**（不共用代码路径），并作为 preflight **G9** 门。

判据（四条，全部机读）
--------------------
  C0 采集账必须与 `_r132_aggregate.py --check` 逐字节一致（治「能重生成 ≠ 会被重生成」）。
  C1 `internal_code` 列必须存在，且逐行 == `Normalize(code)`（含 wire 0xF3 恒等特判）。
  C2 `our_name` / `our_stage` 必须 == 台账同内码行的 name / stage。
  C3 `orig_has_case` 必须 == (内码 ∈ 分发器外层 case 集 136)。
  ⇒ 任一条不成立即退出码 1。C3 需要读伪码库（约 30 MB），`--no-case-check` 可跳过。

用法
----
    python S21-GameServer/tools/gs_domain_audit.py            # 报表 + 三条判据，失败退出码 1
    python S21-GameServer/tools/gs_domain_audit.py --quiet    # 只打汇总与优先队列
    python S21-GameServer/tools/gs_domain_audit.py --no-case-check

口径
----
* Map 表以 `src/ClientCodeRemap.cs` 为唯一源（换构建必须重提，见该类注释）。
* 台账以 `docs/gs_coverage_ledger.tsv` 为唯一源（G5 门盯其新鲜度）。
* 采集账以 `docs/gs_client_upstream_observed.tsv` 为唯一源（`_r132_aggregate.py` 直出）。
* 「优先」= 客户端实测可达（出现在采集账）且台账阶梯 < L5。⚠ 采集是**下界**，
  未命中 ≠ 不可达 —— 本工具只排「已实测」的那批，不给其余码降级。
"""

from __future__ import annotations

import argparse
import csv
import glob
import io
import json
import os
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
REMAP = ROOT / "S21-GameServer" / "src" / "ClientCodeRemap.cs"
LEDGER = ROOT / "S21-GameServer" / "docs" / "gs_coverage_ledger.tsv"
OBSERVED = ROOT / "S21-GameServer" / "docs" / "gs_client_upstream_observed.tsv"
AGGREGATE = ROOT / ".ida-mcp" / "_r132_aggregate.py"
PSEUDO_GLOB = str(ROOT / "ida_pseudo" / "GameServer_pseudo" / "shard_*.json")

STAGE_ORDER = {"L0": 0, "L1": 1, "L2": 2, "L3": 3, "L4": 4, "L5": 5, "L6": 6}


def load_map() -> list[int]:
    src = io.open(REMAP, encoding="utf-8").read()
    body = src.split("private static readonly byte[] Map =", 1)[1].split("};", 1)[0]
    vals = [int(x, 16) for x in re.findall(r"0x([0-9A-Fa-f]{2})", body)]
    if len(vals) != 256:
        raise SystemExit(f"[FATAL] ClientCodeRemap.Map 解析出 {len(vals)} 项，应为 256 —— 换构建了？")
    return vals


def normalize(wire: int, table: list[int]) -> int:
    """复刻 ClientCodeRemap.Normalize —— ★ wire 0xF3 恒等特判（Map[0xF3] 是 0x91）。"""
    return 0xF3 if wire == 0xF3 else table[wire]


def load_ledger() -> dict[int, dict]:
    rows: dict[int, dict] = {}
    with io.open(LEDGER, encoding="utf-8") as f:
        for row in csv.DictReader(f, delimiter="\t"):
            rows[int(row["internal_code"], 16)] = row
    return rows


def load_observed() -> tuple[list[str], list[dict]]:
    with io.open(OBSERVED, encoding="utf-8") as f:
        reader = csv.DictReader(f, delimiter="\t")
        return list(reader.fieldnames or []), list(reader)


def outer_cases() -> set[int]:
    body = None
    for shard in sorted(glob.glob(PSEUDO_GLOB)):
        d = json.load(io.open(shard, encoding="utf-8"))
        for k, v in d.items():
            if k.lower().endswith("1404162c0") and isinstance(v, str):
                body = v
                break
        if body:
            break
    if body is None:
        raise SystemExit("[FATAL] 伪码库找不到 sub_1404162C0")
    codes = {int(m.group(1)) for m in re.finditer(r"case\s+(\d+)LL\s*:", body)}
    if len(codes) != 136:
        raise SystemExit(f"[FATAL] 外层 case 数 = {len(codes)}，与权威值 136 不符")
    return codes


def stage_rank(stage: str) -> int:
    m = re.match(r"\s*(L[0-6])", stage or "")
    return STAGE_ORDER.get(m.group(1), -1) if m else -1


def aggregate_fresh() -> tuple[bool, str]:
    """C0：采集账是否落后于聚合器直出（治「能重生成 ≠ 会被重生成」）。"""
    if not AGGREGATE.exists():
        return False, f"聚合器不存在：{AGGREGATE.relative_to(ROOT)}"
    r = subprocess.run(
        [sys.executable, str(AGGREGATE), "--check"], cwd=ROOT,
        capture_output=True, text=True, encoding="utf-8", errors="replace",
    )
    lines = [l for l in ((r.stdout or "") + (r.stderr or "")).splitlines() if l.strip()]
    return r.returncode == 0, (lines[-1] if lines else "（无输出）")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--quiet", action="store_true")
    ap.add_argument("--no-case-check", action="store_true")
    args = ap.parse_args()

    table = load_map()
    ledger = load_ledger()
    header, observed = load_observed()
    cases = set() if args.no_case_check else outer_cases()

    failures: list[str] = []
    priority: list[tuple[int, str, str, str, str, str]] = []

    print("== 采集账口径审计（wire 域 → 内码域）==")
    print(f"  Map 源     : {REMAP.relative_to(ROOT)}（256 项校验通过）")
    print(f"  台账源     : {LEDGER.relative_to(ROOT)}（{len(ledger)} 个内码）")
    print(f"  采集账源   : {OBSERVED.relative_to(ROOT)}（{len(observed)} 个 wire 码）")
    print(f"  C3 判据    : {'跳过' if args.no_case_check else '分发器外层 case 集 %d' % len(cases)}")
    ok0, detail0 = aggregate_fresh()
    print(f"  C0 新鲜度  : {'OK' if ok0 else 'FAIL'} —— {detail0}")
    if not ok0:
        failures.append(f"C0 采集账落后于聚合器直出：{detail0}")
    print()

    if "internal_code" not in header:
        failures.append("C1 采集账缺 `internal_code` 列 —— 仍按同数字直抄内码台账")
        print("  ⛔ C1 失败：缺 `internal_code` 列")
        print(f"汇总：{len(failures)} 条判据失败")
        return 1

    if not args.quiet:
        print(f"{'wire':<6}{'内码':<7}{'台账真名':<28}{'阶梯':<14}{'case':<6}判定")
        print("-" * 100)

    for row in observed:
        before = len(failures)
        w = int(row["code"], 16)
        ic = normalize(w, table)
        led = ledger.get(ic)
        real_name = led["name"] if led else "<台账无行>"
        real_stage = led["stage"] if led else "-"

        # C1：列值 == Normalize(wire)
        try:
            declared_ic = int(row["internal_code"], 16)
        except (KeyError, ValueError):
            declared_ic = -1
        if declared_ic != ic:
            failures.append(f"C1 wire {row['code']}: internal_code 列 0x{declared_ic & 0xFF:02X} ≠ Normalize 0x{ic:02X}")

        # C2：语义列 == 台账同内码行
        if row.get("our_name") != real_name:
            failures.append(f"C2 wire {row['code']}: our_name「{row.get('our_name')}」≠ 台账「{real_name}」")
        if row.get("our_stage") != real_stage:
            failures.append(f"C2 wire {row['code']}: our_stage「{row.get('our_stage')}」≠ 台账「{real_stage}」")

        # C3：orig_has_case == (内码 ∈ case 集)
        if cases:
            want = "yes" if ic in cases else "NO"
            if row.get("orig_has_case") != want:
                failures.append(f"C3 wire {row['code']}: orig_has_case「{row.get('orig_has_case')}」≠ 直出「{want}」（内码 0x{ic:02X}）")

        rank = stage_rank(real_stage)
        if rank >= 0 and rank < 5:
            priority.append((rank, f"0x{w:02X}", f"0x{ic:02X}", real_name, real_stage, row.get("domain", "-")))

        if not args.quiet:
            mark = "OK" if len(failures) == before else "★"
            print(f"0x{w:02X}  0x{ic:02X}  {real_name:<28}{real_stage:<14}"
                  f"{('yes' if ic in cases else 'NO') if cases else '-':<6}{mark}")

    print()
    if failures:
        print("== 判据失败明细 ==")
        for f in failures:
            print(f"  ⛔ {f}")
    else:
        print("== 四条判据全部通过（C0 新鲜度 / C1 列值 / C2 语义 / C3 case 集）==")

    print()
    print("== 重排：客户端实测可达 + 我方 <L5（按内码阶梯升序）==")
    if priority:
        for rank, wire, ic, name, stage, domain in sorted(priority):
            print(f"  wire {wire} → 内码 {ic}  {name:<28}{stage:<12}{domain}")
    else:
        print("  无")
    print()
    print(f"汇总：{len(failures)} 条判据失败 / {len(priority)} 项进优先队列")
    print("⚠ 采集是下界：未出现在本表的码不得据此降级。")

    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
