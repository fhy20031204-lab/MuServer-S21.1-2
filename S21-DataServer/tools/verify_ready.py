#!/usr/bin/env python3
"""
DataServer 动态枚举 - 就绪状态验证
检查所有前置条件是否满足
"""

import os
import sys
from pathlib import Path

# 路径配置
X64DBG_PATH = r"C:\Users\apple\Desktop\MU单机\脱壳工具\x64dbg-snapshot_2026-05-27_12-11\release\x64\x64dbg.exe"
DATASERVER_EXE = Path(__file__).parent.parent / "DataServer.exe"
BP_SCRIPT = Path(__file__).parent / "x64dbg_breakpoints.txt"
PARSE_SCRIPT = Path(__file__).parent / "parse_x64dbg_log.py"
COVERAGE_SCRIPT = Path(__file__).parent / "protocol_coverage.py"

def check_file(path, description):
    """检查文件是否存在"""
    if os.path.exists(path):
        size = os.path.getsize(path) / 1024  # KB
        print(f"  [OK] {description}")
        print(f"       Path: {path}")
        print(f"       Size: {size:.1f} KB")
        return True
    else:
        print(f"  [FAIL] {description}")
        print(f"         Path: {path}")
        print(f"         Status: Not found")
        return False

def check_python_modules():
    """检查 Python 模块"""
    required = []
    optional = ['pandas', 'matplotlib']

    all_ok = True
    for module in optional:
        try:
            __import__(module)
            print(f"  [OK] {module} (optional)")
        except ImportError:
            print(f"  [WARN] {module} (optional, not installed)")

    return all_ok

def main():
    print("=" * 60)
    print("DataServer Dynamic Protocol Enumeration - Readiness Check")
    print("=" * 60)
    print()

    checks = []

    # 检查 x64dbg
    print("[1/5] Checking x64dbg...")
    checks.append(check_file(X64DBG_PATH, "x64dbg debugger"))
    print()

    # 检查 DataServer
    print("[2/5] Checking DataServer...")
    checks.append(check_file(DATASERVER_EXE, "DataServer.exe"))
    print()

    # 检查断点脚本
    print("[3/5] Checking tool scripts...")
    checks.append(check_file(BP_SCRIPT, "x64dbg breakpoint script"))
    checks.append(check_file(PARSE_SCRIPT, "log parser script"))
    checks.append(check_file(COVERAGE_SCRIPT, "coverage analyzer script"))
    print()

    # 检查 Python 模块
    print("[4/5] Checking Python environment...")
    print(f"  [OK] Python {sys.version.split()[0]}")
    check_python_modules()
    print()

    # 检查断点脚本内容
    print("[5/5] Checking breakpoint script content...")
    try:
        with open(BP_SCRIPT, 'r', encoding='utf-8') as f:
            content = f.read()
            bp_count = content.count('bp 0x')
            print(f"  [OK] Breakpoint count: {bp_count} handlers")
    except Exception as e:
        print(f"  [WARN] Cannot read breakpoint script: {e}")
    print()

    # 检查 DataServer 是否脱壳
    print("[EXTRA] Checking DataServer status...")
    try:
        size_mb = os.path.getsize(DATASERVER_EXE) / (1024 * 1024)
        print(f"  [INFO] File size: {size_mb:.2f} MB")

        # 简单启发式判断（脱壳版本通常 < 10MB）
        if size_mb > 20:
            print(f"  [WARN] File is large, may still be packed")
        else:
            print(f"  [OK] File size looks good")
    except:
        pass
    print()

    # 总结
    print("=" * 60)
    print("SUMMARY")
    print("=" * 60)

    passed = sum(checks)
    total = len(checks)

    print(f"Core checks: {passed}/{total} passed")
    print()

    if passed == total:
        print("[SUCCESS] All checks passed!")
        print()
        print("Next steps:")
        print("   1. Run: start_dynamic_enum.bat")
        print("   2. Or read: EXECUTION_PLAN.md")
        print()
        return 0
    else:
        print("[FAILED] Some checks failed, please resolve issues above")
        print()
        print("Reference documentation:")
        print("   - X64DBG_SETUP_GUIDE.md")
        print("   - EXECUTION_PLAN.md")
        print()
        return 1

if __name__ == "__main__":
    sys.exit(main())
