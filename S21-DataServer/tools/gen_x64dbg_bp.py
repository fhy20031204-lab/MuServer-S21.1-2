#!/usr/bin/env python3
"""
生成 x64dbg 断点脚本，用于动态枚举 DataServer 协议映射

输入：reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv
输出：x64dbg_breakpoints.txt（x64dbg 命令格式）
      protocol_enum_plan.txt（人类可读的断点计划）
"""

import csv
import sys
from pathlib import Path

# 基址配置（运行时需根据实际 ASLR 调整）
IMAGE_BASE_STATIC = 0x140000000  # 静态分析时的基址
IMAGE_BASE_RUNTIME = 0x140000000  # 运行时基址（占位，调试时替换）

def parse_targets(targets_str):
    """解析 targets 字段，返回主函数地址列表"""
    if not targets_str or targets_str == '':
        return []
    return [int(addr, 16) for addr in targets_str.split(',')]

def generate_x64dbg_script(tsv_path, output_bp, output_plan):
    """生成 x64dbg 断点脚本"""

    handlers = []

    with open(tsv_path, 'r', encoding='utf-8') as f:
        # 跳过 BOM
        content = f.read()
        if content.startswith('﻿'):
            content = content[1:]

        reader = csv.DictReader(content.splitlines(), delimiter='\t')

        for row in reader:
            head = row['head'].strip('"')
            sub = row['sub'].strip('"')
            targets = row['targets'].strip('"')
            recovered = row.get('recovered', '').strip('"')
            sqlgrp = row.get('sqlgrp', '').strip('"')

            # 解析所有 target 地址
            addrs = parse_targets(targets)
            if not addrs:
                continue

            # 使用第一个 target 作为主地址
            main_addr = addrs[0]

            handlers.append({
                'head': head,
                'sub': sub,
                'addr': main_addr,
                'recovered': recovered,
                'sqlgrp': sqlgrp,
                'num_targets': len(addrs)
            })

    print(f"[OK] Parsed {len(handlers)} handlers")

    # 生成 x64dbg 断点脚本
    with open(output_bp, 'w', encoding='utf-8') as f:
        f.write("; DataServer Protocol Enumeration - x64dbg Breakpoint Script\n")
        f.write("; 自动生成于 gen_x64dbg_bp.py\n")
        f.write("; 使用方法：\n")
        f.write(";   1. x64dbg 加载 DataServer.exe\n")
        f.write(";   2. 脚本窗口运行本文件（或手动粘贴）\n")
        f.write(";   3. 启动程序，触发流量\n")
        f.write(";   4. 断点日志将记录 (head, sub, handler) 映射\n")
        f.write(";\n")
        f.write(f"; 注意：当前基址假设为 {hex(IMAGE_BASE_RUNTIME)}\n")
        f.write(";      若实际不同，请批量替换基址\n")
        f.write(";\n\n")

        # 按 head 分组
        current_head = None
        for h in sorted(handlers, key=lambda x: (x['head'], x['sub'])):
            head = h['head']
            sub = h['sub']
            addr = h['addr']
            recovered = h['recovered']

            # 头部注释
            if head != current_head:
                f.write(f"\n; ==================== HEAD {head} ====================\n")
                current_head = head

            # 生成断点命令
            label = f"H{head}_S{sub}" if sub != '-' else f"H{head}"

            # x64dbg 断点命令格式：
            # bp <addr>, <name>
            # 命中时自动记录 RCX（包指针）
            f.write(f'bp {hex(addr)}, "{label}"\n')

            # 添加日志命令（命中时执行）
            # log "Handler {label}: RCX=[rcx]"
            f.write(f'bpcnd {hex(addr)}, "1"\n')  # 条件永真（总是触发）
            f.write(f'SetBreakpointLog {hex(addr)}, "Handler {label}: Head={{[rcx+3]:x}} Sub={{[rcx+4]:x}}"\n')
            f.write(f'SetBreakpointCommand {hex(addr)}, ""\n')  # 命中后继续执行

    print(f"[OK] Generated x64dbg script: {output_bp}")

    # 生成人类可读的计划文档
    with open(output_plan, 'w', encoding='utf-8') as f:
        f.write("# DataServer 协议枚举断点计划\n\n")
        f.write(f"总计：{len(handlers)} 个 handler\n\n")

        f.write("## 断点列表（按 head 分组）\n\n")
        f.write("| head | sub | 地址 | 函数名 | SQL族 | 目标数 |\n")
        f.write("|------|-----|------|--------|-------|--------|\n")

        for h in sorted(handlers, key=lambda x: (x['head'], x['sub'])):
            f.write(f"| {h['head']} | {h['sub']} | {hex(h['addr'])} | {h['recovered'][:30]} | {h['sqlgrp'][:20]} | {h['num_targets']} |\n")

        f.write("\n## 预期捕获数据格式\n\n")
        f.write("```\n")
        f.write("Handler H0x00: Head=0x00 Sub=0xff\n")
        f.write("Handler H0x01: Head=0x01 Sub=0xff\n")
        f.write("Handler H0x04: Head=0x04 Sub=0xff\n")
        f.write("...\n")
        f.write("```\n\n")

        f.write("## 已知高价值 handler（优先触发）\n\n")

        high_value = [h for h in handlers if h.get('sqlgrp') and any(k in h['sqlgrp'].lower()
                      for k in ['character', 'warehouse', 'quest', 'cash'])]

        for h in high_value[:20]:
            f.write(f"- **{h['head']}/{h['sub']}**: {h['recovered']} - {h['sqlgrp']}\n")

    print(f"[OK] Generated plan document: {output_plan}")

    # 统计
    print(f"\n=== Statistics ===")
    print(f"  - Total handlers: {len(handlers)}")
    print(f"  - With SQL family: {len([h for h in handlers if h['sqlgrp']])}")
    print(f"  - Multi-target: {len([h for h in handlers if h['num_targets'] > 1])}")

def main():
    script_dir = Path(__file__).parent
    project_root = script_dir.parent.parent

    tsv_path = project_root / 'reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv'
    output_bp = script_dir / 'x64dbg_breakpoints.txt'
    output_plan = script_dir / 'protocol_enum_plan.txt'

    if not tsv_path.exists():
        print(f"[ERROR] Input file not found: {tsv_path}")
        print(f"  Make sure you run this from project root")
        sys.exit(1)

    generate_x64dbg_script(tsv_path, output_bp, output_plan)

    print(f"\n[SUCCESS] Done! Next steps:")
    print(f"  1. Load DataServer.exe in x64dbg")
    print(f"  2. Import breakpoints: File -> Script -> {output_bp}")
    print(f"  3. Run program and trigger traffic")
    print(f"  4. Check log output (Log panel)")

if __name__ == '__main__':
    main()
