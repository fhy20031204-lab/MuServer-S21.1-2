# -*- coding: utf-8 -*-
"""
migrate_to_sendframe.py — 把 handler 的"手搓帧"迁移到 ServerConnection.SendFrameAsync

机械变换（每个 handler 块独立处理）：
  1) `var resp = new byte[N];`            → `var resp = new byte[N - 10];`
  2) 删掉建帧行（含 `resp[0] = 0x38` 与 `WriteInt32LittleEndian(resp.AsSpan(1, 4)`）
  3) 块内**所有** `resp[X]` / `resp.AsSpan(X, ...)` 的 X 一律 −10   ← 关键，别漏大偏移
  4) `LoginChainUtil.WriteEcho(req, resp)` → `LoginChainUtil.WriteEchoToPayload(req, resp)`
  5) `connection.Client.GetStream().WriteAsync(resp, ct)` → `connection.SendFrameAsync(HEAD, SUB, resp, ct)`

用法:
    python migrate_to_sendframe.py <file.cs> <startLine> <endLine> <HEAD> <SUB> [--apply]

不带 --apply 时只打印 diff 预览，确认无误再加 --apply 落盘。
"""
import io
import re
import sys


def transform_block(block: str, head: str, sub: str):
    log = []

    # ---- 1) 缓冲区尺寸 −10 ----
    # 支持两种写法：
    #   字面量： new byte[304]           → new byte[294]
    #   动态：   int len = 20 + 56 * n;  → int len = 10 + 56 * n;   （常量前移 -10，使 len = payload 长度）
    m = re.search(r"var resp = new byte\[(\d+)\];", block)
    if m:
        n_old = int(m.group(1))
        block = block.replace(m.group(0), f"var resp = new byte[{n_old - 10}];", 1)
        log.append(f"  buffer(字面量): {n_old} → {n_old - 10}")
    else:
        m2 = re.search(r"int len = (\d+) \+ ([^;]+);\s*\n(\s*)var resp = new byte\[len\];", block)
        if not m2:
            log.append("  ✗ 未找到缓冲区声明（字面量或 `int len = N + ...` 两种写法均未匹配）")
            return None, log
        base_old = int(m2.group(1))
        expr = m2.group(2).strip()
        indent = m2.group(3)
        base_new = base_old - 10
        if base_new < 10:
            log.append(f"  ✗ 动态基常量 {base_old} − 10 = {base_new} < 10，长度会不足以装头")
            return None, log
        block = block.replace(
            m2.group(0),
            f"int len = {base_new} + {expr};\n{indent}var resp = new byte[len];",
            1)
        log.append(f"  buffer(动态): {base_old} + {expr} → {base_new} + {expr}（len 现为 payload 长度）")

    # ---- 2) 删除建帧行（多种写法变体）----
    before = block
    # 2a) 含 0x38 起始 + 写长度的行
    block = re.sub(r"[ \t]*resp\[0\] = 0x38;[^\n]*\n", "", block)
    # 2b) 只写长度字段的残留行
    block = re.sub(r"[^\n]*WriteInt32LittleEndian\(resp\.AsSpan\(1, 4\)[^\n]*\n", "", block)
    # 2c) 形如 `resp[5] = 0xF9; resp[6] = 0x02; resp[8] = 0xE5;` 的头赋值（整行只剩头字段时删掉）
    def strip_header_assignments(line: str) -> str:
        # 去掉 [0]=0x38 / [5]=0xF9 / [6]=.. / [8]=.. 的赋值片段
        line = re.sub(r"resp\[0\]\s*=\s*0x38;\s*", "", line)
        line = re.sub(r"resp\[5\]\s*=\s*0xF9;\s*", "", line)
        line = re.sub(r"resp\[6\]\s*=\s*[^;]+;\s*", "", line)
        line = re.sub(r"resp\[8\]\s*=\s*[^;]+;\s*", "", line)
        line = re.sub(r"//[^\n]*$", "", line)   # 去掉行尾注释
        return line.strip()

    new_lines = []
    for ln in block.split("\n"):
        is_header_line = (
            ("0x38" in ln and "resp[" in ln)                      # resp[0] = 0x38; ...
            or re.match(r"\s*resp\[(5|6|8)\]\s*=", ln)             # resp[5] = 0xF9; ...
        )
        if is_header_line:
            stripped = strip_header_assignments(ln)
            if stripped == "":
                log.append(f"  删除头赋值行: {ln.strip()[:80]}")
                continue
            new_lines.append(stripped)
        else:
            new_lines.append(ln)
    block = "\n".join(new_lines)
    if block != before:
        log.append("  已处理建帧行")
    else:
        log.append("  ⚠ 未发现建帧行（可能已被前序处理）")

    # ---- 3) 偏移 −10（含大偏移）----
    # 保护：`AsSpan(1, 4)` 是"写长度字段"的建帧代码，属于头，整体删掉而不是移位。
    SENTINEL = "@@LENFIELD@@"
    block = block.replace("resp.AsSpan(1, 4)", SENTINEL)

    def shift_index(mm):
        old = int(mm.group(1))
        new = old - 10
        if new < 0:
            raise ValueError(f"偏移 {old} − 10 < 0，出现在: {mm.group(0)}")
        return f"resp[{new}]"

    def shift_span(mm):
        old = int(mm.group(1))
        new = old - 10
        if new < 0:
            raise ValueError(f"AsSpan 偏移 {old} − 10 < 0")
        rest = mm.group(2) or ""
        return f"resp.AsSpan({new}{rest})"

    cnt_idx = len(re.findall(r"resp\[(\d+)\]", block))
    block = re.sub(r"resp\[(\d+)\]", shift_index, block)
    cnt_span = len(re.findall(r"resp\.AsSpan\((\d+)([^)]*)\)", block))
    block = re.sub(r"resp\.AsSpan\((\d+)([^)]*)\)", shift_span, block)
    # `xxx.CopyTo(resp, N)` 的目标偏移也要 −10（曾漏过：`records[i].CopyTo(resp, 20 + 56 * i)`）
    def shift_copyto(sm):
        old = int(sm.group(1))
        new = old - 10
        if new < 0:
            raise ValueError(f"CopyTo 偏移 {old} − 10 < 0")
        return sm.group(0).replace(str(old), str(new), 1)

    cnt_copy = len(re.findall(r"\.CopyTo\(resp,\s*(\d+)", block))
    block = re.sub(r"\.CopyTo\(resp,\s*(\d+)", shift_copyto, block)
    block = block.replace(SENTINEL, "resp.AsSpan(1, 4)")
    log.append(f"  偏移 −10：{cnt_idx} 处 resp[X] + {cnt_span} 处 AsSpan + {cnt_copy} 处 CopyTo")

    # ---- 2b) 删除"只写长度字段"的残留行（该行此时只剩 SENTINEL 形式或有前置赋值）----
    block = re.sub(r"[^\n]*WriteInt32LittleEndian\(resp\.AsSpan\(1, 4\)[^\n]*\n", "", block)

    # ---- 4) WriteEcho → WriteEchoToPayload ----
    if "LoginChainUtil.WriteEcho(req, resp)" in block:
        block = block.replace("LoginChainUtil.WriteEcho(req, resp)", "LoginChainUtil.WriteEchoToPayload(req, resp)")
        log.append("  WriteEcho → WriteEchoToPayload")

    # ---- 5) 发送调用 ----
    m = re.search(r"await connection\.Client\.GetStream\(\)\.WriteAsync\(resp, cancellationToken\)\.ConfigureAwait\(false\);", block)
    if not m:
        log.append("  ✗ 未找到发送调用")
        return None, log
    block = block.replace(
        m.group(0),
        f"await connection.SendFrameAsync(0x{int(head, 16):02X}, 0x{int(sub, 16):02X}, resp, cancellationToken).ConfigureAwait(false);",
        1)
    log.append(f"  发送 → SendFrameAsync(0x{int(head,16):02X}, 0x{int(sub,16):02X})")

    return block, log


def main():
    if len(sys.argv) < 6:
        print(__doc__)
        return 2
    path, start, end, head, sub = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), sys.argv[4], sys.argv[5]
    apply = "--apply" in sys.argv

    text = io.open(path, "r", encoding="utf-8", errors="ignore").read()
    lines = text.split("\n")
    # 1-based 行号
    block = "\n".join(lines[start - 1:end])

    new_block, log = transform_block(block, head, sub)
    print(f"=== {path}  L{start}-{end}  head=0x{int(head,16):02X} sub=0x{int(sub,16):02X} ===")
    for l in log:
        print(l)
    if new_block is None:
        print("❌ 转换失败，未改动")
        return 1

    if not apply:
        print("\n--- 预览（变换后）---")
        print(new_block)
        print("\n（加 --apply 落盘）")
        return 0

    new_text = "\n".join(lines[:start - 1]) + "\n" + new_block + "\n" + "\n".join(lines[end:])
    io.open(path, "w", encoding="utf-8", newline="\n").write(new_text)
    print("✅ 已落盘")
    return 0


if __name__ == "__main__":
    sys.exit(main())
