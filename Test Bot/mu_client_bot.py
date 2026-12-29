# -*- coding: utf-8 -*-
"""MUDEVS S21 原生栈协议机器人 · 底层加密/会话腿（Test Bot 的 L0-L1 层）。

用法示例见 bottom 的 demo()；帧级 API 与场景脚本见同目录 bot_frames.py。
不打扰真人玩家：按客户端 wire 协议驱动 GS，产生真 GS→DS 业务流量。

完整登录链(2026-10-31 对原生 MUPAK 栈实测打通；2026-11-04 复验重写侧 55911 同链可用):
  CS(44405): C1 04 00 01 问候 → C1 4E 01 FF HWID(74B XOR[FD,48,FF],尾部明文补 NUL) →
             C1 04 F4 06 服务列表 → C1 05/06 F4 03 <idLO> 选服(回 22B addr+port)
  GS(55901): 仿射迎宾(含版本 "10405") → C1 4E 01 FF HWID 帧(内码 F3/FF) →
             C3 信封登录(wire 4D,链解码后 sub 03;账号/密码 10B 各自明文补 NUL 后按
             [FC,CF,AB] 字段异或;[38..59)=21B 票据 = ServerVersion 去点 + ServerSerial,
             即 "10405TbYehR2hFUPBKgZj" — 来源 GS 的 GameServerInfo - Common.dat,
             比对对象 = GS 内存全局 DAT_1444D428C..,由 sub_14043FB70 启动时装填) →
             C1 04 01 02 角色列表(wire 01→内码 F3) → C1 0C 01 26 <name 8B> 选角

密码层 = S21-GameServer/src/TransportCipher.cs 的 Python 移植(仿射/DESX/XOR32 链)。
⚠ 同源提醒：本文件 = 重写侧 cipher 的移植 ⇒ 上行可被原版当独立 oracle 验，
   下行解码与重写侧同源，不能自证“真客户端能解”。
⚠ 账号需 MEMB_INFO + AccountCharacter(GameID1) + MEMB_STAT 三表齐(经 DS 校验)。
"""
import socket, time
from cryptography.hazmat.decrepit.ciphers.algorithms import TripleDES
from cryptography.hazmat.primitives.ciphers import Cipher, modes

OUTER_A, OUTER_B = 0xDB, 0xC0
DESX_K = bytes([0x65, 0xF4, 0xAC, 0x3F, 0x71, 0xF2, 0x7B, 0xCE])
DESX_X1 = bytes([0x0C, 0xB0, 0x66, 0xCC, 0xEF, 0x92, 0x8C, 0x5C])
DESX_X3 = bytes(8)
XOR32 = bytes([0xAB, 0x11, 0xCD, 0xFE, 0x18, 0x23, 0xC5, 0xA3,
               0xCA, 0x33, 0xC1, 0xCC, 0x66, 0x67, 0x21, 0xF3,
               0x32, 0x12, 0x15, 0x35, 0x29, 0xFF, 0xFE, 0x1D,
               0x44, 0xEF, 0xCD, 0x41, 0x26, 0x3C, 0x4E, 0x4D])
FIELD_KEY = bytes([0xFC, 0xCF, 0xAB])
HWID_KEY = bytes([0xFD, 0x48, 0xFF])
VERSION_SERIAL_TICKET = b"10405TbYehR2hFUPBKgZj"   # ServerVersion 去点 + ServerSerial

_des_enc = Cipher(TripleDES(DESX_K * 3), modes.ECB()).encryptor
_des_dec = Cipher(TripleDES(DESX_K * 3), modes.ECB()).decryptor


def des_ecb(data: bytes, decrypt: bool = False) -> bytes:
    # 24B 密钥形式（K+K+K）= cryptography 50 之前 8B 单密钥的等价写法：
    # 8B 已被标记为新版本移除，实测两者密文逐字节相同（DES-EDE, K1=K2=K3）。
    c = Cipher(TripleDES(DESX_K * 3), modes.ECB())
    if decrypt:
        d = c.decryptor(); return d.update(data) + d.finalize()
    e = c.encryptor(); return e.update(data) + e.finalize()


def outer_encode(plain: bytes) -> bytes:
    return bytes(((p + OUTER_B) ^ OUTER_A) & 0xFF for p in plain)


def outer_decode(wire: bytes) -> bytes:
    return bytes(((c ^ OUTER_A) - OUTER_B) & 0xFF for c in wire)


def chain_encode(frame: bytearray) -> bytearray:
    start = 2 if frame[0] in (0xC1, 0xC3) else 3
    for i in range(start + 1, len(frame)):
        frame[i] ^= (frame[i - 1] ^ XOR32[i % 32]) & 0xFF
    return frame


def desx_encrypt_block(plain8: bytes) -> bytes:
    t = bytes(p ^ x for p, x in zip(plain8, DESX_X1))
    c = des_ecb(t)
    return bytes(x ^ x3 for x, x3 in zip(c, DESX_X3))


def envelope_encode(payload: bytes, counter: int = 0) -> bytes:
    total = 1 + len(payload)
    pad = 8 - (total % 8) or 8
    plain = bytearray(total + pad)
    plain[0] = counter
    plain[1:1 + len(payload)] = payload
    for i in range(total, len(plain)):
        plain[i] = pad
    cipher = b"".join(desx_encrypt_block(bytes(plain[i:i + 8])) for i in range(0, len(plain), 8))
    return bytes([0xC3, 2 + len(cipher) + 1]) + cipher + bytes([pad])


def envelope_decode(wire: bytes) -> bytes:
    hdr = 2 if wire[0] == 0xC3 else 3
    body = wire[hdr:]
    pad = body[-1]
    cipher = body[:-1]
    out = bytearray()
    for i in range(0, len(cipher), 8):
        t = bytes(c ^ x3 for c, x3 in zip(cipher[i:i + 8], DESX_X3))
        p = bytearray(des_ecb(t, decrypt=True))
        for j in range(8):
            p[j] ^= DESX_X1[j]
        out.extend(p)
    return bytes(out[1:len(out) - pad])


def encode_client_frame(c1form: bytes) -> bytes:
    """非登录上行:C1 形明文 → 链编码 → 仿射。"""
    frame = bytearray(c1form)
    chain_encode(frame)
    return outer_encode(bytes(frame))


def build_hwid_frame(hwid: str) -> bytes:
    hw = bytearray(78)
    hw[0], hw[1], hw[2], hw[3] = 0xC1, 0x4E, 0x01, 0xFF
    for i, ch in enumerate(hwid.encode() + b"\0" * 3):
        hw[4 + i] = ch ^ HWID_KEY[i % 3]
    return bytes(hw)


def build_login_frame(account: str, password: str, ip: str = "127.0.0.1",
                      ticket: bytes = VERSION_SERIAL_TICKET) -> bytes:
    lg = bytearray(60)
    lg[0], lg[1], lg[2], lg[3] = 0xC1, 60, 0x4D, 0x03
    a = account.encode().ljust(10, b"\0")
    p = password.encode().ljust(10, b"\0")
    for i in range(10):
        lg[4 + i] = a[i] ^ FIELD_KEY[i % 3]
        lg[14 + i] = p[i] ^ FIELD_KEY[i % 3]
    lg[28:38] = ip.encode()[:9] + b"\0"
    lg[38:59] = ticket
    chain_encode(lg)
    return outer_encode(envelope_encode(bytes(lg[2:])))


def cs_select_server(server_id: int, host: str = "127.0.0.1", port: int = 44405,
                     hwid: str = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"):
    """CS 腿:问候→HWID→列表→选服,返回 (addr, port)。"""
    sock = socket.create_connection((host, port), timeout=5)

    def rf(timeout=3):
        sock.settimeout(timeout)
        buf = bytearray()
        try:
            while True:
                while len(buf) < 3:
                    c = sock.recv(3 - len(buf))
                    if not c:
                        return bytes(buf)
                    buf.extend(c)
                if buf[0] in (0xC1, 0xC3):
                    need = buf[1]
                elif buf[0] in (0xC2, 0xC4):
                    need = (buf[1] << 8) | buf[2]
                else:
                    buf.pop(0); continue
                while len(buf) < need:
                    c = sock.recv(need - len(buf))
                    if not c:
                        return bytes(buf)
                    buf.extend(c)
                return bytes(buf)
        except socket.timeout:
            return bytes(buf)

    rf()                                       # greeting
    plain = bytearray(74)
    for i, ch in enumerate(hwid.encode() + b"\0" * 3):
        plain[i] = ch ^ HWID_KEY[i % 3]
    sock.sendall(bytes([0xC1, 0x4E, 0x01, 0xFF]) + bytes(plain))
    rf(1)                                      # (无回)
    sock.sendall(bytes([0xC1, 0x04, 0xF4, 0x06]))
    rf(); rf(1)                                # list + companion
    sock.sendall(bytes([0xC1, 0x05, 0xF4, 0x03, server_id]))
    rep = rf(3)
    assert rep[:4] == bytes([0xC1, 0x16, 0xF4, 0x03]), rep.hex()
    addr = rep[4:20].split(b"\0")[0].decode()
    port2 = int.from_bytes(rep[20:22], "little")
    sock.close()
    return addr, port2


class GsClient:
    def __init__(self, host="127.0.0.1", port=55901):
        self.sock = socket.create_connection((host, port), timeout=8)
        self.buf = bytearray()

    def _recv(self, timeout=5):
        self.sock.settimeout(timeout)
        try:
            chunk = self.sock.recv(65536)
        except socket.timeout:
            return False
        if not chunk:
            raise ConnectionError("GS closed")
        self.buf.extend(chunk)
        return True

    def read_frame(self, timeout=5) -> bytes:
        """收一帧并解码到 C1 形明文(下行无链,信封拆开)。"""
        while True:
            while len(self.buf) < 3:
                if not self._recv(timeout):
                    raise TimeoutError("read timeout")
            probe = outer_decode(bytes(self.buf[:3]))
            if probe[0] in (0xC1, 0xC3):
                need = probe[1]
            elif probe[0] in (0xC2, 0xC4):
                need = (probe[1] << 8) | probe[2]
            else:
                self.buf.pop(0); continue
            while len(self.buf) < need:
                if not self._recv(timeout):
                    raise TimeoutError("need %d got %d" % (need, len(self.buf)))
            wire = bytes(self.buf[:need])
            del self.buf[:need]
            plain = outer_decode(wire)
            if plain[0] in (0xC3, 0xC4):
                payload = envelope_decode(plain)
                if 2 + len(payload) <= 255:
                    return bytes([0xC1, 2 + len(payload)]) + payload
                return bytes([0xC2, (2 + len(payload)) >> 8, (2 + len(payload)) & 0xFF]) + payload
            return plain

    def send(self, wire: bytes):
        self.sock.sendall(wire)

    def send_plain(self, c1form: bytes):
        self.send(encode_client_frame(c1form))

    def login(self, account: str, password: str, hwid: str) -> None:
        self.send(encode_client_frame(build_hwid_frame(hwid)))
        time.sleep(0.3)
        self.send(build_login_frame(account, password))
        rep = self.read_frame(6)
        if rep[:5] != bytes([0xC1, 0x05, 0x22, 0xFE, 0x01]):
            # 第 5 字节是结果码：0x01 = 成功，0x03 = 账号**已在游戏内**（双开同号 / 上个会话没断干净）
            code = rep[4] if len(rep) >= 5 else None
            hint = {0x03: "账号已在游戏内（等旧会话超时或换号）",
                    0x00: "账号/密码错或被封",
                    0x02: "密码错"}.get(code, "未知结果码")
            raise RuntimeError(f"login rejected: code={code} ({hint}) frame={rep.hex(' ')}")

    def select_char(self, name: str):
        self.send_plain(bytes([0xC1, 0x04, 0x01, 0x02]))     # 角色列表
        self.read_frame(6)
        sel = bytearray([0xC1, 0x0C, 0x01, 0x26])
        sel.extend(name.encode().ljust(8, b"\0"))
        self.send_plain(bytes(sel))

    def drain(self, seconds: float, on_frame=None) -> int:
        total = 0
        deadline = time.time() + seconds
        while time.time() < deadline:
            try:
                fr = self.read_frame(timeout=max(0.3, deadline - time.time()))
            except (TimeoutError, ConnectionError):
                break
            total += len(fr)
            if on_frame:
                on_frame(fr)
        return total

    def close(self):
        try:
            self.sock.close()
        except Exception:
            pass


def demo():
    addr, port = cs_select_server(20)
    print("CS: server 20 ->", addr, port)
    gc = GsClient("127.0.0.1", 55901)
    try:
        gc.read_frame(3)                                   # 迎宾
        gc.login("robot", "1111", "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01")
        print("login ok")
        gc.select_char("bot1")
        n = gc.drain(8)
        print("in-game burst:", n, "bytes")
        gc.close()
    finally:
        gc.close()


if __name__ == "__main__":
    demo()
