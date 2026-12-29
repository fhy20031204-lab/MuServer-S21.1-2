# -*- coding: utf-8 -*-
"""双 bot 交叉验证：A 走一步，B 用 wire 看它走（2026-11-05）。

为什么要它：
  - 单客户端看不到**自己**的移动广播（`0x3D` 只发给视野内他人）⇒ 走动是否被服务端接受，
    以前只能靠读内存；
  - 有了 L2（`downlink` + `world`），**另一个 bot 就能当纯 wire 观测者**：
    它的 `WorldModel` 里应该出现 A 的槽位，且坐标随 A 的每一步更新。

流程：
  1) A（walker）登录 → 记内存坐标；
  2) B（watcher）登录 → 回放首波进模型；
  3) 若两人相距 > `near`，由 B 朝 A 贪心走若干步（每步用内存校验是否真位移）；
  4) A 走 `--steps` 步（方向可由内存判活），每步后 B 收 1.5s 帧；
  5) 判据：B 的 wire 模型里 A 的坐标 == A 的内存坐标（逐步比对）。

用法（仓库根执行）:
    python "Test Bot/dual_walk_check.py" --pid 30572 --steps 3
产物: evidence/dual_walk_check_<日期>.json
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
import mapdata  # noqa: E402
import world as wm  # noqa: E402

DELTA = {0: (-1, -1), 1: (0, -1), 2: (1, -1), 3: (1, 0), 4: (1, 1), 5: (0, 1), 6: (-1, 1), 7: (-1, 0)}
#: (dx,dy) → 方向号（寻路器给的是坐标增量，发帧要方向号）
DIR_OF_DELTA = {v: k for k, v in DELTA.items()}


def obj_pos(s, name):
    """按名字从内存取坐标（标定用）。"""
    import walk_probe as w
    p = w.Proc(config.GS_PID)
    try:
        slot, ptr, st = w.find_obj(p, name, want_state=3)
        if not ptr:
            return None
        return (p.u16(ptr + config.OBJ["x"]), p.u16(ptr + config.OBJ["y"]), slot)
    finally:
        p.close()


def walk(s, name, direction):
    """走一格并回读真值。"""
    before = obj_pos(s, name)
    if not before:
        return None
    x, y = before[0], before[1]
    s.send_raw(0xA2, bytes([x & 0xFF, y & 0xFF, ((direction & 7) << 4) | 1, (direction & 7) << 4]))
    time.sleep(0.4)
    after = obj_pos(s, name)
    return {"from": [x, y], "to": list(after[:2]) if after else None,
            "moved": bool(after) and after[:2] != (x, y)}


def pump(session, world, seconds):
    """收 seconds 秒的帧并喂模型。"""
    t = time.time()
    while time.time() - t < seconds:
        f = session.tick()
        if f and f.get("raw"):
            world.apply(dl.decode_frame(bytes.fromhex(f["raw"])))


def approach(mover, mover_name, target_pos, near=10, limit=60, map_no=0):
    """按地形表 BFS 寻路靠近 target；每步用内存复核是否真位移。返回实际步数。"""
    md = mapdata.MapData()
    t = md.load(map_no)
    steps = 0
    while steps < limit:
        pos = obj_pos(mover, mover_name)
        if not pos or not target_pos:
            break
        if max(abs(pos[0] - target_pos[0]), abs(pos[1] - target_pos[1])) <= near:
            break
        path = t.path((pos[0], pos[1]), (target_pos[0], target_pos[1])) if t else []
        if len(path) < 2:
            break
        dx, dy = path[1][0] - pos[0], path[1][1] - pos[1]
        d = DIR_OF_DELTA.get((dx, dy))
        if d is None:
            break
        r = walk(mover, mover_name, d)
        steps += 1
        if not r or not r["moved"]:
            # 地形说能走但服务端拒绝了（NPC 占位/动态占用）——再试相邻方向一次就放弃这一段
            alt = [dd for dd in t.dirs_walkable(pos[0], pos[1]) if dd != d] if t else []
            if not alt:
                break
            r2 = walk(mover, mover_name, alt[0])
            if not r2 or not r2["moved"]:
                break
    return steps


def main():
    ap = argparse.ArgumentParser(description="双 bot：A 走，B 用 wire 看")
    ap.add_argument("--host", default=config.GS_HOST)
    ap.add_argument("--port", type=int, default=config.GS_PORT_ORIGINAL)
    ap.add_argument("--walker", default="robot")
    ap.add_argument("--watcher", default="1111")
    ap.add_argument("--steps", type=int, default=3)
    ap.add_argument("--dir", type=int, default=0, help="A 的走动方向（0..7，0=NW）")
    ap.add_argument("--near", type=int, default=10)
    ap.add_argument("--approach", choices=["a", "b", "none"], default="a",
                    help="谁负责靠近：a=走者靠近观察者（缺省）、b=观察者靠近走者")
    a = ap.parse_args()

    wa, wb = bs.Session(a.host, a.port, a.walker, heartbeat=20, log_name="dual_walk_a.jsonl"), None
    samples = []
    try:
        wa.ensure_open()
        print(f"[i] A={wa.char} 进图 {obj_pos(wa, wa.char)}")
        time.sleep(1.5)
        wb = bs.Session(a.host, a.port, a.watcher, heartbeat=20, log_name="dual_walk_b.jsonl")
        model = wm.WorldModel(wb.char)
        wb.ensure_open()
        for f in wb.enter_frames:
            if f.get("raw"):
                model.apply(dl.decode_frame(bytes.fromhex(f["raw"])))
        print(f"[i] B={wb.char} 进图 {obj_pos(wb, wb.char)}  模型里 {len(model.actors)} 个对象")

        if a.approach == "a":
            pos_b = obj_pos(wb, wb.char)
            used = approach(wa, wa.char, pos_b[:2], near=a.near)
            print(f"[i] A 靠近用了 {used} 步 → {obj_pos(wa, wa.char)}")
        elif a.approach == "b":
            pos_a = obj_pos(wa, wa.char)
            used = approach(wb, wb.char, pos_a[:2], near=a.near)
            print(f"[i] B 靠近用了 {used} 步 → {obj_pos(wb, wb.char)}")
        pump(wb, model, 1.5)

        for i in range(a.steps):
            r = walk(wa, wa.char, a.dir)
            pump(wb, model, 1.2)
            truth = obj_pos(wa, wa.char)
            # ★ 按**槽位**取，不按名字：0x14 移出视野后模型里只剩槽位，名字是 0x12 才补上的
            seen = None
            if truth:
                act = model.actors.get(truth[2])
                if act is not None:
                    seen = {"slot": act.slot, "x": act.x, "y": act.y, "name": act.name, "kind": act.kind}
            ok = bool(seen and truth and (seen["x"], seen["y"]) == (truth[0], truth[1]))
            samples.append({"step": i, "walk": r, "watcher_saw": seen,
                            "walker_mem": list(truth[:2]) if truth else None,
                            "slot": truth[2] if truth else None, "match": ok})
            print(f"   step {i}: 走 {r} | B 看到 {seen} | A 内存 {truth} | match={ok}", flush=True)

    finally:
        if wb:
            wb.close()
        wa.close()

    matched = [s for s in samples if s["match"]]
    out = {"probe": "双 bot：A 走一步、B 用 wire 世界模型观测", "when": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
           "walker": a.walker, "watcher": a.watcher, "dir": a.dir, "steps": a.steps,
           "samples": samples,
           "verdict": {"steps": len(samples), "match": len(matched),
                       "all_match": len(samples) > 0 and len(matched) == len(samples)}}
    path = config.evidence_path("dual_walk_check_%s.json" % time.strftime("%Y%m%d"))
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(out, fh, ensure_ascii=False, indent=1)
    print("[i] 结论:", json.dumps(out["verdict"], ensure_ascii=False))
    print("[i] 落盘:", path)
    print(f"[!] 善后: {config.CLEANUP_SQL.format(account='robot')} / amon 同表")
    return 0 if out["verdict"]["all_match"] else 1


if __name__ == "__main__":
    sys.exit(main())