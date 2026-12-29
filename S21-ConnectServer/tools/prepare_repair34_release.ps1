#requires -Version 7.0
[CmdletBinding()]
param(
    [switch] $Check,
    [string] $ReleaseSource,
    [string] $DeploymentJoinServerIni
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if ([string]::IsNullOrWhiteSpace($ReleaseSource)) {
    $ReleaseSource = Join-Path $repoRoot 'S21-ConnectServer\src\bin\Release\net8.0\win-x64'
}
if ([string]::IsNullOrWhiteSpace($DeploymentJoinServerIni)) {
    $deploymentRoot = Join-Path (Split-Path -Parent $repoRoot) 'S21\RewrittenServers'
    $DeploymentJoinServerIni = Join-Path $deploymentRoot 'JoinServer\JoinServer.ini'
}
$ReleaseSource = [IO.Path]::GetFullPath($ReleaseSource)
$DeploymentJoinServerIni = [IO.Path]::GetFullPath($DeploymentJoinServerIni)
$releaseRoot = Join-Path $repoRoot 'build\cs-repair34\release'
$csPackage = Join-Path $releaseRoot 'ConnectServer'
$jsSupport = Join-Path $releaseRoot 'JoinServer-support'
$manifestPath = Join-Path $releaseRoot 'SHA256SUMS.txt'
$jsSource = Join-Path $repoRoot 'S21-JoinServer\src'

$csFiles = @(
    'ConnectServer.Rewrite.exe',
    'ConnectServer.Rewrite.dll',
    'ConnectServer.Rewrite.pdb',
    'ConnectServer.Rewrite.deps.json',
    'ConnectServer.Rewrite.runtimeconfig.json',
    'MuServer.Protocol.dll',
    'MuServer.Protocol.pdb',
    'ConnectServer.ini',
    'ServerList.dat'
)
$jsSupportFiles = @('JoinServer.ini', 'AllowableIpList.txt', 'AllowConectionManagerList.txt')

function Get-IniValue {
    param([string] $Text, [string] $Key, [string] $Default)
    $pattern = '(?im)^\s*' + [regex]::Escape($Key) + '\s*=\s*([^;\r\n]*?)\s*(?:;[^\r\n]*)?$'
    $keyMatches = [regex]::Matches($Text, $pattern)
    if ($keyMatches.Count -gt 1) { throw "INI key '$Key' occurs more than once." }
    if ($keyMatches.Count -eq 0) { return $Default }
    return $keyMatches[0].Groups[1].Value.Trim()
}

function Set-JoinServerPort {
    param([string] $Text, [int] $Port)
    $pattern = '(?im)^(?<prefix>\s*JoinServerPort\s*=\s*)\d+(?<suffix>\s*(?:;[^\r\n]*)?)$'
    $portMatch = [regex]::Match($Text, $pattern)
    $count = [regex]::Matches($Text, $pattern).Count
    if ($count -ne 1) {
        throw "Expected exactly one JoinServerPort setting, found $count."
    }
    $replacement = $portMatch.Groups['prefix'].Value + $Port + $portMatch.Groups['suffix'].Value
    return $Text.Substring(0, $portMatch.Index) + $replacement + $Text.Substring($portMatch.Index + $portMatch.Length)
}

function Get-CandidateFiles {
    param([string] $Root)
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) { return @() }
    return @(Get-ChildItem -LiteralPath $Root -File -Recurse | Sort-Object FullName)
}

function Get-FileHashHex {
    param([string] $Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-NoRuntimeFolders {
    param([string] $Root)
    foreach ($name in @('LOG', 'PACKET_LOG', 'runtime')) {
        $path = Join-Path $Root $name
        if (Test-Path -LiteralPath $path) { throw "Unexpected runtime/log folder in CS package: $path" }
    }
}

function Assert-TextContainsSourceLines {
    param([string] $CandidatePath, [string] $SourcePath)
    $candidateLines = @(Get-Content -LiteralPath $CandidatePath | ForEach-Object { $_.Trim() })
    $requiredLines = @(Get-Content -LiteralPath $SourcePath | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
    foreach ($line in $requiredLines) {
        if ($candidateLines -cnotcontains $line) {
            throw "Candidate list '$CandidatePath' dropped source entry '$line'."
        }
    }
}

function Get-ExpectedFiles {
    param([string] $Root)
    $items = [Collections.Generic.List[string]]::new()
    foreach ($name in $csFiles) { $items.Add((Join-Path $csPackage $name)) }
    foreach ($name in $jsSupportFiles) { $items.Add((Join-Path $jsSupport $name)) }
    return $items
}

function Test-ReleaseCandidate {
    if (-not (Test-Path -LiteralPath $ReleaseSource -PathType Container)) {
        throw "Verified Release source folder is missing: $ReleaseSource"
    }
    if (-not (Test-Path -LiteralPath $DeploymentJoinServerIni -PathType Leaf)) {
        throw "Deployment JoinServer.ini is missing: $DeploymentJoinServerIni"
    }
    if (-not (Test-Path -LiteralPath $csPackage -PathType Container)) {
        throw "CS candidate folder is missing: $csPackage"
    }
    if (-not (Test-Path -LiteralPath $jsSupport -PathType Container)) {
        throw "JS support folder is missing: $jsSupport"
    }
    Assert-NoRuntimeFolders -Root $csPackage

    $actualCsFiles = @(Get-ChildItem -LiteralPath $csPackage -File | ForEach-Object Name | Sort-Object)
    $expectedCsFiles = @($csFiles | Sort-Object)
    if (Compare-Object -ReferenceObject $expectedCsFiles -DifferenceObject $actualCsFiles) {
        throw 'CS candidate must contain exactly the nine allowlisted release files.'
    }
    $actualSupportFiles = @(Get-ChildItem -LiteralPath $jsSupport -File | ForEach-Object Name | Sort-Object)
    $expectedSupportFiles = @($jsSupportFiles | Sort-Object)
    if (Compare-Object -ReferenceObject $expectedSupportFiles -DifferenceObject $actualSupportFiles) {
        throw 'JS support folder must contain exactly JoinServer.ini and the two missing list candidates.'
    }

    foreach ($name in $csFiles) {
        $sourceFile = Join-Path $ReleaseSource $name
        $candidateFile = Join-Path $csPackage $name
        if (-not (Test-Path -LiteralPath $sourceFile -PathType Leaf)) { throw "Built CS Release file is missing: $sourceFile" }
        if ((Get-FileHashHex -Path $sourceFile) -ne (Get-FileHashHex -Path $candidateFile)) {
            throw "CS candidate differs from the selected already-built Release file: $name"
        }
    }

    $csIni = [IO.File]::ReadAllText((Join-Path $csPackage 'ConnectServer.ini'))
    $jsDeployed = [IO.File]::ReadAllText($DeploymentJoinServerIni)
    $jsCandidate = [IO.File]::ReadAllText((Join-Path $jsSupport 'JoinServer.ini'))
    $csJoinPortText = Get-IniValue -Text $csIni -Key 'JoinServerPort' -Default '55970'
    $csJoinPort = 0
    if (-not [int]::TryParse($csJoinPortText, [ref] $csJoinPort) -or $csJoinPort -lt 1 -or $csJoinPort -gt 65535) {
        throw "CS JoinServerPort is invalid: '$csJoinPortText'."
    }
    $jsUdpPortText = Get-IniValue -Text $jsCandidate -Key 'ConnectServerPortUDP' -Default '55557'
    $csUdpPortText = Get-IniValue -Text $csIni -Key 'ConnectServerPortUDP' -Default '55557'
    if ($jsUdpPortText -ne $csUdpPortText) {
        throw "CS ConnectServerPortUDP ($csUdpPortText) and JS ConnectServerPortUDP ($jsUdpPortText) differ."
    }
    if ((Get-IniValue -Text $jsCandidate -Key 'JoinServerPort' -Default '55970') -ne "$csJoinPort") {
        throw 'JS support JoinServerPort does not match CS JoinServerPort.'
    }
    $version = Get-IniValue -Text $csIni -Key 'Version' -Default ''
    if ($version -notmatch '^\d+\.\d+\.\d+$') {
        throw "CS Version must have exactly three numeric segments; found '$version'."
    }
    if ((Get-IniValue -Text $csIni -Key 'MaximumPacketSize' -Default '2048') -ne '2048') {
        throw 'CS MaximumPacketSize must remain 2048 for this release candidate.'
    }
    $expectedJs = Set-JoinServerPort -Text $jsDeployed -Port $csJoinPort
    if ($jsCandidate -cne $expectedJs) {
        throw 'JS support JoinServer.ini must match the current deployed config except for JoinServerPort.'
    }

    Assert-TextContainsSourceLines -CandidatePath (Join-Path $jsSupport 'AllowableIpList.txt') -SourcePath (Join-Path $jsSource 'AllowableIpList.txt')
    $allowListText = [IO.File]::ReadAllText((Join-Path $jsSupport 'AllowableIpList.txt'))
    if ($allowListText -notmatch '(?m)^\s*"127\.0\.0\.1"\s*$') {
        throw 'AllowableIpList candidate must include the CS loopback address 127.0.0.1.'
    }
    Assert-TextContainsSourceLines -CandidatePath (Join-Path $jsSupport 'AllowConectionManagerList.txt') -SourcePath (Join-Path $jsSource 'AllowConectionManagerList.txt')

    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "SHA256 manifest is missing: $manifestPath" }
    $manifestLines = @(Get-Content -LiteralPath $manifestPath | Where-Object { $_.Trim().Length -gt 0 })
    $candidateFiles = @(Get-CandidateFiles -Root $releaseRoot | Where-Object { $_.FullName -ne $manifestPath })
    $expectedFiles = @(Get-ExpectedFiles -Root $releaseRoot | ForEach-Object { [IO.Path]::GetFullPath($_) } | Sort-Object)
    $actualFiles = @($candidateFiles | ForEach-Object { [IO.Path]::GetFullPath($_.FullName) } | Sort-Object)
    if (Compare-Object -ReferenceObject $expectedFiles -DifferenceObject $actualFiles) {
        throw 'Release candidate contains missing or unexpected files.'
    }
    if ($manifestLines.Count -ne $candidateFiles.Count) { throw 'SHA256 manifest entry count does not match candidate files.' }
    foreach ($line in $manifestLines) {
        if ($line -notmatch '^([0-9a-fA-F]{64})\s+\*?(.+)$') { throw "Invalid SHA256 manifest line: $line" }
        $expectedHash = $Matches[1].ToLowerInvariant()
        $relative = $Matches[2]
        $path = [IO.Path]::GetFullPath((Join-Path $releaseRoot $relative))
        if (-not $path.StartsWith($releaseRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Manifest path escapes release root: $relative"
        }
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Manifest file is missing: $relative" }
        if ((Get-FileHashHex -Path $path) -ne $expectedHash) { throw "SHA256 mismatch: $relative" }
    }
    Write-Output "CHECK PASSED: $($candidateFiles.Count) candidate files match the manifest; CS logs/runtime are absent."
}

if ($Check) {
    Test-ReleaseCandidate
    return
}

if (-not (Test-Path -LiteralPath $ReleaseSource -PathType Container)) {
    throw "Already-built CS Release source folder is missing: $ReleaseSource. This script never builds."
}
if (-not (Test-Path -LiteralPath $DeploymentJoinServerIni -PathType Leaf)) {
    throw "Current deployment JS config is missing: $DeploymentJoinServerIni. Use -DeploymentJoinServerIni to select it."
}
foreach ($name in $csFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $ReleaseSource $name) -PathType Leaf)) {
        throw "Required built CS Release file is missing: $(Join-Path $ReleaseSource $name)"
    }
}
foreach ($name in $jsSupportFiles | Where-Object { $_ -ne 'JoinServer.ini' }) {
    if (-not (Test-Path -LiteralPath (Join-Path $jsSource $name) -PathType Leaf)) {
        throw "Source JS list candidate is missing: $(Join-Path $jsSource $name)"
    }
}

[void][IO.Directory]::CreateDirectory($csPackage)
[void][IO.Directory]::CreateDirectory($jsSupport)
Assert-NoRuntimeFolders -Root $csPackage
$existingCsFiles = @(Get-ChildItem -LiteralPath $csPackage -File | ForEach-Object Name)
if ($existingCsFiles | Where-Object { $_ -notin $csFiles }) {
    throw 'CS candidate contains extra files; inspect them before preparing a clean nine-file package.'
}

foreach ($name in $csFiles) {
    Copy-Item -LiteralPath (Join-Path $ReleaseSource $name) -Destination (Join-Path $csPackage $name) -Force
}

$csIniText = [IO.File]::ReadAllText((Join-Path $csPackage 'ConnectServer.ini'))
$csJoinPortText = Get-IniValue -Text $csIniText -Key 'JoinServerPort' -Default '55970'
$csJoinPort = 0
if (-not [int]::TryParse($csJoinPortText, [ref] $csJoinPort) -or $csJoinPort -lt 1 -or $csJoinPort -gt 65535) {
    throw "CS JoinServerPort is invalid: '$csJoinPortText'."
}
$deploymentText = [IO.File]::ReadAllText($DeploymentJoinServerIni)
$supportIniPath = Join-Path $jsSupport 'JoinServer.ini'
if (-not (Test-Path -LiteralPath $supportIniPath -PathType Leaf)) {
    $supportIni = Set-JoinServerPort -Text $deploymentText -Port $csJoinPort
    [IO.File]::WriteAllText($supportIniPath, $supportIni, [Text.UTF8Encoding]::new($false))
}
foreach ($name in @('AllowableIpList.txt', 'AllowConectionManagerList.txt')) {
    $candidatePath = Join-Path $jsSupport $name
    if (-not (Test-Path -LiteralPath $candidatePath -PathType Leaf)) {
        Copy-Item -LiteralPath (Join-Path $jsSource $name) -Destination $candidatePath
    }
}

$candidateFiles = @(Get-CandidateFiles -Root $releaseRoot | Where-Object { $_.FullName -ne $manifestPath })
$manifest = foreach ($file in $candidateFiles) {
    $relative = [IO.Path]::GetRelativePath($releaseRoot, $file.FullName).Replace('\', '/')
    "$(Get-FileHashHex -Path $file.FullName) *$relative"
}
[IO.File]::WriteAllLines($manifestPath, $manifest, [Text.UTF8Encoding]::new($false))
Test-ReleaseCandidate
