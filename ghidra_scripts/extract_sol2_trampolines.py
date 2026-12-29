#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
★ 枚举 sol2 成员访问的「类型蹦床」（trampoline）家族，并判定每个蹦床的读写宽度。

=== 机制（本轮坐实，见规格 §十三）===
属性注册器（每个属性一个，如 sub_14006D090 对应 "CloseCount"）体内做的是：

    n30 = *p_n30;                                  // 偏移值，例如 30
    lua_pushlightuserdata(state, 30);              // ← 偏移作为 upvalue
    lua_pushcclosure(state, sub_140122560, 2);     // ← 共享蹦床
    lua_setfield(state, idx, "CloseCount");

sub_140122560 只是转发壳：

    __int64 sub_140122560(__int64 a1) { return sub_14002A4D0(a1, sub_14012A260); }

sub_14012A260 = **1 字节（char / unsigned char / bool）** 的读写蹦床：
  v2 = lua_touserdata(a1, -2)          // 偏移 upvalue
  v5 = sub_14011FE60(a1, 1, &v9)       // arg1(self) → 对象基址
  argc-1 == 0  ⇒ GET:  lua_pushlstring(&byte@(v2+v5), 1)
  argc-1 == 1  ⇒ SET:  *(BYTE*)(v2+v5) = *lua_tolstring(arg2)

⇒ **成员类型 == 哪个蹦床**。所以要枚举「谁被 sub_14002A4D0(_, T) 引用」。

=== ⚠ 踩过的坑（写下来防复发）===
shard JSON 里**函数体文本内的 sub_ 名是大写 hex**（`sub_14012A260`），
而 shard JSON 的**顶层键是小写且带 0x 前缀**（`0x14012a260`）。
⇒ 查表必须做 `'0x' + name[4:].lower()`，不能只 `.lower()`。
"""
import glob
import json
import os
import re
import sys
from collections import Counter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # 仓库根（随仓库位置自动推导；2026-09-24 换机订正，原为写死旧机 C 盘桌面路径）
SHARD_DIR = os.path.join(ROOT, 'ida_pseudo', 'GameServer_pseudo')

FWD_PAT = re.compile(r'sub_14002A4D0\([^,()]+,\s*(sub_[0-9A-Fa-f]+)\s*\)')
# 转发壳的判据：整个函数体只做一次转发（长度极短，且只出现一次 sub_14002A4D0）
SHELL_MAX = 200


def key_of(sub_name: str) -> str:
    """`sub_14012A260` → `0x14012a260`（shard 顶层键的规范形态）。"""
    return '0x' + sub_name[4:].lower()


def main() -> int:
    bodies: dict[str, str] = {}
    for path in sorted(glob.glob(os.path.join(SHARD_DIR, 'shard_*.json'))):
        for addr, body in json.load(open(path, encoding='utf-8')).items():
            bodies[addr.lower()] = body
    print(f'[i] {len(bodies)} bodies', file=sys.stderr)

    # ① 找转发壳
    fwd: dict[str, str] = {}
    for addr, body in bodies.items():
        if len(body) > SHELL_MAX:
            continue
        targets = FWD_PAT.findall(body)
        if len(targets) == 1:
            fwd[addr] = key_of(targets[0])
    print(f'[i] forwarder shells = {len(fwd)}', file=sys.stderr)

    tramps = Counter(fwd.values())
    print(f'[i] distinct trampolines = {len(tramps)}', file=sys.stderr)

    rows = []
    for t, refs in tramps.most_common():
        body = bodies.get(t)
        if not body:
            print(f'[!] {t} MISSING', file=sys.stderr)
            rows.append({'tramp': t, 'refs': refs, 'kind': 'missing'})
            continue

        # 写入宽度：*(_BYTE|_WORD|_DWORD|_QWORD *)(...)
        widths = sorted(set(re.findall(r'\*\(_(BYTE|WORD|DWORD|QWORD)\s*\*\)', body)))
        # 读出的字符串长度：lua_pushlstring(a1, x, N)
        pushlens = sorted(set(re.findall(r'lua_pushlstring\([^,]+,[^,]+,\s*(\d+)\s*\)', body)))
        # 是否把结果当数字推
        push_num = sorted(set(re.findall(r'lua_push(integer|number|lua_Integer|boolean)\(', body)))

        if 'lua_pushlstring' in body:
            kind = 'string'
        elif push_num:
            kind = 'number'
        else:
            kind = 'other'

        rows.append({
            'tramp': t, 'refs': refs, 'kind': kind,
            'write_width': widths, 'push_len': pushlens, 'push_num': push_num,
            'body_len': len(body), 'body': body,
        })

    # ② 汇总：按 (kind, write_width, push_len) 分组
    print('\n[i] === 分组 ===', file=sys.stderr)
    grp = Counter()
    for r in rows:
        if r['kind'] == 'missing':
            continue
        grp[(r['kind'], tuple(r['write_width']), tuple(r['push_len']))] += 1
    for k, n in grp.most_common():
        print(f'    kind={k[0]:7s} width={str(list(k[1])):22s} pushlen={list(k[2])}  ×{n}',
              file=sys.stderr)

    out = os.path.join(ROOT, 'S21-GameServer', 'reverse-artifacts', 'sol2_trampolines.json')
    with open(out, 'w', encoding='utf-8') as fh:
        json.dump(rows, fh, ensure_ascii=False, indent=1)
    print(f'\n[✓] wrote {out} ({len(rows)} rows)', file=sys.stderr)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
