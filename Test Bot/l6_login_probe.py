# -*- coding: utf-8 -*-
"""L6 就绪度探针 · 第二步：同一套机器人腿分别登录原版(55901)与重写(55911)。

只做到「登录应答」为止，不选角、不进图，减少状态污染。
每侧之间留 3s 节流（原版 GS 的连接速率准入会 reset 高频连接，已实测）。

用法（在仓库根执行）:
    python "Test Bot/l6_login_probe.py"
产物:
    evidence/l6_login_probe_20261104.json
⚠ 登录会写 MEMB_STAT；跑完把 ConnectStat 清回 0（见 README「善后」）。
"""
import socket, sys, os, time, json

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import mu_client_bot as bot  # noqa: E402

HWID = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"


def drain_raw(sock, seconds=2.5):
    sock.settimeout(0.5)
    out = b""
    end = time.time() + seconds
    while time.time() < end:
        try:
            c = sock.recv(65536)
            if not c:
                break
            out += c
        except socket.timeout:
            continue
    return out


def frames_of(raw):
    """尽力把密文流切成可读帧（仿射外层 + 信封）。"""
    res = []
    buf = bytearray(raw)
    while len(buf) >= 3:
        probe = bot.outer_decode(bytes(buf[:3]))
        t = probe[0]
        if t in (0xC1, 0xC3):
            need = probe[1]
        elif t in (0xC2, 0xC4):
            need = (probe[1] << 8) | probe[2]
        else:
            break
        if need < 3 or len(buf) < need:
            break
        wire = bytes(buf[:need])
        del buf[:need]
        plain = bot.outer_decode(wire)
        if plain[0] in (0xC3, 0xC4):
            try:
                payload = bot.envelope_decode(plain)
                res.append({"wire": wire.hex(" "), "plain": plain.hex(" "),
                            "envelope_payload": payload.hex(" ")})
            except Exception as e:
                res.append({"wire": wire.hex(" "), "plain": plain.hex(" "),
                            "envelope_err": f"{type(e).__name__}: {e}"})
        else:
            res.append({"wire": wire.hex(" "), "plain": plain.hex(" ")})
    if buf:
        res.append({"residue": bytes(buf).hex(" ")})
    return res


def probe(port, label, account="robot", password="1111", char=None):
    r = {"label": label, "port": port}
    s = socket.create_connection(("127.0.0.1", port), timeout=6)
    try:
        hello = drain_raw(s, 1.5)
        r["hello"] = frames_of(hello)

        # HWID（链编码 + 仿射）
        s.sendall(bot.encode_client_frame(bot.build_hwid_frame(HWID)))
        time.sleep(0.4)
        r["after_hwid"] = frames_of(drain_raw(s, 1.0))

        # 登录（信封 + 链 + 仿射）
        login_wire = bot.build_login_frame(account, password)
        r["login_wire_hex"] = login_wire.hex(" ")
        s.sendall(login_wire)
        rep = drain_raw(s, 3.0)
        r["login_reply"] = frames_of(rep)

        # 判据
        plains = [f.get("plain", "") for f in r["login_reply"]]
        r["login_ok_124_01"] = any(p.upper().startswith("C1 05 22 FE 01") for p in plains)
        r["login_reply_count"] = len(r["login_reply"])
    except Exception as e:
        r["error"] = f"{type(e).__name__}: {e}"
    finally:
        try:
            s.close()
        except Exception:
            pass
    return r


if __name__ == "__main__":
    time.sleep(4)          # 让原版的连接速率窗口冷却
    out = []
    for port, label in ((55901, "original"), (55911, "rewrite")):
        res = probe(port, label)
        out.append(res)
        print(f"=== {label} :{port} ===")
        print(json.dumps(res, ensure_ascii=False, indent=1)[:4000])
        time.sleep(3)
    ev = os.path.join(HERE, "evidence")
    os.makedirs(ev, exist_ok=True)
    with open(os.path.join(ev, "l6_login_probe_20261104.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
