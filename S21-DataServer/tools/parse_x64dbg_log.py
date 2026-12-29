#!/usr/bin/env python3
"""
解析 x64dbg 日志，提取协议映射

输入：x64dbg 日志文件（从 Log 面板导出）
输出：protocol_mapping_observed.tsv（动态观测到的映射）
"""

import re
import sys
from pathlib import Path
from collections import defaultdict

def parse_log_line(line):
    """
    解析日志行，提取 (head, sub, handler_label)

    示例输入：
      Handler H0x00: Head=0 Sub=ff
      Handler H0x12_S0x21: Head=12 Sub=21
    """
    # 匹配模式：Handler <label>: Head=<hex> Sub=<hex>
    pattern = r'Handler (H0x[0-9a-fA-F]+(?:_S0x[0-9a-fA-F]+)?): Head=([0-9a-fA-F]+) Sub=([0-9a-fA-F]+)'
    match = re.search(pattern, line)

    if not match:
        return None

    label = match.group(1)
    head = int(match.group(2), 16)
    sub = int(match.group(3), 16)

    return {
        'label': label,
        'head': f'0x{head:02x}',
        'sub': f'0x{sub:02x}' if sub != 0xff else '-'
    }

def parse_log_file(log_path):
    """解析整个日志文件"""
    observations = []

    with open(log_path, 'r', encoding='utf-8', errors='ignore') as f:
        for line_num, line in enumerate(f, 1):
            result = parse_log_line(line)
            if result:
                observations.append(result)

    print(f"[OK] Parsed {len(observations)} handler hits from {log_path}")
    return observations

def aggregate_observations(observations):
    """聚合观测数据，统计每个 (head, sub) 的命中次数"""
    mapping = defaultdict(lambda: {'count': 0, 'labels': set()})

    for obs in observations:
        key = (obs['head'], obs['sub'])
        mapping[key]['count'] += 1
        mapping[key]['labels'].add(obs['label'])

    return mapping

def generate_report(mapping, output_path, tsv_path):
    """生成观测报告"""

    # 加载静态分发表（用于对比）
    static_map = {}
    if tsv_path.exists():
        import csv
        with open(tsv_path, 'r', encoding='utf-8') as f:
            content = f.read()
            if content.startswith('﻿'):
                content = content[1:]
            reader = csv.DictReader(content.splitlines(), delimiter='\t')
            for row in reader:
                head = row['head'].strip('"')
                sub = row['sub'].strip('"')
                static_map[(head, sub)] = {
                    'addr': row['targets'].strip('"').split(',')[0] if row['targets'].strip('"') else '',
                    'name': row.get('recovered', '').strip('"'),
                    'sql': row.get('sqlgrp', '').strip('"')
                }

    # 生成 TSV 输出
    with open(output_path, 'w', encoding='utf-8') as f:
        f.write('head\tsub\thit_count\tlabels\tstatic_addr\tstatic_name\tstatic_sql\n')

        for (head, sub), data in sorted(mapping.items()):
            labels_str = ','.join(sorted(data['labels']))

            # 查找静态数据
            static = static_map.get((head, sub), {})
            static_addr = static.get('addr', 'UNKNOWN')
            static_name = static.get('name', 'UNKNOWN')
            static_sql = static.get('sql', '')

            f.write(f'{head}\t{sub}\t{data["count"]}\t{labels_str}\t{static_addr}\t{static_name}\t{static_sql}\n')

    print(f"[OK] Generated report: {output_path}")

    # 打印统计
    print(f"\n=== Observation Statistics ===")
    print(f"  - Unique handlers observed: {len(mapping)}")
    print(f"  - Total hits: {sum(d['count'] for d in mapping.values())}")

    # 最热门的 handler
    hot_handlers = sorted(mapping.items(), key=lambda x: x[1]['count'], reverse=True)[:10]
    print(f"\n=== Top 10 Hottest Handlers ===")
    for (head, sub), data in hot_handlers:
        static = static_map.get((head, sub), {})
        name = static.get('name', 'UNKNOWN')[:40]
        print(f"  {head}/{sub}: {data['count']} hits - {name}")

    # 冲突检测（同一 head/sub 对应多个 label）
    conflicts = [(k, v) for k, v in mapping.items() if len(v['labels']) > 1]
    if conflicts:
        print(f"\n[WARNING] Conflicts detected ({len(conflicts)} handlers):")
        for (head, sub), data in conflicts[:5]:
            print(f"  {head}/{sub}: {data['labels']}")
    else:
        print(f"\n[OK] No conflicts detected (每个 head/sub 唯一对应)")

def main():
    if len(sys.argv) < 2:
        print("Usage: python parse_x64dbg_log.py <x64dbg_log_file>")
        print("\nExample:")
        print("  python parse_x64dbg_log.py x64dbg_output.log")
        sys.exit(1)

    log_path = Path(sys.argv[1])
    if not log_path.exists():
        print(f"[ERROR] Log file not found: {log_path}")
        sys.exit(1)

    script_dir = Path(__file__).parent
    project_root = script_dir.parent.parent

    output_path = script_dir / 'protocol_mapping_observed.tsv'
    tsv_path = project_root / 'reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv'

    # 解析日志
    observations = parse_log_file(log_path)

    if not observations:
        print("[ERROR] No handler hits found in log file")
        print("  Make sure:")
        print("    1. Breakpoints were hit during execution")
        print("    2. Log format matches expected pattern")
        sys.exit(1)

    # 聚合数据
    mapping = aggregate_observations(observations)

    # 生成报告
    generate_report(mapping, output_path, tsv_path)

    print(f"\n[SUCCESS] Protocol mapping extracted!")
    print(f"  Output: {output_path}")

if __name__ == '__main__':
    main()
