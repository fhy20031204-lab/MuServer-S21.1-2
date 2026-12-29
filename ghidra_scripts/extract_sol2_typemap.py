#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
★★★ 权威表：sol2 成员访问蹦床 → (成员类型, 宿主类, 读写宽度)。

=== 完整机制链（2026-09-19 逐环坐实）===
① 属性注册器（每属性一个）
      sub_14006D090(v99, "CloseCount", &n30)       // n30 = 30
   体内：
      lua_pushlightuserdata(state, 30);            // 偏移 → upvalue
      lua_pushcclosure(state, sub_140122560, 2);   // 共享蹦床
      lua_setfield(state, idx, "CloseCount");

② 转发壳（241 个，一蹦床一壳）
      sub_140122560(a1) { return sub_14002A4D0(a1, sub_14012A260); }

③ 蹦床（真正的读写者）
      v2 = lua_touserdata(a1, -2)                  // 偏移 upvalue
      v5 = <RESOLVER>(a1, 1, &v9)                  // self → 对象基址
      argc-1 == 0 ⇒ GET ;  argc-1 == 1 ⇒ SET

   ★ 成员类型 ← 由 ③ 的读写宽度 + 读出的 push 类型决定：
       *(_BYTE*)=... + pushlstring(len 1)   ⇒ char / u8 串
       *(_BYTE*)=... + pushboolean          ⇒ bool
       *(_BYTE*)=... + pushinteger          ⇒ unsigned char / signed char
       *(_WORD*)=... + pushinteger          ⇒ unsigned/signed short
       *(_DWORD*)=... + pushinteger(*int)   ⇒ int（有符号）
       *(_DWORD*)=... + pushinteger(uint)   ⇒ unsigned int / unsigned long
       *(_DWORD*)=... + pushnumber(float)   ⇒ float
       *(_QWORD*)=...                       ⇒ __int64 / unsigned __int64

   ★ 宿主类 ← 由 ③ 调用的 RESOLVER 决定（resolver 内部走
     `ctti_get_type_name<T>`，字符串直接给出类名）：
       sub_14011FE60 → ctti_get_type_name<struct OBJECTSTRUCT>
       sub_140087AD0 → ctti_get_type_name<class CItem>
       ...（其余 resolver 同法）

=== ⚠ 坑（防复发）===
shard 顶层键是小写带 `0x` 前缀；函数体文本里的 sub_ 名是大写 hex。
⇒ 查表用 `'0x' + name[4:].lower()`。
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
RESOLVER_PAT = re.compile(r'(sub_[0-9A-Fa-f]+)\(\s*a1\s*,\s*1\s*,\s*&')
CTTI_PAT = re.compile(r'ctti_get_type_name<\s*(?:struct\s+|class\s+)?([A-Za-z_]\w*)\s*>')
SHELL_MAX = 200


def key_of(sub: str) -> str:
    return '0x' + sub[4:].lower()


def main() -> int:
    bodies: dict[str, str] = {}
    for path in sorted(glob.glob(os.path.join(SHARD_DIR, 'shard_*.json'))):
        for addr, body in json.load(open(path, encoding='utf-8')).items():
            bodies[addr.lower()] = body
    print(f'[i] {len(bodies)} bodies', file=sys.stderr)

    # ---- resolver → owner class ----
    resolver_owner: dict[str, str] = {}
    for addr, body in bodies.items():
        m = CTTI_PAT.search(body)
        if m:
            # 该函数是否是 lazy-init 壳（含 qword_xxx = sub_xxx() 赋值）
            resolver_owner[addr] = m.group(1)
    print(f'[i] ctti(type-name) getters = {len(resolver_owner)}', file=sys.stderr)
    # 反向：resolver 壳（返回 qword_XXX = sub_YYY()）→ 追到 ctti 体
    resolver_map: dict[str, str] = {}
    for addr, body in bodies.items():
        if len(body) > 600:
            continue
        m = re.search(r'=\s*\(__int64\)(sub_[0-9A-Fa-f]+)\(\)', body)
        if m and 'ThreadLocalStoragePointer' in body:
            inner = key_of(m.group(1))
            # inner 可能是另一个壳
            chain = inner
            for _ in range(3):
                nxt = re.search(r'=\s*\(__int64\)(sub_[0-9A-Fa-f]+)\(\)',
                                bodies.get(chain, ''))
                if not nxt:
                    break
                chain = key_of(nxt.group(1))
            if chain in resolver_owner:
                resolver_map[addr] = resolver_owner[chain]
    print(f'[i] resolver → owner: {dict(sorted(resolver_map.items()))}', file=sys.stderr)

    # ---- 转发壳 → trampoline ----
    fwd: dict[str, str] = {}
    for addr, body in bodies.items():
        if len(body) > SHELL_MAX:
            continue
        t = FWD_PAT.findall(body)
        if len(t) == 1:
            fwd[addr] = key_of(t[0])

    rows = []
    for _shell, tramp in sorted(fwd.items(), key=lambda kv: kv[1]):
        body = bodies.get(tramp)
        if not body:
            continue
        widths = sorted(set(re.findall(r'\*\(_(BYTE|WORD|DWORD|QWORD)\s*\*\)', body)))
        pushlens = sorted(set(re.findall(r'lua_pushlstring\([^,]+,[^,]+,\s*(\d+)\s*\)', body)))
        pushint = 'lua_pushinteger' in body
        pushnum = 'lua_pushnumber' in body
        pushbool = 'lua_pushboolean' in body
        pushlstr = 'lua_pushlstring' in body
        # 读侧的 signedness：*(int *) vs *(unsigned int *)
        signed = bool(re.search(r'\*\(int\s*\*\)', body))
        unsigned = bool(re.search(r'\*\(unsigned (?:int|char|short|__int64|long)\s*\*\)', body))
        rm = RESOLVER_PAT.search(body)
        resolver = key_of(rm.group(1)) if rm else None
        owner = resolver_map.get(resolver) if resolver else None

        rows.append({
            'tramp': tramp, 'width': widths, 'push_len': pushlens,
            'push_integer': pushint, 'push_number': pushnum,
            'push_boolean': pushbool, 'push_lstring': pushlstr,
            'read_signed': signed, 'read_unsigned': unsigned,
            'resolver': resolver, 'owner': owner,
            'has_setter': 'luaL_error' in body and 'aSolIncorrectNu' in body,
        })

    # ---- 汇总成「类型族」----
    def classify(r):
        w = r['width'][0] if len(r['width']) == 1 else ('MULTI' if r['width'] else '?')
        if r['push_lstring']:
            t = 'char[]/string-1B'
        elif r['push_boolean']:
            t = 'bool'
        elif r['push_number']:
            t = 'float'
        elif r['push_integer']:
            t = 'unsigned' if r['read_unsigned'] else ('int' if r['read_signed'] else 'int?')
        else:
            t = '?'
        return f'{w}:{t}'

    fam = Counter()
    for r in rows:
        fam[(classify(r), r['owner'])] += 1
    print('\n[i] === 类型族 × 宿主类 ===', file=sys.stderr)
    for k, n in sorted(fam.items(), key=lambda kv: (-kv[1], str(kv[0]))):
        print(f'    {k[0]:22s} owner={str(k[1]):14s} ×{n}', file=sys.stderr)

    out = os.path.join(ROOT, 'S21-GameServer', 'reverse-artifacts', 'sol2_type_map.json')
    with open(out, 'w', encoding='utf-8') as fh:
        json.dump({
            'families': {f'{k[0]}|{k[1]}': v for k, v in fam.items()},
            'resolver_owner': resolver_map,
            'rows': rows,
        }, fh, ensure_ascii=False, indent=1)
    print(f'\n[✓] wrote {out} ({len(rows)} trampolines)', file=sys.stderr)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
