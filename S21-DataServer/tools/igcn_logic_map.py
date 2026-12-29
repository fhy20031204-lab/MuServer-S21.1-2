#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 S13/S12 的 DataServer 分发器与 S21 主档按「逻辑锚」对撞，产出机读对照表。

为什么不用码号对齐（2026-10-19 立）
----------------------------------
同一个 head/sub 在 S13 与 S21 之间**既可能同逻辑、也可能换了系统**；反过来，
同一个系统也可能换了码号（PersonalShop 0x25 → 0x7C）。所以本表以
**SQL 表/过程名**为主锚、**方法名**为次锚、码号只作索引：

  class 取值
    same_code_same_table   同码 + 表交集非空      → 可直接当语义旁证
    same_code_diff_table   同码 + 两侧都有表但不相交 → 码没变、系统换了（危险）
    same_code_no_anchor    同码 + 我方主档无 sqlgrp（内联 SQL 或纯内存）→ 待人工验
    same_code_missing      同码 + 我方主档无此行     → S21 删/并/未进主档
    ref_no_sql             参照侧是纯内存系统（无 SQL）
    ref_unattributed       参照侧函数体归因失败

  our_moved_to 列：若 ref 的表在我方**别的码**上出现，则填 `0xNN/ss` —— 即「同逻辑异码」。

用法
----
    python S21-DataServer/tools/igcn_logic_map.py \
        --ref-root "E:\\IGCN S21" \
        --out S21-DataServer/docs/igcn_ds_logic_map.tsv

口径与边界
----------
* ref 树是 **MuEmu S13**（`emulador-muemu-s13/source-files/DataServer/DataServer`），
  与 S21 同出 Webzen 血脉，但**不是同代**；本表只回答「像不像」，不回答「对不对」。
* 我方 sqlgrp 取自 `ds_dispatcher_profile.tsv`（09-05 代抽取）；**空值不代表无 SQL**，
  内联在分发器里的分支（0x80/0xBC/0x10 部分）本来就抓不到 ⇒ 单列为 no_anchor。
* 本表**不承载覆盖率**，也不改任何铁律；引用时按项目既有「双锚」规矩
  （MUDevs 伪码地址 + 源码 file:line）。
"""
import argparse
import collections
import os
import re
import sys

SQL_TABLE_RX = re.compile(
    r'(?:FROM|INTO|UPDATE|JOIN|EXEC(?:UTE)?)\s+\[?(?:dbo\]?\.)?\[?([A-Za-z_][A-Za-z0-9_]{2,60})\]?',
    re.I)
NOT_TABLE = {
    'SELECT', 'WHERE', 'VALUES', 'SET', 'INTO', 'FROM', 'AND', 'OR', 'TOP', 'ORDER', 'BY',
    'AS', 'ON', 'LEFT', 'RIGHT', 'INNER', 'OUTER', 'NULL', 'COUNT', 'GETDATE', 'SYSDATE',
    'DUAL', 'CALL',
}


def tables_of(text):
    out = set()
    for m in SQL_TABLE_RX.finditer(text):
        name = m.group(1)
        if name.upper() in NOT_TABLE:
            continue
        if name.upper().startswith(('SP_', 'SYS', 'XP_')):
            continue
        out.add(name.lower())
    return out


def parse_s13_dispatcher(path):
    """返回 [(head, sub, call)]；call 形如 gNpcTalk.GDNpcSantaClausRecv / DS_GDReqCastleTotalInfo。"""
    entries = []
    head = None
    pending = None          # 当前等待 call 的 sub
    for line in open(path, encoding='utf-8', errors='ignore'):
        line = line.rstrip('\n')
        m = re.match(r'^\tcase (0x[0-9A-Fa-f]+):', line)
        if m:
            head = int(m.group(1), 16)
            pending = None
            continue
        m = re.match(r'^\t\tcase (0x[0-9A-Fa-f]+):', line)
        if m and head is not None:
            sub = int(m.group(1), 16)
            entries.append([head, sub, ''])
            pending = len(entries) - 1
            continue
        if pending is not None:
            m = re.match(r'^\t\t\t([A-Za-z_]\w*(?:\.[A-Za-z_]\w*)?)\s*\(', line)
            if m:
                entries[pending][2] = m.group(1)
                pending = None
    return [tuple(e) for e in entries]


def build_file_index(base):
    """文件 → 表集合；方法名 → 文件（按 `Xxx::Method` 或系统名匹配）。"""
    file_tables = {}
    file_text = {}
    for name in os.listdir(base):
        if not name.lower().endswith('.cpp'):
            continue
        text = open(os.path.join(base, name), encoding='utf-8', errors='ignore').read()
        file_text[name] = text
        tabs = tables_of(text)
        if tabs:
            file_tables[name] = tabs
    return file_tables, file_text


def extract_function_body(text, func):
    """取函数体（从定义处的第一个 '{' 起按花括号配对）；找不到返回空串。
    只认「定义」形态（前面是返回类型或 `Class::`），避免命中调用点。"""
    pattern = re.compile(
        r'(?:^|\n)\s*(?:[\w:\*\&<>]+\s+)+' + re.escape(func) + r'\s*\([^;{)]*\)\s*(?://[^\n]*)?\s*\{', re.M)
    m = pattern.search(text)
    if not m:
        m2 = re.search(r'::' + re.escape(func) + r'\s*\([^;{)]*\)\s*(?://[^\n]*)?\s*\{', text)
        if not m2:
            return ''
        start = m2.end() - 1
    else:
        start = m.end() - 1
    depth = 0
    for i in range(start, len(text)):
        if text[i] == '{':
            depth += 1
        elif text[i] == '}':
            depth -= 1
            if depth == 0:
                return text[start:i + 1]
    return text[start:]


def resolve_method(method, file_tables, file_text):
    """返回 (file, body)。file 为 None 表示未归因。"""
    if not method:
        return None, ''
    dispatcher = 'DataServerProtocol.cpp'
    if '.' in method:
        system, func = method.split('.', 1)
        system = re.sub(r'^g_?', '', system)
        # ① 精确同名文件（Quest.cpp / GensSystem.cpp …）
        for name in file_text:
            if name.lower() == (system + '.cpp').lower():
                body = extract_function_body(file_text[name], func)
                return name, body
        # ② 文件名包含系统名
        for name in file_text:
            if name != dispatcher and system.lower() in name.lower():
                body = extract_function_body(file_text[name], func)
                return name, body
    # ③ 裸函数名 / 兜底：在除分发器外的文件里找定义
    for name in file_text:
        if name == dispatcher:
            continue
        body = extract_function_body(file_text[name], method)
        if body:
            return name, body
    # ④ 定义在分发器自己肚子里（DS_* 一族）
    body = extract_function_body(file_text.get(dispatcher, ''), method)
    if body:
        return dispatcher, body
    return None, ''


CALL_RX = re.compile(r'\b([A-Za-z_]\w*)\.([A-Za-z_]\w*)\s*\(')


def resolve_tables(method, file_text, one_hop=True):
    """方法 → 表集合。
    函数体里没有 SQL 时**再跟一层 callee** —— `DS_GDReqCastleTotalInfo` 这类转发体
    自身只有 `gCastleDBSet.DSDB_QueryCastleTotalInfo(...)`，SQL 在 `CastleDBSet.cpp`。"""
    f, body = resolve_method(method, {}, file_text)
    tabs = tables_of(body)
    if not tabs and body and one_hop:
        for m in CALL_RX.finditer(body):
            sysname, func = re.sub(r'^g_?', '', m.group(1)), m.group(2)
            for name in file_text:
                if name.lower() == (sysname + '.cpp').lower():
                    tabs |= tables_of(extract_function_body(file_text[name], func))
                    break
    return f, tabs


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--ref-root', default=r'E:\IGCN S21')
    ap.add_argument('--out', default=r'S21-DataServer/docs/igcn_ds_logic_map.tsv')
    ap.add_argument('--profile',
                    default=r'reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv')
    args = ap.parse_args()

    base = os.path.join(args.ref_root, 'emulador-muemu-s13', 'source-files', 'DataServer', 'DataServer')
    disp = os.path.join(base, 'DataServerProtocol.cpp')
    if not os.path.exists(disp):
        print('找不到 S13 分发器：' + disp, file=sys.stderr)
        return 2

    file_tables, file_text = build_file_index(base)
    ref = parse_s13_dispatcher(disp)

    ours = {}
    with open(args.profile, encoding='utf-8', errors='replace') as f:
        f.readline()
        for line in f:
            p = [c.strip().strip('"') for c in line.rstrip('\n').split('\t')]
            if len(p) < 6:
                continue
            head = int(p[0], 16)
            sub = p[1].lower() if p[1] != '-' else '-'
            ours[(head, sub)] = dict(sql=p[5], rwname=p[8] if len(p) > 8 else '')

    # 表 → 我方所有码（用于「同逻辑异码」）
    table_to_ours = collections.defaultdict(list)
    for (h, s), v in ours.items():
        for t in re.split(r'[,;]', v['sql'] or ''):
            t = t.strip().lower()
            if t:
                table_to_ours[t].append((h, s))

    rows = []
    stat = collections.Counter()
    for head, sub, call in sorted(ref):
        sub_key = '0x%02x' % sub
        method = call
        f, ref_tabs = resolve_tables(method, file_text)

        hit_key = None
        if (head, sub_key) in ours:
            hit_key = (head, sub_key)
        elif (head, '-') in ours:
            hit_key = (head, '-')

        our_sql = ours[hit_key]['sql'] if hit_key else ''
        our_rwname = ours[hit_key]['rwname'] if hit_key else ''
        our_tabs = set(t.strip().lower() for t in re.split(r'[,;]', our_sql or '') if t.strip())

        moved = ''
        if hit_key is None:
            cls = 'same_code_missing'
        elif not ref_tabs:
            cls = 'ref_no_sql' if f else 'ref_unattributed'
        elif not our_tabs:
            cls = 'same_code_no_anchor'
        elif ref_tabs & our_tabs:
            cls = 'same_code_same_table'
        else:
            cls = 'same_code_diff_table'

        # 「同逻辑异码」：只对**码缺失/码在但表不同**的行计算；
        # 同码同表的行不需要（那是同族内的自然重合，标出来反而误导）。
        system_clean = re.sub(r'^g_?', '', method.split('.', 1)[0]) if method else ''
        if cls in ('same_code_missing', 'same_code_diff_table'):
            for t in ref_tabs:
                for (h2, s2) in table_to_ours.get(t, []):
                    if (h2, s2) != hit_key:
                        moved = '0x%02X/%s' % (h2, s2)
                        break
                if moved:
                    break
            if not moved and system_clean:
                for (h2, s2), v in ours.items():
                    if (h2, s2) != hit_key and system_clean.lower() in (v['rwname'] or '').lower():
                        moved = '0x%02X/%s' % (h2, s2)
                        break

        # 「同码异系统」：两侧都有系统名但互不包含
        name_conflict = ''
        if system_clean and our_rwname:
            name_conflict = 'N' if system_clean.lower() in our_rwname.lower() else 'Y'

        stat[cls] += 1
        rows.append([
            '0x%02X' % head, sub_key, method, f or '', ','.join(sorted(ref_tabs)),
            '0x%02X' % hit_key[0] if hit_key else '', hit_key[1] if hit_key else '',
            our_rwname, our_sql, cls, moved, name_conflict,
        ])

    header = ['s13_head', 's13_sub', 's13_method', 's13_file', 's13_tables',
              'our_head', 'our_sub', 'our_rwname', 'our_sql', 'class', 'our_moved_to', 'name_conflict']

    out_path = args.out
    os.makedirs(os.path.dirname(out_path) or '.', exist_ok=True)
    with open(out_path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\t'.join(header) + '\n')
        for r in rows:
            f.write('\t'.join(str(x).replace('\t', ' ') for x in r) + '\n')

    print('S13 分发器条目 =', len(rows))
    for k in ['same_code_same_table', 'same_code_diff_table', 'same_code_no_anchor', 'same_code_missing', 'ref_no_sql', 'ref_unattributed']:
        print('  %-24s %d' % (k, stat[k]))
    print('  同逻辑异码（our_moved_to 非空） =', sum(1 for r in rows if r[10]))
    print('写出：', out_path)
    return 0


if __name__ == '__main__':
    sys.exit(main())
