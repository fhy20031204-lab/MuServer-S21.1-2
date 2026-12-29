# -*- coding: utf-8 -*-
"""视野半径实测（2026-11-05）：A 逐步走开，B 用 wire 判「什么时候看不见了」。

为什么必须实测：重写侧 `Viewport.Range = 15`（切比雪夫 ≤ 15，来自 `gObjViewportListCreate` 的 n15），
但上一轮双 bot 观测到 **Δy = 13 就收到 `0x14` 移除** —— 13 ≤ 15 本应可见。两种可能：
  ① 实际判据不是切比雪夫（例如纵向更紧）；② 当时 B 的真实位置与 DB 不一致。
本探针两边都用内存读**真值坐标**，逐步记录 (|dx|, |dy|, 可见否)，把这个缺口钉死。

流程：
  1) A、B 各自登录；A 用地形表 BFS 走到 B 附近（`--near 3`）；
  2) 依次沿 `--dirs` 给的每个方向，A 走一步 → B 收帧 → 查 A 的槽位是否还在 B 的模型里；
  3) 一旦不可见，立刻按反方向走回可见，再换下一个方向；
  4) 输出每个方向的可见/不可见边界（含真实 |dx|/|dy|）。

用法（仓库根执行）:
    python "Test Bot/viewport_range_probe.py" --dirs 3,5,7,1 --max 20
产物: evidence/viewport_range_<日期>.json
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
import dual_walk_check as dwc  # noqa: E402
import world as wm  # noqa: E402

OPP = {0: 4, 1: 5, 2: 6, 3: 7, 4: 0, 5: 1, 6: 2, 7: 3}


def visible(model, slot):
    a = model.actors.get(slot)
    return (a.x, a.y) if a else None


def main():
    ap = argparse.ArgumentParser(description="视野半径实测：A 走开、B 用 wire 判可见性")
    ap.add_argument("--host", default=config.GS_HOST)
    ap.add_argument("--port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--walker", default="robot")
    ap.add_argument("--watcher", default="1111")
    ap.add_argument("--dirs", default="3,5,7,1")
    ap.add_argument("--max", type=int, default=20)
    ap.add_argument("--near", type=int, default=3)
    ap.add_argument("--settle", type=float, default=1.1)
    ap.add_argument("--target", default=None, help="A 的起始站位（x,y）；缺省=贴近 B")
    ap.add_argument("--b-target", default=None, help="把 B（观察者）先走到这个点（开阔地测 dx 用）")
    ap.add_argument("--a-offset", default="0,0", help="A 相对 B 的偏移（dx,dy），例如 5,0")
    a = ap.parse_args()

    wa = bs.Session(a.host, a.port, a.walker, heartbeat=20, log_name="vpr_a.jsonl")
    wb = None
    table = []
    try:
        wa.ensure_open()
        time.sleep(1.5)
        wb = bs.Session(a.host, a.port, a.watcher, heartbeat=20, log_name="vpr_b.jsonl")
        model = wm.WorldModel(wb.char)
        wb.ensure_open()
        for f in wb.enter_frames:
            if f.get("raw"):
                model.apply(dl.decode_frame(bytes.fromhex(f["raw"])))

        pos_b = dwc.obj_pos(wb, wb.char)
        if a.b_target:                     # 先把观察者挪到开阔地
            bx, by = [int(v) for v in a.b_target.split(",")]
            nb = dwc.approach(wb, wb.char, (bx, by), near=0, limit=90)
            dwc.pump(wb, model, 0.8)
            pos_b = dwc.obj_pos(wb, wb.char)
            print(f"[i] B 移到 {pos_b[:2]}（{nb} 步）")

        offx, offy = [int(v) for v in a.a_offset.split(",")]
        if a.target:
            tx, ty = [int(v) for v in a.target.split(",")]
        else:
            tx, ty = pos_b[0] + offx, pos_b[1] + offy
        used = dwc.approach(wa, wa.char, (tx, ty), near=1 if (a.target or offx or offy) else a.near, limit=90)
        dwc.pump(wb, model, 1.5)
        pos_a = dwc.obj_pos(wa, wa.char)
        print(f"[i] A→{pos_a[:2]}（{used} 步）  B→{pos_b[:2]}  可见={visible(model, pos_a[2])}")

        for d in [int(x) for x in a.dirs.split(",")]:
            back = []
            for i in range(a.max):
                r = dwc.walk(wa, wa.char, d)
                if not r or not r["moved"]:
                    table.append({"dir": d, "step": i, "stuck": True})
                    break
                dwc.pump(wb, model, a.settle)
                pa = dwc.obj_pos(wa, wa.char)
                pb = dwc.obj_pos(wb, wb.char)
                if not pa or not pb:
                    break
                dx, dy = abs(pa[0] - pb[0]), abs(pa[1] - pb[1])
                seen = visible(model, pa[2])
                row = {"dir": d, "step": i, "a": list(pa[:2]), "b": list(pb[:2]),
                       "dx": dx, "dy": dy, "cheb": max(dx, dy), "visible": bool(seen),
                       "wire_pos": list(seen) if seen else None}
                table.append(row)
                print(f"   dir{d} step{i}: A{pa[:2]} B{pb[:2]} |dx|={dx} |dy|={dy} 可见={bool(seen)}", flush=True)
                back.append(d)
                if not seen:
                    break
            # 走回去（走到恢复可见为止，最多同样步数）
            for _ in range(len(back) + 1):
                dwc.walk(wa, wa.char, OPP[d])
                dwc.pump(wb, model, 0.7)
    finally:
        if wb:
            wb.close()
        wa.close()

    # 结论：每个方向「最后可见的 cheb / 第一次不可见的 cheb」
    verdict = {}
    for d in [int(x) for x in a.dirs.split(",")]:
        rows = [r for r in table if r.get("dir") == d and "cheb" in r]
        if not rows:
            verdict[str(d)] = {"note": "该方向未走通/未采到"}
            continue
        vis = [r["cheb"] for r in rows if r["visible"]]
        inv = [r["cheb"] for r in rows if not r["visible"]]
        verdict[str(d)] = {"max_visible_cheb": max(vis) if vis else None,
                           "max_visible_xy": ([max(r["dx"] for r in rows if r["visible"]),
                                               max(r["dy"] for r in rows if r["visible"])]
                                              if vis else None),
                           "first_invisible_cheb": min(inv) if inv else None,
                           "first_invisible_xy": ([r["dx"] for r in rows if not r["visible"]][0],
                                                  [r["dy"] for r in rows if not r["visible"]][0])
                           if inv else None}
    out = {"probe": "视野半径实测（A 走开、B 用 wire 判可见）",
           "when": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
           "walker": a.walker, "watcher": a.watcher, "dirs": a.dirs, "max_steps": a.max,
           "rows": table, "verdict": verdict,
           "reference": "重写 Viewport.Range = 15（切比雪夫 ≤ 15，源自 gObjViewportListCreate 的 n15）"}
    path = config.evidence_path("viewport_range_%s.json" % time.strftime("%Y%m%d"))
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(out, fh, ensure_ascii=False, indent=1)
    print("[i] 结论:", json.dumps(verdict, ensure_ascii=False))
    print("[i] 落盘:", path)
    print(f"[!] 善后: {config.CLEANUP_SQL.format(account='robot')} / amon 同表")
    return 0


if __name__ == "__main__":
    sys.exit(main())