param(
    [string]$LiveDir = "E:\MU单机\S20S21服务端逆向\_功能面对照\build\cs-recheck2\live2"
)
$ErrorActionPreference = "Continue"
$src = "E:\MU单机\S20S21服务端逆向\S21-ConnectServer\src\bin\Release\net8.0\win-x64"

if (Test-Path $LiveDir) { Remove-Item -Recurse -Force $LiveDir }
New-Item -ItemType Directory -Path $LiveDir | Out-Null
Copy-Item -Path (Join-Path $src "*") -Destination $LiveDir -Recurse -Force
Remove-Item -Recurse -Force (Join-Path $LiveDir "LOG"),(Join-Path $LiveDir "PACKET_LOG"),(Join-Path $LiveDir "runtime") -ErrorAction SilentlyContinue

$p = Start-Process dotnet -ArgumentList @("ConnectServer.Rewrite.dll","--run-for-ms","7000","--port","44461","--udp-port","55581") -WorkingDirectory $LiveDir -PassThru -RedirectStandardOutput (Join-Path $LiveDir "out.txt") -RedirectStandardError (Join-Path $LiveDir "err.txt")
Start-Sleep -Milliseconds 1200

# --- JS heartbeat first (8 bytes, C1 02 ...) so the list has a chance to be gated ---
$u = [System.Net.Sockets.UdpClient]::new()
$ep = [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 55581)
$js = [byte[]]@(0xC1,0x08,0x02, 0x00, 100,0x00,0x00,0x00)
$u.Send($js, $js.Length, $ep) | Out-Null

# --- GS heartbeat: full 16 bytes, code 20 (in ServerList.dat), load 7 ---
$gs = [byte[]]::new(16)
$gs[0]=0xC1; $gs[1]=0x10; $gs[2]=0x01; $gs[3]=0x00; $gs[4]=20; $gs[5]=0; $gs[6]=7
$gs[8]=1; $gs[9]=0; $gs[10]=2; $gs[11]=0; $gs[12]=3; $gs[13]=0; $gs[14]=4; $gs[15]=0
$u.Send($gs, $gs.Length, $ep) | Out-Null
Start-Sleep -Milliseconds 300

# --- SHORT GS heartbeat: 8 bytes, head 0x01, code 21 at offset 4 ---
$short = [byte[]]@(0xC1,0x08,0x01, 0x00, 21,0x00,9, 0x00)
$u.Send($short, $short.Length, $ep) | Out-Null
Start-Sleep -Milliseconds 300

# --- C1 with only 3 bytes (head 0x01) ---
$tiny = [byte[]]@(0xC1,0x03,0x01)
$u.Send($tiny, $tiny.Length, $ep) | Out-Null
Start-Sleep -Milliseconds 300

# --- 2-byte datagram ---
$two = [byte[]]@(0xC1,0x03)
$u.Send($two, $two.Length, $ep) | Out-Null
Start-Sleep -Milliseconds 300

# --- C2 GS heartbeat 16 B (D-12a path) head 01 code 19 ---
$c2 = [byte[]]::new(16)
$c2[0]=0xC2; $c2[1]=0x00; $c2[2]=0x10; $c2[3]=0x01; $c2[4]=19; $c2[5]=0; $c2[6]=5
$u.Send($c2, $c2.Length, $ep) | Out-Null
Start-Sleep -Milliseconds 400

$u.Dispose()
$p.WaitForExit(20000) | Out-Null
Write-Host ("exit code = " + $p.ExitCode)
Write-Host "--- stdout ---"; Get-Content (Join-Path $LiveDir "out.txt") -Encoding utf8 | Select-Object -Last 30
Write-Host "--- PACKET_LOG ---"
Get-ChildItem (Join-Path $LiveDir "PACKET_LOG") -File -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Encoding utf8 }
Write-Host "--- LOG ---"
Get-ChildItem (Join-Path $LiveDir "LOG") -File -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Encoding utf8 }
