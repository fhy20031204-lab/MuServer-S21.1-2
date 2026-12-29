# -*- coding: utf-8 -*-
"""验证「安全区不能攻击」：把角色走出城，再发技能帧。

走路用 C1 07 A2 <x> <y> <dir<<4|1> <dir<<4>（方向 5 = 南）。
每步读 obj+386/388 确认位移，出城后发技能，看是否有回帧。
"""
import argparse, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import walk_probe as w  # noqa: E402
import mu_client_bot as bot  # noqa: E402

HWID = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"
DIRS = {0: (-1, -1), 1: (0, -1), 2: (1, -1), 3: (1, 0), 4: (1, 1), 5: (0, 1), 6: (-1, 1), 7: (-1, 0)}


def login(host, acc, pwd, char):
    gc = bot.GsClient(host, 55901)
    gc.read_frame(3)
    gc.login(acc, pwd, HWID)
    gc.select_char(char)
    gc.drain(4.0)
    return gc


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--account", default="robot")
    ap.add_argument("--password", default="1111")
    ap.add_argument("--char", default="bot1")
    ap.add_argument("--dir", type=int, default=5, help="0..7，缺省南下")
    ap.add_argument("--steps", type=int, default=30)
    ap.add_argument("--skill", type=int, default=45)
    a = ap.parse_args()

    pid = int(os.environ.get("MU_GS_PID", "34504"))
    host = os.environ.get("MU_GS_HOST", "127.0.0.1")
    p = w.Proc(pid)
    gc = None
    try:
        gc = login(host, a.account, a.password, a.char)
        time.sleep(1.0)
        slot, ptr, st = w.find_obj(p, a.char, want_state=3)
        if not ptr:
            print("[x] no obj"); return 2
        dx, dy = DIRS[a.dir]
        print(f"[i] start slot={slot} pos=({p.u16(ptr+386)},{p.u16(ptr+388)}) dir={a.dir}")

        moved = 0
        for i in range(a.steps):
            x, y = p.u16(ptr + 386), p.u16(ptr + 388)
            body = bytes([x & 0xFF, y & 0xFF, ((a.dir & 7) << 4) | 1, (a.dir & 7) << 4])
            gc.send_plain(bytes([0xC1, 3 + len(body), 0xA2]) + body)
            gc.drain(0.25, on_frame=lambda f: None)
            time.sleep(0.12)
            nx, ny = p.u16(ptr + 386), p.u16(ptr + 388)
            if (nx, ny) != (x, y):
                moved += 1
            if i % 5 == 0 or (nx, ny) != (x, y) and i > a.steps - 4:
                print(f"   step {i}: ({x},{y}) -> ({nx},{ny})")
            if moved >= a.steps:
                break

        fx, fy = p.u16(ptr + 386), p.u16(ptr + 388)
        print(f"[i] final pos=({fx},{fy}) moved={moved}")

        # 附近怪
        cands = []
        for s in range(0, 20000):
            q = p.u64(w.GOBJ_BASE + s * 8)
            if not q or p.u32(q + 24) != 3 or p.u16(q + 128) != 2:
                continue
            tx, ty = p.u16(q + 352), p.u16(q + 354)
            cands.append((((tx - fx) ** 2 + (ty - fy) ** 2) ** 0.5, s))
        cands.sort()
        if not cands:
            print("[x] no mob"); return 3
        d, tslot = cands[0]
        print(f"[i] nearest mob slot={tslot} d={d:.1f}")

        gc.drain(0.6, on_frame=lambda f: None)
        body = bytes([(tslot >> 8) & 0xFF, (a.skill >> 8) & 0xFF, tslot & 0xFF, a.skill & 0xFF])
        fr = bytes([0xC1, 3 + len(body), 0x32]) + body
        got = []
        gc.send_plain(fr)
        print("[tx]", fr.hex(" "))
        gc.drain(2.5, on_frame=lambda f: got.append(f.hex(" ")))
        print("[rx]", got)
        return 0
    finally:
        if gc:
            gc.close()
        p.close()


if __name__ == "__main__":
    sys.exit(main())
