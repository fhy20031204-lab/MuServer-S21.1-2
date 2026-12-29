# x64dbg 自动安装脚本
# PowerShell 脚本用于下载和配置 x64dbg

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "  x64dbg Installation Script" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""

# 配置
$InstallDir = "C:\x64dbg"
$DownloadUrl = "https://github.com/x64dbg/x64dbg/releases/latest/download/snapshot_2024-12-10_16-10.zip"
$TempZip = "$env:TEMP\x64dbg_latest.zip"

Write-Host "[1/5] Checking installation directory..." -ForegroundColor Yellow

if (Test-Path $InstallDir) {
    Write-Host "  x64dbg already installed at: $InstallDir" -ForegroundColor Green
    Write-Host "  Skipping download." -ForegroundColor Green
    Write-Host ""
    Write-Host "To run x64dbg:" -ForegroundColor Cyan
    Write-Host "  $InstallDir\release\x64\x64dbg.exe" -ForegroundColor White
    exit 0
}

Write-Host "  Creating installation directory: $InstallDir" -ForegroundColor White
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

Write-Host ""
Write-Host "[2/5] Downloading x64dbg (latest snapshot)..." -ForegroundColor Yellow
Write-Host "  URL: $DownloadUrl" -ForegroundColor Gray
Write-Host "  This may take a few minutes..." -ForegroundColor Gray

try {
    # 使用 .NET WebClient 下载（更可靠）
    $webClient = New-Object System.Net.WebClient
    $webClient.DownloadFile($DownloadUrl, $TempZip)
    Write-Host "  Download complete!" -ForegroundColor Green
} catch {
    Write-Host "  ERROR: Download failed!" -ForegroundColor Red
    Write-Host "  $($_.Exception.Message)" -ForegroundColor Red
    Write-Host ""
    Write-Host "Alternative: Manual download" -ForegroundColor Yellow
    Write-Host "  1. Visit: https://x64dbg.com/" -ForegroundColor White
    Write-Host "  2. Download latest release" -ForegroundColor White
    Write-Host "  3. Extract to: $InstallDir" -ForegroundColor White
    exit 1
}

Write-Host ""
Write-Host "[3/5] Extracting archive..." -ForegroundColor Yellow

try {
    Expand-Archive -Path $TempZip -DestinationPath $InstallDir -Force
    Write-Host "  Extraction complete!" -ForegroundColor Green
} catch {
    Write-Host "  ERROR: Extraction failed!" -ForegroundColor Red
    Write-Host "  $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

Write-Host ""
Write-Host "[4/5] Cleaning up..." -ForegroundColor Yellow
Remove-Item $TempZip -Force
Write-Host "  Temporary files removed" -ForegroundColor Green

Write-Host ""
Write-Host "[5/5] Verifying installation..." -ForegroundColor Yellow

$x64dbgExe = "$InstallDir\release\x64\x64dbg.exe"
$x32dbgExe = "$InstallDir\release\x32\x32dbg.exe"

if (Test-Path $x64dbgExe) {
    Write-Host "  x64dbg (64-bit): OK" -ForegroundColor Green
} else {
    Write-Host "  x64dbg (64-bit): NOT FOUND" -ForegroundColor Red
}

if (Test-Path $x32dbgExe) {
    Write-Host "  x32dbg (32-bit): OK" -ForegroundColor Green
}

Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
Write-Host "  Installation Complete!" -ForegroundColor Green
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "Next steps:" -ForegroundColor Yellow
Write-Host "  1. Run x64dbg:" -ForegroundColor White
Write-Host "     $x64dbgExe" -ForegroundColor Cyan
Write-Host ""
Write-Host "  2. Load DataServer.exe:" -ForegroundColor White
Write-Host "     File > Open > C:\Users\apple\Desktop\MU单机\S20S21服务端逆向\S21-DataServer\DataServer.exe" -ForegroundColor Cyan
Write-Host ""
Write-Host "  3. Import breakpoint script:" -ForegroundColor White
Write-Host "     Plugins > Script > File > Open > x64dbg_breakpoints.txt" -ForegroundColor Cyan
Write-Host ""
Write-Host "  4. Run (F9) and trigger traffic" -ForegroundColor White
Write-Host ""

# 创建桌面快捷方式（可选）
$WshShell = New-Object -ComObject WScript.Shell
$Shortcut = $WshShell.CreateShortcut("$env:USERPROFILE\Desktop\x64dbg.lnk")
$Shortcut.TargetPath = $x64dbgExe
$Shortcut.WorkingDirectory = "$InstallDir\release\x64"
$Shortcut.Description = "x64dbg Debugger"
$Shortcut.Save()

Write-Host "Desktop shortcut created: x64dbg.lnk" -ForegroundColor Green
Write-Host ""
