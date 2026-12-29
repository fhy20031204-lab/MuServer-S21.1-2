#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
配对「属性名 → 偏移」与「属性名 → sol2 类型绑定」。

=== 为什么需要这个脚本 ===
extract_prop_offsets.py 已经拿到 691 条「名 → 偏移」。但**写回**必须知道每个属性的
**成员类型宽度**（int? unsigned short? char[9] 字符串? 嵌套 EFFECT_OPTION?），
否则 `obj.Map = 300000` 这类越界写会静默截断/踩坏相邻字段。

=== 类型信息在哪 ===
注册块的形态（实测，repr 逐字符确认过）是：

    n30_1 = 30;
    sub_14006D090(
      v99,
      aClosecount,                                // "CloseCount"
      &n30_1);

⇒ 每个属性有**自己专属的 registrar 函数** `sub_14006D090`。
   类型信息在**那个函数的函数体里**（它内部构造
   `sol::u_detail::binding<T, MEMBERTYPE OBJECTSTRUCT::*, OBJECTSTRUCT>::vftable`），
   **不在**调用点。

⇒ 所以本脚本做两步：
   ① 抽出 (registrar_sub, prop_name, offset) 三元组 —— 693 条；
   ② 对每个 registrar_sub，在**全部 39 个 shard** 里找它的函数体，抽 vftable 里的类型。

=== 实测诊断结论（2026-09-19）===
  · width-write 形态统计：QWORD 48 / DWORD 7 / WORD 3 / BYTE 1 —— 这是**属性表本身**
    的 `sol::table` 内部写入，不是成员类型，**不可当类型用**（很重要，别误采）。
  · `binding<...>::vftable` 在 shard_002 命中 **0** —— 属性注册块与类型绑定
    **不在同一处**，必须靠 registrar 反查。
"""
import glob
import json
import os
import re
import sys
from collections import Counter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # 仓库根（随仓库位置自动推导；2026-09-24 换机订正，原为写死旧机 C 盘桌面路径）
SHARD_DIR = os.path.join(ROOT, 'ida_pseudo', 'GameServer_pseudo')

# 偏移绑定（已验证 691 命中，与 extract_prop_offsets.py 同源）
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

# registrar 调用：sub_14006D090(\n v99,\n aClosecount,\n // \"CloseCount\"
REG_PAT = re.compile(
    r'(sub_[0-9A-Fa-f]+)'
    r'\(\s*\\n'
    r'\s*v99\s*,\s*\\n'
    r'\s*a\w+\s*,\s*'
    r'//\s*'
    r'\\"([A-Za-z_]\w*)\\"'
)

# vftable 类型串（放宽：允许类型名里带空格/逗号/冒号）
VF_PAT = re.compile(r'binding<([^;]{0,240}?)>::`vftable')

# 成员指针形态：<PROPTYPE, MEMBERTYPE OWNER::*, OWNER>
MEMPTR_PAT = re.compile(
    r'(?P<prop>[^,<>]+?)\s*,\s*'
    r'(?P<mem>.+?)\s+(?P<own>[A-Za-z_]\w*)\s*::\s*\*\s*,\s*'
    r'(?P<own2>[A-Za-z_]\w*)\s*$'
)


def main() -> int:
    shards = sorted(glob.glob(os.path.join(SHARD_DIR, 'shard_*.json')))
    print(f'[i] {len(shards)} shard(s)', file=sys.stderr)

    # 载入全部 shard 文本（一次，后面反复查）
    bodies: dict[str, str] = {}
    for path in shards:
        data = json.load(open(path, encoding='utf-8'))
        for addr, body in data.items():
            bodies[addr] = body
    print(f'[i] {len(bodies)} function bodies loaded', file=sys.stderr)

    # ---- ① 从 shard_002 抽 registrar → 属性名 ----
    host = open(os.path.join(SHARD_DIR, 'shard_002.json'), encoding='utf-8').read()
    reg = REG_PAT.findall(host)
    off = OFFSET_PAT.findall(host)
    print(f'[i] registrar hits = {len(reg)}, offset hits = {len(off)}', file=sys.stderr)

    # offset 的 (offset, name)，reg 的 (sub, name) —— 按 name join
    off_by_name = {name: int(val) for val, name in off}
    reg_by_name = {name: sub for sub, name in reg}
    missing_reg = [n for n in off_by_name if n not in reg_by_name]
    print(f'[i] names with offset but no registrar: {len(missing_reg)} '
          f'{missing_reg[:8]}', file=sys.stderr)

    # ---- ② registrar 体里抽类型 ----
    unmatched: list[str] = []
    rows: list[dict] = []
    for name, off_val in sorted(off_by_name.items(), key=lambda kv: kv[1]):
        sub = reg_by_name.get(name)
        body = bodies.get(sub) if sub else None
        if not body:
            unmatched.append(name)
            rows.append({'name': name, 'offset': off_val, 'registrar': sub,
                         'prop_type': None, 'member_type': None, 'owner': None,
                         'why': 'registrar body not in dumps'})
            continue
        m = VF_PAT.search(body)
        if not m:
            unmatched.append(name)
            rows.append({'name': name, 'offset': off_val, 'registrar': sub,
                         'prop_type': None, 'member_type': None, 'owner': None,
                         'why': 'no binding<> vftable in registrar body'})
            continue
        inner = m.group(1)
        mp = MEMPTR_PAT.match(inner.strip())
        if not mp:
            unmatched.append(name)
            rows.append({'name': name, 'offset': off_val, 'registrar': sub,
                         'prop_type': inner.strip(), 'member_type': None,
                         'owner': None, 'why': 'binding<> present but not a member-ptr form'})
            continue
        rows.append({
            'name': name, 'offset': off_val, 'registrar': sub,
            'prop_type': mp.group('prop').strip(),
            'member_type': mp.group('mem').strip(),
            'owner': mp.group('own').strip(),
            'why': None,
        })

    print(f'[i] resolved = {sum(1 for r in rows if r["member_type"])}/{len(rows)}', file=sys.stderr)
    print(f'[i] unmatched = {len(unmatched)} {unmatched[:15]}', file=sys.stderr)

    mt = Counter(r['member_type'] for r in rows if r['member_type'])
    print('[i] member_type census:', dict(mt.most_common(30)), file=sys.stderr)
    ow = Counter(r['owner'] for r in rows if r['owner'])
    print('[i] owner census:', dict(ow), file=sys.stderr)

    out = os.path.join(ROOT, 'S21-GameServer', 'reverse-artifacts', 'property_types.json')
    with open(out, 'w', encoding='utf-8') as fh:
        json.dump({'rows': rows, 'member_types': dict(mt), 'owners': dict(ow),
                   'unmatched': unmatched}, fh, ensure_ascii=False, indent=1)
    print(f'[✓] wrote {out}', file=sys.stderr)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
