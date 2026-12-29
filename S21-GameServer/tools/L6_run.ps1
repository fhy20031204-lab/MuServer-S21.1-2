# L6 一键起栈 + 采集接线（**必须在管理员 PowerShell 里跑**）
#
# 立档：2026-10-16 · 依据：文档/工具与数据源索引 §五·二/§五·三（**操作配方以那两节为准，本脚本是它的可执行化**）
#
# 用法：
#   # 1) 只看不动（默认 dry-run）
#   .\L6_run.ps1
#   # 2) 真跑
#   .\L6_run.ps1 -Apply
#   # 3) 真跑 + 顺手停掉当前在跑的「重写版六服」（⚠ 端口冲突时必须，否则原版起不来）
#   .\L6_run.ps1 -Apply -StopRewrite
#   # 4) 收尾（还原 portproxy + 停栈）
#   .\L6_run.ps1 -Revert
#
# ⚠ 为什么要提权（2026-10-16 实测，非推测）：非提权时 `mu server db start` 报
#     「[LiteSQL 启动失败] … 请求的操作需要提升。」
#   三处都要管理员：① LiteSQL（内嵌管理员清单）② portproxy/WinNAT（netsh 写 + net stop winnat）
#   ③ 原版六服（面板 manifest 即 requireAdministrator）

[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$Revert,
    [switch]$StopRewrite,
    [string]$Root = 'E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER',
    [string]$ClientDir = 'E:\MU单机\S21\Base Client S21.1-2_CN',
    [string]$Mu = 'E:\MU单机\工具\MU配置工具\WPF\MUConfigTool\Cli\bin\Release\net8.0-windows\win-x86\mu.exe',
    [string]$CaptureOut = 'E:\MU单机\S20S21服务端逆向\S21-GameServer\docs\live_capture_定向采集_L6.json'
)

$ErrorActionPreference = 'Stop'
function Step($n, $t) { Write-Host "`n==== [$n] $t ====" -ForegroundColor Cyan }
function Act($desc, [scriptblock]$sb) {
    if ($Apply) { Write-Host "  ▶ $desc" -ForegroundColor Yellow; & $sb }
    else { Write-Host "  (dry-run) 将执行：$desc" -ForegroundColor DarkGray }
}

# ────────────────────────────────────────────────────────────────
# 0. 前置：必须是管理员
# ────────────────────────────────────────────────────────────────
Step 0 '前置检查'
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
           ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
Write-Host "  IsAdmin      = $isAdmin"
Write-Host "  server_root  = $Root"
Write-Host "  client_dir   = $ClientDir"
Write-Host "  mu.exe       = $Mu"
if (-not $isAdmin) {
    Write-Host "`n⛔ 非管理员 ⇒ **不要继续**。LiteSQL / portproxy / 六服三处都会失败。" -ForegroundColor Red
    Write-Host "   请用「以管理员身份运行 PowerShell」重开，再跑本脚本 -Apply。" -ForegroundColor Red
    if ($Apply) { exit 3 }
}
foreach ($p in @($Root, $ClientDir, $Mu)) {
    if (-not (Test-Path -LiteralPath $p)) { Write-Host "⛔ 路径不存在：$p" -ForegroundColor Red; exit 3 }
}

# ────────────────────────────────────────────────────────────────
# -Revert：收尾（还原 portproxy + 停栈）
# ────────────────────────────────────────────────────────────────
if ($Revert) {
    Step 'R' '收尾：还原 portproxy → 停六服 → 停 lic → 停 DB'
    Act 'netsh interface portproxy reset' { netsh interface portproxy reset }
    Act 'mu server stop all'              { & $Mu server stop all --root $Root }
    Act 'mu server lic stop'              { & $Mu server lic stop --root $Root }
    Act 'mu server db stop'               { & $Mu server db stop --root $Root }
    Write-Host "`n（-Revert 完成；-Apply 未给时上面全是 dry-run）"
    exit 0
}

# ────────────────────────────────────────────────────────────────
# 1. 清残留（★ 2026-10-16 实测：本机有一份「半残残留态」，不清会污染采集）
# ────────────────────────────────────────────────────────────────
Step 1 '清残留（portproxy / 占着采集口的孤儿进程）'
Write-Host "  当前 portproxy：" -ForegroundColor DarkGray
(netsh interface portproxy show all) -join "`n" | Write-Host -ForegroundColor DarkGray

Act 'netsh interface portproxy reset（★ 必须：残留的 192.168.x.x:55901→127.0.0.1:55901 后端已死，会让采集「静默连不上」）' `
   { netsh interface portproxy reset }

# 55999 是本仓 wire proxy 的监听口；若被别的进程占着，代理起不来
$hold = Get-NetTCPConnection -LocalPort 55999 -State Listen -ErrorAction SilentlyContinue
if ($hold) {
    foreach ($h in $hold) {
        $pr = Get-Process -Id $h.OwningProcess -ErrorAction SilentlyContinue
        Write-Host "  ⚠ 55999 被 PID $($h.OwningProcess) ($($pr.ProcessName)) 占着 —— wire proxy 会起不来" -ForegroundColor Yellow
        $cmd = (Get-CimInstance Win32_Process -Filter "ProcessId=$($h.OwningProcess)" -ErrorAction SilentlyContinue).CommandLine
        Write-Host "     命令行：$cmd" -ForegroundColor DarkGray
        Act "停止 PID $($h.OwningProcess)（**请确认它不是你在用的东西**）" { Stop-Process -Id $h.OwningProcess -Force }
    }
} else { Write-Host "  55999 空闲 ✓" }

# ────────────────────────────────────────────────────────────────
# 2. 停重写版六服（可选，但端口冲突时必须）
# ────────────────────────────────────────────────────────────────
Step 2 '停重写版六服（可选：-StopRewrite）'
$rw = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
      Where-Object { $_.CommandLine -match '\.Rewrite\.dll' }
if ($rw) {
    Write-Host "  ★ 当前在跑的重写版（实测会占 54405/56900/55960/55970/55980/55981 等偏移端口）："
    $rw | ForEach-Object { Write-Host "     PID $($_.ProcessId)  $(($_.CommandLine -split '\\')[-1])" }
    if ($StopRewrite) {
        Act '逐个 Stop-Process（重写版未接原版端口，通常不冲突；仅在冲突时用）' {
            $rw | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
        }
    } else {
        Write-Host "  （未给 -StopRewrite ⇒ 保留；若第 3 步六服起不来，多半是端口冲突）" -ForegroundColor DarkGray
    }
} else { Write-Host "  无重写版在跑 ✓" }

# ────────────────────────────────────────────────────────────────
# 3. 起栈（DB → lic → 六服 → health）
# ────────────────────────────────────────────────────────────────
Step 3 '起栈：db → lic → 六服 → health'
Act 'mu server db start  （LiteSQL，需提权）'  { & $Mu server db start  --root $Root }
Act 'mu server lic start （授权模拟器 + hosts）' { & $Mu server lic start --root $Root }
Act 'mu server start all'                       { & $Mu server start all --root $Root }
Act 'mu server health    （★ 唯一可信的"起来了"判据）' { & $Mu server health --root $Root }

# ★ 关键判据（来自 mu help 的 start_selfcheck）：
#   「DB 类服务连不上 SQL 时会静默卡住 —— 进程活着但端口不监听，这是最典型的『假启动成功』」
#   ⇒ **不要只看进程在不在**，只看 health 的 listening。

# ────────────────────────────────────────────────────────────────
# 4. 挂采集链路（wire proxy + portproxy 改向）
# ────────────────────────────────────────────────────────────────
Step 4 '挂采集链路'
$repo = 'E:\MU单机\S20S21服务端逆向'
Act "起 wire proxy：gs_wire_proxy.py --listen 127.0.0.1:55999 --upstream 127.0.0.1:55901 --out $CaptureOut" {
    Start-Process -FilePath 'python' -ArgumentList @(
        "$repo\S21-GameServer\tools\gs_wire_proxy.py",
        '--listen', '127.0.0.1:55999', '--upstream', '127.0.0.1:55901',
        '--out', $CaptureOut) -WorkingDirectory $repo -WindowStyle Minimized
    Start-Sleep -Seconds 2
}
Act 'portproxy 改向：客户端那一跳 → 127.0.0.1:55999（代理）' {
    powershell -File "$repo\S21-GameServer\tools\gs_portproxy_repoint.ps1" -Action repoint
}

# ────────────────────────────────────────────────────────────────
# 5. 客户端（★ 真正需要人操作的一步）
# ────────────────────────────────────────────────────────────────
Step 5 '客户端'
Write-Host @"
  ⚠ **本步只能人做**（采集剧本九段见 文档/工具与数据源索引 §五·三）：
    1. 启动客户端：& '$Mu' client launch --client-dir '$ClientDir' --root '$Root'
    2. 按段操作（登录 → 选角 → 进图 → 移动 → 背包 → 商店/修理 → 交易 → 组队/公会 → 聊天 → 技能/任务）,
       **每段之间原地静默 5~10 秒**（动作包靠静默期归因）
    3. 采完回来跑收尾：
       & '$PSCommandPath' -Revert -Apply
"@ -ForegroundColor Green

Write-Host "`n（-Apply 未给时上面全是 dry-run；确认无误后加 -Apply 重跑）" -ForegroundColor DarkGray
