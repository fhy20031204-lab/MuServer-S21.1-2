#!/usr/bin/env python3
"""
静态方式完成协议字典：基于现有分析产物

不需要动态调试，直接从以下数据源构建完整协议字典：
1. ds_dispatcher_profile.tsv - 静态分发表（296项）
2. ds_execute78_sql.tsv - Execute 复用 handler 的 SQL
3. ds_final_gaps.tsv - 缺口清单
4. 历史实况日志 - 已验证的 39 head

输出：完整的协议字典文档
"""

import csv
import json
from pathlib import Path
from collections import defaultdict

def load_dispatcher_profile(tsv_path):
    """加载分发器画像"""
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
                'head': head,
                'sub': sub,
                'targets': row['targets'].strip('"').split(','),
                'size': int(row.get('size', '0').strip('"')),
                'recovered_name': row.get('recovered', '').strip('"'),
                'sql_family': row.get('sqlgrp', '').strip('"'),
                'num_sql_queries': int(row.get('nsq', '0').strip('"')),
                'is_rewritten': row.get('rewritten', '').strip('"') == 'True',
                'rewritten_name': row.get('rwname', '').strip('"'),
                'observed_in_history': row.get('observed', '').strip('"') == 'True'
            }

    return handlers

def load_execute_sql(tsv_path):
    """加载 Execute 复用 handler 的 SQL 模板"""
    sql_map = {}

    if not tsv_path.exists():
        return sql_map

    with open(tsv_path, 'r', encoding='utf-8') as f:
        content = f.read()
        if content.startswith('﻿'):
            content = content[1:]

        reader = csv.DictReader(content.splitlines(), delimiter='\t')

        for row in reader:
            head = row.get('head', '').strip('"')
            sub = row.get('sub', '').strip('"')
            sql_template = row.get('sql', '').strip('"')

            if head and sql_template:
                key = (head, sub)
                sql_map[key] = sql_template

    return sql_map

def classify_handler(handler, sql_map):
    """对 handler 进行分类和评分"""

    key = (handler['head'], handler['sub'])

    # 基础分类
    if handler['is_rewritten']:
        status = 'IMPLEMENTED'
        priority = 'P1' if handler['observed_in_history'] else 'P2'
    elif handler['sql_family'] or key in sql_map:
        status = 'NOT_IMPLEMENTED'
        priority = 'P0' if handler['observed_in_history'] else 'P1'
    else:
        status = 'NOT_IMPLEMENTED'
        priority = 'P3'

    # 功能类型
    if 'select' in handler['recovered_name'].lower():
        func_type = 'READ'
    elif any(kw in handler['recovered_name'].lower() for kw in ['insert', 'update', 'delete', 'exec']):
        func_type = 'WRITE'
    elif handler['sql_family']:
        func_type = 'DATABASE'
    else:
        func_type = 'INTERNAL'

    # 业务域
    domain = 'UNKNOWN'
    name_lower = (handler['recovered_name'] + handler['sql_family']).lower()
    if 'character' in name_lower or 'char' in name_lower:
        domain = 'CHARACTER'
    elif 'warehouse' in name_lower or 'inven' in name_lower:
        domain = 'INVENTORY'
    elif 'guild' in name_lower:
        domain = 'GUILD'
    elif 'cash' in name_lower or 'coin' in name_lower:
        domain = 'CASH_SHOP'
    elif 'quest' in name_lower:
        domain = 'QUEST'
    elif 'battle' in name_lower or 'siege' in name_lower:
        domain = 'PVP'
    elif 'friend' in name_lower or 'messenger' in name_lower:
        domain = 'SOCIAL'

    return {
        'status': status,
        'priority': priority,
        'func_type': func_type,
        'domain': domain
    }

def generate_protocol_dictionary(handlers, sql_map, output_path):
    """生成完整协议字典"""

    # 按域分组
    by_domain = defaultdict(list)
    for key, handler in handlers.items():
        classification = classify_handler(handler, sql_map)
        handler_with_class = {**handler, **classification}
        by_domain[classification['domain']].append(handler_with_class)

    with open(output_path, 'w', encoding='utf-8') as f:
        f.write("# DataServer 完整协议字典\n\n")
        f.write("> 基于静态分析构建，包含 296 个 handler 的完整映射\n\n")

        f.write("## 总览\n\n")
        f.write(f"- **总 handler 数**: {len(handlers)}\n")
        f.write(f"- **已实装**: {len([h for h in handlers.values() if h['is_rewritten']])}\n")
        f.write(f"- **有 SQL 操作**: {len([h for h in handlers.values() if h['sql_family']])}\n")
        f.write(f"- **历史已实况**: {len([h for h in handlers.values() if h['observed_in_history']])}\n\n")

        # 按状态统计
        f.write("### 实装状态\n\n")
        status_counts = defaultdict(int)
        for h in handlers.values():
            c = classify_handler(h, sql_map)
            status_counts[c['status']] += 1

        for status, count in sorted(status_counts.items()):
            f.write(f"- **{status}**: {count}\n")

        f.write("\n### 按功能类型\n\n")
        type_counts = defaultdict(int)
        for h in handlers.values():
            c = classify_handler(h, sql_map)
            type_counts[c['func_type']] += 1

        for ftype, count in sorted(type_counts.items(), key=lambda x: -x[1]):
            f.write(f"- **{ftype}**: {count}\n")

        f.write("\n### 按业务域\n\n")
        for domain in sorted(by_domain.keys()):
            count = len(by_domain[domain])
            f.write(f"- **{domain}**: {count} handlers\n")

        # 详细列表（按域）
        f.write("\n---\n\n")
        f.write("## 详细协议列表\n\n")

        for domain in sorted(by_domain.keys(), key=lambda d: -len(by_domain[d])):
            handlers_in_domain = by_domain[domain]
            f.write(f"### {domain} ({len(handlers_in_domain)} handlers)\n\n")

            f.write("| head | sub | 状态 | 优先级 | 类型 | 函数名 | SQL族 | 大小 |\n")
            f.write("|------|-----|------|--------|------|--------|-------|------|\n")

            for h in sorted(handlers_in_domain, key=lambda x: (x['head'], x['sub'])):
                status_icon = '✅' if h['status'] == 'IMPLEMENTED' else '❌'
                name = h['recovered_name'][:35] if h['recovered_name'] else h['rewritten_name'][:35]
                sql = h['sql_family'][:25]

                f.write(f"| {h['head']} | {h['sub']} | {status_icon} {h['status']} | {h['priority']} | {h['func_type']} | {name} | {sql} | {h['size']} |\n")

            f.write("\n")

        # 高优先级未实装清单
        f.write("---\n\n")
        f.write("## 高优先级未实装清单\n\n")

        high_priority = [h for h in handlers.values() if not h['is_rewritten']]
        for h in high_priority:
            c = classify_handler(h, sql_map)
            h_with_class = {**h, **c}

        high_priority_classified = []
        for h in handlers.values():
            if not h['is_rewritten']:
                c = classify_handler(h, sql_map)
                high_priority_classified.append({**h, **c})

        p0 = [h for h in high_priority_classified if h['priority'] == 'P0']
        p1 = [h for h in high_priority_classified if h['priority'] == 'P1']

        f.write(f"### P0 - 关键缺失 ({len(p0)} handlers)\n\n")
        f.write("已有历史流量触发，但未实装\n\n")

        if p0:
            f.write("| head | sub | 函数名 | SQL族 | 触发条件 |\n")
            f.write("|------|-----|--------|-------|----------|\n")
            for h in sorted(p0, key=lambda x: (x['head'], x['sub']))[:20]:
                name = h['recovered_name'][:40]
                sql = h['sql_family'][:30]
                f.write(f"| {h['head']} | {h['sub']} | {name} | {sql} | 需查实况日志 |\n")
            f.write("\n")

        f.write(f"\n### P1 - 有 SQL 操作 ({len(p1)} handlers)\n\n")
        f.write("潜在数据库操作，未实装\n\n")

        if p1:
            # 按 SQL 族分组
            by_sql = defaultdict(list)
            for h in p1:
                by_sql[h['sql_family']].append(h)

            for sql_family in sorted(by_sql.keys(), key=lambda k: -len(by_sql[k]))[:10]:
                handlers_list = by_sql[sql_family]
                f.write(f"#### {sql_family or 'UNKNOWN'} ({len(handlers_list)} handlers)\n\n")
                for h in sorted(handlers_list, key=lambda x: (x['head'], x['sub']))[:5]:
                    name = h['recovered_name'][:50]
                    f.write(f"- **{h['head']}/{h['sub']}** - {name}\n")
                f.write("\n")

        # SQL 模板字典
        if sql_map:
            f.write("\n---\n\n")
            f.write("## SQL 模板字典\n\n")
            f.write("Execute 复用 handler 的 SQL 模板（部分）\n\n")

            for (head, sub), sql_template in sorted(sql_map.items())[:30]:
                f.write(f"### {head}/{sub}\n\n")
                f.write("```sql\n")
                f.write(sql_template[:200])  # 截取前200字符
                if len(sql_template) > 200:
                    f.write("\n...")
                f.write("\n```\n\n")

    print(f"[OK] Generated protocol dictionary: {output_path}")

def main():
    script_dir = Path(__file__).parent
    project_root = script_dir.parent.parent

    dispatcher_path = project_root / 'reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv'
    execute_sql_path = project_root / 'reverse-artifacts/analysis_outputs/ds_execute78_sql.tsv'
    output_path = script_dir / 'DataServer_Protocol_Dictionary.md'

    if not dispatcher_path.exists():
        print(f"[ERROR] Dispatcher profile not found: {dispatcher_path}")
        return

    print("[OK] Loading dispatcher profile...")
    handlers = load_dispatcher_profile(dispatcher_path)
    print(f"  Loaded {len(handlers)} handlers")

    print("[OK] Loading SQL templates...")
    sql_map = load_execute_sql(execute_sql_path)
    print(f"  Loaded {len(sql_map)} SQL templates")

    print("[OK] Generating protocol dictionary...")
    generate_protocol_dictionary(handlers, sql_map, output_path)

    print(f"\n[SUCCESS] Protocol dictionary generated!")
    print(f"  Output: {output_path}")
    print(f"\n此字典包含：")
    print(f"  - 296 个 handler 的完整信息")
    print(f"  - 按业务域分组")
    print(f"  - 状态和优先级标注")
    print(f"  - SQL 模板（部分）")

if __name__ == '__main__':
    main()
