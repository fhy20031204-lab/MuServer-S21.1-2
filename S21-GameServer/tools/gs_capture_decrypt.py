#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 `gs_wire_proxy.py` 采集件（真客户端 ↔ 原版 GS）解密成**明文帧时间线** —— 金标台架的 live-original 来源。

第九十七轮定案的客户端↔GS 线路密码（全链一手，证据链见 `.ida-mcp/_r97_s2c_cipher_recon.md`）：

  ① 外层仿射（对 C1/C2/C3/C4 全帧生效，`sub_1404DFB80`）：
       wire = A ^ (B + plain)      A = 0xDB, B = 0xC0（运行期写入，09-25 只读 RPM 实测）
       逆变换 p = (c ^ A) - B      —— 0x1B 长串 = 明文零；5A/59/58 前导 = C1/C2/C3 标记
  ② C3/C4 信封（`sub_14048E420` 发送组装 / `sub_14048DC70` DataRecv 解开）：
       [C3][1B 线长][DESX 块×n][垫数] / [C4][2B 大端线长]…
       DESX 块 = 8B 明文 → 8B 密文（CryptoPP DES-XEX3 / ECB，24B 键），
       明文首块 [0] = 会话计数器（byte_14A094FC9[16×槽]，逐包递增），明文 [1..] = 原始帧体，
       帧尾最后一字节 = 垫数字节。
  ③ C1/C2 = 直通不加密。

  24B DES-XEX3 键（sub_14040DC30 构造函数 v3||v4，RPM 实测解密自证）：
       x1 = 0c b0 66 cc ef 92 8c 5c   （pre-whitening）
       k  = 65 f4 ac 3f 71 f2 7b ce   （DES key）
       x3 = 00 × 8                    （post-whitening）
     P = D_k(C ^ x3) ^ x1。

用法：
    python tools/gs_capture_decrypt.py docs/live_capture_客户端_2026-09-19.json --out 明文.json
    python tools/gs_capture_decrypt.py <采集件> --dir gs→client   # 默认双向
退出码 0；--stats 只打帧族分布。
"""
import argparse, io, json, struct, sys
from collections import Counter

try:
    from Crypto.Cipher import DES  # pycryptodome
except ImportError:
    print("需要 pycryptodome：python -m pip install pycryptodome")
    raise SystemExit(2)

# ★ 运行期常量（2026-09-25 只读 RPM 自运行中原版 GS，探针 _r97c_read_gs_keys.py 留档）
OUTER_A = 0xDB
OUTER_B = 0xC0
DESX_X1 = bytes.fromhex("0cb066ccef928c5c")
DESX_K = bytes.fromhex("65f4ac3f71f27bce")
DESX_X3 = bytes.fromhex("0000000000000000")

INV = bytes(((c ^ OUTER_A) - OUTER_B) & 0xFF for c in range(256))
_DES = DES.new(DESX_K, DES.MODE_ECB)

# ③ XOR 链（仅上行帧体，sub_14040E000）：buf[i] ^= buf[i-1] ^ key[i%32]，head 不动。
#    key = MU_XOR32_DEFAULT_KEY（mu_crypto 同源），RPM 实测 @ 0x14A07BDE0（= &qword_14A07A7E8 + 5624）。
XOR32_KEY = bytes.fromhex("ab11cdfe1823c5a3ca33c1cc666721f33212153529fffe1d44efcd41263c4e4d")


def chain_decode(frame: bytes) -> bytes:
    """上行 C1/C2 帧（含 C3/C4 DESX 解密后的重构帧）的 XOR 链解码 —— head [2] 不在链内。"""
    b = bytearray(frame)
    v3 = 2 if b[0] in (0xC1, 0xC3) else 3
    for i in range(len(b) - 1, v3, -1):
        b[i] ^= b[i - 1] ^ XOR32_KEY[i % 32]
    return bytes(b)


def desx_decrypt_block(blk: bytes) -> bytes:
    return bytes(a ^ b for a, b in zip(
        _DES.decrypt(bytes(a ^ b for a, b in zip(blk, DESX_X3))), DESX_X1))


def inverse_outer(data: bytes) -> bytes:
    return bytes(INV[c] for c in data)


def reframe(stream: bytes):
    """按 sub_14048DC70 的分帧法则切帧（C1/C3→1B 长，C2/C4→2B 大端）。"""
    frames, pos, n = [], 0, len(stream)
    while pos < n:
        m = stream[pos]
        if m in (0xC1, 0xC3):
            if pos + 2 > n:
                return frames, "trunc@%d" % pos
            ln = stream[pos + 1]
            if ln < 3 or pos + ln > n:
                return frames, "overrun@%d(%02X/%d)" % (pos, m, ln)
            frames.append((m, stream[pos:pos + ln])); pos += ln
        elif m in (0xC2, 0xC4):
            if pos + 3 > n:
                return frames, "trunc@%d" % pos
            ln = (stream[pos + 1] << 8) | stream[pos + 2]
            if ln < 4 or pos + ln > n:
                return frames, "overrun@%d(%02X/%d)" % (pos, m, ln)
            frames.append((m, stream[pos:pos + ln])); pos += ln
        else:
            return frames, "desync@%d(%02X)" % (pos, m)
    return frames, "ok"


def decrypt_frame(m: int, wire: bytes):
    """返回 (head, sub, plain_hex, counter, notes)；C1/C2 直通，C3/C4 过 DESX。"""
    if m in (0xC1, 0xC2):
        head = wire[2] if m == 0xC1 else wire[3]
        sub = (wire[3] if len(wire) > 3 else 0) if m == 0xC1 else (wire[4] if len(wire) > 4 else 0)
        return head, sub, wire.hex(" "), None, ""
    hs = 2 if m == 0xC3 else 3
    body = wire[hs:]
    if len(body) < 9 or (len(body) - 1) % 8 != 0:
        return None, None, "", None, "bad-envelope-len"
    pad = body[-1]
    if pad > 8:
        return None, None, "", None, "bad-pad"
    dec = b"".join(desx_decrypt_block(body[i:i + 8]) for i in range(0, len(body) - 1, 8))
    counter = dec[0]
    payload = dec[1:len(dec) - pad]
    if not payload:
        return None, None, "", counter, "empty"
    return payload[0], (payload[1] if len(payload) > 1 else 0), payload.hex(" "), counter, ""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("capture")
    ap.add_argument("--out", default="", help="明文帧时间线 JSON 输出路径")
    ap.add_argument("--dir", default="both", choices=("both", "up", "down"))
    ap.add_argument("--stats", action="store_true", help="只打帧族分布")
    a = ap.parse_args()

    doc = json.load(io.open(a.capture, encoding="utf-8"))
    sess, streams = 0, {}
    up, dn = "client\u2192gs", "gs\u2192client"
    for f in doc["frames"]:
        if f["dir"] == "session":
            sess += 1
            continue
        if f["dir"] in (up, dn):
            streams.setdefault((sess, f["dir"]), []).append(bytes.fromhex(f["hex"]))

    out_frames, stats = [], Counter()
    for (sn, dirn), chunks in sorted(streams.items()):
        raw = b"".join(chunks)
        # ★ 每条流做「原样 / 逆变换」双解析取优：登录握手前缀是明文、其后的流量被外层仿射盖住
        #   （sess 只到登录就断的连接 = 全明文；完整会话 = 全变换），混合前缀流取帧数多的一侧。
        frames_r, status_r = reframe(raw)
        frames_t, status_t = reframe(inverse_outer(raw))
        if len(frames_t) >= len(frames_r):
            frames, status, mode = frames_t, status_t, "decoded"
        else:
            frames, status, mode = frames_r, status_r, "raw"
        if status != "ok":
            print("⚠ sess%d %s [%s]: %s（流尾未成帧属采集截断，不影响已成帧部分）" % (sn, dirn, mode, status))
        for m, wire in frames:
            head, sub, hexs, counter, note = decrypt_frame(m, wire)
            tag = "C%d" % (m - 0xC0)
            stats["%s(%02X)%s" % (tag, head if head is not None else 0, "*DESX" if counter is not None else "")] += 1
            out_frames.append({"session": sn, "dir": dirn, "marker": tag,
                               "head": head, "sub": sub, "counter": counter,
                               "note": note, "hex": hexs})
    for k, v in sorted(stats.items(), key=lambda kv: -kv[1]):
        print("%-14s x%d" % (k, v))
    if a.out:
        json.dump({"provenance": {"source": a.capture, "tool": "gs_capture_decrypt.py",
                                  "outer": "A=%02X B=%02X" % (OUTER_A, OUTER_B),
                                  "desx": "x1=%s k=%s x3=%s" % (DESX_X1.hex(), DESX_K.hex(), DESX_X3.hex())},
                   "frames": out_frames},
                  io.open(a.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
        print("明文时间线 → %s（%d 帧）" % (a.out, len(out_frames)))


if __name__ == "__main__":
    main()
