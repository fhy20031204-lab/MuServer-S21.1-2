param([int]$Clients = 3)
$ErrorActionPreference = "Continue"
$LiveDir = "E:\MU单机\S20S21服务端逆向\_功能面对照\build\cs-recheck2\live3"
$src = "E:\MU单机\S20S21服务端逆向\S21-ConnectServer\src\bin\Release\net8.0\win-x64"
if (Test-Path $LiveDir) { Remove-Item -Recurse -Force $LiveDir }
New-Item -ItemType Directory -Path $LiveDir | Out-Null
Copy-Item -Path (Join-Path $src "*") -Destination $LiveDir -Recurse -Force
Remove-Item -Recurse -Force (Join-Path $LiveDir "LOG"),(Join-Path $LiveDir "PACKET_LOG"),(Join-Path $LiveDir "runtime") -ErrorAction SilentlyContinue

$p = Start-Process dotnet -ArgumentList @("ConnectServer.Rewrite.dll","--run-for-ms","6000","--port","44471","--udp-port","55591") -WorkingDirectory $LiveDir -PassThru -RedirectStandardOutput (Join-Path $LiveDir "out.txt") -RedirectStandardError (Join-Path $LiveDir "err.txt")
Start-Sleep -Milliseconds 900
$clis = @()
for ($i = 0; $i -lt $Clients; $i++) {
    try {
        $c = [System.Net.Sockets.TcpClient]::new()
        $c.Connect("127.0.0.1", 44471)
        $ns = $c.GetStream(); $buf = New-Object byte[] 8; $ns.ReadTimeout = 3000
        $null = $ns.Read($buf, 0, 8)
        $clis += $c
    } catch { Write-Host "client $i error: $($_.Exception.Message)" }
}
Write-Host ("clients connected = " + $clis.Count)
Start-Sleep -Milliseconds 1500
# ask for the F4 06 list on every client so the sessions are mid-flight at shutdown
foreach ($c in $clis) {
    try { $c.GetStream().Write([byte[]]@(0xC1,0x04,0xF4,0x06), 0, 4) } catch {}
}
Start-Sleep -Milliseconds 600
$p.WaitForExit(25000) | Out-Null
Write-Host ("exit code = " + $p.ExitCode)
foreach ($c in $clis) { $c.Dispose() }
Write-Host "--- stdout ---"; Get-Content (Join-Path $LiveDir "out.txt") -Encoding utf8 | Select-Object -Last 30
Write-Host "--- LOG ---"; Get-ChildItem (Join-Path $LiveDir "LOG") -File -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Encoding utf8 }
