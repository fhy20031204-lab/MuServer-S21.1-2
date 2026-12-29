# -*- coding: utf-8 -*-
# 0xFB/A2 最终定案: 连打原版三次同帧(间隔 2s), 看原版侧行为是否一致失败; 再查库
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

def send(addr, data, timeout=8):
    try:
        with socket.create_connection(addr, timeout=timeout) as sk:
            sk.sendall(data)
            sk.settimeout(timeout)
            try:
                return sk.recv(65535)
            except socket.timeout:
                return b''
    except Exception:
        return b''

pkt = bytearray(66)
pkt[10:21] = s('test123', 11)
pkt[21:32] = s('MuCastle', 11)
for off, val in [(32, 2), (36, 33), (40, 4), (44, 5), (48, 6), (52, 7)]:
    pkt[off:off+4] = struct.pack('<i', val)
data = frame(0xFB, 0xA2, bytes(pkt[10:]))

sql("DELETE FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'")
for i in range(3):
    send(('127.0.0.1', 55960), data)
    time.sleep(2)
rows = sql("SELECT mOccupiedCount,mKillPoint,mWin,mITLType FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'")
print('orig after 3 attempts:', rows.replace('\n', ' | ')[:200] or '(empty)')
sql("DELETE FROM IllusionTempleLeague_UserPoint WHERE mUserName='test123' AND mGuildName='MuCastle'")
