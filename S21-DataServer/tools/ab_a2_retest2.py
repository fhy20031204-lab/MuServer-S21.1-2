# -*- coding: utf-8 -*-
# 0xFB/A2 复测 v2: 测试帧按 IDA 偏移精确对位
# IDA sub_14004D9E0: Type=i32@44, Occ=i32@32, Kill=i32@36, Inv=i32@40, Enter=i32@48, Win=i32@52
# proc 参数序: (@mUserName@10, @mGuildName@21, @mITLType, @mOccupiedCount, @mKillPoint, @mInvalidationCount, @mEnterCount, @mWin)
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
def put(buf, off, val): buf[off:off+4] = struct.pack('<i', val)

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

# 构造 62B 帧: [10..20]=PC名11B [21..31]=公会名11B [32..35]=Occ [36..39]=Kill [40..43]=Inv [44..47]=Type [48..51]=Enter [52..55]=Win
body = bytearray(56)
body[10:21] = s('test123', 11)
body[21:32] = s('MuCastle', 11)
put(body, 32, 2)    # Occ
put(body, 36, 33)   # Kill
put(body, 40, 4)    # Inv
put(body, 44, 5)    # Type
put(body, 48, 6)    # Enter
put(body, 52, 7)    # Win

cleanup = "DELETE FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'"
snap = "SELECT mOccupiedCount,mKillPoint,mInvalidationCount,mEnterCount,mWin,mITLType FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'"
pkt = frame(0xFB, 0xA2, bytes(body))

sql(cleanup)
send(('127.0.0.1', 55960), pkt)
time.sleep(1.2)
a = norm(sql(snap))
sql(cleanup)
time.sleep(0.3)
send(('127.0.0.1', 55961), pkt)
time.sleep(1.2)
b = norm(sql(snap))
sql(cleanup)
print('orig:', a.replace('\n', ' | ')[:220])
print('rewr:', b.replace('\n', ' | ')[:220])
print('verdict:', 'MATCH' if a == b else 'DIFF')
