# -*- coding: utf-8 -*-
"""
ab_tool.py — S21 DataServer 重写版 A/B 对拍常驻工具
================================================================
六个模式:
  sweep  原版(55962)同请求采样 N 次 + 重写版(55961) 1 次 → 自动掩码(不稳定字节) → 对拍 → 写 golden
  check  离线回归: 只打重写版, 与 golden+已存掩码比对 (不需要原版在线)
  probe  单发调试: 指定 head/sub 打指定端口, 打印回包 hex
  list   列出内置 case
  live   【2026-09-12 新增】真库对拍: 自动起一个连真库的重写版实例,
         与原版逐字节比对, **覆盖"有行/无行"两条数据路径**
         (sweep 只能比双方都没数据的路径; live 能比双方都取到真行)
  relay  【2026-09-12 新增】广播中继对拍: A 注册成 GS, B 发广播帧, 比对 A 收到的载荷
         注意: 会在原版上短暂注册一个名为 ABTool 的 GS 连接（跑完即断, DS 记 AddServer/DelServer）

⚠ live 会**真实写库**（原版与重写版都写），以下用例有副作用，跑完请自查：
  · 80/00 no-row（group=99）：原版的 WZ_CS_GetCastleTotalInfo 对不存在的组会
    **INSERT 一行 MuCastle_DATA**，所以"无行"只对第一次有效，之后 group=99 就有行了。
    实测重建出来那行是 SIEGE_START=当天 00:00:00 —— 跑完建议手工删掉：
      DELETE FROM MuCastle_DATA WHERE MAP_SVR_GROUP<>0
  · 0f/03 · 0f/04 · 0f/13：都会 UPDATE CashShopData 扣币（本表用例用的是不存在的账号，
    走失败分支，不会写）
  · fd/59 · fd/60：需要夹具表（--fixture），同样会写
  写侧用例请改用 ab80_write.ps1（它自带快照/还原）。
  2026-09-12 教训：写侧不带还原地探测，把 MuCastle_DATA.MONEY 从 0 累加到 800、
  给 NPC 升了级、留下 8 行 MONEY_STATISTICS，事后靠手工 SQL 才还原。

live 前置:
  · 原版 DataServer 在 --orig-port（默认 55960）
  · LiteSQL 在跑且 sa 口令可用（--db-pass 或环境变量 MU_DB_PASS；2026-10-25 P1-6 起无内置默认口令）
  · 重写版已构建: ../src/bin/Release/net8.0/DataServer.Rewrite.dll
  用法: python ab_tool.py live [--orig-port 55960] [--only "80/00 has-row,fd/59 missing"]

掩码纪律（live 的 mask 表依据）:
  掩码只允许覆盖"反编译里 case 体确实没写"的位置。0x80 族 case 体从不写
  [10..12) 与 [18..20)；其余区间按各 case 的写入集在 LIVE_CASES 里逐条给出。
  实测同一请求连发 8 次，原版这些位置会在 00/40 之间跳变 → 未初始化栈，非数据。

设计要点(来自 09-07 实战):
  - 0x38 帧 len 字段 = 含 10B 头的帧总长; C1/C2/C3 = 1B len
  - 请求体必须按绝对帧偏移拼 payload (a2+N 都是绝对偏移)
  - 自动掩码 = N 次原版采样中不稳定的字节(栈垃圾/调用历史相关)
  - 回显区自动检测: 回包[i] == 请求[i] (全部采样) → 标 EQ
  - 数据字段全部严格比对; 掩码只允许吞"未初始化栈"区
"""
import socket, time, struct, json, argparse, io, sys, os

HERE = os.path.dirname(os.path.abspath(__file__))
REG = bytes.fromhex("3844000000f90000000001005ddac9f1b7a3d2bbc7f80000d8f47f"
                    "00000000000304000000000000698a394a01000000f8f47f0000"
                    "000000f8f47f000000000014000000")
PORT_ORIG = 55962
PORT_RW = 55961

# ---------------------------------------------------------------- 帧工具

def split_frames(data):
    out, i = [], 0
    while i + 4 <= len(data):
        h = data[i]
        if h == 0x38:
            ln = struct.unpack_from('<i', data, i + 1)[0]
        elif h in (0xC1, 0xC2, 0xC3):
            ln = data[i + 1]
        else:
            break
        if ln < 4 or i + ln > len(data):
            break
        out.append(data[i:i + ln]); i += ln
    return out

def mk38(sub, head, payload):
    """payload 从绝对偏移 10 起; 总长 = 10+len(payload)"""
    return bytes([0x38]) + (10 + len(payload)).to_bytes(4, 'little') \
        + bytes([0xF9, sub, 0, head, 0]) + payload

def echo_region(b, resp, start, end_incl):
    """请求[start..end] 原样回显到回包同偏移(与原版 v20/v26 模板一致)"""
    n = end_incl - start + 1
    if len(b) >= end_incl + 1:
        resp[start:end_incl + 1] = b[start:end_incl + 1]

def payload_std(account, ci, page=1, name=b'1234', gs=0x59D8):
    """46B 标准请求体(绝对 [10..55]): GS@0, Account@2(10B), page@14, name@22, ci@38(i64)"""
    p = bytearray(46)
    p[0:2] = gs.to_bytes(2, 'little')
    p[2:12] = account.ljust(10, b'\0')[:10]
    p[14:18] = page.to_bytes(4, 'little')
    p[22:26] = name[:4]
    p[38:46] = ci.to_bytes(8, 'little')
    return bytes(p)

# ---------------------------------------------------------------- 内置 case
# 每项: builder(account, ci) -> (head, request_bytes); mask_extra = 已知需要手工掩的区域(教训沉淀)

def b_1800(acct, ci):
    p = bytearray(22)
    p[0:2] = (0x59D8).to_bytes(2, 'little')
    p[2:12] = acct.ljust(10, b'\0')[:10]
    return 0x18, mk38(0x00, 0x18, bytes(p))

def b_1803_p1(acct, ci):
    p = bytearray(30)
    p[0:2] = (0x59D8).to_bytes(2, 'little')
    p[2:12] = acct.ljust(10, b'\0')[:10]
    p[22:26] = (1).to_bytes(4, 'little')   # 绝对[32..35] 页号
    p[26] = 0x53                            # 绝对[36] InventoryType=83
    return 0x18, mk38(0x03, 0x18, bytes(p))

def b_1803_p2(acct, ci):
    p = bytearray(30)
    p[0:2] = (0x59D8).to_bytes(2, 'little')
    p[2:12] = acct.ljust(10, b'\0')[:10]
    p[22:26] = (2).to_bytes(4, 'little')
    p[26] = 0x53
    return 0x18, mk38(0x03, 0x18, bytes(p))

def b_7500(acct, ci):
    return 0x75, mk38(0x00, 0x75, payload_std(acct, ci))

def b_7505(acct, ci):
    return 0x75, mk38(0x05, 0x75, payload_std(acct, ci))

def b_7511(acct, ci):
    return 0x75, mk38(0x11, 0x75, payload_std(acct, ci))

def b_08(acct, ci):
    return 0x08, mk38(0x00, 0x08, payload_std(acct, ci))

def b_1040(acct, ci):
    return 0x10, mk38(0x40, 0x10, payload_std(acct, ci))

def b_1050(acct, ci):
    return 0x10, mk38(0x50, 0x10, payload_std(acct, ci))

def b_1055(acct, ci):
    return 0x10, mk38(0x55, 0x10, payload_std(acct, ci))

def b_1080(acct, ci):
    return 0x10, mk38(0x80, 0x10, payload_std(acct, ci))

# 1803 行内栈垃圾: row[20..24) 缝隙 + 行尾 pad row[84..88) (GiftText 39字符+NUL 恰到 83)
_M1803_ROWS = []
for _i in range(12):
    _b = 56 + _i * 88
    _M1803_ROWS += [[_b + 20, _b + 24], [_b + 84, _b + 88]]
# 1040 行内栈垃圾: row[21..24) (帧偏移 40+24k+21), 夹具 2 行
_M1040_ROWS = [[61 + k * 24, 64 + k * 24] for k in range(2)]

CASES = {
    '1800':     (b_1800,    [(23, 24), (33, 40)]),   # [23]未写 + [33..40)栈垃圾(位置随调用历史漂移)
    '1803_p1':  (b_1803_p1, _M1803_ROWS),
    '1803_p2':  (b_1803_p2, _M1803_ROWS[:2] + [[144, 1112]]),  # row0 两处垃圾 + 第2页未用行区
    '7500':     (b_7500,    [(23, 24), (36, 40)]),  # [23]未写栈字节 + count 高4B垃圾
    '7505':     (b_7505,    [(23, 24), (32, 36), (40, 43), (104, 112)]),  # 行数旁垃圾/指针垃圾/行尾垫
    '7511':     (b_7511,    [(44, 48)]),        # [44..47]模板未写区, 栈垃圾随请求漂移
    '08':       (b_08,      [(23, 24)]),            # [23]未写栈字节
    '1040':     (b_1040,    [(21, 24), (36, 40)] + _M1040_ROWS),
    '1050':     (b_1050,    [(21, 24), (36, 40)]),   # [21..23]未写栈字节 + [36..39]count高位垃圾
    '1055':     (b_1055,    [(23, 24), (34, 40)]),   # [23]未写 + [34..39]count后垃圾
    '1080':     (b_1080,    [(21, 24), (35, 36)]),   # [21..23]未写 + [35]found标志后未写
}

# ---------------------------------------------------------------- 网络

def probe(port, reg, req, wait=1.0, timeout=0.8):
    try:
        s = socket.create_connection(('127.0.0.1', port), timeout=5)
        s.sendall(reg); time.sleep(0.3); s.sendall(req); time.sleep(wait)
        s.settimeout(timeout)
        buf = b''
        while True:
            try:
                d = s.recv(65536)
            except socket.timeout:
                break
            if not d:
                break
            buf += d
        s.close()
        return buf
    except Exception as e:
        return b''

def probe_reply(port, req, head, sub=None, wait=1.0, n=1):
    """返回匹配 head(及可选 sub) 的回包列表(最多 n 个不同者)"""
    reps = [f for f in split_frames(probe(PORT_ORIG if port == PORT_ORIG else PORT_RW, REG, req, wait))
            if f[8] == head and (sub is None or f[6] == sub)]
    return reps

# ---------------------------------------------------------------- 分析

def auto_mask(samples):
    """N 次采样中不稳定的字节 → 合并成 [a,b) 区间列表"""
    if len(samples) < 2:
        return []
    L = min(len(s) for s in samples)
    unstable = [i for i in range(L) if len({s[i] for s in samples}) > 1]
    ranges = []
    for i in unstable:
        if ranges and i == ranges[-1][1]:
            ranges[-1][1] = i + 1
        else:
            ranges.append([i, i + 1])
    return ranges

def echo_map(req, rep):
    """回包与请求同偏移相等的字节(报告用)"""
    n = min(len(req), len(rep))
    return [i for i in range(10, n) if rep[i] == req[i]]

def in_mask(i, mask):
    return any(a <= i < b for a, b in mask)

def diff_masked(a, b, mask):
    if len(a) != len(b):
        return ['LEN:%d vs %d' % (len(a), len(b))]
    return [i for i in range(len(a)) if a[i] != b[i] and not in_mask(i, mask)]

# ---------------------------------------------------------------- 模式

def cmd_sweep(args):
    n = args.n
    acct = args.account.encode()
    ci = args.ci
    out_txt = io.open(os.path.join(HERE, args.out + '_out.txt'), 'w', encoding='utf-8')
    golden = {}

    def log(*a):
        print(*a, file=out_txt); out_txt.flush()

    log('== ab_tool sweep account=%s ci=%d n=%d orig=%d rw=%d' % (args.account, ci, n, PORT_ORIG, PORT_RW))
    for name, (builder, extra_mask) in CASES.items():
        if args.only and name not in args.only.split(','):
            continue
        head, req = builder(acct, ci)
        # 原版 N 次采样
        origs = []
        for k in range(n):
            reps = probe_reply(PORT_ORIG, req, head)
            if reps:
                origs.append(reps[0])
            time.sleep(0.15)
        rw = probe_reply(PORT_RW, req, head)
        rw = rw[0] if rw else None
        if not origs and not rw:
            log('%-10s BOTH-NONE (head 0x%02X 无回包——可能是写侧或不回复族)' % (name, head))
            continue
        if not origs or not rw:
            log('%-10s MISSING orig=%d rw=%d' % (name, len(origs), 1 if rw else 0))
            continue
        mask = auto_mask(origs)
        # 手工掩码并入(教训沉淀)
        for a, b in extra_mask:
            if a < len(origs[0]):
                mask.append([a, min(b, len(origs[0]))])
        len_bad = (len(origs[0]) != len(rw))
        bad = [] if len_bad else diff_masked(origs[0], rw, mask)
        eq = echo_map(req, origs[0])
        if len_bad:
            verdict = 'LEN %d vs %d' % (len(origs[0]), len(rw))
        else:
            verdict = 'MATCH' if not bad else 'DIFF %s' % bad[:16]
        log('%-10s len=%d rw_len=%d -> %s' % (name, len(origs[0]), len(rw), verdict))
        log('           auto_mask=%s' % mask)
        if bad:
            log('           orig: ' + ' '.join('%d:%02X' % (i, origs[0][i]) for i in bad[:16]))
            log('           rw  : ' + ' '.join('%d:%02X' % (i, rw[i]) for i in bad[:16]))
        log('           echo@%s' % eq)
        golden[name] = {'req': req.hex(), 'head': head, 'len': len(origs[0]),
                        'golden': origs[0].hex(), 'mask': mask}
    json.dump(golden, open(os.path.join(HERE, args.out + '_golden.json'), 'w'), indent=1)
    nm = sum(1 for line in open(os.path.join(HERE, args.out + '_out.txt'), encoding='utf-8') if 'MATCH' in line and '->' in line)
    log('== sweep done: %d MATCH / %d cases' % (nm, len(golden)))
    out_txt.close()
    print('sweep done: report=%s_out.txt golden=%s_golden.json' % (args.out, args.out))

def cmd_check(args):
    gp = os.path.join(HERE, args.golden)
    golden = json.load(open(gp, encoding='utf-8'))
    out_path = os.path.join(HERE, args.out + '_check_out.txt')
    out_txt = io.open(out_path, 'w', encoding='utf-8')

    def log(*a):
        print(*a, file=out_txt); out_txt.flush()

    ok = 0; total = 0
    log('== ab_tool check rw=%d golden=%s' % (PORT_RW, args.golden))
    for name, g in golden.items():
        req = bytes.fromhex(g['req'])
        reps = probe_reply(PORT_RW, req, g['head'])
        total += 1
        if not reps:
            log('%-10s NO-REPLY' % name); continue
        rw = reps[0]
        bad = diff_masked(bytes.fromhex(g['golden']), rw, g['mask'])
        if not bad:
            ok += 1
            log('%-10s MATCH' % name)
        else:
            log('%-10s DIFF %s' % (name, bad[:16]))
    log('== check done: %d/%d MATCH' % (ok, total))
    out_txt.close()
    print('check done: %d/%d MATCH -> %s_out.txt' % (ok, total, args.out))

def cmd_probe(args):
    acct = args.account.encode()
    head, req = CASES[args.case][0](acct, args.ci)
    port = PORT_ORIG if args.port == 'orig' else PORT_RW
    reps = probe_reply(port, req, head)
    out = io.open(os.path.join(HERE, '_ab_probe_out.txt'), 'w', encoding='utf-8')
    out.write('case=%s port=%d reps=%d\n' % (args.case, port, len(reps)))
    for r in reps[:2]:
        for i in range(0, min(len(r), 128), 16):
            out.write('  [%3d] %s\n' % (i, ' '.join('%02X' % x for x in r[i:i+16])))
    out.close()
    print('probe done -> _ab_probe_out.txt')

# ================================================================ live 模式
# live: 让"重写版也连真库"，与原版逐字节对拍——包括**有行/无行两条数据路径**。
#   与 sweep 的区别：sweep 只能比"双方都没数据"的路径；live 能比"双方都取到真行"的路径。
#
# 前置：
#   · 原版 DataServer 在 55960（或 --orig-port 指定）
#   · LiteSQL 在跑，且 sa 口令可用（--db-pass 或环境变量 MU_DB_PASS；2026-10-25 P1-6 起无内置默认口令）
#   · 重写版已构建（src/bin/Release/net8.0/DataServer.Rewrite.dll）
# 工具会自己起一个临时重写版实例（真库凭据），跑完自动停掉。

import os
import subprocess, tempfile, shutil

PORT_ORIG_LIVE = 55960
DOTNET = os.path.join(os.environ.get('LOCALAPPDATA', ''), 'Microsoft', 'dotnet', 'dotnet.exe')
RW_DLL = os.path.abspath(os.path.join(HERE, '..', 'src', 'bin', 'Release', 'net8.0', 'DataServer.Rewrite.dll'))

def mkframe(head, sub, size, group=None, ci=None, marker=False, name=None):
    """按绝对偏移构造 DEVS 帧。group→[10..11], ci→[48..55], name→[16..23]"""
    f = bytearray(size)
    f[0] = 0x38
    struct.pack_into('<i', f, 1, size)
    f[5] = 0xF9; f[6] = sub; f[8] = head
    if group is not None:
        struct.pack_into('<H', f, 10, group)
    if name is not None:
        f[16:16 + min(8, len(name))] = name[:8]
    if ci is not None:
        struct.pack_into('<q', f, 48, ci)
    if marker:
        for i in range(10, size):
            f[i] = i & 0xFF
    return bytes(f)

def ask(port, frame, want, timeout=2.0):
    """发一帧，累积读到 want 字节或超时"""
    try:
        s = socket.create_connection(('127.0.0.1', port), timeout=4)
    except Exception:
        return b''
    try:
        s.sendall(frame)
        buf = b''
        s.settimeout(0.3)
        deadline = time.time() + timeout
        while time.time() < deadline and len(buf) < want:
            try:
                d = s.recv(65536)
            except socket.timeout:
                continue
            if not d:
                break
            buf += d
        return buf
    finally:
        s.close()

def start_rewrite(port, db_user, db_pass, db_name):
    """起一个临时重写版实例（连真库），返回 (proc, tmpdir)"""
    if not os.path.exists(RW_DLL):
        raise SystemExit('重写版未构建: %s' % RW_DLL)
    if not os.path.exists(DOTNET):
        raise SystemExit('未找到 dotnet: %s' % DOTNET)
    tmp = tempfile.mkdtemp(prefix='mu_ab_live_')
    ini = os.path.join(tmp, 'DataServer.ini')
    io.open(ini, 'w', encoding='ascii').write(
        '[DataServerInfo]\n'
        'DataServerPort = %d\n'
        'UseControlIP = 0\n'
        'CaptureOnly = 0\n'
        'DataServerODBC = %s\n'
        'DbUser = %s\n'
        'DbPassword = %s\n' % (port, db_name, db_user, db_pass))
    proc = subprocess.Popen([DOTNET, RW_DLL, '--config', ini], cwd=tmp,
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for _ in range(60):
        time.sleep(0.3)
        try:
            t = socket.create_connection(('127.0.0.1', port), timeout=1)
            t.close()
            return proc, tmp
        except Exception:
            if proc.poll() is not None:
                shutil.rmtree(tmp, ignore_errors=True)
                raise SystemExit('重写版启动后立即退出（检查 ini / DLL）')
    proc.kill()
    shutil.rmtree(tmp, ignore_errors=True)
    raise SystemExit('重写版未在 18 秒内监听 %d' % port)

def free_port():
    s = socket.socket()
    s.bind(('127.0.0.1', 0))
    p = s.getsockname()[1]
    s.close()
    return p

def _put(f, off, data, length):
    """定长写入。**必须用这个而不是 f[a:b] = data** ——
    Python 的切片赋值在长度不等时会**改变 bytearray 的总长**，
    导致帧的实际字节数与帧头声明的长度不一致：
      · 变短 → 对端按声明长度等不到 → 不派发、不回包（0x0F/08 has-row 曾因此假失败）
      · 变长 → 多出的字节被对端忽略（未必报错，但仍是坏帧）
    """
    f[off:off + length] = data.ljust(length, b'\x00')[:length]

def _p_resetinfo(req):
    """0x0F/00 01 10：账号在 [12] 起、角色名在 [32] 起，都是 NUL 结尾 C 串"""
    f = bytearray(req)
    _put(f, 12, b'calib01', 8)
    _put(f, 32, b'calib01', 8)
    return bytes(f)

def _p_cashshop_norow(req):
    """0x0F/04：账号在 [12] 起，扣款额在 [44..47]。用不存在的账号 → status=1 分支，不写库"""
    f = bytearray(req)
    _put(f, 12, b'no_such_acc', 11)
    struct.pack_into('<i', f, 44, 100)
    return bytes(f)

def _p_rename03(req):
    """0x0F/03：账号[12] 旧名[32] 新名[43] 扣减额[56][60]。用不存在账号 → status=3，不写库"""
    f = bytearray(req)
    _put(f, 12, b'no_such_acc', 11)
    _put(f, 32, b'oldname_', 8)
    _put(f, 43, b'newname_', 8)
    struct.pack_into('<i', f, 56, 10)
    struct.pack_into('<i', f, 60, 10)
    return bytes(f)

def _p_masterskill08(req):
    """0x0F/08：角色名在 [32]，无行分支（blob 全 0xFF）"""
    f = bytearray(req)
    _put(f, 32, b'nosuchch', 8)
    return bytes(f)

def _p_masterskill08_row(req):
    """0x0F/08：夹具行 testms —— 走**有行**路径，验 MasterSkill 的 hex 解码"""
    f = bytearray(req)
    _put(f, 32, b'testms', 8)
    return bytes(f)

def _mk_membpwd(acct, pwd):
    def prep(req):
        f = bytearray(req)
        _put(f, 14, acct, len(acct))
        _put(f, 51, pwd, len(pwd))
        return bytes(f)
    return prep

def _p_multi13(req):
    """0x0F/13：账号[12]，三个扣减额在 [32][36][40]。用不存在账号 → status=3，不写库"""
    f = bytearray(req)
    _put(f, 12, b'no_such_acc', 11)
    struct.pack_into('<i', f, 32, 100)
    struct.pack_into('<i', f, 36, 100)
    struct.pack_into('<i', f, 40, 100)
    return bytes(f)

# 每项: name, head, sub, frame_len, expect_len, mask(半开区间), group, ci, marker, prep
# 掩码依据：反编译里 case 体实际写入集；[10..12) 与 [18..20) 是 0x80 case 体从不写的位置，
# 原版那里是栈残留（实测同一请求 8 次会在 00/40 间跳变）。
LIVE_CASES = [
    ('80/00 has-row',  0x80, 0x00, 64, 64, [[10, 12]],                        0,   None, False, None),
    ('80/00 no-row',   0x80, 0x00, 64, 64, [[10, 12], [18, 64]],              99,  None, False, None),
    # 0x80/01：case 体写 [12..15][16..17][20..23]；helper 有行时写 [24..41]（uStack_20 是 short，
    # 到 [41] 止）。故 [10..12) [18..20) 恒未写、[42..44) 有行时也未写。
    ('80/01 has-row',  0x80, 0x01, 44, 44, [[10, 12], [18, 20], [42, 44]],    0,   None, False, None),
    ('80/01 no-row',   0x80, 0x01, 44, 44, [[10, 12], [18, 20], [24, 44]],    99,  None, False, None),
    ('80/06 has-row',  0x80, 0x06, 48, 48, [[10, 12], [18, 20], [44, 48]],    0,   None, False, None),
    ('80/06 no-row',   0x80, 0x06, 48, 48, [[10, 12], [18, 20], [24, 48]],    99,  None, False, None),
    ('80/0a empty',    0x80, 0x0A, 40, 40, [[10, 12], [18, 20], [36, 40]],    0,   None, False, None),
    ('80/0a no-row',   0x80, 0x0A, 40, 40, [[10, 12], [18, 20], [36, 40]],    99,  None, False, None),
    # 0x0F 家族（2026-09-12 实装）：回包 [23] 与 [43]（或 04 的 [33..36]）原版从不写
    ('0f/00 resetinfo',    0x0F, 0x00, 56, 56, [[23, 24], [43, 44]], None, None, False, _p_resetinfo),
    ('0f/01 masterreset',  0x0F, 0x01, 56, 56, [[23, 24], [43, 44]], None, None, False, _p_resetinfo),
    ('0f/10 enhancereset', 0x0F, 0x10, 56, 56, [[23, 24], [43, 44]], None, None, False, _p_resetinfo),
    ('0f/04 cashshop',     0x0F, 0x04, 48, 40, [[23, 24], [33, 36]], None, None, False, _p_cashshop_norow),
    # 0x0F 家族第二批（2026-09-12）：注意 03 与 13 的应答 sub 各自不同
    ('0f/03 rename',       0x0F, 0x03, 64, 56, [[23, 24], [55, 56]], None, None, False, _p_rename03),
    ('0f/08 masterskill',  0x0F, 0x08, 48, 424, [[23, 24], [43, 44], [52, 56]], None, None, False, _p_masterskill08),
    ('0f/11 membpwd(miss)',0x0F, 0x11, 72, 72, [[11, 12], [27, 32], [51, 72]], None, None, False, _mk_membpwd(b'no_acct', b'pwd')),
    ('0f/11 membpwd(hit)', 0x0F, 0x11, 72, 72, [[11, 12], [27, 32], [51, 72]], None, None, False, _mk_membpwd(b'1111', b'1111')),
    ('0f/13 multi',        0x0F, 0x13, 48, 40, [[23, 24], [33, 40]], None, None, False, _p_multi13),
]

# 需要夹具表的"有行"用例。
# QuestWindows 与 MasterSkillTreeBack **在原版发行版里并不存在**（既不在 .BAK 的 125 张表里，
# 也不在 Create Script.sql 的 129 个 CREATE TABLE 里），二进制却引用它们 —— 属于死路径。
# 要用这两个用例，先用 tools/fixture_questwindows_masterskill.sql 建表（或 live --fixture 提示），
# 跑完请 DROP 掉恢复发行版原状。
LIVE_CASES_FIXTURE = [
    ('fd/59 has-row',   0xFD, 0x59, 64, 80, [[21, 24], [77, 80]],              None, 60001, False, None),
    ('0f/08 has-row',   0x0F, 0x08, 48, 424, [[23, 24], [43, 44], [52, 56]], None, None, False, _p_masterskill08_row),
]

# 广播中继用例: name, head, sub, build(flen)->frame, 期望收到的载荷长度 —— B 发 A 收
def _rf_0f():
    return mkframe(0x80, 0x0F, 0x8C, marker=True), 0x8C - 10

def _rf_17():
    return mkframe(0x80, 0x17, 0x24, marker=True), 0x24 - 10

def _rf_1c(arglen=8, group=0):
    # 变长多播：帧长 = 20 + len，len 在 [16..19]，载荷在 [20..]
    # 顺序要紧：先铺标记，再写 len/group，否则会被标记循环覆盖。
    # 与原版一致：0x1c 的广播目标按请求 [10..11] 的 MapSvrGroup 定向
    #   （反编译: HIWORD(qword_142E71C30[v299+7]) == *(_WORD*)(v3+10)），
    # 这和 0x0f/0x17 的「无条件广播给已注册 GS」不同。
    f = bytearray(20 + arglen)
    f[0] = 0x38
    struct.pack_into('<i', f, 1, 20 + arglen)
    f[5] = 0xF9; f[6] = 0x1C; f[8] = 0x80
    for i in range(10, 20 + arglen):
        f[i] = i & 0xFF
    struct.pack_into('<i', f, 16, arglen)
    struct.pack_into('<H', f, 10, group)
    return bytes(f), 10 + arglen

def _rf_1c_overflow():
    # 溢出守卫：len=2048 时原版打一条 overflow 日志并放弃广播
    f, _ = _rf_1c(0)
    f = bytearray(f)
    struct.pack_into('<i', f, 1, 20)
    struct.pack_into('<i', f, 16, 2048)
    return bytes(f), 0

RELAY_CASES = [
    ('80/0f relay',        0x80, 0x0F, _rf_0f),
    ('80/17 relay',        0x80, 0x17, _rf_17),
    ('80/1c relay(g=0)',  0x80, 0x1C, lambda: _rf_1c(8, 0)),
    ('80/1c overflow guard',0x80, 0x1C, _rf_1c_overflow),
]

def cmd_live(args):
    out_txt = io.open(os.path.join(HERE, '_ab_live_out.txt'), 'w', encoding='utf-8')
    def log(*a):
        print(*a, file=out_txt); out_txt.flush()
        print(*a)

    port_rw = args.rw_port or free_port()
    log('== ab_tool live  orig=%d  rw=%d(临时实例)  db=%s@%s'
        % (args.orig_port, port_rw, args.db_user, args.db_name))
    proc, tmp = start_rewrite(port_rw, args.db_user, args.db_pass, args.db_name)
    log('   重写版已就绪，连真库')
    ok = total = 0
    try:
        cases = list(LIVE_CASES)
        if args.fixture:
            cases += list(LIVE_CASES_FIXTURE)
        else:
            log('   （跳过 %d 个需夹具表的"有行"用例；加 --fixture 启用）' % len(LIVE_CASES_FIXTURE))
        for name, head, sub, flen, elen, mask, group, ci, marker, prep in cases:
            if args.only and name not in args.only.split(','):
                continue
            total += 1
            req = mkframe(head, sub, flen, group=group, ci=ci, marker=marker)
            if prep:
                req = prep(req)
            if len(req) != flen:
                # 帧头声明的长度与实际字节数必须一致，否则对端会等不到整帧
                log('  %-20s XX   prep 后帧长 %d != 声明 %d' % (name, len(req), flen))
                continue
            o = ask(args.orig_port, req, elen)
            w = ask(port_rw, req, elen)
            if len(o) != elen or len(w) != elen:
                log('  %-16s LEN  orig=%d rw=%d want=%d' % (name, len(o), len(w), elen))
                continue
            bad = diff_masked(o, w, mask)
            if bad:
                log('  %-16s XX   %d 处实质差异: %s' % (name, len(bad), bad[:12]))
                log('       orig: ' + ' '.join('%02X' % o[i] for i in range(elen)))
                log('       rw  : ' + ' '.join('%02X' % w[i] for i in range(elen)))
            else:
                ok += 1
                log('  %-16s OK   %dB 逐字节一致（掩码 %d 段）' % (name, elen, len(mask)))
    finally:
        proc.kill()
        proc.wait()
        shutil.rmtree(tmp, ignore_errors=True)
    log('== live done: %d/%d MATCH' % (ok, total))
    out_txt.close()
    return 0 if ok == total else 1

def _register_frame(index, server_code, port=55901, devs=True):
    """真实 GS 用的是 DEVS 0x38 注册帧（68B）：[14..23]=Name，[64..67]=ServerCode(i32)。
    旧式 C1 3A 00（58B）是兼容路径，填的是另一套字段。"""
    if devs:
        f = bytearray(0x44)
        f[0] = 0x38
        struct.pack_into('<i', f, 1, 0x44)
        f[5] = 0xF9; f[6] = 0x00; f[8] = 0x00
        f[14:20] = b'ABTool'
        struct.pack_into('<i', f, 64, server_code)
        return bytes(f)
    f = bytearray(0x3A)
    f[0] = 0xC1; f[1] = 0x3A; f[2] = 0x00; f[3] = index
    struct.pack_into('<H', f, 4, port)
    f[6:12] = b'ABTool'
    struct.pack_into('<H', f, 0x38, server_code)
    return bytes(f)

def _relay_once(port, head, sub, frame, server_code):
    """A 以给定 ServerCode 注册成 GS，B 发广播帧，返回 A 收到的载荷（不含 10B 头）"""
    a = socket.create_connection(('127.0.0.1', port), timeout=4)
    try:
        a.sendall(_register_frame(9, server_code))
        time.sleep(0.4)
        try:
            a.settimeout(0.5); a.recv(65536)
        except socket.timeout:
            pass
        b = socket.create_connection(('127.0.0.1', port), timeout=4)
        try:
            b.sendall(frame)
            a.settimeout(0.4)
            buf = b''
            deadline = time.time() + 2.0
            while time.time() < deadline and len(buf) < len(frame):
                try:
                    d = a.recv(65536)
                except socket.timeout:
                    continue
                if not d:
                    break
                buf += d
        finally:
            b.close()
        frames = [x for x in split_frames(buf) if x[8] == head and x[6] == sub]
        return frames[0][10:] if frames else b''
    finally:
        a.close()

def cmd_relay(args):
    """广播中继对拍。同时用多个 ServerCode 探测原版的槽位过滤条件
    （反编译里是 (&DAT_142e71c08)[slot*0x1e] <= 0x13，字段语义此前不可辨识）。"""
    out_txt = io.open(os.path.join(HERE, '_ab_relay_out.txt'), 'w', encoding='utf-8')
    def log(*a):
        print(*a, file=out_txt); out_txt.flush()
        print(*a)

    codes = [int(x, 0) for x in str(args.codes).split(',')]
    port_rw = args.rw_port or free_port()
    log('== ab_tool relay  orig=%d  rw=%d(临时实例)  探测 ServerCode=%s' % (args.orig_port, port_rw, codes))

    # 先用第一个 case 扫 ServerCode，找原版会中继的取值
    probe_name, ph, ps, pbuild = RELAY_CASES[0]
    pframe, _ = pbuild()
    working = []
    for c in codes:
        got = _relay_once(args.orig_port, ph, ps, pframe, c)
        log('   [探测] 原版 ServerCode=%d → 中继载荷 %d 字节 %s' % (c, len(got), '(收到)' if got else '(无)'))
        if got:
            working.append(c)
    if not working:
        log('   !! 原版对探测过的所有 ServerCode 都不中继；无法比对，仅报告重写版行为')
    use_code = working[0] if working else codes[0]
    log('   → 采用 ServerCode=%d 继续对拍' % use_code)

    proc, tmp = start_rewrite(port_rw, args.db_user, args.db_pass, args.db_name)
    ok = total = 0
    try:
        for name, head, sub, build in RELAY_CASES:
            total += 1
            frame, want = build()
            o = _relay_once(args.orig_port, head, sub, frame, use_code)
            w = _relay_once(port_rw, head, sub, frame, use_code)
            if want == 0:
                # 溢出守卫用例：双方都应"不中继"
                if not o and not w:
                    ok += 1
                    log('  %-22s OK   双方均未中继（守卫一致）' % name)
                else:
                    log('  %-22s XX   orig=%d rw=%d（期望都不中继）' % (name, len(o), len(w)))
                continue
            if len(o) != want or len(w) != want:
                log('  %-16s LEN  orig=%d rw=%d want=%d' % (name, len(o), len(w), want))
                continue
            if o == w:
                ok += 1
                log('  %-16s OK   %dB 载荷逐字节一致' % (name, len(o)))
            else:
                bad = [i + 10 for i in range(len(o)) if o[i] != w[i]]
                log('  %-16s XX   %d 处差异 %s' % (name, len(bad), bad[:12]))
    finally:
        proc.kill(); proc.wait()
        shutil.rmtree(tmp, ignore_errors=True)
    log('== relay done: %d/%d MATCH' % (ok, total))
    out_txt.close()
    return 0 if ok == total else 1

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('mode', choices=['sweep', 'check', 'probe', 'list', 'live', 'relay'])
    ap.add_argument('--orig-port', type=int, default=PORT_ORIG_LIVE)
    ap.add_argument('--rw-port', type=int, default=0)
    ap.add_argument('--db-user', default='sa')
    ap.add_argument('--db-pass', default=os.environ.get('MU_DB_PASS', ''),
                    help='sa 口令（默认取环境变量 MU_DB_PASS；2026-10-25 P1-6 起不再有内置默认口令）')
    ap.add_argument('--db-name', default='MuOnline')
    ap.add_argument('--codes', default='20,19', help='relay 模式探测的 ServerCode 列表')
    ap.add_argument('--fixture', action='store_true',
                    help='live：并入需夹具表的"有行"用例（需先建 QuestWindows/MasterSkillTreeBack）')
    ap.add_argument('--n', type=int, default=3)
    ap.add_argument('--account', default='calib01')
    ap.add_argument('--ci', type=int, default=60001)
    ap.add_argument('--out', default='_ab_sweep')
    ap.add_argument('--golden', default='_ab_sweep_golden.json')
    ap.add_argument('--only', default='')
    ap.add_argument('--case', default='7505')
    ap.add_argument('--port', default='orig')
    args = ap.parse_args()
    if not args.db_pass:
        ap.error('缺少 sa 口令：传 --db-pass 或设环境变量 MU_DB_PASS'
                 '（2026-10-25 P1-6：口令不再落库，亦不再有内置默认值）')
    if args.mode == 'sweep':
        cmd_sweep(args)
    elif args.mode == 'check':
        cmd_check(args)
    elif args.mode == 'probe':
        cmd_probe(args)
    elif args.mode == 'live':
        sys.exit(cmd_live(args))
    elif args.mode == 'relay':
        sys.exit(cmd_relay(args))
    else:
        print('-- sweep/check/probe 内置 case --')
        for k in CASES:
            print('  ' + k)
        print('-- live 内置 case（真库对拍，有行/无行两条路径）--')
        for c in LIVE_CASES:
            print('  ' + c[0])
        print('-- relay 内置 case（广播中继）--')
        for c in RELAY_CASES:
            print('  ' + c[0])

if __name__ == '__main__':
    main()
