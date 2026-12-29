# -*- coding: utf-8 -*-
"""
_cut_diff2.py — 从 _cut_proxy.py 的日志里切帧并逐帧对拍（原版 vs 重写版）

用法:
    python _cut_diff2.py [日志路径]

背景（2026-09-11 定案）:
    重写版 DS 的回包帧结构与原版不一致，导致 GS 放弃玩家世界初始化（进图无怪无 NPC）。
    本工具把代理日志里 ORIG-> / MIRROR-> 的字节流按 DEVS 0x38 帧切开，
    按 (head, sub) 归类，逐帧比对，输出差异清单。

帧结构（实测）:
    [0]      = 0x38        帧起始
    [1..4]   = u32 LE      整帧总长（含 10 字节头）
    [5]      = 0xF9        固定标记
    [6]      = sub
    [7]      = 0
    [8]      = head
    [9]      = 0 或其它
    [10..]   = payload
"""
import io
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_LOG = os.path.join(os.environ.get("TEMP", "."), "cutproxy_run.txt")

FRAME_START = 0x38
MARK = 0xF9
HEADER = 10


def split_frames(blob: bytes):
    """按声明长度顺序切帧。

    关键修法（2026-09-11）：不再"全局搜 0x38"。
    payload 里恰好含 0x38 时会误判帧起始（9152B 角色帧、255×0xFF 填充都会触发），
    产出 len=4177592320 之类假 bad-length。
    现在：
      - 首选按上一帧声明的长度顺序推进（流是连续的，这是常态）
      - 长度不合理时**只跳 1 字节**重同步，并把该片段记为 SUSPECT
      - 返回 (head, sub, total, raw, status)，status ∈ {ok, suspect, truncated}
    """
    out = []
    i = 0
    n = len(blob)
    while i < n:
        if blob[i] != FRAME_START:
            # 只跳 1 字节重同步，把跳过的片段记为 suspect
            j = i
            while j < n and blob[j] != FRAME_START:
                j += 1
            out.append((None, None, j - i, blob[i:j], "suspect-prefix"))
            i = j
            continue
        if i + HEADER > n:
            out.append((None, None, n - i, blob[i:], "truncated"))
            break
        total = int.from_bytes(blob[i + 1:i + 5], "little")
        sub = blob[i + 6]
        head = blob[i + 8]
        if total < HEADER or i + total > n:
            # 长度不可信：只跳 1 字节，继续找下一个真帧起始
            out.append((head, sub, total, blob[i:i + HEADER], "suspect-length"))
            i += 1
            continue
        out.append((head, sub, total, blob[i:i + total], "ok"))
        i += total
    return out


def parse_log(path: str):
    """返回 {'ORIG': [frame...], 'MIRROR': [frame...], 'GS': [bytes...]}"""
    res = {"ORIG": [], "MIRROR": [], "GS": [], "OTHER": []}
    with io.open(path, "r", encoding="utf-8", errors="ignore") as f:
        for line in f:
            m = re.match(r"^(GS->|ORIG->|MIRROR->)\s+(\d+)\s+([0-9a-fA-F]*)\s*$", line.strip())
            if not m:
                continue
            tag, _declared, hexs = m.group(1), int(m.group(2)), m.group(3)
            if not hexs:
                continue
            blob = bytes.fromhex(hexs)
            key = "GS" if tag == "GS->" else ("ORIG" if tag == "ORIG->" else "MIRROR")
            for fr in split_frames(blob):
                res[key].append(fr)
    return res


def sig(fr):
    head, sub, total, raw, status = fr
    if head is None:
        return "??/?? len=%d %s" % (total, status)
    return "0x%02X/0x%02X len=%d%s" % (head, sub, total, "" if status == "ok" else " [" + status + "]")


def digest(fr, width=48):
    """帧头 + payload 摘要：把 payload 按 4 字节一组转成可读数值"""
    head, sub, total, raw, status = fr
    if head is None or len(raw) < HEADER:
        return raw[:width].hex()
    payload = raw[HEADER:]
    vals = []
    for k in range(0, min(len(payload), 48), 4):
        chunk = payload[k:k + 4]
        if len(chunk) < 4:
            break
        v_le = int.from_bytes(chunk, "little")
        v_be = int.from_bytes(chunk, "big")
        vals.append("%d" % v_le if v_le < 100000000 else "0x%08X" % v_be)
    return ("len=%d | " % total) + " ".join(vals[:12])


def main():
    path = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_LOG
    if not os.path.exists(path):
        print("日志不存在: %s" % path)
        return 2

    data = parse_log(path)
    for k in ("GS", "ORIG", "MIRROR"):
        print("%-7s %d 帧" % (k, len(data[k])))
    print()

    def group(frames):
        g = {}
        for fr in frames:
            g.setdefault(sig(fr), []).append(fr)
        return g

    go, gm = group(data["ORIG"]), group(data["MIRROR"])

    # 把 suspect 帧单独列出，不混入正常统计
    def suspects(frames):
        return [f for f in frames if f[4] != "ok"]
    so, sm = suspects(data["ORIG"]), suspects(data["MIRROR"])
    if so or sm:
        print("=" * 100)
        print("⚠ SUSPECT 区（切帧时长度不可信 / 前缀无法识别，需人工核对，不计入下方判定）")
        print("=" * 100)
        for tag, arr in (("ORIG", so), ("MIRROR", sm)):
            for f in arr[:20]:
                head, sub, total, raw, status = f
                hs = "??/??" if head is None else "0x%02X/0x%02X" % (head, sub)
                print("  [%s] %s declared=%d actual=%d  %s  %s"
                      % (tag, hs, total, len(raw), status, raw[:24].hex()))
        print()

    keys = sorted(set(go) | set(gm))

    print("=" * 100)
    print("按 (head, sub, 长度) 归类对比")
    print("=" * 100)
    print("%-26s %-6s %-6s %s" % ("signature", "原版", "重写版", "判定"))
    print("-" * 100)
    for k in keys:
        a, b = len(go.get(k, [])), len(gm.get(k, []))
        if a and b:
            verdict = "OK(数量同)" if a == b else "数量差 %+d" % (b - a)
        elif a:
            verdict = "重写版缺失!"
        else:
            verdict = "重写版多发!"
        print("%-26s %-6d %-6d %s" % (k, a, b, verdict))

    print()
    print("=" * 100)
    print("同签名帧的 payload 逐字节比对")
    print("=" * 100)
    for k in keys:
        a, b = go.get(k), gm.get(k)
        if not a or not b:
            continue
        fa, fb = a[0], b[0]
        ra, rb = fa[3], fb[3]
        if ra == rb:
            print("[MATCH ] %s  两版完全一致 (%d 字节)" % (k, len(ra)))
            continue
        print("[DIFF  ] %s  原版 %d 字节 / 重写版 %d 字节" % (k, len(ra), len(rb)))
        print("         原版  : %s" % digest(fa))
        print("         重写版: %s" % digest(fb))
        # 找首个差异偏移
        n = min(len(ra), len(rb))
        for idx in range(n):
            if ra[idx] != rb[idx]:
                lo = max(0, idx - 6)
                print("         首个差异 @%d (0x%X):" % (idx, idx))
                print("           原版  : ...%s" % ra[lo:idx + 8].hex())
                print("           重写版: ...%s" % rb[lo:idx + 8].hex())
                break
        else:
            print("         前缀一致，长度不同：原版多 %d 字节 / 重写版多 %d 字节"
                  % (max(0, len(ra) - n), max(0, len(rb) - n)))
        print()

    return 0


if __name__ == "__main__":
    sys.exit(main())
