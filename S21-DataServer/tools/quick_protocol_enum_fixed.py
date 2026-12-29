#!/usr/bin/env python3
"""
快速协议枚举 - 从现有流量日志提取（修正版）

直接解析 _cut_proxy.log，快速获得已观测的协议映射
"""

import re
from pathlib import Path
from collections import defaultdict, Counter

def parse_gs_packet(hex_str):
    """
    解析 GS-> 行的十六进制数据（DEVS帧格式）

    DEVS 帧格式（0x38开头）:
    [0]   0x38 (frame type)
    [1-4] length (little-endian)
    [5]   0xF9 (marker)
    [6]   sub
    [8]   head
    [10+] body
    """
    try:
        # 移除空格，转为字节
        hex_str = hex_str.replace(' ', '')
        if len(hex_str) < 20:
            return None

        # 转为字节数组
        data = bytes.fromhex(hex_str)
        
        # 检查是否是 DEVS 帧（0x38）
        if data[0] != 0x38:
            return None
            
        if len(data) < 10:
            return None

        head = data[8]
        sub = data[6]

        return {
            'head': f'0x{head:02x}',
            'sub': f'0x{sub:02x}' if sub != 0xFF else '-',
            'raw': hex_str[:40]
        }

    except Exception as e:
        return None

def analyze_proxy_log(log_path):
    """分析 proxy 日志"""
    observations = []

    with open(log_path, 'r', encoding='utf-8', errors='ignore') as f:
        for line in f:
            # 只处理 GS-> 的行（GameServer 到 DataServer）
            if 'GS->' not in line:
                continue

            # 提取十六进制数据部分
            # 格式：[时间] GS-> 长度 十六进制数据
            parts = line.strip().split()
            if len(parts) < 4:
                continue

            hex_data = ''.join(parts[3:])  # 合并所有十六进制部分

            result = parse_gs_packet(hex_data)
            if result:
                observations.append(result)

    return observations

def load_static_handlers(tsv_path):
    """加载静态分析的 handler 信息"""
    if not tsv_path.exists():
        return {}

    import csv
    handlers = {}

    with open(tsv_path, 'r', encoding='utf-8') as f:
        content = f.read()
        if content.startswith('﻿'):
            content = content[1:]

        reader = csv.DictReader(content.splitlines(), delimiter='\t')
        for row in reader:
            head = row['head'].strip('"')
            sub = row['sub'].strip('"')
            key = (head, sub)

            handlers[key] = {
                'name': row.get('recovered', '').strip('"'),
                'sql': row.get('sqlgrp', '').strip('"'),
                'is_impl': row.get('rewritten', '').strip('"') == 'True',
                'addr': row['targets'].strip('"').split(',')[0] if row['targets'].strip('"') else ''
            }

    return handlers

def main():
    script_dir = Path(__file__).parent
    project_root = script_dir.parent.parent

    # 查找日志
    log_path = project_root / 'S21/_s21_re/live_test/_cut_proxy.log'
    if not log_path.exists():
        log_path = project_root / '.bak_整理前_20260911_182804/live_test/_cut_proxy.log'

    if not log_path.exists():
        print("[ERROR] Proxy log not found")
        return

    print(f"[OK] Analyzing: {log_path}")
    print(f"  Size: {log_path.stat().st_size / 1024:.1f} KB\n")

    # 解析
    observations = analyze_proxy_log(log_path)
    print(f"[OK] Found {len(observations)} packets\n")

    # 聚合
    mapping = defaultdict(lambda: {'count': 0, 'samples': []})
    for obs in observations:
        key = (obs['head'], obs['sub'])
        mapping[key]['count'] += 1
        if len(mapping[key]['samples']) < 3:
            mapping[key]['samples'].append(obs['raw'])

    # 加载静态信息
    static_path = project_root / 'reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv'
    handlers = load_static_handlers(static_path)
    print(f"[OK] Loaded {len(handlers)} static handlers\n")

    # 生成报告
    print("="*90)
    print("OBSERVED HANDLERS FROM TRAFFIC LOG (FIXED)")
    print("="*90)
    print(f"{'Head':<8} {'Sub':<8} {'Count':<8} {'Handler Name':<40} {'Status'}")
    print("-"*90)

    for (head, sub), data in sorted(mapping.items(), key=lambda x: -x[1]['count']):
        info = handlers.get((head, sub), {})
        name = info.get('name', 'UNKNOWN')[:38]
        status = '✅ IMPL' if info.get('is_impl') else '❌ MISS'

        print(f"{head:<8} {sub:<8} {data['count']:<8} {name:<40} {status}")

    print(f"\n{'='*90}")
    print(f"SUMMARY")
    print(f"{'='*90}")
    print(f"  Total observed handlers: {len(mapping)}")
    print(f"  Total packets: {sum(d['count'] for d in mapping.values())}")

    # 实装覆盖率
    impl = len([k for k in mapping.keys() if handlers.get(k, {}).get('is_impl', False)])
    print(f"  Implemented: {impl}/{len(mapping)} ({impl/len(mapping)*100:.1f}%)")

    # 未实装的关键项
    missing = [(k, v, handlers.get(k, {})) for k, v in mapping.items()
               if not handlers.get(k, {}).get('is_impl', False)]

    if missing:
        print(f"\n{'='*90}")
        print(f"CRITICAL MISSING (Observed but NOT implemented)")
        print(f"{'='*90}")

        for (head, sub), data, info in sorted(missing, key=lambda x: -x[1]['count'])[:15]:
            name = info.get('name', 'UNKNOWN')[:50]
            sql = info.get('sql', '')[:30]
            print(f"  {head}/{sub}: {data['count']} hits")
            print(f"    Name: {name}")
            print(f"    SQL: {sql}")
            print()

    # 输出 TSV
    output_path = script_dir / 'protocol_observed_fixed.tsv'
    with open(output_path, 'w', encoding='utf-8') as f:
        f.write('head\tsub\thit_count\thandler_name\tsql_family\tis_impl\tsample\n')
        for (head, sub), data in sorted(mapping.items()):
            info = handlers.get((head, sub), {})
            name = info.get('name', 'UNKNOWN')
            sql = info.get('sql', '')
            is_impl = 'YES' if info.get('is_impl', False) else 'NO'
            sample = data['samples'][0] if data['samples'] else ''

            f.write(f'{head}\t{sub}\t{data["count"]}\t{name}\t{sql}\t{is_impl}\t{sample}\n')

    print(f"\n[SUCCESS] Quick enumeration complete!")
    print(f"  Output: {output_path}")

if __name__ == '__main__':
    main()
