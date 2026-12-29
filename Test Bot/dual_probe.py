# -*- coding: utf-8 -*-
"""双开验证：bot1 打怪，amon 当观察者看广播。

关键：单客户端看不到自己的广播（obj+1120 只装他人），所以"执行了"和"被拒了"
在单开下无法区分。双开后 bot2 收到 C1 09 C5 / C1 07 4C 之类即为执行成功。

用法（仓库根执行）:
    python "Test Bot/dual_probe.py" [--skill 45]
环境变量:
    MU_GS_PID / MU_GS_HOST / MU_ATTACKER_CHAR / MU_WATCHER_CHAR
"""
import argparse, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import walk_probe as w  # noqa: E402
import gate_shortcut_probe as g  # noqa: E402
import mu_client_bot as bot  # noqa: E402

HWID = g.HWID
SEL = 0x2D   # 技能 45


def login(host, port, acc, pwd, char):
    gc = bot.GsClient(host, port)
    gc.read_frame(3)
    gc.login(acc, pwd, HWID)
    gc.select_char(char)
    gc.drain(4.0)
    return gc


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--skill", type=int, default=45)
    ap.add_argument("--attacker", default=os.environ.get("MU_ATTACKER_CHAR", "bot1"))
    ap.add_argument("--watch-acc", default="1111")
    ap.add_argument("--watch-pwd", default="1111")
    ap.add_argument("--watcher", default=os.environ.get("MU_WATCHER_CHAR", "amon"))
    a = ap.parse_args()

    host = g.GS_HOST
    p = g.RW(g.PID)
    ga = gb = None
    try:
        print(f"[i] host={host} pid={g.PID}")
        ga = login(host, 55901, "robot", "1111", a.attacker)
        print(f"[i] attacker {a.attacker} logged in")
        time.sleep(1.0)
        gb = login(host, 55901, a.watch_acc, a.watch_pwd, a.watcher)
        print(f"[i] watcher {a.watcher} logged in")
        time.sleep(1.5)

        sa, pa, sta = w.find_obj(p, a.attacker, want_state=3)
        sb, pb, stb = w.find_obj(p, a.watcher, want_state=3)
        if not pa or not pb:
            print(f"[x] attacker={pa and hex(pa)} watcher={pb and hex(pb)}")
            return 2
        ax, ay = p.u16(pa + 386), p.u16(pa + 388)
        bx, by = p.u16(pb + 386), p.u16(pb + 388)
        print(f"[i] A slot={sa} ({ax},{ay})  B slot={sb} ({bx},{by})  d={((ax-bx)**2+(ay-by)**2)**0.5:.1f}")

        # 视口互见
        for who, ptr, other in (("A->B", pa, sb), ("B->A", pb, sa)):
            tab = p.u64(ptr + 1120)
            seen = False
            if tab:
                for i in range(75):
                    ent = p.read(tab + 6 * i, 6)
                    if not ent:
                        break
                    if ent[1] in (1, 6) and (ent[0] | ((ent[2] or 0) << 8)) == other:
                        seen = True
                        break
            print(f"   viewport {who}: seen={seen}")

        # 短路门
        r1020, r1028 = p.u16(pa + 1020), p.u32(pa + 1028)
        p.write(pa + 1020, a.skill.to_bytes(2, "little"))
        p.write(pa + 1028, (1).to_bytes(4, "little"))
        print(f"[i] gate: 1020 {r1020}->{a.skill}, 1028 {r1028}->1")

        # 最近怪
        cands = []
        for s in range(0, 20000):
            q = p.u64(w.GOBJ_BASE + s * 8)
            if not q or p.u32(q + 24) != 3 or p.u16(q + 128) != 2:
                continue
            x, y = p.u16(q + 352), p.u16(q + 354)
            cands.append((((x - ax) ** 2 + (y - ay) ** 2) ** 0.5, s, q))
        cands.sort()
        if not cands:
            print("[x] no mob"); return 3
        d, tslot, tq = cands[0]
        print(f"[i] target slot={tslot} d={d:.1f}")

        ga.drain(0.8, on_frame=lambda f: None)
        gb.drain(0.8, on_frame=lambda f: None)

        body = bytes([(tslot >> 8) & 0xFF, (a.skill >> 8) & 0xFF, tslot & 0xFF, a.skill & 0xFF])
        fr = bytes([0xC1, 3 + len(body), 0x32]) + body
        got_a, got_b = [], []
        ga.send_plain(fr)
        print("[tx]", fr.hex(" "))
        ga.drain(2.0, on_frame=lambda f: got_a.append(f.hex(" ")))
        gb.drain(2.0, on_frame=lambda f: got_b.append(f.hex(" ")))
        print("[rx A]", got_a)
        print("[rx B]", got_b)
        print(f"[i] after gate: 1020={p.u16(pa+1020)} 1028={p.u32(pa+1028)}")

        p.write(pa + 1020, r1020.to_bytes(2, "little"))
        p.write(pa + 1028, r1028.to_bytes(4, "little"))
        return 0
    finally:
        for gc in (ga, gb):
            if gc:
                gc.close()
        p.close()


if __name__ == "__main__":
    sys.exit(main())
