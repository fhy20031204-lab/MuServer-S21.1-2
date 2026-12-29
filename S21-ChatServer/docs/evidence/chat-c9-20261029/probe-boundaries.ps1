param([string]$BinaryRoot = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
$auditRoot = $PSScriptRoot
$results = @()
foreach ($case in @(
    @{ Name='gate-minus1'; Gate=-1; Port=0; Args=@() },
    @{ Name='gate-zero'; Gate=0; Port=0; Args=@() },
    @{ Name='gate-one'; Gate=1; Port=0; Args=@() },
    @{ Name='gate-two'; Gate=2; Port=0; Args=@() },
    @{ Name='ini-port70000'; Gate=1; Port=70000; Args=@() },
    @{ Name='cli-port-invalid'; Gate=1; Port=0; Args=@('--port','abc') }
)) {
    $caseRoot = Join-Path $auditRoot $case.Name
    New-Item -ItemType Directory -Force -Path $caseRoot | Out-Null
    Get-ChildItem -LiteralPath $binaryRoot -File | Copy-Item -Destination $caseRoot
    $iniPath = Join-Path $caseRoot 'ChatServer.ini'
    @"
[ChatServerInfo]
ChatServerPortTCP=$($case.Port)
ControlIPActive=$($case.Gate)
EnableUpstreamConnections=0
"@ | Set-Content -LiteralPath $iniPath -Encoding utf8
    $exePath = Join-Path $caseRoot 'ChatServer.Rewrite.exe'
    $caseArgs = @('--config',$iniPath,'--run-for-ms','250') + $case.Args
    & $exePath @caseArgs *> (Join-Path $caseRoot 'process.log')
    $caseExit = $LASTEXITCODE
    $statusPath = Join-Path $caseRoot 'runtime/status.json'
    $status = if (Test-Path -LiteralPath $statusPath) { Get-Content -LiteralPath $statusPath -Raw | ConvertFrom-Json } else { $null }
    $results += [pscustomobject]@{
        name=$case.Name; iniGate=$case.Gate; iniPort=$case.Port
        exitCode=$caseExit; state=$status.state
        effectiveControlIpActive=$status.controlIpActive; error=$status.error
    }
}
$results | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $auditRoot 'boundaries.json') -Encoding utf8
$results | Format-Table -AutoSize
