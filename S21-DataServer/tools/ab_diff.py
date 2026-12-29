# -*- coding: utf-8 -*-
# 深挖 DIFF 用例: 打印双方回包完整 hex + 差异字节位置
import socket, struct, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')

ORIG = ('127.0.0.1', 55960)
REWR = ('127.0.0.1', 55961)

def frame(head, sub, body, tag7=0):
    total = 10 + len(body)
    return bytes([0x38]) + struct.pack('<i', total) + bytes([0xF9, sub, tag7, head, 0]) + body

def send(addr, data, timeout=8):
    try:
        with socket.create_connection(addr, timeout=timeout) as sk:
            sk.sendall(data)
            sk.settimeout(timeout)
            chunks = []
            try:
                while True:
                    b = sk.recv(65535)
                    if not b:
                        break
                    chunks.append(b)
                    sk.settimeout(1.2)
                    b2 = sk.recv(65535)
                    if not b2:
                        break
                    chunks.append(b2)
                    break
            except socket.timeout:
                pass
            return b''.join(chunks)
    except Exception as e:
        return b'__ERR__:' + str(e).encode()

def s(x, n): return x.encode('ascii')[:n].ljust(n, b'\x00')
def i32(v): return struct.pack('<i', v)
def u16(v): return struct.pack('<H', v)
def i64(v): return struct.pack('<q', v)

CASES = [
    ('0xF8/51 MarkRank',        0xF8, 0x51, u16(66) + i32(101)),
    ('0xF8/54 IsTopRank',       0xF8, 0x54, u16(66) + i32(101)),
    ('0xFB/AB GuildCnt',        0xFB, 0xAB, s('MuCastle', 11) + i32(555)),
    ('0xFC/00 CanPartyEnter',   0xFC, 0x00, i32(7) + s('acct1', 11) + s('name1', 11) + s('acct2', 11) + s('name2', 11) + bytes([5]) + bytes([1,2,3])),
]

for name, head, sub, body in CASES:
    pkt = frame(head, sub, body)
    r1 = send(ORIG, pkt)
    r2 = send(REWR, pkt)
    print('=====', name, 'len1=', len(r1), 'len2=', len(r2))
    print(' orig:', r1.hex())
    print(' rewr:', r2.hex())
    n = max(len(r1), len(r2))
    diffs = [(i, r1[i] if i < len(r1) else None, r2[i] if i < len(r2) else None)
             for i in range(n) if (r1[i] if i < len(r1) else None) != (r2[i] if i < len(r2) else None)]
    print(' diff:', [(i, hex(a) if a is not None else None, hex(b) if b is not None else None) for i, a, b in diffs][:30])
    print()
