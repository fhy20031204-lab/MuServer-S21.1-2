param(
    [string]$Repository = (Join-Path $PSScriptRoot '../..'),
    [string]$DotNet = 'C:\Users\apple\.dotnet\dotnet.exe',
    [string]$SqlConfig = ''
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repairRoot = (Resolve-Path -LiteralPath $Repository).Path
$repairOutput = Join-Path $repairRoot 'build/exds-repair37'
New-Item -ItemType Directory -Path $repairOutput -Force | Out-Null
$repairResults = [System.Collections.Generic.List[object]]::new()

function Invoke-RepairStage([string]$Name, [string[]]$Arguments, [int]$ExpectedExit = 0) {
    Write-Host "RUN $Name"
    $repairLog = Join-Path $repairOutput ($Name + '.log')
    # Stages that EXPECT failure (missing-config) legitimately write to stderr; under
    # $ErrorActionPreference='Stop' PowerShell turns those stderr records into terminating
    # errors before the exit-code check below can judge them. Loosen EAP around the native
    # invocation only - the stage verdict stays exit-code based.
    $previousEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $DotNet @Arguments *> $repairLog
    }
    finally {
        $ErrorActionPreference = $previousEap
    }
    $repairExit = $LASTEXITCODE
    $repairResults.Add([pscustomobject]@{ name=$Name; exitCode=$repairExit; expectedExit=$ExpectedExit; passed=($repairExit -eq $ExpectedExit); log=$repairLog })
    if ($repairExit -ne $ExpectedExit) {
        Get-Content -LiteralPath $repairLog -Tail 18 | Write-Host
        throw "$Name failed (exit=$repairExit, expected=$ExpectedExit)"
    }
    Write-Host "PASS $Name"
}

Push-Location -LiteralPath $repairRoot
try {
    Invoke-RepairStage 'protocol-build' @('build','Common/Protocol/tests/MuServer.Protocol.Tests.csproj','-c','Release','-p:BaseOutputPath=binx/','--nologo')
    Invoke-RepairStage 'protocol-test' @('Common/Protocol/tests/binx/Release/net8.0/MuServer.Protocol.Tests.dll')
    Invoke-RepairStage 'cross-build' @('build','Common/CrossServer.Tests/MuServer.CrossServer.Tests.csproj','-c','Release','-p:BaseOutputPath=binx/','--nologo')
    # The two server binaries below are consumed straight out of binx/; build them here so a
    # clean clone passes instead of silently assuming an earlier round left them on disk.
    Invoke-RepairStage 'exds-build' @('build','S21-EXDataServer/src/MuServer.EXDataServer.csproj','-c','Release','-p:BaseOutputPath=binx/','--nologo')
    Invoke-RepairStage 'gs-build' @('build','S21-GameServer/src/MuServer.GameServer.csproj','-c','Release','-p:BaseOutputPath=binx/','--nologo')
    $repairExds = 'S21-EXDataServer/src/binx/Release/net8.0/EXDataServer.Rewrite.dll'
    $repairGs = 'S21-GameServer/src/binx/Release/net8.0/GameServer.Rewrite.dll'
    Invoke-RepairStage 'exds-self' @($repairExds,'--self-test')
    Invoke-RepairStage 'exds-integration' @($repairExds,'--integration-test')
    Invoke-RepairStage 'gs-self' @($repairGs,'--self-test')
    Invoke-RepairStage 'gs-exds-link' @($repairGs,'--exds-link-test')
    Invoke-RepairStage 'gs-personal-shop' @($repairGs,'--personal-shop-test')
    Invoke-RepairStage 'gs-golden' @($repairGs,'--golden-test')
    Invoke-RepairStage 'cross-exds35' @('Common/CrossServer.Tests/binx/Release/net8.0/MuServer.CrossServer.Tests.dll','--exds35',(Join-Path $repairOutput 'cross'))
    $missingConfig = Join-Path $repairOutput ('missing-' + [guid]::NewGuid().ToString('N') + '.ini')
    Invoke-RepairStage 'missing-config' @($repairExds,'--config',$missingConfig,'--run-for-ms','50') 1
    Invoke-RepairStage 'explicit-capture' @($repairExds,'--config',$missingConfig,'--capture-only','1','--port','0','--run-for-ms','50')
    if ($SqlConfig) {
        Invoke-RepairStage 'sql37-build' @('build','S21-EXDataServer/tools/LiveSql37/LiveSql37.csproj','-c','Release','-p:BaseOutputPath=binx/','--nologo')
        Invoke-RepairStage 'sql37' @('S21-EXDataServer/tools/LiveSql37/binx/Release/net8.0/MuServer.CrossServer.Tests.dll',$repairRoot,(Resolve-Path -LiteralPath $SqlConfig).Path)
        Invoke-RepairStage 'sql37-crash' @('S21-EXDataServer/tools/LiveSql37/binx/Release/net8.0/MuServer.CrossServer.Tests.dll',$repairRoot,(Resolve-Path -LiteralPath $SqlConfig).Path,'--crash-replay')
    }
    Write-Host 'REPAIR37 VERIFICATION PASSED'
}
finally {
    ConvertTo-Json -InputObject @($repairResults.ToArray()) -Depth 5 | Set-Content -LiteralPath (Join-Path $repairOutput 'verification.json') -Encoding utf8
    Pop-Location
}
