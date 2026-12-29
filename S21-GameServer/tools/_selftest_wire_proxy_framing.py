#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""`gs_wire_proxy.py` 的**分帧法则**回归（2026-09-19 二修）。

为什么必须有这条：旧版把 C2/C3 配反了（写成「C1/C2 短、C3/C4 长」——OpenMU 的奇偶规则），
而本机是「**C1/C3 短、C2/C4 长**」。这个错误**不报错**，只会把裸字节切成看似合法的假帧
—— 本项目曾据此假切片写下三条关于 `0xFE` 通道的结论，全部作废。
所以法则必须由**测试**钉住，不能只靠注释。

权威依据：原版 GS 收包 `sub_14048DC70` 的两个位测试
    `(h + 63) & 0xFD == 0` ⇒ h ∈ {0xC1, 0xC3} → 1 字节长度 @[1]，head @[2]
    `(h + 62) & 0xFD == 0` ⇒ h ∈ {0xC2, 0xC4} → 2 字节大端长度 @[1..2]，head @[3]
以及 `0xFE` 帧层 `sub_14005CF70`（最小 6、帧[4..5] 大端 u16、负载自帧[6]）。

跑法：python S21-GameServer/tools/_selftest_wire_proxy_framing.py
"""
import os
import struct
import sys

TOOLS = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(TOOLS, "gs_wire_proxy.py")

# 变异测试的前提是「跑的就是眼前这份源码」：直接 compile+exec，绕开 __pycache__。
# （同 _selftest_wire_proxy_forward.py 的教训：陈旧 .pyc 会让变异检查失真。）
import types  # noqa: E402

mod = types.ModuleType("gs_wire_proxy_under_test")
mod.__file__ = SRC
with open(SRC, "r", encoding="utf-8") as handle:
    exec(compile(handle.read(), SRC, "exec"), mod.__dict__)  # noqa: S102

frame_size = mod.frame_size
decode_lua_frame = mod.decode_lua_frame

failures = []


def check(cond, label):
    if cond:
        print(f"  ok   {label}")
    else:
        print(f"  FAIL {label}")
        failures.append(label)


print("① 分帧法则：C1/C3 = 1 字节长度 @[1]；C2/C4 = 2 字节大端长度 @[1..2]")

# C1：长度 0x18 = 24（实测客户端登录帧 `c1 18 f1 01 …` 正好 24 字节）
r = frame_size(0xC1, bytes([0xC1, 0x18, 0xF1, 0x01]))
check(r is not None and r[0] == 24 and r[1] == "c1/c3-1B",
      f"C1 → 1 字节长度 24（got {r}）")

# C3：也是 1 字节长度 —— 旧版把它当 2 字节大端，是本次修掉的核心错误
r = frame_size(0xC3, bytes([0xC3, 0x8C, 0xA0, 0x07]))
check(r is not None and r[0] == 0x8C and r[1] == "c1/c3-1B",
      f"C3 → 1 字节长度 0x8C=140（旧版会读成 0x8CA0；got {r}）")

# C2：2 字节大端 —— 旧版把它当 1 字节，是另一个方向的错
r = frame_size(0xC2, bytes([0xC2, 0x01, 0x2C, 0xFE]))
check(r is not None and r[0] == 0x012C and r[1] == "c2/c4-2B-BE",
      f"C2 → 2 字节大端 0x012C=300（旧版会读成 0x01=1；got {r}）")

# C4：也是 2 字节大端
r = frame_size(0xC4, bytes([0xC4, 0x00, 0x40, 0x00]))
check(r is not None and r[0] == 0x40 and r[1] == "c2/c4-2B-BE",
      f"C4 → 2 字节大端 0x0040=64（got {r}）")

print("② 端序必须是**大端**（不是小端）")
# 用一组大小端会给出不同结果的字节：0x01 0x2C → BE=300, LE=0x2C01=11265
r = frame_size(0xC2, bytes([0xC2, 0x01, 0x2C]))
check(r is not None and r[0] == 300,
      f"C2 长度按大端解（BE=300, LE 会是 11265；got {r[0] if r else None}）")

print("③ 未知头一律 None（绝不猜）")
for bad in (0x5A, 0x00, 0x38, 0xFF, 0xFE, 0xC0, 0xC5):
    check(frame_size(bad, bytes([bad, 0x10, 0x20, 0x30])) is None,
          f"未知头 0x{bad:02X} → None")

print("④ 数据不足时返回 None（等更多字节，不猜）")
check(frame_size(0xC1, bytes([0xC1])) is None, "C1 仅 1 字节 → None")
check(frame_size(0xC2, bytes([0xC2, 0x01])) is None, "C2 仅 2 字节 → None")
check(frame_size(0xC2, bytes([0xC2, 0x01, 0x2C])) is not None, "C2 3 字节 → 可解")

print("⑤ ★ 0xFE Lua 包通道帧：C2 <len> FE <u16BE> <payload>")
# 造一条真形状的 0xFE 帧：总长 = 6 + 5 = 11 ⇒ C2 00 0B FE 12 34 <5B payload>
payload = b"\xde\xad\xbe\xef\x01"
frame = bytes([0xC2, 0x00, 0x0B, 0xFE, 0x12, 0x34]) + payload
lua = decode_lua_frame(frame)
check(lua is not None, "0xFE 帧被识别")
if lua:
    check(lua["head"] == 0xFE, f"head = 0xFE（got 0x{lua['head']:02X}）")
    check(lua["sub_header"] == 0x1234,
          f"sub_header = 帧[4..5] 大端 = 0x1234（got 0x{lua['sub_header']:04X}）")
    check(lua["payload"] == payload,
          f"payload = 帧[6..] = {payload.hex()}（got {lua['payload'].hex()}）")

print("⑥ 0xFE 帧的最小长度门 = 6（原版 `if (n6 < 6) return 0`）")
check(decode_lua_frame(bytes([0xC2, 0x00, 0x06, 0xFE, 0x00, 0x00])) is not None,
      "恰好 6 字节 → 可识别（空负载）")
check(decode_lua_frame(bytes([0xC2, 0x00, 0x05, 0xFE, 0x00])) is None,
      "5 字节 → 不识别")

print("⑦ 非 0xFE 的帧不被误认为 Lua 帧")
check(decode_lua_frame(bytes([0xC2, 0x00, 0x0B, 0x22, 0x12, 0x34, 1, 2, 3, 4, 5])) is None,
      "head=0x22 → 不是 Lua 帧")

print("⑧ ★ head 位置随外层头而定（C1/C3 → [2]，C2/C4 → [3]）")
# C1 形状的 0xFE 帧：head 在 [2]
c1_fe = bytes([0xC1, 0x0B, 0xFE, 0x00, 0x12, 0x34, 1, 2, 3, 4, 5])
lua_c1 = decode_lua_frame(c1_fe)
check(lua_c1 is not None and lua_c1["head"] == 0xFE,
      "C1 形状也能识别（head 在 [2]）")
check(decode_lua_frame(bytes([0xC1, 0x0B, 0x22, 0x00, 0x12, 0x34, 1, 2, 3, 4, 5])) is None,
      "C1 且 [2]≠0xFE → 不是 Lua 帧")

print("⑨ ★ 变异校验：把法则改回旧版（C2/C3 互换）必须红")
# 直接对法则做一次「假想旧版」对照，证明上面的断言确实有区分力
def old_law(head, buf):
    if head in (0xC1, 0xC2):
        return buf[1]
    if head in (0xC3, 0xC4):
        return struct.unpack_from(">H", buf, 1)[0]
    return None

c3_old = old_law(0xC3, bytes([0xC3, 0x8C, 0xA0, 0x07]))
c3_new = frame_size(0xC3, bytes([0xC3, 0x8C, 0xA0, 0x07]))[0]
check(c3_old != c3_new,
      f"C3 上旧法则({c3_old}) ≠ 新法则({c3_new}) ⇒ 断言有区分力")
c2_old = old_law(0xC2, bytes([0xC2, 0x01, 0x2C]))
c2_new = frame_size(0xC2, bytes([0xC2, 0x01, 0x2C]))[0]
check(c2_old != c2_new,
      f"C2 上旧法则({c2_old}) ≠ 新法则({c2_new}) ⇒ 断言有区分力")

print()
if failures:
    print("FAIL")
    for line in failures:
        print("  -", line)
    sys.exit(1)
print("PASS 分帧法则（C1/C3 短 · C2/C4 长 · 大端）+ 0xFE 帧识别 + 未知头不猜")
