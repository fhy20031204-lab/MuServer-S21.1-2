#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""最小 GS↔DS 记录代理：监听 55960，转发到 55962（原版副本），双向逐帧记录 hex。

为什么需要它：pktmon 抓不到 Windows 回环载荷（已自测证实），
而重写版的 CaptureOnly=1 不回包（客户端会卡在登录）。
代理是唯一既能让原版照常服务、又能完整记录帧的办法。

用法: python ds_proxy.py [listen_port] [target_port] [log_path]
"""
import socket, threading, sys, time, io, os

LISTEN = int(sys.argv[1]) if len(sys.argv) > 1 else 55960
TARGET = int(sys.argv[2]) if len(sys.argv) > 2 else 55962
LOG = sys.argv[3] if len(sys.argv) > 3 else r"C:\Temp\gs_ds_frames.log"

_log = io.open(LOG, "a", encoding="utf-8")
_lock = threading.Lock()
_conn_seq = [0]


def log(*a):
    s = time.strftime("[%H:%M:%S] ") + " ".join(str(x) for x in a)
    with _lock:
        print(s, flush=True)
        try:
            _log.write(s + "\n")
            _log.flush()
        except Exception:
            pass


def pump(src, dst, tag, cid):
    """单向转发并记录。tag 形如 'GS->DS'。"""
    try:
        while True:
            data = src.recv(65536)
            if not data:
                break
            log(f"#{cid} {tag} len={len(data)} {data.hex()}")
            dst.sendall(data)
    except Exception as e:
        log(f"#{cid} {tag} end {e!r}")
    finally:
        try:
            dst.shutdown(socket.SHUT_WR)
        except Exception:
            pass


def handle(client, addr, cid):
    log(f"#{cid} connect from {addr}")
    try:
        up = socket.create_connection(("127.0.0.1", TARGET), timeout=5)
    except Exception as e:
        log(f"#{cid} 上游 {TARGET} 连接失败 {e!r}")
        client.close()
        return
    # 上游连上后不设超时（教训：带读超时会把长连接掐死）
    up.settimeout(None)
    client.settimeout(None)
    t1 = threading.Thread(target=pump, args=(client, up, "GS->DS", cid), daemon=True)
    t2 = threading.Thread(target=pump, args=(up, client, "DS->GS", cid), daemon=True)
    t1.start(); t2.start()
    t1.join(); t2.join()
    try: client.close()
    except Exception: pass
    try: up.close()
    except Exception: pass
    log(f"#{cid} closed")


def main():
    srv = socket.socket()
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("0.0.0.0", LISTEN))
    srv.listen(16)
    log(f"=== proxy {LISTEN} -> {TARGET} 启动 ===")
    while True:
        c, a = srv.accept()
        _conn_seq[0] += 1
        threading.Thread(target=handle, args=(c, a, _conn_seq[0]), daemon=True).start()


if __name__ == "__main__":
    main()
