# -*- coding: utf-8 -*-
# 断原版演习代理(A/B 切换版): 55960 收 GS 流量 → 转发权威 DS + 镜像 DS
#   python _cut_proxy.py orig   权威=55962(原版), 镜像=55961(重写版) — 与 dbg_proxy 等价, 演习前基线
#   python _cut_proxy.py rw     权威=55961(重写版), 镜像=55962(原版) — 演习模式
#   python _cut_proxy.py        不带参数: 打印 55960/61/62 监听状态与用法, 不启动
# 日志: _cut_proxy.log — 每连接记录 AUTH 侧; 全帧 hex(GS->/AUTH->/MIRROR->), 供事后取证
# 教训固化: 上游连上后 settimeout(None), 绝不带读超时(dbg_proxy 5s 超时曾掐死权威转发)
import socket, threading, sys, time, io, os

LOG_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_cut_proxy.log")
_log = io.open(LOG_PATH, "a", encoding="utf-8")

def log(*a):
    s = " ".join(str(x) for x in a)
    print(s, flush=True)
    try:
        _log.write(time.strftime("[%H:%M:%S] ") + s + "\n")
        _log.flush()
    except Exception:
        pass

def port_alive(port):
    s = socket.socket()
    s.settimeout(0.5)
    try:
        s.connect(("127.0.0.1", port))
        return True
    except Exception:
        return False
    finally:
        s.close()

def main():
    args = [a.lower() for a in sys.argv[1:]]
    if not args:
        for p, name in ((55962, "orig DS"), (55961, "rw DS")):
            log("%-8s %d: %s" % (name, p, "UP" if port_alive(p) else "DOWN"))
        log("usage: python _cut_proxy.py orig|rw")
        return
    mode = args[0]
    if mode.startswith("o"):
        mode, AUTH, MIRROR = "orig", 55962, 55961
    else:
        mode, AUTH, MIRROR = "rw", 55961, 55962
    for p, name in ((AUTH, "auth"), (MIRROR, "mirror")):
        if not port_alive(p):
            log("%s %d DOWN, abort" % (name, p))
            return
    log("=== _cut_proxy starting: mode=%s auth=%d mirror=%d ===" % (mode, AUTH, MIRROR))

    def handle(conn):
        log("ACCEPT from", conn.getpeername())
        conn.settimeout(None)
        try:
            up = socket.create_connection(("127.0.0.1", AUTH), timeout=5)
            up.settimeout(None)
            up2 = socket.create_connection(("127.0.0.1", MIRROR), timeout=5)
            up2.settimeout(None)
        except Exception as e:
            log("upstream fail:", e)
            conn.close()
            return
        tag = "AUTH->" if AUTH == 55961 else "ORIG->"

        def gs_up():
            try:
                while True:
                    d = conn.recv(65536)
                    log("GS->", len(d), d.hex() if d else "")
                    if not d:
                        break
                    up.sendall(d)
                    try:
                        up2.sendall(d)
                    except Exception:
                        pass
            except Exception as e:
                log("gs err", e)

        def auth_down():
            try:
                while True:
                    d = up.recv(65536)
                    log(tag, len(d), d.hex() if d else "")
                    if not d:
                        break
                    conn.sendall(d)
            except Exception as e:
                log("auth err", e)

        def mirror_down():
            try:
                while True:
                    d = up2.recv(65536)
                    log("MIRROR->", len(d), d.hex() if d else "")
                    if not d:
                        break
            except Exception as e:
                log("mirror err", e)

        threading.Thread(target=gs_up, daemon=True).start()
        threading.Thread(target=mirror_down, daemon=True).start()
        auth_down()

    srv = socket.socket()
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("0.0.0.0", 55960))
    srv.listen(16)
    log("cut-proxy ready on 55960 (mode=%s)" % mode)
    while True:
        c, _ = srv.accept()
        threading.Thread(target=handle, args=(c,), daemon=True).start()

if __name__ == "__main__":
    main()
