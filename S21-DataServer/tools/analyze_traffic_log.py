#!/usr/bin/env python3
"""
分析现有流量日志，提取协议映射

输入：_cut_proxy.log（GS→DS 流量抓包）
输出：protocol_mapping_observed.tsv
"""

import re
import sys
from pathlib import Path
from collections import defaultdict

def parse_packet_line(line):
    """
    解析包日志行，提取 head/sub

    示例格式：
    [18:56:12] GS-> 68 3844000000f90000000001005dda4d754465767300000000...
    格式: [时间] GS-> 长度 十六进制字符串

    包头格式：
    - 第1字节 (offset 0): 包类型 (C1/C2/C3/C4 = 0x38/...)
    - 第2-3字节: 长度
    - 第4-5字节: 0x00 0x00 (padding)
    - 第6字节: 0xf9 (DataServer identifier)
    - 第7字节 (offset 6): head
    - 第8字节 (offset 7): sub (如果有)
    """
    # 匹配格式: [time] GS-> length hexstring
    match = re.search(r'GS->\s+\d+\s+([0-9a-fA-F]+)', line)

    if not match:
        return None

    hex_str = match.group(1)

    # 转换为字节数组
    try:
        if len(hex_str) < 14:  # 至少需要7个字节 (14个hex字符)
            return None

        # 每2个字符是一个字节
        bytes_arr = [int(hex_str[i:i+2], 16) for i in range(0, len(hex_str), 2) if i+2 <= len(hex_str)]

        if len(bytes_arr) < 7:
            return None

        # 检查是否是DataServer包 (byte[5] == 0xf9)
        if bytes_arr[5] != 0xf9:
            return None

        # 提取 head (byte[6])
        head = bytes_arr[6]

        # 检查包类型来决定是否有sub
        packet_type = bytes_arr[0]

        # C1=0xc1, C2=0xc2, C3=0xc3, C4=0xc4
        # 但在这里是 0x38 系列 (3800-series)
        # 实际上需要看第7字节是否为sub还是数据

        # 已知有sub字段的handler列表（从静态分发表提取）
        MULTI_SUB_HANDLERS = {0x0e, 0x0f, 0x10, 0x11, 0x12, 0x14, 0x16, 0x17, 0x18,
                             0x19, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e, 0x20, 0x21, 0x22,
                             0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2a}

        # 如果有足够字节，提取sub
        if len(bytes_arr) >= 8:
            sub = bytes_arr[7]
            # 只有在已知multi-sub handler列表中才解析sub字段
            if head in MULTI_SUB_HANDLERS:
                return {
                    'head': f'0x{head:02x}',
                    'sub': f'0x{sub:02x}',
                    'packet_type': f'0x{packet_type:02x}',
                    'raw_bytes': hex_str[:16]
                }
            else:
                # 其他handler没有sub字段，byte[7]是数据
                return {
                    'head': f'0x{head:02x}',
                    'sub': '-',
                    'packet_type': f'0x{packet_type:02x}',
                    'raw_bytes': hex_str[:16]
                }
        else:
            return {
                'head': f'0x{head:02x}',
                'sub': '-',
                'packet_type': f'0x{packet_type:02x}',
                'raw_bytes': hex_str[:16]
            }

    except (ValueError, IndexError) as e:
        return None

def analyze_log(log_path):
    """分析日志文件"""
    observations = []
    line_count = 0

    try:
        with open(log_path, 'r', encoding='utf-8', errors='ignore') as f:
            for line in f:
                line_count += 1

                # 只处理 GS-> 的包（GameServer to DataServer）
                if 'GS->' not in line:
                    continue

                result = parse_packet_line(line)
                if result:
                    observations.append(result)

    except Exception as e:
        print(f"[ERROR] Failed to parse {log_path}: {e}")
        return []

    print(f"[OK] Processed {line_count} lines, found {len(observations)} packets")
    return observations

def aggregate_observations(observations):
    """聚合观测数据"""
    mapping = defaultdict(lambda: {
        'count': 0,
        'packet_types': set(),
        'sample_bytes': []
    })

    for obs in observations:
        key = (obs['head'], obs['sub'])
        mapping[key]['count'] += 1
        mapping[key]['packet_types'].add(obs['packet_type'])

        # 保存前3个样本
        if len(mapping[key]['sample_bytes']) < 3:
            mapping[key]['sample_bytes'].append(obs['raw_bytes'])

    return mapping

def load_static_map(tsv_path):
    """加载静态分发表用于对比"""
    if not tsv_path.exists():
        return {}

    import csv
    static = {}

    with open(tsv_path, 'r', encoding='utf-8') as f:
        content = f.read()
        if content.startswith('﻿'):
            content = content[1:]

        reader = csv.DictReader(content.splitlines(), delimiter='\t')
        for row in reader:
            head = row['head'].strip('"')
            sub = row['sub'].strip('"')
            key = (head, sub)

            static[key] = {
                'addr': row['targets'].strip('"').split(',')[0] if row['targets'].strip('"') else '',
                'name': row.get('recovered', '').strip('"'),
                'sql': row.get('sqlgrp', '').strip('"'),
                'is_impl': row.get('rewritten', '').strip('"') == 'True'
            }

    return static

def generate_report(mapping, static_map, output_path):
    """生成报告"""

    with open(output_path, 'w', encoding='utf-8') as f:
        f.write('head\tsub\thit_count\tpacket_types\tstatic_addr\tstatic_name\tstatic_sql\tis_impl\tsample_bytes\n')

        for (head, sub), data in sorted(mapping.items()):
            packet_types_str = ','.join(sorted(data['packet_types']))
            sample_str = data['sample_bytes'][0] if data['sample_bytes'] else ''

            # 查找静态数据
            static = static_map.get((head, sub), {})
            addr = static.get('addr', 'UNKNOWN')
            name = static.get('name', 'UNKNOWN')
            sql = static.get('sql', '')
            is_impl = 'YES' if static.get('is_impl', False) else 'NO'

            f.write(f'{head}\t{sub}\t{data["count"]}\t{packet_types_str}\t{addr}\t{name}\t{sql}\t{is_impl}\t{sample_str}\n')

    print(f"[OK] Generated report: {output_path}")

    # 统计
    print(f"\n{'='*80}")
    print("=== Traffic Analysis Summary ===")
    print(f"{'='*80}")
    print(f"  - Unique handlers observed: {len(mapping)}")
    print(f"  - Total packet hits: {sum(d['count'] for d in mapping.values())}")

    # 热门 handler
    hot = sorted(mapping.items(), key=lambda x: x[1]['count'], reverse=True)[:10]
    print(f"\n=== Top 10 Hottest Handlers ===")
    for (head, sub), data in hot:
        static = static_map.get((head, sub), {})
        name = static.get('name', 'UNKNOWN')[:40]
        print(f"  {head}/{sub}: {data['count']} hits - {name}")

    # 匹配率
    matched = len([k for k in mapping.keys() if k in static_map])
    print(f"\n=== Static Mapping Match ===")
    print(f"  - Observed: {len(mapping)}")
    print(f"  - Matched in static map: {matched} ({matched/len(mapping)*100:.1f}%)")

    unmatched = [k for k in mapping.keys() if k not in static_map]
    if unmatched:
        print(f"\n[WARNING] {len(unmatched)} handlers NOT in static map:")
        for head, sub in unmatched[:5]:
            print(f"  - {head}/{sub}")

def main():
    script_dir = Path(__file__).parent
    project_root = script_dir.parent.parent

    # 查找日志文件
    potential_logs = [
        script_dir / '_cut_proxy.log',
        project_root / 'S21/_s21_re/live_test/_cut_proxy.log',
        project_root / '.bak_整理前_20260911_182804/live_test/_cut_proxy.log',
    ]

    log_path = None
    for candidate in potential_logs:
        if candidate.exists():
            log_path = candidate
            break

    # 命令行参数
    if len(sys.argv) > 1:
        log_path = Path(sys.argv[1])

    if not log_path or not log_path.exists():
        print("[ERROR] Traffic log not found. Please specify:")
        print("  python analyze_traffic_log.py <path/to/_cut_proxy.log>")
        print("\nSearched locations:")
        for p in potential_logs:
            print(f"  - {p}")
        sys.exit(1)

    print(f"[OK] Using traffic log: {log_path}")
    print(f"  Size: {log_path.stat().st_size / 1024:.1f} KB\n")

    # 分析日志
    observations = analyze_log(log_path)

    if not observations:
        print("[ERROR] No packets found in log")
        sys.exit(1)

    # 聚合
    mapping = aggregate_observations(observations)

    # 加载静态分发表
    static_path = project_root / 'reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv'
    if static_path.exists():
        print(f"[OK] Loading static dispatcher profile...")
        static_map = load_static_map(static_path)
        print(f"  Loaded {len(static_map)} handlers from static analysis")
    else:
        print("[WARNING] Static profile not found, proceeding without comparison")
        static_map = {}

    # 生成报告
    output_path = script_dir / 'protocol_mapping_observed.tsv'
    generate_report(mapping, static_map, output_path)

    print(f"\n{'='*80}")
    print("[SUCCESS] Traffic analysis complete!")
    print(f"{'='*80}")
    print(f"  Output: {output_path}")
    print(f"\nNext step: Run coverage analysis")
    print(f"  python protocol_coverage.py")

if __name__ == '__main__':
    main()
