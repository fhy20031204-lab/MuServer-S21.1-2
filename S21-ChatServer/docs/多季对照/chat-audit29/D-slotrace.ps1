# 裁决 ③-1：槽位「分配/登记」是否真能重号
# 做法：ControlIPActive=0 下并发开 N 条 loopback 连接，解析 LOG 里 AddClient 的 id 是否重复
$ErrorActionPreference = 'Stop'
$root = "E:\MU单机\S20S21服务端逆向"
$bin  = Join-Path $root "S21-ChatServer\src\bin\Release\net8.0\win-x64"
$dir  = Join-Path $root "S21-ChatServer\docs\多季对照\chat-audit29\D-slotrace"
$port = 60991
$conns = 96

if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
New-Item -ItemType Directory -Path $dir | Out-Null
Copy-Item (Join-Path $bin "ChatServer.Rewrite.exe") $dir
Copy-Item (Join-Path $bin "ChatServer.Rewrite.dll") $dir
Copy-Item (Join-Path $bin "ChatServer.Rewrite.deps.json") $dir
Copy-Item (Join-Path $bin "ChatServer.Rewrite.runtimeconfig.json") $dir
Copy-Item (Join-Path $bin "MuServer.Protocol.dll") $dir

@"
[ChatServerInfo]
ControlIPActive = 0
ChatServerPortTCP = $port
ChatServerPort = 60906
DataServerAddress = 127.0.0.1
DataServerPort = 60981
JoinServerAddress = 127.0.0.1
JoinServerPort = 60970
MaxPacketPerSecond = 200
CaptureOnly = 0
EnableUpstreamConnections = 0
EnablePacketLog = 0
"@ | Set-Content -Path (Join-Path $dir "ChatServer.ini") -Encoding ASCII

$proc = Start-Process -FilePath (Join-Path $dir "ChatServer.Rewrite.exe") `
    -WorkingDirectory $dir -ArgumentList '--run-for-ms','12000' -PassThru -WindowStyle Hidden
Start-Sleep -Milliseconds 1200

$clients = New-Object System.Collections.ArrayList
$tasks = 1..$conns | ForEach-Object {
    $t = [System.Net.Sockets.TcpClient]::new()
    [void]$clients.Add($t)
    $t.ConnectAsync('127.0.0.1', $port)
}
# 同时发起：ConnectAsync 已在同一批次发出，这里等全部完成
[System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks, 5000) | Out-Null
Start-Sleep -Milliseconds 800
foreach ($c in $clients) { try { $c.Close() } catch {} }
Start-Sleep -Milliseconds 1500
try { $proc | Wait-Process -Timeout 15 } catch { try { $proc.Kill() } catch {} }

$log = Get-ChildItem (Join-Path $dir "LOG") -Filter *.txt | Select-Object -First 1
$lines = Get-Content $log.FullName
$added = $lines | Select-String -Pattern '\[ObjectManager\]\[(\d+)\] AddClient' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value }
$deleted = $lines | Select-String -Pattern '\[ObjectManager\]\[(\d+)\] DelClient' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value }
$dup = $added | Group-Object | Where-Object { $_.Count -gt 1 }
"connections_attempted = $conns"
"AddClient lines       = $($added.Count)"
"distinct client ids   = $(($added | Sort-Object -Unique).Count)"
"duplicate ids         = $(if ($dup) { ($dup | ForEach-Object { "$($_.Name)x$($_.Count)" }) -join ',' } else { 'NONE' })"
"DelClient lines       = $($deleted.Count)"
"max id                = $(($added | Measure-Object -Maximum).Maximum)"
"status.json           = $((Get-Content (Join-Path $dir 'runtime\status.json') -Raw) -replace "`r?`n",' ')"
