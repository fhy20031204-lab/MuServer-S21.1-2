# L6 一键起（原版六服 + SQL + lic）—— **自提权**，双击/直跑都行
#
# 立档 2026-10-17 · 依据 = 同日的**实测**（不是文档抄写）：
#   · `mu server db start` / `lic start` / `start all` 在传 `--root` 时**仍按 .mu_season.json 的
#     陈旧 C: 路径取 lic 与六服** ⇒ 实测起不来 ⇒ **本脚本绕过 mu，直接 Start-Process 各 exe**。
#   · 提权：本机 `ConsentPromptBehaviorAdmin=0`（提升不提示）⇒ `-Verb RunAs` 静默成功。
#   · ⚠ 代理默认**不挂**：`gs_wire_proxy.py` 在真客户端流量下曾被证明会拖死连接
#     （2026-10-17 已修，但**尚未在真客户端上复验**）⇒ 想采集再显式 `-WithProxy`。
#
# 用法：
#   .\L6_up.ps1                       # 起（自动提权）
#   .\L6_up.ps1 -NoElevate            # 已在管理员里跑时避免二次提权
#   .\L6_up.ps1 -WithProxy            # 顺手挂采集代理（55998 → 55901）+ portproxy 改向
#   .\L6_up.ps1 -KeepRewrite          # 不停当前在跑的重写版六服
#
# 收尾：.\L6_down.ps1
[CmdletBinding()]
param(
    [switch]$NoElevate,
    [switch]$WithProxy,
    [switch]$KeepRewrite,
    [string]$Root = 'E:\MU单机\S21\奇迹 S21-1-2\MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版\MUPAK\MUS2026\SERVER',
    [string]$ProxyPort = '55998'
)

$ErrorActionPreference = 'Stop'
function Say($m, $c = 'Gray') { Write-Host $m -ForegroundColor $c }

# ── 0. 自提权 ───────────────────────────────────────────────────────
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
           ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin -and -not $NoElevate) {
    Say "非管理员 ⇒ 自提权重启（本机 UAC 为'提升不提示'，应无弹框）……" Yellow
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"",
                 '-NoElevate', '-Root', "`"$Root`"", '-ProxyPort', $ProxyPort)
    if ($WithProxy)   { $argList += '-WithProxy' }
    if ($KeepRewrite) { $argList += '-KeepRewrite' }
    Start-Process pwsh -Verb RunAs -ArgumentList $argList | Out-Null
    Say "已发起提权进程；本窗口的任务结束（进度请看新开的窗口 / 或稍后查端口）。" Green
    return
}

Say "==== [0] 环境 ====" Cyan
Say "  IsAdmin      = $isAdmin"
Say "  server_root  = $Root"
if (-not (Test-Path -LiteralPath $Root)) { Say "⛔ SERVER 根不存在: $Root" Red; exit 3 }

# ── 1. 清残留 ───────────────────────────────────────────────────────
Say "`n==== [1] 清残留 ====" Cyan
Say "  portproxy reset（残留的 192.168.x.x:55901→127.0.0.1:55901 后端是死的，会让采集静默连不上）" Yellow
& netsh interface portproxy reset | Out-Null
Say "  ✓ portproxy 已清"

if (-not $KeepRewrite) {
    $rw = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
          Where-Object { $_.CommandLine -match 'Rewrite\.dll' }
    if ($rw) {
        Say "  停重写版六服（占偏移端口 54405/56900…；-KeepRewrite 可保留）" Yellow
        foreach ($p in $rw) {
            Say "    stop PID $($p.ProcessId)"
            Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue
        }
        Start-Sleep -Seconds 2
    } else { Say "  ✓ 无重写版在跑" }
}

# ── 2. SQL ──────────────────────────────────────────────────────────
Say "`n==== [2] LiteSQL ====" Cyan
if (Test-NetConnection -ComputerName 127.0.0.1 -Port 1433 -InformationLevel Quiet -WarningAction SilentlyContinue) {
    Say "  ✓ 1433 已在监听（跳过）"
} else {
    $lite = Join-Path $Root 'db-engine\LiteSQL\LiteSQL.exe'
    if (-not (Test-Path -LiteralPath $lite)) { Say "⛔ 缺 $lite" Red; exit 3 }
    Start-Process -FilePath $lite -WorkingDirectory (Split-Path $lite) | Out-Null
    for ($i = 1; $i -le 24; $i++) {
        Start-Sleep -Seconds 5
        if (Test-NetConnection -ComputerName 127.0.0.1 -Port 1433 -InformationLevel Quiet -WarningAction SilentlyContinue) {
            Say "  ✓ 1433 已起（$($i*5)s）" Green; break
        }
        Say "    等 1433…… $($i*5)s"
    }
    if (-not (Test-NetConnection -ComputerName 127.0.0.1 -Port 1433 -InformationLevel Quiet -WarningAction SilentlyContinue)) {
        Say "⛔ SQL 未就绪（120s 超时）" Red; exit 4
    }
}

# ── 3. lic（★ 必须绝对路径直起 —— mu 的 lic 路径取自陈旧配置）───────────
Say "`n==== [3] 授权模拟器 ====" Cyan
if (Test-NetConnection -ComputerName 127.0.0.1 -Port 1235 -InformationLevel Quiet -WarningAction SilentlyContinue) {
    Say "  ✓ 1235 已在监听（跳过）"
} else {
    $lic = Join-Path $Root 'MuDevsLicEmulator.exe'
    if (-not (Test-Path -LiteralPath $lic)) { Say "⛔ 缺 $lic" Red; exit 3 }
    Start-Process -FilePath $lic -WorkingDirectory $Root -WindowStyle Minimized | Out-Null
    Start-Sleep -Seconds 8
    if (Test-NetConnection -ComputerName 127.0.0.1 -Port 1235 -InformationLevel Quiet -WarningAction SilentlyContinue) {
        Say "  ✓ 1235 已起" Green
    } else { Say "  ⚠ 1235 未起（原版 GS 的授权链可能不通，继续）" Yellow }
}
$hosts = 'C:\Windows\System32\drivers\etc\hosts'
$h = Select-String -LiteralPath $hosts -Pattern 'mudevs' -ErrorAction SilentlyContinue
if (-not $h) { Say "  ⚠ hosts 里没有 mudevs 授权链（需 l1/l2/l3.mudevs.com → 127.0.0.1）" Yellow }

# ── 4. 六服（按依赖顺序直起 exe）──────────────────────────────────────
Say "`n==== [4] 原版六服 ====" Cyan
$order = @('DataServer', 'JoinServer', 'ChatServer', 'EXDataServer', 'GameServer', 'ConnectServer')
foreach ($n in $order) {
    $dir = Join-Path $Root $n
    $exe = Join-Path $dir "$n.exe"
    if (-not (Test-Path -LiteralPath $exe)) { Say "  ⚠ 缺 $exe" Yellow; continue }
    if (Get-Process -Name $n -ErrorAction SilentlyContinue) { Say "  ✓ $n 已在跑（跳过）"; continue }
    Start-Process -FilePath $exe -WorkingDirectory $dir | Out-Null
    Say "  started $n"
    Start-Sleep -Seconds 8
}

# ── 5. 轮询六口 ─────────────────────────────────────────────────────
Say "`n==== [5] 等端口 ====" Cyan
$want = @{ 44405 = 'ConnectServer'; 55901 = 'GameServer'; 55960 = 'DataServer'
           55970 = 'JoinServer';    55980 = 'ChatServer'; 55981 = 'EXDataServer' }
$ok = @()
for ($i = 1; $i -le 24; $i++) {
    Start-Sleep -Seconds 5
    $ok = @($want.Keys | Where-Object {
        @(Get-NetTCPConnection -LocalPort $_ -State Listen -ErrorAction SilentlyContinue).Count -gt 0 })
    Say ("  t={0,3}s  {1}/6 : {2}" -f ($i*5), $ok.Count, (($ok | Sort-Object) -join ','))
    if ($ok.Count -eq 6) { break }
}
if ($ok.Count -ne 6) { Say "⛔ 六服未全起（$($ok.Count)/6）—— 看各服 LOG\ 当日 txt" Red; exit 5 }
Say "  ✓ 六服 6/6 LISTEN" Green

# ── 6. （可选）采集代理 ─────────────────────────────────────────────
if ($WithProxy) {
    Say "`n==== [6] 采集代理（$ProxyPort → 55901）====" Cyan
    $repo = Split-Path (Split-Path $Root) -Parent   # 仅用于日志路径回退
    $repo = 'E:\MU单机\S20S21服务端逆向'
    $out  = Join-Path $repo ("S21-GameServer\docs\live_capture_{0}.json" -f (Get-Date -Format 'yyyy-MM-dd_HHmmss'))
    $plog = Join-Path $repo '.ida-mcp\dyn\_proxy_last.log'
    $hold = Get-NetTCPConnection -LocalPort $ProxyPort -State Listen -ErrorAction SilentlyContinue
    if ($hold) { Say "  ⚠ $ProxyPort 被 PID $($hold[0].OwningProcess) 占着 ⇒ 跳过代理" Yellow }
    else {
        Start-Process -FilePath 'python' -WindowStyle Minimized -WorkingDirectory $repo -ArgumentList @(
            (Join-Path $repo 'S21-GameServer\tools\gs_wire_proxy.py'),
            '--listen', "127.0.0.1:$ProxyPort", '--upstream', '127.0.0.1:55901', '--out', $out) `
            -RedirectStandardOutput $plog | Out-Null
        Start-Sleep -Seconds 4
        if (Test-NetConnection -ComputerName 127.0.0.1 -Port $ProxyPort -InformationLevel Quiet -WarningAction SilentlyContinue) {
            Say "  ✓ 代理在 $ProxyPort 监听，落盘 $out" Green
            foreach ($a in @('192.168.200.100', '192.168.0.100')) {
                & netsh interface portproxy add v4tov4 listenaddress=$a listenport=55901 `
                    connectaddress=127.0.0.1 connectport=$ProxyPort | Out-Null
                Say "    portproxy $a`:55901 → 127.0.0.1:$ProxyPort"
            }
        } else { Say "  ⚠ 代理未起（看 $plog）" Yellow }
    }
} else {
    Say "`n==== [6] 采集代理：未挂（默认）====" Cyan
    Say "  直连拓扑：客户端 → 192.168.200.100:55901 → 0.0.0.0:55901（原版 GS 全覆盖本机 IP）"
    Say "  想采集再加 -WithProxy。"
}

# ── 7. 终检 ────────────────────────────────────────────────────────
Say "`n==== [7] 终检 ====" Cyan
$mu = 'E:\MU单机\工具\MU配置工具\WPF\MUConfigTool\Cli\bin\Release\net8.0-windows\win-x86\mu.exe'
if (Test-Path -LiteralPath $mu) {
    $j = & $mu server health --root $Root 2>&1 | Out-String
    if ($j -match '"healthy_count":(\d+)') { Say "  mu server health: healthy_count = $($Matches[1])/6" Green }
    else { Say "  mu server health 输出异常" Yellow }
}
foreach ($pt in ($want.Keys | Sort-Object)) {
    $l = @(Get-NetTCPConnection -LocalPort $pt -State Listen -ErrorAction SilentlyContinue)
    Say ("  {0,-6} {1,-14} LISTEN={2}" -f $pt, $want[$pt], $l.Count)
}
Say "`n✅ 起栈完成。启动客户端：`1 - StartGame.exe`（或 mu client launch）" Green
Say "   收尾用：.\L6_down.ps1" Gray
