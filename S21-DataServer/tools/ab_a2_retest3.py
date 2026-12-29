# -*- coding: utf-8 -*-
# 0xFB/A2 复测 v3: 测试字段按"包偏移"精确放置（body 下标 = 包偏移 - 10）
import io, sys, socket, struct, subprocess, time
import os
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
import os
_DB_PASS = os.environ.get('MU_DB_PASS', '')
if not _DB_PASS:
    sys.exit('缺少环境变量 MU_DB_PASS：sa 口令自 2026-10-25（P1-6）起不再落库 —— export MU_DB_PASS=... 后重跑')
SQLCMD = ['sqlcmd', '-S', '127.0.0.1,1433', '-U', 'sa', '-P', _DB_PASS, '-d', 'MuOnline', '-W']

def sql(q):
    r = subprocess.run(SQLCMD + ['-Q', q], capture_output=True, timeout=30, encoding='cp936', errors='replace')
    return (r.stdout or '').strip()

def frame(head, sub, body):
    total = 10 + len(body)
    return bytes([0x38]) + struct.pack('<i', total) + bytes([0xF9, sub, 0, head, 0]) + body

def s(x, n): return x.encode('ascii')[:n].ljust(n, b'\x00')
def put_pkt(buf, pkt_off, val): buf[pkt_off:pkt_off+4] = struct.pack('<i', val)

def send(addr, data, timeout=8):
    try:
        with socket.create_connection(addr, timeout=timeout) as sk:
            sk.sendall(data)
            sk.settimeout(timeout)
            try:
                return sk.recv(65535)
            except socket.timeout:
                return b''
    except Exception as e:
        return b'__ERR__:' + str(e).encode()

def norm(x):
    x = (x or '').strip()
    return '(empty)' if not x or x.startswith('(') or x == '-' else x

# 包 = 头10B + body。字段按包偏移: PC@10(11B), Guild@21(11B), Occ@32, Kill@36, Inv@40, Type@44, Enter@48, Win@52
pkt = bytearray(66)
pkt[10:21] = s('test123', 11)        # 包偏移 10
pkt[21:32] = s('MuCastle', 11)       # 包偏移 21
def put(off, val): pkt[off:off+4] = struct.pack('<i', val)
put(32, 2)    # Occ
put(36, 33)   # Kill
put(40, 4)    # Inv
put(44, 5)    # Type
put(48, 6)    # Enter
put(52, 7)    # Win
data = frame(0xFB, 0xA2, bytes(pkt[10:]))

cleanup = "DELETE FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'"
snap = "SELECT mOccupiedCount,mKillPoint,mInvalidationCount,mEnterCount,mWin,mITLType FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'"

sql(cleanup)
send(('127.0.0.1', 55960), data)
time.sleep(1.2)
a = norm(sql(snap))
sql(cleanup)
time.sleep(0.3)
send(('127.0.0.1', 55961), data)
time.sleep(1.2)
b = norm(sql(snap))
sql(cleanup)
print('orig:', a.replace('\n', ' | ')[:240])
print('rewr:', b.replace('\n', ' | ')[:240])
print('verdict:', 'MATCH' if a == b else 'DIFF')
