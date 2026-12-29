# -*- coding: utf-8 -*-
"""
migrate_to_devs.py — 把 `GetStream().WriteAsync(buf, ct)` 批量迁到 `SendFrameAsDevsAsync`

核心思路（2026-09-11）：**不改任何偏移**，只在发送时重写帧头。
于是原来"逐处把偏移 −10"的高风险迁移，变成一次机械替换。

每个写入点需要三项信息：
  1. 回包缓冲区变量名（从写入调用本身取）
  2. 所在 handler 的 head（从 `public byte Head => 0xNN;` 或 `SendFrameAsync(0xNN,` 取）
  3. 所在 handler 的 sub （从 `SubHead => x` 或 `SendFrameAsync(_, 0xNN,` 取）

用法:
    python migrate_to_devs.py <dir-or-file> [--apply]
不带 --apply 只报告计划，不落盘。
"""
import io
import os
import re
import sys

WRITE_RE = re.compile(
    r"await\s+(\w+)\.Client\.GetStream\(\)\.WriteAsync\(\s*(\w+)\s*,\s*(\w+)\s*\)"
    r"(?:\.ConfigureAwait\(false\))?\s*;")

CLASS_RE = re.compile(r"internal\s+sealed\s+class\s+(\w+)")
HEAD_RE = re.compile(r"public\s+byte\s+Head\s*=>\s*(0x[0-9A-Fa-f]{1,2}|\d{1,3})\s*;")
SUB_RE = re.compile(r"public\s+byte\?\s+SubHead\s*=>\s*([^;]+);")
# 已迁移者的线索： SendFrameAsync(0xNN, 0xMM, ...) / SendFrameAsync(0xNN, _sub, ...)
SENDFRAME_RE = re.compile(r"SendFrameAsync\(\s*(0x[0-9A-Fa-f]{1,2})\s*,\s*([^,]+?)\s*,")


def head_str_to_hex(s: str):
    s = s.strip()
    if s.startswith("0x") or s.startswith("0X"):
        return "0x%02X" % int(s, 16)
    try:
        return "0x%02X" % int(s)
    except ValueError:
        return None


def sub_expr_to_hex(s: str):
    """把 SubHead 表达式转成可用的 C# 表达式字面量"""
    s = s.strip()
    if s in ("null", "(byte?)null"):
        return "0x00"
    if s.startswith("0x"):
        return "0x%02X" % int(s, 16)
    if s.isdigit():
        return "0x%02X" % int(s)
    # 形如 _sub / sub 之类的字段引用 —— 直接沿用该标识符
    m = re.match(r"^[A-Za-z_]\w*$", s)
    if m:
        return s                      # 例如 _sub
    return None


def scan(path: str):
    text = io.open(path, "r", encoding="utf-8", errors="ignore").read()
    lines = text.split("\n")
    reps = []          # (lineno0, old, new, note)

    # 逐类扫描：维护"当前类"及其 head/sub
    cur_head = None
    cur_sub = None
    for i, line in enumerate(lines):
        mc = CLASS_RE.search(line)
        if mc:
            cur_head = None
            cur_sub = None
            continue
        mh = HEAD_RE.search(line)
        if mh:
            cur_head = head_str_to_hex(mh.group(1))
            continue
        ms = SUB_RE.search(line)
        if ms:
            cur_sub = sub_expr_to_hex(ms.group(1))
            continue
        # 已迁移者：从 SendFrameAsync(0xNN, X, ...) 里取
        mf = SENDFRAME_RE.search(line)
        if mf and cur_head is None:
            cur_head = head_str_to_hex(mf.group(1))
            t = mf.group(2).strip()
            cur_sub = sub_expr_to_hex(t) if t else None

        mw = WRITE_RE.search(line)
        if not mw:
            continue
        conn_var, buf, ct = mw.group(1), mw.group(2), mw.group(3)
        head = cur_head
        sub = cur_sub
        if head is None:
            reps.append((i, line, None, "❌ 未识别 head"))
            continue
        if sub is None:
            reps.append((i, line, None, "❌ 未识别 sub"))
            continue
        new_call = (f"await {conn_var}.SendFrameAsDevsAsync({buf}, {head}, {sub}, {ct})"
                    f".ConfigureAwait(false);")
        reps.append((i, line, line.replace(mw.group(0), new_call), f"{buf}  head={head} sub={sub}"))
    return reps


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    target = sys.argv[1]
    apply = "--apply" in sys.argv

    files = []
    if os.path.isdir(target):
        for n in sorted(os.listdir(target)):
            if n.endswith(".cs"):
                files.append(os.path.join(target, n))
    else:
        files = [target]

    total_ok = total_bad = 0
    for path in files:
        reps = scan(path)
        if not reps:
            continue
        ok = [r for r in reps if r[2] is not None]
        bad = [r for r in reps if r[2] is None]
        if not ok and not bad:
            continue
        print(f"=== {os.path.basename(path)} : {len(ok)} 可迁 / {len(bad)} 需人工 ===")
        for (i, old, new, note) in ok:
            print(f"  L{i+1:<5} → SendFrameAsDevsAsync   ({note})")
        for (i, old, new, note) in bad:
            print(f"  L{i+1:<5} {note}: {old.strip()[:95]}")
        total_ok += len(ok)
        total_bad += len(bad)

        if apply and ok:
            text = io.open(path, "r", encoding="utf-8", errors="ignore").read()
            lines = text.split("\n")
            for (i, old, new, note) in ok:
                if lines[i] != old:
                    print(f"  ⚠ L{i+1} 行内容已变化，跳过")
                    continue
                lines[i] = new
            io.open(path, "w", encoding="utf-8", newline="\n").write("\n".join(lines))
            print(f"  ✅ 已落盘 {len(ok)} 处")

    print(f"\n合计：可迁 {total_ok} 处，需人工 {total_bad} 处")
    if not apply:
        print("（加 --apply 落盘）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
