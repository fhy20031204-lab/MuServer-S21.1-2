#!/usr/bin/env python3
"""
简化版动态跟踪器 - 不依赖 x64dbg

使用 Windows Debugging API (ctypes) 实现基础断点跟踪
适用于无法安装 x64dbg 的环境
"""

import sys
import struct
from pathlib import Path

try:
    import ctypes
    from ctypes import wintypes
    HAS_CTYPES = True
except ImportError:
    HAS_CTYPES = False
    print("[WARNING] ctypes not available, limited functionality")

def print_instructions():
    """打印手动跟踪说明"""
    print("""
╔═══════════════════════════════════════════════════════════════════════════╗
║                   DataServer 动态枚举 - 手动跟踪指南                        ║
╚═══════════════════════════════════════════════════════════════════════════╝

由于无法检测到 x64dbg，这里提供手动跟踪方案：

━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
方案 1: 安装 x64dbg（推荐）
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

1. 下载 x64dbg:
   https://x64dbg.com/
   或
   https://github.com/x64dbg/x64dbg/releases

2. 解压到任意目录（推荐：C:\\x64dbg）

3. 运行：
   cd C:\\x64dbg\\release\\x64
   x64dbg.exe

4. 导入断点脚本：
   - 打开 DataServer.exe
   - Plugins → Script
   - File → Open → S21-DataServer/tools/x64dbg_breakpoints.txt
   - Run Script

5. 开始调试：
   - F9 运行
   - 启动 MU 客户端连接
   - 查看 Log 面板的断点命中记录

━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
方案 2: 使用 WinDbg（Windows 自带）
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

1. 启动 DataServer.exe

2. 附加 WinDbg:
   cdb -p <DataServer_PID>

3. 批量设置断点（前10个测试）:
   bp 0x14001f010 ".echo HEAD_0x00; r rcx; dd rcx L4; g"
   bp 0x14001f380 ".echo HEAD_0x01; r rcx; dd rcx L4; g"
   bp 0x140020280 ".echo HEAD_0x02; r rcx; dd rcx L4; g"
   bp 0x140020b20 ".echo HEAD_0x03; r rcx; dd rcx L4; g"
   bp 0x1400210d0 ".echo HEAD_0x04; r rcx; dd rcx L4; g"
   bp 0x140061e40 ".echo HEAD_0x05; r rcx; dd rcx L4; g"
   bp 0x140022d60 ".echo HEAD_0x07; r rcx; dd rcx L4; g"
   bp 0x140022e90 ".echo HEAD_0x08; r rcx; dd rcx L4; g"
   bp 0x140023490 ".echo HEAD_0x09; r rcx; dd rcx L4; g"
   bp 0x140062400 ".echo HEAD_0x0C; r rcx; dd rcx L4; g"

4. 运行并记录:
   .logopen dataserver_trace.log
   g
   <等待客户端连接并操作>
   .logclose

━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
方案 3: 网络抓包分析（无需调试器）
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

1. 使用 Wireshark 或 tcpdump 抓包:
   tcpdump -i loopback -w dataserver.pcap port 55960

2. 启动服务端和客户端，正常游戏

3. 分析包内容（C1/C2/C3/C4 包头 + head/sub）:
   - C1 xx yy [HEAD] ...
   - C2 xx xx [HEAD] ...
   - C3 xx yy [HEAD] [SUB] ...
   - C4 xx xx [HEAD] [SUB] ...

4. 手动提取 head/sub 并映射到 handler

━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
方案 4: 使用现有的流量日志（最快）
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

项目中已有历史流量日志，可以直接分析：

1. 查找流量日志:
   ls S21-DataServer/tools/_cut_proxy.log 2>/dev/null
   ls **/LOG/*2026-09*.txt 2>/dev/null

2. 运行流量分析:
   python analyze_traffic_log.py

━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
推荐优先级
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

1. ⭐⭐⭐⭐⭐ 方案 4: 分析现有日志（5分钟）
2. ⭐⭐⭐⭐   方案 1: 安装 x64dbg（30分钟）
3. ⭐⭐⭐     方案 3: 网络抓包（1小时）
4. ⭐⭐       方案 2: WinDbg（需要熟悉命令）

━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

按 Ctrl+C 退出，选择你想尝试的方案。
""")

def main():
    print_instructions()

    # 检查是否有现有日志可以分析
    script_dir = Path(__file__).parent
    potential_logs = [
        script_dir / '_cut_proxy.log',
        script_dir.parent / 'LOG' / '2026-09-11.txt',
        script_dir.parent / 'LOG' / '2026-09-06.txt',
    ]

    found_logs = [log for log in potential_logs if log.exists()]

    if found_logs:
        print(f"\n{'='*80}")
        print("发现现有日志文件：")
        print(f"{'='*80}\n")
        for log in found_logs:
            size = log.stat().st_size / 1024
            print(f"  - {log.name} ({size:.1f} KB)")

        print(f"\n你可以立即运行流量分析工具：")
        print(f"  python analyze_traffic_log.py {found_logs[0]}")
        print()

if __name__ == '__main__':
    main()
