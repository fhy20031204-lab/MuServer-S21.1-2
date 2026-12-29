# -*- coding: utf-8 -*-
"""L6 就绪度探针 · 第一步：只读迎宾，不登录、不写任何状态。

目的：验证「同一个协议机器人能否同时作为原版与重写两侧的激励源」的第一道门 ——
      两侧的 server-hello 是否同一形态（仿射外层 + C1/C3 分帧）。

用法（在仓库根执行）:
    python "Test Bot/l6_hello_probe.py"
"""
import socket, sys, os

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import mu_client_bot as bot  # noqa: E402


def probe(port, label):
    out = {"label": label, "port": port}
    try:
        s = socket.create_connection(("127.0.0.1", port), timeout=4)
        s.settimeout(2.5)
        chunks = []
        try:
            while True:
                c = s.recv(4096)
                if not c:
                    out["closed"] = True
                    break
                chunks.append(c)
                if sum(len(x) for x in chunks) >= 8:
                    break
        except socket.timeout:
            pass
        raw = b"".join(chunks)
        out["raw_hex"] = raw.hex(" ")
        out["raw_len"] = len(raw)
        try:
            dec = bot.outer_decode(raw)
            out["outer_decoded_hex"] = dec.hex(" ")
            out["outer_decoded_head"] = dec[:1].hex().upper()
            out["outer_decoded_len"] = dec[1] if len(dec) > 1 else None
            out["looks_framed"] = dec[:1] in (b"\xC1", b"\xC2", b"\xC3", b"\xC4")
        except Exception as e:
            out["outer_decode_err"] = f"{type(e).__name__}: {e}"
        s.close()
    except Exception as e:
        out["connect_err"] = f"{type(e).__name__}: {e}"
    return out


if __name__ == "__main__":
    for port, label in ((55901, "original"), (55911, "rewrite")):
        r = probe(port, label)
        print(f"--- {label} :{port} ---")
        for k, v in r.items():
            print(f"  {k} = {v}")
