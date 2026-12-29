param([string]$BinaryRoot = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
$results = @()
foreach ($gate in @(0,1,2,-1)) {
    $caseRoot = Join-Path $PSScriptRoot "tcp-gate-$gate"
    New-Item -ItemType Directory -Force -Path $caseRoot | Out-Null
    Get-ChildItem -LiteralPath $BinaryRoot -File | Copy-Item -Destination $caseRoot
    $upstream = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $upstream.Start()
    $upstreamPort = $upstream.LocalEndpoint.Port
    @"
[ChatServerInfo]
ChatServerPortTCP=0
ControlIPActive=$gate
DataServerAddress=127.0.0.1
DataServerPort=$upstreamPort
JoinServerAddress=127.0.0.1
JoinServerPort=1
"@ | Set-Content (Join-Path $caseRoot 'ChatServer.ini') -Encoding utf8
    $process = Start-Process -FilePath (Join-Path $caseRoot 'ChatServer.Rewrite.exe') -ArgumentList '--run-for-ms 4000' -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $caseRoot 'stdout.log') -RedirectStandardError (Join-Path $caseRoot 'stderr.log')
    $peer = $null
    $client = $null
    try {
        $accept = $upstream.AcceptTcpClientAsync()
        if (-not $accept.Wait(2500)) { throw 'upstream connection timeout' }
        $peer = $accept.Result
        $auth = [byte[]]::new(35)
        $auth[0]=0xC1; $auth[1]=35; $auth[2]=0x50
        [Text.Encoding]::ASCII.GetBytes('127.0.0.1').CopyTo($auth,3)
        [Text.Encoding]::ASCII.GetBytes('GS').CopyTo($auth,19)
        $peer.GetStream().Write($auth,0,$auth.Length)
        Start-Sleep -Milliseconds 250
        $statusPath = Join-Path $caseRoot 'runtime/status.json'
        $before = Get-Content $statusPath -Raw | ConvertFrom-Json
        $client = [Net.Sockets.TcpClient]::new()
        $client.Connect('127.0.0.1',[int]$before.port)
        Start-Sleep -Milliseconds 600
        $after = Get-Content $statusPath -Raw | ConvertFrom-Json
        $results += [pscustomobject]@{ iniGate=$gate; allowedIpCount=$after.allowedIpCount; acceptedClients=$after.clients; effectiveGate=$after.controlIpActive }
    } finally {
        if ($client) { $client.Dispose() }
        if ($peer) { $peer.Dispose() }
        $upstream.Stop()
        $process.WaitForExit()
    }
}
$results | ConvertTo-Json | Set-Content (Join-Path $PSScriptRoot 'gate-tcp.json') -Encoding utf8
$results | Format-Table
