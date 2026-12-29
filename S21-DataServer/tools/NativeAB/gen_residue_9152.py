# 从 build/ds-native-ab 的既有证据离线重算 9152B 巨帧的「非内容下标」表，并生成 Program.Residue9152.cs。
#
# 用法（仓库根）：
#   python S21-DataServer/tools/NativeAB/gen_residue_9152.py              # 严格模式：有「未能解释的稳定差异」就退出 1
#   python S21-DataServer/tools/NativeAB/gen_residue_9152.py --audit       # 只打印分类表，不写任何文件
#   python S21-DataServer/tools/NativeAB/gen_residue_9152.py --refute      # 跑反证（两向），不读写证据
#   python S21-DataServer/tools/NativeAB/gen_residue_9152.py --accept-unresolved
#                                                                          # 中间态：把未解释位也收进表，但**必须**
#                                                                          # 落进 _meta.unresolved 并在文件头点名
#
# ★ 2026-11-02 收紧（对应 DS 总账 §三「9152B 收窗」那条 P1 验收漏洞）：
#   旧口径 = `varying ∪ diff`，只拒绝「稳定差异里我方写非零」的位置 ⇒
#   「原版稳定非零、我方漏写成 0」会被**静默**收窗（反例：漏填一个原版稳定非零字段，脚本照样绿）。
#   新口径分三层：
#     ① `varying` —— 同组多进程样本之间取值不同 ⇒ 历史/进程相关，可收窗（有实验支撑）。
#     ② `log_text` —— 原版该位落在一段 ≥8 字节可打印 ASCII 里且含 DS 自己的日志标记
#        （`[ServerManager]`/`ServerInfo`/…）⇒ 帧里装的是 DS 的日志文本，不可能是业务字段。
#     ③ `pointer_slot` —— 该位所在的 8 字节槽解码成用户态地址（0x00007FFF_xxxxxxxx 区间）⇒ 缓冲区里的指针残骸。
#   以上三层之外、又「原版稳定非零 / 我方 0」的位置 = **UNRESOLVED**：默认拒绝出表（退出 1）。
#   ⇒ 这类位置要么补独立赋值/未赋值证据，要么明确用 `--accept-unresolved` 记成待查账面。
#
# ★ 分组口径（同轮补）：样本按 (request.bin 的 sha256, fixture.sql 的 sha256, manifest.originalSha256) 分组，
#   只在**同一组**内算 `varying`；不同组之间的差异不自动当残值（那是输入/夹具/版本身份不同）。
import hashlib
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..', '..'))
EVID = os.path.join(ROOT, 'build', 'ds-native-ab')
CASES = ('04-normal', '04-space', '04-dquote', '04-squote')

# 原版 DS 自己的日志标记：命中说明该段字节是日志行文本，不是角色数据。
LOG_TOKENS = ('[ServerManager]', 'ServerInfo', 'AddServer', 'DelServer',
              '[Broadcast]', '[DB]', '[GuildRegistry]', '[DataServer]')
# 用户态地址区间（Windows x64 常见模块/堆映射：0x00007FFx_xxxxxxxx）。
USER_PTR_LO, USER_PTR_HI = 0x0000700000000000, 0x0000800000000000
# 名字槽门被拒的三支（原版这条支**只写** [0..43]：见 `04-*` 用例注释与
# `sub_1400210D0:235-255` 的门）⇒ 数据区 [104..7456) 里的一切都是复用发送缓冲的旧内容。
GATE_REJECTED = ('04-space', '04-dquote', '04-squote')
# ★ D-03（2026-11-04 重写）：`[7456..9129)` **不是**恒定的"非列区"。旧依据（BatchS 的「读而不入」四列集）
#   实际描述的是 **0xE7/02 BattleCore 整行复制**那 34 列，与本帧无关，属跨路径套用。
#   一手证据（2026-11-03 动态实测，`build/ds-dyn-e1/20261103-105915-gate-wpm2/` 与 `…-105714-base2/`）：
#     门开（feature45=1 且 `Character.InventoryCoint` 有列）⇒ 原版把 1673B 列数据**全量**写进 [7456..9129)
#       （夹具 0x11 ⇒ 1673/1673 全 0x11）；
#     门关（发行备份无该列）⇒ 同窗口只有 520/1673 个进程内指针残值、零 0x11。
#   ⇒ 本类别改名 `tail_non_column_gate_closed`，且**只在门关组**（夹具 SQL 不出现 InventoryCoint）生效；
#     门开组这些位回到窗内（列数据必须逐字节比）。既有 `04-*` 证据全部来自门关部署，表内容不变、依据变窄。
TAIL_LO, TAIL_HI = 7456, 9129   # 原版 04 帧的币栏窗口 [7456..9129)
COINT_COL = b'InventoryCoint'


def sha_of(path):
    if not os.path.exists(path):
        return None
    with open(path, 'rb') as fh:
        return hashlib.sha256(fh.read()).hexdigest()


def load_samples(case):
    """一个用例的全部「两侧都在」的样本，带身份（request / fixture / original 二进制）。"""
    out = []
    if not os.path.isdir(EVID):
        return out
    for run in sorted(os.listdir(EVID)):
        base = os.path.join(EVID, run, case)
        po = os.path.join(base, 'original', 'main.bin')
        pw = os.path.join(base, 'rewrite', 'main.bin')
        if not (os.path.exists(po) and os.path.exists(pw)):
            continue
        manifest = {}
        mpath = os.path.join(EVID, run, 'manifest.json')
        if os.path.exists(mpath):
            try:
                manifest = json.load(open(mpath, encoding='utf-8'))
            except (OSError, ValueError):
                manifest = {}
        out.append({
            'run': run,
            'o': open(po, 'rb').read(),
            'w': open(pw, 'rb').read(),
            'request': sha_of(os.path.join(base, 'request.bin')),
            'fixture': sha_of(os.path.join(base, 'original', 'fixture.sql')),
            'fixture_text': read_text(os.path.join(base, 'original', 'fixture.sql')),
            'original_bin': manifest.get('originalSha256'),
            'rewrite_bin': manifest.get('rewriteSha256'),
        })
    return out


def read_text(path):
    """夹具 SQL 原文（用来判 feature45 门：夹具是否给 Character 加 InventoryCoint 列）。"""
    if not os.path.exists(path):
        return b''
    with open(path, 'rb') as fh:
        return fh.read()


def group_key(sample):
    return (sample['request'], sample['fixture'], sample['original_bin'])


def log_run_of(buf, pos):
    """pos 所在的可打印 ASCII 连续段里若含 DS 日志标记 ⇒ 返回该段，否则 None。"""
    lo = pos
    while lo > 0 and 0x20 <= buf[lo - 1] <= 0x7E:
        lo -= 1
    hi = pos
    while hi + 1 < len(buf) and 0x20 <= buf[hi + 1] <= 0x7E:
        hi += 1
    if hi - lo + 1 < 8:
        return None
    text = buf[lo:hi + 1]
    for token in LOG_TOKENS:
        if token.encode('ascii') in text:
            return text.decode('ascii', 'replace')
    return None


def pointer_of(buf, pos):
    """pos 所在 8 字节槽若是用户态地址 ⇒ 返回该地址，否则 None。"""
    base = pos & ~7
    if base + 8 > len(buf):
        return None
    value = struct.unpack_from('<Q', buf, base)[0]
    return value if USER_PTR_LO <= value < USER_PTR_HI else None


def pointer_slot_all(samples, pos):
    """该位所在的 8 字节槽在**每一个**样本里都解码成用户态地址 ⇒ 返回各样本的地址列表。

    ★ 不要求「整槽逐字节相同」：指针的低 32 位本来就随进程历史变化（那些位早已进 varying），
      剩下稳定的高位（0x00007FFB…）才是本类要豁免的对象。实测例：`04-normal` 的 [7580..7581] 在
      28 个样本里恒为 `fb 7f`，而同槽低 4 字节在两种历史下分别是 `000003ff` 与 `dc4cc330`。
    """
    base = pos & ~7
    values = []
    for sample in samples:
        buf = sample['o']
        if base + 8 > len(buf):
            return None
        value = struct.unpack_from('<Q', buf, base)[0]
        if not (USER_PTR_LO <= value < USER_PTR_HI):
            return None
        values.append(value)
    return values


def classify(case, samples, marker_len=44):
    """把 [marker_len..) 的每个位分到 varying / log_text / pointer / ours_nonzero / unresolved。"""
    groups = {}
    for sample in samples:
        groups.setdefault(group_key(sample), []).append(sample)
    key = max(groups, key=lambda k: len(groups[k]))
    group = groups[key]
    ref = group[-1]
    o, w = ref['o'], ref['w']
    # D-03：门关（夹具没给 Character 加 InventoryCoint 列）才允许把 [TAIL_LO..) 当非列残值。
    gate_open = any(COINT_COL in s.get('fixture_text', b'') for s in group)

    def at(buf, i):
        return buf[i] if i < len(buf) else 0

    varying, log_text, pointers, reject_unwritten, tail_residue, ours_nonzero, unresolved = [], [], [], [], [], [], []
    # ★ 2026-11-04 第二次同型修正：门关组的一整段币栏窗口 [TAIL_LO, 9129) 原版**一个写点都没有**
    #   （feature45 关 ⇒ 不查该列 ⇒ 不发数据），所以它和拒绝支的 [44..) 一样，属"整段未写"而不是
    #   "逐位采样撞上了才收"。旧写法只在采样到差异时才收位 ⇒ 整轮对拍里 `[8875]` 冒出
    #   0x05（其邻域就是 0x059A5C.. 这类堆指针残骸）时，四支 04-* 一起红，而单跑四支时全绿
    #   （进程历史不同）⇒ 判据不能依赖撞上。仍排在 `ours_nonzero` 之后 ⇒ 我方外泄数据照样当场红。
    tail_hi = min(TAIL_HI, len(o))
    if not gate_open:
        tail_residue = list(range(TAIL_LO, tail_hi))
    for i in range(marker_len, len(o)):
        if len({at(s['o'], i) for s in group}) > 1:
            varying.append(i)
            continue
        # 我方写非零而原版不同 ⇒ 真外泄，排在任何机制收窗之前 ⇒ 机制段里的外泄照样当场红。
        if at(o, i) != at(w, i) and at(w, i) != 0:
            ours_nonzero.append(i)
            continue
        # ★ 2026-11-04 第三次同型修正：两条**机制级**整段收窗必须排在「两侧取值相同 ⇒ 跳过」之前，
        #   否则"整段未写"实际只在采样撞上时才收位。本轮 `04-squote` 的 `[4061]` 就是这样漏的：
        #   存的样本里该位两侧都是 0（被旧的等值短路吃掉 ⇒ 表里 reject_branch_unwritten 为空），
        #   而整轮对拍时上一条请求的日志文本 `368) (55901) (368) (0)` 正好落在那儿 ⇒ 单字节假红。
        #   机制事实（不依赖撞上）：拒绝支 `sub_1400210D0:235-255`→`:248`→LABEL_303 只写 [0..43]，
        #   [44..) 全是上一条请求留下的复用缓冲；门关组的 [7456,9129) 原版一个写点都没有。
        if case in GATE_REJECTED:
            reject_unwritten.append(i)
            continue
        if not gate_open and TAIL_LO <= i < tail_hi:
            continue
        if at(o, i) == at(w, i):
            continue
        # 上面已收：拒绝支 [44..) 整段、门关组币栏整段 ⇒ 到这里的是"两侧不同、我方为 0、且无机制依据"的位。
        if log_run_of(o, i):
            log_text.append(i)
            continue
        if pointer_slot_all(group, i):
            pointers.append(i)
            continue
        unresolved.append(i)
    excluded = sorted(set(varying) | set(log_text) | set(pointers) | set(reject_unwritten)
                      | set(tail_residue) | set(unresolved))
    return {
        'runs': len(group),
        'groups': len(groups),
        'group_key': {'request': key[0], 'fixture': key[1], 'original_bin': key[2]},
        'frame_len': len(o),
        'varying': varying,
        'log_text': log_text,
        'pointer_slot': pointers,
        'reject_branch_unwritten': reject_unwritten,
        'feature45_gate_open': gate_open,
        'tail_non_column_gate_closed': tail_residue,
        'ours_nonzero': ours_nonzero,
        'unresolved': unresolved,
        'excluded': excluded,
        'run_dir': ref['run'],
    }


def refute():
    """两向反证：① 我方写非零错值必须当场拒；② 漏填稳定非零字段必须落进 unresolved（不得静默收窗）。"""
    base = bytearray(b'\x00' * 128)
    # 造一个「原版稳定非零、我方 0」的位：58 号位 = 0x42，且不属于日志文本/指针槽。
    original = bytearray(base)
    original[58] = 0x42
    rewrite = bytearray(base)
    samples = [{'run': 'synthetic', 'o': bytes(original), 'w': bytes(rewrite),
                'request': 'r', 'fixture': 'f', 'original_bin': 'b'}]
    verdict = classify('synthetic', samples)
    if 58 not in verdict['unresolved']:
        raise SystemExit('refute ②: 「漏填稳定非零字段」没有被判成 unresolved ⇒ 判据仍会静默收窗')
    # ① 我方写非零而原版不同 ⇒ 必须进 ours_nonzero（调用方据此拒绝出表）。
    bad = bytearray(base)
    bad[59] = 0x07
    samples2 = [{'run': 'synthetic', 'o': bytes(base), 'w': bytes(bad),
                 'request': 'r', 'fixture': 'f', 'original_bin': 'b'}]
    verdict2 = classify('synthetic', samples2)
    if 59 not in verdict2['ours_nonzero']:
        raise SystemExit('refute ①: 「我方写非零错值」没有被判成 ours_nonzero')
    # ③ 日志文本与指针槽两条豁免必须真的能识别（否则豁免等于没证据）。
    log = bytearray(base)
    log[50:80] = b'[ServerManager][5] ServerInfo (X) (55901)\x00'
    log[70] = 0x20  # 位点落在文本里，且与我们写的 0 不同
    v3 = classify('synthetic', [{'run': 's', 'o': bytes(log), 'w': bytes(base),
                                 'request': 'r', 'fixture': 'f', 'original_bin': 'b'}][:1])
    if 70 not in v3['log_text']:
        raise SystemExit('refute ③a: 日志文本豁免没有生效')
    ptr = bytearray(base)
    struct.pack_into('<Q', ptr, 64, 0x00007FFBDC4CC330)
    v4 = classify('synthetic', [{'run': 's', 'o': bytes(ptr), 'w': bytes(base),
                                 'request': 'r', 'fixture': 'f', 'original_bin': 'b'}])
    # 该地址的低两字节是 00 00，与原版相同 ⇒ 只有 64..69 这 6 位会进分类（其余位「两侧相等」不算差异）。
    if not set(range(64, 70)).issubset(set(v4['pointer_slot'])):
        raise SystemExit('refute ③b: 指针槽豁免没有生效：%s' % v4['pointer_slot'][:12])
    print('REFUTE PASSED: 漏填稳定非零 ⇒ unresolved；我方写非零错值 ⇒ 拒出表；日志文本/指针槽豁免各有正例')


def main(argv):
    # Windows 控制台默认 GBK：中文/⚠ 直接 print 会 UnicodeEncodeError（本轮实测踩过一次）。
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    except (AttributeError, ValueError):
        pass
    if '--refute' in argv:
        refute()
        return 0
    accept_unresolved = '--accept-unresolved' in argv
    audit_only = '--audit' in argv

    data, rows, unresolved_total = {}, [], 0
    for case in CASES:
        samples = load_samples(case)
        if not samples:
            raise SystemExit('no evidence for ' + case)
        verdict = classify(case, samples)
        if verdict['ours_nonzero']:
            raise SystemExit('%s: %d 个位我方写了非零值而原版不同（真缺陷，拒绝收窗）：%s'
                             % (case, len(verdict['ours_nonzero']), verdict['ours_nonzero'][:20]))
        unresolved_total += len(verdict['unresolved'])
        data[case] = verdict
        rows.append((case, verdict['runs'], verdict['groups'], len(verdict['excluded']),
                     9152 - 44 - len(verdict['excluded']), len(verdict['varying']),
                     len(verdict['log_text']), len(verdict['pointer_slot']),
                     len(verdict['reject_branch_unwritten']), len(verdict['unresolved']), verdict['run_dir']))

    header = '{:<11}{:>6}{:>7}{:>9}{:>9}{:>9}{:>8}{:>8}{:>8}{:>11}  {}'.format(
        'case', 'runs', 'groups', 'excluded', 'compared', 'varying', 'log', 'ptr', 'gscratch', 'UNRESOLVED', 'run')
    print(header)
    for r in rows:
        print('{:<11}{:>6}{:>7}{:>9}{:>9}{:>9}{:>8}{:>8}{:>8}{:>11}  {}'.format(*r))
    if unresolved_total:
        print('\n⚠ UNRESOLVED = %d 位：原版稳定非零、我方写 0，且既不是日志文本也不是指针槽。'
              % unresolved_total)
        print('  这类位正是「漏填稳定非零字段」的形状，默认拒绝写入收窗表；'
              '补独立赋值/未赋值证据后再收，或显式 --accept-unresolved 记账。')
    if audit_only:
        for case in CASES:
            if data[case]['unresolved']:
                print('  %s unresolved[:40] = %s' % (case, data[case]['unresolved'][:40]))
        return 0 if not unresolved_total else 3
    if unresolved_total and not accept_unresolved:
        raise SystemExit('有 %d 位未解释（见上表）⇒ 拒绝生成收窗表。' % unresolved_total)

    meta_path = os.path.join(HERE, 'residue_9152.json')
    meta = json.load(open(meta_path, encoding='utf-8')) if os.path.exists(meta_path) else {'_meta': {}}
    meta.setdefault('_meta', {})
    meta['_meta']['generated_from'] = [r[9] for r in rows]
    meta['_meta']['grouping'] = ('样本按 (request.bin sha256, original/fixture.sql sha256, manifest.originalSha256) 分组；'
                                 'varying 只在同一组内计算（2026-11-02 加）')
    meta['_meta']['rule'] = ('对每个用例取同组全部独立原版进程样本；下标 i>=44 若 ① 组内取值不全相同（历史/进程相关）、'
                             '② 原版该位落在含 DS 日志标记的可打印 ASCII 段里、③ 该位所在 8 字节槽解码为用户态地址，'
                             '则收窗。其余「原版稳定非零且我方 0」的位一律记 unresolved（默认拒绝出表）。'
                             '「我方写非零而原版不同」直接判失败（真缺陷）。')
    out = dict(meta)
    for case in CASES:
        v = data[case]
        if v['unresolved']:
            print('  ⚠ %s: %d 位 unresolved 已按 --accept-unresolved 记账' % (case, len(v['unresolved'])))
        out[case] = {
            'runs': v['runs'],
            'groups': v['groups'],
            'frame_len': v['frame_len'],
            'residue': v['excluded'],
            'varying': v['varying'],
            'log_text': v['log_text'],
            'pointer_slot': v['pointer_slot'],
            'reject_branch_unwritten': v['reject_branch_unwritten'],
            'feature45_gate_open': v['feature45_gate_open'],
            'tail_non_column_gate_closed': v['tail_non_column_gate_closed'],
            'diff_only_ours_zero': sorted(v['log_text'] + v['pointer_slot'] + v['reject_branch_unwritten']
                                          + v['tail_non_column_gate_closed'] + v['unresolved']),
            'unresolved': v['unresolved'],
        }
    json.dump(out, open(meta_path, 'w', encoding='utf-8'), ensure_ascii=False)

    def lines_of(xs):
        rows_out, cur = [], '            '
        for j, x in enumerate(xs):
            piece = str(x) + (',' if j < len(xs) - 1 else '')
            if len(cur) + len(piece) + 1 > 112:
                rows_out.append(cur.rstrip())
                cur = '            '
            cur += piece + ' '
        if cur.strip():
            rows_out.append(cur.rstrip().rstrip(','))
        return rows_out

    head = [
        '// 生成件（勿手改）：9152B 选角回帧的实测「非内容字节」下标表。',
        '// 再生成：python S21-DataServer/tools/NativeAB/gen_residue_9152.py（只读 build/ds-native-ab 的证据）。',
        '// 口径（2026-11-02 收紧后）：只在同 (request, fixture, original 二进制) 分组内判 varying；',
        '//   另外两类豁免各有机制证据 —— log_text（帧里装的是 DS 自己的日志行文本）、',
        '//   pointer_slot（8 字节槽解码为用户态地址 0x00007FFx…）。其余「原版稳定非零 / 我方 0」= unresolved，',
        '//   默认拒绝出表；本文件若含 unresolved，会在下面逐例点名（那是账面，不是已验）。',
        '// ★ D-03（2026-11-04）：tail_non_column 旧依据（BatchS 四列集）属 0xE7/02 BattleCore 复制、',
        '//   与本帧无关，已撤回。现类别是 tail_non_column_**gate_closed**：2026-11-03 动态实测证明',
        '//   feature45 门开时 [7456..9129) 是 1673B 币栏列数据（1673/1673 全 0x11），门关时才是指针残值；',
        '//   故夹具出现 InventoryCoint 列的组一律不再收窗（那些位回到窗内逐字节比）。',
        '//   本表全部样本来自门关部署 ⇒ 位集与旧表同形，但依据收窄到「仅门关」。',
        '// 窗内真比较的字节数（excluded 已含 unresolved）：',
    ] + ['//   %s：%d 位比较 / %d 位收窗（%d 个独立原版进程样本，%d 组）%s'
         % (c, k, b, n, g, '' if not u else '；⚠ unresolved %d 位待独立证据' % u)
         for c, n, g, b, k, _v, _l, _p, _gs, u, _d in rows] + [
        '// 其余每一位（含帧头 [0..43]）都在窗内逐字节比较。',
        'internal static partial class Program',
        '{',
        '    /// <summary>9152B 巨帧的实测非内容下标（按用例分别测算，见文件头与 residue_9152.json）。</summary>',
        '    private static int[] Residue9152(string id) => id switch',
        '    {',
    ]
    body = []
    for case in CASES:
        body.append('        "%s" => new[]' % case)
        body.append('        {')
        body += lines_of(data[case]['excluded'])
        body.append('        },')
    tail = ['        _ => throw new System.ArgumentException("unknown 9152 residue key: " + id),', '    };', '}']
    open(os.path.join(HERE, 'Program.Residue9152.cs'), 'w', encoding='utf-8').write(
        '\n'.join(head + body + tail) + '\n')
    print('generated', [(r[0], r[3], r[8]) for r in rows])
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
