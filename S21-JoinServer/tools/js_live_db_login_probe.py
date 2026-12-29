# 0x01 登录探针：对运行中的 JoinServer.Rewrite 发 120B 登录帧，读 80B 响应
import socket, sys

def make_login_frame(account: bytes, password: bytes, hwid: bytes, block_bit: int = 0):
    f = bytearray(120)
    f[0] = 0xC1; f[1] = 0x78; f[2] = 0x01
    f[4:6] = b'\x12\x34'                      # 会话号
    acct = account[:10]; f[6:6+len(acct)] = acct  # 账号 [6..15]
    # [16]=0
    pwd = password[:10]; f[17:17+len(pwd)] = pwd  # 密码 [17..26]
    # [27]=0
    f[28:44] = bytes(range(16))               # 会话 blob [28..43]
    f[44:44+len(hwid)] = hwid[:74]            # HWID [44..117]
    f[118] = block_bit
    # [119]=0
    return bytes(f)

HWID_OK  = b'01234567-89ABCDEF-01234567-89ABCDEF-01234567'  # 71 chars 合形
HWID_BAD = b'bad-hwid-shape'

def probe(name, frame):
    s = socket.create_connection(('127.0.0.1', 55970), timeout=5)
    s.sendall(frame)
    resp = s.recv(4096)
    s.close()
    if len(resp) >= 47:
        print(f"{name}: len={len(resp)} head={resp[0]:02X}{resp[1]:02X}{resp[2]:02X} "
              f"session={resp[4]:02X}{resp[5]:02X} result[46]={resp[46]}")
    else:
        print(f"{name}: len={len(resp)} raw={resp.hex()}")
    return resp

# 用例 1：不存在账号 + 合形 HWID → 预期 [46]=2（无 MEMB_INFO 行）
probe('nonexist-account', make_login_frame(b'NOSUCHACC', b'whatever1', HWID_OK))
# 用例 2：HWID 形状不合规 → 预期 [46]=97（不查库）
probe('bad-hwid', make_login_frame(b'NOSUCHACC', b'whatever1', HWID_BAD))
# 用例 3：空密码 + 不存在账号 → 预期 [46]=2（先查库，账号不存在优先）
probe('empty-password', make_login_frame(b'NOSUCHACC', b'', HWID_OK))
