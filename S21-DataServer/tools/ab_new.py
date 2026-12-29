# -*- coding: utf-8 -*-
"""
A/B 对拍: 同一 DEVS 帧分别发原版 DataServer(55960) 与重写版(55961), 逐字节比对回包。
覆盖 2026-09-14 四批新实装的读侧项(回包型)。
用法: python ab_new.py [--live]   (不带 --live 只列用例)
"""
import socket, struct, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')

ORIG = ('127.0.0.1', 55960)
REWR = ('127.0.0.1', 55961)

def frame(head, sub, body, tag7=0):
    total = 10 + len(body)
    return bytes([0x38]) + struct.pack('<i', total) + bytes([0xF9, sub, tag7, head, 0]) + body

def pad(b, n, fill=0xAB):
    return (b + bytes([fill]) * n)[:n]

def s(x, n):
    return x.encode('ascii')[:n].ljust(n, b'\x00')

def i32(v): return struct.pack('<i', v)
def u16(v): return struct.pack('<H', v)
def i64(v): return struct.pack('<q', v)

# 用例: (name, head, reqsub, body)
CASES = [
    # 0xF8 亚卡族
    ('0xF8/2A GuildJoinSelect',      0xF8, 0x2A, s('MuCastle', 12) + u16(77)),
    ('0xF8/3B GuildGroupNum',        0xF8, 0x3B, s('MuCastle', 12) + u16(88)),
    ('0xF8/45 RegisteredMemberCnt',  0xF8, 0x45, u16(66) + i32(101)),
    ('0xF8/4D MarkCntSelect',        0xF8, 0x4D, u16(66) + i32(101)),
    ('0xF8/51 MarkRank',             0xF8, 0x51, u16(66) + i32(101)),
    ('0xF8/54 IsTopRank',            0xF8, 0x54, u16(66) + i32(101)),
    ('0xF8/FB AllMarkCnt',           0xF8, 0xFB, b''),
    ('0xF8/E5 AllJoinUser',          0xF8, 0xE5, b''),
    # 0xFB ITL 族
    ('0xFB/A6 GuildRank',            0xFB, 0xA6, b''),
    ('0xFB/A7 Tournament',           0xFB, 0xA7, bytes([2])),
    ('0xFB/A9 GetRewardList',        0xFB, 0xA9, b''),
    ('0xFB/AB GuildCnt',             0xFB, 0xAB, s('MuCastle', 11) + i32(555)),
    ('0xFB/AC UserEnterCnt',         0xFB, 0xAC, s('test123', 11) + i32(555) + i32(1)),
    # 0xFC DSF 族
    ('0xFC/00 CanPartyEnter',        0xFC, 0x00, i32(7) + s('acct1', 11) + s('name1', 11) + s('acct2', 11) + s('name2', 11) + bytes([5]) + bytes([1, 2, 3])),
    ('0xFC/07 GetReward',            0xFC, 0x07, s('test123', 11) + s('testchar', 11) + i32(1) + i32(2) + bytes([3, 4]) + i32(9)),
    # 0xBC 狩猎
    ('0xBC/10 HuntingRecordLoad',    0xBC, 0x10, bytes(36) + u16(2) + i64(2)),
    ('0xBC/14 LoadCurrent',          0xBC, 0x14, s('testchar', 11) + s('test123', 11) + bytes(4) + u16(2) + i32(3) + bytes([4,5,6,7]) + i64(2)),
]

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
                    if len(b) < 65535:
                        # 尝试再读一次, 短超时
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

def main():
    live = '--live' in sys.argv
    print(f'{"case":34} {"orig(resp)":22} {"rewr(resp)":22} verdict')
    print('-' * 96)
    for name, head, sub, body in CASES:
        pkt = frame(head, sub, body)
        if not live:
            print(f'{name:34} {"-":22} {"-":22} (dry)')
            continue
        r1 = send(ORIG, pkt)
        r2 = send(REWR, pkt)
        h1 = (r1[:10].hex() + f' len={len(r1)}') if not r1.startswith(b'__ERR__') else r1.decode()[:30]
        h2 = (r2[:10].hex() + f' len={len(r2)}') if not r2.startswith(b'__ERR__') else r2.decode()[:30]
        if r1 == r2:
            v = 'MATCH'
        elif r1.startswith(b'__ERR__') or r2.startswith(b'__ERR__'):
            v = 'ERR'
        else:
            v = 'DIFF'
        print(f'{name:34} {h1:22} {h2:22} {v}')

if __name__ == '__main__':
    main()
