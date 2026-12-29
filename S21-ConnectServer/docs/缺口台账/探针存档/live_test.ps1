param(
    [string]$LiveDir = "E:\MU单机\S20S21服务端逆向\_功能面对照\build\cs-recheck2\live"
)
$ErrorActionPreference = "Continue"
$src = "E:\MU单机\S20S21服务端逆向\S21-ConnectServer\src\bin\Release\net8.0\win-x64"

function Reset-Live {
    if (Test-Path $LiveDir) { Remove-Item -Recurse -Force $LiveDir }
    New-Item -ItemType Directory -Path $LiveDir | Out-Null
    Copy-Item -Path (Join-Path $src "*") -Destination $LiveDir -Recurse -Force
    Remove-Item -Recurse -Force (Join-Path $LiveDir "LOG"),(Join-Path $LiveDir "PACKET_LOG"),(Join-Path $LiveDir "runtime") -ErrorAction SilentlyContinue
}

function Show-Log([string]$dir) {
    $logDir = Join-Path $dir "LOG"
    if (Test-Path $logDir) {
        Get-ChildItem $logDir -File | ForEach-Object {
            Write-Host "=== $($_.FullName) ==="
            Get-Content $_.FullName -Encoding utf8 | Select-Object -Last 25
        }
    } else { Write-Host "(no LOG dir)" }
}

Write-Host "################ TEST 1: graceful stop with a live client ################"
Reset-Live
$p1 = Start-Process dotnet -ArgumentList @("ConnectServer.Rewrite.dll","--run-for-ms","5000","--port","44451","--udp-port","55571") -WorkingDirectory $LiveDir -PassThru -RedirectStandardOutput (Join-Path $LiveDir "out1.txt") -RedirectStandardError (Join-Path $LiveDir "err1.txt")
Start-Sleep -Milliseconds 900
$cli = $null
try {
    $cli = [System.Net.Sockets.TcpClient]::new()
    $cli.Connect("127.0.0.1", 44451)
    Write-Host "client connected: $($cli.Connected)"
    $ns = $cli.GetStream()
    $buf = New-Object byte[] 16
    $ns.ReadTimeout = 4000
    $n = $ns.Read($buf, 0, 16)
    Write-Host ("greeting bytes: " + (($buf[0..([Math]::Max(0,$n-1))] | ForEach-Object { $_.ToString('X2') }) -join ' '))
} catch { Write-Host "client error: $($_.Exception.Message)" }
$p1.WaitForExit(20000) | Out-Null
Write-Host ("TEST1 exit code = " + $p1.ExitCode)
if ($cli) { $cli.Dispose() }
Start-Sleep -Milliseconds 300
Write-Host "--- stdout ---"; Get-Content (Join-Path $LiveDir "out1.txt") -ErrorAction SilentlyContinue | Select-Object -Last 20
Write-Host "--- stderr ---"; Get-Content (Join-Path $LiveDir "err1.txt") -ErrorAction SilentlyContinue | Select-Object -Last 20
Show-Log $LiveDir

Write-Host ""
Write-Host "################ TEST 2: UDP port already bound ################"
Reset-Live
$dummy = $null
try {
    $dummy = [System.Net.Sockets.UdpClient]::new(55571)
    Write-Host "dummy UDP 55571 bound = True"
} catch { Write-Host "dummy bind failed: $($_.Exception.Message)" }
$p2 = Start-Process dotnet -ArgumentList @("ConnectServer.Rewrite.dll","--run-for-ms","3000","--port","44452","--udp-port","55571") -WorkingDirectory $LiveDir -PassThru -RedirectStandardOutput (Join-Path $LiveDir "out2.txt") -RedirectStandardError (Join-Path $LiveDir "err2.txt")
$exited = $p2.WaitForExit(15000)
Write-Host ("TEST2 exited within 15s = " + $exited + " ; exit code = " + $p2.ExitCode)
if (-not $exited) { $p2.Kill() }
if ($dummy) { $dummy.Dispose() }
Write-Host "--- stdout ---"; Get-Content (Join-Path $LiveDir "out2.txt") -ErrorAction SilentlyContinue | Select-Object -Last 20
Write-Host "--- stderr ---"; Get-Content (Join-Path $LiveDir "err2.txt") -ErrorAction SilentlyContinue | Select-Object -Last 20
Show-Log $LiveDir
