# -*- coding: utf-8 -*-
"""
scan_frame_header_writes.py — 静态扫描：找出"把数据写进 DEVS 帧头区"的代码

背景
----
DEVS 0x38 帧布局（10 字节头）：
    [0]      = 0x38
    [1..4]   = u32 LE 整帧总长
    [5]      = 0xF9
    [6]      = sub
    [7]      = 0（少数字段用）
    [8]      = head
    [9]      = 0（少数字段用）
    [10..]   = payload ← 业务数据一律从这里起

凡把业务数据写到 [0..9]，都会覆盖长度/标记/head/sub，导致：
  - 帧长字段变成天文数字 → GS 帧解析器**整条流错位**（最危险）
  - head/sub 被覆盖 → GS 认不出应答 → 会话中断（症状：掉线、无怪）

用法
----
    python scan_frame_header_writes.py [Handlers 目录]

输出：按严重程度分级的清单
  [致命] 写 [4]      —— 破坏长度字段第 4 字节（曾导致流错位 1677 万长度）
  [高危] 写 [1..3]   —— 破坏长度字段
  [高危] 写 [5]/[6]/[8] 非常量 —— 覆盖标记/sub/head
  [潜伏] 写 [7]/[9]  —— 非零写入（当前数据可能恰好为 0）
  [安全] 常量赋值到 [0]/[5]/[6]/[8] —— 正常的建帧行
"""
import io
import os
import re
import sys

KNOWN_HEAD = r"(?:0x[0-9A-Fa-f]{1,2}|\d{1,3}|_sub|_head|Head|sub|head)"

# 建帧头时允许出现的"安全"赋值模式
SAFE_PATTERNS = [
    re.compile(r"^0x38$"),                       # resp[0] = 0x38
    re.compile(r"^0xF9$"),                       # resp[5] = 0xF9
    re.compile(KNOWN_HEAD + r"$"),               # resp[6] = _sub / resp[8] = 0x0C
    re.compile(r"^\(\s*byte\s*\)\s*" + KNOWN_HEAD + r"$"),
    re.compile(r"^\d+$"),                        # resp[1] = 88（配合 [2..4]=0 才是安全的单字节长度写法）
]


def is_header_line(line: str) -> bool:
    """建帧那几行：同一行里同时出现 0x38 和 0xF9 与 len/sub/head 的赋值"""
    return ("0x38" in line and "0xF9" in line)


def scan_file(path: str):
    findings = []
    with io.open(path, "r", encoding="utf-8", errors="ignore") as f:
        lines = f.readlines()

    for idx, raw in enumerate(lines, 1):
        line = raw.strip()
        if not line or line.startswith("//") or line.startswith("///"):
            continue

        # ---- 形式 1：resp[N] = 表达式 ----
        for m in re.finditer(r"\bresp(?:onse)?\[(\d+)\]\s*=\s*([^;,]+)", line):
            n = int(m.group(1))
            val = m.group(2).strip()
            if n > 9:
                continue
            # 建帧行里的常量赋值视为安全
            if is_header_line(line) and any(p.match(val) for p in SAFE_PATTERNS):
                continue
            if n in (0, 5, 6, 8) and any(p.match(val) for p in SAFE_PATTERNS):
                continue
            findings.append((idx, n, val, line))

        # ---- 形式 2：resp.AsSpan(N, W) / resp.AsSpan(N) ----
        for m in re.finditer(r"\bresp(?:onse)?\.AsSpan\((\d+)\s*(?:,\s*(\d+))?\)", line):
            n = int(m.group(1))
            if n > 9:
                continue
            # [1,4] 是写长度的正确位置
            if n == 1:
                continue
            findings.append((idx, n, "AsSpan", line))

        # ---- 形式 3：Buffer.BlockCopy / Array.Copy 目标偏移 < 10 ----
        for m in re.finditer(r"(?:Buffer\.BlockCopy|Array\.Copy)\([^;]*?,\s*(\d+)\s*,\s*(\d+)\s*\)", line):
            dst = int(m.group(1))
            if dst < 10:
                findings.append((idx, dst, "BlockCopy/Array.Copy-to-resp", line))

    return findings


def severity(n, val, line):
    """分级"""
    if n == 4:
        return ("致命", "破坏长度字段第4字节 → 曾导致整条流错位（长度变 0x03000038/0x01000038）")
    if n in (1, 2, 3):
        return ("高危", "破坏长度字段")
    if n in (5, 6, 8):
        # 建帧行内的常量是正常的
        if is_header_line(line) and any(p.match(val) for p in SAFE_PATTERNS):
            return ("安全", "建帧常量赋值")
        return ("高危", f"覆盖帧标记/head/sub（[{[5,6,8].index(n)*0+ n}] 是头字段）")
    if n in (7, 9):
        return ("潜伏", "写非头字段；当前数据可能恰好为 0 而掩盖")
    if n == 0:
        return ("高危", "覆盖帧起始标记 0x38")
    return ("检查", "写 [^0..9]?")


def main():
    base = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
        os.path.dirname(os.path.abspath(__file__)), "..", "..", "..",
        "ServerSource", "src", "MuServer.DataServer", "Handlers")
    base = os.path.abspath(base)
    if not os.path.isdir(base):
        print("目录不存在: %s" % base)
        return 2

    buckets = {}
    total = 0
    for name in sorted(os.listdir(base)):
        if not name.endswith(".cs"):
            continue
        path = os.path.join(base, name)
        for (ln, n, val, line) in scan_file(path):
            sev, why = severity(n, val, line)
            if sev == "安全":
                continue
            buckets.setdefault(sev, []).append((name, ln, n, val, why, line))
            total += 1

    order = ["致命", "高危", "潜伏", "检查"]
    print("=" * 110)
    print("DEVS 帧头区写入扫描（Handlers: %s）" % base)
    print("=" * 110)
    for sev in order:
        items = buckets.get(sev, [])
        if not items:
            continue
        print("\n### [%s] %d 处\n" % (sev, len(items)))
        for (name, ln, n, val, why, line) in items:
            print("  %s:%d  resp[%d] = %s" % (name, ln, n, val))
            print("      原因: %s" % why)
            print("      代码: %s" % line[:150])
    print("\n" + "=" * 110)
    print("合计需检查 %d 处" % total)
    return 0


if __name__ == "__main__":
    sys.exit(main())
