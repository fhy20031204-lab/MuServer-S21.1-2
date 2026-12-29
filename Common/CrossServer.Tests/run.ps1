param([switch]$Integration)
$ErrorActionPreference = 'Continue'
$taskRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$logRoot = Join-Path $taskRoot 'build/xsv-final'
New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
Push-Location -LiteralPath $taskRoot
try {
    & dotnet build Common/CrossServer.Tests/MuServer.CrossServer.Tests.csproj -c Release --nologo *> (Join-Path $logRoot 'build.log')
    if ($LASTEXITCODE -ne 0) { Get-Content (Join-Path $logRoot 'build.log') -Tail 30; throw 'Cross-server build failed' }
    $cases = @(
        @{ Name='cross'; Dll='Common/CrossServer.Tests/bin/Release/net8.0/MuServer.CrossServer.Tests.dll'; Args=@((Join-Path $logRoot 'evidence')) },
        @{ Name='gs-self'; Dll='S21-GameServer/src/bin/Release/net8.0/GameServer.Rewrite.dll'; Args=@('--self-test') },
        @{ Name='ds-self'; Dll='S21-DataServer/src/bin/Release/net8.0/DataServer.Rewrite.dll'; Args=@('--self-test') },
        @{ Name='ex-self'; Dll='S21-EXDataServer/src/bin/Release/net8.0/EXDataServer.Rewrite.dll'; Args=@('--self-test') },
        @{ Name='cs-self'; Dll='S21-ConnectServer/src/bin/Release/net8.0/win-x64/ConnectServer.Rewrite.dll'; Args=@('--self-test') },
        @{ Name='js-self'; Dll='S21-JoinServer/src/bin/Release/net8.0/JoinServer.Rewrite.dll'; Args=@('--self-test') }
    )
    if ($Integration) {
        $cases += @(
            @{ Name='gs-regression'; Dll='S21-GameServer/src/bin/Release/net8.0/GameServer.Rewrite.dll'; Args=@('--cross-server-regression') },
            @{ Name='ex-integration'; Dll='S21-EXDataServer/src/bin/Release/net8.0/EXDataServer.Rewrite.dll'; Args=@('--integration-test') },
            @{ Name='cs-integration'; Dll='S21-ConnectServer/src/bin/Release/net8.0/win-x64/ConnectServer.Rewrite.dll'; Args=@('--integration-test') },
            @{ Name='js-integration'; Dll='S21-JoinServer/src/bin/Release/net8.0/JoinServer.Rewrite.dll'; Args=@('--integration-test') }
        )
    }
    foreach ($case in $cases) {
        $caseArgs = $case.Args
        & dotnet $case.Dll @caseArgs *> (Join-Path $logRoot ($case.Name + '.log'))
        if ($LASTEXITCODE -ne 0) {
            Get-Content (Join-Path $logRoot ($case.Name + '.log')) -Tail 30
            throw ($case.Name + ' failed')
        }
        Write-Host ('PASS ' + $case.Name)
    }
    Write-Host ('Evidence: ' + $logRoot)
} finally { Pop-Location }
