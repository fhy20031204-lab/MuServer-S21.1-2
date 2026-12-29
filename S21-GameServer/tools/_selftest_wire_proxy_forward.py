#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""gs_wire_proxy.py 的转发 / 并发 / 落盘回归。

为什么必须有这条：初版 `pump()` 只记账、**从不 `send`** —— 它是抽头不是代理，
却"自测通过"，因为断言只写了"两个方向都记到了字节"（原版连上会自发首包，
所以不转发也能满足）。本回归把断言换成**对端真的收到了同样的字节**，并且只认**磁盘上的文件**：

    变异校验（都已实测，GS 总账 §20.6 / §20.10 / §20.11）：
      · `dst.sendall(chunk)` → `pass`    ⇒ ①② 红（对端收不到字节）
      · `tick()` 注释掉                  ⇒ ③  红（会话中途不落盘）
      · 会话线程改回内联串行调用          ⇒ ⑤  红（并发第二条烂在 backlog）

跑法：python S21-GameServer/tools/_selftest_wire_proxy_forward.py
"""
import argparse
import glob
import io
import json
import os
import socket
import sys
import threading
import time
import types

TOOLS = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(TOOLS, "gs_wire_proxy.py")
# 变异测试的前提是"跑的就是眼前这份源码"：spec_from_file_location 会认 __pycache__，
# 有一轮把 sendall 注释掉仍 PASS，就是吃了陈旧 .pyc ⇒ 直接 compile+exec 源文件。
gwp = types.ModuleType("gs_wire_proxy_under_test")
gwp.__file__ = SRC
exec(compile(io.open(SRC, encoding="utf-8").read(), SRC, "exec"), gwp.__dict__)

REQ = bytes.fromhex("c104f300")
REPLY = bytes.fromhex("c108f300deadbeef")
BASE = os.path.join(os.environ.get("TEMP", "/tmp"), "_selftest_wire_proxy_capture.json")
failures = []


def check(cond, msg):
    if not cond:
        failures.append(msg)


def session_files():
    head, _, tail = BASE.rpartition(".")
    return sorted(glob.glob(f"{head}_s*.{tail}"))


for f in session_files() + [BASE, BASE + ".tmp"]:
    if os.path.exists(f):
        os.remove(f)

origin_listen = socket.socket()
origin_listen.bind(("127.0.0.1", 0))
origin_listen.listen(4)
origin_port = origin_listen.getsockname()[1]


def serve_one(conn):
    """一条上游连接：验收到的字节 == 客户端发的，回一包，然后挂着（给中途落盘留窗口）。"""
    conn.settimeout(8)
    try:
        got = conn.recv(64)
    except OSError:
        got = b""
    check(got == REQ, f"① 源站收到 {got.hex(' ') or '(无)'}，应为 {REQ.hex(' ')}")
    try:
        conn.sendall(REPLY)
    except OSError:
        pass
    deadline = time.time() + 12
    while time.time() < deadline:
        conn.settimeout(0.2)
        try:
            if not conn.recv(64):
                break
        except socket.timeout:
            continue
        except OSError:
            break
    conn.close()


def origin():
    origin_listen.settimeout(15)
    while True:
        try:
            conn, _ = origin_listen.accept()
        except OSError:
            break
        threading.Thread(target=serve_one, args=(conn,), daemon=True).start()
    origin_listen.close()


threading.Thread(target=origin, daemon=True).start()

args = argparse.Namespace(
    listen_host="127.0.0.1", listen_port=0,
    upstream_host="127.0.0.1", upstream_port=origin_port,
    listen="127.0.0.1:0", upstream="127.0.0.1:0",
    dump_every=0.3, out=BASE)
probe = socket.socket()
probe.bind(("127.0.0.1", 0))
args.listen_port = probe.getsockname()[1]
probe.close()

stop = threading.Event()
threading.Thread(target=lambda: gwp.serve(args, stop), daemon=True).start()
time.sleep(0.4)


def dial():
    s = socket.create_connection(("127.0.0.1", args.listen_port), timeout=5)
    s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    s.sendall(REQ)
    s.settimeout(4)
    try:
        return s, s.recv(64)
    except socket.timeout:
        return s, b""


client, received = dial()
check(received == REPLY, f"② 客户端 A 收到 {received.hex(' ') or '(无)'}，应为 {REPLY.hex(' ')}")

# A 仍开着 —— 第二条并发连接必须也能被服务（串行 accept 下它会烂在 backlog 里）
client_b, received_b = dial()
check(received_b == REPLY,
      f"⑤ 并发第二条只收到 {received_b.hex(' ') or '(无)'} ⇒ 代理是串行 accept，"
      "客户端重连时留着多条 socket 会被卡死")

time.sleep(0.8)  # 两条会话都还开着，让 --dump-every 的中途落盘发生
mid = session_files()
check(len(mid) >= 2, f"③ 会话未结束前没有按会话各写一份文件（只找到 {mid}）")
found_req = False
for path in mid:
    with io.open(path, encoding="utf-8") as handle:
        frames = json.load(handle)["frames"]
    if any(f["dir"] == "client→gs" and f["hex"].startswith("c1 04 f3 00") for f in frames):
        found_req = True
check(found_req, "③b 中途落盘里没有那条已转发的请求帧（证据没写出去）")

client.close()
client_b.close()
deadline = time.time() + 8
while time.time() < deadline:
    files = session_files()
    if len(files) >= 2:
        closed = 0
        for path in files:
            with io.open(path, encoding="utf-8") as handle:
                frames = json.load(handle)["frames"]
            if any(f["dir"] == "session" and f.get("note", "").endswith("closed") for f in frames):
                closed += 1
        if closed >= 2:
            break
    time.sleep(0.2)

files = session_files()
check(len(files) >= 2, f"④ 结束时应至少有 2 份会话文件，实际 {files}")
for path in files:
    with io.open(path, encoding="utf-8") as handle:
        frames = json.load(handle)["frames"]
    dirs = {f["dir"] for f in frames}
    for want in ("client→gs", "gs→client", "session"):
        check(want in dirs, f"④ {os.path.basename(path)} 记账缺方向 {want}")

# ─────────────────────────────────────────────────────────────────────
#  ⑥ ★★ 2026-10-17 根因守门：**失步时必须整块吞，不得逐字节**
#
#  为什么必须单列：真客户端流量全程不出现 C1~C4（实测是 `5A` 隧道族）⇒ 走失步分支。
#  旧实现在那里逐字节 `del buf[0]` + 每字节一条 `unframed-byte`（且 `del buf[0]` 是 O(n)）
#  ⇒ 记账远慢于流入 ⇒ `recv` 被推迟 ⇒ 上游缓冲填满 ⇒ 双向停顿 ⇒ **GS 超时 DelClient**
#    ⇒ 客户端掉线（2026-10-17 用真客户端 + 原版六服实测复现）。
#  本断言同时钉两件事：**转发字节守恒**（不丢包）+ **记账条数 ≪ 字节数**（不再是瓶颈）。
# ─────────────────────────────────────────────────────────────────────
import socket as _socket

_feed_r, _feed_w = _socket.socketpair()
_sink_r, _sink_w = _socket.socketpair()
_stop = threading.Event()
_done = threading.Event()
_rec = gwp.Recorder()
_payload = bytes([0x5A]) * 300          # 未知头 ⇒ 一进来就失步（模拟 `5A` 隧道）
_before = len(_rec.frames)
_pump = threading.Thread(
    target=gwp.pump,
    args=(_feed_r, _sink_w, "client→gs", _rec, _stop, _done.set, lambda: None),
    daemon=True)
_pump.start()
try:
    _feed_w.sendall(_payload)
    _got = b""
    _sink_r.settimeout(4)
    _deadline = time.time() + 6
    while len(_got) < len(_payload) and time.time() < _deadline:
        try:
            _chunk = _sink_r.recv(4096)
        except socket.timeout:
            break
        if not _chunk:
            break
        _got += _chunk
    check(_got == _payload,
          f"⑥ 失步时转发必须字节守恒：收到 {len(_got)} B，应为 {len(_payload)} B")
    # 给 pump 一点时间把记账落进 recorder（转发在记账之前，可能要等下一轮循环）
    time.sleep(0.5)
    _frames = _rec.frames[_before:]
    _byte1 = [f for f in _frames if f.get("note") == "unframed-byte"]
    _run = [f for f in _frames if f.get("note") == "unframed-run"]
    check(not _byte1,
          f"⑥ 失步后**不得**再产生逐字节 `unframed-byte`（旧行为），实际 {len(_byte1)} 条")
    check(len(_run) <= 4,
          f"⑥ 失步应整块记账：{len(_payload)} B 应 ≤4 条 `unframed-run`，实际 {len(_run)} 条")
    _hexcat = "".join(f["hex"].replace(" ", "") for f in _run)
    check(_hexcat.startswith(_payload.hex()),
          "⑥ 整块记录必须含**完整原始字节**（证据不能丢）")
finally:
    _stop.set()
    for _s in (_feed_r, _feed_w, _sink_r, _sink_w):
        try:
            _s.close()
        except OSError:
            pass

stop.set()
for path in files + session_files():
    if os.path.exists(path):
        os.remove(path)
if failures:
    print("FAIL")
    for line in failures:
        print("  -", line)
    sys.exit(1)
print(f"PASS 转发双向可达 + 并发两路都服务 + 每会话独立落盘（{len(files)} 份）")
