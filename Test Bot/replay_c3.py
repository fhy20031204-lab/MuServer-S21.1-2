# -*- coding: utf-8 -*-
"""重放真机抓到的 C3 帧，验证 0x42 是不是攻击入口。

真帧（cap_s2，解密后）：42 ba d8 fb c5 a3 / bf dd fe ... / bc de fd ...
其中后 2 字节 c5 a3 恒定，前 3 字节每次变。

流程：登录 → 出城 → 找怪 → 快照 → 发 C3 帧 → 看回帧与对象变化。
用法（仓库根执行）:
    python "Test Bot/replay_c3.py" [--payload 42bad8fbc5a3] [--ctr 3] [--casts 3]
环境变量: MU_GS_PID / MU_GS_HOST
"""
import argparse, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import walk_probe as w  # noqa: E402
import mu_client_bot as bot  # noqa: E402

HWID = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"
REAL_FRAMES = ["42bad8fbc5a3", "42bfddfec5a3", "42bcdefdc5a3"]
SCAN_LO, SCAN_HI = 0x00, 0x300


def login(host, acc, pwd, char):
    gc = bot.GsClient(host, 55901)
    gc.read_frame(3)
    gc.login(acc, pwd, HWID)
    gc.select_char(char)
    gc.drain(4.0)
    return gc


def walk_steps(gc, p, ptr, direction, n):
    moved = 0
    for _ in range(n):
        x, y = p.u16(ptr + 386), p.u16(ptr + 388)
        body = bytes([x & 0xFF, y & 0xFF, ((direction & 7) << 4) | 1, (direction & 7) << 4])
        gc.send_plain(bytes([0xC1, 3 + len(body), 0xA2]) + body)
        gc.drain(0.22, on_frame=lambda f: None)
        time.sleep(0.1)
        if (p.u16(ptr + 386), p.u16(ptr + 388)) != (x, y):
            moved += 1
    return moved


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--account", default="robot")
    ap.add_argument("--password", default="1111")
    ap.add_argument("--char", default="bot1")
    ap.add_argument("--payload", default=None, help="hex，缺省轮流用三条真帧")
    ap.add_argument("--ctr", type=int, default=3)
    ap.add_argument("--casts", type=int, default=3)
    ap.add_argument("--walk", type=int, default=16)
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
        x0, y0 = p.u16(ptr + 386), p.u16(ptr + 388)
        print(f"[i] {a.char} slot={slot} pos=({x0},{y0}) hp={p.u16(ptr+0x138)}")
        if y0 < 145:
            mv = walk_steps(gc, p, ptr, 5, a.walk)
            print(f"[i] walked {mv} -> ({p.u16(ptr+386)},{p.u16(ptr+388)})")

        me_x, me_y = p.u16(ptr + 386), p.u16(ptr + 388)
        best = None
        for s in range(0, 20000):
            q = p.u64(w.GOBJ_BASE + s * 8)
            if not q or p.u32(q + 24) != 3 or p.u16(q + 128) != 2:
                continue
            tx, ty = p.u16(q + 352), p.u16(q + 354)
            d = ((tx - me_x) ** 2 + (ty - me_y) ** 2) ** 0.5
            if best is None or d < best[0]:
                best = (d, s, q, tx, ty)
        if not best:
            print("[x] no mob"); return 3
        d, tslot, tq, tx, ty = best
        name = (p.read(tq + 142, 16) or b"").split(b"\x00")[0]
        print(f"[i] target slot={tslot} ({tx},{ty}) d={d:.1f} {name}")
        base = p.read(tq + SCAN_LO, SCAN_HI - SCAN_LO)

        payloads = [a.payload] if a.payload else REAL_FRAMES
        for i in range(a.casts):
            hexs = payloads[i % len(payloads)]
            raw = bytes.fromhex(hexs)
            wire = bot.envelope_encode(raw, (a.ctr + i) & 0xFF)
            got = []
            gc.send_plain(wire)
            gc.drain(1.5, on_frame=lambda f: got.append(f.hex(" ")))
            cur = p.read(tq + SCAN_LO, SCAN_HI - SCAN_LO)
            diff = []
            if base and cur:
                for k in range(min(len(base), len(cur))):
                    if base[k] != cur[k]:
                        diff.append(f"+{hex(SCAN_LO+k)}:{base[k]:02x}->{cur[k]:02x}")
            print(f"[cast {i}] payload={hexs} ctr={a.ctr+i} wire={wire.hex(' ')}")
            print(f"          rx={got}")
            print(f"          objdiff({len(diff)}): {' '.join(diff[:10])}")
            time.sleep(0.45)
        return 0
    finally:
        if gc:
            gc.close()
        p.close()


if __name__ == "__main__":
    sys.exit(main())
