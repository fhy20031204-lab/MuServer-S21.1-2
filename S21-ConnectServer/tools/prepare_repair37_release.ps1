param(
    [string] $DeploymentRoot = 'E:\MU单机\S21\RewrittenServers',
    [switch] $Check,
    [switch] $Deploy
)
# repair37：A-5（F4 06 条目末字节 = ServerList 第 2 列 type@53 原值，PasiveServer）
# 部署轮。repair36 之后 CS 代码唯一生产面变化即 A-5（864e685d 落码，活体换位探针
# 钉死条目第 4 字节随记录 type 走）；JS/GS 重写按当前 HEAD 构建随行。
# 流程与 repair36 相同：先无参生成候选 + manifest，再 -Check 校验，最后 -Deploy
# 执行闲置机部署。
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$releaseRoot = Join-Path $repoRoot 'build\cs-repair37\release'
$DeploymentRoot = [IO.Path]::GetFullPath($DeploymentRoot)
$manifestPath = Join-Path $releaseRoot 'manifest.json'

function Read-Port([string] $Text, [string] $Key) {
    $found = [regex]::Matches($Text, '(?im)^\s*' + [regex]::Escape($Key) + '\s*=\s*(\d+)\s*(?:;[^\r\n]*)?$')
    if ($found.Count -ne 1) { throw "Expected one port setting: $Key" }
    $port = [int]$found[0].Groups[1].Value
    if ($port -lt 1 -or $port -gt 65535) { throw "Invalid port: $Key" }
    return $port
}
function Hash([string] $Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
function Assert-Child([string] $Root, [string] $Path) {
    $resolved = [IO.Path]::GetFullPath($Path)
    if (-not $resolved.StartsWith($Root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path escapes intended root: $resolved"
    }
    return $resolved
}
function Assert-Candidate {
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    foreach ($item in $manifest.files) {
        $path = Assert-Child $releaseRoot (Join-Path $releaseRoot $item.path)
        if ((Hash $path) -ne $item.sha256) { throw "Candidate hash mismatch: $($item.path)" }
    }
    $allFiles = @(Get-ChildItem -LiteralPath $releaseRoot -Recurse -File | Where-Object FullName -ne $manifestPath)
    if ($allFiles.Count -ne $manifest.files.Count) { throw 'Unexpected candidate files' }
    foreach ($name in @('LOG','PACKET_LOG','runtime')) {
        if (Test-Path -LiteralPath (Join-Path $releaseRoot "ConnectServer\$name")) { throw 'Runtime files leaked into candidate' }
    }
    $cs = [IO.File]::ReadAllText((Join-Path $releaseRoot 'ConnectServer\ConnectServer.ini'))
    $js = [IO.File]::ReadAllText((Join-Path $releaseRoot 'JoinServer\JoinServer.ini'))
    if ((Read-Port $cs 'JoinServerPort') -ne (Read-Port $js 'JoinServerPort')) { throw 'CS/JS port mismatch' }
    if ((Read-Port $cs 'ConnectServerPortUDP') -ne (Read-Port $js 'ConnectServerPortUDP')) { throw 'CS/JS UDP mismatch' }
    $allow = [IO.File]::ReadAllText((Join-Path $releaseRoot 'JoinServer\AllowableIpList.txt'))
    if ($allow -notmatch '(?m)^\s*"127\.0\.0\.1"\s*$') { throw 'JS allow list does not allow local CS' }
    Write-Output "CHECK PASSED: $($manifest.files.Count) files; JS authoritative port $($manifest.joinServerPort); no CS runtime/test artifacts."
    return $manifest
}

if (-not $Check -and -not $Deploy) {
    if (Test-Path -LiteralPath $releaseRoot) { throw 'Candidate already exists; use -Check or select a fresh repair directory' }
    $builds = @{
        ConnectServer = 'S21-ConnectServer\src\bin\Release\net8.0\win-x64'
        JoinServer = 'S21-JoinServer\src\bin\Release\net8.0'
        GameServer = 'S21-GameServer\src\bin\Release\net8.0'
    }
    foreach ($service in $builds.Keys) {
        $built = Join-Path $repoRoot $builds[$service]
        $destination = Join-Path $releaseRoot $service
        if (-not (Test-Path -LiteralPath (Join-Path $built "$service.Rewrite.dll"))) { throw "Missing build: $service" }
        foreach ($file in Get-ChildItem -LiteralPath $built -Recurse -File) {
            if ($file.Name -notmatch '\.(dll|pdb|exe)$|\.(deps|runtimeconfig)\.json$') { continue }
            if ($file.Name -match 'Tests') { throw 'Unexpected test assembly' }
            $relative = [IO.Path]::GetRelativePath($built, $file.FullName)
            $target = Join-Path $destination $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $target
        }
    }
    $jsConfigPath = Join-Path $DeploymentRoot 'JoinServer\JoinServer.ini'
    $jsText = [IO.File]::ReadAllText($jsConfigPath)
    $port = Read-Port $jsText 'JoinServerPort'
    $csText = [IO.File]::ReadAllText((Join-Path $DeploymentRoot 'ConnectServer\ConnectServer.ini'))
    [void](Read-Port $csText 'JoinServerPort')
    $csText = [regex]::Replace($csText, '(?im)^(\s*JoinServerPort\s*=\s*)\d+', { param($m) $m.Groups[1].Value + $port })
    $csText += "`r`n; AUDIT35: MaximumPacketSize is diagnostic only; both protocol limits are 2048.`r`n; Incomplete TCP frames expire after 5 seconds without an IP ban.`r`n"
    $csText += "`r`n; AUDIT36: E-13 ships source-enabled; LauncherWEBZEN_enabledFristConnection stays unset here (= off, native default).`r`n; A8 body fields are written as native ANSI (CP936); VersionMismatchBodyHex capture still wins when set.`r`n"
    $csText += "`r`n; AUDIT37: A-5 ships source-enabled; F4 06 entry trailing byte = ServerList column-2 type (PasiveServer)`r`n; 0 PVP / 1 Non-PVP / 2 Gold-PVP / 3 Gold-Non-PVP, u8 truncation on overflow.`r`n"
    [IO.File]::WriteAllText((Join-Path $releaseRoot 'ConnectServer\ConnectServer.ini'), $csText, [Text.UTF8Encoding]::new($false))
    Copy-Item -LiteralPath $jsConfigPath -Destination (Join-Path $releaseRoot 'JoinServer\JoinServer.ini')
    Copy-Item -LiteralPath (Join-Path $DeploymentRoot 'ConnectServer\ServerList.dat') -Destination (Join-Path $releaseRoot 'ConnectServer\ServerList.dat')
    foreach ($list in @('AllowableIpList.txt','AllowConectionManagerList.txt','HardwareIdExceptionList.txt')) {
        $existing = Join-Path $DeploymentRoot "JoinServer\$list"
        $source = if (Test-Path -LiteralPath $existing) { $existing } else { Join-Path $repoRoot "S21-JoinServer\src\$list" }
        if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination (Join-Path $releaseRoot "JoinServer\$list") }
    }
    $files = @(Get-ChildItem -LiteralPath $releaseRoot -Recurse -File | Sort-Object FullName | ForEach-Object {
        @{ path = [IO.Path]::GetRelativePath($releaseRoot, $_.FullName); sha256 = Hash $_.FullName }
    })
    @{ joinServerPort = $port; portAuthority = $jsConfigPath; files = $files } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding utf8
}
$manifestOutput = @(Assert-Candidate)
$manifestOutput | Where-Object { $_ -is [string] } | Write-Output
$manifest = $manifestOutput | Where-Object { $_ -isnot [string] }
if (-not $Deploy) { return }

# Idle-only local deployment. Never kill or stop any existing service.
# repair37 收窄：守卫只拦「部署根内进程」（路径/命令行落在 $DeploymentRoot）或
# 部署端口占用者；仓库其他台架（如 build\js_native_ab 的 55975/55977 原生 JS）
# 不在部署面内，不再因同名进程误伤中止。
$active = @(Get-CimInstance Win32_Process | Where-Object {
    ($_.CommandLine -and $_.CommandLine.IndexOf($DeploymentRoot, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
    ($_.ExecutablePath -and $_.ExecutablePath.IndexOf($DeploymentRoot, [StringComparison]::OrdinalIgnoreCase) -ge 0)
})
if ($active.Count -gt 0) { throw 'A server process is active; idle deployment aborted' }
$ports = @(44405, 55901, [int]$manifest.joinServerPort)
if (@(Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object LocalPort -in $ports).Count -gt 0) { throw 'A deployment service port is listening' }
$backup = Join-Path $repoRoot ('build\cs-repair37\deployment-backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $backup | Out-Null
$installed = [Collections.Generic.List[object]]::new()
$moved = [Collections.Generic.List[object]]::new()
try {
    foreach ($item in $manifest.files) {
        $target = Assert-Child $DeploymentRoot (Join-Path $DeploymentRoot $item.path)
        $saved = Assert-Child $backup (Join-Path $backup $item.path)
        $existed = Test-Path -LiteralPath $target
        if ($existed) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $saved) | Out-Null
            Copy-Item -LiteralPath $target -Destination $saved
        }
        $installed.Add(@{ target = $target; backup = $saved; existed = $existed })
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
        Copy-Item -LiteralPath (Join-Path $releaseRoot $item.path) -Destination $target -Force
        if ((Hash $target) -ne $item.sha256) { throw "Deployed hash mismatch: $($item.path)" }
    }
    foreach ($name in @('runtime','LOG','PACKET_LOG')) {
        $old = Assert-Child $DeploymentRoot (Join-Path $DeploymentRoot "ConnectServer\$name")
        $saved = Assert-Child $backup (Join-Path $backup "quarantined\ConnectServer\$name")
        if (Test-Path -LiteralPath $old) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $saved) | Out-Null
            Move-Item -LiteralPath $old -Destination $saved
            $moved.Add(@{ target = $old; backup = $saved })
        }
    }
    @{ files = $installed; quarantined = $moved; deploymentRoot = $DeploymentRoot } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $backup 'rollback.json') -Encoding utf8
    Write-Output "DEPLOYED: $($manifest.files.Count) verified files. Backup: $backup. Services remain stopped."
}
catch {
    foreach ($item in $installed) {
        if ($item.existed) { Copy-Item -LiteralPath $item.backup -Destination $item.target -Force }
        elseif (Test-Path -LiteralPath $item.target) { Remove-Item -LiteralPath $item.target -Force }
    }
    foreach ($item in $moved) { Move-Item -LiteralPath $item.backup -Destination $item.target }
    throw
}
