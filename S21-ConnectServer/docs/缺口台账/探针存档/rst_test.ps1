param([int]$Rounds = 400)
$ErrorActionPreference = "Continue"
$LiveDir = "E:\MU单机\S20S21服务端逆向\_功能对面照\build\cs-recheck2\live4"
$LiveDir = "E:\MU单机\S20S21服务端逆向\_功能面对照\build\cs-recheck2\live4"
$src = "E:\MU单机\S20S21服务端逆向\S21-ConnectServer\src\bin\Release\net8.0\win-x64"
if (Test-Path $LiveDir) { Remove-Item -Recurse -Force $LiveDir }
New-Item -ItemType Directory -Path $LiveDir | Out-Null
Copy-Item -Path (Join-Path $src "*") -Destination $LiveDir -Recurse -Force
Remove-Item -Recurse -Force (Join-Path $LiveDir "LOG"),(Join-Path $LiveDir "PACKET_LOG"),(Join-Path $LiveDir "runtime") -ErrorAction SilentlyContinue

$p = Start-Process dotnet -ArgumentList @("ConnectServer.Rewrite.dll","--run-for-ms","20000","--port","44481","--udp-port","55601") -WorkingDirectory $LiveDir -PassThru -RedirectStandardOutput (Join-Path $LiveDir "out.txt") -RedirectStandardError (Join-Path $LiveDir "err.txt")
Start-Sleep -Milliseconds 900
Write-Host ("server alive before storm = " + (-not $p.HasExited))

$rst = 0
for ($i = 0; $i -lt $Rounds; $i++) {
    try {
        $c = [System.Net.Sockets.TcpClient]::new()
        $c.LingerState = [System.Net.Sockets.LingerOption]::new($true, 0)   # RST on close
        $c.Connect("127.0.0.1", 44481)
        $c.Dispose()   # immediate RST, server has not necessarily accepted yet
        $rst++
    } catch { }
}
Write-Host ("rst connections attempted = " + $rst)
Start-Sleep -Milliseconds 800
Write-Host ("server alive after storm = " + (-not $p.HasExited))
if ($p.HasExited) { Write-Host ("exit code = " + $p.ExitCode) } else { Write-Host "still running; waiting for --run-for-ms" }
$p.WaitForExit(30000) | Out-Null
Write-Host ("final exit code = " + $p.ExitCode)
Write-Host "--- stdout tail ---"; Get-Content (Join-Path $LiveDir "out.txt") -Encoding utf8 | Select-Object -Last 12
