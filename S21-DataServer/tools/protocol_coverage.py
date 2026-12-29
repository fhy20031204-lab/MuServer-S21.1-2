#!/usr/bin/env python3
"""
协议覆盖率分析：对比静态分发表 vs 动态观测

输入：
  - ds_dispatcher_profile.tsv（静态，296项）
  - protocol_mapping_observed.tsv（动态观测）

输出：
  - 覆盖率报告
  - 未覆盖 handler 清单（按优先级排序）
  - 验证报告（冲突检测）
"""

import csv
import sys
from pathlib import Path
from collections import defaultdict

def load_static_map(tsv_path):
    """加载静态分发表"""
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
                'rewritten': row.get('rewritten', '').strip('"') == 'True',
                'observed_before': row.get('observed', '').strip('"') == 'True',
                'size': int(row.get('size', '0').strip('"'))
            }

    return static

def load_observed_map(tsv_path):
    """加载动态观测数据"""
    if not tsv_path.exists():
        return {}

    observed = {}

    with open(tsv_path, 'r', encoding='utf-8') as f:
        reader = csv.DictReader(f, delimiter='\t')
        for row in reader:
            head = row['head']
            sub = row['sub']
            key = (head, sub)

            observed[key] = {
                'hit_count': int(row['hit_count']),
                'labels': row['labels'].split(',')
            }

    return observed

def calculate_coverage(static, observed):
    """计算覆盖率"""
    total = len(static)
    covered = len([k for k in static.keys() if k in observed])
    coverage_pct = (covered / total * 100) if total > 0 else 0

    return {
        'total': total,
        'covered': covered,
        'uncovered': total - covered,
        'coverage_pct': coverage_pct
    }

def categorize_uncovered(static, observed):
    """对未覆盖的 handler 分类"""
    uncovered = {k: v for k, v in static.items() if k not in observed}

    # 按优先级分类
    categories = {
        'P0_critical': [],      # 已实装 + 之前已实况
        'P1_rewritten': [],     # 已实装但未观测
        'P2_has_sql': [],       # 未实装但有 SQL（高价值）
        'P3_others': []         # 其他
    }

    for (head, sub), info in uncovered.items():
        if info['rewritten'] and info['observed_before']:
            categories['P0_critical'].append((head, sub, info))
        elif info['rewritten']:
            categories['P1_rewritten'].append((head, sub, info))
        elif info['sql']:
            categories['P2_has_sql'].append((head, sub, info))
        else:
            categories['P3_others'].append((head, sub, info))

    return categories

def generate_report(static, observed, output_path):
    """生成完整覆盖率报告"""

    coverage = calculate_coverage(static, observed)
    categories = categorize_uncovered(static, observed)

    with open(output_path, 'w', encoding='utf-8') as f:
        f.write("# DataServer 协议覆盖率分析报告\n\n")
        f.write(f"生成时间：{Path(__file__).stat().st_mtime}\n\n")

        # 总览
        f.write("## 一、总览\n\n")
        f.write(f"- **总 handler 数**：{coverage['total']}\n")
        f.write(f"- **已观测**：{coverage['covered']} ({coverage['coverage_pct']:.1f}%)\n")
        f.write(f"- **未观测**：{coverage['uncovered']} ({100-coverage['coverage_pct']:.1f}%)\n\n")

        # 分类统计
        f.write("## 二、未覆盖分类\n\n")
        f.write("| 类别 | 数量 | 说明 |\n")
        f.write("|------|------|------|\n")
        f.write(f"| P0 关键缺失 | {len(categories['P0_critical'])} | 已实装 + 之前已实况，现在未触发 |\n")
        f.write(f"| P1 已实装 | {len(categories['P1_rewritten'])} | 已实装但未在本次测试中观测 |\n")
        f.write(f"| P2 有SQL | {len(categories['P2_has_sql'])} | 未实装但有数据库操作 |\n")
        f.write(f"| P3 其他 | {len(categories['P3_others'])} | 可能是内部/转发/日志类 |\n\n")

        # P0 详细清单
        if categories['P0_critical']:
            f.write("## 三、P0 关键缺失（需立即检查）\n\n")
            f.write("这些 handler 之前有流量触发，现在未观测到，可能是：\n")
            f.write("- 测试覆盖不足\n")
            f.write("- 客户端版本不匹配\n")
            f.write("- 游戏流程变化\n\n")
            f.write("| head | sub | 地址 | 函数名 | SQL族 |\n")
            f.write("|------|-----|------|--------|-------|\n")
            for head, sub, info in categories['P0_critical']:
                f.write(f"| {head} | {sub} | {info['addr']} | {info['name'][:40]} | {info['sql'][:30]} |\n")
            f.write("\n")

        # 热门 handler
        if observed:
            f.write("## 四、最热门 handler（TOP 20）\n\n")
            hot = sorted(observed.items(), key=lambda x: x[1]['hit_count'], reverse=True)[:20]
            f.write("| head | sub | 命中次数 | 函数名 | SQL族 |\n")
            f.write("|------|-----|----------|--------|-------|\n")
            for (head, sub), obs in hot:
                info = static.get((head, sub), {})
                name = info.get('name', 'UNKNOWN')[:40]
                sql = info.get('sql', '')[:30]
                f.write(f"| {head} | {sub} | {obs['hit_count']} | {name} | {sql} |\n")
            f.write("\n")

        # 推荐的下一步测试
        f.write("## 五、推荐的下一步测试\n\n")

        if categories['P0_critical']:
            f.write("### 优先级 1：P0 关键缺失\n\n")
            for head, sub, info in categories['P0_critical'][:5]:
                name = info['name'][:50]
                f.write(f"- **{head}/{sub}** - {name}\n")
                f.write(f"  - 触发条件：查阅之前的实况日志\n")
                f.write(f"  - SQL 族：{info['sql']}\n\n")

        if categories['P2_has_sql']:
            f.write("\n### 优先级 2：高价值未实装\n\n")
            # 按 size 排序（大函数通常是核心功能）
            p2_sorted = sorted(categories['P2_has_sql'], key=lambda x: x[2]['size'], reverse=True)
            for head, sub, info in p2_sorted[:5]:
                name = info['name'][:50]
                f.write(f"- **{head}/{sub}** - {name}\n")
                f.write(f"  - SQL 族：{info['sql']}\n")
                f.write(f"  - 函数大小：{info['size']} 字节\n\n")

    print(f"[OK] Generated coverage report: {output_path}")

    # 打印摘要到终端
    print(f"\n=== Coverage Summary ===")
    print(f"Total: {coverage['total']}")
    print(f"Covered: {coverage['covered']} ({coverage['coverage_pct']:.1f}%)")
    print(f"Uncovered: {coverage['uncovered']}")
    print(f"\n=== Uncovered by Category ===")
    for cat, items in categories.items():
        if items:
            print(f"  {cat}: {len(items)}")

def main():
    script_dir = Path(__file__).parent
    project_root = script_dir.parent.parent

    static_path = project_root / 'reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv'
    observed_path = script_dir / 'protocol_mapping_observed.tsv'
    output_path = script_dir / 'protocol_coverage_report.md'

    if not static_path.exists():
        print(f"[ERROR] Static dispatcher profile not found: {static_path}")
        sys.exit(1)

    # 加载数据
    print("[OK] Loading static dispatcher profile...")
    static = load_static_map(static_path)
    print(f"  Loaded {len(static)} handlers from static analysis")

    if observed_path.exists():
        print("[OK] Loading observed mapping...")
        observed = load_observed_map(observed_path)
        print(f"  Loaded {len(observed)} handlers from dynamic observation")
    else:
        print("[WARNING] No observed mapping found")
        print("  Run parse_x64dbg_log.py first to generate observations")
        observed = {}

    # 生成报告
    generate_report(static, observed, output_path)

    print(f"\n[SUCCESS] Coverage analysis complete!")
    print(f"  Report: {output_path}")

if __name__ == '__main__':
    main()
