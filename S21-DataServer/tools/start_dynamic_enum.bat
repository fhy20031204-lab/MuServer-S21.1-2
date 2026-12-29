@echo off
REM DataServer 动态枚举 - 快速启动脚本
REM 自动化整个流程

echo.
echo ========================================
echo   DataServer Dynamic Protocol Enum
echo ========================================
echo.

REM 检查 x64dbg 是否已安装
set X64DBG_PATH=C:\Users\apple\Desktop\MU单机\脱壳工具\x64dbg-snapshot_2026-05-27_12-11\release\x64\x64dbg.exe

if not exist "%X64DBG_PATH%" (
    echo [ERROR] x64dbg not found at: %X64DBG_PATH%
    echo.
    echo Please install x64dbg first:
    echo   1. Run PowerShell as Administrator
    echo   2. Execute: .\install_x64dbg.ps1
    echo.
    echo Or manually download from: https://x64dbg.com/
    echo.
    pause
    exit /b 1
)

echo [OK] x64dbg found: %X64DBG_PATH%
echo.

REM 检查 DataServer.exe
set DATASERVER_PATH=C:\Users\apple\Desktop\MU单机\S20S21服务端逆向\S21-DataServer\DataServer.exe

if not exist "%DATASERVER_PATH%" (
    echo [ERROR] DataServer.exe not found at: %DATASERVER_PATH%
    echo.
    pause
    exit /b 1
)

echo [OK] DataServer.exe found
echo.

REM 检查断点脚本
set SCRIPT_DIR=%~dp0
set BP_SCRIPT=%SCRIPT_DIR%x64dbg_breakpoints.txt

if not exist "%BP_SCRIPT%" (
    echo [ERROR] Breakpoint script not found: %BP_SCRIPT%
    echo.
    echo Please run first:
    echo   python gen_x64dbg_bp.py
    echo.
    pause
    exit /b 1
)

echo [OK] Breakpoint script found: x64dbg_breakpoints.txt
echo   (296 handlers ready)
echo.

REM 创建快捷启动配置
set CONFIG_FILE=%TEMP%\x64dbg_dataserver_config.txt
echo File.Open "%DATASERVER_PATH%" > "%CONFIG_FILE%"
echo Plugins.ScriptLoad "%BP_SCRIPT%" >> "%CONFIG_FILE%"
echo .logopen C:\x64dbg_dataserver_trace.log >> "%CONFIG_FILE%"
echo log "=== Protocol Enumeration Started ===" >> "%CONFIG_FILE%"

echo ========================================
echo   Ready to Start!
echo ========================================
echo.
echo Next steps:
echo.
echo   1. x64dbg will open with DataServer.exe loaded
echo   2. Breakpoint script will be imported automatically
echo   3. Press F9 to run DataServer
echo   4. Start MU client and login
echo   5. Play for 5-10 minutes
echo   6. Close this window when done
echo.
echo Log file will be saved to:
echo   C:\x64dbg_dataserver_trace.log
echo.
echo.
echo Press any key to launch x64dbg...
pause >nul

REM 启动 x64dbg（带参数）
start "" "%X64DBG_PATH%" "%DATASERVER_PATH%"

echo.
echo ========================================
echo   x64dbg launched!
echo ========================================
echo.
echo In x64dbg:
echo   1. Wait for program to pause at entry point
echo   2. Open Script Window (Ctrl+Shift+P)
echo   3. File ^> Open ^> x64dbg_breakpoints.txt
echo   4. Click "Run Script"
echo   5. Press F9 to run
echo.
echo After collecting data:
echo   1. Close DataServer
echo   2. Run: python parse_x64dbg_log.py x64dbg_dataserver_trace.log
echo.
echo.
echo Keeping this window open for reference...
echo Press Ctrl+C to exit when done.
echo.
pause
