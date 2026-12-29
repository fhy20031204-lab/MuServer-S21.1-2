# L6 一键停（收尾 / 休眠前清场）—— **自提权**
#
# 立档 2026-10-17。停的顺序 = 客户端 → 服务端六服 → lic → SQL → 代理 → portproxy。
# ⚠ 休眠/关机前建议跑一次：留着 SQL + 六服 + 代理半挂，回来状态会乱。
#
# 用法：
#   .\L6_down.ps1                    # 全停（含 SQL）
#   .\L6_down.ps1 -KeepDb            # 只停六服/lic/代理，SQL 留着
#   .\L6_down.ps1 -RestoreRewrite    # 停完再把重写版六服按 10-17 记录恢复
[CmdletBinding()]
param(
    [switch]$NoElevate,
    [switch]$KeepDb,
    [switch]$RestoreRewrite,
    [string]$Root = 'E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER'
)

$ErrorActionPreference = 'Continue'
function Say($m, $c = 'Gray') { Write-Host $m -ForegroundColor $c }

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
           ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin -and -not $NoElevate) {
    Say "非管理员 ⇒ 自提权重启……" Yellow
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"",
           '-NoElevate', '-Root', "`"$Root`"")
    if ($KeepDb) { $a += '-KeepDb' }
    if ($RestoreRewrite) { $a += '-RestoreRewrite' }
    Start-Process pwsh -Verb RunAs -ArgumentList $a | Out-Null
    return
}

# ── 1. 客户端 ───────────────────────────────────────────────────────
Say "`n==== [1] 客户端 ====" Cyan
foreach ($n in @('Main', 'Launcher', 'AntiCheater', 'game', 'muplayer', 'Popup', 'awesomium_process')) {
    $p = Get-Process -Name $n -ErrorAction SilentlyContinue
    if ($p) { foreach ($x in $p) { Say "  stop $n PID $($x.Id)"; Stop-Process -Id $x.Id -Force -ErrorAction SilentlyContinue } }
}
Say "  ✓ 客户端已停（若已关则跳过）"

# ── 2. 六服 ─────────────────────────────────────────────────────────
Say "`n==== [2] 原版六服 ====" Cyan
foreach ($n in @('ConnectServer', 'GameServer', 'EXDataServer', 'ChatServer', 'JoinServer', 'DataServer')) {
    $p = Get-Process -Name $n -ErrorAction SilentlyContinue
    if ($p) { foreach ($x in $p) { Say "  stop $n PID $($x.Id)"; Stop-Process -Id $x.Id -Force -ErrorAction SilentlyContinue } }
    else { Say "  $n 未在跑" }
}
Start-Sleep -Seconds 3

# ── 3. lic ─────────────────────────────────────────────────────────
Say "`n==== [3] 授权模拟器 ====" Cyan
$p = Get-Process -Name 'MuDevsLicEmulator' -ErrorAction SilentlyContinue
if ($p) { foreach ($x in $p) { Say "  stop PID $($x.Id)"; Stop-Process -Id $x.Id -Force -ErrorAction SilentlyContinue } }
else { Say "  未在跑" }

# ── 4. 采集代理 ─────────────────────────────────────────────────────
Say "`n==== [4] 采集代理 ====" Cyan
$py = Get-CimInstance Win32_Process -Filter "Name='python.exe'" -ErrorAction SilentlyContinue |
      Where-Object { $_.CommandLine -match 'gs_wire_proxy\.py' }
if ($py) { foreach ($x in $py) { Say "  stop 代理 PID $($x.ProcessId)"; Stop-Process -Id $x.ProcessId -Force -ErrorAction SilentlyContinue } }
else { Say "  未在跑" }

# ── 5. portproxy 还原 ───────────────────────────────────────────────
Say "`n==== [5] portproxy ====" Cyan
& netsh interface portproxy reset | Out-Null
Say "  ✓ 已清空（客户端将直连 0.0.0.0 上的原版端口）"

# ── 6. SQL ─────────────────────────────────────────────────────────
Say "`n==== [6] LiteSQL ====" Cyan
if ($KeepDb) { Say "  -KeepDb ⇒ 保留" }
else {
    $mu = 'E:\MU单机\工具\MU配置工具\WPF\MUConfigTool\Cli\bin\Release\net8.0-windows\win-x86\mu.exe'
    if (Test-Path -LiteralPath $mu) { & $mu server db stop --root $Root 2>&1 | Out-Null }
    foreach ($n in @('LiteSQL', 'sqlservr')) {
        $p = Get-Process -Name $n -ErrorAction SilentlyContinue
        if ($p) { foreach ($x in $p) { Say "  stop $n PID $($x.Id)"; Stop-Process -Id $x.Id -Force -ErrorAction SilentlyContinue } }
    }
    Start-Sleep -Seconds 2
    Say "  ✓ SQL 已停"
}

# ── 7. （可选）恢复重写版六服 ───────────────────────────────────────
if ($RestoreRewrite) {
    Say "`n==== [7] 恢复重写版六服 ====" Cyan
    $rec = 'E:\MU单机\S20S21服务端逆向\.ida-mcp\dyn\_l6_rewrite_recover.json'
    if (Test-Path -LiteralPath $rec) {
        $items = Get-Content -LiteralPath $rec -Raw -Encoding utf8 | ConvertFrom-Json
        foreach ($it in $items) {
            # 命令行形如 "C:\Program Files\dotnet\dotnet.exe" Xxx.Rewrite.dll
            $dll = ($it.cmd -split '"')[-1].Trim()
            Say "  start $dll"
            $dllPath = Get-ChildItem 'E:\MU单机\S21\RewrittenServers' -Recurse -Filter $dll -File -ErrorAction SilentlyContinue |
                       Select-Object -First 1
            if ($dllPath) {
                Start-Process -FilePath 'C:\Program Files\dotnet\dotnet.exe' `
                    -ArgumentList @($dllPath.FullName) -WorkingDirectory $dllPath.DirectoryName | Out-Null
            } else { Say "    ⚠ 找不到 $dll（需手工恢复）" Yellow }
            Start-Sleep -Milliseconds 800
        }
        Say "  ✓ 恢复尝试完成（用 `mu server procs` 复核）"
    } else { Say "  ⚠ 没有恢复记录 $rec" Yellow }
}

# ── 8. 终检 ────────────────────────────────────────────────────────
Say "`n==== [8] 终检：关键端口应全空 ====" Cyan
foreach ($pt in @(1433, 1235, 44405, 55901, 55960, 55970, 55980, 55981, 55998, 55999)) {
    $l = @(Get-NetTCPConnection -LocalPort $pt -State Listen -ErrorAction SilentlyContinue)
    Say ("  {0,-6} LISTEN={1}{2}" -f $pt, $l.Count, $(if ($l.Count -gt 0) { "  ← PID $($l[0].OwningProcess)" } else { "" }))
}
Say "`n✅ 停栈完成。下次起来跑：.\L6_up.ps1" Green
