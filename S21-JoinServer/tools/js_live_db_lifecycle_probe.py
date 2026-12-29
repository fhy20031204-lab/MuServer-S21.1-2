# 四轮：单连接完整生命周期 0x00→0x01→0x40→0x05→0x11→0x02，保持连接不断
import socket, struct

ACC = b'jsdbchk'
HWID_B = b'AAAAAAAA-BBBBBBBB-CCCCCCCC-DDDDDDDD-EEEEEEEE-FFFFFFFF-12345678-90ABCDEF'

s = socket.create_connection(('127.0.0.1', 55970), timeout=5)

def exchange(frame, name):
    s.sendall(frame)
    try:
        resp = s.recv(4096)
    except socket.timeout:
        resp = b''
    if resp:
        print(f"{name}: len={len(resp)} {resp.hex()}")
    else:
        print(f"{name}: <no reply>")
    return resp

# 0x00 注册：id=1, port=55971, name='TestGS', serverCode=20
f = bytearray(58)
f[0] = 0xC1; f[1] = 0x3A; f[2] = 0x00
f[3] = 1
struct.pack_into('<H', f, 4, 55971)
f[6:6+6] = b'TestGS'
struct.pack_into('<H', f, 0x38, 20)
r = exchange(bytes(f), '00 register (expect C1 08 00 01 00 00 00 00)')

# 0x01 登录
f = bytearray(120)
f[0] = 0xC1; f[1] = 0x78; f[2] = 0x01
f[4:6] = b'\x12\x34'
f[6:6+len(ACC)] = ACC
f[17:17+5] = b'pw123'
f[28:44] = bytes(range(16))
f[44:44+len(HWID_B)] = HWID_B
r = exchange(bytes(f), '01 login (expect [46]=1)')
print(f"  -> [46]={r[46]}")

# 0x40 restore —— 注册后 owning server 已知，S7 WZ_CONNECT_MEMB 应真正写入（ServerName='TestGS'）
f = bytearray(18)
f[0] = 0xC1; f[1] = 0x12; f[2] = 0x40
f[4:6] = b'\x56\x78'
f[6:6+len(ACC)] = ACC
r = exchange(bytes(f), '40 restore (expect [46]=1, S7 write)')
print(f"  -> [46]={r[46]} [47]={r[47]} u32@48={int.from_bytes(r[48:52],'little')} u16@52={int.from_bytes(r[52:54],'little')}")
print(f"  -> guid04000000@{r.find(bytes.fromhex('04000000'))} sno@{r.find(b'1111111111111111')} expire@{r.find(b'2026-')}")

# 0x05 查等级 —— S4
f = bytearray(17)
f[0] = 0xC1; f[1] = 0x11; f[2] = 0x05
f[4:6] = b'\x9A\xBC'
f[6:6+len(ACC)] = ACC
r = exchange(bytes(f), '05 level-query (expect lvl=10 + 2026-11-27)')
print(f"  -> lvl={struct.unpack('<H', r[32:34])[0]} expire={r[34:54].decode('ascii','replace')!r}")

# 0x11 设等级 7 / 1 天 —— S9（独立可辨值）
f = bytearray(24)
f[0] = 0xC1; f[1] = 0x18; f[2] = 0x11
f[6:6+len(ACC)] = ACC
struct.pack_into('<H', f, 0x12, 7)
struct.pack_into('<I', f, 0x14, 86400)
exchange(bytes(f), '11 set-level 7/1d (expect <no reply>)')

# 0x05 复查 —— 应反映 7
f = bytearray(17)
f[0] = 0xC1; f[1] = 0x11; f[2] = 0x05
f[4:6] = b'\x9A\xBD'
f[6:6+len(ACC)] = ACC
r = exchange(bytes(f), '05 re-query (expect lvl=7)')
print(f"  -> lvl={struct.unpack('<H', r[32:34])[0]} expire={r[34:54].decode('ascii','replace')!r}")

# 0x02 下线 flag=0 —— S8 真支（ConnectStat 1→0）
f = bytearray(49)
f[0] = 0xC1; f[1] = 0x31; f[2] = 0x02
f[4:6] = b'\x56\x78'
f[6:6+len(ACC)] = ACC
f[0x30] = 0
r = exchange(bytes(f), '02 disconnect (expect [32]=1)')
print(f"  -> status[32]={r[32]}")

s.close()
print("ROUND 4 DONE")
