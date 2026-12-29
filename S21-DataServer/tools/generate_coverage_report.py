#!/usr/bin/env python3
"""快速生成协议覆盖率报告"""

import csv
from pathlib import Path

# 加载观测数据
observed = set()
with open('protocol_mapping_observed.tsv', 'r', encoding='utf-8') as f:
    reader = csv.DictReader(f, delimiter='\t')
    for row in reader:
        key = (row['head'], row['sub'])
        observed.add(key)

# 加载静态映射
static_all = set()
static_map = {}
with open('../../reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv', 'r', encoding='utf-8') as f:
    content = f.read()
    if content.startswith('﻿'):
        content = content[1:]

    reader = csv.DictReader(content.splitlines(), delimiter='\t')
    for row in reader:
        head = row['head'].strip('"')
        sub = row['sub'].strip('"')
        key = (head, sub)
        static_all.add(key)
        static_map[key] = {
            'name': row.get('recovered', '').strip('"'),
            'sql': row.get('sqlgrp', '').strip('"'),
            'impl': row.get('rewritten', '').strip('"') == 'True'
        }

# 计算覆盖率
covered = observed & static_all
uncovered = static_all - observed

print(f"""
{'='*80}
DataServer 协议覆盖率报告 (基于流量日志分析)
{'='*80}

【总览】
  静态分析发现: {len(static_all)} 个 handler
  流量中观测到: {len(observed)} 个 handler
  匹配成功: {len(covered)} 个
  覆盖率: {len(covered)/len(static_all)*100:.1f}%

【已观测Handler（按命中数排序）】
""")

# 重新读取带命中数的
with open('protocol_mapping_observed.tsv', 'r', encoding='utf-8') as f:
    reader = csv.DictReader(f, delimiter='\t')
    rows = list(reader)
    rows.sort(key=lambda r: int(r['hit_count']), reverse=True)

    for row in rows:
        head, sub = row['head'], row['sub']
        name = row['static_name'][:50] if row['static_name'] != 'UNKNOWN' else '(未命名)'
        hits = row['hit_count']
        impl = row['is_impl']

        impl_mark = '[已实现]' if impl == 'YES' else '[未实现]'
        print(f"  {head:6} / {sub:8}  {hits:4} hits  {impl_mark:10}  {name}")

print(f"""
{'='*80}
【未覆盖Handler】
（共 {len(uncovered)} 个，需要进一步测试触发）

按优先级分类：
""")

# 分类未覆盖的
p0_impl = []
p1_notimpl = []
p2_sql = []
p3_other = []

for key in uncovered:
    info = static_map.get(key, {})
    if info.get('impl'):
        p0_impl.append(key)
    elif info.get('sql'):
        p1_notimpl.append(key)
    elif info.get('name'):
        p2_sql.append(key)
    else:
        p3_other.append(key)

print(f"P0 (已实现但未测试): {len(p0_impl)} 个")
if p0_impl[:10]:
    for key in p0_impl[:10]:
        info = static_map[key]
        print(f"    {key[0]} / {key[1]}  {info['name'][:60]}")
    if len(p0_impl) > 10:
        print(f"    ... 还有 {len(p0_impl)-10} 个")

print(f"\nP1 (有SQL但未实现): {len(p1_notimpl)} 个")
if p1_notimpl[:10]:
    for key in p1_notimpl[:10]:
        info = static_map[key]
        print(f"    {key[0]} / {key[1]}  {info['name'][:60]}")
    if len(p1_notimpl) > 10:
        print(f"    ... 还有 {len(p1_notimpl)-10} 个")

print(f"\nP2 (有名称但无SQL): {len(p2_sql)} 个")
print(f"P3 (完全未知): {len(p3_other)} 个")

print(f"""
{'='*80}
【下一步行动】

1. 继续完整枚举：安装 x64dbg 并运行完整测试流程
   预计可覆盖 80%+ handler

2. 针对性测试 P0 未覆盖的已实现功能：
   - 商城交易
   - 特殊活动
   - 管理员命令
   - PvP/PK系统

3. 完整测试清单见：READY_TO_ENUMERATE.md

生成时间: 基于现有流量日志 ({len(observed)} 个样本)
{'='*80}
""")
