#!/usr/bin/env python3
"""
实时监控动态协议枚举进度
Monitor dynamic protocol enumeration progress in real-time
"""

import os
import sys
import time
from pathlib import Path
from datetime import datetime

LOG_FILE = r"C:\x64dbg_dataserver_trace.log"
OUTPUT_TSV = Path(__file__).parent / "protocol_mapping_observed.tsv"

def check_log_exists():
    """检查日志文件是否存在"""
    return os.path.exists(LOG_FILE)

def get_log_size():
    """获取日志文件大小（KB）"""
    if not check_log_exists():
        return 0
    return os.path.getsize(LOG_FILE) / 1024

def count_handlers_captured(log_file):
    """统计捕获的 handler 数量"""
    if not os.path.exists(log_file):
        return 0, {}

    handlers = {}
    try:
        with open(log_file, 'r', encoding='utf-8', errors='ignore') as f:
            for line in f:
                if 'Handler H0x' in line:
                    # 解析: Handler H0x00: Head=0 Sub=ff
                    try:
                        parts = line.split('Handler H0x')[1].split(':')
                        handler_id = parts[0].strip()

                        # 提取 head/sub
                        if 'Head=' in line and 'Sub=' in line:
                            head_part = line.split('Head=')[1].split()[0]
                            sub_part = line.split('Sub=')[1].split()[0]

                            key = (handler_id, head_part, sub_part)
                            handlers[key] = handlers.get(key, 0) + 1
                    except:
                        pass
    except:
        pass

    return len(handlers), handlers

def print_status():
    """打印当前状态"""
    os.system('cls' if os.name == 'nt' else 'clear')

    print("=" * 70)
    print("DataServer Dynamic Protocol Enumeration - Live Monitor")
    print("=" * 70)
    print()
    print(f"Time: {datetime.now().strftime('%Y-%m-%d %H:%M:%S')}")
    print()

    if not check_log_exists():
        print("[STATUS] Waiting for enumeration to start...")
        print()
        print("Expected log file: C:\\x64dbg_dataserver_trace.log")
        print()
        print("Steps to start:")
        print("  1. x64dbg should be open with DataServer.exe loaded")
        print("  2. Press Ctrl+Shift+P to open Script Window")
        print("  3. File > Open > x64dbg_breakpoints.txt")
        print("  4. Click 'Run Script'")
        print("  5. In x64dbg command line: .logopen C:\\x64dbg_dataserver_trace.log")
        print("  6. Press F9 to run DataServer")
        print("  7. Start MU client and play")
        print()
    else:
        log_size = get_log_size()
        handler_count, handlers = count_handlers_captured(LOG_FILE)

        print(f"[LOG FILE] {LOG_FILE}")
        print(f"  Size: {log_size:.2f} KB")
        print()

        print(f"[HANDLERS CAPTURED] {handler_count} unique handlers")
        print()

        if handler_count > 0:
            print("Top handlers by hit count:")
            print()
            sorted_handlers = sorted(handlers.items(), key=lambda x: x[1], reverse=True)
            for i, ((handler_id, head, sub), count) in enumerate(sorted_handlers[:15]):
                print(f"  {i+1:2d}. Handler H0x{handler_id}: Head={head} Sub={sub} - {count} hits")

            if len(sorted_handlers) > 15:
                print(f"  ... and {len(sorted_handlers) - 15} more handlers")
        else:
            print("  No handlers captured yet. Trigger game actions!")

        print()
        print("-" * 70)
        print()
        print("Coverage estimate:")
        coverage_pct = (handler_count / 296) * 100
        bar_length = 50
        filled = int(bar_length * handler_count / 296)
        bar = '█' * filled + '░' * (bar_length - filled)
        print(f"  [{bar}] {handler_count}/296 ({coverage_pct:.1f}%)")
        print()

        # 分类统计
        if handler_count < 30:
            status = "BASIC"
            advice = "Keep exploring! Try: warehouse, shop, quests"
        elif handler_count < 80:
            status = "GOOD"
            advice = "Great progress! Try: guild, events, special features"
        elif handler_count < 120:
            status = "EXCELLENT"
            advice = "Outstanding! Try: admin commands, rare features"
        else:
            status = "COMPLETE"
            advice = "Comprehensive coverage achieved!"

        print(f"Status: {status}")
        print(f"Advice: {advice}")

    print()
    print("-" * 70)
    print("Press Ctrl+C to stop monitoring")
    print()

def main():
    """主循环"""
    print("Starting enumeration monitor...")
    print()

    try:
        while True:
            print_status()
            time.sleep(2)  # 每2秒刷新
    except KeyboardInterrupt:
        print()
        print()
        print("=" * 70)
        print("Monitoring stopped")
        print("=" * 70)
        print()

        if check_log_exists():
            handler_count, handlers = count_handlers_captured(LOG_FILE)
            print(f"Final captured: {handler_count} unique handlers")
            print()
            print("Next steps:")
            print("  1. In x64dbg: .logclose")
            print("  2. Run: python parse_x64dbg_log.py x64dbg_dataserver_trace.log")
            print("  3. Run: python protocol_coverage.py")
        else:
            print("No log file found. Enumeration may not have started.")

        print()
        return 0

if __name__ == "__main__":
    sys.exit(main())
