# -*- coding: utf-8 -*-
"""世界模型 × 内存通道交叉验收（P1 验收 #4，2026-11-05）。

判据：**同一条会话里**，wire 推出的自身坐标 / 生命值，与内存读到的值逐个一致。
内存在这里只是**标定器**（ROADMAP §4）：一致 ⇒ wire 解析可信；不一致 ⇒ 谁错要查哪边。

用法（仓库根执行）:
    python "Test Bot/world_check.py" --seconds 45 --pid 30572 --me bot1
产物: evidence/world_check_<日期>.json
"""
import argparse
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import bot_session as bs  # noqa: E402
import config  # noqa: E402
import downlink as dl  # noqa: E402
import world as wm  # noqa: E402


def main():
    ap = argparse.ArgumentParser(description="wire 世界模型 vs 原版内存：坐标/血量交叉验收")
    ap.add_argument("--host", default=config.GS_HOST)
    ap.add_argument("--port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--account", default=config.DEFAULT_ACCOUNT)
    ap.add_argument("--me", default=None, help="角色名（缺省 = 账号表里的角色）")
    ap.add_argument("--seconds", type=float, default=45.0)
    ap.add_argument("--pid", type=int, default=config.GS_PID)
    ap.add_argument("--interval", type=float, default=5.0, help="每隔多少秒对比一次")
    a = ap.parse_args()

    s = bs.Session(a.host, a.port, a.account, heartbeat=20, log_name="world_check.jsonl")
    me_name = a.me or s.char
    w = wm.WorldModel(me_name)
    s.attach_mem(a.pid)

    samples = []
    stats = {"frames": 0, "applied": 0}
    try:
        info = s.ensure_open()
        print(f"[i] 进图: burst={info['burst']} 帧")
        # ★ 首波是在 open() 里被吃掉的：必须回放，否则这里永远看不到 0x12/0x13/0x37
        for f in s.enter_frames:
            if f.get("raw"):
                stats["frames"] += 1
                if w.apply(dl.decode_frame(bytes.fromhex(f["raw"]))):
                    stats["applied"] += 1
        print(f"[i] 首波回放: frames={stats['frames']} applied={stats['applied']} me={w.me}")
        deadline = time.time() + a.seconds
        next_check = time.time() + 2.0
        while time.time() < deadline:
            f = s.tick()
            if f and f.get("raw"):
                stats["frames"] += 1
                if w.apply(dl.decode_frame(bytes.fromhex(f["raw"]))):
                    stats["applied"] += 1
            if time.time() >= next_check:
                mem = s.pos()
                smp = {"t": round(time.time() - (deadline - a.seconds), 1),
                       "wire_me": {"slot": w.me.slot, "x": w.me.x, "y": w.me.y} if w.me else None,
                       "mem_me": {"slot": mem[2], "x": mem[0], "y": mem[1], "state": mem[3]} if mem else None,
                       "wire_vitals": {"life": w.life, "shield": w.shield, "mana": w.mana}}
                same = (smp["wire_me"] and smp["mem_me"]
                        and (smp["wire_me"]["x"], smp["wire_me"]["y"]) == (smp["mem_me"]["x"], smp["mem_me"]["y"])
                        and smp["wire_me"]["slot"] == smp["mem_me"]["slot"])
                smp["pos_match"] = bool(same)
                samples.append(smp)
                print(f"[t={smp['t']:>5}s] wire={smp['wire_me']} mem={smp['mem_me']} "
                      f"vitals={smp['wire_vitals']} match={smp['pos_match']}", flush=True)
                next_check += a.interval
    finally:
        s.close()

    matched = [x for x in samples if x.get("pos_match")]
    out = {"probe": "world_check：wire 世界模型 × 内存交叉验收",
           "when": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
           "endpoint": f"{a.host}:{a.port}", "me": me_name, "pid": a.pid,
           "frames": stats["frames"], "applied": stats["applied"],
           "samples": samples,
           "verdict": {"samples": len(samples), "pos_match": len(matched),
                       "all_match": len(samples) > 0 and len(matched) == len(samples)}}
    print("[i] 结论:", json.dumps(out["verdict"], ensure_ascii=False))
    path = config.evidence_path("world_check_%s.json" % time.strftime("%Y%m%d"))
    with open(path, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    print("[i] 落盘:", path)
    print(f"[!] 善后: {config.CLEANUP_SQL.format(account=s.account)}")
    return 0 if out["verdict"]["all_match"] else 1


if __name__ == "__main__":
    sys.exit(main())