# -*- coding: utf-8 -*-
"""P2 跨侧对拍（2026-11-05）：同一输入 → 原版 55901 / 重写 55911 → 规范化后逐字节 diff。

口径（ROADMAP §4 / §10）：
  - **同输入**：同一套 `Scenario`（登录 → 选角 → 等首波 → 可选 N 步走路），两边脚本完全相同；
  - **不同时刻**：不并发（两侧 DS 同库，同号并发会互相污染）；
  - **规范化**：掩掉「位号 / 坐标 / 未知 gap / 不透明大帧」这些本来就该变的字节；
  - **判据**：只报**两侧各自内部恒定、但彼此不同**的字节位置 —— 那才是形状差异；
    内部就在变的字节（怪物/其他玩家引起）只计数，不报。

用法（仓库根执行）:
    python "Test Bot/ab_diff.py"                       # 两侧各跑一遍，比对进图首波
    python "Test Bot/ab_diff.py" --walk 3 --seconds 12  # 加 3 步走路后再比
产物: evidence/ab_diff_<日期>.json + logs/ab_<side>.jsonl
"""
import argparse
import collections
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import bot_session as bs  # noqa: E402
import config  # noqa: E402

#: 规范化掩码：head → [(start, end)]（半开区间，按整帧下标）。
#: 只掩「本来就该随会话变」的字节；0x12/0x13 的槽号在记录里，由 `_mask_records` 处理。
MASK = {
    0x3D: [(3, 5)],                # 移动广播：槽号（C1 帧：head 在 [2]，槽号在 [3][4]）
    0x37: [(9, 12)],               # 血量族里未证的 gap（原版每次连接都变）
}
#: 不参与逐字节比较的族（大帧/未解）：只比「有没有、几条」。
#: 0x55 已从本表移出 —— 它的 52B 重算帧现在是 settled，能进逐字节比较。
OPAQUE = {0xA0, 0x59, 0xA7, 0x32, 0x27, 0xEE, 0xFD, 0xF6, 0x6E, 0xD2}


def _mask_records(frame, head):
    """按记录结构掩槽号（0x12 记录 68B、0x13 记录 28B，记录从帧[5] 起 —— 仅 C2 形）。"""
    out = bytearray(frame)
    rec = {0x12: 68, 0x13: 28}.get(head)
    if not rec or frame[0] != 0xC2:
        return out
    i = 5
    while i + rec <= len(out):
        out[i] = 0          # 槽号高字节（含 bit7 标记）
        out[i + 1] = 0      # 槽号低字节
        i += rec
    return out


def mask_frame(frame):
    """返回规范化后的帧（槽号/gap 归零）。未知族原样返回。"""
    if not frame:
        return frame
    head = head_of(frame)
    if head is None:
        return bytearray(frame)
    out = _mask_records(frame, head)
    for a, b in MASK.get(head, ()):
        for i in range(a, min(b, len(out))):
            out[i] = 0
    return out


def capture(port, account=None, seconds=8.0, walk_steps=0, log_name=None, label=""):
    """跑一遍固定场景，返回 [(head, frame_bytes)]。"""
    s = bs.Session(config.GS_HOST, port, account, heartbeat=0,
                   log_name=log_name or f"ab_{label}.jsonl")
    frames = []
    try:
        s.ensure_open()
        for f in s.enter_frames:                      # 首波（open 里吃掉的）
            if f.get("raw"):
                frames.append(bytes.fromhex(f["raw"]))
        if walk_steps:                                # 同输入：固定方向、固定步数
            x, y = 137, 148
            for _ in range(walk_steps):
                s.send_raw(0xA2, bytes([x & 0xFF, y & 0xFF, (3 << 4) | 1, 3 << 4]))
                x += 1
                time.sleep(0.28)
        deadline = time.time() + seconds
        while time.time() < deadline:
            f = s.tick()
            if f and f.get("raw"):
                frames.append(bytes.fromhex(f["raw"]))
    finally:
        s.close()
    return frames


def head_of(fr):
    """帧头字节：C1 形在 [2]，C2/C4 形在 [3]。取不到返回 None。"""
    if len(fr) < 4:
        return None
    if fr[0] == 0xC1:
        return fr[2]
    if fr[0] in (0xC2, 0xC4):
        return fr[3]
    return None


def diff(a_frames, b_frames, label_a="original", label_b="rewrite"):
    """按 head 分组比较。返回结构化差异（只报两侧内部恒定但不同的字节）。"""
    def group(frames):
        g = collections.defaultdict(list)
        for fr in frames:
            head = head_of(fr)
            if head is None:
                continue
            g[head].append(fr)
        return g

    ga, gb = group(a_frames), group(b_frames)
    report = {"heads": {}, "only_in_a": [], "only_in_b": [],
              "counts": {label_a: {f"0x{h:02X}": len(v) for h, v in sorted(ga.items())},
                         label_b: {f"0x{h:02X}": len(v) for h, v in sorted(gb.items())}}}

    for head in sorted(set(ga) | set(gb)):
        key = f"0x{head:02X}"
        if head not in ga:
            report["only_in_b"].append(key)
            continue
        if head not in gb:
            report["only_in_a"].append(key)
            continue
        fa, fb = ga[head], gb[head]
        la = sorted({len(x) for x in fa})
        lb = sorted({len(x) for x in fb})
        entry = {"count": [len(fa), len(fb)], "lengths": [la, lb], "opaque": head in OPAQUE}
        if not entry["opaque"]:
            # 按「两侧都出现的长度」逐组比：长度集合不完全相同也能比共有部分
            common = sorted(set(la) & set(lb))
            by_len = {}
            for L in common:
                fa2 = [x for x in fa if len(x) == L]
                fb2 = [x for x in fb if len(x) == L]
                n = min(len(fa2), len(fb2))
                diffs = {}
                for off in range(L):
                    va = {mask_frame(fa2[i])[off] for i in range(n)}
                    vb = {mask_frame(fb2[i])[off] for i in range(n)}
                    if len(va) == 1 and len(vb) == 1:
                        a_v, b_v = next(iter(va)), next(iter(vb))
                        if a_v != b_v:
                            diffs[str(off)] = [a_v, b_v]
                by_len[L] = diffs
            entry["diffs_by_length"] = {str(L): v for L, v in by_len.items()}
            # 兼容字段：只有一个共有长度时直接给出该组的差异
            entry["stable_diffs"] = by_len[common[0]] if len(common) == 1 else {}
        report["heads"][key] = entry
    return report


def frames_from_log(path):
    """离线：从会话日志的 RX raw 取帧（不连服务器，用于回放已经采好的两侧日志）。"""
    out = []
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            line = line.strip()
            if not line:
                continue
            r = json.loads(line)
            if r.get("dir") == "RX" and r.get("raw"):
                out.append(bytes.fromhex(r["raw"]))
    return out


def main():
    ap = argparse.ArgumentParser(description="跨侧对拍：原版 vs 重写（同输入、规范化、只报稳定差异）")
    ap.add_argument("--a-port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--b-port", type=int, default=config.GS_PORT_REWRITE)
    ap.add_argument("--a-log", default=None, help="离线 A 侧日志（给了就不连服务器）")
    ap.add_argument("--b-log", default=None, help="离线 B 侧日志")
    ap.add_argument("--account", default=config.DEFAULT_ACCOUNT)
    ap.add_argument("--seconds", type=float, default=8.0)
    ap.add_argument("--walk", type=int, default=0, help="走路步数（两侧同值）")
    ap.add_argument("--cooldown", type=float, default=config.ACCEPT_COOLDOWN,
                    help="两轮之间冷却（原版 accept 按源 IP 有时间窗）")
    a = ap.parse_args()

    if a.a_log and a.b_log:
        fa, fb = frames_from_log(a.a_log), frames_from_log(a.b_log)
        print(f"[i] 离线: A={os.path.basename(a.a_log)}({len(fa)}) B={os.path.basename(a.b_log)}({len(fb)})")
    else:
        print(f"[i] A 侧 {a.a_port} …", flush=True)
        fa = capture(a.a_port, a.account, a.seconds, a.walk, "ab_original.jsonl", "original")
        print(f"    {len(fa)} 帧；冷却 {a.cooldown:.0f}s", flush=True)
        time.sleep(a.cooldown)
        print(f"[i] B 侧 {a.b_port} …", flush=True)
        fb = capture(a.b_port, a.account, a.seconds, a.walk, "ab_rewrite.jsonl", "rewrite")
        print(f"    {len(fb)} 帧", flush=True)

    rep = diff(fa, fb)
    rep.update({"when": time.strftime("%Y-%m-%dT%H:%M:%S%z"), "walk": a.walk,
                "seconds": a.seconds, "account": a.account,
                "ports": {"original": a.a_port, "rewrite": a.b_port},
                "method": "掩槽号/坐标/gap + 只报「两侧各自恒定且不同」的字节；opaque 族只比条数"})

    print("\n=== 只在原版出现 ===", rep["only_in_a"])
    print("=== 只在重写出现 ===", rep["only_in_b"])
    print("=== 逐族 ===")
    for head, e in rep["heads"].items():
        line = f"  {head}: 条数 {e['count'][0]}/{e['count'][1]}  长度 {e['lengths'][0]}/{e['lengths'][1]}"
        if e["opaque"]:
            line += "  [opaque]"
        else:
            bl = e.get("diffs_by_length") or {}
            hit = {L: d for L, d in bl.items() if d}
            if hit:
                parts = []
                for L, d in hit.items():
                    frag = ", ".join(f"[{k}] {v[0]:02X}≠{v[1]:02X}" for k, v in list(d.items())[:4])
                    parts.append(f"len{L}: {frag}")
                line += "  稳定差异 → " + " | ".join(parts)
            elif bl:
                line += "  共有长度形状一致"
            else:
                line += "  无共有长度"
        print(line)

    path = config.evidence_path("ab_diff_%s.json" % time.strftime("%Y%m%d"))
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(rep, fh, ensure_ascii=False, indent=1)
    print("\n[i] 落盘:", path)
    print(f"[!] 善后: {config.CLEANUP_SQL.format(account=a.account)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())