# -*- coding: utf-8 -*-
"""站怪物区静观采集器（2026-11-05）。

⚠ 命名历史：本脚本原为「0x14 伤害族取证」，但 `0x14` 已被订正为**对象移除**
   （重写 `Viewport.BuildRemovalFrame` 双锚；见 ROADMAP §16）。现在它的用途是
   「把 bot 摆到怪物区、静观一段时间、把 0x14 与场上槽位对齐」——
   若将来要找真伤害帧，先改这里的 `ev.head == 0x14` 条件，别改协议逻辑。

用法（仓库根执行）:
    python "Test Bot/damage_watch.py" --pid 30572 --walk 12 --seconds 120
产物: evidence/damage_watch_<日期>.json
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


def walk_south(s, steps):
    """向南走 steps 步：坐标从内存通道取（只用来对准格子，不参与语义推断）。"""
    moved = 0
    for _ in range(steps):
        pos = s.pos()
        if not pos:
            break
        x, y = pos[0], pos[1]
        s.send_raw(0xA2, bytes([x & 0xFF, y & 0xFF, (5 << 4) | 1, 5 << 4]))
        time.sleep(0.32)
        after = s.pos()
        if after and after[1] != y:
            moved += 1
    return moved


def main():
    ap = argparse.ArgumentParser(description="0x14 伤害族取证：站怪物区静观，采 0x14 并对齐槽号")
    ap.add_argument("--host", default=config.GS_HOST)
    ap.add_argument("--port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--account", default=config.DEFAULT_ACCOUNT)
    ap.add_argument("--pid", type=int, default=config.GS_PID)
    ap.add_argument("--walk", type=int, default=12)
    ap.add_argument("--seconds", type=float, default=120.0)
    a = ap.parse_args()

    s = bs.Session(a.host, a.port, a.account, heartbeat=20, log_name="damage_watch.jsonl")
    s.attach_mem(a.pid)
    me = s.char
    w = wm.WorldModel(me)
    hits, life_tl = [], []
    try:
        info = s.ensure_open()
        print(f"[i] 进图 burst={info['burst']}")
        for f in s.enter_frames:
            if f.get("raw"):
                w.apply(dl.decode_frame(bytes.fromhex(f["raw"])))
        print(f"[i] 起点 {s.pos()}  场上对象 {len(w.actors)} 个")

        moved = walk_south(s, a.walk)
        print(f"[i] 南行 {moved}/{a.walk} 步 → {s.pos()}")

        t0 = time.time()
        while time.time() - t0 < a.seconds:
            f = s.tick()
            if not (f and f.get("raw")):
                continue
            raw = bytes.fromhex(f["raw"])
            ev = dl.decode_frame(raw)
            w.apply(ev)
            if ev.head == 0x37 and w.life is not None:
                life_tl.append({"t": round(time.time() - t0, 1), "life": w.life, "shield": w.shield})
            if ev.head == 0x14:
                hits.append({"t": round(time.time() - t0, 1), "raw": raw.hex(" "),
                             "b3": raw[3] if len(raw) > 3 else None,
                             "u16be_4_5": (raw[4] << 8) | raw[5] if len(raw) > 5 else None,
                             "known_slots": sorted(w.actors.keys()),
                             "me_slot": w.me.slot if w.me else None,
                             "life": w.life})
                print(f"[0x14] t={hits[-1]['t']:>6}s {raw.hex(' ')}  u16be={hits[-1]['u16be_4_5']} "
                      f"life={w.life}", flush=True)
    finally:
        s.close()

    verdict = {
        "hits": len(hits),
        "slot_match": sum(1 for h in hits if h["u16be_4_5"] in h["known_slots"]),
        "me_slot_match": sum(1 for h in hits if h["u16be_4_5"] == h["me_slot"]),
        "life_changed": [{"t": x["t"], "life": x["life"]} for x in life_tl
                         if x["life"] != life_tl[0]["life"]] if life_tl else [],
    }
    out = {"probe": "0x14 伤害族取证", "when": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
           "endpoint": f"{a.host}:{a.port}", "walk": a.walk, "seconds": a.seconds,
           "hits": hits, "life_timeline_samples": len(life_tl), "verdict": verdict,
           "note": "u16be_4_5 = 帧[4..5] 大端；若命中场上槽位 ⇒ 该字段是「受害者槽号」，否则语义另找"}
    path = config.evidence_path("damage_watch_%s.json" % time.strftime("%Y%m%d"))
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(out, fh, ensure_ascii=False, indent=1)
    print("[i] 结论:", json.dumps(verdict, ensure_ascii=False))
    print("[i] 落盘:", path)
    print(f"[!] 善后: {config.CLEANUP_SQL.format(account=s.account)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())