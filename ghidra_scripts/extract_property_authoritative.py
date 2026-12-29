#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
把「属性名 → 偏移」与「属性名 → 蹦床」配对，得到最终的
**属性名 → (偏移, 成员类型, 宿主类, 读写宽度)** 权威表。

配对依据（实测）：属性注册器体内同时包含
  · 偏移值（`n30 = *p_n30;` → 由调用点的 &n30_1 给出）
  · 蹦床（`lua_pushcclosure(state, sub_140122560, 2)`）

⇒ 只要解析**注册器函数体**，就能一次拿到两者。
"""
import glob
import json
import os
import re
import sys
from collections import Counter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # 仓库根（随仓库位置自动推导；2026-09-24 换机订正，原为写死旧机 C 盘桌面路径）
SHARD_DIR = os.path.join(ROOT, 'ida_pseudo', 'GameServer_pseudo')

# 调用点：sub_14006D090(\n v99,\n aClosecount,\n // \"CloseCount\"\n &n30_1);
REG_PAT = re.compile(
    r'(sub_[0-9A-Fa-f]+)'
    r'\(\s*\\n'
    r'\s*v99\s*,\s*\\n'
    r'\s*a\w+\s*,\s*'
    r'//\s*'
    r'\\"([A-Za-z_]\w*)\\"'
)
# 偏移绑定（与 extract_prop_offsets.py 同源，已验证 691）
OFFSET_PAT = re.compile(
    r'=\s*(\d+)\s*;'
    r'\\n'
    r'\s*sub_[0-9A-Fa-f]+'
    r'\(\s*\\n'
    r'\s*v99\s*,\s*\\n'
    r'\s*a\w+\s*,\s*'
    r'//\s*'
    r'\\"'
    r'([A-Za-z_]\w*)'
    r'\\"'
)
# 注册器体内的蹦床
CLOSURE_PAT = re.compile(
    r'lua_pushcclosure\(\s*[^,]+,\s*(sub_[0-9A-Fa-f]+)\s*,'
)


def key_of(sub: str) -> str:
    return '0x' + sub[4:].lower()


def main() -> int:
    bodies: dict[str, str] = {}
    for path in sorted(glob.glob(os.path.join(SHARD_DIR, 'shard_*.json'))):
        for addr, body in json.load(open(path, encoding='utf-8')).items():
            bodies[addr.lower()] = body

    typemap = json.load(open(
        os.path.join(ROOT, 'S21-GameServer', 'reverse-artifacts', 'sol2_type_map.json'),
        encoding='utf-8'))
    tramp_types = {r['tramp']: r for r in typemap['rows']}

    # ★ 注册器 push 的是**转发壳**（如 0x140122560），壳再转发到真蹦床
    #   ⇒ 需要先把壳解析成蹦床。壳体就是 `return sub_14002A4D0(a1, sub_T);`
    FWD_IN_BODY = re.compile(r'return\s+sub_14002A4D0\([^,()]+,\s*(sub_[0-9A-Fa-f]+)\s*\)')

    def resolve_tramp(shell_key: str) -> str | None:
        """壳 → 真蹦床（最多追 2 层）。"""
        cur = shell_key
        for _ in range(3):
            if cur in tramp_types:
                return cur
            body = bodies.get(cur)
            if not body:
                return None
            m = FWD_IN_BODY.search(body)
            if not m:
                return None
            cur = key_of(m.group(1))
        return None

    host = open(os.path.join(SHARD_DIR, 'shard_002.json'), encoding='utf-8').read()
    reg = dict((n, s) for s, n in REG_PAT.findall(host))
    off = {n: int(v) for v, n in OFFSET_PAT.findall(host)}
    print(f'[i] registrars={len(reg)} offsets={len(off)}', file=sys.stderr)

    rows, unresolved, no_reg = [], [], []
    for name, offv in off.items():
        sub = reg.get(name)
        if not sub:
            no_reg.append(name)
            continue
        body = bodies.get(key_of(sub))
        if not body:
            unresolved.append((name, 'body missing'))
            continue
        m = CLOSURE_PAT.search(body)
        if not m:
            unresolved.append((name, 'no pushcclosure'))
            continue
        tm = resolve_tramp(key_of(m.group(1)))
        if not tm:
            unresolved.append((name, f'shell {key_of(m.group(1))} unresolvable'))
            continue
        info = tramp_types.get(tm)
        if not info:
            unresolved.append((name, f'tramp {tm} not in typemap'))
            continue
        rows.append({
            'name': name, 'offset': offv, 'registrar': sub, 'tramp': tm,
            'owner': info['owner'], 'width': info['width'],
            'push_integer': info['push_integer'], 'push_number': info['push_number'],
            'push_boolean': info['push_boolean'], 'push_lstring': info['push_lstring'],
            'read_signed': info['read_signed'], 'read_unsigned': info['read_unsigned'],
            'has_setter': info['has_setter'],
        })

    print(f'[i] paired = {len(rows)}', file=sys.stderr)
    print(f'[i] no registrar = {len(no_reg)} {no_reg[:10]}', file=sys.stderr)
    print(f'[i] unresolved = {len(unresolved)} {unresolved[:10]}', file=sys.stderr)

    print('\n[i] trampoline census in property table:', file=sys.stderr)
    for tm, n in Counter(r['tramp'] for r in rows).most_common():
        i = tramp_types.get(tm, {})
        w = i.get('width')
        k = ('lstr' if i.get('push_lstring') else 'bool' if i.get('push_boolean')
             else 'float' if i.get('push_number') else 'int' if i.get('push_integer')
             else '?')
        print(f'    {tm:14s} ×{n:3d}  width={str(w):8s} kind={k:5s} '
              f'signed={int(bool(i.get("read_signed")))} '
              f'unsigned={int(bool(i.get("read_unsigned")))} '
              f'setter={int(bool(i.get("has_setter")))}', file=sys.stderr)

    out = os.path.join(ROOT, 'S21-GameServer', 'reverse-artifacts',
                       'property_authoritative.json')
    with open(out, 'w', encoding='utf-8') as fh:
        json.dump({'rows': rows, 'unresolved': unresolved, 'no_registrar': no_reg},
                  fh, ensure_ascii=False, indent=1)
    print(f'\n[✓] wrote {out}', file=sys.stderr)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
