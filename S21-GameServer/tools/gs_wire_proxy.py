#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""GS 线况代理 —— 夹在真客户端与原版 GameServer 之间，**逐帧记录双向字节**，
产出 GS 金标台架的 `tier: live-original` 素材。

    python tools/gs_wire_proxy.py --listen 127.0.0.1:55999 --upstream 127.0.0.1:55901 \
        --out docs/live_capture_客户端_$(date +%F).json

插桩点用 portproxy 那一条改向（**不动任何客户端/服务端配置**），流程见总账 §20.4。

**每个会话一份独立文件、一份独立账本**（`--out` 会自动加 `_sN`）：
一条真客户端会话的下行能到几十 KB / 上万条逐字节记录，全塞进一个无限增长的列表里，
会让每次落盘越写越慢、内存越吃越大 —— 而那正是"代理在路上时客户端反而不正常"的
唯一还没排除的变量（2026-09-19）。

记录内容：每条 = 方向 + 时间 + 帧头/一级码/二级子码/长度 + 全帧 hex；
不成帧的裸字节也单独记 `unframed-byte`（不丢证据 —— 这条隧道基本不以 C1~C4 开头）。
口令等敏感字段只以字节形式出现在 hex 里，脚本不解析、不打印明文账号。

⚠ 只转发不改包：代理不注入、不重放；两条 socket 都显式 `TCP_NODELAY`，
    落盘一律另起线程，绝不在转发线程里做任何耗时的事。
"""
import argparse
import datetime as dt
import json
import os
import signal
import socket
import struct
import sys

# ── 输出编码兜底（2026-09-20 第十五轮，与 gs_gap_reconcile.py 同款）──────────
# 本脚本正文里用到 ⚠ 等**非 GBK 字形**；GBK 控制台下打印会抛 UnicodeEncodeError。
# 只改 errors=replace：装饰性字形退化成 '?'，中文与数字照常。
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except (AttributeError, ValueError):
        pass
import threading
import time

# ★★ 2026-10-17 订正：原值 **4096** 与 `recv(4096)` **同大** ⇒ 只要缓冲里有残余，
#   `len(buf) > MAX_FRAME` 立刻成立 ⇒ 整块按 `oversize-run` **丢掉**（实测真客户端会话里
#   出现 3 次 oversize-run = 丢了 3 块数据）。而 C2/C4 的长度字段是 **u16**（最大 65535），
#   ⇒ 上界取 0x10000 才与分帧法则自洽。
MAX_FRAME = 0x10000

# ============================================================================
#  分帧器 —— ★ 2026-09-19 重大订正
# ============================================================================
#  旧版只认 C1/C2（1B 长度）与 C3/C4（2B 大端长度），**其余头字节一律按 1 字节步进**。
#  ★★ 2026-09-19 二修：分帧法则由**伪码定案**，配对此前是错的
#
#  权威依据：原版 GS 收包路径 `sub_14048DC70`（由 `sub_14048EAA0` 的 WSARecv 完成例程调用）。
#  它用两个**位测试**分流（不是查表、不是奇偶）：
#
#      if (((h + 63) & 0xFD) == 0)        → h ∈ {0xC1, 0xC3}  → 1 字节长度 @[1]，head @[2]
#      else if (((h + 62) & 0xFD) == 0)   → h ∈ {0xC2, 0xC4}  → 2 字节**大端**长度 @[1..2]，head @[3]
#      else                               → 未知头 ⇒ 报错并**丢弃连接**（原版从不重同步）
#
#  解位测试：`(h+63) & 0xFD == 0` 只允许 `h+63 ∈ {0,2}` ⇒ h ∈ {0xC1, 0xC3}；另一支同理。
#
#  ⚠ **旧版把 C2/C3 配反了**（写成「C1/C2 → 1B；C3/C4 → 2B」——那是 OpenMU 的奇偶规则，
#     **不是本机**）。本机是「**C1/C3 短、C2/C4 长**」，即「奇数短、偶数长」。
#     这是本工具此前 framing 全线失败的直接原因之一。
#
#  ⚠ **另一处作废的判读**：旧注释称「真客户端不用 C1~C4，发送方向是多字节长度」——**错**。
#     实测 `live_capture_2026-09-18.json`：客户端登录帧 `c1 18 f1 01 …` = **24 字节**，
#     `C1` 的 1 字节长度 `0x18 = 24` **正好等于**该帧总长 ⇒ **客户端同样走 C1..C4 分帧**。
#     那条注释直接导致 `client→gs` 落入「试探性 len2-BE/len1」分支，把裸字节硬切成假帧。
#
#  后果（实测 docs/live_capture_客户端_2026-09-19.json）：
#      9043 条记录里 8993 条是 1 字节，且连成 2013/1842/1592/1168… 的长段
#      ⇒ 那份 capture **根本不是帧列表，是逐字节裸流**。
#  最坏的是它**不报错**：当密文里恰好出现 `C2` 时，`C2 64` 会被当成「长度 100 的 C2 帧」，
#  于是切出一个**看似合法、实则错位**的 100B 切片。本项目曾据此切片写下三条关于
#  `0xFE` 通道的结论（head=0xB2B3 / 明文只剩帧[0]与帧[3] / 负载自帧[4]起不可读），
#  **全部作废**。这是「工具的输出被当成一手证据」的典型事故。
#
#  订正后的分帧阶梯（**双向同一法则**，依据 = 上面那段伪码）：
#      C1 / C3  → 1 字节长度 @[1]，head @[2]
#      C2 / C4  → 2 字节大端长度 @[1..2]，head @[3]
#      其他     → 裸字节（记 `unframed-byte`），并把本会话标记为**失步**
#
#  ★★ 新增：`0xFE` 帧识别（这就是「取 0xFE 真帧」）
#     原版 `sub_14005CF70`（CG 分发器 `sub_1404162C0` 的 `case 254`）：
#         if (n6 < 6) return 0;                          // 最小 6 字节
#         v6  = _byteswap_ushort(*(WORD *)(a3 + 4));     // 帧[4..5] = **大端 u16**
#         payload = a3 + 6;  len = n6 - 6;               // 负载自帧[6] 起
#     且 `a3` **就是帧首**（旁证：`sub_140395E60` 读 `a2+3`/`a2+4`，与重写版 `帧[3]`/`帧[4]` 对上）。
#     ⇒ 0xFE 帧的形状唯一确定：`C2 <lenHi> <lenLo> FE <u16Hi> <u16Lo> <payload>`
#       —— 它是 **C2 长帧**（C1 的话 head 在 [2]，[3] 会白空一格，与 [4..5] 紧跟 head 不符）。
#       **这也解释了官方文档的 `C2 FE`**：C2 是外层头、FE 是帧内 head —— 两者本来就相容。
#
#  ⚠ 关键设计：**分帧不确定时一律不猜**。
#    `frame_size` 返回 None ⇒ 记 1 字节 `unframed-byte`（保持旧行为，不丢证据）；
#    且**一旦出现裸字节，本会话即标记失步**，其后所有帧的 `parse_confident` 一律 false ——
#    原版遇到未知头是直接丢连接、从不重同步，所以「失步后还能自愈」是**我们自己的假设**，
#    不能让下游把失步期的切片当成一手帧。
#    新增列：
#      - `parse_confident`: false 表示这条的切分是「试探性」的，不得当作一手帧；
#      - `framing`: 实际命中的阶梯名（`c1/c3-1B` / `c2/c4-2B-BE`）；
#      - `unframed_run`: 连续裸字节的累计序号（便于事后按流重组）；
#      - `synced`: 该条记录时本方向是否仍在同步状态。
#    ★ `0xFE` 帧命中时额外记 `lua_frame`: {sub_header, payload_size, payload_hex}。
#
#  TODO（仍未做）：
#    [ ] 给 `--segments` 模式产一份「按流重组」的视图，供人工核对分帧正确性
#    [ ] C3/C4 的**解密**未接（载荷不可读；但长度字段是明文，故**分帧不受影响**）
# ============================================================================

#: 阶梯表：(名称, 需要的最小字节数, 计算函数)。**顺序即优先级**。
def frame_size(head, buf, direction=None):
    """按**伪码定案**的分帧法则算帧长（见文件头）。

    :param head: 首字节（`buf[0]`）
    :param buf: 当前缓冲（至少 1 字节）
    :param direction: 保留参数（**双向同一法则**，不再按方向分叉）
    :returns: (size, ladder_name, confident) 或 None

    ★ 法则（依据 `sub_14048DC70` 的两个位测试）：
        C1 / C3 → 1 字节长度 @[1]，head @[2]
        C2 / C4 → 2 字节**大端**长度 @[1..2]，head @[3]
      其他 → None（调用方记裸字节并标记失步）

    ``confident`` 恒为 True —— 法则本身是确定的；
    「是否可信」由调用方的**同步状态**决定（失步后一律降级，见 `pump`）。
    """
    # ① C1/C3：1 字节长度（原版 `(h + 63) & 0xFD == 0`）
    if head in (0xC1, 0xC3):
        if len(buf) >= 2:
            return buf[1], "c1/c3-1B", True
        return None

    # ② C2/C4：2 字节大端长度（原版 `(h + 62) & 0xFD == 0`）
    if head in (0xC2, 0xC4):
        if len(buf) >= 3:
            return struct.unpack_from(">H", buf, 1)[0], "c2/c4-2B-BE", True
        return None

    # ③ 未知头 —— 原版在此**丢弃连接**，从不重同步。我们记裸字节并标记失步。
    return None


# ★★ 0xFE Lua 包通道帧的**帧内**布局（依据 `sub_14005CF70`）
#    帧[0..2]  = C2 头（[0]=0xC2, [1..2]=大端总长）
#    帧[3]     = 0xFE          ← 路由 head
#    帧[4..5]  = 大端 u16       ← 传给 Lua 的第 2 个实参（原版 `_byteswap_ushort(*(WORD*)(a3+4))`）
#    帧[6..]   = 负载           ← 长度 = 总长 - 6
LUA_FRAME_HEAD = 0xFE
LUA_FRAME_HEADER_SIZE = 6


def decode_lua_frame(frame):
    """若该帧是 0xFE Lua 包通道帧，返回其内部结构；否则 None。

    返回 ``{"head": int, "sub_header": int, "payload": bytes}``。
    最小长度门 6 与「负载自 [6] 起」都直接来自 `sub_14005CF70`。
    """
    if len(frame) < LUA_FRAME_HEADER_SIZE:
        return None
    # head 位置随外层头而定：C1/C3 在 [2]，C2/C4 在 [3]
    head_at = 2 if frame[0] in (0xC1, 0xC3) else 3
    if len(frame) <= head_at or frame[head_at] != LUA_FRAME_HEAD:
        return None
    return {
        "head": frame[head_at],
        "sub_header": struct.unpack_from(">H", frame, 4)[0],
        "payload": bytes(frame[LUA_FRAME_HEADER_SIZE:]),
    }


class Recorder:
    def __init__(self):
        self.frames = []
        self.lock = threading.Lock()

    def add(self, direction, payload, note=None, framing=None, confident=None, run=None,
            synced=None):
        entry = {
            "dir": direction,
            "at": dt.datetime.now().isoformat(timespec="milliseconds"),
            "size": len(payload),
            "hex": payload.hex(" "),
        }
        # ★ 2026-09-19 二修：head 的位置随外层头而定 ——
        #   C1/C3 → [2]，C2/C4 → [3]（依据 `sub_14048DC70` 与 `MuPacketFrame.Parse`）。
        #   旧版一律取 [2] 并把 [2]/[3] 叫 code/sub ⇒ 对 **C2 帧全错**
        #   （C2 的 [2] 是长度低字节，[3] 才是 head）。
        if len(payload) >= 4 and payload[0] in (0xC1, 0xC2, 0xC3, 0xC4):
            head_at = 2 if payload[0] in (0xC1, 0xC3) else 3
            entry["outer"] = f"0x{payload[0]:02X}"
            if len(payload) > head_at:
                entry["head"] = f"0x{payload[head_at]:02X}"
            if len(payload) > head_at + 1:
                entry["sub"] = f"0x{payload[head_at + 1]:02X}"
        # ★★ 0xFE Lua 包通道帧：解出 sub_header 与负载（这就是「取 0xFE 真帧」）
        lua = decode_lua_frame(payload)
        if lua is not None:
            entry["lua_frame"] = {
                "head": f"0x{lua['head']:02X}",
                "sub_header": lua["sub_header"],
                "payload_size": len(lua["payload"]),
                "payload_hex": lua["payload"].hex(" "),
            }
        # ★ 分帧可信度 —— 下游据此区分「真帧」与「裸字节」，
        #   不再像旧版那样让错位切片冒充真帧（见 frame_size 顶部订正说明）。
        if framing is not None:
            entry["framing"] = framing
        if confident is not None:
            entry["parse_confident"] = confident
        if synced is not None:
            entry["synced"] = synced
        if run is not None:
            entry["unframed_run"] = run
        if note:
            entry["note"] = note
        with self.lock:
            self.frames.append(entry)

    def snapshot(self):
        with self.lock:
            return list(self.frames)


def pump(src, dst, direction, recorder, stop, on_exit, tick):
    """把一条 TCP 流切成帧记录；分帧不确定时按 1 字节步进避免卡死（并记裸字节）。

    **转发先于记账**：整块原始字节 `sendall` 给对端，不重新成帧、不改一个字节。
    任一端结束（EOF / 出错 / 全局停）都调 `on_exit()` 关掉两条 socket，唤醒兄弟线程。

    ★ 2026-09-19 二修：分帧法则改由伪码定案（C1/C3 短、C2/C4 长），
    并引入**失步状态**：一旦出现未知头，本方向此后所有记录的 `parse_confident` 降为 false
    —— 因为原版遇未知头是丢弃连接、从不重同步，「失步后自愈」只是我们自己的假设。
    命中 `0xFE` 时额外解出 `lua_frame`（sub_header + 负载）。
    """
    buf = bytearray()
    run = 0          # 连续裸字节计数（便于事后按流重组）
    synced = True    # ★ 本方向是否仍处于同步状态（未知头即置 false，且不再恢复）
    try:
        while not stop.is_set():
            try:
                chunk = src.recv(4096)
            except OSError:
                recorder.add(direction, b"", note="recv-error")
                return
            if not chunk:
                recorder.add(direction, b"", note="peer-closed")
                return
            try:
                dst.sendall(chunk)
            except OSError:
                recorder.add(direction, chunk, note="forward-failed")
                return
            buf.extend(chunk)
            while buf:
                if len(buf) > MAX_FRAME:
                    recorder.add(direction, bytes(buf), note="oversize-run")
                    buf.clear()
                    break
                decision = frame_size(buf[0], buf, direction)
                if decision is None:
                    # ★ 未知头 ⇒ 把本方向标记为**失步**（原版在此丢弃连接、从不重同步）。
                    #
                    # ★★ 2026-10-17 改法（根因修复）：**整块吞下，一条记录代替 N 条。**
                    #  旧行为是逐字节 `del buf[0]` + 每字节一条 `unframed-byte`。
                    #  对**真客户端**流量这是致命的：它全程不出现 C1~C4（实测是 `5A` 隧道族），
                    #  于是每个 4 KB chunk 都要跑 4096 次「frame_size + recorder.add（取锁/dict/hex）
                    #  + del buf[0]（**O(n)**，4096 次累计 ≈ O(n²)）」⇒ **记账远慢于流入**
                    #  ⇒ `recv` 被推迟 ⇒ 上游 TCP 缓冲填满 ⇒ 双向停顿 ⇒
                    #  **GS 判定超时、主动 DelClient** ⇒ 客户端掉线（2026-10-17 实测复现）。
                    #  证据不丢：整块原始字节原样进 `hex`，事后由 `gs_capture_segments.py`
                    #  按 TCP 段/流重组即可；`unframed_run` 记累计序号便于分段。
                    run += len(buf)
                    synced = False
                    recorder.add(direction, bytes(buf), note="unframed-run",
                                 confident=False, run=run, synced=False)
                    buf.clear()
                    break
                size, ladder, confident = decision
                if len(buf) < size:
                    break
                # ★ 长度自洽门：声明长度必须容得下头（C1/C3 ≥3，C2/C4 ≥4）。
                #   不满足 ⇒ 这一刀是错的（多半已失步）⇒ 记裸字节、不冒充帧。
                min_size = 3 if buf[0] in (0xC1, 0xC3) else 4
                if size < min_size:
                    # ★ 同上（2026-10-17）：失步后**整块**吞下，不做逐字节 `del buf[0]`
                    #   —— 连续「坏长度」头会让旧代码逐字节空转（每个都 O(n)）。
                    run += len(buf)
                    synced = False
                    recorder.add(direction, bytes(buf), note="bad-size",
                                 confident=False, run=run, synced=False)
                    buf.clear()
                    break
                # ★ 失步后一律降级 —— 法则确定，但**位置**不可信
                recorder.add(direction, bytes(buf[:size]), framing=ladder,
                             confident=(confident and synced), synced=synced)
                run = 0
                del buf[:size]
            tick()
    finally:
        on_exit()


def session_path(base, index):
    """`x.json` + 会话 3 → `x_s3.json`；`base` 里含 `%d` 则直接格式化。"""
    if "%d" in base:
        return base % index
    head, _, tail = base.rpartition(".")
    if head and tail:
        return f"{head}_s{index}.{tail}"
    return f"{base}_s{index}"


def make_dumper(args, recorder, path):
    """落盘动作。会话进行中按 `--dump-every` 秒重抄一次，结束时再抄一次 ——
    客户端卡住/被强杀也不丢证据（原子写：tmp + os.replace）。"""
    started = dt.datetime.now().isoformat(timespec="seconds")
    guard = threading.Lock()

    def dump():
        with guard:
            frames = recorder.snapshot()   # 拷贝后再序列化：绝不边写边被 append
            payload = {
                "provenance": {
                    "tool": "S21-GameServer/tools/gs_wire_proxy.py",
                    "purpose": "GS 金标台架的 live-original 来源（真客户端 ↔ 原版 GameServer）",
                    "listen": args.listen,
                    "upstream": args.upstream,
                    "file": path,
                    "started": started,
                    "stopped": dt.datetime.now().isoformat(timespec="seconds"),
                    "note": "代理只转发不改包；未解析登录包内的账号口令",
                },
                "frames": frames,
            }
            tmp = path + ".tmp"
            with open(tmp, "w", encoding="utf-8") as handle:
                json.dump(payload, handle, ensure_ascii=False, indent=2)
            os.replace(tmp, path)
            inbound = [f for f in frames if f["dir"] == "gs→client"]
            print(f"  已落盘 {path}：{len(frames)} 条，gs→client {len(inbound)} 帧", flush=True)

    return dump


def handle_session(client, peer, upstream, args, recorder, stop, dump, index):
    """一条客户端连接 = 一个会话线程 + 一份独立账本/文件。"""
    recorder.add("session", b"", note=f"#{index} client={peer[0]}:{peer[1]}")
    print(f"  会话 #{index} 来自 {peer[0]}:{peer[1]} → {session_path(args.out, index)}", flush=True)
    closed = threading.Event()
    last_dump = [0.0]
    dumping = [False]        # ★ 2026-10-17：上一个 dump 没跑完就跳过 —— 防线程堆积抢 recorder.lock

    def tick():
        """最小间隔重抄落盘。⚠ 必须另起线程：在转发线程里同步写会把转发钉住几十毫秒，
        而这条隧道对分包到达的节奏敏感（2026-09-19 踩过）。

        ★★ 2026-10-17：加 `dumping` 门。旧版每次 tick 都可能起一个新 dump 线程，
        而 `dump()` → `recorder.snapshot()` 要抢 `recorder.lock` —— **和记账线程抢同一把锁**。
        真客户端会话里 chunk 密集 ⇒ dump 线程堆积 ⇒ 记账更慢 ⇒ 转发被拖死（同 pump 那条根因）。
        """
        if args.dump_every <= 0 or dumping[0]:
            return
        now = time.time()
        if now - last_dump[0] >= args.dump_every:
            last_dump[0] = now
            dumping[0] = True

            def run_dump():
                try:
                    dump()
                finally:
                    dumping[0] = False

            threading.Thread(target=run_dump, name=f"dumper-{index}", daemon=True).start()

    def close_both():
        if closed.is_set():
            return
        closed.set()
        for sock in (client, upstream):
            try:
                sock.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            finally:
                sock.close()

    threads = [
        threading.Thread(target=pump, name=f"s{index}-to-gs",
                         args=(client, upstream, "client→gs", recorder, stop, close_both, tick),
                         daemon=True),
        threading.Thread(target=pump, name=f"s{index}-to-client",
                         args=(upstream, client, "gs→client", recorder, stop, close_both, tick),
                         daemon=True),
    ]
    for t in threads:
        t.start()
    for t in threads:
        while not stop.is_set():
            t.join(0.3)
            if not t.is_alive():
                break
    close_both()
    recorder.add("session", b"", note=f"#{index} closed")
    dump()


def serve(args, stop):
    listener = socket.socket()
    listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    listener.bind((args.listen_host, args.listen_port))
    # 积压要够大：真客户端重连时会**同时**留着多条 socket，串行 accept 会让新连接
    # 停在 backlog 里"TCP 已连上但没人读"，客户端超时后自己关（2026-09-19 踩过）。
    listener.listen(16)
    listener.settimeout(0.5)
    print(f"GS 线况代理 {args.listen_host}:{args.listen_port} → {args.upstream_host}:{args.upstream_port}"
          f"（每会话一份文件，前缀 {args.out}；Ctrl-C 结束）", flush=True)
    sessions = 0
    while not stop.is_set():
        try:
            client, peer = listener.accept()
        except socket.timeout:
            continue
        sessions += 1
        recorder = Recorder()
        dump = make_dumper(args, recorder, session_path(args.out, sessions))
        try:
            client.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        except OSError:
            pass
        try:
            upstream = socket.create_connection((args.upstream_host, args.upstream_port), timeout=5)
            # 代理自己新建的连接默认开着 Nagle —— 它会把小包攒着发，改变对端 recv 的
            # 分包边界与到达节奏；抓包链必须尽量贴近"直连"的形状（2026-09-19 踩过）。
            upstream.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        except OSError as exc:
            recorder.add("session", b"", note=f"#{sessions} 上游连接失败 {exc}")
            print(f"  会话 #{sessions} 上游连接失败：{exc}", flush=True)
            client.close()
            dump()
            continue
        threading.Thread(target=handle_session, name=f"session-{sessions}", daemon=True,
                         args=(client, peer, upstream, args, recorder, stop, dump, sessions)).start()
    listener.close()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--listen", default="127.0.0.1:55999")
    ap.add_argument("--upstream", default="127.0.0.1:55901")
    ap.add_argument("--out", default="live_capture.json",
                    help="输出文件前缀；实际每会话写一份（自动插 _sN，或用 %%d 占位）")
    ap.add_argument("--max-seconds", type=float, default=0,
                    help="到点自动收摊（0 = 一直跑到 Ctrl-C）；无人值守自测时用")
    ap.add_argument("--dump-every", type=float, default=10.0,
                    help="会话进行中最小落盘间隔秒数（0 = 只在会话结束时落盘）")
    args = ap.parse_args()

    def split(spec):
        host, _, port = spec.partition(":")
        return host, int(port)

    args.listen_host, args.listen_port = split(args.listen)
    args.upstream_host, args.upstream_port = split(args.upstream)

    stop = threading.Event()
    watchdog = None
    if args.max_seconds > 0:
        watchdog = threading.Timer(args.max_seconds, stop.set)
        watchdog.daemon = True
        watchdog.start()
    signal.signal(signal.SIGINT, lambda _a, _b: stop.set())
    try:
        serve(args, stop)
    finally:
        if watchdog:
            watchdog.cancel()
    return 0


if __name__ == "__main__":
    sys.exit(main())
